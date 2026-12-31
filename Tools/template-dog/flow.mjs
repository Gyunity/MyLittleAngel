// 시험 순서와 안전 규칙: 준비 → 확인 → 보내기 → 이어받기 → UV 확인과 그림 교체
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { CREDITS_PER_TEST, MAX_CREDITS, MAX_POSTS, TEXTURE_SIZE } from './config.mjs';
import { readGlb, parseGlb, readMesh, makeStaticGlb, swapBaseColor, changedViews, compareUv, imageInfo } from './glb.mjs';

const sha = (b) => crypto.createHash('sha256').update(b).digest('hex').slice(0, 16);
const kb = (n) => (n > 1e6 ? `${(n / 1e6).toFixed(1)}MB` : `${Math.round(n / 1e3)}KB`);
const UNSURE_WAIT_MS = 10 * 60_000;
// 장부가 지워졌을 때를 대비해, 이 시각(12/31 0시 KST) 뒤의 모르는 Retexture 작업이 있으면 보내지 않음
const TRIAL_START_MS = Date.parse('2026-12-31T00:00:00+09:00');

export class Flow {
    constructor({ tests, outDir, client, ledger, log = console.log }) { Object.assign(this, { tests, outDir, client, ledger, log }); }

    file(t, name) { return path.join(this.outDir, t.dir, name); }
    test(id) { const t = this.tests.find((x) => x.id === Number(id)); if (!t) throw new Error('--test 1, 2, 3 중 하나를 적어 주세요'); return t; }

    // ---------- 무료 ----------
    prepare(t) {
        for (const f of [t.template, t.current, ...t.views, ...t.photos.map((p) => p.file)]) if (!fs.existsSync(f)) throw new Error(`파일 없음: ${f}`);
        fs.mkdirSync(path.join(this.outDir, t.dir), { recursive: true });
        const src = readGlb(t.template), st = makeStaticGlb(src), sent = parseGlb(st.buffer);
        for (const k of ['skins', 'animations', 'images']) if (sent.json[k]) throw new Error(`보낼 GLB에 ${k}가 남아 있음`);
        const uv = compareUv(readMesh(src), readMesh(sent));
        if (!uv.ok) throw new Error('보낼 GLB의 UV가 틀과 다름');
        const file = this.file(t, 'sent_model.glb');
        if (!this.ledger.get(t.id)) fs.writeFileSync(file, st.buffer); // 보낸 뒤에는 보낸 파일을 그대로 보관
        return { ...st, file };
    }

    /** 실제로 보낼 요청. 로그용 요약도 같이 만든다. */
    request(t) {
        const model = fs.readFileSync(this.file(t, 'sent_model.glb')), images = t.views.map((f) => fs.readFileSync(f));
        const infos = images.map(imageInfo);
        infos.forEach((i, k) => { if (Math.min(i.width, i.height) < 32 || images[k].length > 20e6) throw new Error(`이미지 크기 제한에 걸림: ${t.views[k]}`); });
        const options = { texture_model: 'meshy-7', uv_mode: 'preserve', texture_resolution: '2k', enable_pbr: false, target_formats: ['glb'] };
        const body = {
            model_url: `data:model/gltf-binary;base64,${model.toString('base64')}`,
            multiview_image_urls: images.map((b, i) => `data:${infos[i].mime};base64,${b.toString('base64')}`), ...options,
        };
        if (body.model_url.length > 100e6) throw new Error('GLB가 data URI 제한 100MB를 넘음');
        const files = [
            { role: '틀 GLB', file: this.file(t, 'sent_model.glb'), size: model.length, sha: sha(model), note: '' },
            ...images.map((b, i) => ({ role: ['정면', '옆', '뒤'][i], file: t.views[i], size: b.length, sha: sha(b), note: `${infos[i].width}x${infos[i].height}` })),
        ];
        return { body, options, files, bytes: JSON.stringify(body).length, hash: sha(files.map((f) => f.sha).join() + JSON.stringify(options)) };
    }

    /** 이 시험을 지금 보낼 수 없는 이유. 없으면 null */
    blocked(t) {
        const all = this.ledger.entries(), mine = this.ledger.get(t.id);
        if (mine) return `이미 보낸 기록이 있음 (${mine.state}). 같은 시험은 다시 보내지 않음`;
        if (all.length >= MAX_POSTS) return `요청 ${MAX_POSTS}회를 모두 씀`;
        const used = all.reduce((s, e) => s + (e.credits ?? CREDITS_PER_TEST), 0);
        if (used + CREDITS_PER_TEST > MAX_CREDITS) return `크레딧 한도 ${MAX_CREDITS}를 넘게 됨 (지금까지 ${used})`;
        const first = this.ledger.get(1);
        if (t.id !== 1 && !first) return '시험 1을 먼저 보내야 함';
        for (const e of all) {
            if (e.state !== 'SUCCEEDED') return `시험 ${e.id}이(가) 정상 완료되지 않음 (${e.state})`;
            if (e.credits !== CREDITS_PER_TEST) return `시험 ${e.id}의 실제 차감이 ${e.credits ?? '확인 안 됨'} (예상 ${CREDITS_PER_TEST})`;
        }
        if (t.id !== 1 && !first.uv?.ok) return '시험 1의 UV 확인을 통과하지 못함';
        return null;
    }

    async check() {
        this.log('무료 확인: Meshy에는 잔액과 작업 목록만 조회하고, 파일은 보내지 않습니다.\n');
        for (const t of this.tests) {
            const p = this.prepare(t), r = this.request(t);
            this.log(`■ ${t.title}`);
            this.log(`  틀: 삼각형 ${p.tris}, 정점 ${p.verts}, 뼈대·걷기·그림 없음, UV 그대로${p.scale !== 1 ? `, 보낼 때만 ${p.scale.toFixed(0)}배로 키움` : ''}`);
            for (const f of r.files) this.log(`  ${f.role}: ${f.file} (${kb(f.size)}${f.note ? `, ${f.note}` : ''})`);
            this.log(`  설정: ${JSON.stringify(r.options)}`);
            this.log(`  요청 크기 ${kb(r.bytes)}, 예상 ${CREDITS_PER_TEST}크레딧, 상태: ${this.blocked(t) ?? '보낼 수 있음'}\n`);
        }
        const balance = await this.client.balance(), others = await this.strangers();
        this.log(`예상 합계 ${this.tests.length * CREDITS_PER_TEST}크레딧 (한도 ${MAX_CREDITS}), 지금 잔액 ${balance}`);
        if (balance < this.tests.length * CREDITS_PER_TEST) this.log('! 잔액이 예상 합계보다 적습니다.');
        if (others.length) this.log(`! 장부에 없는 Retexture 작업 ${others.length}개가 있어 보내기가 막힙니다.`);
        this.log('확인 끝. 유료 요청은 보내지 않았습니다.');
        return { balance, others };
    }

    async strangers() {
        const known = new Set(this.ledger.entries().map((e) => e.taskId).filter(Boolean));
        return (await this.client.retextureTasks()).filter((x) => x.created_at >= TRIAL_START_MS && !known.has(x.id));
    }

    // ---------- 유료 ----------
    async send(id, pay) {
        const t = this.test(id);
        if (!pay) throw new Error('유료 요청이라 --pay가 있어야 보냅니다');
        const stop = this.blocked(t);
        if (stop) throw new Error(`보내지 않음: ${stop}`);
        this.prepare(t);
        const r = this.request(t), balance = await this.client.balance();
        if (balance < CREDITS_PER_TEST) throw new Error(`보내지 않음: 잔액 ${balance}`);
        const others = await this.strangers();
        if (others.length) throw new Error(`보내지 않음: 장부에 없는 Retexture 작업이 있음 (${others.map((x) => x.id).join(', ')})`);

        this.log(`${t.title}: 유료 요청 1회 (예상 ${CREDITS_PER_TEST}크레딧, 잔액 ${balance})`);
        this.ledger.set(t.id, { id: t.id, dir: t.dir, state: 'SENDING', sentAt: Date.now(), requestHash: r.hash, balanceBefore: balance, taskId: null, credits: null });
        const res = await this.client.createRetexture(r.body);
        if (res.kind === 'rejected') {
            // 4xx는 작업이 만들어지지 않은 것이라 기록만 옮기고 다시 보낼 수 있게 함
            this.ledger.data.rejected.push({ ...this.ledger.get(t.id), error: res.error });
            delete this.ledger.data.tests[t.id]; this.ledger.save();
            throw new Error(`Meshy가 요청을 거절함 (작업 없음, 차감 없음): ${res.error}`);
        }
        if (res.kind === 'unknown') {
            this.ledger.set(t.id, { state: 'UNKNOWN', error: res.error });
            throw new Error(`응답을 받지 못함: ${res.error}\n다시 보내지 말고 resume을 실행하세요`);
        }
        this.ledger.set(t.id, { state: 'RUNNING', taskId: res.task.id });
        this.log(`  작업 ${res.task.id}`);
        return this.receive(t);
    }

    // ---------- 이어받기 (무료) ----------
    async resume() {
        const open = this.tests.filter((t) => this.ledger.get(t.id));
        if (!open.length) { this.log('보낸 시험이 없습니다.'); return; }
        for (const t of open) {
            const e = this.ledger.get(t.id);
            if (e.state === 'FAILED' || e.state === 'CANCELED') { this.log(`${t.title}: ${e.state} (${e.error ?? ''})`); continue; }
            if (!e.taskId && !(await this.adopt(t, e))) continue;
            await this.receive(t);
        }
    }

    /** 응답을 못 받은 요청을 Meshy 목록에서 찾는다 */
    async adopt(t, e) {
        const found = (await this.strangers()).filter((x) => x.created_at >= e.sentAt - 5 * 60_000);
        if (found.length === 1) { this.ledger.set(t.id, { state: 'RUNNING', taskId: found[0].id }); this.log(`${t.title}: 작업을 찾음 ${found[0].id}`); return true; }
        if (found.length > 1) throw new Error(`후보 작업이 ${found.length}개라 정할 수 없음: ${found.map((x) => x.id).join(', ')}`);
        if (Date.now() - e.sentAt < UNSURE_WAIT_MS) { this.log(`${t.title}: 아직 목록에 없음. 보낸 지 10분이 지난 뒤 resume을 다시 실행하세요`); return false; }
        this.ledger.data.rejected.push({ ...e, error: `${e.error ?? ''} / 10분 뒤에도 작업 없음` });
        delete this.ledger.data.tests[t.id]; this.ledger.save();
        this.log(`${t.title}: 10분이 지나도 작업이 없어 만들어지지 않은 것으로 기록함. 다시 보낼 수 있음`);
        return false;
    }

    async receive(t) {
        const e = this.ledger.get(t.id), glb = this.file(t, 'result.glb');
        const img = ['png', 'jpg'].map((x) => this.file(t, `base_color.${x}`)).find((f) => fs.existsSync(f));
        if (!(e.state === 'SUCCEEDED' && img && fs.existsSync(glb))) {
            let last = '';
            const task = await this.client.wait(e.taskId, (x) => { const s = `${x.status} ${x.progress ?? 0}%`; if (s !== last) this.log(`  ${s}`); last = s; });
            const credits = task.consumed_credits ?? null;
            if (task.status !== 'SUCCEEDED') {
                this.ledger.set(t.id, { state: task.status, credits: credits ?? 0, error: task.task_error?.message ?? null });
                throw new Error(`${t.title}: ${task.status} (${task.task_error?.message ?? '이유 없음'}), 차감 ${credits}. 자동으로 다시 보내지 않습니다`);
            }
            const mapUrl = task.output?.texture_urls?.[0]?.base_color, glbUrl = task.output?.model_urls?.glb;
            if (!mapUrl || !glbUrl) throw new Error('결과에 base_color나 glb 주소가 없음');
            this.ledger.set(t.id, { credits, expiresAt: task.expires_at ?? null });
            await this.client.download(glbUrl, glb, parseGlb);
            const tmp = this.file(t, 'base_color.tmp');
            const data = await this.client.download(mapUrl, tmp, imageInfo);
            fs.renameSync(tmp, this.file(t, `base_color.${imageInfo(data).ext}`));
            const after = await this.client.balance().catch(() => null);
            this.ledger.set(t.id, { state: 'SUCCEEDED', balanceAfter: after });
        }
        return this.finish(t);
    }

    /** UV 확인을 통과했을 때만 그림을 교체한다 */
    finish(t) {
        const e = this.ledger.get(t.id), tpl = readGlb(t.template), sent = readGlb(this.file(t, 'sent_model.glb'));
        const mapFile = ['png', 'jpg'].map((x) => this.file(t, `base_color.${x}`)).find((f) => fs.existsSync(f));
        const uv = compareUv(readMesh(sent), readMesh(readGlb(this.file(t, 'result.glb'))), TEXTURE_SIZE);
        this.ledger.set(t.id, { uv });
        this.log(`■ ${t.title}`);
        const paid = e.credits === CREDITS_PER_TEST;
        this.log(`  ${paid ? '[통과]' : '[막힘]'} 실제 차감 consumed_credits = ${e.credits ?? '확인 안 됨'} (예상 ${CREDITS_PER_TEST})`);
        if (e.balanceAfter != null) this.log(`  참고: 잔액 ${e.balanceBefore} → ${e.balanceAfter} (다른 작업을 같이 돌렸다면 차이가 다를 수 있음)`);
        this.log(`  ${uv.ok ? '[통과]' : '[막힘]'} UV ${uv.matchPct}% 일치 (${uv.method}, 최대 오차 ${uv.maxErrPx}px)`);
        if (!uv.ok) {
            this.log(`  모양 일치 ${uv.shapeMatchPct}%, 위아래가 뒤집힌 UV로 보면 ${uv.flippedVPct}%`);
            this.log('  그림을 교체하지 않았고 다음 시험은 막힙니다. 추가 비용 없이 bake 명령으로 다시 구울 수 있습니다.');
            return { ok: false, uv };
        }
        this.writeModels(t, tpl, fs.readFileSync(mapFile));
        this.log(paid ? '  완료: 다음 단계로 갈 수 있습니다.' : '  차감이 예상과 달라 다음 시험을 막았습니다.');
        return { ok: paid, uv };
    }

    writeModels(t, tpl, map) {
        const info = imageInfo(map);
        if (info.width !== TEXTURE_SIZE || info.height !== TEXTURE_SIZE) this.log(`  ! 그림 크기가 ${info.width}x${info.height} (예상 ${TEXTURE_SIZE})`);
        const glows = tpl.json.materials.some((m) => m.emissiveTexture), bumpy = tpl.json.materials.some((m) => m.normalTexture);
        const out = [['walking.glb', { dropEmissive: glows }]];
        if (glows) out.push(['walking_emissive.glb', {}]);
        if (bumpy) out.push(['walking_nonormal.glb', { dropNormal: true, dropEmissive: glows }]);
        for (const [name, opt] of out) {
            const buf = swapBaseColor(tpl, map, opt), bad = changedViews(tpl, parseGlb(buf));
            if (bad.length) throw new Error(`그림 말고 다른 데이터가 바뀜: ${bad.join(', ')}`);
            fs.writeFileSync(this.file(t, name), buf);
            this.log(`  저장: ${this.file(t, name)}`);
        }
    }
}
