// B(비추기)와 C(색만)를 만들고 네 가지 방법을 비교한다. 네트워크를 쓰지 않으며 A의 폴더와 장부는 읽기만 한다.
//   node make.mjs paint [시험 번호...]   색 그림과 GLB
//   node make.mjs sheets                비교 그림과 이름을 가린 그림
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { spawn } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { BLENDER, OUT_DIR as A_DIR, TESTS } from '../config.mjs';
import { readGlb, parseGlb, swapBaseColor, changedViews } from '../glb.mjs';

const HERE = path.dirname(fileURLToPath(import.meta.url)), OUT = 'D:\\MLA_results\\20261231_template_local';
const POINTS = JSON.parse(fs.readFileSync(path.join(HERE, 'points.json'), 'utf8')).tests;
// 다듬은 값. 시험 1만 따로 맞춤
const TUNE = JSON.parse(fs.readFileSync(path.join(HERE, 'tune.json'), 'utf8'));
const dirOf = (t) => path.join(OUT, t.dir), json = (f) => JSON.parse(fs.readFileSync(f, 'utf8'));

function run(exe, args, ok) {
    return new Promise((resolve, reject) => {
        const p = spawn(exe, args, { windowsHide: true }); let out = '';
        p.stdout.on('data', (d) => { out += d; }); p.stderr.on('data', (d) => { out += d; });
        p.on('error', reject);
        p.on('close', (c) => (c === 0 && out.includes(ok) ? resolve(out.split(/\r?\n/).find((l) => l.includes(ok))) : reject(new Error(out.slice(-2500)))));
    });
}
const blender = (script, job, ok) => run(BLENDER, ['-b', '--factory-startup', '--python-exit-code', '1', '--python', script, '--', job], ok);

async function paint(tests) {
    await Promise.all(tests.map(async (t) => {
        const dir = dirOf(t); fs.mkdirSync(dir, { recursive: true });
        const job = path.join(dir, 'job.json');
        fs.writeFileSync(job, JSON.stringify({
            test: POINTS.find((p) => p.id === t.id), glb: t.template, camera: path.join(OUT, 'points', `test${t.id}_template_camera.json`),
            views: t.views, out: path.join(dir, 'color'), tune: { ...TUNE.all, ...TUNE[t.id] },
        }));
        console.log(await blender(path.join(HERE, 'paint.py'), job, 'PAINT_OK'));
        const tpl = readGlb(t.template), glow = tpl.json.materials.some((m) => m.emissiveTexture);
        for (const k of ['B', 'C']) {
            const start = performance.now(), buf = swapBaseColor(tpl, fs.readFileSync(path.join(dir, `color_${k}.png`)), { dropEmissive: glow }), g = parseGlb(buf);
            const bad = changedViews(tpl, g);
            if (bad.length || g.json.skins?.length !== 1 || g.json.animations?.length !== 1) throw new Error(`시험 ${t.id} ${k}: 뼈대나 걷기가 바뀜 ${bad}`);
            fs.writeFileSync(path.join(dir, `${k}_walking.glb`), buf);
            console.log(`[통과] 시험 ${t.id} ${k}: 그림만 바뀌고 뼈대·걷기·정점은 틀과 같음 (${Math.round(performance.now() - start)}ms)`);
        }
    }));
}

// ---------- 비용과 시간 ----------
const mmss = (s) => (s >= 60 ? `${Math.floor(s / 60)}분 ${Math.round(s % 60)}초` : `${Math.round(s)}초`);
const KEEP_MS = 3 * 86400_000; // Meshy의 expiresAt = 끝난 시각 + 3일

function costs(t) {
    const job = json(path.join(path.dirname(t.views[0]), '..', 'job.json')), st = job.stages;
    const sec = (s) => (s?.expiresAt && s?.postSentUtcMs ? (s.expiresAt - KEEP_MS - s.postSentUtcMs) / 1000 : 0);
    const used = Object.values(st).filter((s) => s.status === 'SUCCEEDED');
    const extra = ['tail-fix', 'tail-fix-2'].map((k) => st[k]).filter((s) => s?.status === 'SUCCEEDED');
    // A·B·C도 꼬리를 고친 이미지를 썼으므로 그 비용과 시간을 똑같이 넣는다
    const img = [st['image-to-image'], ...extra].reduce((s, x) => s + sec(x), 0), ic = 6 + extra.length * 6, il = extra.length ? `이미지 ${ic}(꼬리 고침 ${ic - 6} 포함)` : '이미지 6';
    const e = json(path.join(A_DIR, 'ledger.json')).tests[t.id], done = fs.statSync(path.join(A_DIR, t.dir, 'result.glb')).mtimeMs;
    const p = json(path.join(dirOf(t), 'color_paint.json'));
    const now = { credits: used.reduce((s, x) => s + (x.consumedCredits ?? 0), 0), sec: used.reduce((s, x) => s + sec(x), 0) };
    const rigged = st.rig?.status === 'SUCCEEDED';
    return {
        current: { credits: now.credits + (rigged ? 0 : 5), text: `${mmss(now.sec)}${rigged ? '' : ' + 리깅'}`, note: extra.length ? `꼬리 이미지 다시 만들기 ${extra.length * 6} 포함` : '' },
        A: { credits: ic + e.credits, text: mmss(img + (done - e.sentAt) / 1000), note: `${il} + 무늬 ${e.credits}` },
        B: { credits: ic, text: mmss(img + p.prep_sec + p.b_sec), note: `${il} + 무료 (계산 ${mmss(p.prep_sec + p.b_sec)})` },
        C: { credits: ic, text: mmss(img + p.prep_sec + p.c_sec), note: `${il} + 무료 (계산 ${mmss(p.prep_sec + p.c_sec)})` },
    };
}

// ---------- 그림 ----------
const NAMES = { current: '지금 방식', A: 'A  Meshy 무늬', B: 'B  비추기', C: 'C  색만' }, KEYS = Object.keys(NAMES), MARK = ['가', '나', '다', '라'];

function answers() {
    const f = path.join(OUT, 'blind_answer', 'answers.json');
    if (fs.existsSync(f)) return json(f).answers;
    const shuffle = () => { const a = [...KEYS]; for (let i = a.length - 1; i > 0; i--) { const j = crypto.randomInt(i + 1); [a[i], a[j]] = [a[j], a[i]]; } return a; };
    let all; do all = TESTS.map(shuffle); while (new Set(all.map(String)).size < all.length);
    const out = Object.fromEntries(TESTS.map((t, i) => [t.id, Object.fromEntries(MARK.map((m, k) => [m, all[i][k]]))]));
    fs.mkdirSync(path.dirname(f), { recursive: true });
    fs.writeFileSync(f, JSON.stringify({ 설명: '물어보기 전에는 열지 마세요. current = 지금 방식', answers: out }, null, 2));
    return out;
}

async function sheets() {
    const shots = path.join(OUT, 'renders'); fs.mkdirSync(shots, { recursive: true });
    const model = (t, k) => ({ current: t.current, A: path.join(A_DIR, t.dir, 'walking.glb'), B: path.join(dirOf(t), 'B_walking.glb'), C: path.join(dirOf(t), 'C_walking.glb') })[k];
    const shot = (t, k, v) => path.join(shots, `test${t.id}_${k}_${v}.png`);
    await Promise.all(TESTS.map((t) => {
        const job = path.join(shots, `job${t.id}.json`);
        fs.writeFileSync(job, JSON.stringify({ size: 900, models: KEYS.map((k) => ({ glb: model(t, k), prefix: path.join(shots, `test${t.id}_${k}`) })) }));
        return blender(path.join(HERE, '..', 'compare.py'), job, 'RENDER_OK');
    }));
    const text = (s, x, y, w, size = 28, center = true) => ({ kind: 'text', text: s, x, y, w, size, center });
    const image = (file, x, y, w, h, extra = {}) => ({ kind: 'image', file, x, y, w, h, ...extra });
    const out = [], key = answers(), VIEW = { front: '정면', side: '옆', back: '뒤', face: '얼굴' };
    for (const d of ['compare4', 'blind4']) fs.mkdirSync(path.join(OUT, d), { recursive: true });
    for (const t of TESTS) {
        const c = costs(t), S = 460, X = 470, W = X + S * 4, TOP = 560, a = [text(t.title + (t.id === 1 ? '  (닮음 판단용)' : '  (무늬 옮기기 확인용)'), 0, 16, W, 40)];
        const top = [...t.photos.map((p) => [p.file, { rotate: p.rotate, crop: p.crop }]), ...t.views.map((f) => [f, {}])], tw = W / top.length;
        top.forEach(([f, o], i) => a.push(image(f, i * tw + 8, 116, tw - 16, 370, o), text(i < t.photos.length ? '원본 사진' : `A·B·C가 쓴 이미지 (${['정면', '옆', '뒤'][i - t.photos.length]})`, i * tw, 74, tw, 24)));
        Object.entries(VIEW).forEach(([, n], i) => a.push(text(n, X + i * S, TOP - 50, S)));
        KEYS.forEach((k, r) => {
            const y = TOP + r * S;
            a.push(text(NAMES[k] + (k === 'current' ? ` (${t.currentName})` : ''), 20, y + 110, X - 20, 36, false), text(`비용 ${c[k].credits}크레딧`, 20, y + 175, X - 20, 30, false),
                text(c[k].note, 20, y + 218, X - 20, 21, false), text(`시간 ${c[k].text}`, 20, y + 265, X - 20, 28, false));
            Object.keys(VIEW).forEach((v, i) => a.push(image(shot(t, k, v), X + i * S + 5, y + 5, S - 10, S - 10)));
        });
        a.push(text('시간은 Meshy와 PC가 일한 시간만 더한 것. 확인을 기다린 시간과 B·C의 점 찍기는 뺌. 이미지 비용은 네 방법 모두에 들어 있음', 0, TOP + 4 * S + 12, W, 24));
        out.push({ out: path.join(OUT, 'compare4', `test${t.id}_compare4.png`), w: W, h: TOP + 4 * S + 60, items: a });

        const Q = 330, GAP = 40, BW = Q * 8 / 2 + GAP * 3, b = [text('어느 쪽이 이 사진의 강아지 같아요?', 0, 20, BW, 44)], pw = 560, px = (BW - pw * t.photos.length) / 2;
        t.photos.forEach((p, i) => b.push(image(p.file, px + i * pw + 10, 100, pw - 20, 480, { rotate: p.rotate, crop: p.crop })));
        MARK.forEach((m, n) => {
            const x = GAP + (n % 2) * (Q * 2 + GAP), y = 600 + Math.floor(n / 2) * (Q * 2 + 100);
            b.push(text(m, x, y, Q * 2, 54));
            Object.keys(VIEW).forEach((v, i) => b.push(image(shot(t, key[t.id][m], v), x + (i % 2) * Q + 4, y + 86 + Math.floor(i / 2) * Q, Q - 8, Q - 8)));
        });
        out.push({ out: path.join(OUT, 'blind4', `question${t.id}.png`), w: BW, h: 600 + 2 * (Q * 2 + 100) + 20, items: b });
    }
    const spec = path.join(shots, 'sheets.json');
    fs.writeFileSync(spec, JSON.stringify({ sheets: out }));
    await run('powershell.exe', ['-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', path.join(HERE, '..', 'compose.ps1'), '-Spec', spec], 'COMPOSE_OK');
    fs.rmSync(spec);
    out.forEach((s) => console.log(`저장: ${s.out}`));
    for (const t of TESTS) console.log(`시험 ${t.id}`, JSON.stringify(costs(t)));
}

const [cmd, ...ids] = process.argv.slice(2);
if (cmd === 'paint') await paint(TESTS.filter((t) => !ids.length || ids.includes(String(t.id))));
else if (cmd === 'sheets') await sheets();
else console.log('node make.mjs paint [시험 번호...] | sheets');
