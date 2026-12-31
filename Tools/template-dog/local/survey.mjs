// 설문용 그림: 원본 사진 + 후보 1, 2, 3. 있는 모델을 찍기만 한다.  실행: node survey.mjs
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { BLENDER, OUT_DIR as A_DIR, TESTS } from '../config.mjs';
import { runTool } from '../sheets.mjs';

const HERE = path.dirname(fileURLToPath(import.meta.url)), OUT = 'D:\\MLA_results\\20261231_template_local';
const SHOTS = path.join(OUT, 'renders', 'survey'), ANSWERS = path.join(OUT, 'survey_answer', 'answers.json');
// side: 원본 사진의 강아지가 보는 쪽 (1 = 왼쪽, -1 = 오른쪽)
const DOGS = [{ name: 'song', id: 1, side: 1, photoH: 960 }, { name: 'dachshund', id: 3, side: -1, photoH: 960 }];
const W = 1440, FACE = 800, BODY_W = 600, BODY_H = 400;

function answers() {
    if (fs.existsSync(ANSWERS)) return JSON.parse(fs.readFileSync(ANSWERS, 'utf8')).answers;
    const blind = JSON.parse(fs.readFileSync(path.join(OUT, 'blind_answer', 'answers.json'), 'utf8')).answers;
    const all = ['ABC', 'ACB', 'BAC', 'BCA', 'CAB', 'CBA'], used = new Set(), out = {};
    for (const d of DOGS) { // 전에 쓴 순서와도, 다른 강아지와도 다르게
        const before = ['가', '나', '다', '라'].map((m) => blind[d.id][m]).filter((k) => k !== 'current').join('');
        const left = all.filter((o) => o !== before && !used.has(o)), pick = left[crypto.randomInt(left.length)];
        used.add(pick);
        out[d.name] = { 1: pick[0], 2: pick[1], 3: pick[2] };
    }
    fs.mkdirSync(path.dirname(ANSWERS), { recursive: true });
    fs.writeFileSync(ANSWERS, JSON.stringify({ 설명: 'A = Meshy 무늬, B = 비추기, C = 색만', answers: out }, null, 2));
    return out;
}

const key = answers();
fs.mkdirSync(SHOTS, { recursive: true });
fs.mkdirSync(path.join(OUT, 'survey'), { recursive: true });
await Promise.all(DOGS.map(async (d) => {
    const dir = TESTS.find((t) => t.id === d.id).dir, job = path.join(SHOTS, `${d.name}.json`);
    const glb = { A: path.join(A_DIR, dir, 'walking.glb'), B: path.join(OUT, dir, 'B_walking.glb'), C: path.join(OUT, dir, 'C_walking.glb') };
    fs.writeFileSync(job, JSON.stringify({ side: d.side, models: Object.keys(glb).map((k) => ({ glb: glb[k], prefix: path.join(SHOTS, `${d.name}_${k}`) })) }));
    await runTool(BLENDER, ['-b', '--factory-startup', '--python-exit-code', '1', '--python', path.join(HERE, 'survey.py'), '--', job], 'SURVEY_OK');
    console.log(`${d.name}: 세 후보의 윤곽이 모든 각도에서 같음`);
}));

const text = (s, y, size) => ({ kind: 'text', text: s, x: 0, y, w: W, size, center: true });
const sheets = DOGS.map((d) => {
    const p = TESTS.find((t) => t.id === d.id).photos[0], top = 150 + d.photoH + 40, block = 120 + FACE + 40;
    const items = [text('이 사진과 가장 닮은 강아지는 몇 번인가요?', 36, 60), { kind: 'image', file: p.file, x: 20, y: 150, w: W - 40, h: d.photoH, rotate: p.rotate, crop: p.crop }];
    ['1', '2', '3'].forEach((n, i) => {
        const y = top + i * block, shot = (v) => path.join(SHOTS, `${d.name}_${key[d.name][n]}_${v}.png`);
        items.push(text(n, y, 90), { kind: 'image', file: shot('face'), x: 10, y: y + 120, w: FACE, h: FACE },
            { kind: 'image', file: shot('angle'), x: W - BODY_W - 15, y: y + 120, w: BODY_W, h: BODY_H }, { kind: 'image', file: shot('side'), x: W - BODY_W - 15, y: y + 120 + BODY_H, w: BODY_W, h: BODY_H });
    });
    return { out: path.join(OUT, 'survey', `${d.name}.png`), w: W, h: top + 3 * block, items };
});
const spec = path.join(SHOTS, 'sheets.json');
fs.writeFileSync(spec, JSON.stringify({ sheets }));
await runTool('powershell.exe', ['-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', path.join(HERE, '..', 'compose.ps1'), '-Spec', spec], 'COMPOSE_OK');
fs.rmSync(spec);
sheets.forEach((s) => console.log(`저장: ${s.out} (${s.w}x${s.h}, ${(fs.statSync(s.out).size / 1e6).toFixed(1)}MB)`));
