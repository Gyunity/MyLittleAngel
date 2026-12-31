// Meshy v2 호출과 장부. 유료 요청은 createRetexture 하나뿐이고, POST는 절대 자동으로 다시 보내지 않는다.
import fs from 'node:fs';
import path from 'node:path';

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

/** 루트 .env에서 MESHY_API_KEY만 읽는다. 값은 화면에 찍지 않는다. */
export function readKey(envFile) {
    if (!fs.existsSync(envFile)) throw new Error(`.env 없음: ${envFile}`);
    const line = fs.readFileSync(envFile, 'utf8').replace(/^\uFEFF/, '').split(/\r?\n/).find((l) => /^\s*MESHY_API_KEY\s*=/.test(l));
    const key = line?.slice(line.indexOf('=') + 1).trim().replace(/^(['"])(.*)\1$/, '$2');
    if (!key) throw new Error('.env에 MESHY_API_KEY가 없음');
    return key;
}

export class MeshyClient {
    #key;
    constructor({ apiBase, key, pollMs = null }) { this.apiBase = apiBase; this.#key = key; this.pollMs = pollMs; }

    #clean(text) { return String(text ?? '').replaceAll(this.#key, '***').replace(/data:[^"'\s]{40,}/g, 'data:(생략)').slice(0, 400); }

    async #get(route) {
        for (let n = 1; ; n++) {
            let why, wait = Math.min(2 ** n, 30);
            try {
                const res = await fetch(`${this.apiBase}/${route}`, { headers: { Authorization: `Bearer ${this.#key}` }, signal: AbortSignal.timeout(60_000) });
                const text = await res.text();
                if (res.ok) return { json: JSON.parse(text), retryAfter: Number(res.headers.get('retry-after')) || null };
                why = `HTTP ${res.status} ${this.#clean(text)}`;
                if (res.status !== 429 && res.status < 500) throw Object.assign(new Error(`조회 실패: ${why}`), { fatal: true });
                wait = Number(res.headers.get('retry-after')) || wait;
            } catch (e) { if (e.fatal) throw e; why ??= this.#clean(e.message); }
            if (n >= 5) throw new Error(`조회 실패: ${why}`);
            await sleep(this.pollMs ?? wait * 1000);
        }
    }

    async balance() { return (await this.#get('balance')).json.balance; }
    async task(id) { return this.#get(`tasks/${encodeURIComponent(id)}`); }
    async retextureTasks() { return (await this.#get('tasks?type=retexture&sort_by=-created_at&page_size=100')).json.data ?? []; }

    /** 유료. {kind:'created', task} | {kind:'rejected'} (작업 안 만들어짐) | {kind:'unknown'} (만들어졌을 수도 있음) */
    async createRetexture(body) {
        try {
            const res = await fetch(`${this.apiBase}/retexture`, {
                method: 'POST', headers: { Authorization: `Bearer ${this.#key}`, 'Content-Type': 'application/json' },
                body: JSON.stringify(body), signal: AbortSignal.timeout(300_000),
            });
            const text = await res.text();
            if (res.status >= 400 && res.status < 500 && res.status !== 408) return { kind: 'rejected', error: `HTTP ${res.status} ${this.#clean(text)}` };
            if (!res.ok) return { kind: 'unknown', error: `HTTP ${res.status} ${this.#clean(text)}` };
            const task = JSON.parse(text);
            return task.id ? { kind: 'created', task } : { kind: 'unknown', error: '응답에 작업 id가 없음' };
        } catch (e) { return { kind: 'unknown', error: this.#clean(e.message) }; }
    }

    async wait(id, onProgress) {
        for (;;) {
            const { json: task, retryAfter } = await this.task(id);
            onProgress?.(task);
            if (['SUCCEEDED', 'FAILED', 'CANCELED'].includes(task.status)) return task;
            await sleep(this.pollMs ?? Math.min(Math.max(retryAfter ?? 5, 3), 30) * 1000);
        }
    }

    /** 서명된 주소라 키를 보내지 않는다. 다 받은 뒤에만 제 이름으로 바꾼다. */
    async download(url, file, check) {
        for (let n = 1; ; n++) {
            try {
                const res = await fetch(url, { signal: AbortSignal.timeout(300_000) });
                if (!res.ok) throw new Error(`HTTP ${res.status}`);
                const buf = Buffer.from(await res.arrayBuffer());
                check(buf);
                fs.writeFileSync(`${file}.part`, buf); fs.renameSync(`${file}.part`, file);
                return buf;
            } catch (e) {
                if (n >= 4) throw new Error(`내려받기 실패 (${path.basename(file)}): ${e.message}`);
                await sleep(this.pollMs ?? 2000 * n);
            }
        }
    }
}

/** 보낸 기록. 보내기 직전에 먼저 적고, 기록이 있으면 같은 시험을 다시 보내지 않는다. */
export class Ledger {
    constructor(dir) { this.file = path.join(dir, 'ledger.json'); this.lockFile = path.join(dir, 'ledger.lock'); this.load(); }
    load() {
        if (!fs.existsSync(this.file)) { this.data = { tests: {}, rejected: [] }; return; }
        try { this.data = JSON.parse(fs.readFileSync(this.file, 'utf8')); } catch { throw new Error(`장부를 읽을 수 없어 멈춤 (지우지 말고 알려 주세요): ${this.file}`); }
    }
    save() { fs.writeFileSync(`${this.file}.tmp`, JSON.stringify(this.data, null, 2)); fs.renameSync(`${this.file}.tmp`, this.file); }
    get(id) { return this.data.tests[id]; }
    set(id, patch) { this.data.tests[id] = { ...this.data.tests[id], ...patch }; this.save(); return this.data.tests[id]; }
    entries() { return Object.values(this.data.tests); }

    /** 두 창에서 동시에 보내지 못하게 막음 */
    async locked(fn) {
        const take = () => fs.writeFileSync(this.lockFile, String(process.pid), { flag: 'wx' });
        try { take(); } catch (e) {
            if (e.code !== 'EEXIST') throw e;
            const pid = Number(fs.readFileSync(this.lockFile, 'utf8'));
            let alive = false;
            try { if (pid) { process.kill(pid, 0); alive = true; } } catch (x) { alive = x.code === 'EPERM'; }
            if (alive) throw new Error('다른 창에서 이미 실행 중');
            fs.unlinkSync(this.lockFile); take();
        }
        try { this.load(); return await fn(); } finally { fs.rmSync(this.lockFile, { force: true }); }
    }
}
