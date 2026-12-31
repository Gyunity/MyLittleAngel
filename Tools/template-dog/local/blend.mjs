// 원래 모델 + B 무늬(refit의 B)를 다듬는다: 이미지에 잘 보이는 곳은 B, 나머지는 원래 모델의 무늬. 네트워크를 쓰지 않는다.
//   node blend.mjs look               지금 상태(원래 모델, 전 B) 확인 그림
//   node blend.mjs paint <이름>       blend_tune.json의 설정으로 색 그림과 GLB (first, refine1, refine2)
//   node blend.mjs shoot <이름...>    비교 그림
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { changedViews, parseGlb, readGlb, swapBaseColor } from '../glb.mjs';
import { blender, json, line, powershell } from './test4.mjs';
import { DOGS, OUT as REFIT } from './refit.mjs';

const HERE = path.dirname(fileURLToPath(import.meta.url)), OUT = path.join(REFIT, '..', 'blend'), SHOTS = path.join(OUT, 'renders');
fs.mkdirSync(SHOTS, { recursive: true });
const glbOf = (d, n) => (n === 'current' ? d.template : n === 'B' ? path.join(REFIT, d.name, 'B_walking.glb') : path.join(OUT, n, `${d.name}_blend.glb`));
const KO = { current: '원래 모델', B: '전의 B' };

/** 점 파일의 두 눈 가운데를 Blender 좌표로 */
function eyesOf(d) {
    const c = json(path.join(REFIT, 'points', `test${d.from}_template_camera.json`)), t = json(path.join(HERE, 'points_refit.json')).tests.find((x) => x.name === d.name);
    const e = ['왼눈', '오른눈'].map((n) => t.front.find((p) => p[1] === n)[3]), k = c.ortho / c.size;
    return [c.mid[0] + ((e[0][0] + e[1][0]) / 2 - c.size / 2) * k, c.mid[1], c.mid[2] - ((e[0][1] + e[1][1]) / 2 - c.size / 2) * k];
}

async function shots(tag, names, views, extra = {}) {
    await Promise.all(DOGS.map(async (d) => {
        await Promise.all(names.map(async (n) => {
            const pre = path.join(SHOTS, `${tag}_${d.name}_${n}`), job = `${pre}.json`;
            fs.writeFileSync(job, JSON.stringify({ glb: glbOf(d, n), prefix: pre, views, eyes: eyesOf(d), ...extra }));
            await blender('blend_render.py', job, 'SHOT_OK');
        }));
        const spec = path.join(SHOTS, `${tag}_${d.name}_grid.json`), out = path.join(OUT, `${tag}_${d.name}.png`);
        fs.writeFileSync(spec, JSON.stringify({ out, cell: 400, cols: views, rows: names.map((n) => KO[n] ?? n), files: names.map((n) => views.map((v) => path.join(SHOTS, `${tag}_${d.name}_${n}_${v}.png`))) }));
        await powershell(path.join(HERE, 'grid.ps1'), ['-Spec', spec], 'GRID_OK');
        console.log(`저장: ${out}`);
    }));
}

async function paint(name) {
    const set = json(path.join(HERE, 'blend_tune.json'))[name], tune = json(path.join(HERE, 'tune.json')), dir = path.join(OUT, name);
    if (!set) throw new Error(`blend_tune.json에 ${name}이 없음`);
    await Promise.all(DOGS.map(async (d) => {
        const work = path.join(dir, d.name); fs.mkdirSync(work, { recursive: true });
        fs.copyFileSync(path.join(REFIT, d.name, 'color_B.png'), path.join(work, 'old_B.png'));
        const src = json(path.join(REFIT, d.name, 'job.json')), job = path.join(work, 'job.json');
        fs.writeFileSync(job, JSON.stringify({ ...src, glb: d.template, out: path.join(work, 'color'), tune: { ...tune.all, ...tune.refit, blend: set } }));
        console.log(`${d.ko} ${line(await blender('paint.py', job, 'PAINT_OK'), 'PAINT_OK')}`);
        const tpl = readGlb(d.template), buf = swapBaseColor(tpl, fs.readFileSync(path.join(work, 'color_blend.png'))), g = parseGlb(buf), bad = changedViews(tpl, g);
        if (bad.length || JSON.stringify(g.json.materials) !== JSON.stringify(tpl.json.materials)) throw new Error(`${d.ko}: 색 그림 말고 바뀐 것이 있음 ${bad}`);
        fs.writeFileSync(path.join(dir, `${d.name}_blend.glb`), buf);
        console.log(`[통과] ${d.ko}: 색 그림만 바뀌고 재질·요철·뼈대·걷기는 원래 모델과 같음`);
    }));
}

const LIT = ['face', 'eyes', 'faceL', 'nape', 'top', 'sideL'], FLAT = ['eyes', 'faceL', 'faceR', 'nape', 'top', 'rear'];
const [cmd, ...a] = process.argv.slice(2);
if (cmd === 'look') { await shots('look', ['current', 'B'], LIT); await shots('look_color', ['current', 'B'], FLAT, { flat: true }); }
else if (cmd === 'paint') await paint(a[0]);
else if (cmd === 'shoot') await Promise.all([shots(`${a.at(-1)}_lit`, ['current', 'B', ...a], [...LIT, 'app']), shots(`${a.at(-1)}_color`, ['current', 'B', ...a], FLAT, { flat: true })]);
else console.log('node blend.mjs look | paint <이름> | shoot <이름...>');
