// 무료 자체 시험: 이 PC 안의 가짜 Meshy 서버로 전체 흐름과 안전장치를 확인한다. 진짜 키와 결과 폴더는 쓰지 않는다.
//   node selftest.mjs [작업 폴더] [core|bake|sheets]   부분만 적으면 그 부분만 실행 (서로 독립이라 동시에 돌려도 됨)
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import http from 'node:http';
import assert from 'node:assert/strict';
import { BLENDER, HERE, TESTS } from './config.mjs';
import { MeshyClient, Ledger } from './meshy.mjs';
import { Flow } from './flow.mjs';
import { readGlb, parseGlb, readMesh, buildGlb, compareUv, makeStaticGlb, swapBaseColor } from './glb.mjs';
import { loadAnswers, makeSheets, runTool } from './sheets.mjs';

const WORK = process.argv[2] ?? fs.mkdtempSync(path.join(os.tmpdir(), 'template-dog-'));
const PART = process.argv[3] ?? 'all';
if (!['all', 'core', 'bake', 'sheets'].includes(PART)) throw new Error('부분은 core, bake, sheets 중 하나');
fs.mkdirSync(WORK, { recursive: true });
const KEY = 'msy_selftest_secret_key';
const colorOf = (file) => { const g = readGlb(file), v = g.json.bufferViews[g.json.images[g.json.textures[g.json.materials[0].pbrMetallicRoughness.baseColorTexture.index].source].bufferView]; return Buffer.from(g.bin.subarray(v.byteOffset, v.byteOffset + v.byteLength)); };
const PNG = colorOf(TESTS[1].template); // 2048 그림 아무거나

/** mesh -> 뼈대 없는 GLB (정점 순서나 UV를 바꾼 결과를 흉내 냄) */
function remake(glb, { shuffle = false, uvMap = null } = {}) {
    const g = parseGlb(makeStaticGlb(glb).buffer), j = g.json, bin = Buffer.from(g.bin), p = j.meshes[0].primitives[0];
    const view = (a) => j.bufferViews[j.accessors[a].bufferView];
    if (uvMap) { const v = view(p.attributes.TEXCOORD_0); for (let o = v.byteOffset; o < v.byteOffset + v.byteLength; o += 8) { const [a, b] = uvMap(bin.readFloatLE(o), bin.readFloatLE(o + 4)); bin.writeFloatLE(a, o); bin.writeFloatLE(b, o + 4); } }
    if (shuffle) {
        const n = j.accessors[0].count, to = (i) => n - 1 - i, iv = view(p.indices), tris = iv.byteLength / 12;
        for (const a of Object.values(p.attributes)) { const v = view(a), w = v.byteLength / n, old = Buffer.from(bin.subarray(v.byteOffset, v.byteOffset + v.byteLength)); for (let i = 0; i < n; i++) old.copy(bin, v.byteOffset + to(i) * w, i * w, (i + 1) * w); }
        const old = Buffer.from(bin.subarray(iv.byteOffset, iv.byteOffset + iv.byteLength));
        for (let t = 0; t < tris; t++) for (let k = 0; k < 3; k++) bin.writeUInt32LE(to(old.readUInt32LE((t * 3 + k) * 4)), iv.byteOffset + ((tris - 1 - t) * 3 + (k + 1) % 3) * 4);
        j.nodes[0] = { ...j.nodes[0], scale: [3, 3, 3], translation: [1, -2, 0.5] }; // Meshy가 크기와 위치를 바꾼 경우
    }
    return buildGlb(j, bin);
}

/** mode: ok | lost(만든 뒤 연결 끊김) | vanished(안 만들고 끊김) | reject | fail */
async function fakeMeshy({ mode = 'ok', credits = 10, result = (b) => b, uvMap } = {}) {
    const s = { posts: 0, tasks: [], balance: 100, mode, bodies: [], assetAuth: false };
    const srv = http.createServer((req, res) => {
        const chunks = []; req.on('data', (c) => chunks.push(c)); req.on('end', () => {
            const url = new URL(req.url, 'http://x'), json = (o, code = 200) => { res.writeHead(code, { 'content-type': 'application/json' }); res.end(JSON.stringify(o)); };
            if (url.pathname.startsWith('/asset/')) { if (req.headers.authorization) s.assetAuth = true; const [, , id, kind] = url.pathname.split('/'); return res.end(kind === 'glb' ? s.tasks.find((t) => t.id === id).glb : PNG); }
            if (req.headers.authorization !== `Bearer ${KEY}`) return json({ message: 'bad key' }, 401);
            const show = (t) => ({ id: t.id, type: 'retexture', status: t.status, progress: t.status === 'SUCCEEDED' ? 100 : 40, created_at: t.created, consumed_credits: t.status === 'FAILED' ? 0 : credits, task_error: t.status === 'FAILED' ? { message: '가짜 실패' } : null, output: t.status === 'SUCCEEDED' ? { model_urls: { glb: `${s.base}/asset/${t.id}/glb` }, texture_urls: [{ base_color: `${s.base}/asset/${t.id}/png` }] } : null });
            if (req.method === 'POST' && url.pathname === '/v2/retexture') {
                s.posts++;
                if (s.mode === 'reject') return json({ message: `no ${KEY}` }, 400);
                if (s.mode === 'vanished') return req.socket.destroy();
                const body = JSON.parse(Buffer.concat(chunks)); s.bodies.push(body);
                const model = Buffer.from(body.model_url.split(',')[1], 'base64');
                const t = { id: `task-${s.tasks.length + 1}`, status: 'PENDING', created: Date.now(), glb: uvMap ? remake(parseGlb(model), { uvMap }) : result(model), polls: 0 };
                s.tasks.push(t); s.balance -= credits;
                return s.mode === 'lost' ? req.socket.destroy() : json(show(t), 202);
            }
            if (url.pathname === '/v2/balance') return json({ balance: s.balance });
            if (url.pathname === '/v2/tasks') return json({ data: s.tasks.map(show), has_more: false });
            const t = s.tasks.find((x) => url.pathname === `/v2/tasks/${x.id}`);
            if (!t) return json({ message: 'none' }, 404);
            if (++t.polls >= 2) t.status = s.mode === 'fail' ? 'FAILED' : 'SUCCEEDED';
            json(show(t));
        });
    });
    await new Promise((r) => srv.listen(0, '127.0.0.1', r));
    s.base = `http://127.0.0.1:${srv.address().port}`; s.close = () => { srv.closeAllConnections(); srv.close(); };
    return s;
}

let n = 0; const logs = [];
function setup(server) {
    const outDir = path.join(WORK, `case${++n}`); fs.mkdirSync(outDir, { recursive: true });
    const client = new MeshyClient({ apiBase: `${server.base}/v2`, key: KEY, pollMs: 5 }), ledger = new Ledger(outDir);
    return new Flow({ tests: TESTS, outDir, client, ledger, log: (x) => logs.push(x) });
}
const refuses = async (p, re) => { await assert.rejects(p, (e) => { logs.push(e.message); assert.match(e.message, re); return true; }); };
const step = async (name, fn, part = 'core') => { if (PART !== 'all' && PART !== part) return; await fn(); console.log(`[통과] ${name}`); };
let good;

await step('UV 비교: 같은 모델과 순서·크기를 바꾼 모델은 통과, UV나 모델이 다르면 막음', () => {
    for (const t of TESTS) {
        const g = readGlb(t.template), m = readMesh(g);
        assert.equal(compareUv(m, readMesh(parseGlb(remake(g)))).method, '정점 순서까지 같음');
        const s = compareUv(m, readMesh(parseGlb(remake(g, { shuffle: true })))); assert.ok(s.ok && s.method === '삼각형 짝짓기', JSON.stringify(s));
        assert.equal(compareUv(m, readMesh(parseGlb(remake(g, { uvMap: (u, v) => [1 - u, v] })))).ok, false);
        assert.equal(compareUv(m, readMesh(parseGlb(remake(g, { uvMap: (u, v) => [u + 2 / 2048, v] })))).ok, false);
        const f = compareUv(m, readMesh(parseGlb(remake(g, { uvMap: (u, v) => [u, 1 - v] })))); assert.ok(!f.ok && f.flippedVPct > 99);
    }
    assert.equal(compareUv(readMesh(readGlb(TESTS[1].template)), readMesh(readGlb(TESTS[2].template))).ok, false);
});
await step('무료 확인은 유료 요청을 보내지 않음', async () => { const s = await fakeMeshy(); await setup(s).check(); assert.equal(s.posts, 0); s.close(); });
await step('정상 흐름: 1 → 2 → 3, 순서와 중복과 한도를 지킴', async () => {
    const s = await fakeMeshy({ result: (b) => remake(parseGlb(b), { shuffle: true }) }), f = setup(s);
    await refuses(f.send(1, false), /--pay/); await refuses(f.send(2, true), /시험 1을 먼저/); assert.equal(s.posts, 0);
    for (const id of [1, 2, 3]) { assert.equal((await f.send(id, true)).ok, true); await refuses(f.send(id, true), /이미 보낸 기록/); }
    assert.equal(s.posts, 3); assert.equal(s.assetAuth, false);
    const b = s.bodies[0]; assert.deepEqual(Object.keys(b).sort(), ['enable_pbr', 'model_url', 'multiview_image_urls', 'target_formats', 'texture_model', 'texture_resolution', 'uv_mode']);
    assert.equal(b.multiview_image_urls.length, 3); assert.equal(b.uv_mode, 'preserve');
    for (const t of TESTS) { const w = readGlb(f.file(t, 'walking.glb')); assert.ok(w.json.skins.length === 1 && w.json.animations.length === 1); assert.ok(colorOf(f.file(t, 'walking.glb')).equals(PNG)); assert.ok(!w.json.materials[0].emissiveTexture); }
    f.ledger.data.tests = { 1: { ...f.ledger.get(1), credits: 25 } }; assert.match(f.blocked(TESTS[1]), /한도/);
    good = f; s.close();
});
await step('실제 차감이 10이 아니면 2와 3을 막음', async () => { for (const credits of [15, 0, null]) { const s = await fakeMeshy({ credits }), f = setup(s); assert.equal((await f.send(1, true)).ok, false); await refuses(f.send(2, true), /실제 차감/); await refuses(f.send(3, true), /실제 차감/); assert.equal(s.posts, 1); s.close(); } });
await step('UV가 다르면 그림을 바꾸지 않고 다음 시험을 막음', async () => { const s = await fakeMeshy({ uvMap: (u, v) => [v, u] }), f = setup(s); assert.equal((await f.send(1, true)).ok, false); assert.ok(!fs.existsSync(f.file(TESTS[0], 'walking.glb'))); await refuses(f.send(2, true), /UV/); assert.equal(s.posts, 1); s.close(); });
await step('응답 전에 끊겨도 다시 보내지 않고 resume으로 이어받음', async () => { const s = await fakeMeshy({ mode: 'lost' }), f = setup(s); await refuses(f.send(1, true), /resume/); await refuses(f.send(1, true), /이미 보낸 기록/); s.mode = 'ok'; await f.resume(); assert.equal(f.ledger.get(1).state, 'SUCCEEDED'); assert.equal(s.posts, 1); s.close(); });
await step('만들어지지 않은 요청은 10분 뒤에만 다시 보낼 수 있음', async () => { const s = await fakeMeshy({ mode: 'vanished' }), f = setup(s); await refuses(f.send(1, true), /resume/); await f.resume(); assert.ok(f.ledger.get(1)); f.ledger.set(1, { sentAt: Date.now() - 11 * 60_000 }); await f.resume(); assert.ok(!f.ledger.get(1)); s.close(); });
await step('거절(4xx)은 기록만 남기고, 실패는 다시 보내지 않음', async () => {
    let s = await fakeMeshy({ mode: 'reject' }), f = setup(s); await refuses(f.send(1, true), /거절/); assert.ok(!f.ledger.get(1)); s.close();
    s = await fakeMeshy({ mode: 'fail' }); f = setup(s); await refuses(f.send(1, true), /가짜 실패/); await refuses(f.send(1, true), /이미 보낸 기록/); await refuses(f.send(2, true), /완료되지 않음/); assert.equal(s.posts, 1); s.close();
});
await step('장부가 지워져도 같은 시험을 다시 보내지 않음', async () => { const s = await fakeMeshy(), f = setup(s); await f.send(1, true); f.ledger.data = { tests: {}, rejected: [] }; await refuses(f.send(1, true), /장부에 없는/); assert.equal(s.posts, 1); s.close(); });
await step('두 창에서 동시에 보내지 못함', async () => { const l = good.ledger; await l.locked(() => refuses(new Ledger(good.outDir).locked(async () => {}), /다른 창/)); });
await step('화면 출력과 저장 파일에 키가 없음', () => {
    assert.ok(!logs.join('\n').includes(KEY));
    for (const f of fs.readdirSync(WORK, { recursive: true })) if (/\.json$/.test(f)) assert.ok(!fs.readFileSync(path.join(WORK, f), 'utf8').includes(KEY));
});
await step('A/B 순서: 다시 그려도 그대로, 세 시험이 모두 같은 쪽은 아님', () => { for (let i = 0; i < 30; i++) { const f = path.join(WORK, 'ab', `${i}.json`), a = loadAnswers(f, TESTS); assert.deepEqual(loadAnswers(f, TESTS), a); assert.equal(new Set(Object.values(a).map((x) => x.새방식)).size, 2); } });
await step('bake: UV가 다른 모델의 색을 틀의 UV로 다시 구움', () => {
    const tpl = readGlb(TESTS[1].template), src = path.join(WORK, 'bake_src.glb'), dst = path.join(WORK, 'bake_dst.glb'), out = path.join(WORK, 'baked.png');
    // Meshy 결과처럼 뼈대 없는 메시에 그림을 넣은 모델
    const g = parseGlb(remake(tpl, { shuffle: true })), at = g.bin.length;
    g.json.bufferViews.push({ buffer: 0, byteOffset: at, byteLength: PNG.length });
    Object.assign(g.json, { images: [{ mimeType: 'image/png', bufferView: g.json.bufferViews.length - 1 }], textures: [{ source: 0 }], buffers: [{ byteLength: at + PNG.length }] });
    g.json.materials[0].pbrMetallicRoughness.baseColorTexture = { index: 0 }; delete g.json.materials[0].pbrMetallicRoughness.baseColorFactor;
    fs.writeFileSync(src, buildGlb(g.json, Buffer.concat([g.bin, PNG]))); fs.writeFileSync(dst, remake(tpl, { uvMap: (u, v) => [1 - u, v] }));
    runTool(BLENDER, ['-b', '--factory-startup', '--python-exit-code', '1', '--python', path.join(HERE, 'bake.py'), '--', src, dst, out, '2048'], 'BAKE_OK');
    // 좌우를 뒤집은 UV로 구웠으니, 결과를 뒤집으면 원래 그림과 같아야 함 (구워진 곳만 비교)
    const py = path.join(WORK, 'bake_check.py'), png = path.join(WORK, 'bake_expected.png');
    fs.writeFileSync(png, PNG);
    fs.writeFileSync(py, `import bpy, sys, numpy as np\na, b = [np.array(bpy.data.images.load(p).pixels[:]).reshape(2048, 2048, 4)[:, :, :3] for p in sys.argv[-2:]]\na = a[:, ::-1]\nm = a.max(2) > 0.02\nd = np.abs(a - b).max(2)[m]\nprint('BAKED %.1f%% MEDIAN %.4f P95 %.4f' % (100 * m.mean(), np.median(d), np.percentile(d, 95)))\nassert np.median(d) < 0.02 and m.mean() > 0.4\nprint('CHECK_OK')\n`);
    runTool(BLENDER, ['-b', '--factory-startup', '--python-exit-code', '1', '--python', py, '--', out, png], 'CHECK_OK');
}, 'bake');
await step('비교 그림 3종 (가짜 결과: 틀에 e8cf 그림을 넣은 것이라 무늬가 깨져 보이는 것이 정상)', () => {
    const items = TESTS.map((t) => { const newGlb = path.join(WORK, `fake${t.id}.glb`); fs.writeFileSync(newGlb, swapBaseColor(readGlb(t.template), PNG)); return { test: t, newGlb }; });
    for (const f of makeSheets({ items, allTests: TESTS, outDir: path.join(WORK, 'sheets'), log: () => {} })) { assert.ok(fs.statSync(f).size > 50_000); console.log(`  ${f}`); }
}, 'sheets');
console.log(`\n모두 통과. 유료 호출 0회. 작업 폴더: ${WORK}`);
