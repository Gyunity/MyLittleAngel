// 지금 방식으로 만든 그 강아지의 모델을 틀로 써서 A, B, C를 다시 입힌다. 전 장부와 전 결과는 읽기만 한다.
//   node refit.mjs points | paint [song|dachshund] | survey        무료, 이 PC에서만
//   node refit.mjs check | resume                                  무료, Meshy 조회만
//   node refit.mjs send --dog song --pay                           유료 10크레딧 (한 마리, 한 번)
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { spawn } from 'node:child_process';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { API_BASE, BLENDER, CREDITS_PER_TEST, OUT_DIR as OLD_A, ROOT, TESTS } from '../config.mjs';
import { readGlb, parseGlb, swapBaseColor, changedViews } from '../glb.mjs';
import { MeshyClient, Ledger, readKey } from '../meshy.mjs';
import { Flow } from '../flow.mjs';

const HERE = path.dirname(fileURLToPath(import.meta.url)), BASE = 'D:\\MLA_results\\20261231_template_local';
export const OUT = path.join(BASE, 'refit'), A_OUT = path.join(OUT, 'A');
const POINTS = path.join(HERE, 'points_refit.json'), MAX_TOTAL = 20;
const json = (f) => JSON.parse(fs.readFileSync(f, 'utf8'));

// side: 원본 사진의 강아지가 보는 쪽 (1 = 왼쪽, -1 = 오른쪽)
export const DOGS = [['song', 1, 1, '송이'], ['dachshund', 3, -1, '닥스훈트']].map(([name, from, side, ko], i) => {
    const t = TESTS.find((x) => x.id === from);
    return { ...t, id: i + 1, from, name, side, ko, dir: name, title: `${ko} (틀 ${t.currentName})`, template: t.current };
});

function run(exe, args, ok) {
    return new Promise((resolve, reject) => {
        const p = spawn(exe, args, { windowsHide: true }); let out = '';
        p.stdout.on('data', (d) => { out += d; }); p.stderr.on('data', (d) => { out += d; });
        p.on('error', reject);
        p.on('close', (c) => (c === 0 && out.includes(ok) ? resolve(out.split(/\r?\n/).find((l) => l.includes(ok))) : reject(new Error(out.slice(-2500)))));
    });
}
const blender = (script, job, ok) => run(BLENDER, ['-b', '--factory-startup', '--python-exit-code', '1', '--python', path.join(HERE, script), '--', job], ok);
const powershell = (file, args, ok) => run('powershell.exe', ['-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', file, ...args], ok);

// ---------- A: 전의 안전 규칙에 이번 한도를 얹음 ----------
export class RefitFlow extends Flow {
    constructor(o) { super(o); this.oldIds = o.oldIds; }

    blocked(t) {
        const all = this.ledger.entries(), mine = this.ledger.get(t.id), first = this.ledger.get(1);
        if (mine) return `이미 보낸 기록이 있음 (${mine.state}). 같은 강아지는 다시 보내지 않음`;
        if (all.reduce((s, e) => s + (e.credits ?? CREDITS_PER_TEST), 0) + CREDITS_PER_TEST > MAX_TOTAL) return `합계 한도 ${MAX_TOTAL}크레딧을 넘게 됨`;
        if (t.id === 1) return null;
        if (first?.state !== 'SUCCEEDED') return `송이를 먼저 끝내야 함 (${first?.state ?? '아직 안 보냄'})`;
        if (first.credits !== CREDITS_PER_TEST) return `송이의 실제 차감이 ${first.credits ?? '확인 안 됨'} (예상 ${CREDITS_PER_TEST})`;
        return first.uv?.ok ? null : '송이의 UV 확인을 통과하지 못함';
    }

    async strangers() { return (await super.strangers()).filter((x) => !this.oldIds.has(x.id)); }

    async check() {
        this.log('무료 확인: Meshy에는 잔액과 작업 목록만 조회하고, 파일은 보내지 않습니다.\n');
        for (const t of this.tests) {
            const p = this.prepare(t), r = this.request(t);
            this.log(`■ ${t.title}\n  보낼 틀: 삼각형 ${p.tris}, 정점 ${p.verts}, 원래 색 그림·뼈대·걷기 없음, UV 그대로`);
            for (const f of r.files) this.log(`  ${f.role}: ${f.file} (${Math.round(f.size / 1e3)}KB${f.note ? `, ${f.note}` : ''})`);
            this.log(`  설정: ${JSON.stringify(r.options)}\n  예상 ${CREDITS_PER_TEST}크레딧, 상태: ${this.blocked(t) ?? '보낼 수 있음'}\n`);
        }
        const balance = await this.client.balance(), others = await this.strangers();
        const left = this.tests.filter((t) => !this.ledger.get(t.id)).length * CREDITS_PER_TEST;
        this.log(`지금 잔액 ${balance}, 남은 요청 ${left}크레딧 (합계 한도 ${MAX_TOTAL}), 끝난 뒤 예상 잔액 ${balance - left}`);
        if (others.length) this.log(`! 장부에 없는 Retexture 작업 ${others.length}개가 있어 보내기가 막힙니다.`);
        this.log('확인 끝. 유료 요청은 보내지 않았습니다.');
    }
}

// ---------- 무료 ----------
async function points() {
    const dir = path.join(OUT, 'points');
    console.log(await powershell(path.join(HERE, 'draw_points.ps1'), ['-Points', POINTS, '-Dir', dir], 'test3_points_check'));
}

/** 색 그림을 만든다. fake: 틀의 색 그림을 분홍으로 바꿔도 결과가 같은지 볼 때 쓴다 */
async function paint(dogs) {
    const tune = json(path.join(HERE, 'tune.json')), pts = json(POINTS).tests;
    const pink = fs.readFileSync(path.join(HERE, 'pink.png'));
    // C만 다른 설정을 쓰는 강아지는 C를 따로 한 번 더 계산한다 (tune.json의 refit_이름_C, null = 그 설정을 뺌)
    const own = (d) => tune[`refit_${d.name}_C`], runs = dogs.flatMap((d) => [false, true].flatMap((fake) => (own(d) ? [[d, fake, false], [d, fake, true]] : [[d, fake, false]])));
    const workOf = (d, fake) => (fake ? path.join(OUT, d.name, 'pink_test') : path.join(OUT, d.name));
    await Promise.all(runs.map(async ([d, fake, onlyC]) => {
        const work = onlyC ? path.join(workOf(d, fake), 'only_C') : workOf(d, fake); fs.mkdirSync(work, { recursive: true });
        const set = { ...tune.all, ...tune.refit, ...(onlyC ? own(d) : {}) };
        const tpl = readGlb(d.template), job = path.join(work, 'job.json');
        let glb = d.template;
        if (fake) { glb = path.join(work, 'pink.glb'); fs.writeFileSync(glb, swapBaseColor(tpl, pink)); }
        fs.writeFileSync(job, JSON.stringify({
            test: pts.find((p) => p.name === d.name), glb, camera: path.join(OUT, 'points', `test${d.from}_template_camera.json`),
            views: d.views, out: path.join(work, 'color'), tune: Object.fromEntries(Object.entries(set).filter(([, v]) => v !== null)),
        }));
        const line = await blender('paint.py', job, 'PAINT_OK');
        if (!fake) console.log(line);
    }));
    for (const d of dogs) {
        if (own(d)) for (const fake of [false, true]) fs.copyFileSync(path.join(workOf(d, fake), 'only_C', 'color_C.png'), path.join(workOf(d, fake), 'color_C.png'));
        const dir = workOf(d, false), tpl = readGlb(d.template);
        for (const k of ['B', 'C']) {
            const buf = swapBaseColor(tpl, fs.readFileSync(path.join(dir, `color_${k}.png`))), g = parseGlb(buf), bad = changedViews(tpl, g);
            if (bad.length || g.json.skins?.length !== 1 || g.json.animations?.length !== 1) throw new Error(`${d.ko} ${k}: 뼈대나 걷기가 바뀜 ${bad}`);
            fs.writeFileSync(path.join(dir, `${k}_walking.glb`), buf);
        }
        console.log(`[통과] ${d.ko} B, C: 색 그림만 바뀌고 뼈대·걷기·정점은 틀과 같음`);
    }
    const sha = (f) => crypto.createHash('sha256').update(fs.readFileSync(f)).digest('hex');
    for (const d of dogs) for (const k of ['B', 'C']) {
        const dir = path.join(OUT, d.name), same = sha(path.join(dir, `color_${k}.png`)) === sha(path.join(dir, 'pink_test', `color_${k}.png`));
        if (!same) throw new Error(`${d.ko} ${k}: 틀의 원래 색이 결과에 섞임`);
        console.log(`[통과] ${d.ko} ${k}: 틀의 색을 분홍으로 바꿔도 결과가 똑같음 (원래 무늬가 안 섞임)`);
    }
}

// ---------- 설문 그림 ----------
const modelsOf = (d) => ({ current: d.current, A: path.join(A_OUT, d.dir, 'walking.glb'), B: path.join(OUT, d.name, 'B_walking.glb'), C: path.join(OUT, d.name, 'C_walking.glb') });

/** 있는 모델만 같은 조건으로 찍는다 */
async function shoot(dogs) {
    const shots = path.join(OUT, 'renders'); fs.mkdirSync(shots, { recursive: true });
    await Promise.all(dogs.map(async (d) => {
        const job = path.join(shots, `${d.name}.json`), m = Object.entries(modelsOf(d)).filter(([, f]) => fs.existsSync(f));
        fs.writeFileSync(job, JSON.stringify({ side: d.side, onlyNormalOff: true, models: m.map(([k, glb]) => ({ glb, prefix: path.join(shots, `${d.name}_${k}`) })) }));
        await blender('survey.py', job, 'SURVEY_OK');
        console.log(`[통과] ${d.ko}: ${m.map(([k]) => k).join(', ')}의 윤곽과 재질 조건이 모두 같음`);
    }));
    return (d, k, v) => path.join(shots, `${d.name}_${k}_${v}.png`);
}

function answers() {
    const file = path.join(BASE, 'survey_answer', 'answers_v2.json');
    if (fs.existsSync(file)) return json(file).answers;
    const old = json(path.join(BASE, 'survey_answer', 'answers.json')).answers, out = {};
    const shuffle = () => { const a = ['current', 'A', 'B', 'C']; for (let i = 3; i > 0; i--) { const j = crypto.randomInt(i + 1); [a[i], a[j]] = [a[j], a[i]]; } return a; };
    const seen = new Set();
    for (const d of DOGS) {
        let a; do a = shuffle(); while (seen.has(String(a)) || a.filter((k) => k !== 'current').join() === Object.values(old[d.name]).join());
        seen.add(String(a)); out[d.name] = Object.fromEntries(a.map((k, i) => [i + 1, k]));
    }
    fs.writeFileSync(file, JSON.stringify({ 설명: 'current = 원래 모델(지금 방식), A = Meshy 무늬, B = 비추기, C = 색만', answers: out }, null, 2), { flag: 'wx' });
    return out;
}

async function survey() {
    for (const d of DOGS) for (const [k, f] of Object.entries(modelsOf(d))) if (!fs.existsSync(f)) throw new Error(`${d.ko} ${k} 모델이 아직 없습니다: ${f}`);
    const shot = await shoot(DOGS), key = answers(), W = 1440, FACE = 800, BW = 600, BH = 400, top = 150 + 960 + 40, block = 120 + FACE + 40;
    const text = (s, y, size) => ({ kind: 'text', text: s, x: 0, y, w: W, size, center: true });
    const sheets = DOGS.map((d) => {
        const p = d.photos[0], items = [text('이 사진과 가장 닮은 강아지는 몇 번인가요?', 36, 60), { kind: 'image', file: p.file, x: 20, y: 150, w: W - 40, h: 960, rotate: p.rotate, crop: p.crop }];
        for (let n = 1; n <= 4; n++) {
            const y = top + (n - 1) * block, s = (v) => shot(d, key[d.name][n], v);
            items.push(text(String(n), y, 90), { kind: 'image', file: s('face'), x: 10, y: y + 120, w: FACE, h: FACE },
                { kind: 'image', file: s('angle'), x: W - BW - 15, y: y + 120, w: BW, h: BH }, { kind: 'image', file: s('side'), x: W - BW - 15, y: y + 120 + BH, w: BW, h: BH });
        }
        return { out: path.join(BASE, 'survey', `${d.name}_v2.png`), w: W, h: top + 4 * block, items };
    });
    const spec = path.join(OUT, 'renders', 'sheets.json');
    fs.writeFileSync(spec, JSON.stringify({ sheets }));
    await powershell(path.join(HERE, '..', 'compose.ps1'), ['-Spec', spec], 'COMPOSE_OK');
    fs.rmSync(spec);
    sheets.forEach((s) => console.log(`저장: ${s.out} (${s.w}x${s.h})`));
}

async function main() {
    const [cmd = 'check', ...rest] = process.argv.slice(2), named = DOGS.filter((d) => rest.includes(d.name)), dogs = named.length ? named : DOGS;
    if (cmd === 'points') return points();
    if (cmd === 'paint') return paint(dogs);
    if (cmd === 'shoot') return void await shoot(dogs);
    if (cmd === 'survey') return survey();
    if (!['check', 'send', 'resume'].includes(cmd)) throw new Error('명령은 points, paint, shoot, survey, check, send, resume 중 하나입니다');
    if (cmd === 'send' && (named.length !== 1 || !rest.includes('--pay'))) throw new Error('유료 요청은 "send --dog song --pay"처럼 한 마리만 적어야 보냅니다');
    fs.mkdirSync(A_OUT, { recursive: true });
    const oldIds = new Set(Object.values(json(path.join(OLD_A, 'ledger.json')).tests).map((e) => e.taskId));
    const ledger = new Ledger(A_OUT), client = new MeshyClient({ apiBase: API_BASE, key: readKey(path.join(ROOT, '.env')) });
    const flow = new RefitFlow({ tests: DOGS, outDir: A_OUT, client, ledger, oldIds });
    if (cmd === 'check') await flow.check();
    if (cmd === 'send') await ledger.locked(() => flow.send(named[0].id, true));
    if (cmd === 'resume') await ledger.locked(() => flow.resume());
}

if (import.meta.url === pathToFileURL(process.argv[1]).href) main().catch((e) => { console.error(`멈춤: ${e.message}`); process.exitCode = 1; });
