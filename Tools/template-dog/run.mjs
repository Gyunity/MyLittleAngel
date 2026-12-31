// 틀 모델에 무늬만 입히는 시험. 사용법은 README.md
//   node run.mjs            무료 확인 (기본값)
//   node run.mjs send --test 1 --pay   유료 10크레딧
//   node run.mjs resume | compare | bake --test N   무료
import fs from 'node:fs';
import path from 'node:path';
import { API_BASE, BLENDER, HERE, OUT_DIR, ROOT, TESTS, TEXTURE_SIZE } from './config.mjs';
import { MeshyClient, Ledger, readKey } from './meshy.mjs';
import { Flow } from './flow.mjs';
import { readGlb } from './glb.mjs';
import { makeSheets, runTool } from './sheets.mjs';

const [cmd = 'check', ...rest] = process.argv.slice(2);
const testId = rest.includes('--test') ? rest[rest.indexOf('--test') + 1] : null;

async function main() {
    if (!['check', 'send', 'resume', 'compare', 'bake'].includes(cmd)) throw new Error('명령은 check, send, resume, compare, bake 중 하나입니다');
    fs.mkdirSync(OUT_DIR, { recursive: true });
    const ledger = new Ledger(OUT_DIR);
    const online = ['check', 'send', 'resume'].includes(cmd);
    const client = online ? new MeshyClient({ apiBase: API_BASE, key: readKey(path.join(ROOT, '.env')) }) : null;
    const flow = new Flow({ tests: TESTS, outDir: OUT_DIR, client, ledger });

    if (cmd === 'check') await flow.check();
    if (cmd === 'send') await ledger.locked(() => flow.send(testId, rest.includes('--pay')));
    if (cmd === 'resume') await ledger.locked(() => flow.resume());
    if (cmd === 'compare') {
        const items = TESTS.map((t) => ({ test: t, newGlb: flow.file(t, 'walking.glb') })).filter((x) => fs.existsSync(x.newGlb));
        if (!items.length) throw new Error('아직 만든 모델이 없습니다. 시험 1을 먼저 보내세요');
        for (const f of makeSheets({ items, allTests: TESTS, outDir: OUT_DIR })) console.log(`저장: ${f}`);
        console.log(`A/B 정답(물어본 뒤에 열기): ${path.join(OUT_DIR, 'blind_answer', 'answers.json')}`);
    }
    if (cmd === 'bake') {
        const t = flow.test(testId), out = flow.file(t, 'baked_color.png');
        if (!fs.existsSync(flow.file(t, 'result.glb'))) throw new Error('받은 결과가 없습니다');
        if (ledger.get(t.id)?.uv?.ok) throw new Error('UV가 같아서 다시 구울 필요가 없습니다');
        runTool(BLENDER, ['-b', '--factory-startup', '--python-exit-code', '1', '--python', path.join(HERE, 'bake.py'), '--', flow.file(t, 'result.glb'), flow.file(t, 'sent_model.glb'), out, String(TEXTURE_SIZE)], 'BAKE_OK');
        flow.writeModels(t, readGlb(t.template), fs.readFileSync(out));
        console.log('다시 구운 그림으로 만들었습니다. 다음 시험은 계속 막혀 있습니다.');
    }
}

main().catch((e) => { console.error(`멈춤: ${e.message}`); process.exitCode = 1; });
