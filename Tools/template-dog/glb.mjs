// GLB 읽기·쓰기, 뼈대 없는 틀 만들기, 그림 교체, UV 비교. 네트워크와 화면 출력은 하지 않는다.
import fs from 'node:fs';

const COMP = {
    5120: ['getInt8', 1, 127], 5121: ['getUint8', 1, 255], 5122: ['getInt16', 2, 32767],
    5123: ['getUint16', 2, 65535], 5125: ['getUint32', 4, 1], 5126: ['getFloat32', 4, 1],
};
const WIDTH = { SCALAR: 1, VEC2: 2, VEC3: 3, VEC4: 4, MAT4: 16 };

export function parseGlb(buf) {
    if (buf.length < 28 || buf.toString('latin1', 0, 4) !== 'glTF') throw new Error('GLB 파일이 아님');
    if (buf.readUInt32LE(8) > buf.length) throw new Error('GLB가 중간에 끊김');
    let p = 12, json = null, bin = Buffer.alloc(0);
    while (p + 8 <= buf.length) {
        const len = buf.readUInt32LE(p), type = buf.readUInt32LE(p + 4), body = buf.subarray(p + 8, p + 8 + len);
        if (type === 0x4e4f534a) json = JSON.parse(body.toString('utf8'));
        else if (type === 0x004e4942) bin = body;
        p += 8 + len;
    }
    if (!json) throw new Error('GLB에 JSON이 없음');
    return { json, bin };
}
export const readGlb = (file) => parseGlb(fs.readFileSync(file));

export function buildGlb(json, bin) {
    const pad = (b, fill) => Buffer.concat([b, Buffer.alloc((4 - (b.length % 4)) % 4, fill)]);
    const j = pad(Buffer.from(JSON.stringify(json), 'utf8'), 0x20), b = pad(bin, 0);
    const head = Buffer.alloc(20), mid = Buffer.alloc(8);
    head.write('glTF', 0, 'latin1'); head.writeUInt32LE(2, 4); head.writeUInt32LE(28 + j.length + b.length, 8);
    head.writeUInt32LE(j.length, 12); head.writeUInt32LE(0x4e4f534a, 16);
    mid.writeUInt32LE(b.length, 0); mid.writeUInt32LE(0x004e4942, 4);
    return Buffer.concat([head, j, mid, b]);
}

function readAccessor({ json, bin }, index) {
    const a = json.accessors[index], v = json.bufferViews[a.bufferView];
    if (a.sparse || !v) throw new Error('지원하지 않는 accessor (sparse 또는 압축)');
    const [get, size, norm] = COMP[a.componentType], n = WIDTH[a.type];
    const stride = v.byteStride || size * n, start = (v.byteOffset || 0) + (a.byteOffset || 0);
    const dv = new DataView(bin.buffer, bin.byteOffset, bin.byteLength), out = new Float64Array(a.count * n);
    for (let i = 0; i < a.count; i++) for (let k = 0; k < n; k++) {
        const x = dv[get](start + i * stride + k * size, true);
        out[i * n + k] = a.normalized ? x / norm : x;
    }
    return out;
}

// ---------- 노드 변환 (Meshy 결과는 노드에 크기·회전이 있을 수 있음) ----------
const IDENT = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];
function mul(a, b) {
    const o = new Array(16).fill(0);
    for (let c = 0; c < 4; c++) for (let r = 0; r < 4; r++) for (let k = 0; k < 4; k++) o[c * 4 + r] += a[k * 4 + r] * b[c * 4 + k];
    return o;
}
function local(n) {
    if (n.matrix) return n.matrix;
    const [x, y, z, w] = n.rotation ?? [0, 0, 0, 1], s = n.scale ?? [1, 1, 1], t = n.translation ?? [0, 0, 0];
    return [
        (1 - 2 * (y * y + z * z)) * s[0], 2 * (x * y + z * w) * s[0], 2 * (x * z - y * w) * s[0], 0,
        2 * (x * y - z * w) * s[1], (1 - 2 * (x * x + z * z)) * s[1], 2 * (y * z + x * w) * s[1], 0,
        2 * (x * z + y * w) * s[2], 2 * (y * z - x * w) * s[2], (1 - 2 * (x * x + y * y)) * s[2], 0,
        t[0], t[1], t[2], 1];
}

/** 장면의 모든 삼각형을 한 덩어리로. 뼈대가 있는 메시는 glTF 규칙대로 노드 변환을 쓰지 않는다(= 기본 자세). */
export function readMesh(glb) {
    const { json } = glb, pos = [], uv = [], nor = [], idx = [];
    let hasNormal = true;
    const visit = (i, parent) => {
        const n = json.nodes[i], world = mul(parent, local(n));
        if (n.mesh !== undefined) for (const p of json.meshes[n.mesh].primitives) {
            if ((p.mode ?? 4) !== 4) throw new Error('삼각형이 아닌 메시');
            if (p.attributes.TEXCOORD_0 === undefined) throw new Error('UV가 없는 메시');
            const P = readAccessor(glb, p.attributes.POSITION), U = readAccessor(glb, p.attributes.TEXCOORD_0);
            const N = p.attributes.NORMAL !== undefined ? readAccessor(glb, p.attributes.NORMAL) : null;
            const m = n.skin !== undefined ? IDENT : world, base = pos.length / 3;
            for (let k = 0; k < P.length; k += 3) for (let r = 0; r < 3; r++)
                pos.push(m[r] * P[k] + m[4 + r] * P[k + 1] + m[8 + r] * P[k + 2] + m[12 + r]);
            for (const x of U) uv.push(x);
            if (N) for (const x of N) nor.push(x); else hasNormal = false;
            if (p.indices !== undefined) for (const x of readAccessor(glb, p.indices)) idx.push(base + x);
            else for (let k = 0; k < P.length / 3; k++) idx.push(base + k);
        }
        for (const c of n.children ?? []) visit(c, world);
    };
    for (const r of json.scenes[json.scene ?? 0].nodes) visit(r, IDENT);
    return { pos: Float64Array.from(pos), uv: Float64Array.from(uv), nor: hasNormal ? Float64Array.from(nor) : null, idx: Uint32Array.from(idx) };
}

export function bounds(pos) {
    const lo = [Infinity, Infinity, Infinity], hi = [-Infinity, -Infinity, -Infinity];
    for (let i = 0; i < pos.length; i++) { lo[i % 3] = Math.min(lo[i % 3], pos[i]); hi[i % 3] = Math.max(hi[i % 3], pos[i]); }
    return { lo, hi, size: hi.map((h, k) => h - lo[k]) };
}

/** 뼈대·걷기·그림을 뺀 기본 자세 GLB. 정점 순서와 UV는 그대로 두고, 너무 작은 틀만 높이 0.5로 키운다. */
export function makeStaticGlb(glb) {
    const m = readMesh(glb), h = bounds(m.pos).size[1], scale = h < 0.1 ? 0.5 / h : 1;
    const f32 = (a, k = 1) => { const f = Float32Array.from(a, (x) => x * k); return Buffer.from(f.buffer); };
    const parts = [f32(m.pos, scale), ...(m.nor ? [f32(m.nor)] : []), f32(m.uv), Buffer.from(Uint32Array.from(m.idx).buffer)];
    let off = 0;
    const bufferViews = parts.map((b, i) => { const v = { buffer: 0, byteOffset: off, byteLength: b.length, target: i === parts.length - 1 ? 34963 : 34962 }; off += b.length; return v; });
    const pf = new Float32Array(parts[0].buffer, parts[0].byteOffset, parts[0].length / 4), b = bounds(pf), count = m.pos.length / 3;
    const accessors = [{ bufferView: 0, componentType: 5126, count, type: 'VEC3', min: b.lo, max: b.hi }];
    const attributes = { POSITION: 0 };
    if (m.nor) { attributes.NORMAL = accessors.length; accessors.push({ bufferView: accessors.length, componentType: 5126, count, type: 'VEC3' }); }
    attributes.TEXCOORD_0 = accessors.length; accessors.push({ bufferView: accessors.length, componentType: 5126, count, type: 'VEC2' });
    const indices = accessors.length; accessors.push({ bufferView: indices, componentType: 5125, count: m.idx.length, type: 'SCALAR' });
    const json = {
        asset: { version: '2.0', generator: 'template-dog' }, scene: 0, scenes: [{ nodes: [0] }], nodes: [{ mesh: 0, name: 'dog' }],
        meshes: [{ primitives: [{ attributes, indices, material: 0 }] }],
        materials: [{ name: 'dog', doubleSided: true, pbrMetallicRoughness: { baseColorFactor: [0.8, 0.8, 0.8, 1], metallicFactor: 0, roughnessFactor: 1 } }],
        buffers: [{ byteLength: off }], bufferViews, accessors,
    };
    return { buffer: buildGlb(json, Buffer.concat(parts)), scale, tris: m.idx.length / 3, verts: count };
}

export function imageInfo(b) {
    if (b.length > 24 && b.readUInt32BE(0) === 0x89504e47) return { mime: 'image/png', ext: 'png', width: b.readUInt32BE(16), height: b.readUInt32BE(20) };
    if (b.length > 4 && b[0] === 0xff && b[1] === 0xd8) {
        for (let p = 2; p + 9 < b.length;) {
            const m = b[p + 1];
            if (m >= 0xc0 && m <= 0xcf && ![0xc4, 0xc8, 0xcc].includes(m)) return { mime: 'image/jpeg', ext: 'jpg', width: b.readUInt16BE(p + 7), height: b.readUInt16BE(p + 5) };
            p += 2 + b.readUInt16BE(p + 2);
        }
    }
    throw new Error('PNG나 JPG가 아닌 그림');
}

const baseColorImage = (json) => {
    const used = new Set();
    for (const m of json.materials ?? []) {
        const t = m.pbrMetallicRoughness?.baseColorTexture;
        if (t) used.add(json.textures[t.index].source);
    }
    if (used.size !== 1) throw new Error(`base color 그림이 ${used.size}개 (1개여야 함)`);
    return [...used][0];
};

/**
 * 틀 GLB에서 base color 그림만 바꾼다. 뼈대, 걷기, 정점, 나머지 그림은 바이트 그대로 옮긴다.
 * dropNormal: 틀의 털 결(노멀)을 끔. dropEmissive: 색 그림을 발광에도 쓰는 틀(SampleDog)의 발광을 끔.
 */
export function swapBaseColor(glb, image, { dropNormal = false, dropEmissive = false } = {}) {
    const json = structuredClone(glb.json), target = json.images[baseColorImage(json)], parts = [];
    let off = 0;
    json.bufferViews = json.bufferViews.map((v, i) => {
        const data = i === target.bufferView ? image : glb.bin.subarray(v.byteOffset || 0, (v.byteOffset || 0) + v.byteLength);
        const pad = Buffer.alloc((4 - (data.length % 4)) % 4), out = { ...v, byteOffset: off, byteLength: data.length };
        parts.push(data, pad); off += data.length + pad.length;
        return out;
    });
    json.buffers = [{ byteLength: off }];
    target.mimeType = imageInfo(image).mime;
    for (const m of json.materials) {
        if (dropNormal) delete m.normalTexture;
        if (dropEmissive) { delete m.emissiveTexture; delete m.emissiveFactor; }
    }
    return buildGlb(json, Buffer.concat(parts));
}

/** 그림 교체 뒤에 색 그림 말고 바뀐 데이터가 없는지 확인. 다른 bufferView 번호를 돌려준다(정상은 빈 배열). */
export function changedViews(before, after) {
    const skip = before.json.images[baseColorImage(before.json)].bufferView, bad = [];
    const cut = (g, v) => g.bin.subarray(v.byteOffset || 0, (v.byteOffset || 0) + v.byteLength);
    before.json.bufferViews.forEach((v, i) => { if (i !== skip && !cut(before, v).equals(cut(after, after.json.bufferViews[i]))) bad.push(i); });
    for (const k of ['nodes', 'skins', 'animations', 'accessors', 'meshes'])
        if (JSON.stringify(before.json[k]) !== JSON.stringify(after.json[k])) bad.push(k);
    return bad;
}

// ---------- UV 비교 ----------
const PERMS = [[0, 1, 2], [1, 2, 0], [2, 0, 1], [0, 2, 1], [2, 1, 0], [1, 0, 2]];

/** 위치·크기를 맞춘 뒤 삼각형마다 (3D 위치, UV)를 짝지어 비교한다. 99.9% 이상이 0.5픽셀 안이면 통과. */
export function compareUv(templateMesh, resultMesh, texSize = 2048) {
    const norm = (m) => {
        const b = bounds(m.pos), k = 1 / Math.max(...b.size), c = b.lo.map((l, i) => (l + b.hi[i]) / 2);
        return Float64Array.from(m.pos, (x, i) => (x - c[i % 3]) * k);
    };
    const A = templateMesh, B = resultMesh, pa = norm(A), pb = norm(B), posTol = 1e-3, uvTol = 0.5 / texSize;
    const info = { templateTris: A.idx.length / 3, resultTris: B.idx.length / 3, templateVerts: pa.length / 3, resultVerts: pb.length / 3 };
    if (pa.length === pb.length && A.idx.length === B.idx.length && A.idx.every((x, i) => x === B.idx[i])) {
        let dp = 0, du = 0;
        for (let i = 0; i < pa.length; i++) dp = Math.max(dp, Math.abs(pa[i] - pb[i]));
        for (let i = 0; i < A.uv.length; i++) du = Math.max(du, Math.abs(A.uv[i] - B.uv[i]));
        if (dp <= posTol && du <= uvTol) return { ok: true, method: '정점 순서까지 같음', matchPct: 100, maxErrPx: +(du * texSize).toFixed(4), ...info };
    }
    const cell = 0.004, grid = new Map(), key = (x, y, z) => `${x},${y},${z}`;
    const mid = (p, idx, t) => [0, 1, 2].map((k) => (p[idx[t] * 3 + k] + p[idx[t + 1] * 3 + k] + p[idx[t + 2] * 3 + k]) / 3);
    for (let t = 0; t < B.idx.length; t += 3) {
        const k = key(...mid(pb, B.idx, t).map((x) => Math.floor(x / cell)));
        if (!grid.has(k)) grid.set(k, []);
        grid.get(k).push(t);
    }
    let both = 0, posOnly = 0, flipV = 0, worst = 0;
    for (let t = 0; t < A.idx.length; t += 3) {
        const c = mid(pa, A.idx, t), q = c.map((x) => Math.floor(x / cell));
        let best = Infinity, bestFlip = Infinity, posHit = false;
        for (let x = -1; x <= 1; x++) for (let y = -1; y <= 1; y++) for (let z = -1; z <= 1; z++)
            for (const s of grid.get(key(q[0] + x, q[1] + y, q[2] + z)) ?? []) for (const perm of PERMS) {
                let dp = 0, du = 0, df = 0;
                for (let k = 0; k < 3 && dp <= posTol; k++) {
                    const a = A.idx[t + k], b = B.idx[s + perm[k]];
                    for (let r = 0; r < 3; r++) dp = Math.max(dp, Math.abs(pa[a * 3 + r] - pb[b * 3 + r]));
                    const eu = Math.abs(A.uv[a * 2] - B.uv[b * 2]);
                    du = Math.max(du, eu, Math.abs(A.uv[a * 2 + 1] - B.uv[b * 2 + 1]));
                    df = Math.max(df, eu, Math.abs(1 - A.uv[a * 2 + 1] - B.uv[b * 2 + 1]));
                }
                if (dp <= posTol) { posHit = true; best = Math.min(best, du); bestFlip = Math.min(bestFlip, df); }
            }
        if (posHit) posOnly++;
        if (best <= uvTol) { both++; worst = Math.max(worst, best); }
        if (bestFlip <= uvTol) flipV++;
    }
    const pct = (n) => +(100 * n / info.templateTris).toFixed(3);
    return { ok: both / info.templateTris >= 0.999, method: '삼각형 짝짓기', matchPct: pct(both), shapeMatchPct: pct(posOnly), flippedVPct: pct(flipV), maxErrPx: +(worst * texSize).toFixed(4), ...info };
}
