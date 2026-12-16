# 리깅용 이미지 프롬프트 기록

`MeshyDefaults.cs`에서 정리해 뺀 프롬프트의 원문과 결과. 코드에는 v2(비교용), v3f(기본값), 수정 모드 "꼬리 털까지 들기"(tail-fur-fix)만 남아 있다 (2026-12-12, 12/13에 시험한 v3g도 정리함).

예전 job.json의 `promptVersion`이 아래 버전이면 job은 그대로 열리고 '진행'·'이어하기'(이미 만든 이미지로 3D부터)도 된다. 리깅용 이미지를 새로 만들어야 하는 경우('다시 만들기' 등)는 프롬프트 원문이 코드에 없어서 유료 요청 전에 멈춘다. 새 job으로 시작하면 된다.

## 공통 앞 4줄 (R2PromptBase)

v2~v3g 모두 이 4줄로 시작한다 (v3d는 v2 전체로 시작).

```
Using the reference photos of this specific dog, create the same dog standing on all four legs in a neutral pose.
Keep the exact coat color, markings, ear shape, face, and body proportions. Do not make the markings symmetric.
Legs straight and clearly separated, tail visible, head facing forward, mouth closed.
Plain white background, even lighting, no collar or accessories.
```

## 정리한 리깅용 프롬프트 (새 job)

### v3a: 꼬리 안 닿게 (12/09 추가)

공통 4줄 다음:

```
Keep the tail's natural shape, but the tail and its tip must not touch the back or any part of the body. Leave a clear gap at least as wide as the tail itself between the tail and the body.
```

결과: "꼬리 두께만큼 틈" 같은 기준은 지키지 않았다 (12/12 유저 확인).

### v3b: 꼬리 뻗기 (12/09 추가)

공통 4줄 다음:

```
Show the tail extended straight out behind the body, slightly raised, not curled, held clearly away from the back and the hind legs, so its full length is visible.
```

결과 (12/09): 초록 스카프가 다시 나왔고, 꼬리 방향이 각도(뷰)마다 달랐다.

### v3c: 옷 금지 + 꼬리 뒤로 (12/12, A)

공통 4줄 다음:

```
No bandana, scarf, collar, clothing or harness.
The tail points straight back and slightly up in every view, clearly separated from the back, with a small visible gap between the tail and the back.
```

v2의 "a curled tail stays curled"는 "꼬리를 뒤로 곧게"와 충돌해서 뺐다.

결과 (A 비숑, 사진 3장): 꼬리는 등에서 떨어졌지만 원래 말린 꼬리 모양이 사라짐.

### v3d: 말린 꼬리 유지 + 옷 무시 (12/12, A)

v2 전체(공통 4줄 + 아래 첫 줄) 다음:

```
Keep the tail's natural shape (a curled tail stays curled), but hold it slightly raised so it does not touch or lie on the back, with a small visible gap between the tail and the back.
Some photos show the dog wearing clothes or accessories. Use those photos only for the face, fur color, fur texture and body proportions. Draw the dog completely bare, with no bandana, scarf, collar, clothing or harness.
The tail curls upward in a loose hook or question-mark shape, held up behind the hips. The tail tip always stays behind the base of the tail and never reaches forward over the back. From the side, the background is visible through the curl.
```

같은 날 처음에는 옷 줄이 `No bandana, scarf, collar, clothing or harness.`였고, 사진도 clothes를 뺀 2장(full, face)이었다. 이후 위의 옷 무시 문장과 사진 3장으로 바꿨다.

결과 (A, 사진 3장): 옷 제거와 몸 비율은 좋음. 말린 꼬리의 늘어진 털이 엉덩이 위로 내려와 닿음 → 수정 모드 "꼬리 털까지 들기"로 고침.

### v3e: 오늘 합본 (12/12, A·B)

공통 4줄 다음:

```
The tail includes all of its long fur and plume, not just the curl. Keep the tail's natural curled shape, but lift the whole tail, fur included, so the curl opens upward and the fur tips point up and back, not down. No hair of the tail touches the hips or the back; the background is clearly visible under the entire tail.
Some photos show the dog wearing clothes or accessories. Use those photos only for the face, fur color, fur texture and body proportions. Draw the dog completely bare, with no bandana, scarf, collar, clothing or harness.
Keep the exact body proportions and leg length from the photos. Do not make the legs longer or the body slimmer than in the photos.
```

꼬리 문장은 수정 모드 tail-fur-fix에서 성공한 표현. v2·v3d의 꼬리 문장은 모두 이걸로 바꿨다 (v3d의 "tail tip always stays behind the base of the tail" 문장도 빠짐).

결과:
- A 비숑 (사진 3장, job `20261212-015059-352a`): 이미지 좋음. 3D 꼬리-등 측정이 처음엔 0.4cm로 잡혀 흔들기 x0.37로 줄었지만, 꼬리 털 속 정점(꼬리 가중치 0.24, 꼬리 뿌리 뒤 4.9cm·위 9.2cm)이 '몸'으로 잡힌 것이었다. 30°로 흔들어도 육안으로 문제없음. 꼬리 뿌리보다 뒤쪽 몸 정점을 측정에서 뺀 뒤 3.9cm, x1.
- B 닥스훈트 (사진 1장): 다리와 목줄 제거는 잘 됨. 곧은 꼬리가 길어지고, 없던 털이 생기고, 위로 말림 → 견종에 맞지 않음. v3f로 바꿈.

### v3g: 등에 얹힌 꼬리도 세워 떼기 (12/13, A·B·D, 채택 안 함)

말린 꼬리 견종 시험용. v3f에서 꼬리 문장만 바꿨고, 옷 문장과 비율 문장은 v3f와 같다. 공통 4줄 다음:

```
The tail includes all of its long fur and plume. Keep the tail's length, thickness, fur length and color as in the photos, and do not add fur, a plume or a curl that is not there. Even if the tail rests on the back or hips in the photos, lift the whole tail, fur included, so it stands up and away from the body: the fur tips point up and back, not down onto the back. No hair of the tail touches the back, hips or legs; the background is clearly visible between the entire tail and the body.
Some photos show the dog wearing clothes or accessories. Use those photos only for the face, fur color, fur texture and body proportions. Draw the dog completely bare, with no bandana, scarf, collar, clothing or harness.
Keep the exact body proportions and leg length from the photos. Do not make the legs longer or the body slimmer than in the photos.
```

결과 (12/13):
- A 비숑 (사진 3장): 꼬리 끝이 등에 거의 닿음. v3f보다 나빠짐.
- B 닥스훈트 (사진 1장): 곧은 꼬리가 위로 들림. 견종에 맞지 않음.
- D 포메라니안 (사진 1장, height_meters 0.5): 꼬리와 몸 사이에 틈이 생김. 나아짐.

포메는 나아졌지만 A·B가 나빠져 채택하지 않음. 기본값은 v3f 그대로. 관련 계획: 보호자 확인 화면의 '꼬리 떼기' 버튼 (Docs/day6-plan.md).

> 12/16: 꼬리 떼기 버튼 → AI 자동 확인으로 변경 (day6-plan.md)

### 지금 기본값: v3f

v3e에서 꼬리 문장만 견종 무관하게 바꿈. 원문은 `MeshyDefaults.R2PromptV3f`. A 비숑, B 닥스훈트 둘 다 잘 나와서 12/12 기본값으로 정함. v3g 시험(12/13) 뒤에도 기본값 유지.

## 정리한 수정 모드 프롬프트 (이전 이미지 고치기, input_task_id)

### tail-fix: 꼬리만 고치기 (12/09)

```
Keep this exact dog identical in every view: same face, eyes, coat, colors, body shape and pose. Change only the tail: lift it slightly so the tail and its tip do not touch the back, leaving a clear gap about as wide as the tail itself. No collar or accessories.
```

결과 (12/09, 작업 `01a259c4-441c-7278-9b07-4bf12736e8ab`): 얼굴은 유지됐지만, 3D에서 꼬리가 여전히 등에 붙었다.

### leg-short: 다리 짧게 (12/12)

```
Change only the legs and body proportions. Make the legs noticeably shorter: the visible leg below the belly is shorter than the depth of the chest. The body looks long and sturdy, low to the ground, like a bichon frise. Keep the face, fur, color, and the tail exactly as it is, including the clear gap under the tail.
```

결과 (12/12): 꼬리 털 고치기 결과(`01a267cf…`)를 입력으로 작업 `01a267d6-a492-717a-891d-3660a906bddb` 생성 (SUCCEEDED). 다리가 짧아지지 않고 오히려 길어졌다. 3D는 이 결과가 아니라 꼬리 털 고치기 결과로 만들었다.

배운 점: 수정 모드는 부분 수정(꼬리 등)은 잘하지만 몸 비율 변경은 못한다. 다리 길이·몸 비율은 새로 만들 때 프롬프트로 다뤄야 한다 → v3e/v3f의 비율 유지 문장("Keep the exact body proportions and leg length from the photos…").

### 남긴 것: tail-fur-fix (꼬리 털까지 들기)

v3d 결과(`01a267c6…`)를 입력으로 `01a267cf-3d47-744d-a6c4-6d45c584785a` 생성. 결과 좋음 (12/12 유저 확인). 이 표현이 v3e 꼬리 문장이 됐다. 이어서 3D `01a267d9…` → remesh `01a267dd…` → rig `01a267e0…`.
