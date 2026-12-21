# 6일차 계획

> 12/13 작성, 12/16 수정: 보호자 확인 화면의 '꼬리 떼기' 버튼을 없애고 자동 꼬리 판단·수정으로 바꿈.
> automation-plan.md 6일차(생성 화면과 실기기 E2E)의 내용도 이 문서로 옮김.

## 7주차 계획 (12/20 추가)

1. **(1순위) 앱 재시작 이어하기**: 앱이 꺼졌다 켜져도 진행 중이던 작업을 이어서 진행
2. **꼬리 수정 프롬프트·판단 기준 재검토**: 바꾼 뒤 정답표 14세트로 다시 시험
3. **AR 바닥 다시 놓기**: 놓은 뒤에도 바닥을 다시 골라 옮길 수 있게
4. **부위 길이 조절 조사**: 조사만 하고 구현은 결과를 보고 정함

### 1번 앱 재시작 이어하기 구현 (12/21)

- 저장은 원래 되고 있었다: 파이프라인이 단계가 바뀔 때마다 `dogs/{id}/job.json`에 task id·상태·expires_at·확인 여부·꼬리 판단 기록·어깨 높이를 쓰고, 입력 사진은 전처리본을 `input/photo_n.jpg`로 둔다. 빠진 것은 생성 화면이 앱을 켤 때 이걸 읽는 부분이었다.
- **job.json 새 필드**: `mode` (`fake`/`real`, 값이 없는 예전 job은 실제로 봄), `dismissed` (이어하기 제안에서 '새로 만들기'를 고름. 폴더는 지우지 않음).
- **앱을 켤 때** (`DogCreationFlow` 생성, 모드 전환 때도): 지금 모드와 같은 모드의 job 중 가장 최근의 끝나지 않은 것을 찾아 "만들던 강아지가 있어요" 화면에 **이어서 만들기 / 새로 만들기**를 보여 준다. 네트워크 호출은 없다.
  - 제안 대상: Running, AwaitingConfirm, Paused, Failed. 제외: Done, NotRiggable, dismissed, Preparing(유료 요청 전이고 사진이 덜 써졌을 수 있음), input 사진이 없는 job.
- **이어서 만들기**:
  - 확인 대기 job은 호출 없이 바로 확인 화면 (미리보기는 디스크에서). job.json의 expires_at이 지났으면 '괜찮아요'를 숨기고 다시 만들기만 보인다.
  - 그 밖에는 `RunAsync`: 끝난 단계는 GET으로 재사용, 진행 중 작업은 task id로 이어서 폴링, 꼬리 판단은 기록이 있으면 다시 안 함.
  - 새로 POST해야 하면(만료·실패) POST 전에 비용 확인 화면이 뜬다. 이미지면 꼬리 수정 최대치를 더해 12.
- **파이프라인**: `IMeshyClient.IsFake`로 새 job의 mode를 정함. mode가 다른 클라이언트로 이어 가면 예외(POST 없음). '괜찮아요'(41)는 3D 단계만 승인하고, 진행 중에 이미지를 새로 만들어야 하면 그 POST 전에 따로 묻는다 (전에는 묻지 않고 6크레딧을 쓸 수 있었음).
- **가짜 점검** 메뉴 `Tools/Dog Creation/재시작 이어하기 가짜 점검` (`Creation/Editor/DogCreationResumeFakeCheck.cs`, 12개). 종료 흉내 = 그 순간의 job.json을 복사 → 중지 → 복사본으로 되돌림. 실제 모드는 제안이 뜨는지만 본다 (실제 클라이언트를 만들지 않음).
  - 결과 (12/21): R1~R12 12개 모두 통과, 기존 Meshy Pipeline Fake Check 31개 모두 통과. 처음 돌렸을 때 R2·R4·R5·R12가 실패한 원인은 점검 코드였다 (첫 실행 전에 사진·어깨 높이를 넣지 않음). 이어하기 코드는 바꾸지 않았다.
- **에디터 Play로 확인**: 가짜 모드로 만들기 시작 → 진행 중 Play 끄기 → 다시 Play → 제안 화면. (Play를 끄면 중지로 저장돼 Paused가 되지만, 폰에서 강제 종료되면 Running으로 남는다. 둘 다 제안된다.) 개발 칸에 job의 모드가 보인다.
- **폰 확인** (사용자가 직접): 개발 빌드 설치 → 앱 실행 → 1차 job `20261217-053422-85e1`이 제안되는지 → 이어서 만들기 → 확인 화면까지 POST가 없는지 (logcat `[DogCreationFlow]`, `[Pipeline]`). 4일이 지나 이미지 작업이 만료됐을 수 있다. 그러면 확인 화면에 다시 만들기만 보이고, 누르면 비용 확인(최대 12)이 먼저 뜬다.
  - 결과 (12/21): 개발 빌드를 설치하고 앱을 켜니 85e1 '이어서 만들기' 제안이 떴다. 이어서 만들기 → 확인 화면까지 갔다. 4일이 지나 Meshy 쪽 이미지가 만료돼서 3D로 만들 수 없다는 안내가 떴다 (예상한 동작). 다시 만들기 → 비용 확인 화면이 먼저 떴고, 취소해서 크레딧 0.
  - 85e1은 다시 만들지 않기로 함: 발밑 회색 받침이 보이는 1차 이미지라서. 같은 사진이면 받침이 또 나올 수 있고, 꼬리 판단·수정 프롬프트도 아직 그대로다.
  - 다음 실기기 생성은 꼬리 수정 프롬프트·판단 기준 재검토(12/22)와 받침 대책 뒤에 한다.

## 1. 꼬리 붙음 처리: 버튼 → 자동 흐름 (12/16 변경)

### 바꾼 이유

- **UX**: 예전 계획은 보호자 확인 화면에 '꼬리 떼기' 버튼을 두는 것이었다. 하지만 보호자가 "꼬리나 꼬리털이 등·엉덩이에 닿았는지"를 직접 보고 판단해야 한다. 보호자는 이게 왜 문제인지(리깅·흔들기에서 꼬리가 몸을 뚫거나 몸이 같이 끌려감) 알 수 없고, 펫로스 보호자에게 "꼬리를 고칠지"를 묻는 것도 부담이다.
- **비용**: 꼬리 붙음을 3D 뒤에 발견하면 3D 생성부터 다시 해야 해서 36크레딧(이미지 6 + 3D 30)이 든다. 이미지 단계에서 고치면 수정 1회 6크레딧이다.
- 배경: 프롬프트 v3g(12/13)는 포메는 나아졌지만 비숑·닥스훈트가 나빠져 채택하지 않음 (Docs/prompt-history.md). 수정 모드 `tail-fur-fix`(`MeshyDefaults.TailFurFixPrompt`)는 12/12 비숑 v3d 결과에서 꼬리 털을 엉덩이에서 떼는 데 성공했다.

### 새 흐름

1. 멀티뷰 이미지 생성 (v3f, 6크레딧)
2. 비전 AI가 정면·옆·뒤 이미지를 보고 "꼬리나 꼬리털이 등·엉덩이에 닿았는지"를 **예/아니오 + 이유 한 줄**로 판단
3. 닿았으면 수정 모드 "꼬리 털까지 들기"(`tail-fur-fix`, input_task_id = 1의 작업)를 **딱 1회만** 자동 실행 (6크레딧)
4. 다시 판단. 그래도 닿아 있으면 더 돌리지 않고 **수정본으로** 그대로 진행. 마지막 안전장치는 앱의 꼬리-등 거리 측정과 흔들기 자동 축소 (5일차, GlbRuntimeLoader)
5. 보호자 확인 화면에는 **"괜찮아요 / 다시 만들기"**만 남긴다

- '꼬리 떼기' 버튼은 MeshyDebugWindow에만 남긴다 (실제 job 이미지를 단계별 탭의 '이전 이미지 고치기'로 채우는 버튼).
- 1마리 비용: 47크레딧, 꼬리 수정이 일어나면 53크레딧. 시작 확인 창에는 "최대 53"을 보여 준다.

### 규칙 (코드로 보장)

- 자동 수정은 **이미지 1세트당 최대 1회** (`MeshyDefaults.MaxAutoTailFix = 1`).
  - 수정 POST를 보내기 **전에** `job.tailFixAttempts`를 올려 job.json에 저장한다. 값이 1 이상이면 수정 요청을 만들지 않는다. 앱이 수정 도중 꺼진 뒤 이어하기를 해도 두 번 보내지 않는다.
  - 수정 단계(`tail-fix`)는 server_error 자동 재시도와 "응답 없음 → 다시 보내기"를 하지 않는다. 응답이 없을 때 작업 목록에서 찾아 쓰는 것은 그대로 한다.
  - 수정 작업이 실패하면(또는 응답 없음 + 목록에 없음) 원래 이미지로 그대로 진행한다.
- '다시 만들기'(보호자가 누름)는 새 이미지 세트를 만들므로 `tailFixAttempts`를 0으로 되돌린다.
- 판단 기록(`job.tailChecks`)은 지우지 않고 이미지 세트 번호(`imageSet`)를 붙여 계속 쌓는다.
- 판단 자체가 실패하면(네트워크 오류 등) 수정하지 않고 진행한다 (크레딧을 쓰지 않음, 경고 로그).
- 3D 생성(multi-image-to-3d)의 입력은 수정이 성공했으면 수정 작업, 아니면 원래 이미지 작업.

### 코드 구조

- `ITailContactChecker`: 이미지 경로 목록 → `{ Touching, Reason }` (비동기).
- `FakeTailContactChecker`: 디버그 창과 가짜 점검에서 1차·2차 결과를 직접 고름.
- `ClaudeTailContactChecker` (12/16 오후, 에디터 전용): Claude Haiku 5.5로 실제 판단. 프롬프트 tc-v1 확정. `TailCheckers.ForRealMode()`로 MeshyDebugWindow 실제 탭 파이프라인에 연결했다. 생성 화면은 실제 모드를 연결할 때 같이 붙인다.

### 비전 AI 후보 (12/16 공식 문서 확인, 아직 호출하지 않음)

이미지 1장 비용은 Meshy 멀티뷰 이미지를 1024×1024로 가정해 계산했다. 실제 크기는 **확인 필요**.
판단 1회 = 이미지 3장 + 짧은 프롬프트, 1마리당 최대 2회. 계산식: **1장 비용 = 1장 토큰 × 입력 가격 / 1,000,000**.

| 후보 | 입력 가격 [출처] | 이미지 1장 토큰 (1024×1024) [출처] | 이미지 1장 비용 (약) | 필요한 키 [출처] | 장점 | 단점 |
|---|---|---|---|---|---|---|
| Claude Haiku 5.5 (`claude-haiku-5-5`) | $0.10 / 1M (프롬프트 10만 토큰 이하), 출력 $0.50 / 1M [H1] | ⌈w/28⌉ × ⌈h/28⌉ = ⌈1024/28⌉ × ⌈1024/28⌉ = 37 × 37 = **1,369**. Haiku 5.5는 고해상도 등급(긴 변 2,576px, 최대 4,784토큰)이라 1024px는 줄이지 않음 [H2] | 1,369 × 0.10 / 1M = **$0.000137** | `ANTHROPIC_API_KEY` (헤더 `x-api-key`) [H2] | 셋 중 가장 쌈. 업로드한 이미지를 학습에 쓰지 않는다고 문서에 명시 [H2]. 여러 장을 한 요청에 넣어 함께 판단 가능 [H2] | 키·오류 처리가 하나 더 늘어남. 판단 정확도는 실제 이미지로 시험 필요 |
| Gemini 3.8 Flash (`gemini-3.8-flash`) | $0.75 / 1M (2026-12-31까지), **$1.50 / 1M (2027-01-01부터)**. 출력 $3.75 → $7.50 [G1] | 384px 이하는 258, 그보다 크면 768×768 타일당 258 [G2] → ⌈1024/768⌉ × ⌈1024/768⌉ = 2 × 2 = 4타일 × 258 = **1,032** | 2026년: 1,032 × 0.75 / 1M = **$0.00077**<br>2027년: 1,032 × 1.50 / 1M = **$0.0015** | `GEMINI_API_KEY` (헤더 `x-goog-api-key`) [G3] | 무료 구간이 있음 [G1] | 2주 뒤 가격 2배. **무료 구간은 입력이 제품 개선에 쓰임** [G1] (보호자 반려견 사진이라 유료 구간만 써야 함). 타일 규칙이 문서끼리 다름: [G3] 요약에는 "짧은 변 ÷ 1.5 크기로 자름"이라는 다른 규칙이 있어 토큰 수 **확인 필요** |
| Gemini Flash-Lite (`gemini-3.5-flash-lite` 등) | $0.30 / 1M로 보이나 **확인 필요** (G1 페이지 뒷부분을 원문으로 못 읽음) | 위와 같음, 1,032 (**확인 필요**) | 1,032 × 0.30 / 1M = $0.00031 (**확인 필요**) | `GEMINI_API_KEY` [G3] | 가벼운 분류용 | 가격·정확도 모두 확인 필요. 개인정보 조건은 Gemini Flash와 같음 |

출처 (12/16 확인):
- [H1] https://platform.claude.com/docs/en/models/haiku-5-5/overview (Pricing 표)
- [H2] https://platform.claude.com/docs/en/build-with-claude/vision (Resolution and token cost, FAQ, Multiple images, 요청 예시)
- [G1] https://aistudio.google.com/docs/pricing (https://ai.google.dev/gemini-api/docs/pricing 에서 옮겨짐)
- [G2] https://aistudio.google.com/docs/tokens ("Images ≤384 pixels in both dimensions count as 258 tokens. Larger images are tiled into 768x768 pixel tiles, each counting as 258 tokens.")
- [G3] https://aistudio.google.com/docs/image-understanding (요청 예시의 헤더, 타일 규칙 요약)

- 판단 1회(이미지 3장) 비용은 어느 쪽이든 1센트보다 훨씬 작다. Meshy 수정 6크레딧, 3D 다시 만들기 36크레딧에 비하면 무시할 수준이므로, 고르는 기준은 **정확도와 개인정보 조건**.
- 키는 Meshy와 같이 루트 `.env`에만 둔다 (커밋 안 함). 출시 단계에서는 서버 프록시로 옮긴다.
- 정하기 전에 할 일: 12/12~12/13 실제 결과 이미지(꼬리 붙은 것, 안 붙은 것)로 후보마다 정확도를 시험 (유료 호출이라 직접 실행).

### Claude Haiku 판단기와 정확도 시험 (12/16 오후, 코드만, 호출 전)

**판단기** `Creation/Pipeline/ClaudeTailContactChecker.cs`
- 모델 `claude-haiku-5-5`, 입력 $0.10 / 1M, 출력 $0.50 / 1M (프롬프트 10만 토큰 이하) [H1]. effort `medium` (Haiku 5.5 기본값과 같지만 명시), 생각(adaptive thinking)은 기본값대로 켬, max_tokens 4096.
- 요청: `POST https://api.anthropic.com/v1/messages`, 헤더 `x-api-key`, `anthropic-version: 2026-10-21`. temperature 등은 보내지 않음 (Haiku 5.5 문서 "Omit").
- 이미지 3장을 한 요청에 base64로 넣고, 각 이미지 앞에 `Image 1:` 같은 이름표를 붙임 [H2].
- 답 형식은 구조화 출력(`output_config.format`, json_schema)으로 고정: `{"touching": boolean, "reason": string}` [S1]. stop_reason이 refusal이나 max_tokens면 판단 실패로 처리함.
- 키: 루트 `.env`의 `ANTHROPIC_API_KEY`. 없거나 비어 있으면 "API 키 없음: …" 오류를 내고 호출하지 않음.
- 자동 재시도는 없음. 실패하면 `TailCheckException`을 던짐 (파이프라인은 기록하고 수정 없이 진행).
- 실제 멀티뷰 이미지 크기는 장마다 약 300×700 ~ 800×700px이다. 세트(3장)당 이미지 토큰은 912~1,393 [H2의 ⌈w/28⌉×⌈h/28⌉로 계산]. 위 표의 1024×1024 가정보다 작다.
- 예상 비용(호출 전 확인 창에 보이는 값): 입력은 이미지 토큰 + 텍스트 800, 출력은 800 (처음 1,500이었는데 1차 시험 평균이 516이라 12/16에 낮춤). 세트당 약 $0.0005, 12세트면 약 $0.007. 실제 비용은 응답의 usage로 계산해 결과 파일에 적는다.

**판단 프롬프트 `tc-v1`** (원문. 고칠 때는 새 버전으로 추가하고, 코드의 `PromptVersions`와 이 문서를 같이 고침)

시스템:
```
You inspect reference images of a dog before they are turned into a rigged 3D model. Report only one defect: whether the tail touches the body. Ignore everything else (style, colors, anatomy, background).
```

사용자 (이미지 3장 뒤):
```
The images above show the same dog from different angles (front, side, back; the order may vary).

Question: in any of the images, does the tail, or any hair or fur of the tail, touch or lie on the dog's back, hips or hind legs?

- touching = true if, in at least one image, some part of the tail (including its long fur or plume) has no visible background between it and the back, hips or hind legs.
- touching = false if, in every image where the tail is visible, the background is clearly visible between the whole tail, fur included, and the body.
- The base of the tail, where it grows out of the body, does not count as touching.
- If the tail is hidden behind the body in one image, judge from the images where it is visible.

reason: one short sentence in Korean that names the image and the part, for example "옆 이미지에서 꼬리 털 끝이 엉덩이에 닿음" or "모든 이미지에서 꼬리와 등 사이에 틈이 보임".
```

답 스키마:
```json
{"type":"object","properties":{"touching":{"type":"boolean"},"reason":{"type":"string"}},"required":["touching","reason"],"additionalProperties":false}
```

**시험 도구** 메뉴 Tools → Tail Check Test (`Creation/Editor/TailCheckTestWindow.cs`)
- `persistentDataPath/dogs/*/preview/view_n`을 찾아 목록으로 보여 줌 (꼬리 수정본 `fix_view_n`이 있으면 `{id}/fix` 세트로 따로). 썸네일, 정답, AI 답, 이유, 맞음/틀림을 보여 줌.
- 정답표 `Docs/tail-check-answers.csv`: 열은 `set, dog, prompt, answer, note, images`. answer 칸에 `닿음` / `안 닿음`을 적는다. 비어 있으면 정확도 계산에서 뺀다. images는 persistentDataPath 기준 경로이고 `;`로 나눈다. 엑셀에서 한글이 깨지지 않게 UTF-8 BOM으로 저장했다.
- 정답 고르기: 세트마다 [닿음] [안 닿음] [비우기] 버튼. 누르면 정답표의 그 줄 answer 칸만 바꿔 바로 저장한다 (다른 줄은 글자 그대로, BOM 유지). 썸네일을 누르면 창 위쪽에 그 세트 이미지를 크게 보여 준다. 이전/다음 버튼과 ←/→ 키로 넘기고, 같은 정답 버튼이 있다.
- '실행' → "N세트, 예상 비용 약 $X" 확인 창 → '호출'을 눌러야 세트마다 1회 요청. '중지' 버튼이 있다.
- 결과: `Logs/tail-check/{시각}_claude-haiku-5-5_tc-v1.md`(표·정확도·놓침/헛경보·실제 비용), 같은 이름 `.csv`.
- 세트 12개 (12/09~12/13): A 송이(비숑) 6, B 닥스훈트 3, C 러처 1, D 포메 2. 강아지는 job 입력 사진의 크기·해시로 맞췄다. v3b 결과는 job에 버전 기록이 없어 12/09 세트 1개로만 남아 있다. 12/12 tail-fur-fix 결과(`01a267cf…`)는 디버그 창 임시 폴더에서 지워져 목록에 없다.

**1차 시험 결과 (12/16 11:46, tc-v1, 12세트)** `Logs/tail-check/20261216-114645_claude-haiku-5-5_tc-v1.md`
- 정확도 8/12 = 67%. 놓침 0, 헛경보 4, 오류 0. 실제 비용 $0.0052 (입력 21,130, 출력 6,195토큰; 세트당 약 $0.0004, 4~5초).
- 닿음 4세트는 모두 잡았다. 헛경보 4세트(A v3e, B v3e, B v3g, D v3g)는 모두 이유가 "뒤 이미지에서 꼬리가 등 위에 겹쳐 배경이 안 보임"이었다.
- 원인: 뒤(정면) 이미지에서는 꼬리가 등 앞에 있으니 그림에서 겹쳐 보이는 게 당연하다. 프롬프트가 "어느 이미지든 배경 틈이 없으면 닿음"이라 이걸 닿음으로 셌다. 예: A v3e는 옆 이미지에서 틈이 분명한데, 뒤 이미지 겹침 때문에 닿음으로 답했다.

**판단 프롬프트 `tc-v2`** (12/16, 1차 시험의 헛경보 원인을 고침. tc-v1은 코드와 이 문서에 그대로 둔다)

바꾼 점:
- 닿음은 옆 이미지로만 판단한다. 정면·뒤 이미지에서 꼬리가 등 앞에 겹쳐 보이는 건 정상이고 닿음이 아니다.
- 옆 이미지에서 틈이 확실하지 않으면 닿음으로 답한다. 놓침(3D 다시 만들기 36크레딧)이 헛경보(꼬리 수정 6크레딧)보다 훨씬 비싸기 때문이다.
- 옆 이미지 이름표: 코드가 가로가 제일 넓은 이미지에 `Image n (side view):`, 나머지에 `Image n (front or back view):`를 붙인다.
  - 이미지가 2장 미만이거나, 크기를 못 읽거나, 제일 넓은 폭이 두 번째의 1.25배 미만이면(크기가 같거나 구분이 안 됨) 이름표 없이 `Image n:`으로 보낸다. 이때 경고 로그 `[TailCheck] 옆 이미지 이름표 없이 보냄: …`를 남긴다.
  - 12세트 모두 구분된다 (배율 1.99~4.53). 옆 이미지는 세트에 따라 view_2 또는 view_3이다.

시스템:
```
You inspect reference images of a dog before they are turned into a rigged 3D model. Report only one defect: whether the tail physically touches the body. Ignore everything else (style, colors, anatomy, background).
```

사용자 (이미지 뒤):
```
The images above show the same dog from different angles: one side view (profile) and front or back views.

Question: does the tail, or any hair or fur of the tail, physically touch or lie on the dog's back, hips or hind legs?

How to judge:
- Judge contact from the side view only. The image labeled "side view" is the side view; if no image is labeled, use the image that shows the dog in profile.
- In the front and back views the tail is in front of or behind the body, so it naturally overlaps the back or hips in the picture. This overlap is normal and is NOT touching. Use the front and back views only to understand the tail's shape.
- touching = false only if, in the side view, the background is clearly visible between the whole tail, including its long fur and fur tips, and the outline of the back and hips.
- touching = true if, in the side view, any part of the tail or its fur meets or lies on the outline of the back, hips or hind legs with no background between them.
- If the gap in the side view is not clearly visible (very thin, hidden by fur, or you are unsure), answer touching = true.
- The base of the tail, where it grows out of the body, does not count as touching.

reason: one short sentence in Korean about the side view, for example "옆 이미지에서 꼬리 털 끝이 엉덩이 윤곽에 닿음" or "옆 이미지에서 꼬리 전체와 등 사이에 틈이 분명히 보임".
```

답 스키마는 tc-v1과 같다.

**채택 기준 (tc-v1 → tc-v2)**
- 같은 정답표 12세트로 tc-v2를 시험한다. **놓침 0이면서 헛경보가 tc-v1(4)보다 줄었을 때만** tc-v2를 채택한다 (`DefaultPromptVersion`을 바꿈).
- 놓침이 1개라도 있으면 헛경보가 줄어도 채택하지 않는다. tc-v1을 유지하고 원인을 본다.
- 헛경보가 4 이상이면(줄지 않음) 채택하지 않는다.
- 시험 창에서 판단 프롬프트를 tc-v1 / tc-v2 중에 고른다. 결과 파일 이름에 버전이 들어간다 (`…_claude-haiku-5-5_tc-v2.md`).

**2차 시험 결과 (12/16 11:54, tc-v2, 같은 12세트)** `Logs/tail-check/20261216-115415_claude-haiku-5-5_tc-v2.md`
- 정확도 8/12 = 67%. 놓침 0, 헛경보 4, 오류 0. 실제 비용 $0.0049. 옆 이미지 이름표는 12세트 모두 붙음 (로그 확인).
- 헛경보 세트가 바뀌었다. D v3g는 맞게 됐고, A v3f가 새로 틀렸다. 지금 틀린 세트는 A v3e, B v3e, A v3f, B v3g.
- 틀린 4세트의 이유는 모두 "옆 이미지에서 꼬리 아랫부분 털이 엉덩이 윤곽에 닿아 틈이 분명하지 않음"이었다. 꼬리가 몸에서 나오는 뿌리 근처는 원래 엉덩이와 이어져 있다. 그런데 "불확실하면 닿음" 규칙 때문에 이 부분을 닿음으로 셌다.
- **판정: 채택 안 함** (헛경보가 4에서 줄지 않음). 기본값은 tc-v1 그대로.

**tc-v1 확정, 파이프라인 연결 (12/16)**
- 판정 이유: 놓침 0. 헛경보의 대가는 꼬리 수정 1회(6크레딧)이고, 안 닿은 세트 8개 중 4개에서 일어났으니 1마리 평균 약 +3크레딧이다. 수정 모드는 꼬리 말고는 그대로 둔다.
- `TailCheckers.ForRealMode()`: 실제 모드 판단기. 에디터는 `ClaudeTailContactChecker(tc-v1)`이고 `.env` 키를 쓴다. 그 밖의 빌드는 지금은 null이라 꼬리 확인 없이 진행한다 (폰 계획은 3장). → 12/16 오후: `ANTHROPIC_DIRECT_CLIENT` 개발 빌드는 기기 키 파일로 Claude 판단기를 씀 (3장 구현).
- MeshyDebugWindow 실제 탭: 꼬리 판단이 가짜 선택에서 Claude Haiku tc-v1로 바뀌었다. 키 상태가 창에 보인다. Meshy 유료 확인 창에도 "꼬리 판단: … 1회 약 $0.0005" 줄을 붙였다.
- 가짜 탭, 생성 화면 가짜 시험, 가짜 점검 31개는 그대로 FakeTailContactChecker를 쓴다.
- 키가 없거나 판단이 실패하면 job.tailChecks에 "판단 실패: TailCheckException: API 키 없음 …"으로 남기고 수정 없이 진행한다 (크레딧 안 씀). 기존 파이프라인 규칙 그대로다.
- 기록되는 판단기 이름: `claude-haiku-5-5/tc-v1`.

출처 추가: [S1] https://platform.claude.com/docs/en/build-with-claude/structured-outputs

## 2. 생성 화면 (automation-plan.md 6일차에서 옮김)

- 순서: 사진 고르기 → 어깨 높이 입력 → 진행 상태 → 보호자 확인 → 진행 상태 → 완료. 오류가 나면 오류 화면.
- 우선순위:
  1. 사진 고르기 (1~3장, 안내 문구 "밝은 곳에서, 입을 다문 사진 권장")
  2. 어깨 높이 입력 (cm). height_meters(머리 끝까지 전체 높이)로 바꾸는 계수 k는 12/17에 정함. 오늘은 `job.shoulderHeightCm`에 저장만 하고 height_meters는 기본값 0.5를 보냄.
  3. 진행 상태: 이미지 만드는 중 → 꼬리 확인 중 → 3D 만드는 중 → 리깅 중 → 완료
  4. 보호자 확인 화면: 괜찮아요 / 다시 만들기
- 사진 고르기: 에디터는 파일 선택 창. 기기 갤러리(NativeGallery 등)는 아직 정하지 않음. 그 전까지 기기는 `persistentDataPath/input/` 폴더의 사진 목록.
- 모드: 오늘은 "가짜 시험"(FakeMeshyClient + FakeTailContactChecker, 크레딧 없음)만 에디터 Play에서 끝까지 돌린다. 실제 모드는 비활성. → 12/16 오후에 실제 모드 연결 (비용 확인 화면 포함, 3장 구현).
- 한글 폰트: 기기용 한글 폰트는 12/17에 따로 정함. 오늘은 에디터 확인만.
- 화면 문구는 `CreationStrings`에 모은다 (planning.md 글로벌 준비).

### 구현 (12/16)

| 파일 | 역할 |
|---|---|
| `Creation/UI/DogCreationFlow.cs` | 화면 상태와 흐름 (UI 코드 없음). 파이프라인 단계 → 화면 단계(이미지 → 꼬리 확인 → 3D → 리깅 → 완료) 변환, 오류 문구 |
| `Creation/UI/DogCreationUI.cs` | uGUI를 코드로 만듦 (씬 파일을 손으로 고치지 않음). 닫혀 있으면 아래 '내 강아지 만들기' 버튼. 아래쪽에 개발용 칸(꼬리 판단 결과 고르기, 단계 소요 시간, job·판단 기록) |
| `Creation/UI/CreationStrings.cs` | 화면 문구 |
| `Creation/Editor/DogCreationMenu.cs` | 메뉴 Tools/Dog Creation/생성 화면 추가 (현재 씬) |
| `TapToPlace.cs` | 생성 화면을 누른 것은 바닥 터치로 처리하지 않음 |

- 가짜 시험 job: 프로젝트 `Temp/MeshyFakeUI/dogs/` (디버그 창 가짜 탭과 따로). '만들기 시작'마다 가짜 서버를 비움.
- 보호자에게는 꼬리 판단·크레딧을 보이지 않음. 진행 단계 이름 "꼬리 확인 중"만 보임.
- 완료 뒤 씬에 GlbRuntimeLoader가 있으면 '내 방에 불러오기' (입력한 어깨 높이로 SetShoulderHeightCm 후 LoadAsync).
- 아직 안 한 것: 기기 갤러리, 기기 한글 폰트, 오류 화면 디자인, 앱을 다시 켰을 때 하던 job 이어하기 (지금은 디버그 창 실제 탭에서만).
- 실제 모드 연결 (12/16): 3장 "폰 개발 빌드에서 꼬리 판단기 돌리기"의 5번.

## 3. 실기기 E2E (automation-plan.md 6일차에서 옮김)

- 실기기에서 사진 1장과 3장으로 각각 처음부터 끝까지 생성해 소요 시간, 크레딧, 닮은 정도를 기록 (기획서 6번 검증 항목).
- 한글 폰트와 실제 모드 연결 뒤에 한다.

### 폰 개발 빌드에서 꼬리 판단기 돌리기 (12/16 계획 1~5 승인, 같은 날 구현. 구현 내용은 아래 "구현 (12/16)")

MESHY_DIRECT_CLIENT와 같은 방식이다. 개발 빌드에서만 판단기 코드를 컴파일하고, 키는 APK 밖(기기 저장소 파일)에서 읽는다.

1. **심볼**: `ANTHROPIC_DIRECT_CLIENT`를 새로 만든다. Player Settings › Android › Scripting Define Symbols에 개발 빌드에서만 MESHY_DIRECT_CLIENT와 함께 넣고, 출시 빌드에서는 둘 다 뺀다.
   - `ClaudeTailContactChecker.cs`: `#if UNITY_EDITOR` → `#if UNITY_EDITOR || ANTHROPIC_DIRECT_CLIENT`
   - `TailCheckers.ForRealMode()`: 같은 조건일 때 Claude 판단기를 돌려준다. 심볼이 없으면 지금처럼 null이고, 꼬리 확인 없이 47크레딧으로 진행한다.
2. **키 파일**:
   - 에디터: 지금처럼 루트 `.env`의 `ANTHROPIC_API_KEY`
   - 기기: `persistentDataPath/anthropic.local.json` `{"ANTHROPIC_API_KEY":"..."}`
   - 넣는 법: `adb push anthropic.local.json /sdcard/Android/data/<패키지>/files/` (meshy.local.json과 같은 자리)
   - `.gitignore`에 `anthropic.local.json`, `**/anthropic.local.json`을 추가한다.
   - 키 읽기는 DevKeyProvider처럼 에디터·기기를 나눈다. 키 이름만 다르다.
3. **출시 빌드에 키가 절대 안 들어가게**:
   - 판단기 코드는 심볼이 없으면 컴파일되지 않는다. 출시 APK에는 Anthropic 호출 코드도, 키를 읽는 코드도 없다.
   - 키는 StreamingAssets·Resources·씬·ScriptableObject 어디에도 두지 않는다. 기기 파일은 adb로만 넣으니 APK에 포함되지 않는다.
   - **빌드 가드** (에디터 스크립트, `IPreprocessBuildWithReport`). 아래 중 하나라도 걸리면 빌드를 실패시킨다.
     - Development Build가 아닌데 ANTHROPIC_DIRECT_CLIENT나 MESHY_DIRECT_CLIENT 심볼이 켜져 있음
     - `Assets/StreamingAssets`, `Resources` 폴더에 `sk-ant-` 또는 `ANTHROPIC_API_KEY` 글자가 있는 파일이 있음
     - `.env`, `*.local.json`이 Assets 아래에 있음
   - 출시 단계에서는 서버 프록시로 옮긴다 (앱은 키를 모름).
4. **실패하면**: 키 파일이 없거나 네트워크 오류, 거절 등은 파이프라인이 기록만 하고 수정 없이 진행한다. 로그는 `adb logcat`의 `[TailCheck]`, `[Pipeline] … 꼬리 판단`에서 본다.
5. **같이 해야 할 것**: 생성 화면(DogCreationFlow)의 실제 모드 연결이다 (지금은 `RealModeAvailable = false`). MeshyDirectClient + 비용 확인 화면 + `TailCheckers.ForRealMode()`를 함께 붙인다.
6. **확인 순서 (폰)**:
   1. 개발 빌드 설치
   2. 키 파일 2개(meshy.local.json, anthropic.local.json) push
   3. 사진 1장으로 생성
   4. logcat에서 꼬리 판단 1회와 그 결과를 확인
   5. 확인 화면 → 3D → 리깅 → AR

#### 구현 (12/16)

| 파일 | 바뀐 것 |
|---|---|
| `Pipeline/ClaudeTailContactChecker.cs` | `#if UNITY_EDITOR \|\| ANTHROPIC_DIRECT_CLIENT`. 키: 에디터 `.env`, 기기 `persistentDataPath/anthropic.local.json`. 오류 문구에 파일 내용(키)을 넣지 않음 |
| `Pipeline/TailCheckers.cs` | 같은 조건에서 Claude tc-v1. 기기에서는 `Debug.isDebugBuild`가 아니면 null (심볼이 새도 키 파일을 안 읽는 이중 안전장치). 유료 확인 창 한 줄 `SpendLine()` |
| `Editor/DevKeyBuildGuard.cs` (새 파일) | 빌드 가드 (`IPreprocessBuildWithReport`, 가장 먼저 실행). 메뉴 `Tools/Dev Build/…` |
| `UI/DogCreationFlow.cs`, `UI/DogCreationUI.cs`, `UI/CreationStrings.cs` | 생성 화면 실제 모드, 비용 확인 화면 |
| `Editor/MeshyDebugWindow.Pipeline.cs` | 유료 확인 창의 꼬리 판단 줄을 `TailCheckers.SpendLine()`으로 (내용 같음) |
| `.gitignore` | `anthropic.local.json`, `**/anthropic.local.json` |

**빌드 가드** — 빌드 시작 때 하나라도 걸리면 `BuildFailedException`으로 멈춘다 (APK를 만들지 않음).
- Development Build가 아닌데 `MESHY_DIRECT_CLIENT`나 `ANTHROPIC_DIRECT_CLIENT`가 켜져 있음. 심볼은 Player Settings(빌드 대상)와, 있으면 활성 Build Profile의 심볼을 합쳐서 본다.
- `Assets/StreamingAssets` 또는 `Resources` 폴더 안 파일에 `sk-ant-`, `ANTHROPIC_API_KEY`, `MESHY_API_KEY` 글자가 있음 (GLB 같은 바이너리도 바이트로 검사).
- Assets 아래에 `.env`나 `*.local.json`이 있음.
- 메뉴 `Tools/Dev Build/`:
  - **폰 개발 빌드 설정 (심볼 켜기 + Development Build)**: Android 심볼에 둘을 넣고 Development Build를 켠다 (확인 창 있음).
  - **출시 설정 (심볼 끄기)**: 둘을 뺀다.
  - **빌드 가드 점검 (지금 설정, 출시 빌드 가정)**: 빌드 없이 검사 결과만 Console에.
  - **빌드 가드 자체 시험**: `Temp/BuildGuardSelfTest`에 일부러 걸리는 가짜 Assets 폴더(가짜 `sk-ant-TEST…` 파일, `.env`, `anthropic.local.json`)를 만들어 9가지 경우를 검사하고 지운다. 진짜 Assets는 건드리지 않는다. 기대: `자체 시험: 9/9 통과`.
- 일부러 걸리게 해 보기 (실제 빌드): 폰 개발 빌드 설정 → Build Settings에서 Development Build만 끄고 Build → Console에 `[BuildGuard] 빌드 중단 … ANTHROPIC_DIRECT_CLIENT 심볼이 켜져 있음`이 나오고 APK가 생기지 않아야 한다. 확인 뒤 Development Build를 다시 켠다.

**생성 화면 실제 모드** (`DogCreationFlow`)
- 모드: 에디터는 가짜 시험으로 시작하고, 개발 칸의 `실제 모드로` 버튼으로 바꾼다. 폰 개발 빌드(가짜 없음)는 실제 모드로 시작한다. 출시 빌드(심볼 없음)에는 실제 모드가 없다.
- 실제 모드: `MeshyDirectClient(DevKeyProvider)` (에디터 `.env`, 기기 `meshy.local.json`) + `TailCheckers.ForRealMode()` + job 위치 `persistentDataPath/dogs` (디버그 창 실제 탭과 같은 곳).
- **비용 확인 화면**: 실제 모드 파이프라인은 `ConfirmSpend`가 항상 있다. 그래서 시작·괜찮아요(3D)·다시 만들기·이어하기의 유료 요청 앞에서 모두 화면이 뜬다. 잔액 확인(GET, 무료)은 확인 전에 한다.
  - 시작: "최대 53크레딧" (리깅용 이미지 6 + 꼬리 자동 수정 6 + 3D부터 41). 꼬리 판단기가 없는 빌드는 47.
  - 꼬리 판단 줄: "claude-haiku-5-5/tc-v1 (키 위치) — 이미지 세트당 최대 2회, 1회 약 $0.0005, Anthropic 별도 과금 (Meshy 크레딧 아님)"
  - 취소: 시작이면 job을 만들지 않고 어깨 높이 화면으로, 괜찮아요·다시 만들기면 확인 화면 그대로. "취소했어요. 유료 요청은 보내지 않았어요."
  - '잠시 멈추기'를 눌러도 취소와 같다.
- 개발 칸(실제 모드): Meshy 키 파일 유무, 꼬리 판단기와 키 상태. 키 값은 보이지 않는다.
- 가짜 시험 모드는 그대로다 (FakeMeshyClient + FakeTailContactChecker, 묻지 않음, `Temp/MeshyFakeUI`).
- height_meters는 아직 기본값 0.5를 보낸다 (계수 k는 12/17).

#### 폰에서 할 순서 (12/17)

패키지 `com.Gyunity.MyLittleAngel`. 키 파일 자리는 `/sdcard/Android/data/com.Gyunity.MyLittleAngel/files/`이다 (= persistentDataPath, 앱을 한 번 켜야 폴더가 생김). adb는 `F:\Unity\6000.6.8f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe`이다.

1. **Meshy 결제·잔액 확인**: 웹에서 잔액 53 이상인지 본다 (사진 1장 1회 최대 53, 다시 만들기 1회마다 +6~12).
2. **키 파일 2개 만들기** (프로젝트 밖, 예: 바탕화면. 커밋하지 않음):
   - `meshy.local.json` → `{"MESHY_API_KEY":"..."}`
   - `anthropic.local.json` → `{"ANTHROPIC_API_KEY":"..."}`
3. **빌드**: `Tools/Dev Build/폰 개발 빌드 설정` → `빌드 가드 점검`(개발 빌드라면: 통과) → Build And Run. Console에 `[BuildGuard] 통과: Development Build, 개발 심볼 [MESHY_DIRECT_CLIENT, ANTHROPIC_DIRECT_CLIENT]`.
4. **앱을 한 번 켰다 끄고 키 파일 넣기**:
   - `adb push meshy.local.json /sdcard/Android/data/com.Gyunity.MyLittleAngel/files/`
   - `adb push anthropic.local.json /sdcard/Android/data/com.Gyunity.MyLittleAngel/files/`
   - 사진: `adb push 사진.jpg /sdcard/Android/data/com.Gyunity.MyLittleAngel/files/input/`
5. **앱 실행 → 내 강아지 만들기**: 개발 칸에 `실제 모드`, `Meshy 키 있음 (meshy.local.json)`, `꼬리 판단: claude-haiku-5-5/tc-v1 (키 파일 anthropic.local.json)`이 보이는지 본다.
6. **사진부터 AR까지**: input 폴더 사진 불러오기 → 어깨 높이 → 만들기 시작 → 비용 확인 화면(최대 53) 진행 → 이미지·꼬리 확인 → 확인 화면 '괜찮아요' → 비용 확인(41) 진행 → 3D·리깅 → 완료 → 내 방에 불러오기 → 바닥 터치.
7. **logcat**: `[TailCheck] POST …`, `[TailCheck] → …`, `[Pipeline] … 꼬리 판단 …`, 크레딧 줄. 소요 시간, 크레딧, 닮은 정도를 기록한다.
8. **끝나면**: `Tools/Dev Build/출시 설정 (심볼 끄기)`. 키 파일은 기기에만 둔다 (필요하면 `adb shell rm`으로 지움. 사용자가 직접).

#### 폰 E2E 1회 결과 (12/17, SM-G781N, 사진 1장)

순서 1~8을 모두 마쳤다. 8은 12/17 밤에 했다: 출시 설정을 했고 Editor.log에 `Android 심볼 []`이 찍혔다. 빌드 가드 점검은 출시·개발 모두 통과했다. 키 파일 2개는 다음 폰 테스트 때 쓰려고 기기에 그대로 둔다 (사용자 결정). Development Build는 켜진 채이고, 출시 빌드를 할 때 끈다. 로그는 `[Pipeline]`·`[TailCheck]`만 거른 logcat이다.

**1차 시도** `20261217-053422-85e1` (14:34 시작)
- 이미지 생성 6크레딧. 꼬리 판단 1회 "안 닿음 (모든 이미지에서 꼬리와 등 사이에 틈이 보임)". 14:34:52에 확인 대기가 됐다.
- 이미지 생성 중 다른 앱을 열었다가 앱이 꺼졌다. 다시 켜니 이어지지 않아서 처음부터 다시 했다 (logcat 프로세스 번호가 8999 → 16745로 바뀜). 이 job의 6크레딧은 손실이다.
- 사진 다리 옆에 물체가 같이 찍혔고, 생성된 이미지 발밑에 회색 받침이 생겼다.

**2차 시도** `20261217-054206-ed9d` (14:42:06 시작 → 14:47:47 완료, 5분 41초)

| 단계 | 시간 | 크레딧 |
|---|---|---|
| 이미지 생성 | 20초 | 6 |
| 꼬리 판단 1차 → 닿음, 자동 수정, 2차 판단 → 닿음 (수정본으로 진행) | 33초 | 6 |
| 확인 화면 대기 | 8초 | – |
| 3D 생성 (multi-image-to-3d) | 1분 34초 | 30 |
| remesh | 2분 28초 | 5 |
| rig-check (riggable=True, quadruped) | 10초 | 1 |
| 리깅 | 20초 | 5 |
| 합계 | | 53 (계획 최대치와 같음) |

- 전체: 14:34 첫 시작 → 14:47 완료, 약 13분. 크레딧 59 (1차 6 + 2차 53). 잔액은 1788에서 약 1729 (웹에서 확인 필요).
- 꼬리 판단: 3회, 회당 4~6초, 합계 약 $0.0014.
- 입력: 어깨 40cm. `height_meters`는 아직 기본값 0.5가 나감.
- 닮은 정도: 꽤 닮음.
- 꼬리 모양: 가시처럼 삐죽삐죽 튀어나옴 (철퇴 모양). AR에서 꼬리가 등에 닿지는 않았다.
- 꼬리 판단과 실제: 판단기는 1차·2차 모두 "닿음"이었다. 그러나 AR의 최종 모델에서는 닿지 않았다. 최종 모델은 자동 수정본에서 만든 것이므로, 판단이 틀렸는지는 아직 모른다. → 12/17 밤 확인: 1차·2차 모두 헛경보 (아래 후보 4번).
- AR: 바닥 인식이 오래 걸리고 바닥이 이상하게 잡혀서 강아지 움직임 확인이 늦어졌다.
- 크기: 바닥 인식 문제로 판단하지 못함.
- 한글 (Noto Sans KR, 12/17 적용): 모든 화면에서 정상.

#### 다음에 할 일 후보 (12/17 폰 E2E에서)

1. **AR 바닥 다시 놓기 버튼**: 바닥을 다시 찾고 강아지를 다시 놓는다.
2. **바닥 영역 보이기 켜기/끄기**: 지금은 강아지가 나오면 바닥 표시가 사라진다. 체크로 보이게 하고 끌 수 있게 한다.
3. **꼬리 가시 모양**: 어느 단계에서 생기는지 본다. 기기 `dogs/20261217-054206-ed9d/preview/`의 `view_*.png`(원래)와 `fix_view_*.png`(수정본)를 비교한다.
   - 수정본에서 이미 삐죽하면 꼬리 수정 프롬프트 문제다.
   - 이미지는 깔끔한데 3D에서만 삐죽하면 3D·remesh 문제다.
   - **12/17 밤 비교 결과 (사용자): 원인은 꼬리 수정 단계다.**
     - 수정본에서 꼬리가 말리고 부풀었다. 앞모습에서는 머리 뒤로 삐죽한 털 뭉치가 보인다.
     - 원래 이미지에는 없던 모양이 수정본에서 생겼다. 이 모양이 3D의 가시 꼬리가 됐다.
   - `fix_view_*` 순서가 원래 이미지와 다르다. 원래와 달리 `fix_view_2`가 뒷모습, `fix_view_3`이 옆모습이다.
     - **확인 필요**: 3D 생성(multi-image-to-3d) 입력 순서에 영향이 있는지 본다.
   - 다음 개발일: 꼬리 수정 프롬프트(`tail-fur-fix`)를 다시 본다. 꼬리의 모양과 길이는 그대로 두고 몸에서만 떼게 한다.
     - 프롬프트를 바꾸면 Docs/prompt-history.md 규칙대로 기록한다.
4. **꼬리 판단 결과 (12/17 밤 사용자 확인)**:
   - **1차 "닿음"은 헛경보다.** 원래 이미지(`view_*.png`)의 옆모습에 틈이 있다.
     - 1차 시험 때와 같은 패턴이다. 뒷모습에서 꼬리가 등 앞에 겹쳐 보이는 것을 닿음으로 셌다.
   - **2차 "닿음"도 헛경보다** (12/17 밤 사용자 정정). 수정본의 말린 꼬리는 등 위에 떠 있고 닿지 않는다.
   - 실기기 첫 테스트의 판단 2회는 **둘 다 헛경보**다. 놓침은 0이다.
   - 정답표 `Docs/tail-check-answers.csv`에 실기기 세트 2개를 추가했다 (사용자). 원래(`…ed9d`)와 수정본(`…ed9d/fix`) 둘 다 정답은 `안 닿음`이다.
   - **결론**: 헛경보의 대가는 6크레딧만이 아니다. 필요 없는 수정이 모델 품질을 망칠 수 있다.
     - tc-v1을 확정할 때는 헛경보 대가를 1마리 평균 약 +3크레딧으로 계산했다. 이 계산을 다시 봐야 한다.
     - 다음 개발일: 판단 기준도 다시 본다. 뒷모습 겹침은 무시하게 한다.
     - 참고: tc-v2는 옆모습만 보게 했지만, 꼬리 뿌리 쪽을 닿음으로 세어 헛경보가 줄지 않았다.
5. **[1순위, 다음 개발일] 앱이 꺼진 뒤 이어지지 않음**: 이미지 생성 중 다른 앱을 열었다가 앱이 꺼졌다. 다시 켰을 때 1차 job을 이어가지 않고 처음부터 다시 해서 6크레딧을 잃었다.
   - **12/17 밤 코드 확인: 앱을 다시 켜면 이어하기 버튼은 뜨지 않는다 (만들어진 적이 없는 기능).**
     - `DogCreationFlow`의 job은 메모리에만 있다. 앱을 켤 때 `DogCreationJob.ListAll`/`Load`로 디스크의 job을 읽는 코드가 없다. 생성 화면 쪽에서 이 둘을 부르는 곳이 없다 (디버그 창, DogModelSwitcher만 부름).
     - `CanResume`은 같은 실행 안에서 오류나 중지가 났을 때만 켜진다. 앱이 꺼지면 처음 사진 화면으로 시작한다.
     - 그래서 폰으로 시험하지 않아도 결과를 안다. 크레딧도 쓰지 않았다.
   - 1차 job `20261217-053422-85e1`은 기기에 `AwaitingConfirm`(확인 대기) 상태로 남아 있다. 리깅용 이미지가 이미 있으므로, 이어서 쓸 수 있으면 그 6크레딧은 손실이 아니다.
   - 할 일 후보: 생성 화면을 열 때 끝나지 않은 실제 job을 찾아 "하던 강아지 이어서 만들기" 버튼을 보여 준다. 끝나지 않은 job은 Done·NotRiggable이 아닌 것이다. 확인 대기 job은 POST 없이 확인 화면으로 바로 간다.
   - 구현하면 가짜 점검과 에디터 Play로 먼저 확인한다. 그 뒤 다음 폰 테스트에서 위 1차 job으로 버튼이 뜨는지만 본다. 버튼은 누르지 않는다. 누르더라도 확인 화면까지는 크레딧을 쓰지 않는다.
6. **발밑 회색 받침**: 1차 이미지 발밑에 회색 받침이 생겼다. 원본 사진 다리 옆 물체 때문일 가능성이 있다.
   - 사진 안내 문구에 "주변에 물건이 없는 사진"을 넣을지 검토한다.
   - 이미지 프롬프트에 "발밑 바닥·받침 없이"를 넣을지 검토한다 (프롬프트 바꾸면 Docs/prompt-history.md 규칙대로).
7. **생성 시간**: 2차 5분 41초 중 remesh가 2분 28초로 가장 길었다. 같은 단계 시간을 몇 번 더 재서 평소인지 본다.
8. **크기 다시 확인**: 바닥 인식이 고쳐진 뒤 어깨 40cm에 맞는지 다시 본다.
