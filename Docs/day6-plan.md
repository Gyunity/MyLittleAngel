# 6일차 계획

> 12/13 작성, 12/16 수정: 보호자 확인 화면의 '꼬리 떼기' 버튼을 없애고 자동 꼬리 판단·수정으로 바꿈.
> automation-plan.md 6일차(생성 화면과 실기기 E2E)의 내용도 이 문서로 옮김.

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
- `ClaudeTailContactChecker` (12/16 오후, 에디터 전용): Claude Haiku 5.5로 실제 판단. 아직 파이프라인·생성 화면에는 연결하지 않음. 정확도 시험(아래) 뒤에 연결한다.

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
- 예상 비용(호출 전 확인 창에 보이는 값): 세트당 약 $0.001. 입력은 이미지 토큰 + 텍스트 800, 출력은 1,500으로 넉넉히 잡음. 12세트면 약 $0.011. 실제 비용은 응답의 usage로 계산해 결과 파일에 적는다.

**판단 프롬프트 `tc-v1`** (원문. 바꾸면 코드의 `PromptVersion`과 이 문서를 같이 고침)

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

출처 추가: [S1] https://platform.claude.com/docs/en/build-with-claude/structured-outputs

## 2. 생성 화면 (automation-plan.md 6일차에서 옮김)

- 순서: 사진 고르기 → 어깨 높이 입력 → 진행 상태 → 보호자 확인 → 진행 상태 → 완료. 오류가 나면 오류 화면.
- 우선순위:
  1. 사진 고르기 (1~3장, 안내 문구 "밝은 곳에서, 입을 다문 사진 권장")
  2. 어깨 높이 입력 (cm). height_meters(머리 끝까지 전체 높이)로 바꾸는 계수 k는 12/17에 정함. 오늘은 `job.shoulderHeightCm`에 저장만 하고 height_meters는 기본값 0.5를 보냄.
  3. 진행 상태: 이미지 만드는 중 → 꼬리 확인 중 → 3D 만드는 중 → 리깅 중 → 완료
  4. 보호자 확인 화면: 괜찮아요 / 다시 만들기
- 사진 고르기: 에디터는 파일 선택 창. 기기 갤러리(NativeGallery 등)는 아직 정하지 않음. 그 전까지 기기는 `persistentDataPath/input/` 폴더의 사진 목록.
- 모드: 오늘은 "가짜 시험"(FakeMeshyClient + FakeTailContactChecker, 크레딧 없음)만 에디터 Play에서 끝까지 돌린다. 실제 모드는 비활성.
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
- 아직 안 한 것: 실제 모드 연결(비용 확인 화면 포함), 기기 갤러리, 기기 한글 폰트, 오류 화면 디자인.

## 3. 실기기 E2E (automation-plan.md 6일차에서 옮김)

- 실기기에서 사진 1장과 3장으로 각각 처음부터 끝까지 생성해 소요 시간, 크레딧, 닮은 정도를 기록 (기획서 6번 검증 항목).
- 한글 폰트와 실제 모드 연결 뒤에 한다.
