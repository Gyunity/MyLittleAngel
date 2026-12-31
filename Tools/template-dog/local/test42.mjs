// 시험 4-2: 러처 틀(ee42)을 닥스훈트 이미지에 맞춰 뼈째 변형하고 B를 입힌다. 네트워크를 쓰지 않는다.
//   node test42.mjs morph <first|refine1> | paint <묶음> <단계...> | shoot ... | measure | sheets
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { TESTS } from '../config.mjs';
import { readGlb, parseGlb, buildGlb, swapBaseColor, changedViews } from '../glb.mjs';
import { blender, json, line, powershell } from './test4.mjs';

const HERE = path.dirname(fileURLToPath(import.meta.url)), BASE = 'D:\\MLA_results\\20261231_template_local';
export const OUT = path.join(BASE, 'test42_dachshund'), DOG = TESTS.find((t) => t.id === 3);
const EASY = { front: ['왼눈', '오른눈', '코', '입', '왼귀 끝', '오른귀 끝'], side: ['눈', '코', '귀 끝'], back: ['왼귀 끝', '오른귀 끝'] };
const PARTS = ['leg', 'length', 'girth', 'muzzle', 'ear'], LEVELS = [0.25, 0.5, 0.75, 1, 1.5, 2];
const PART_LEVELS = { leg: [25, 50, 75, 100, 150], length: [25, 50, 75, 100, 150], girth: [25, 50, 75, 100, 150], muzzle: [25, 50, 75, 100, 200], ear: [25, 50, 75, 100, 200] };
const tplShot = (v) => path.join(BASE, 'points', `test3_template_${v}.png`), CAMERA = path.join(BASE, 'points', 'test3_template_camera.json');

/** 뼈 이름, 개수, 부모, 회전 키, UV, 정점 연결은 그대로인지 확인하며 새 모양과 뼈 위치를 넣는다 */
function apply(glb, base) {
    const j = structuredClone(glb.json), bin = Buffer.from(glb.bin), at = j.meshes[0].primitives[0].attributes, sk = j.skins[0], touched = new Uint8Array(bin.length);
    const put = (i, src) => {
        const a = j.accessors[i], v = j.bufferViews[a.bufferView], o = (v.byteOffset || 0) + (a.byteOffset || 0), w = { VEC3: 3, MAT4: 16 }[a.type];
        if (v.byteStride && v.byteStride !== w * 4) throw new Error('간격이 있는 데이터'); if (src.length !== a.count * w * 4) throw new Error('개수가 다름');
        src.copy(bin, o); touched.fill(1, o, o + src.length);
        if (a.min) { a.min = Array(w).fill(Infinity); a.max = Array(w).fill(-Infinity); for (let n = 0; n < a.count * w; n++) { const x = src.readFloatLE(n * 4); a.min[n % w] = Math.min(a.min[n % w], x); a.max[n % w] = Math.max(a.max[n % w], x); } }
    };
    put(at.POSITION, fs.readFileSync(`${base}_pos.f32`)); put(at.NORMAL, fs.readFileSync(`${base}_nor.f32`)); put(sk.inverseBindMatrices, fs.readFileSync(`${base}_ibm.f32`));
    const rig = json(`${base}_rig.json`), used = new Set();
    for (const n of sk.joints) j.nodes[n].translation = rig.rest[j.nodes[n].name];
    for (const c of j.animations[0].channels) {
        if (c.target.path !== 'translation' || !sk.joints.includes(c.target.node)) continue;
        const i = j.animations[0].samplers[c.sampler].output; if (used.has(i)) throw new Error('이동 키를 함께 쓰는 뼈가 있음'); used.add(i);
        put(i, Buffer.from(Float32Array.from(rig.keys[j.nodes[c.target.node].name].flat()).buffer));
    }
    for (let i = 0; i < bin.length; i++) if (bin[i] !== glb.bin[i] && !touched[i]) throw new Error('바꾸지 않을 데이터가 바뀜');
    const strip = (x) => JSON.stringify(x.nodes.map(({ translation, ...r }) => r)) + JSON.stringify([x.skins, x.animations, x.meshes, x.bufferViews, x.images]);
    if (strip(j) !== strip(glb.json)) throw new Error('뼈 이름이나 구조가 바뀜');
    return parseGlb(buildGlb(j, bin));
}

async function morph(set) {
    const dir = path.join(OUT, set), src = json(path.join(HERE, 'points.json')).tests.find((x) => x.id === 3), tune = json(path.join(HERE, 'morph_tune.json'))[`dachshund_${set === 'parts' ? 'refine1' : set}`]; fs.mkdirSync(dir, { recursive: true });
    const all = (s) => Object.fromEntries([...PARTS, 'fix'].map((p) => [p, s])), stages = { base: {} };
    for (const s of [0.25, 0.5, 0.75, 1]) stages[`all_${s * 100}`] = all(s);
    for (const p of PARTS) for (const s of LEVELS) if (!(p === 'leg' && s > 1.5)) stages[`${p}_${s * 100}`] = { [p]: s };
    if (set === 'parts') for (const p of PARTS) for (let k = 10; k <= (p === 'leg' ? 160 : 300); k += 10) stages[`${p}_${k}`] = { [p]: k / 100 };
    const save = set === 'parts' ? PARTS.flatMap((p) => PART_LEVELS[p].map((k) => `${p}_${k}`)) : ['base', 'all_25', 'all_50', 'all_75', 'all_100', ...PARTS.map((p) => `${p}_100`)], job = path.join(dir, 'job.json');
    fs.writeFileSync(job, JSON.stringify({ glb: DOG.template, camera: CAMERA, tpl: ['front', 'side', 'back'].map(tplShot), views: DOG.views, approved: src, tune, stages, save, out: dir + path.sep,
        points: Object.fromEntries(Object.entries(EASY).map(([v, names]) => [v, src[v].filter((p) => names.includes(p[1]))])) }));
    console.log(line(await blender('morph_rig.py', job, 'RIG_OK'), '').split('\n').filter((l) => /^(RIG_OK|STAGE)/.test(l)).join('\n'));
    const tpl = readGlb(DOG.template);
    for (const n of save) { const g = apply(tpl, path.join(dir, n)); fs.writeFileSync(path.join(dir, `${n}.glb`), buildGlb(g.json, g.bin)); }
    console.log(`[통과] ${save.length}개: 뼈 이름·개수·부모, 회전 키, UV, 정점 순서와 연결은 틀과 같음`);
}

async function paint(set, names) {
    const tune = json(path.join(HERE, 'tune.json')), dir = path.join(OUT, set);
    await Promise.all(names.map(async (n) => {
        const b = path.join(dir, n), job = `${b}_paint.json`;
        fs.writeFileSync(job, JSON.stringify({ test: json(`${b}_points.json`), glb: `${b}.glb`, camera: `${b}_camera.json`, views: DOG.views, out: `${b}_color`, tune: { ...tune.all, ...tune.refit, only_B: true } }));
        console.log(line(await blender('paint.py', job, 'PAINT_OK'), 'PAINT_OK'));
        const src = readGlb(`${b}.glb`), buf = swapBaseColor(src, fs.readFileSync(`${b}_color_B.png`), {});
        if (changedViews(src, parseGlb(buf)).length) throw new Error('색 그림 말고 다른 데이터가 바뀜');
        fs.writeFileSync(`${b}_B.glb`, buf);
    }));
}

/** 목을 자를 선: 키 = 1, 네 발 가운데 = 0 (Blender y는 뒤쪽이 +) */
function neck(set, n) {
    if (n === 'current') {  // 원래 모델은 닥스훈트 이미지에서 만들었으므로 이미지의 점으로
        const l = json(path.join(OUT, set, 'report.json')).landmarks, m = (l['뒷발 뒤'][1][0] + l['앞발 앞'][1][0]) / 2;
        return { throat: [-(l['턱과 목 사이'][1][0] - m), l['턱과 목 사이'][1][1] - 0.03], nape: [-(l['목덜미'][1][0] - m), l['목덜미'][1][1]] };
    }
    const s = json(path.join(OUT, set, `${n}_points.json`)).side, c = json(path.join(OUT, set, `${n}_camera.json`)), h = (c.hi[2] - c.lo[2]) * c.size / c.ortho, top = c.size / 2 - h / 2;
    const p = (k) => s.find((q) => q[1] === k)[3], dir = p('코')[0] > p('엉덩이')[0] ? 1 : -1, m = (p('뒷발 뒤')[0] + p('앞발 앞')[0]) / 2, at = (k, d) => [-(p(k)[0] - m) * dir / h, 1 - (p(k)[1] - top) / h - d];
    return { throat: at('턱과 목 사이', 0.03), nape: at('목덜미', 0) };
}

const markOf = (r) => ({ marks: r.broken.length > 0, foot: r.broken.includes('발') ? r.worst_foot : null });

async function shoot(set, mode, names) {
    const dir = path.join(OUT, set, 'renders'); fs.mkdirSync(dir, { recursive: true });
    const st = json(path.join(OUT, set, 'report.json')).stages;
    await Promise.all(names.map(async (n) => {
        const f = path.join(dir, `${mode}_${n}.json`), glb = n === 'current' ? DOG.current : path.join(OUT, set, `${n}_B.glb`);
        fs.writeFileSync(f, JSON.stringify({ mode, side: 1, models: [{ glb, base: DOG.template, prefix: path.join(dir, n), ...(st[n] ? markOf(st[n]) : {}), ...neck(set, n) }] }));
        const l = line(await blender('test42_render.py', f, 'T42_OK'), 'WALK'); if (l) console.log(l);
    }));
}

/** 부위 하나만 바꾼 틀의 걷는 자세. 색은 러처 그대로 */
async function shootParts() {
    const dir = path.join(OUT, 'parts', 'renders'); fs.mkdirSync(dir, { recursive: true });
    const st = json(path.join(OUT, 'parts', 'report.json')).stages;
    await Promise.all(PARTS.map(async (p) => {
        const f = path.join(dir, `job_${p}.json`);
        fs.writeFileSync(f, JSON.stringify({ mode: 'walk', side: 1, models: PART_LEVELS[p].map((k) => ({ glb: path.join(OUT, 'parts', `${p}_${k}.glb`), base: DOG.template, prefix: path.join(dir, `${p}_${k}`), ...markOf(st[`${p}_${k}`]) })) }));
        await blender('test42_render.py', f, 'T42_OK');
    }));
}

const SET = 'refine1', FINAL = 'all_50', KEYS = ['current', 'base', FINAL];
async function measure() {
    const f = path.join(OUT, 'measure_job.json'), m = (set, n) => ({ glb: path.join(OUT, set, `${n}.glb`), ...neck(set, n) });
    fs.writeFileSync(f, JSON.stringify({ target: { glb: DOG.current, ...neck(SET, 'current') }, base: 'base', camera: CAMERA, labels: path.join(OUT, SET, 'parts.npy'), out: path.join(OUT, 'measure.json'),
        models: { base: m(SET, 'base'), all_50: m(SET, 'all_50'), all_75: m(SET, 'all_75'), all_100: m(SET, 'all_100'), first_all_100: m('first', 'all_100') } }));
    console.log(line(await blender('test4_measure.py', f, 'MEASURE_OK'), 'MEASURE_OK'));
}

function answers() {
    const f = path.join(OUT, 'answer', 'answers.json'); if (fs.existsSync(f)) return json(f).answers;
    const mix = () => { const a = [...KEYS]; for (let i = a.length - 1; i > 0; i--) { const j = crypto.randomInt(i + 1); [a[i], a[j]] = [a[j], a[i]]; } return a; };
    const face = mix(); let body; do body = mix(); while (body.some((k, i) => k === face[i]));
    const named = (a) => Object.fromEntries(a.map((k, i) => [i + 1, k])), out = { face: named(face), body: named(body) };
    fs.mkdirSync(path.dirname(f), { recursive: true });
    fs.writeFileSync(f, JSON.stringify({ 설명: '물어보기 전에는 열지 마세요. current = 원래 모델, base = 변형 전 틀+B, all_50 = 변형한 틀+B (50% 단계)', answers: out }, null, 2));
    return out;
}

async function sheets() {
    const shots = path.join(OUT, SET, 'renders'), shot = (k, v) => path.join(shots, `${k}_${v}.png`), out = [], key = answers(), ph = DOG.photos[0], rep = json(path.join(OUT, SET, 'report.json')).stages, prep = json(path.join(OUT, 'parts', 'report.json'));
    const text = (s, x, y, w, size = 28, center = true) => ({ kind: 'text', text: s, x, y, w, size, center }), image = (file, x, y, w, h, o = {}) => ({ kind: 'image', file, x, y, w, h, ...o });
    const photo = (x, y, w, h, crop) => image(ph.file, x, y, w, h, { rotate: ph.rotate, crop }), WIDE = { crop: [0.06, 0.06, 0.94, 0.94] };
    const V = [['face_front', '얼굴 정면', {}], ['face_side', '얼굴 옆', {}], ['body_angle', '비스듬한 전신', WIDE], ['back', '뒤', WIDE]], S = 520, X = 360;
    const a = [text('시험 4-2  닥스훈트: 러처 틀을 뼈째 변형하고 B 입히기', 0, 18, X + S * 4, 42)], row = (r, s, sub) => a.push(text(s, 16, 140 + r * S + 190, X - 20, 32, false), text(sub, 16, 140 + r * S + 240, X - 20, 21, false));
    V.forEach(([, n], i) => a.push(text(n, X + i * S, 92, S, 30)));
    row(0, '원본 사진', '옆과 뒤는 만든 이미지');
    a.push(photo(X + 10, 150, S - 20, S - 60, ph.face), image(DOG.views[1], X + S + 10, 150, S - 20, S - 60, { crop: [0.6, 0.04, 0.96, 0.48] }), photo(X + S * 2 + 10, 150, S - 20, S - 60, ph.crop), image(DOG.views[2], X + S * 3 + 10, 150, S - 20, S - 60));
    ['사진', '만든 이미지 (사진 아님)', '사진', '만든 이미지 (사진 아님)'].forEach((s, i) => a.push(text(s, X + i * S, 140 + S - 42, S, 22)));
    const rows = [['current', '원래 모델', '새로 만든 모델 8a10'], ['base', '변형 전 틀 + B', '러처 ee42 모양 그대로'], [FINAL, '변형한 틀 + B', '50% 단계 (기준 통과)'], ['all_100', '참고: 100% 단계', '걷기 기준에서 탈락']];
    rows.forEach(([k, n, sub], r) => { row(r + 1, n, sub); V.forEach(([v, , o], i) => a.push(image(shot(k, v), X + i * S + 5, 140 + (r + 1) * S + 5, S - 10, S - 10, o))); });
    a.push(text('얼굴 그림은 머리 크기를 똑같이 맞춰 찍음. 전신 그림은 키를 똑같이 맞춤', 0, 150 + S * 5, X + S * 4, 24));
    out.push({ out: path.join(OUT, 'compare.png'), w: X + S * 4, h: 200 + S * 5, items: a });
    for (const [name, views, opt] of [['face', ['face_front', 'face_side', 'face_angle'], {}], ['body', ['body_angle', 'body_side', 'back'], WIDE]]) {
        const Q = 460, W = Q * 3 + 40, b = [text(name === 'face' ? '이 사진과 얼굴이 가장 닮은 강아지는 몇 번인가요?' : '이 사진과 몸 전체가 가장 닮은 강아지는 몇 번인가요?', 0, 26, W, 44), photo(W / 2 - 450, 110, 900, 600, name === 'face' ? ph.face : ph.crop)];
        [1, 2, 3].forEach((n, r) => { const y = 730 + r * (Q + 80); b.push(text(String(n), 0, y, W, 60)); views.forEach((v, i) => b.push(image(shot(key[name][n], v), 20 + i * Q + 4, y + 74, Q - 8, Q - 8, opt))); });
        out.push({ out: path.join(OUT, `question_${name}.png`), w: W, h: 740 + 3 * (Q + 80), items: b });
    }
    const FOOT = { 'front.L': '왼앞발', 'front.R': '오른앞발', 'rear.L': '왼뒷발', 'rear.R': '오른뒷발' }, why = (r) => (r.broken.length ? `탈락: ${r.broken.map((b) => (b === '발' ? `${FOOT[r.worst_foot.foot]} ${r.worst_foot.off > 0 ? '뜸' : '묻힘'}` : b)).join(', ')}` : '통과'), num = (r) => `접힘 +${r.fold_more_percent}%  발 ${Math.max(r.foot_off_max, r.foot_under)}%`;
    const strip = (title, list, file, dir, C = 420) => {
        const h = Math.round(C * 0.62), w = [text(title, 0, 18, 330 + C * 4, 38), text('망가진 단계에만 표시. 작은 원 = 새로 접힌 곳, 큰 원 = 바닥에서 가장 벗어난 발 (그 순간에 가까운 자세에)', 0, 72, 330 + C * 4, 24)];
        list.forEach(([k, n, r], i) => { const y = 120 + i * h; w.push(text(n, 14, y + h / 2 - 60, 310, 30, false), text(why(r), 14, y + h / 2 - 16, 310, 26, false), text(num(r), 14, y + h / 2 + 22, 310, 20, false)); [0, 1, 2, 3].forEach((q) => w.push(image(path.join(dir, `${k}_walk${q}_body.png`), 330 + q * C, y + 2, C - 4, h - 4))); });
        out.push({ out: path.join(OUT, file), w: 330 + C * 4, h: 130 + list.length * h, items: w });
    };
    strip('걷는 자세 네 개: 모든 부위를 함께 바꾼 단계', [['base', '변형 전'], ['all_25', '25%'], ['all_50', '50%'], ['all_75', '75%'], ['all_100', '100%']].map(([k, n]) => [k, n, rep[k]]), 'walk_stages.png', shots);
    const NAME = { leg: ['다리', '다리'], length: ['몸 길이', '몸 길이'], girth: ['몸통 폭', '몸통 폭'], muzzle: ['주둥이', '주둥이'], ear: ['귀', '귀'] };
    strip('걷는 자세 네 개: 부위 하나만 바꾼 단계', PARTS.flatMap((p) => PART_LEVELS[p].map((k) => { const c = Math.round(prep.change_percent[NAME[p][1]] * k / 100); return [`${p}_${k}`, `${NAME[p][0]} ${c > 0 ? '+' : ''}${c}%`, prep.stages[`${p}_${k}`]]; })), 'walk_parts.png', path.join(OUT, 'parts', 'renders'), 300);
    const D = 400, d = [text('관절 가까이: 변형 전, 50%, 100%', 0, 18, 200 + D * 4, 38)]; let y = 90;
    for (const [t, n] of [['neck', '목과 귀 뒤'], ['front', '앞다리'], ['rear', '뒷다리']]) for (const [k, s] of [['base', '변형 전'], ['all_50', '50%'], ['all_100', '100%']]) { d.push(text(n, 10, y + D / 2 - 40, 190, 26, false), text(s, 10, y + D / 2, 190, 26, false)); [0, 1, 2, 3].forEach((i) => d.push(image(shot(k, `walk${i}_${t}`), 200 + i * D, y, D - 6, D - 6))); y += D; }
    out.push({ out: path.join(OUT, 'walk_joints.png'), w: 200 + D * 4, h: y + 10, items: d });
    const spec = path.join(shots, 'sheets.json'); fs.writeFileSync(spec, JSON.stringify({ sheets: out }));
    await powershell(path.join(HERE, '..', 'compose.ps1'), ['-Spec', spec], 'COMPOSE_OK');
    out.forEach((s) => console.log(`저장: ${s.out}`));
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
    const [cmd, ...a] = process.argv.slice(2);
    try {
        if (cmd === 'morph') await morph(a[0]);
        else if (cmd === 'paint') await paint(a[0], a.slice(1));
        else if (cmd === 'shoot') await shoot(a[0], a[1], a.slice(2));
        else if (cmd === 'parts') { await morph('parts'); await shootParts(); }
        else if (cmd === 'measure') await measure();
        else if (cmd === 'sheets') await sheets();
        else console.log('node test42.mjs morph <묶음> | paint <묶음> <단계...>');
    } catch (e) { console.error(`멈춤: ${e.message}`); process.exitCode = 1; }
}
