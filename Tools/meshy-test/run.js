// 1일차 테스트: Docs/automation-plan.md
// 사용법:
//   node run.js A step1          (image-to-image 멀티뷰만, 결과 이미지 확인 후 멈춤)
//   node run.js A step2 r1       (full.jpg 1장 → image-to-3d → remesh → rig check → rigging)
//   node run.js A step2 r2       (step1 작업 → multi-image-to-3d → ...)
//   node run.js A step2 r3       (폴더 사진 전부 → multi-image-to-3d → ...)
//   뒤에 --resume을 붙이면 log.json에서 같은 강아지·단계·경로의 마지막 실행을 찾아
//   SUCCEEDED된 단계는 다시 요청하지 않고, 진행 중이던 작업은 폴링을 이어감.
// 유료 요청 전에 실행 계획(건너뛸 단계 / 새로 요청할 단계 / 예상 크레딧)을 보여주고 y 입력을 기다림.
// 여러 터미널에서 동시에 돌려도 log.json의 다른 실행 기록을 덮어쓰지 않음 (잠금 + 다시 읽고 병합).
// 환경 변수(선택): MESHY_IMAGE_MODEL (기본 nano-banana-2)

import fs from 'node:fs';
import path from 'node:path';
import readline from 'node:readline/promises';
import { fileURLToPath } from 'node:url';
import sharp from 'sharp';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.resolve(HERE, '..', '..');
const INPUT_DIR = path.join(HERE, 'input');
const OUTPUT_DIR = path.join(HERE, 'output');
const LOG_FILE = path.join(OUTPUT_DIR, 'log.json');
const LOCK_FILE = `${LOG_FILE}.lock`;
const API = 'https://api.meshy.ai/openapi/v2';

const R2_PROMPT = [
    'Using the reference photos of this specific dog, create the same dog standing on all four legs in a neutral pose.',
    'Keep the exact coat color, markings, ear shape, face, and body proportions. Do not make the markings symmetric.',
    'Legs straight and clearly separated, tail visible, head facing forward, mouth closed.',
    'Plain white background, even lighting, no collar or accessories.',
    "Keep the tail's natural shape (a curled tail stays curled), but hold it slightly raised so it does not touch or lie on the back, with a small visible gap between the tail and the back.",
].join('\n');

const IMAGE_MODEL = process.env.MESHY_IMAGE_MODEL || 'nano-banana-2';
const GEN_OPTIONS = {
    ai_model: 'latest',
    should_texture: true,
    texture_model: 'meshy-7',
    enable_pbr: true,
    texture_resolution: '2k',
    target_formats: ['glb'],
};
const REMESH_OPTIONS = { topology: 'quad', target_polycount: 15000, target_formats: ['glb'] };
const RIG_HEIGHT_METERS = 0.5;
// automation-plan.md 4번: 이 실패는 같은 요청으로 자동 1회 재시도
const RETRYABLE_ERRORS = ['server_error', 'timeout', 'service_unavailable'];

// 예상 크레딧 (Meshy v2 가격표). 실패한 작업은 환불됨.
const IMAGE_MODEL_COST = {
    'nano-banana': 3, 'nano-banana-2': 6, 'nano-banana-2-lite': 3, 'nano-banana-2-1': 4, 'nano-banana-pro': 9,
};
const COST = {
    'image-to-image': IMAGE_MODEL_COST[IMAGE_MODEL] ?? 12, // GPT Image 계열 12
    'image-to-3d': 30,
    'multi-image-to-3d': 30,
    remesh: 5,
    'rigging-check': 1,
    rigging: 5,
};

const args = process.argv.slice(2);
const RESUME = args.includes('--resume');
const [dog, step, route] = args.filter((a) => !a.startsWith('--'));
if (!dog || !['step1', 'step2'].includes(step) || (step === 'step2' && !['r1', 'r2', 'r3'].includes(route))) {
    console.log('사용법: node run.js <A|B|C> step1 [--resume]\n        node run.js <A|B|C> step2 <r1|r2|r3> [--resume]');
    process.exit(1);
}

// ---------- .env ----------
function readApiKey() {
    const envPath = path.join(ROOT, '.env');
    if (!fs.existsSync(envPath)) throw new Error(`.env 없음: ${envPath}`);
    for (const line of fs.readFileSync(envPath, 'utf8').split(/\r?\n/)) {
        const m = line.match(/^\s*MESHY_API_KEY\s*=\s*(.*)\s*$/);
        if (m) return m[1].replace(/^["']|["']$/g, '').trim();
    }
    throw new Error(`MESHY_API_KEY가 ${envPath}에 없음`);
}
const API_KEY = readApiKey();
const authHeaders = { Authorization: `Bearer ${API_KEY}` };

// ---------- 공통 ----------
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const sleepSync = (ms) => Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, ms);
const now = () => new Date().toISOString();
const secs = (ms) => Math.round(ms / 100) / 10;

// ---------- log.json ----------
// 예전에는 시작할 때 한 번 읽은 내용을 통째로 다시 썼기 때문에, 동시에 돌린 다른 실행의 기록이
// 마지막에 끝난 실행에 의해 지워졌음. 이제는 저장할 때마다 잠금을 잡고 파일을 다시 읽어
// 이 실행(run_id) 항목만 교체한 뒤, 임시 파일에 쓰고 이름을 바꿈.
function withLogLock(fn) {
    fs.mkdirSync(OUTPUT_DIR, { recursive: true });
    const start = Date.now();
    while (true) {
        try {
            fs.closeSync(fs.openSync(LOCK_FILE, 'wx'));
            break;
        } catch (e) {
            if (e.code !== 'EEXIST') throw e;
            // 죽은 프로세스가 남긴 잠금은 10초 지나면 치움
            try { if (Date.now() - fs.statSync(LOCK_FILE).mtimeMs > 10000) fs.rmSync(LOCK_FILE, { force: true }); } catch { }
            if (Date.now() - start > 30000) throw new Error(`log.json 잠금 대기 시간 초과: ${LOCK_FILE}`);
            sleepSync(30);
        }
    }
    try {
        return fn();
    } finally {
        fs.rmSync(LOCK_FILE, { force: true });
    }
}
function readLogUnlocked() {
    if (!fs.existsSync(LOG_FILE)) return { runs: [] };
    return JSON.parse(fs.readFileSync(LOG_FILE, 'utf8').replace(/^﻿/, '')); // 편집기가 붙인 BOM 제거
}
function writeLogUnlocked(log) {
    const tmp = `${LOG_FILE}.${process.pid}.tmp`;
    fs.writeFileSync(tmp, JSON.stringify(log, null, 2));
    for (let i = 0; ; i++) {
        try {
            fs.renameSync(tmp, LOG_FILE);
            return;
        } catch (e) {
            // Windows에서 다른 프로그램이 파일을 열고 있으면 EPERM/EBUSY
            if (i >= 20 || !['EPERM', 'EBUSY', 'EACCES'].includes(e.code)) throw e;
            sleepSync(50);
        }
    }
}
let LOG = withLogLock(readLogUnlocked);
let RUN = null;
// 이 실행 항목을 갱신해 매번 파일에 저장. 중간에 죽어도 작업 id가 남음.
function saveRun() {
    withLogLock(() => {
        const log = readLogUnlocked();
        const i = log.runs.findIndex((r) => r.run_id === RUN.run_id);
        if (i >= 0) log.runs[i] = RUN;
        else log.runs.push(RUN);
        writeLogUnlocked(log);
        LOG = log;
    });
}

// PhotoPreprocessor와 같은 방식: EXIF 방향 적용 → 긴 변 2048px 이하로 축소 → JPEG 재인코딩 → data URI.
// 원본 파일은 읽기만 함. 변환본은 메모리에서만 쓰고, 크기 정보는 RUN.preprocess에 기록.
const MAX_SIDE = 2048;
const JPEG_QUALITY = 90;
async function toDataUri(file) {
    const src = sharp(fs.readFileSync(file), { failOn: 'none' }).rotate(); // EXIF 방향대로 회전
    const meta = await src.metadata();
    const { data, info } = await src
        .resize({ width: MAX_SIDE, height: MAX_SIDE, fit: 'inside', withoutEnlargement: true })
        .flatten({ background: '#ffffff' }) // PNG 투명 영역 → 흰색 (JPEG엔 알파 없음)
        .jpeg({ quality: JPEG_QUALITY, mozjpeg: true })
        .toBuffer({ resolveWithObject: true });
    const rec = {
        file: path.basename(file),
        original: `${meta.width}x${meta.height}`,
        original_bytes: fs.statSync(file).size,
        sent: `${info.width}x${info.height}`,
        sent_bytes: data.length,
    };
    (RUN.preprocess ??= []).push(rec);
    console.log(`  전처리 ${rec.file}: ${rec.original} ${(rec.original_bytes / 1e6).toFixed(1)}MB → ${rec.sent} ${(rec.sent_bytes / 1e6).toFixed(1)}MB`);
    return `data:image/jpeg;base64,${data.toString('base64')}`;
}

// 받는 형식: jpg, jpeg, png, webp (대소문자 무관). 보내기 전에 모두 JPEG로 다시 인코딩함.
const PHOTO_EXT = /\.(jpe?g|png|webp)$/i;
// 이름이 full인 파일(확장자 무관)을 맨 앞에, 나머지는 이름순
const photoCache = new Map();
function dogPhotos(dog) {
    if (photoCache.has(dog)) return photoCache.get(dog);
    const dir = path.join(INPUT_DIR, dog);
    if (!fs.existsSync(dir)) throw new Error(`폴더 없음: ${dir}`);
    const all = fs.readdirSync(dir, { withFileTypes: true }).filter((e) => e.isFile()).map((e) => e.name).sort();
    const files = all.filter((f) => PHOTO_EXT.test(f));
    const ignored = all.filter((f) => !PHOTO_EXT.test(f));
    if (ignored.length) console.log(`  ! 지원하지 않는 형식이라 제외: ${ignored.join(', ')} (jpg, jpeg, png, webp만 받음)`);

    const isFull = (f) => path.parse(f).name.toLowerCase() === 'full';
    const fulls = files.filter(isFull);
    if (fulls.length === 0) {
        const badFull = ignored.filter(isFull);
        throw new Error(badFull.length
            ? `${dir}: ${badFull.join(', ')}는 지원하지 않는 형식. jpg, jpeg, png, webp로 바꿔 주세요`
            : `${dir}에 이름이 full인 사진(서 있는 전신, 예: full.jpg, full.png)이 없음. 있는 사진: ${files.join(', ') || '없음'}`);
    }
    if (fulls.length > 1) throw new Error(`${dir}에 full 사진이 여러 개: ${fulls.join(', ')}. 하나만 남겨 주세요`);

    const result = [fulls[0], ...files.filter((f) => f !== fulls[0])].map((f) => path.join(dir, f));
    photoCache.set(dog, result);
    return result;
}

async function request(method, url, body) {
    for (let attempt = 1; ; attempt++) {
        let res;
        try {
            res = await fetch(url, {
                method,
                headers: body ? { ...authHeaders, 'Content-Type': 'application/json' } : authHeaders,
                body: body ? JSON.stringify(body) : undefined,
                signal: AbortSignal.timeout(method === 'GET' ? 30000 : 120000),
            });
        } catch (e) {
            // POST는 응답을 못 받으면 작업이 이미 만들어졌을 수 있으니 재시도하지 않음 (이중 과금 방지)
            if (method === 'POST' || attempt >= 6) throw e;
            console.log(`  네트워크 오류, 재시도 ${attempt}: ${e.message}`);
            await sleep(Math.min(2 ** attempt, 30) * 1000);
            continue;
        }
        const text = await res.text();
        let json;
        try { json = text ? JSON.parse(text) : null; } catch { json = { raw: text }; }
        const retryAfter = Number(res.headers.get('retry-after')) || null;
        if (res.status === 429 || (res.status >= 500 && method === 'GET') || res.status === 503) {
            if (attempt >= 6) throw new Error(`${method} ${url} → ${res.status} ${text}`);
            const wait = res.status === 429 && /NoMorePendingTasks/i.test(text) ? 30 : (retryAfter ?? Math.min(2 ** attempt, 30));
            console.log(`  ${res.status}, ${wait}초 후 재시도 (${attempt})`);
            await sleep(wait * 1000);
            continue;
        }
        if (!res.ok) {
            const err = new Error(`${method} ${url} → ${res.status} ${text}`);
            err.status = res.status;
            err.body = json;
            throw err;
        }
        return { json, retryAfter, status: res.status };
    }
}

async function getBalance() {
    const { json } = await request('GET', `${API}/balance`);
    return json;
}

// 로그에 data URI 수 MB가 들어가지 않게 줄임
function redactBody(body) {
    return JSON.parse(JSON.stringify(body, (k, v) =>
        typeof v === 'string' && v.startsWith('data:') ? `${v.slice(0, 30)}...(${v.length} chars)` : v));
}

const isTerminal = (s) => ['SUCCEEDED', 'FAILED', 'CANCELED'].includes(s);
const isRetryable = (task) => {
    const e = task.task_error ?? {};
    return task.status === 'FAILED' && [e.type, e.code].some((x) => RETRYABLE_ERRORS.includes(x));
};
function isExpired(task) {
    if (!task.expires_at) return false;
    const t = typeof task.expires_at === 'number' && task.expires_at < 1e12 ? task.expires_at * 1000 : task.expires_at;
    return new Date(t).getTime() <= Date.now();
}

// 작업 id를 완료까지 폴링하며 entry를 갱신
async function pollTask(entry, firstWait) {
    const t0 = Date.now() - (entry.elapsed_sec ?? 0) * 1000;
    let wait = firstWait;
    let lastLine = '';
    let task;
    while (true) {
        await sleep(wait * 1000);
        const r = await request('GET', `${API}/tasks/${entry.task_id}`);
        task = r.json;
        wait = r.retryAfter ?? 5;
        entry.status = task.status;
        entry.progress = task.progress;
        entry.consumed_credits = task.consumed_credits;
        entry.elapsed_sec = secs(Date.now() - t0);
        saveRun();
        const queue = task.status === 'PENDING' && task.preceding_tasks ? ` (대기열 ${task.preceding_tasks})` : '';
        const line = `  [${entry.elapsed_sec}s] ${task.status} ${task.progress ?? 0}%${queue}`;
        if (line !== lastLine) console.log(line);
        lastLine = line;
        if (isTerminal(task.status)) break;
    }
    finishEntry(entry, task);
    console.log(`  → ${task.status}, ${entry.elapsed_sec}s, credits ${task.consumed_credits}`);
    return task;
}

function finishEntry(entry, task) {
    entry.started_at = task.started_at;
    entry.finished_at = task.finished_at;
    entry.expires_at = task.expires_at;
    if (task.task_error) entry.task_error = task.task_error;
    if (entry.full_response) entry.final_response = task;
    saveRun();
}

// 작업 1개 생성 → 완료까지 폴링
async function createAndPoll(label, endpoint, body, { fullResponse, retryOf }) {
    const entry = { label, endpoint, task_id: null, status: 'CREATING', progress: 0, consumed_credits: null, elapsed_sec: null, created_local: now() };
    if (retryOf) entry.retry_of = retryOf;
    if (fullResponse) {
        entry.full_response = true;
        entry.request_body = redactBody(body);
    }
    RUN.tasks.push(entry);
    saveRun();

    console.log(`\n[${label}] POST /${endpoint}${retryOf ? ` (재시도, 이전 ${retryOf})` : ''}`);
    let created;
    try {
        created = await request('POST', `${API}/${endpoint}`, body);
    } catch (e) {
        entry.status = 'CREATE_ERROR';
        entry.error = e.body ?? e.message;
        saveRun();
        throw e;
    }
    entry.task_id = created.json.id;
    if (fullResponse) entry.create_response = created.json;
    saveRun();
    console.log(`  task id: ${entry.task_id}`);
    return { task: await pollTask(entry, created.retryAfter ?? 5), entry };
}

// ---------- resume + 실행 계획 ----------
// 같은 dog/step/route의 이전 실행 중 task_id가 남아 있는 가장 최근 실행
const PREV_RUN = (() => {
    const runs = LOG.runs.filter((r) => r.dog === dog && r.step === step && (r.route ?? null) === (route ?? null));
    return runs.reverse().find((r) => r.tasks?.some((t) => t.task_id)) ?? null;
})();

function prevEntry(label) {
    if (!PREV_RUN) return null;
    const list = PREV_RUN.tasks.filter((t) => t.label === label && t.task_id);
    return list.filter((t) => t.status === 'SUCCEEDED').at(-1) ?? list.at(-1) ?? null;
}

// 각 단계를 무료 조회(GET)로 확인해 계획을 세움:
//   reuse: SUCCEEDED(만료 전) → 요청하지 않음
//   poll : PENDING/IN_PROGRESS → 같은 작업 폴링 (이미 과금됨)
//   new  : 새로 요청. 한 단계가 new면 뒤 단계도 모두 new (입력이 달라지므로)
async function makePlan(stages) {
    const plan = [];
    let broken = !RESUME || !PREV_RUN;
    for (const s of stages) {
        const item = { ...s, mode: 'new', task: null, prev: null, note: '' };
        if (!broken) {
            const prev = prevEntry(s.label);
            if (prev) {
                item.prev = prev;
                try {
                    const task = (await request('GET', `${API}/tasks/${prev.task_id}`)).json;
                    if (task.status === 'SUCCEEDED' && !isExpired(task)) Object.assign(item, { mode: 'reuse', task });
                    else if (!isTerminal(task.status)) Object.assign(item, { mode: 'poll', task });
                    else item.note = `이전 ${prev.task_id}: ${task.status}${isExpired(task) ? ' (만료)' : ''}`;
                } catch (e) {
                    item.note = `이전 ${prev.task_id} 조회 실패 (${e.status ?? e.message})`;
                }
            }
        }
        if (item.mode !== 'reuse') broken = true;
        plan.push(item);
    }
    // 재사용한 rigging check가 riggable=false면 리깅은 하지 않음
    const check = plan.find((p) => p.label === 'rigging-check');
    const rig = plan.find((p) => p.label === 'rigging');
    if (check?.mode === 'reuse' && rig && check.task.output?.riggable !== true) Object.assign(rig, { mode: 'skip', note: 'riggable=false' });
    return plan;
}

async function confirmPlan(plan, balance) {
    const MODE_TEXT = { reuse: '건너뜀 (재사용)', poll: '이어서 폴링', new: '새로 요청', skip: '건너뜀' };
    console.log(`\n실행 계획: ${dog} ${step}${route ? ' ' + route : ''}${RESUME ? ` --resume (${PREV_RUN ? PREV_RUN.run_id : '이전 실행 없음'})` : ''}`);
    let total = 0;
    for (const p of plan) {
        const cost = p.mode === 'new' ? p.cost : 0;
        total += cost;
        const id = p.task?.id ?? '';
        const extra = [p.mode === 'poll' ? '이미 과금됨' : '', p.conditional && p.mode === 'new' ? 'riggable일 때만' : '', p.note].filter(Boolean).join(', ');
        console.log(`  ${MODE_TEXT[p.mode].padEnd(12)} ${p.label.padEnd(18)} ${String(cost).padStart(3)}  ${id}${extra ? `  (${extra})` : ''}`);
    }
    console.log(`  예상 크레딧: 최대 ${total}  (잔액 ${balance})`);
    if (total === 0) {
        console.log('  유료 요청 없음. 확인 없이 진행.');
        return { total, ok: true };
    }
    console.log('  실패한 작업은 환불됨. server_error/timeout/service_unavailable은 같은 요청으로 1회 자동 재시도.');
    if (total > balance) console.log('  ! 잔액이 예상 크레딧보다 적음');
    const rl = readline.createInterface({ input: process.stdin, output: process.stdout });
    const answer = (await rl.question('진행할까요? (y/N): ')).trim().toLowerCase();
    rl.close();
    return { total, ok: answer === 'y' || answer === 'yes' };
}

// 계획된 단계 실행. makeBody는 새로 요청할 때만 호출 (재사용 시 사진 전처리도 건너뜀).
// FAILED가 server_error/timeout/service_unavailable이면 같은 요청으로 1회 재시도.
async function runStage(item, makeBody) {
    const { label, endpoint, fullResponse = false } = item;
    let result = null;
    if (item.mode === 'reuse') {
        const task = item.task;
        console.log(`\n[${label}] 재사용: ${task.id} (이전 실행 ${PREV_RUN.run_id})`);
        const entry = {
            label, endpoint, task_id: task.id, status: task.status, progress: task.progress,
            consumed_credits: 0, original_consumed_credits: task.consumed_credits,
            elapsed_sec: item.prev.elapsed_sec, reused_from: PREV_RUN.run_id, files: item.prev.files,
        };
        if (fullResponse) entry.full_response = true;
        RUN.tasks.push(entry);
        finishEntry(entry, task);
        return { task, entry, reused: true };
    }
    if (item.mode === 'poll') {
        console.log(`\n[${label}] 진행 중이던 작업 이어서 폴링: ${item.task.id}`);
        const entry = { ...item.prev, resumed_from: PREV_RUN.run_id };
        RUN.tasks.push(entry);
        saveRun();
        result = { task: await pollTask(entry, 0), entry };
    }

    let body = null;
    if (!result) {
        body = await makeBody();
        result = await createAndPoll(label, endpoint, body, { fullResponse });
    }
    if (isRetryable(result.task)) {
        console.log(`  ${JSON.stringify(result.task.task_error)} → 자동 1회 재시도`);
        body ??= await makeBody();
        result = await createAndPoll(label, endpoint, body, { fullResponse, retryOf: result.entry.task_id });
    }
    if (result.task.status !== 'SUCCEEDED') {
        throw new Error(`[${label}] ${result.task.status}: ${JSON.stringify(result.task.task_error)}`);
    }
    return { ...result, reused: false };
}

// 재사용한 단계는 파일이 이미 있으면 다시 받지 않음
async function download(url, file, { skipIfExists = false } = {}) {
    const rel = path.relative(HERE, file);
    if (skipIfExists && fs.existsSync(file)) {
        console.log(`  있음: ${rel}`);
        return rel;
    }
    if (!url) {
        console.log(`  (없음) ${rel}`);
        return null;
    }
    for (let attempt = 1; attempt <= 3; attempt++) {
        try {
            const res = await fetch(url, { signal: AbortSignal.timeout(300000) });
            if (!res.ok) throw new Error(`HTTP ${res.status}`);
            fs.mkdirSync(path.dirname(file), { recursive: true });
            const tmp = `${file}.part`;
            fs.writeFileSync(tmp, Buffer.from(await res.arrayBuffer()));
            fs.renameSync(tmp, file);
            console.log(`  저장: ${rel}`);
            return rel;
        } catch (e) {
            console.log(`  다운로드 실패 (${attempt}/3): ${e.message}`);
            if (attempt === 3) throw e;
            await sleep(2000 * attempt);
        }
    }
}

// ---------- 단계 정의 ----------
const stageDef = (label, endpoint, extra = {}) => ({ label, endpoint, cost: COST[label], ...extra });
function stagesFor() {
    if (step === 'step1') return [stageDef('image-to-image', 'image-to-image', { fullResponse: true })];
    const gen = route === 'r1' ? stageDef('image-to-3d', 'image-to-3d') : stageDef('multi-image-to-3d', 'multi-image-to-3d');
    return [
        gen,
        stageDef('remesh', 'remesh'),
        stageDef('rigging-check', 'rigging/check', { fullResponse: true }),
        stageDef('rigging', 'rigging', { conditional: true }),
    ];
}

// ---------- step1: image-to-image (멀티뷰) ----------
async function step1(plan) {
    const photos = dogPhotos(dog);
    RUN.image_model = IMAGE_MODEL;

    const { task, entry, reused } = await runStage(plan[0], async () => {
        console.log('사진:', RUN.photos);
        return {
            ai_model: IMAGE_MODEL,
            prompt: R2_PROMPT,
            reference_image_urls: await Promise.all(photos.map(toDataUri)),
            generate_multi_view: true,
        };
    });

    // 문서상 output.image_urls. 혹시 다른 위치면 final_response로 확인
    const urls = task.output?.image_urls ?? task.image_urls ?? [];
    if (urls.length === 0) console.log('  ! image_urls를 찾지 못함. log.json의 final_response 확인');
    // 실행마다 새 폴더 (r2_images, r2_images_2, r2_images_3 ...). 이전 결과를 덮어쓰지 않음.
    // --resume으로 재사용한 작업이면 그 작업이 저장했던 폴더를 그대로 씀.
    const prevFile = reused ? entry.files?.find(Boolean) : null;
    const dir = prevFile ? path.join(HERE, path.dirname(prevFile)) : nextImagesDir();
    RUN.images_dir = path.relative(HERE, dir);
    console.log(`  저장 폴더: ${RUN.images_dir}`);
    entry.files = [];
    for (let i = 0; i < urls.length; i++) {
        const ext = path.extname(new URL(urls[i]).pathname) || '.png';
        entry.files.push(await download(urls[i], path.join(dir, `view_${i + 1}${ext}`), { skipIfExists: reused }));
    }
    saveRun();
    console.log(`\n이미지 확인 후 진행: node run.js ${dog} step2 r2`);
}

function nextImagesDir() {
    const base = path.join(OUTPUT_DIR, dog, 'r2_images');
    if (!fs.existsSync(base)) return base;
    for (let i = 2; ; i++) {
        const dir = `${base}_${i}`;
        if (!fs.existsSync(dir)) return dir;
    }
}

// step1의 마지막 성공 작업 id
function findStep1TaskId() {
    for (const run of [...LOG.runs].reverse()) {
        if (run.dog !== dog || run.step !== 'step1') continue;
        const t = [...run.tasks].reverse().find((x) => x.label === 'image-to-image' && x.status === 'SUCCEEDED');
        if (t) {
            const f = t.files?.find(Boolean);
            const imagesDir = run.images_dir ?? (f ? path.dirname(f) : '?');
            console.log(`step1 작업: ${t.task_id} (이미지 ${imagesDir}, 실행 ${run.run_id})`);
            return t.task_id;
        }
    }
    throw new Error(`${dog}의 성공한 step1 작업이 log.json에 없음. 먼저 node run.js ${dog} step1`);
}

// ---------- step2: 3D ----------
async function step2(plan) {
    const outDir = path.join(OUTPUT_DIR, dog, route);
    const [genItem, remeshItem, checkItem, rigItem] = plan;
    let gen;
    if (route === 'r1') {
        const full = dogPhotos(dog)[0];
        gen = await runStage(genItem, async () => ({ image_url: await toDataUri(full), ...GEN_OPTIONS }));
    } else if (route === 'r2') {
        const srcId = RUN.input_task_id;
        gen = await runStage(genItem, async () => ({ input_task_id: srcId, ...GEN_OPTIONS }));
    } else {
        const photos = dogPhotos(dog).slice(0, 4);
        gen = await runStage(genItem, async () => {
            console.log('사진:', RUN.photos);
            return { image_urls: await Promise.all(photos.map(toDataUri)), ...GEN_OPTIONS };
        });
    }

    const remesh = await runStage(remeshItem, async () => ({ input_task_id: gen.task.id, ...REMESH_OPTIONS }));
    remesh.entry.files = [await download(remesh.task.output?.model_urls?.glb, path.join(outDir, 'remesh.glb'), { skipIfExists: remesh.reused })];
    saveRun();

    const check = await runStage(checkItem, async () => ({ input_task_id: remesh.task.id }));
    const out = check.task.output ?? check.task.result ?? {};
    check.entry.riggable = out.riggable;
    check.entry.animatable = out.animatable;
    check.entry.animation_type = out.animation_type;
    check.entry.reasons = out.reasons ?? null;
    saveRun();
    console.log(`  riggable=${out.riggable}, animation_type=${out.animation_type}, reasons=${JSON.stringify(out.reasons)}`);

    if (out.riggable !== true) {
        console.log('\nriggable이 아님. 리깅은 건너뜀 (리메시 GLB만 저장됨).');
        RUN.rig_skipped = true;
        saveRun();
        return;
    }
    if (out.animation_type && out.animation_type !== 'quadruped') {
        console.log(`  ! animation_type이 ${out.animation_type}. 그래도 quadruped로 리깅 진행`);
    }

    const rig = await runStage(rigItem, async () => ({
        input_task_id: remesh.task.id,
        animation_type: 'quadruped',
        height_meters: RIG_HEIGHT_METERS,
    }));
    const ro = rig.task.output ?? {};
    rig.entry.files = [
        await download(ro.rigged_character_glb_url, path.join(outDir, 'rigged.glb'), { skipIfExists: rig.reused }),
        await download(ro.basic_animations?.walking_glb_url, path.join(outDir, 'walking.glb'), { skipIfExists: rig.reused }),
    ];
    if (!ro.rigged_character_glb_url) rig.entry.final_response = rig.task; // 위치가 다르면 확인용
    saveRun();
}

// ---------- main ----------
RUN = {
    run_id: `${dog}-${step}${route ? '-' + route : ''}-${Date.now()}`,
    dog, step, route: route ?? null, resume: RESUME, started_local: now(), tasks: [],
};
if (RESUME) RUN.resume_from = PREV_RUN?.run_id ?? null;
else if (PREV_RUN?.tasks.some((t) => t.status === 'SUCCEEDED')) {
    console.log(`참고: 이전 실행(${PREV_RUN.run_id})에 성공한 작업이 있음. 이어가려면 --resume`);
}

// 입력 확인 (요청 전에 실패하도록)
const photosAll = dogPhotos(dog);
if (step === 'step1') {
    if (photosAll.length > 5) throw new Error(`image-to-image 참고 사진은 최대 5장 (현재 ${photosAll.length})`);
    RUN.photos = photosAll.map((p) => path.basename(p));
} else if (route === 'r1') {
    RUN.photos = [path.basename(photosAll[0])];
} else if (route === 'r2') {
    RUN.input_task_id = findStep1TaskId();
} else {
    if (photosAll.length > 4) console.log(`  ! multi-image-to-3d는 최대 4장. 앞 4장만 사용 (${photosAll.length}장 중)`);
    RUN.photos = photosAll.slice(0, 4).map((p) => path.basename(p));
}

const t0 = Date.now();
const before = await getBalance();
console.log(`잔액(전): ${before.balance}`);

const plan = await makePlan(stagesFor());
const { total, ok } = await confirmPlan(plan, before.balance);
if (!ok) {
    console.log('취소함. 유료 요청을 보내지 않았음.');
    process.exit(0);
}
RUN.balance_before = before.balance;
RUN.estimated_credits = total;
RUN.plan = plan.map((p) => ({ label: p.label, mode: p.mode, task_id: p.task?.id ?? null }));
saveRun();

let failed = null;
try {
    if (step === 'step1') await step1(plan);
    else await step2(plan);
} catch (e) {
    failed = e;
    RUN.error = e.message;
}

const after = await getBalance().catch(() => null);
RUN.balance_after = after?.balance ?? null;
RUN.credits_used_by_balance = after ? before.balance - after.balance : null;
RUN.credits_sum_tasks = RUN.tasks.reduce((s, t) => s + (t.consumed_credits ?? 0), 0);
RUN.total_sec = secs(Date.now() - t0);
RUN.finished_local = now();
saveRun();

console.log(`\n잔액(후): ${RUN.balance_after} (차이 ${RUN.credits_used_by_balance}, 이번 실행 작업 합계 ${RUN.credits_sum_tasks})`);
console.log(`전체 ${RUN.total_sec}s, 로그: ${path.relative(HERE, LOG_FILE)}`);
if (failed) {
    console.error('\n실패:', failed.message);
    process.exit(1);
}
