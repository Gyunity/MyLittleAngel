# 리깅용 이미지 프롬프트 기록

`MeshyDefaults.cs`에서 정리해 뺀 프롬프트의 원문과 결과. 코드에는 v2(비교용), v3f(기본값), v3h(12/22, 시험 전), 수정 모드 "꼬리 털까지 들기"(tail-fur-fix, 12/22부터 비교용)와 "꼬리 닿은 곳만 떼기"(tail-detach, 12/22 자동 수정, 검증 전)만 남아 있다 (2026-12-12, 12/13에 시험한 v3g도 정리함).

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

### v3h: 말린 꼬리는 엉덩이 뒤·위로, 모양·털 양은 그대로 (12/22 추가, **시험 전**, 기본값 아님)

원문은 `MeshyDefaults.R2PromptV3h`. 공통 4줄 다음:

```
Keep the tail's natural shape from the photos: the same curl, length, thickness, fur length and amount of fur. Do not add fur, a plume, spikes or an extra curl, and do not make the tail bigger or fluffier. Carry the tail high and behind the hips, as an alert dog does: the curl sits above and behind the base of the tail, not on top of the back. The tail tip and all hanging fur stay behind the base of the tail and never rest on the back or hips. If the tail in the photos is straight or hangs down, keep it straight and hold it slightly away from the hips instead of curling it. In the side view, a clear band of white background is visible between the whole tail, including its tip and fur, and the outline of the back and hips.
```

그 뒤에 v3f와 같은 옷 문장, 비율 문장이 온다.

만든 이유:
- v3f는 사진에서 꼬리가 등에 얹힌 포메가 닿았다 (3464).
- v3d·v3g처럼 꼬리를 세우는 문구는 털을 더 그리거나 끝이 등에 닿았고, 곧은 꼬리 견종은 꼬리가 들렸다.
- 그래서 모양·털 양 유지를 못 박고, 곧은 꼬리는 곧게 두라는 줄을 넣었다.

예상 위험: 포메·시바처럼 원래 꼬리가 등 위에 얹히는 견종에는 실제와 다른 자세라서 지시가 무시될 수 있다.

결과 (12/22, job 사진으로 재생성, 사용자 판정. 자세한 표는 Docs/day6-plan.md):
- D 포메 (3464, 2회): 2/2 분리, 포메다움 유지, 앞모습 정면. 1회차는 틈이 아주 작음. 같은 사진의 v3f는 닿음.
- A 송이 (e8cf, 2회): 2/2 분리. 꼬리 털이 곱슬에서 가는 털로 바뀜, 2회차는 털끝이 불꽃 모양 (가시 경향).
- B 닥스훈트 (8a10, 2회): 1/2 꼬리가 낫처럼 높이 들림 + 3/4 뷰·뒷모습 없음. 1/2 정상.

전체 기본값으로는 채택 안 함 (기본값 v3f 유지). 12/22 구현: v3f 생성 뒤 tc-v1과 tc-v3가 모두 닿음일 때만 파이프라인이 v3h로 재생성 (tailFixPrompt "v3h-regen"). tc-v3가 안 닿음이면 tail-detach. Docs/day6-plan.md "두 단계 꼬리 처리". (확인 판단은 d51e 뒤 tc-v4)

파이프라인 실기 (12/22 저녁, 포메 425d): v3f 닿음 → tc-v4 닿음 → v3h 재생성 → 재판단 tc-v1 **닿음** ("꼬리 털 끝이 엉덩이에 닿아 배경이 보이지 않음"). 425d와 3464 1회차처럼 닿은 경우는 꼬리 끝과 늘어진 털이 엉덩이 쪽으로 내려온 것이었다 (사용자 관찰).

### v3h2: v3h + 꼬리 끝·털이 엉덩이 쪽으로 내려오지 않게, 넓은 배경 띠 (12/22 저녁 추가, **시험 전**, 기본값 아님)

원문은 `MeshyDefaults.R2PromptV3h2`. 공통 4줄 다음:

```
Keep the tail's natural shape from the photos: the same curl, length, thickness, fur length, amount of fur and fur texture. Do not add fur, a plume, spikes or an extra curl, and do not make the tail bigger or fluffier. Carry the tail high and behind the hips, as an alert dog does: the curl sits above and behind the base of the tail, not on top of the back. The tail tip and every tuft of tail fur point up or backward; they never droop or hang down toward the hips, rump or hind legs, and never rest on the back or hips. If the tail in the photos is straight or hangs down, keep it straight and hold it slightly away from the hips instead of curling it. In the side view, a wide band of white background is clearly visible between the whole tail, including its tip and all of its fur, and the outline of the back, hips and hind legs.
```

그 뒤에 v3f와 같은 옷 문장, 비율 문장이 온다.

v3h에서 바꾼 것:
- 유지 목록에 "fur texture"를 더했다 (송이 곱슬 → 가는 털 부작용).
- "tail tip and all hanging fur stay behind the base…"를 "끝과 모든 털 뭉치는 위나 뒤를 향하고 엉덩이·엉덩이 뒤쪽·뒷다리 쪽으로 처지거나 내려오지 않는다"로 바꿨다.
- 배경 띠를 "clear"에서 "wide … clearly visible"로 바꾸고, 윤곽에 뒷다리를 더했다.
- 털을 더하지 않는다, 가시·부풀림 금지 문장은 그대로 뒀다.

예상 위험:
- "point up or backward"가 닥스형 곧은 꼬리를 낫처럼 들 수 있다 (v3h 8a10 1회차와 같은 쪽). 곧은 꼬리 문장은 그대로 남겼다.

쓰는 곳: 파이프라인 2번째 꼬리 재생성 (`TailRegen2PromptVersion`, tailFix2Prompt "v3h2-regen"). 1번째 재생성은 아직 v3h (`TailRegenPromptVersion`). 시험: 디버그 창 job 425d → "… v3h2로 (요청 안 보냄)".

결과 (12/22 밤, 425d 포메 사진, 3회, 사용자 판정): **3/3 닿음**. 꼬리 끝이 등·엉덩이로 돌아와 닿았다.
결론: 말림을 유지하는 방식(v3h, v3h2)으로는 포메형 꼬리를 몸에서 떼지 못한다. 파이프라인 상수는 아직 그대로 (사용자 결정 전).

### v3i: 꼬리를 곧게 뒤로 뻗기 → 앱에서 뼈로 말기 (12/22 밤 추가, **시험 전**, 기본값 아님)

방향 전환: 이미지에서는 꼬리를 곧게 만들고, 말린 모양은 앱에서 꼬리 뼈를 굽혀 만든다.

원문은 `MeshyDefaults.R2PromptV3i`. 공통 4줄 다음:

```
In every view, the tail extends straight backward from its base, level with the back or angled slightly upward, and points in the same direction in all views. Do not curl, bend or loop the tail, even if it is curled in the photos. Keep the tail's fur texture, fur length, amount of fur and color exactly as in the photos: straightening the tail must not make the fur look longer, thinner, smoother or fluffier. Keep the tail the same length as in the photos; do not make it longer when straightening it. Do not add fur, a plume or spikes. In the side view, a wide band of white background is clearly visible between the whole tail, including its tip and all of its fur, and the outline of the back and hips.
```

그 뒤에 v3f와 같은 옷 문장, 비율 문장이 온다.

예상 위험:
- 말린 꼬리를 펴면 실제보다 길어 보이거나 털이 가늘어질 수 있다. 그래서 길이·털 유지 문장을 넣었다.
- 뷰마다 꼬리 방향이 다르면 3D에서 꼬리가 갈라질 수 있다. 그래서 "모든 뷰에서 같은 방향"을 넣었다.
- 꼬리 뼈 조사 결과 곧은 긴 꼬리는 뼈 6~8개, 말린 꼬리는 2~5개였다. 곧게 펴면 뼈가 더 많이 들어가 앱에서 말기 쉬울 것으로 기대한다 (Docs/day6-plan.md "꼬리 뼈 조사").

쓰는 곳: 시험만. 파이프라인 기본값(v3f)과 자동 재생성 상수(v3h, v3h2)는 그대로.

결과 (12/22 밤, 425d 포메 사진, 사용자 판정):
- 옆·뒤 모습: 꼬리가 확실히 몸에서 떨어졌고, 포메 털 질감도 유지됐다.
- 앞모습 2장: 모두 꼬리가 몸 옆으로 삐져나왔다. 3D에서 꼬리가 휘거나 갈라질 위험이 있다.

### v3i2: v3i + 앞모습 정면, 꼬리는 몸 뒤에 가림 (12/22 밤 추가, **시험 전**, 기본값 아님)

원문은 `MeshyDefaults.R2PromptV3i2`. v3i 꼬리 문장 전체 뒤, 옷 문장 앞에 다음을 더했다:

```
In the front view, the dog faces the camera squarely, with the body straight toward the camera, not turned to either side. Because the tail points straight back, it is hidden behind the body in the front view; at most its tip shows above the back. Do not draw the tail beside the body or sticking out to the left or right in the front view.
```

쓰는 곳: 시험만. 디버그 창 job 425d → "… v3i2로 (요청 안 보냄)". 프롬프트 목록에서 v3i로 바꿔 비교할 수도 있다.

결과 (12/22 밤, 425d 포메 사진, 3D·리메시·리깅 확인까지, 사용자 판정):
- 앞모습: 해결.
- 꼬리: 3D까지 몸에서 분리됐다.
- 꼬리 털: 매끈해졌다.
- 리깅 확인: riggable=False, limbs_not_separated. 가슴·허벅지 털이 다리 위쪽을 덮어 몸통 아래 다리가 짧게 보인다. 리깅 확인은 미리보기 이미지를 보고 판단한다 (Docs/day6-plan.md "v3i2 포메 3D 시험").

그 뒤 같은 remesh로 리깅을 보냈고 SUCCEEDED (리깅 확인 False였지만 성공). walking.glb에서 꼬리가 따로 움직이고 다리도 정상이다.

### v3i3 (12/22 밤 추가, 시험 전)

v3i2 문장은 전부 그대로 두고 꼬리 털 양 문장을 더했다. v3i2에서 포메 꼬리 털이 매끈해진 것에 대한 대응이다. 원문은 `MeshyDefaults.R2PromptV3i3`.

더한 문장 (v3i2의 "Do not add fur, a plume or spikes." 바로 뒤):

> Match the amount of tail fur to the photos: if the tail is bushy in the photos, draw it just as bushy, with the same full, soft fur; if the tail fur is short or thin in the photos, keep it just as short and thin. Straightening the tail must not reduce its fur or make it look sleek, smooth or stick-like. Do not add extra fur, spikes or puffiness beyond what the photos show.

- v3i2의 "must not make the fur look … fluffier" 문장은 남겼다. "사진보다 더 부풀리지 말라"는 뜻이라 새 문장("사진만큼 풍성하게")과 함께 쓴다.
- 위험:
  - 풍성함을 강조하면 꼬리 털이 몸 쪽으로 퍼져 배경 띠가 좁아질 수 있다.
  - 짧은 털 견종(닥스)에서 털이 늘어날 수 있다. 송이·닥스 시험에서 확인한다.
- 쓰는 곳: 시험만. 디버그 창 job 425d → "… v3i3로 (요청 안 보냄)".
- 다리 문장 후보 (다리가 가슴·배 아래로 다 보이고, 다리 사이 배경, 털 양 유지)는 day6-plan.md에 있다. 리깅이 확인 False에도 성공해서 이번에는 넣지 않았다.

결과 (12/22 밤, 425d 포메 1회, 사용자 판정):
- 꼬리 털: 풍성해졌다.
- 꼬리 모양: 곧게 뻗지 않고 v3h처럼 위로 말려 등 쪽을 향했다.
- 앞모습: 꼬리가 다시 몸 옆으로 나왔다.
- 해석 (사용자): "사진처럼 풍성하게"가 포메의 말린 자세까지 불러온 것 같다. 사진 속 꼬리를 기준으로 삼으라고 하면 털만이 아니라 꼬리 자세도 따라온다.

### v3i4 (12/22 밤 추가, 시험 전)

v3i3에서 꼬리가 다시 말린 것에 대한 대응이다. 원문은 `MeshyDefaults.R2PromptV3i4`.
- **맨 앞**: 모든 뷰에서 꼬리는 뿌리부터 뒤로 곧게, 등 높이. 위로 말리거나 등 위로 올라가거나 등에 얹히지 않는다.
  - v3i2의 "말지 않음(사진에서 말려 있어도)" 문장과 "펴면서 길게 하지 않음" 문장은 남겼다.
  - "level with the back or angled slightly upward"에서 "살짝 위로"를 뺐다.
- **털**: 꼬리 털은 이 강아지의 몸 털과 같은 길이·밀도·질감이다. 몸 털이 길고 풍성하면 꼬리도 길고 풍성하게, 짧으면 짧게.
  - 매끈함·막대 모양 금지, 가시·부풀림 금지.
  - "사진 속 꼬리처럼" 표현은 쓰지 않았다. 그래서 v3i2의 "꼬리 털 질감·길이·양·색은 사진 그대로" 문장과 "꼬리 길이는 사진 그대로" 문장의 "as in the photos"를 뺐다.
- **그대로 둔 것**: 옆모습 배경 띠 문장, 앞모습 문장(정면, 꼬리는 몸 뒤에 가림, 옆으로 나오지 않게), 옷·비율 문장.
- **맨 뒤** (비율 문장 다음): "Even when the tail fur is long and full, the tail still extends straight backward at the level of the back and does not curl upward."
- 위험:
  - 꼬리 색은 이제 사진 기준 문장이 없다. 사진 전체에서 따라오긴 하겠지만, 꼬리 끝 색이 다른 강아지는 확인이 필요하다.
  - 몸 털 기준이라, 몸은 길고 꼬리만 짧은 견종은 꼬리 털이 늘어날 수 있다.
- 쓰는 곳: 시험만. 디버그 창 job 425d → "… v3i4로 (요청 안 보냄)".

결과 (12/22 밤, 425d 포메 3회, 사용자 판정):
- 꼬리: 3/3 성공. 곧게 뒤로 뻗었고, 풍성하고, 앞모습에서 가려지고, 몸에서 떨어졌다.
- 털 색이 흔들렸다.
  - 2회차: 크림색이 거의 흰색이 됐다.
  - 1·3회차: 등·옆구리에 진한 베이지 얼룩이 생겼다.
- 원인 (사용자 추정): "as in the photos"를 빼면서 색 문장이 같이 빠졌다.
- 원본 사진 `425d/input/photo_1.jpg` (1장) 털 색:
  - 바탕은 옅은 크림색이고, 무늬나 얼룩은 없다.
  - 해 질 녘 옆빛을 받아, 빛 쪽(얼굴 오른쪽, 등, 엉덩이, 몸 옆)은 따뜻한 살구·베이지로 보인다. 그늘진 아래쪽과 다리는 더 흰빛이다.
  - 꼬리는 몸보다 밝은 거의 흰 크림색이고, 역광이라 털 끝이 하얗게 빛난다. 꼬리는 등 위로 말려 있다.
  - 귀 안쪽은 살구색이다. 몸에는 연회색 하네스가 있다.
  - 해석:
    - 진한 베이지 얼룩은 빛 쪽의 따뜻한 색을 털 무늬로 읽었을 가능성이 있다.
    - 흰색 쪽은 그늘·역광 부분을 따랐을 가능성이 있다.
    - 사진이 한 장뿐이라 색을 가늠할 근거가 적다.

### v3i5 (12/22 밤 추가, 시험 전)

v3i4 문장은 전부 그대로 두고, 털 색 문장을 꼬리 털 문장 바로 뒤(옆모습 배경 띠 문장 앞)에 더했다. 원문은 `MeshyDefaults.R2PromptV3i5`.

처음 더한 문장 (시험 전에 아래 "시험 전 수정"에서 고침):

> The fur color and markings of the body and the tail are exactly the same as in the photos. Do not make the fur lighter or whiter, and do not make it darker. Do not add patches, spots or darker areas that are not in the photos. The tail has the same fur color as the tail in the photos. Only the color and markings follow the photos here; the tail's pose and shape follow the instructions above.

- 사진에 묶는 것은 색과 무늬뿐이다. 마지막 문장으로 꼬리 자세·모양은 사진이 아니라 앞의 지시를 따르게 했다 (말린 자세가 돌아오지 않게).

**시험 전 수정 (12/22 밤, 한 번도 돌리기 전, v3i5를 직접 고침)**

1. 빛 문장을 색 문장 바로 뒤에 더했다:
   > Color differences caused by sunlight, sunset light, shadows or backlight in the photos are not the fur color. Draw the dog's real fur color as it would look under even, bright white light: do not draw the side that catches the light darker, and do not draw the shaded side whiter.
   - 이유: 425d 원본 사진은 무늬 없는 옅은 크림이다. 하지만 노을 옆빛 때문에 빛 받는 쪽(등·옆구리·엉덩이)이 살구·베이지로, 그늘과 역광 쪽은 흰빛으로 보인다.
   - v3i4의 진한 베이지 얼룩(1·3회)과 거의 흰색(2회)이 이 빛 차이를 털 색으로 읽은 결과일 수 있다. 색 문장만으로는 이걸 막지 못한다.
2. 꼬리 색 문장을 바꿨다:
   - 전: "The tail has the same fur color as the tail in the photos."
   - 후: "The tail's fur color and markings are the same as this dog's fur color and markings in the photos."
   - 이유: v3i3에서 "사진 속 꼬리처럼"이 포메의 말린 꼬리 자세까지 불러왔다. "사진 속 꼬리"를 가리키지 않고 강아지 전체의 털 색·무늬를 기준으로 했다.
   - 이 사진은 꼬리가 몸보다 밝게 보이지만, 그것도 역광 영향이 크다고 본다.
3. 마지막 문장 "Only the color and markings follow the photos here; the tail's pose and shape follow the instructions above."는 그대로 두었다.

- 남은 위험:
  - "고른 흰 조명"이 크림색을 흰색 쪽으로 끌 수 있다. 바로 앞의 "더 밝게·하얗게 하지 않음" 문장이 이를 막기를 기대한다.
  - 꼬리 끝 색이 몸과 다른 강아지는 "강아지의 털 색·무늬" 안에 그 차이가 담기는지 확인해야 한다 (무늬로 읽히길 기대).
- 쓰는 곳 (시험 때): 디버그 창 job 425d → "… v3i5로 (요청 안 보냄)".

**결과 (12/22 밤, 425d 포메 3회, 사용자 판정)**

- 털 색: 3회 모두 고른 크림으로 좋아졌다. v3i4의 진한 베이지 얼룩·거의 흰색 문제가 사라졌다.
- 꼬리: 2/3 성공.
  - 1·3회차: 곧게 뒤로, 앞모습 가림, 분리.
  - 2회차: 꼬리가 아래로 처져 엉덩이·뒷다리에 붙었고, 앞모습에도 꼬리가 보였다.
- trial 폴더: 1회차 `20261222-175549_…_v3i5-regen`, 2회차 `20261222-175630_…`, 3회차 `20261222-175705_…`.

**결정 (12/22 밤, 사용자)**

- 자동 재생성(1번째·2번째 모두) 프롬프트를 v3i5로 바꾼다 (`TailRegenPromptVersion`·`TailRegen2PromptVersion` = "v3i5", 기록 이름 v3i5-regen). v3h·v3h2 문구는 남겨 둔다.
- 2/3이라 실패하는 회차가 있으므로, 재생성 뒤 판단은 곧은 꼬리 전용 판단기 tc-v5로 한다 (앞모습에 꼬리가 보이는가, 옆모습에서 꼬리 뿌리 뒤가 몸에 닿는가). 실패면 v3i5로 한 번 더, 그래도 실패면 확인 막기. 자세한 흐름은 day6-plan.md.
- 처음 이미지 기본값은 v3f 그대로다.

**판단기 tc-v5 첫 시험 (12/22 밤, 곧은 꼬리 10세트 × 3회, Haiku 5.5, $0.0202)**

- 결과 파일: `Logs/tail-check/20261222-182953_claude-haiku-5-5_tc-v5_x3.md`. 정확도 8·7·8/10, 오류 0.
- 실패 4세트(v3i 1·2회차, v3i3, v3i5 2회차): 12/12 실패로 잡았다 (놓침 0).
  - 그런데 12번 모두 질문 1(앞모습에 꼬리 보임)로 잡았다.
  - v3i5 2회차는 사용자 판정이 "처져 엉덩이·뒷다리에 붙음"인데, 질문 2는 3번 모두 "처져 있지만 배경이 보임"(안 닿음)이었다.
- 통과 6세트: 18번 중 7번을 실패로 봤다 (헛경보). 모두 질문 2 때문이다.
  - v3i4 3회차 3/3, v3i5 1회차 2/3, v3i4 1회차 1/3, v3i5 3회차 1/3.
  - 관찰 칸의 이유: 꼬리가 살짝 들린 이미지에서 "꼬리 밑선과 엉덩이 사이 간격이 매우 좁아 배경이 명확하지 않음", "위쪽 틈이 얇음".
- 질문 1은 30번 모두 정답과 맞았다. 질문 2는 정답에 기여한 적이 없고 헛경보만 냈다.

**tc-v5 질문 2 수정 (12/22 밤, 사용자 결정, 직접 고침. 질문 1·판정 순서·오류 처리는 그대로)**

- 뿌리 구간: "꼬리 너비 하나"에서 "꼬리 길이의 약 1/3"로 넓혔다. 뿌리 구간은 틈이 좁거나 없어도 닿음으로 보지 않는다.
  - 이유: 곧은 꼬리가 살짝 들리면 뿌리 위·아래에 좁은 쐐기 틈이 생기는 게 정상이다. 헛경보의 대부분이 이 쐐기 틈을 닿음으로 본 것이었다.
- 닿음 기준: 뿌리 구간 바깥에서 꼬리 아래쪽 털이 엉덩이·등·뒷다리 털과 이어져 한 덩어리로 보이면 닿음. 좁아도 배경이 보이면 안 닿음.
- 뺀 문장 (tc-v5에서만, tc-v1~v4는 그대로):
  - "A gap as thin as a thread counts as touching…"
  - "If, beyond the base, you cannot tell whether there is background … answer true."
  - 이유: 말린 꼬리용 tc-v4에서 가져온 보수적 기준이다. 곧은 꼬리에서는 정상 이미지의 좁은 틈을 실패로 만들어 2번째 재생성·막힘을 늘렸다.
- 관찰 칸 side_tail_note: 뿌리 바깥 꼬리 아래로 배경이 어디부터 어디까지 보이는지(또는 안 보이는지)를 먼저 적고, 그다음 꼬리 방향을 적게 했다.
- 위험:
  - 기준이 느슨해져 질문 2가 놓치는 쪽으로 기울 수 있다. 다만 지금도 질문 2는 실제 닿음(v3i5 2회차)을 못 잡았다.
  - 처졌는데 앞모습에 꼬리가 안 보이는 이미지는 아직 시험 세트에 없다.
- 원문은 `ClaudeTailContactChecker.QuestionPromptV5`.

**tc-v5 새 기준 재시험과 확정 (12/22 밤, 같은 10세트 × 3회, Haiku 5.5, $0.0175)**

- 결과 파일: `Logs/tail-check/20261222-183613_claude-haiku-5-5_tc-v5_x3.md` (이전 기준은 `20261222-182953`).
- 정확도 30/30 (회차별 10·10·10/10), 오류 0.
- 실패 4세트: 12/12 실패로 잡았다. 12번 모두 질문 1(앞모습 꼬리 보임)로 잡았다.
- 통과 6세트 헛경보: 7/18 → 0/18. 관찰 칸은 뿌리 구간을 빼고 "기저부를 지난 꼬리 중간부터 끝까지 아래로 배경이 보임"처럼 새 기준대로 적었다.
- 질문 2: 30번 모두 "안 닿음". v3i5 2회차(처진 꼬리)도 3번 모두 "처져 있지만 아래로 배경이 보임"이었다 (이전 기준에서도 0/3).
- **결정 (사용자): tc-v5 새 기준으로 확정.**
- 남은 문제: 질문 2가 실제 닿음을 잡는지는 검증되지 않았다. 지금은 사실상 질문 1만 판정한다.
  - "앞모습 가림 + 처져 붙음" 이미지가 나오면 곧은 꼬리 정답표(`Docs/tail-straight-answers.csv`)에 추가해서 다시 시험한다.

**포메 실제 job b907: 꼬리 뿌리가 등 중간 (12/22 밤, 사용자 확인, '진행' 안 누름)**

- job `20261222-094726-b907`. 처음 v3f 이미지는 tc-v1 닿음 + tc-v4 닿음이어서 v3i5로 재생성했다 (6크레딧).
- 재생성본: 꼬리가 엉덩이 끝이 아니라 **등 중간에서 솟아났다**.
  - 옆모습(fix_view_2, 757×620)에서 엉덩이 뒤 끝은 x≈200인데, 꼬리 뿌리는 등 위 x≈300~380이다.
  - 꼬리는 뒤로 길게 뻗었고, 꼬리 아래로 배경이 보인다.
- 이 재생성본의 tc-v5 기록 (질문 3 추가 전 기준): **통과**.
  - 앞모습: "꼬리가 몸 옆이나 위로 보이지 않고 몸 뒤에 가려져 있음" (안 보임)
  - 옆모습: "기저부를 지난 엉덩이 쪽 구간부터 꼬리 끝까지 꼬리 아래로 배경이 보임. 뒤쪽으로 뻗으며 약간 위로 들림" (안 닿음)
  - 꼬리가 어디서 나오는지는 묻지 않았기 때문에 그대로 통과했다.
- 수정 (사용자 결정, 직접 고침):
  1. v3i5 꼬리 문장 맨 앞에 한 문장을 더했다:
     > The tail grows from the very end of the back, at the top of the hips (the base of the spine), not from the middle of the back.
     - v3i5를 직접 고쳤으므로, 앞의 425d 3회 결과(색 3/3, 꼬리 2/3)는 이 문장이 없을 때의 결과다. 추가 뒤에는 아직 시험하지 않았다.
  2. tc-v5에 질문 3을 더했다: 옆모습에서 꼬리 뿌리가 엉덩이 맨 끝(척추 끝)에서 나오는가. 등 중간이나 허리에서 솟아나 뿌리 뒤로 등선이 이어지면 실패 (`tail_base_misplaced` = true).
     - 관찰 칸 `tail_base_note`(꼬리 뿌리가 몸의 어디에서 나오는지)를 앞모습 관찰 다음, 옆모습 배경 관찰 앞에 적게 했다.
     - 판정: 질문 1·2·3 중 하나라도 실패면 실패. 모델이 적은 pass가 세 답과 어긋나면, 질문 쪽이 실패일 때는 실패로 둔다 (코드에서 강제).
     - job.json의 straight 기록에 `tailBaseMisplaced`·`baseNote`를 더했다.
- 정답표: b907 재생성본을 `20261222-094726-b907/fix`로 곧은 꼬리 정답표에 "실패"로 넣었다 (질문 3 검증용).
- 다시 시험할 것: 질문 3을 더한 tc-v5로 정답표 11세트를 다시 돌린다. 앞의 30/30은 질문 3이 없을 때의 결과다. 기존 통과 6세트에서 질문 3이 헛경보를 내지 않는지 봐야 한다.

**tc-v5 (질문 3 추가) 시험 (12/22 밤, Haiku 5.5, 사용자가 돌림)**

- 정답표 12세트: 기존 10세트 + `20261222-094726-b907/fix`(v3i5 재생성본, 등 중간에서 솟은 꼬리, 실패) + `20261222-094726-b907`(v3f 원본, 말려서 등에 붙음, 실패, 사용자 추가).
- 12세트 × 3회 (`Logs/tail-check/20261222-185446_…_tc-v5_x3.md`, $0.0266): 정확도 12·10·11/12, 헛경보 0, 놓침 0·2·1.
  - 기존 10세트는 30/30 그대로다. 질문 3 때문에 생긴 헛경보는 없다.
  - b907/fix: 1/3만 실패로 잡았다 (1회차, 질문 3 "등 중간쯤에서 자람"). 2·3회차는 뿌리를 "엉덩이 뒤쪽 끝 근처"로 봤다.
  - b907 원본: 2/3 실패. 3회차는 질문 2 "꼬리 아랫면 일부가 엉덩이 털과 이어짐"으로 잡았다. 1회차는 세 질문이 모두 통과인데 모델 pass만 false였다 (근거 없는 실패).
- b907 2세트만 × 3회 (`…/20261222-190640_…_tc-v5_x3.md`, $0.0053): **6/6 모두 통과 (놓침)**.
  - 관찰 칸: 뿌리는 3회 모두 "엉덩이 뒤쪽 끝, 등의 맨 뒤"였다. 꼬리 아래는 "배경 보임"이었다.
  - b907 원본은 "등 위로 말려 올라감"이라고 적고도 닿지 않았다고 봤다.
- 두 파일을 합치면:
  - b907/fix는 6회 중 1회 잡았다.
  - b907 원본은 6회 중 2회 실패였는데, 근거가 있는 것은 1회다.
  - 질문 3이 "등 중간"이라고 답한 것은 42회 중 1회뿐이다.
- 해석: Haiku는 이 이미지에서 꼬리 뿌리 위치와, 말린 꼬리가 등에 닿는지를 구별하지 못하는 것으로 보인다. 프롬프트 문장보다는 모델이 이미지에서 차이를 못 보는 문제로 본다.
- 바꾸지 않은 것:
  - 파이프라인 설정 (tc-v5 질문 3 포함, v3i5 뿌리 문장 포함). 지금 tc-v5는 등 중간에서 솟은 꼬리를 거의 못 잡는다.
  - b907은 진행하지 않는다.
- 다음 할 일 후보는 day6-plan.md "현재 결론"에 적었다.
- 12/23: 프롬프트 문장은 그대로 두고 판단 모델만 바꿔 보기로 했다. 시험 창에서 tc-v5를 Haiku 5.5 / Sonnet 5.5로 고를 수 있게 했다 (파이프라인은 Haiku 그대로). 자세한 내용은 day6-plan.md "tc-v5 판단 모델 고르기".

**tc-v5를 Sonnet 5.5로 시험 (12/23, 같은 프롬프트, 12세트 × 3회, $0.3340, 사용자가 돌림)**

- 결과 파일: `Logs/tail-check/20261223-093048_claude-sonnet-5-5_tc-v5_x3.md`. 정확도 11·11·11/12, 헛경보 0/18, 오류 0.
- b907 원본(말려서 등에 붙음): **3/3 잡음**, 모두 질문 2. Haiku는 6회 중 2회였다.
- b907/fix(등에서 솟은 꼬리): **0/3, 모두 놓침**. 질문 3은 36회 모두 "엉덩이 끝"이라고 답했다. Haiku는 6회 중 1회였다.
- 해석: 말린 꼬리의 닿음은 모델을 바꾸니 잡혔지만, 뿌리 위치는 두 모델 모두 질문 3으로 못 잡는다. b907/fix는 꼬리가 두꺼워서 아랫선은 엉덩이 끝 근처, 윗선은 등 앞쪽에서 몸과 만난다. 질문 3 문장은 어느 쪽을 뿌리로 볼지 정하지 않았다.
- 프롬프트와 파이프라인 모델(Haiku)은 바꾸지 않았다. 비교표와 실루엣 측정 결과는 day6-plan.md "Sonnet 5.5 시험 결과".

**tc-v5s: 질문 3의 "뿌리"를 윗선 기준으로 (12/23 추가, 시험 창 전용, 채택 안 함)**

- tc-v5에서 질문 3과 관찰 칸 `tail_base_note`만 바꿨다. 질문 1·2, 판정 규칙, 답 스키마, 시스템 프롬프트는 같다. tc-v5는 그대로이고 파이프라인도 tc-v5를 쓴다.
- 바꾼 질문 3 (원문 `ClaudeTailContactChecker.QuestionPromptV5s`):
  > Question 3 (side view): does the tail start at the very end of the hips?
  > - For this question, the tail base is the point where the TOP edge of the tail separates from the line of the back and starts to rise. It is not the point where the bottom edge of the tail meets the body.
  > - Find that point by following the line of the back from the shoulders toward the rear until the top edge of the tail starts to rise from it. If the top edge of the tail stays level with the back and never rises, use the point where the tail passes the rear end of the hips.
  > - The rear end of the hips is the end of the rounded outline of the hips, above the hind legs.
  > - tail_base_misplaced = true if the tail base is in front of the rear end of the hips, that is, on the back.
  > - tail_base_misplaced = false if the tail base is at the rear end of the hips.
- 바꾼 관찰 칸: 윗선이 등선에서 갈라지는 지점이 몸의 어디인지 먼저 적고, 그다음 엉덩이 끝에서 얼마나 떨어졌는지 적는다.
- 사용자 문장에 더한 것: 꼬리가 등과 같은 높이면 윗선이 올라가지 않아 갈라지는 지점이 없다 (통과 세트 v3i2, v3i4 2회차, v3i5 1회차). 이때는 "엉덩이 끝을 지나는 지점"을 뿌리로 본다고 정했다.
- 위험: 기준이 "조금이라도 앞이면 실패"라서, 살짝 들린 통과 세트가 헛경보가 될 수 있다. 실루엣 측정에서 v3i4 3회차는 14%, v3i5 3회차는 7% 앞이었다.
- **결과 (12/23, Sonnet 5.5, b907/fix, 사용자가 돌림): 뿌리 위치를 6번 모두 놓침.**
  - 3회 실행이 두 번 있다: `Logs/tail-check/20261223-095023_claude-sonnet-5-5_tc-v5s_x3.md` (통과·통과·실패), `20261223-095205_…` (통과·통과·통과). 합계 $0.0573, 오류 0.
  - 첫 실행의 실패 1번은 질문 2(꼬리 중간이 엉덩이 털과 붙음) 때문이다. 질문 3은 6번 모두 "엉덩이 끝"이라고 답했다.
  - 관찰 칸은 6번 모두 "꼬리 윗선이 엉덩이 뒤쪽 끝에서 올라가기 시작한다"고 적었다. 윤곽을 재면 실제로는 몸 길이의 37.8% 앞까지 솟아 있다.
- **결론 (사용자): 프롬프트를 바꿔도 AI 판단기로는 꼬리 뿌리 위치를 못 잡는다.** 통과 6세트 시험은 하지 않았다.
- 뿌리 위치는 코드로 잰다 (day6-plan.md "꼬리 뿌리 위치 코드 검사"). tc-v5s와 Sonnet 선택은 시험 창에만 남긴다. 파이프라인은 tc-v5 + Haiku 5.5 그대로다.

**꼬리 닿음도 코드로 잰 결과 (12/23, 무료)**

- 옆모습 윤곽에서 꼬리-몸 틈을 재는 코드가 저장된 43세트에서 **43/43** 맞았다.
- 같은 세트에서 AI 판단기는 이랬다 (세트마다 3회 합계):
  - 처음 14세트: tc-v1 28/42 (놓침 0, 헛경보 14), tc-v4 32/42. 코드 14/14.
  - 곧은 꼬리 12세트를 닿음 기준으로: tc-v5 질문 2 Haiku 28/36 (놓침 8), Sonnet 30/36 (놓침 6). 코드 12/12.
- **43세트 모두 규칙을 만들 때 본 이미지라, 처음 보는 이미지로는 아직 확인하지 못했다.** 새 이미지가 10~20장 쌓이면 다시 비교한다.
- 약점: 옆으로 휜 꼬리, 처짐 닿음 예시가 1장뿐, 흰 털 강아지는 막힌 틈에 남은 흰 배경을 구분 못 함.
- 결정 (사용자): 프롬프트는 바꾸지 않는다.
  - 재생성본(v3i5)은 tc-v5 + 뿌리 위치 + 틈 중 하나라도 실패면 실패.
  - 처음 v3f 이미지는 tc-v1 + tc-v4 판정 그대로, 틈은 job.json에 기록만.
- 방법, 기준값, 점검은 day6-plan.md "꼬리-몸 틈 코드 검사".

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

### 남긴 것: tail-fur-fix (꼬리 털까지 들기, 12/22부터 비교용)

v3d 결과(`01a267c6…`)를 입력으로 `01a267cf-3d47-744d-a6c4-6d45c584785a` 생성. 결과 좋음 (12/12 유저 확인). 이 표현이 v3e 꼬리 문장이 됐다. 이어서 3D `01a267d9…` → remesh `01a267dd…` → rig `01a267e0…`.

12/16~12/21에는 파이프라인 꼬리 자동 수정이 이 문구를 썼다.

결과 (12/17 폰 E2E, job `20261217-054206-ed9d`, v3f): 헛경보로 자동 수정이 나갔다. 수정본에서 꼬리가 말리고 부풀었고, 앞모습에서는 머리 뒤로 삐죽한 털 뭉치가 보였다. 이 모양이 3D에서 가시(철퇴) 꼬리가 됐다. "Lift the whole tail … so the curl opens upward and the fur tips point up"이 꼬리 모양 자체를 바꾸게 한 것으로 본다.

12/22: 자동 수정은 tail-detach로 바꿨다. 이 문구는 디버그 창 '이전 이미지 고치기'에 비교용으로 남긴다.

### 지금 자동 수정: tail-detach (꼬리 닿은 곳만 떼기, 12/22, **검증 전**)

원문은 `MeshyDefaults.TailDetachPrompt`. 꼬리 모양·길이·털 양은 그대로 두고, 몸에 닿은 부분만 뗀다.

```
Change only where the tail touches the body. Keep the tail's shape, curl, length, thickness, fur length and amount of fur exactly as they are. Do not add fur, a plume, spikes, tufts or an extra curl, and do not make the tail bigger, fluffier or more curled. Move the tail as one piece just far enough that no part of it, fur included, touches the back, hips or hind legs, leaving a small visible gap between the tail and the body. In any view where the tail already does not touch the body, leave the tail as it is. Keep the face, head fur, body, proportions, pose and everything else exactly the same.
```

결과: 아직 없음 (Meshy로 돌리지 않음). job.json의 `tailFixPrompt`에 버전이 남는다.
