// 시험 3개의 파일 경로와 한도. 다른 파일에는 경로를 쓰지 않는다.
import path from 'node:path';
import { fileURLToPath } from 'node:url';

export const HERE = path.dirname(fileURLToPath(import.meta.url));
export const ROOT = path.resolve(HERE, '..', '..');
export const OUT_DIR = 'D:\\MLA_results\\20261231_template';
export const BLENDER = process.env.BLENDER_EXE || 'C:\\Program Files\\Blender Foundation\\Blender 4.4\\blender.exe';
export const API_BASE = 'https://api.meshy.ai/openapi/v2';

export const CREDITS_PER_TEST = 10;
export const MAX_CREDITS = 30;
export const MAX_POSTS = 3;
export const TEXTURE_SIZE = 2048;

const DOGS = path.join(process.env.USERPROFILE ?? '', 'AppData', 'LocalLow', 'Gyunity', 'MyLittleAngel', 'dogs');
const dog = (id, ...rest) => path.join(DOGS, id, ...rest);
const E8CF = '20261212-022840-e8cf', C6C5 = '20261223-022739-6c5c', EE42 = '20261213-010721-ee42', A8A10 = '20261212-022316-8a10';

// photos: rotate = 시계 방향 회전, crop/face = 회전한 뒤의 [왼쪽, 위, 오른쪽, 아래] 비율
// viewFace = 보낸 정면 이미지에서 얼굴 부분
export const TESTS = [
    {
        id: 1, dir: 'test1_song', title: '시험 1: 틀 SampleDog + 송이', templateName: 'SampleDog',
        template: path.join(ROOT, 'Assets', 'StreamingAssets', 'SampleDog.glb'),
        views: [1, 2, 3].map((n) => dog(E8CF, 'preview', `view_${n}.png`)),
        current: dog(E8CF, 'model.glb'), currentName: 'e8cf',
        photos: [
            { file: dog(E8CF, 'input', 'photo_1.jpg'), rotate: 90, crop: [0.28, 0.33, 0.88, 0.77], face: [0.33, 0.36, 0.60, 0.53] },
            { file: dog(E8CF, 'input', 'photo_2.jpg'), rotate: 90, crop: [0.25, 0.33, 0.75, 0.68] },
        ],
        viewFace: [0, 0.05, 1, 0.42],
    },
    {
        id: 2, dir: 'test2_pom', title: '시험 2: 틀 e8cf + 포메', templateName: 'e8cf',
        template: dog(E8CF, 'model.glb'),
        // 지금 방식 모델을 만들 때 쓴 세트가 fix2
        views: [1, 2, 3].map((n) => dog(C6C5, 'preview', `fix2_view_${n}.png`)),
        current: 'D:\\MLA_results\\20261223_pom_6c5c\\walking.glb', currentName: '6c5c',
        photos: [{ file: dog(C6C5, 'input', 'photo_1.jpg'), rotate: 0, crop: [0.25, 0.15, 0.82, 0.95], face: [0.57, 0.18, 0.80, 0.55] }],
        viewFace: [0, 0.05, 1, 0.42],
    },
    {
        id: 3, dir: 'test3_dachshund', title: '시험 3: 틀 ee42 + 닥스훈트', templateName: 'ee42',
        template: dog(EE42, 'model.glb'),
        views: [1, 2, 3].map((n) => dog(A8A10, 'preview', `view_${n}.png`)),
        current: dog(A8A10, 'model.glb'), currentName: '8a10',
        photos: [{ file: dog(A8A10, 'input', 'photo_1.jpg'), rotate: 0, crop: [0.08, 0.63, 0.82, 0.98], face: [0.52, 0.65, 0.80, 0.82] }],
        viewFace: [0, 0.05, 1, 0.45],
    },
];
