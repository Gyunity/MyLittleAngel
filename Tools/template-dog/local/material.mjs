// 변형한 송이(시험 4 refine1)의 재질을 원래 송이(e8cf)에 맞춘 앱 확인용 GLB. 네트워크를 쓰지 않고 원래 파일은 읽기만 한다.
//   node material.mjs measure   재질 비교 (app/material_compare.json)
//   node material.mjs make      songi_flat.glb (요철 없음), songi_bump.glb (B 무늬에서 만든 약한 요철)
//   node material.mjs smooth    songi_smooth.glb (songi_flat + 부드러운 면 음영)
//   node material.mjs render   확인 그림
import fs from 'node:fs';
import path from 'node:path';
import { buildGlb, parseGlb, readGlb, readMesh } from '../glb.mjs';
import { OUT, SONG, blender, json, line } from './test4.mjs';

const DIR = path.join(OUT, 'app'), WORK = path.join(DIR, 'work'), SRC = path.join(OUT, 'refine1', 'B_walking.glb');
const FILES = { e8cf: SONG.current, SampleDog: SONG.template, refine1: SRC };
const REPORT = path.join(DIR, 'material_compare.json'), FLAT = path.join(DIR, 'songi_flat.glb'), BUMP = path.join(DIR, 'songi_bump.glb'), SMOOTH = path.join(DIR, 'songi_smooth.glb');
const BUMP_RATIO = 0.5; // e8cf 요철의 평균 기울기에 대한 비율
fs.mkdirSync(WORK, { recursive: true });

const job = (name, data) => { const f = path.join(WORK, `${name}.json`); fs.writeFileSync(f, JSON.stringify(data)); return f; };
const cut = (g, v) => g.bin.subarray(v.byteOffset || 0, (v.byteOffset || 0) + v.byteLength);

/** 메시와 그림을 풀어 놓고, 파일에 적힌 재질 값도 읽는다 (비어 있으면 glTF 기본값) */
function unpack(name, file) {
    const g = readGlb(file), m = g.json.materials[0], p = m.pbrMetallicRoughness ?? {}, mesh = readMesh(g), out = { images: {} };
    for (const k of ['pos', 'uv', 'idx', 'nor']) { out[k] = path.join(WORK, `${name}.${k}`); fs.writeFileSync(out[k], Buffer.from(mesh[k].buffer)); }
    for (const [role, t] of [['color', p.baseColorTexture], ['mr', p.metallicRoughnessTexture], ['normal', m.normalTexture], ['emissive', m.emissiveTexture]]) if (t) {
        const im = g.json.images[g.json.textures[t.index].source];
        out.images[role] = path.join(WORK, `${name}_${role}.${im.mimeType === 'image/png' ? 'png' : 'jpg'}`); fs.writeFileSync(out.images[role], cut(g, g.json.bufferViews[im.bufferView]));
    }
    out.written = { emissiveFactor: m.emissiveFactor ?? [0, 0, 0], metallicFactor: p.metallicFactor ?? '없음 → 1', roughnessFactor: p.roughnessFactor ?? '없음 → 1', baseColorFactor: p.baseColorFactor ?? [1, 1, 1, 1], extensions: m.extensions ?? {} };
    return out;
}

async function measure(files = FILES, out = REPORT) {
    const models = Object.fromEntries(Object.entries(files).map(([n, f]) => [n, unpack(n, f)])), raw = path.join(WORK, 'measure_out.json');
    await blender('material.py', job('measure', { mode: 'measure', models, out: raw }), 'MATERIAL_OK');
    const r = json(raw); for (const n of Object.keys(models)) r[n].written = models[n].written;
    fs.writeFileSync(out, JSON.stringify(r, null, 1)); console.log(JSON.stringify(r, null, 1));
}

function build(file, normalPng, mr) {
    const src = readGlb(SRC), j = structuredClone(src.json), parts = [src.bin.subarray(0, j.buffers[0].byteLength)];
    const m = j.materials[0], p = m.pbrMetallicRoughness;
    p.metallicFactor = +mr.metal.mean.toFixed(3); p.roughnessFactor = +mr.rough.mean.toFixed(3);
    delete m.emissiveTexture; delete m.emissiveFactor; delete m.normalTexture;
    delete m.extensions; delete j.extensionsUsed; delete j.extensionsRequired; // e8cf에는 없는 반사 설정
    if (normalPng) {
        const png = fs.readFileSync(normalPng); let n = parts[0].length; const pad = Buffer.alloc((4 - (n % 4)) % 4); parts.push(pad, png); n += pad.length;
        j.bufferViews.push({ buffer: 0, byteOffset: n, byteLength: png.length });
        j.images.push({ bufferView: j.bufferViews.length - 1, mimeType: 'image/png', name: 'normal_from_B' });
        j.textures.push({ sampler: 0, source: j.images.length - 1 }); m.normalTexture = { index: j.textures.length - 1 };
        j.buffers[0].byteLength = n + png.length;
    }
    const buf = buildGlb(j, Buffer.concat(parts)), back = parseGlb(buf);
    src.json.bufferViews.forEach((v, i) => { if (!cut(src, v).equals(cut(back, back.json.bufferViews[i]))) throw new Error(`데이터 ${i}가 바뀜`); });
    for (const k of ['nodes', 'skins', 'animations', 'accessors', 'meshes', 'scenes']) if (JSON.stringify(src.json[k]) !== JSON.stringify(back.json[k])) throw new Error(`${k}가 바뀜`);
    fs.writeFileSync(file, buf); console.log(`[통과] 재질 말고는 refine1과 같음: ${file} ${JSON.stringify(m)}`);
}

async function make() {
    const r = json(REPORT).e8cf, png = path.join(WORK, 'normal_from_B.png');
    console.log(line(await blender('material.py', job('bump', { mode: 'bump', model: unpack('refine1', SRC), fine: 1.2, coarse: 8, tilt: r.normal.tilt_mean * BUMP_RATIO, out: png }), 'MATERIAL_OK'), 'BUMP'));
    build(FLAT, null, r.mr); build(BUMP, png, r.mr);
}

/** songi_flat에서 노멀(면의 방향)만 부드럽게 바꾼다. 이마 주름의 원인 확인용 */
async function smooth() {
    const models = Object.fromEntries(Object.entries({ ...FILES, flat: FLAT }).map(([n, f]) => [n, unpack(n, f)])), out = path.join(WORK, 'smooth_nor.f32');
    console.log(line(await blender('material.py', job('smooth', { mode: 'smooth', models, target: 'flat', rounds: 8, out }), 'MATERIAL_OK'), 'FACETS'));
    const g = readGlb(FLAT), a = g.json.accessors[g.json.meshes[0].primitives[0].attributes.NORMAL], v = g.json.bufferViews[a.bufferView], bin = Buffer.from(g.bin), n = fs.readFileSync(out);
    if (n.length !== a.count * 12 || a.componentType !== 5126) throw new Error('노멀 형식이 다름');
    for (let i = 0; i < a.count; i++) n.copy(bin, (v.byteOffset || 0) + (a.byteOffset || 0) + i * (v.byteStride || 12), i * 12, i * 12 + 12);
    const buf = buildGlb(g.json, bin), back = parseGlb(buf), p = readMesh(back), q = readMesh(g);
    for (const k of ['pos', 'uv', 'idx']) if (!Buffer.from(p[k].buffer).equals(Buffer.from(q[k].buffer))) throw new Error(`${k}가 바뀜`);
    g.json.bufferViews.forEach((w, i) => { if (i !== a.bufferView && !cut(g, w).equals(cut(back, back.json.bufferViews[i]))) throw new Error(`데이터 ${i}가 바뀜`); });
    fs.writeFileSync(SMOOTH, buf); console.log(`[통과] 노멀 말고는 songi_flat과 같음: ${SMOOTH}`);
}

async function render() {
    const all = { ...FILES, flat: FLAT, bump: BUMP, smooth: SMOOTH, template_plain: SONG.template };
    await Promise.all(Object.entries(all).map(([n, glb]) => blender('material.py', job(`render_${n}`, { mode: 'render', models: [{ glb, plain: n === 'template_plain', prefix: path.join(WORK, `r_${n}`) }] }), 'MATERIAL_OK')));
    console.log('그림 저장');
}

const cmd = process.argv[2];
if (cmd === 'measure') await measure(); else if (cmd === 'make') await make(); else if (cmd === 'smooth') await smooth(); else if (cmd === 'render') await render();
else console.log('node material.mjs measure | make | smooth | render');
