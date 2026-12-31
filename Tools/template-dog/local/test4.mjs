// 시험 4: 기본 틀을 송이 이미지에 맞춰 변형하고 B를 입힌다. 네트워크를 쓰지 않는다.
//   node test4.mjs points            점 확인 그림
//   node test4.mjs morph <이름>       변형 + B. 이름은 morph_tune.json의 항목 (first, refine1, refine2)
//   node test4.mjs shoot <이름...> | measure | leak | sheets
//   node test4.mjs base              변형 전 틀 + 같은 설정의 B
import fs from 'node:fs';
import crypto from 'node:crypto';
import path from 'node:path';
import { spawn } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { BLENDER, TESTS } from '../config.mjs';
import { readGlb, parseGlb, buildGlb, swapBaseColor, changedViews } from '../glb.mjs';

const HERE = path.dirname(fileURLToPath(import.meta.url)), BASE = 'D:\\MLA_results\\20261231_template_local';
export const OUT = path.join(BASE, 'test4_morph');
export const json = (f) => JSON.parse(fs.readFileSync(f, 'utf8'));
export const SONG = TESTS.find((t) => t.id === 1);
const CAMERA = path.join(BASE, 'points', 'test1_template_camera.json');

export function run(exe, args, ok) {
    return new Promise((resolve, reject) => {
        const p = spawn(exe, args, { windowsHide: true }); let out = '';
        p.stdout.on('data', (d) => { out += d; }); p.stderr.on('data', (d) => { out += d; });
        p.on('error', reject);
        p.on('close', (c) => (c === 0 && out.includes(ok) ? resolve(out) : reject(new Error(out.slice(-3000)))));
    });
}
export const blender = (script, job, ok) => run(BLENDER, ['-b', '--factory-startup', '--python-exit-code', '1', '--python', path.join(HERE, script), '--', job], ok);
export const powershell = (file, args, ok) => run('powershell.exe', ['-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', file, ...args], ok);
export const line = (out, word) => out.split(/\r?\n/).filter((l) => l.includes(word)).join('\n');

/** 승인된 시험 1의 점 + 새 얼굴 점 */
export function allPoints(skip = []) {
    const src = json(path.join(HERE, 'points.json')), t = src.tests.find((x) => x.id === 1), more = json(path.join(HERE, 'points_morph.json'));
    return { text: src.text, test: { ...t, title: more.title, shape: more.shape, zoom: more.zoom, front: [...t.front, ...more.front], side: [...t.side, ...more.side].filter((p) => !skip.includes(p[1])) } };
}

async function points() {
    const dir = path.join(OUT, 'points'), p = allPoints(); fs.mkdirSync(dir, { recursive: true });
    for (const v of ['front', 'side', 'back']) fs.copyFileSync(path.join(BASE, 'points', `test1_template_${v}.png`), path.join(dir, `test1_template_${v}.png`));
    const f = path.join(dir, 'points.json');
    fs.writeFileSync(f, JSON.stringify({ text: p.text, tests: [p.test] }));
    await powershell(path.join(HERE, 'draw_points.ps1'), ['-Points', f, '-Dir', dir], 'points_check');
    console.log(`저장: ${path.join(dir, 'test1_points_check.png')}`);
}

/** 정점 위치와 노멀만 바꾼 GLB. 나머지가 틀과 같은지 확인한다 */
function replaceShape(glb, posFile, norFile) {
    const j = structuredClone(glb.json), bin = Buffer.from(glb.bin), at = j.meshes[0].primitives[0].attributes, touched = new Set();
    for (const [i, file] of [[at.POSITION, posFile], [at.NORMAL, norFile]]) {
        const a = j.accessors[i], v = j.bufferViews[a.bufferView], src = fs.readFileSync(file), stride = v.byteStride || 12, o = (v.byteOffset || 0) + (a.byteOffset || 0);
        if (src.length !== a.count * 12) throw new Error('정점 수가 다름');
        const lo = [Infinity, Infinity, Infinity], hi = [-Infinity, -Infinity, -Infinity];
        for (let n = 0; n < a.count; n++) for (let k = 0; k < 3; k++) {
            const x = src.readFloatLE(n * 12 + k * 4); bin.writeFloatLE(x, o + n * stride + k * 4);
            lo[k] = Math.min(lo[k], x); hi[k] = Math.max(hi[k], x);
            for (let b = 0; b < 4; b++) touched.add(o + n * stride + k * 4 + b);
        }
        if (a.min) { a.min = lo; a.max = hi; }
    }
    for (let i = 0; i < bin.length; i++) if (bin[i] !== glb.bin[i] && !touched.has(i)) throw new Error('위치와 노멀 말고 다른 데이터가 바뀜');
    for (const k of ['nodes', 'skins', 'animations', 'meshes', 'bufferViews', 'images']) if (JSON.stringify(j[k]) !== JSON.stringify(glb.json[k])) throw new Error(`${k}가 바뀜`);
    return parseGlb(buildGlb(j, bin));
}

async function paint(dir, glbFile, camera, test) {
    const tune = json(path.join(HERE, 'tune.json')), job = path.join(dir, 'paint_job.json');
    fs.writeFileSync(job, JSON.stringify({ test, glb: glbFile, camera, views: SONG.views, out: path.join(dir, 'color'), tune: { ...tune.all, ...tune.refit, only_B: true } }));
    console.log(line(await blender('paint.py', job, 'PAINT_OK'), 'PAINT_OK'));
    const src = readGlb(glbFile), buf = swapBaseColor(src, fs.readFileSync(path.join(dir, 'color_B.png')), { dropEmissive: true });
    if (changedViews(src, parseGlb(buf)).length) throw new Error('색 그림 말고 다른 데이터가 바뀜');
    fs.writeFileSync(path.join(dir, 'B_walking.glb'), buf);
}

async function morph(name) {
    const tune = json(path.join(HERE, 'morph_tune.json'))[name]; if (!tune) throw new Error(`morph_tune.json에 ${name}이 없음`);
    const dir = path.join(OUT, name), job = path.join(dir, 'morph_job.json'), out = path.join(dir, 'morph'); fs.mkdirSync(dir, { recursive: true });
    fs.writeFileSync(job, JSON.stringify({ glb: SONG.template, camera: CAMERA, test: allPoints(tune.skip).test, views: SONG.views, out, tune }));
    console.log(line(await blender('morph.py', job, 'MORPH_OK'), 'MORPH_OK'));
    const tpl = readGlb(SONG.template), g = replaceShape(tpl, `${out}_pos.f32`, `${out}_nor.f32`), file = path.join(dir, 'shape.glb');
    fs.writeFileSync(file, buildGlb(g.json, g.bin));
    console.log(`[통과] ${name}: 정점 순서, UV, 뼈대, 걷기는 틀과 같고 위치와 노멀만 바뀜`);
    if (!tune.shapeOnly) await paint(dir, file, `${out}_camera.json`, json(`${out}_points.json`));
}

async function base() {
    const dir = path.join(OUT, 'base'); fs.mkdirSync(dir, { recursive: true });
    await paint(dir, SONG.template, CAMERA, allPoints(['귀 뒤 아래']).test);
}

/** 목을 자를 선: 키 = 1, 발바닥 = 0, 네 발 가운데 = 0 단위. foot = 네 발 가운데의 옆 그림 x */
export function neckLine(test, camera) {
    const c = json(camera), k = c.ortho / c.size / (c.hi[2] - c.lo[2]), top = c.size / 2 - (c.hi[2] - c.mid[2]) * c.size / c.ortho, h = 1 / k;
    const p = (n) => test.side.find((x) => x[1] === n)[3], toZ = (y) => 1 - (y - top) / h, toY = (x) => (x - c.size / 2) * k + c.mid[1] / (c.hi[2] - c.lo[2]);
    const t = p('턱과 목 사이'), n = p('목덜미');
    return { throat: [toY(t[0]), toZ(t[1]) - 0.015], nape: [toY(n[0]), toZ(n[1])] };
}

const MODELS = { base: () => [allPoints().test, CAMERA], default: (n) => [json(path.join(OUT, n, 'morph_points.json')), path.join(OUT, n, 'morph_camera.json')] };
const FINAL = 'refine1', KEYS = ['current', 'base', FINAL];
/** 원래 모델은 송이 이미지에서 만들었으므로 목 선도 이미지의 점에서 구한다 */
function currentNeck() {
    const s = allPoints().test.side, p = (n) => s.find((q) => q[1] === n)[2], feet = ['앞발 앞', '앞발 뒤', '뒷발 앞', '뒷발 뒤'].map(p);
    const top = p('머리 위')[1], h = Math.max(...feet.map((q) => q[1])) - top, x0 = (Math.min(...feet.map((q) => q[0])) + Math.max(...feet.map((q) => q[0]))) / 2;
    const at = ([x, y], d) => [(x - x0) / h, 1 - (y - top) / h - d];
    return { throat: at(p('턱과 목 사이'), 0.015), nape: at(p('목덜미'), 0) };
}
const neck = (n) => (n === 'current' ? currentNeck() : neckLine(...(MODELS[n] ?? MODELS.default)(n)));
const glbOf = (n, file = 'B_walking.glb') => (n === 'current' ? SONG.current : path.join(OUT, n, file));

/** 끝난 뒤에만: 원래 모델 표면까지의 거리 */
async function measure() {
    const f = path.join(OUT, 'measure_job.json'), names = ['base', 'first', 'refine1', 'refine2', 'easy_points_only'];
    fs.writeFileSync(f, JSON.stringify({ target: { glb: SONG.current, ...currentNeck() }, base: 'base', camera: CAMERA, out: path.join(OUT, 'measure.json'),
        models: Object.fromEntries(names.map((n) => [n, { glb: n === 'base' ? SONG.template : glbOf(n, 'shape.glb'), ...neck(n) }])) }));
    console.log(line(await blender('test4_measure.py', f, 'MEASURE_OK'), 'MEASURE_OK'));
}

/** 틀의 색을 분홍으로 바꿔도 B가 똑같아야 틀 무늬가 섞이지 않은 것 */
async function leak() {
    const dir = path.join(OUT, FINAL, 'pink_test'), glb = path.join(dir, 'pink.glb'); fs.mkdirSync(dir, { recursive: true });
    fs.writeFileSync(glb, swapBaseColor(readGlb(path.join(OUT, FINAL, 'shape.glb')), fs.readFileSync(path.join(HERE, 'pink.png'))));
    const job = { ...json(path.join(OUT, FINAL, 'paint_job.json')), glb, out: path.join(dir, 'color') }, f = path.join(dir, 'job.json');
    fs.writeFileSync(f, JSON.stringify(job)); await blender('paint.py', f, 'PAINT_OK');
    const same = fs.readFileSync(path.join(dir, 'color_B.png')).equals(fs.readFileSync(path.join(OUT, FINAL, 'color_B.png')));
    console.log(`[${same ? '통과' : '실패'}] 분홍 무늬 틀로 만들어도 B가 똑같음`); if (!same) process.exitCode = 1;
}

function answers() {
    const f = path.join(OUT, 'answer', 'answers.json'); if (fs.existsSync(f)) return json(f).answers;
    const mix = () => { const a = [...KEYS]; for (let i = a.length - 1; i > 0; i--) { const j = crypto.randomInt(i + 1); [a[i], a[j]] = [a[j], a[i]]; } return a; };
    const face = mix(); let body; do body = mix(); while (body.some((k, i) => k === face[i])); // 같은 번호에 같은 모델이 오지 않게
    const named = (a) => Object.fromEntries(a.map((k, i) => [i + 1, k])), out = { face: named(face), body: named(body) };
    fs.mkdirSync(path.dirname(f), { recursive: true });
    fs.writeFileSync(f, JSON.stringify({ 설명: `물어보기 전에는 열지 마세요. current = 원래 모델, base = 변형 전 틀+B, ${FINAL} = 변형한 틀+B`, answers: out }, null, 2));
    return out;
}

async function sheets() {
    const shots = path.join(OUT, 'renders'), shot = (k, v) => path.join(shots, `${k}_${v}.png`), out = [], key = answers(), ph = SONG.photos[0];
    const text = (s, x, y, w, size = 28, center = true) => ({ kind: 'text', text: s, x, y, w, size, center }), image = (file, x, y, w, h, o = {}) => ({ kind: 'image', file, x, y, w, h, ...o });
    const photo = (x, y, w, h, crop = ph.crop) => image(ph.file, x, y, w, h, { rotate: ph.rotate, crop }), NEAR = { crop: [0.1, 0.1, 0.9, 0.9] }, WIDE = { crop: [0.05, 0, 0.95, 1] };
    const V = [['face_front', '얼굴 정면', NEAR], ['face_side', '얼굴 옆', NEAR], ['body_angle', '비스듬한 전신', WIDE], ['back', '뒤', WIDE]], S = 520, X = 330;
    const a = [text('시험 4  송이: 변형한 틀에 B 입히기', 0, 18, X + S * 4, 42)], row = (r, s, sub) => a.push(text(s, 16, 140 + r * S + 190, X - 20, 34, false), text(sub, 16, 140 + r * S + 240, X - 20, 22, false));
    V.forEach(([, n], i) => a.push(text(n, X + i * S, 92, S, 30)));
    row(0, '원본 사진', '옆과 뒤는 사진이 없음');
    a.push(photo(X + 10, 150, S - 20, S - 60, ph.face), image(SONG.views[1], X + S + 10, 150, S - 20, S - 60, { crop: [0.05, 0.06, 0.47, 0.42] }), photo(X + S * 2 + 10, 150, S - 20, S - 60), image(SONG.views[2], X + S * 3 + 10, 150, S - 20, S - 60));
    ['사진', '만든 이미지 (사진 아님)', '사진', '만든 이미지 (사진 아님)'].forEach((s, i) => a.push(text(s, X + i * S, 140 + S - 42, S, 22)));
    [['current', '원래 모델', '새로 만든 모델 e8cf'], ['base', '변형 전 틀 + B', 'SampleDog 모양 그대로'], [FINAL, '변형한 틀 + B', '코드로 변형, 0크레딧']].forEach(([k, n, sub], r) => { row(r + 1, n, sub); V.forEach(([v, , o], i) => a.push(image(shot(k, v), X + i * S + 5, 140 + (r + 1) * S + 5, S - 10, S - 10, o))); });
    out.push({ out: path.join(OUT, 'compare.png'), w: X + S * 4, h: 150 + S * 4, items: a });
    for (const [name, views, opt] of [['face', ['face_front', 'face_side', 'face_angle'], NEAR], ['body', ['body_angle', 'body_side', 'back'], WIDE]]) {
        const Q = 460, W = Q * 3 + 40, b = [text(name === 'face' ? '이 사진과 얼굴이 가장 닮은 강아지는 몇 번인가요?' : '이 사진과 몸 전체가 가장 닮은 강아지는 몇 번인가요?', 0, 26, W, 44), photo(W / 2 - 350, 110, 700, 600, name === 'face' ? ph.face : ph.crop)];
        [1, 2, 3].forEach((n, r) => { const y = 730 + r * (Q + 80); b.push(text(String(n), 0, y, W, 60)); views.forEach((v, i) => b.push(image(shot(key[name][n], v), 20 + i * Q, y + 74, Q, Q, opt))); });
        out.push({ out: path.join(OUT, `question_${name}.png`), w: W, h: 740 + 3 * (Q + 80), items: b });
    }
    const w = [text('걷는 자세 네 개: 변형 전 틀(위)과 변형한 틀(아래)', 0, 18, 1840, 40)], C = 400;
    [['body', '전신', 0.71], ['neck', '목과 귀 뒤', 1], ['front', '앞다리', 1], ['rear', '뒷다리', 1]].reduce((y, [t, n, k]) => {
        const h = Math.round(C * k); w.push(text(n, 10, y + h - 20, 220, 32, false));
        ['base', FINAL].forEach((m, r) => { w.push(text(r ? '변형 후' : '변형 전', 150, y + r * h + h / 2 + (n === '전신' ? -20 : 0) - 60, 90, 20, false)); [0, 1, 2, 3].forEach((i) => w.push(image(shot(m, `walk${i}_${t}`), 240 + i * C + 4, y + r * h + 4, C - 8, h - 8))); });
        return y + h * 2 + 16;
    }, 90);
    out.push({ out: path.join(OUT, 'walk.png'), w: 240 + C * 4, h: 90 + 2 * (284 + 1200) + 70, items: w });
    const spec = path.join(shots, 'sheets.json'); fs.writeFileSync(spec, JSON.stringify({ sheets: out }));
    await powershell(path.join(HERE, '..', 'compose.ps1'), ['-Spec', spec], 'COMPOSE_OK');
    out.forEach((s) => console.log(`저장: ${s.out}`));
}

/** 네 각도와 얼굴 세 각도, 그리고 걷는 자세 */
async function shoot(names) {
    const dir = path.join(OUT, 'renders'); fs.mkdirSync(dir, { recursive: true });
    const job = (mode, n) => { const f = path.join(dir, `${mode}_${n}.json`), c = neck(n), glb = glbOf(n); fs.writeFileSync(f, JSON.stringify({ mode, models: [{ glb, base: SONG.template, prefix: path.join(dir, n), cy: 0, ...c }] })); return f; };
    const outs = await Promise.all(names.flatMap((n) => [blender('test4_render.py', job('views', n), 'T4_OK'), ...(n === 'current' ? [] : [blender('test4_render.py', job('walk', n), 'T4_OK')])]));
    outs.forEach((s) => { const l = line(s, 'WALK'); if (l) console.log(l); });
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
    const [cmd, ...a] = process.argv.slice(2);
    try {
        if (cmd === 'points') await points();
        else if (cmd === 'base') await base();
        else if (cmd === 'measure') await measure();
        else if (cmd === 'leak') await leak();
        else if (cmd === 'sheets') await sheets();
        else if (cmd === 'shoot') await shoot(a);
        else if (cmd === 'morph') await Promise.all(a.map(morph));
        else console.log('node test4.mjs points | base | morph <이름> | shoot <이름> | measure | leak | sheets');
    } catch (e) { console.error(`멈춤: ${e.message}`); process.exitCode = 1; }
}
