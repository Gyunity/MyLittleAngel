// 비교 그림: 이름표가 있는 그림, 얼굴 확대, 이름을 가린 A/B
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { spawnSync } from 'node:child_process';
import { BLENDER, HERE } from './config.mjs';

const VIEW = { front: '정면', side: '옆', back: '뒤', face: '얼굴' };

export function runTool(exe, args, okText) {
    const r = spawnSync(exe, args, { encoding: 'utf8', maxBuffer: 64e6, windowsHide: true });
    if (r.error || r.status !== 0 || !r.stdout?.includes(okText))
        throw new Error(`${path.basename(exe)} 실패: ${r.error?.message ?? ''}\n${(r.stdout ?? '').slice(-800)}\n${(r.stderr ?? '').slice(-1200)}`);
}

/** 새 방식이 A인지 B인지. 한 번 정하면 파일에 남겨 다시 그려도 그대로 두고, 세 시험이 모두 같은 쪽이 되지는 않게 한다. */
export function loadAnswers(file, tests) {
    if (fs.existsSync(file)) return JSON.parse(fs.readFileSync(file, 'utf8')).answers;
    let sides;
    do sides = tests.map(() => (crypto.randomInt(2) ? 'A' : 'B')); while (new Set(sides).size < 2);
    const answers = Object.fromEntries(tests.map((t, i) => [t.id, { 새방식: sides[i], 지금방식: sides[i] === 'A' ? 'B' : 'A' }]));
    fs.mkdirSync(path.dirname(file), { recursive: true });
    fs.writeFileSync(file, JSON.stringify({ 설명: '물어보기 전에는 열지 마세요. 시험 번호별 정답', answers }, null, 2));
    return answers;
}

/** items: [{ test, newGlb }] */
export function makeSheets({ items, allTests, outDir, log = console.log }) {
    const dir = path.join(outDir, 'compare'), blindDir = path.join(outDir, 'blind_AB'), tmp = path.join(outDir, 'compare', 'renders');
    for (const d of [dir, blindDir, tmp]) fs.mkdirSync(d, { recursive: true });
    const answers = loadAnswers(path.join(outDir, 'blind_answer', 'answers.json'), allTests);
    const pre = (t, who) => path.join(tmp, `test${t.id}_${who}`), shot = (t, who, v) => `${pre(t, who)}_${v}.png`;

    log('Blender로 그리는 중입니다.');
    const jobs = path.join(tmp, 'jobs.json');
    fs.writeFileSync(jobs, JSON.stringify({
        size: 900, models: items.flatMap(({ test: t, newGlb }) => [
            { glb: t.current, prefix: pre(t, 'current') }, { glb: newGlb, prefix: pre(t, 'new') }, { glb: t.template, prefix: pre(t, 'template') }]),
    }));
    runTool(BLENDER, ['-b', '--factory-startup', '--python-exit-code', '1', '--python', path.join(HERE, 'compare.py'), '--', jobs], 'RENDER_OK');

    const text = (s, x, y, w, size = 30, center = true) => ({ kind: 'text', text: s, x, y, w, size, center });
    const image = (file, x, y, w, h, extra = {}) => ({ kind: 'image', file, x, y, w, h, ...extra });
    const photo = (p, x, y, w, h, crop = p.crop) => image(p.file, x, y, w, h, { rotate: p.rotate, crop });
    const sheets = [], made = [];
    const add = (out, w, h, list) => { sheets.push({ out, w, h, items: list }); made.push(out); };

    for (const { test: t } of items) {
        const C = 440, L = 460, TOP = 120, views = ['front', 'side', 'back'];
        // 1) 이름표가 있는 비교
        const rows = [['Meshy에 보낸 이미지', null], [`지금 방식 (${t.currentName})`, 'current'], [`새 방식 (틀 ${t.templateName})`, 'new']];
        const a = [text(t.title, 0, 20, L + C * 3, 40), text('원본 사진', 0, 76, L)];
        t.photos.forEach((p, i) => a.push(photo(p, 10, TOP + 10 + i * 460, L - 20, 440)));
        views.forEach((v, i) => a.push(text(VIEW[v], L + i * C, 76, C)));
        rows.forEach(([label, who], r) => {
            const y = TOP + r * (C + 50);
            a.push(text(label, L, y, C * 3, 28));
            views.forEach((v, i) => a.push(image(who ? shot(t, who, v) : t.views[i], L + i * C + 10, y + 45, C - 20, C - 10)));
        });
        add(path.join(dir, `test${t.id}_compare.png`), L + C * 3, TOP + 3 * (C + 50) + 10, a);

        // 2) 얼굴 확대. 틀의 원래 얼굴은 눈·코가 파인 자리를 보여 주는 기준
        const F = 620, face = t.photos.find((p) => p.face), cells = [
            ['원본 사진', (x, y, s) => photo(face, x, y, s, s, face.face)],
            ['Meshy에 보낸 정면', (x, y, s) => image(t.views[0], x, y, s, s, { crop: t.viewFace })],
            [`지금 방식 (${t.currentName})`, (x, y, s) => image(shot(t, 'current', 'face'), x, y, s, s)],
            [`새 방식 (틀 ${t.templateName})`, (x, y, s) => image(shot(t, 'new', 'face'), x, y, s, s), true],
            [`틀의 원래 얼굴 (${t.templateName})`, (x, y, s) => image(shot(t, 'template', 'face'), x, y, s, s), true]];
        const f = [text(`${t.title} 얼굴`, 0, 20, F * 3, 40), text('아래 두 얼굴은 모양이 같습니다. 붉은 선을 기준으로 눈과 코 위치를 비교하세요.', 0, 84 + F * 2 + 130, F * 3, 26)];
        cells.forEach(([label, draw, grid], i) => {
            const row = i < 3 ? 0 : 1, x = row ? F / 2 + (i - 3) * F : i * F, y = 84 + row * (F + 60);
            f.push(text(label, x, y, F), draw(x + 10, y + 50, F - 20));
            if (grid) f.push({ kind: 'grid', x: x + 10, y: y + 50, w: F - 20, h: F - 20 });
        });
        add(path.join(dir, `test${t.id}_face.png`), F * 3, 84 + F * 2 + 190, f);

        // 3) 이름을 가린 A/B. 원본 사진 말고는 방식을 알 수 있는 말을 쓰지 않는다
        const S = 400, G = 60, W = S * 4 + G * 3, side = { A: answers[t.id].새방식 === 'A' ? 'new' : 'current', B: answers[t.id].새방식 === 'B' ? 'new' : 'current' };
        const b = [text('어느 쪽이 이 사진의 강아지 같아요?', 0, 24, W, 44)];
        const pw = 560, px = (W - pw * t.photos.length) / 2;
        t.photos.forEach((p, i) => b.push(photo(p, px + i * pw + 10, 110, pw - 20, 500)));
        ['A', 'B'].forEach((k, n) => {
            const x = G + n * (S * 2 + G);
            b.push(text(k, x, 630, S * 2, 60));
            ['front', 'side', 'back', 'face'].forEach((v, i) => b.push(image(shot(t, side[k], v), x + (i % 2) * S + 5, 730 + Math.floor(i / 2) * S + 5, S - 10, S - 10)));
        });
        add(path.join(blindDir, `question${t.id}.png`), W, 730 + S * 2 + 30, b);
    }
    const spec = path.join(tmp, 'sheets.json');
    fs.writeFileSync(spec, JSON.stringify({ sheets }));
    runTool('powershell.exe', ['-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', path.join(HERE, 'compose.ps1'), '-Spec', spec], 'COMPOSE_OK');
    fs.rmSync(spec); // A/B 정답을 짐작할 수 있는 중간 파일은 남기지 않음
    return made;
}
