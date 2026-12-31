// 시험 4-2: 러처 틀(ee42)을 닥스훈트 이미지에 맞춰 뼈째 변형하고 B를 입힌다. 네트워크를 쓰지 않는다.
//   node test42.mjs morph <first|refine1> | paint <묶음> <단계...> | shoot ... | measure | sheets
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { TESTS } from '../config.mjs';
import { readGlb, parseGlb, buildGlb, swapBaseColor, changedViews } from '../glb.mjs';
import { blender, json, line } from './test4.mjs';

const HERE = path.dirname(fileURLToPath(import.meta.url)), BASE = 'D:\\MLA_results\\20261231_template_local';
export const OUT = path.join(BASE, 'test42_dachshund'), DOG = TESTS.find((t) => t.id === 3);
const EASY = { front: ['왼눈', '오른눈', '코', '입', '왼귀 끝', '오른귀 끝'], side: ['눈', '코', '귀 끝'], back: ['왼귀 끝', '오른귀 끝'] };
const PARTS = ['leg', 'length', 'girth', 'muzzle', 'ear'], LEVELS = [0.25, 0.5, 0.75, 1, 1.5, 2];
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
    const dir = path.join(OUT, set), src = json(path.join(HERE, 'points.json')).tests.find((x) => x.id === 3), tune = json(path.join(HERE, 'morph_tune.json'))[`dachshund_${set}`]; fs.mkdirSync(dir, { recursive: true });
    const all = (s) => Object.fromEntries([...PARTS, 'fix'].map((p) => [p, s])), stages = { base: {} };
    for (const s of [0.25, 0.5, 0.75, 1]) stages[`all_${s * 100}`] = all(s);
    for (const p of PARTS) for (const s of LEVELS) if (!(p === 'leg' && s > 1.5)) stages[`${p}_${s * 100}`] = { [p]: s };
    const save = ['base', 'all_25', 'all_50', 'all_75', 'all_100', ...PARTS.map((p) => `${p}_100`)], job = path.join(dir, 'job.json');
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

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
    const [cmd, ...a] = process.argv.slice(2);
    try {
        if (cmd === 'morph') await morph(a[0]);
        else if (cmd === 'paint') await paint(a[0], a.slice(1));
        else console.log('node test42.mjs morph <묶음> | paint <묶음> <단계...>');
    } catch (e) { console.error(`멈춤: ${e.message}`); process.exitCode = 1; }
}
