# 6일차 계획

> 12/13 작성, 12/16 수정: 보호자 확인 화면의 '꼬리 떼기' 버튼을 없애고 자동 꼬리 판단·수정으로 바꿈.
> automation-plan.md 6일차(생성 화면과 실기기 E2E)의 내용도 이 문서로 옮김.

## 현재 결론 (12/22 밤)

- **포메형 꼬리는 말림 유지 방식으로는 못 뗀다.**
  - v3h: 포메 3464 2/2 분리였지만 실기 425d에서는 닿았다.
  - v3h2: 425d 3/3 닿음. 꼬리 끝이 등·엉덩이로 돌아왔다.
- **곧은 꼬리(v3i2)는 이미지 → 3D → 리깅 → 걷기까지 분리에 성공했다** (425d 포메 사진 1장).
  - 이미지 단계: v3i4가 꼬리 3/3 성공(풍성한 털까지)했지만 털 색이 흔들렸다. v3i5는 털 색 3/3 고른 크림, 꼬리 2/3 (2회차는 처져 엉덩이·뒷다리에 붙음).
  - 12/22 밤 결정: 자동 재생성은 v3i5, 재생성 뒤 판단은 곧은 꼬리 판단기 tc-v5 (아래 "곧은 꼬리 재생성 v3i5 + tc-v5").
  - 꼬리가 몸과 떨어져 따로 움직이고, 다리도 정상이다 (사용자 Blender 확인).
  - 남은 문제: 꼬리 털이 사진보다 매끈해졌다.
- **말림·각도는 앱에서 꼬리 뼈로 되돌리는 방향**으로 간다.
  - 사용자가 Blender에서 꼬리 뼈를 굽혀 말아 봤고, 질감만 유지되면 괜찮아 보였다.
  - 다만 이 포메 리깅은 꼬리 뼈가 3개뿐이다 (아래 "v3i2 포메 3D 시험").
- **리깅 확인이 False여도 리깅은 성공할 수 있다.**
  - v3i2 포메: 확인 False(limbs_not_separated)였지만 리깅은 SUCCEEDED (5크레딧).
  - Meshy 문서상 확인 결과는 리깅 동작을 바꾸지 않고, 리깅이 FAILED면 크레딧을 돌려준다 (0).
- 바꾸지 않은 것: 파이프라인 기본값 v3f, 리깅 확인이 False면 멈추는 파이프라인 동작. 자동 재생성 상수는 12/22 밤 사용자 결정으로 v3h·v3h2 → v3i5.
- 다음 할 일 (계획만, 구현 전):
  - v3i3 프롬프트: 12/22 밤 추가하고 425d로 1회 시험했다.
    - 꼬리 털은 풍성해졌지만 v3h처럼 위로 말려 등 쪽을 향했고, 앞모습도 꼬리가 몸 옆으로 나왔다.
    - "사진처럼 풍성하게"가 포메의 말린 자세까지 불러온 것으로 본다.
  - v3i4 프롬프트: 12/22 밤 추가. 곧은 꼬리 문장을 맨 앞과 맨 뒤에 두고, 꼬리 털 기준을 사진 속 꼬리 대신 몸 털로 했다.
    - 425d 3회 결과: 꼬리는 3/3 성공 (곧게 뒤로, 풍성, 앞모습 가림, 분리).
    - 털 색이 흔들렸다: 2회차는 크림이 거의 흰색, 1·3회차는 등·옆구리에 진한 베이지 얼룩.
    - 원인 추정: "as in the photos"를 빼면서 색 문장이 빠졌다. 원본 사진은 무늬 없는 옅은 크림이지만, 해 질 녘 옆빛 때문에 등·옆구리가 살구·베이지로 보인다. 그래서 빛도 원인일 수 있다.
  - v3i5 프롬프트: v3i4 + 몸·꼬리 털 색과 무늬는 사진 그대로, 빛 차이는 털 색이 아님. 425d 3회: 색 3/3, 꼬리 2/3. 원문·결과는 prompt-history.md.
  - ~~자동 재생성 프롬프트를 곧은 꼬리 버전으로 바꿀지 결정~~ → v3i5로 바꾸고 tc-v5로 판단 (12/22 밤 구현, 아래)
  - ~~tc-v5 정확도 시험~~ → 질문 2 기준을 바꿔 10세트 × 3회 30/30, 확정 (12/22 밤, 아래 "tc-v5 시험과 확정")
  - 질문 2 검증용 세트 모으기: "앞모습 가림 + 처져 붙음" 이미지가 나오면 `Docs/tail-straight-answers.csv`에 실패로 넣고 tc-v5를 다시 시험
  - ~~포메 사진으로 실제 job 돌리기~~ → job b907: v3i5 재생성본의 꼬리가 등 중간에서 솟았는데 tc-v5가 통과시킴. v3i5 뿌리 문장과 tc-v5 질문 3을 더했지만 Haiku가 못 잡음 (아래 "포메 실제 job b907과 tc-v5 질문 3"). b907은 진행하지 않음.
  - 다음 할 일 후보 (12/22 밤, 만들기 전, 하나씩 사용자 결정):
    1. tc-v5를 Sonnet으로 12세트 시험.
       - 같은 프롬프트로 모델만 바꿔서, 뿌리 위치·말린 꼬리 닿음을 보는지 확인한다.
       - Anthropic 유료 호출이다. 비용이 Haiku보다 크므로 예상 비용을 확인하고 돌린다.
       - 시험 창은 지금 모델이 Haiku로 고정이라, 모델을 고르게 하는 코드 변경이 필요하다.
    2. 옆모습 실루엣으로 꼬리 뿌리 위치를 코드로 재기.
       - 배경이 흰색이므로 옆모습 이미지에서 몸 윤곽을 뽑아 엉덩이 뒤 끝(x)과 꼬리가 등선에서 갈라지는 지점(x)을 비교한다.
       - 무료이고 같은 이미지엔 항상 같은 답을 낸다. 머리 방향(좌우)과 털이 많은 꼬리·엉덩이 경계를 어떻게 찾을지는 정해야 한다.
       - b907/fix(엉덩이 끝 x≈200, 뿌리 x≈300~380)와 통과 6세트로 먼저 맞는지 본다.
    3. 실수 목록 만들기.
       - 이미지 생성에서 나온 실수와, 그걸 잡는 방법·잡히는 정도를 한곳에 정리한다.
       - 오늘 나온 것: 꼬리 닿음, 앞모습 꼬리, 꼬리 처짐, 털 색, 꼬리 뿌리 위치.
       - 실수마다 예시 세트(trial·job 폴더), 막는 프롬프트 문장, 판단기 질문과 시험 결과, 아직 못 잡는 것을 적는다.
  - 파이프라인에서 확인 False여도 리깅 보내기
  - 앱에서 꼬리 뼈로 말기

### 곧은 꼬리 재생성 v3i5 + tc-v5 (12/22 밤, 사용자 결정, 유료 호출 없음)

- 흐름 (두 단계일 때):
  - 처음 v3f 이미지: tc-v1 + 확인 판단(tc-v4). 지금과 같다.
  - 둘 다 닿음 → v3i5 재생성 → **tc-v5 한 번**. 통과 → 진행. 실패 → v3i5로 2번째 재생성 → tc-v5. 그래도 실패 → '괜찮아요' 막기.
  - tc-v1만 닿음(확인 안 닿음) → tail-detach → 재판단은 지금처럼 tc-v1 + 확인. 둘 다 닿음이면 v3i5 재생성 → tc-v5.
  - tc-v5가 오류면 한 번 다시 판단한다. 그래도 오류면 2번째 재생성 없이 '괜찮아요'를 막고 "꼬리 확인을 못 했어요. 다시 만들기를 눌러 주세요"로 안내한다 (job.json tailBlockedUnchecked). 사용자 결정: "꼬리가 붙은 채로는 절대 3D로 안 넘어감" 규칙에 따라 확인 못 한 이미지도 넘기지 않는다.
  - 세트당 판단 최대 6번 (원래 2 + 1번째 처리본 2 + 2번째 재생성본 tc-v5 2), 크레딧 최대 59는 그대로.
- tc-v5 (`ClaudeTailContactChecker` PromptV5, `TailCheckers.StraightPromptVersion`):
  - 얼굴(두 눈)이 보이는 이미지를 앞모습, 가장 가로로 긴 이미지(또는 side view 이름표)를 옆모습으로 찾는다. 이미지 순서에 기대지 않는다.
  - 질문 1: 앞모습에서 꼬리가 몸 옆·다리 사이·머리 위로 보이면 실패. 이 프롬프트로는 꼬리가 몸 뒤에 가려 안 보이는 게 정상.
  - 질문 2: 옆모습에서 꼬리 뿌리 구간을 뺀 나머지 꼬리가 엉덩이·등·뒷다리에 닿거나 붙으면 실패. 실처럼 가는 틈도 닿음, 확실하지 않으면 닿음.
  - 뒷모습에서 엉덩이 위 동그란 털 뭉치(뒤로 뻗은 꼬리)는 정상이라고 적었다.
  - 답 순서: front_tail_visible_note, side_tail_note (관찰) → front_tail_visible, tail_touching_body, pass, reason. 예문 reason은 넣지 않았다.
- 내가 정하고 사용자가 확인한 것 (12/22 밤):
  - 앞모습에서 등 위로 꼬리 끝이 조금 보이는 것은 "보임"으로 치지 않게 했다 (곧게 뒤로 뻗은 꼬리 끝이 등선 위로 살짝 보일 수 있음).
  - 12/22 밤 전에 확인받고 3D로 넘어간 job은 tc-v5를 새로 하지 않는다. 확인 대기 중인 예전 job(v3h-regen 경로)은 '괜찮아요' 전에 tc-v5로 다시 본다.
- job.json: tailChecks에 purpose "straight" 기록 (pass, frontTailVisible, tailTouchingBody, frontNote, sideNote). 이어하기 때 기록이 있으면 다시 하지 않는다.
- 점검: 가짜 시나리오 23·31·33·34·36·37·38 고침, 39 (tail-detach 뒤 v3i5 → tc-v5), 40 (tc-v5 오류 → 한 번 다시, 2번 오류 → 확인 못 함으로 막힘), 41 (예전 v3h-regen job 이어하기) 추가 → 41개. 이어하기 점검 R3·R13·R14 고침.
- 시험 창: 판단 프롬프트에서 tc-v5를 고르면 정답이 통과/실패로 바뀌고 정답표는 `Docs/tail-straight-answers.csv`를 쓴다 (닿음 정답표와 기준이 달라 따로 둠).
  - 통과 6: v3i2, v3i4 1·2·3회차, v3i5 1·3회차. 실패 4: v3i 1·2회차, v3i3, v3i5 2회차.

### tc-v5 시험과 확정 (12/22 밤, 10세트 × 3회씩 2번, 사용자가 돌림)

- 첫 기준 (`Logs/tail-check/20261222-182953_…_tc-v5_x3.md`, $0.0202): 정확도 8·7·8/10.
  - 실패 4세트는 12/12 잡았지만 모두 질문 1로 잡았다.
  - 헛경보 7/18은 모두 질문 2 때문이었다. 들린 꼬리 뿌리 쪽의 좁은 틈을 "닿음"으로 봤다.
- 질문 2 수정 (사용자 결정):
  - 뿌리 구간을 꼬리 길이 약 1/3로 넓혔다.
  - 그 밖에서 꼬리 아래 털이 몸 털과 한 덩어리로 보이면 닿음, 좁아도 배경이 보이면 안 닿음.
  - "실 같은 틈도 닿음"·"모르겠으면 닿음"은 tc-v5에서 뺐다. 질문 1, 판정 순서, 오류 처리는 그대로. 원문과 이유는 prompt-history.md.
- 새 기준 (`…/20261222-183613_…_tc-v5_x3.md`, $0.0175): **30/30**, 헛경보 7/18 → **0/18**, 실패 4세트 12/12 (모두 질문 1로 잡음), 오류 0.
- **결정: tc-v5 새 기준으로 확정.**
- 남은 문제:
  - 질문 2는 30번 모두 "안 닿음"이라, 실제 닿음을 잡는지는 검증되지 않았다.
  - v3i5 2회차의 처진 꼬리도 질문 2는 못 잡았다 (두 기준 모두 0/3).
  - 앞모습에서는 가려졌는데 처져 붙은 이미지가 나오면 지금은 놓칠 가능성이 크다. 그런 이미지가 나오면 정답표에 넣고 다시 시험한다 (위 "다음 할 일").

### 포메 실제 job b907과 tc-v5 질문 3 (12/22 밤)

- job `20261222-094726-b907`: v3f 원본은 tc-v1·tc-v4 둘 다 닿음이어서 v3i5로 재생성했다.
  - 재생성본은 꼬리가 엉덩이 끝이 아니라 등 중간에서 솟았다 (옆모습 엉덩이 뒤 끝 x≈200, 꼬리 뿌리 x≈300~380).
  - tc-v5(질문 2개)는 통과시켰다. 사용자는 '진행'을 누르지 않았다.
- 고친 것 (사용자 결정):
  - v3i5 꼬리 문장 맨 앞에 뿌리 위치 문장을 더했다. 더한 뒤 이미지 시험은 아직 안 했다.
  - tc-v5에 질문 3(옆모습에서 꼬리 뿌리가 엉덩이 맨 끝에서 나오는가)과 관찰 칸 tail_base_note를 더했다. 세 질문 중 하나라도 실패면 실패다. 원문은 prompt-history.md.
- 시험 (Haiku 5.5):
  - 12세트 × 3회 (`Logs/tail-check/20261222-185446_…`): 기존 10세트 30/30 유지, 헛경보 0.
    - b907/fix는 1/3, b907 원본은 2/3 잡았다. 그중 1회는 세 질문 모두 통과인데 모델 pass만 false였다.
  - b907 2세트 × 3회 (`…/20261222-190640_…`): 6/6 통과 (놓침). 관찰 칸은 뿌리를 "엉덩이 끝", 꼬리 아래를 "배경 보임"으로 적었다.
  - 질문 3이 "등 중간"이라고 답한 것은 42회 중 1회뿐이다. Haiku가 이 차이를 이미지에서 못 보는 것으로 본다.
- 그대로 둔 것: 파이프라인 설정 전부 (v3f 기본값, 자동 재생성 v3i5, tc-v5 질문 3 포함). 따라서 지금 파이프라인은 등 중간에서 솟은 꼬리를 대부분 통과시킨다.
- 정답표 `Docs/tail-straight-answers.csv`: 12세트 (통과 6, 실패 6).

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

### 2번 꼬리 판단 기준·꼬리 수정 프롬프트 재검토 (12/22, 코드·문구만, 유료 호출 없음)

배경: 12/17 폰 E2E에서 판단 2회가 모두 헛경보였다 (1장 "다음에 할 일 후보" 4번). 필요 없는 수정(tail-fur-fix)이 꼬리를 말고 부풀려서 3D에서 가시 꼬리가 됐다. 헛경보의 대가는 6크레딧만이 아니라 품질 저하다. 놓침은 36크레딧이므로 놓침 0은 꼭 지킨다.

**판단 프롬프트 `tc-v3`** (`ClaudeTailContactChecker.QuestionPromptV3`. tc-v1·tc-v2는 코드와 이 문서에 그대로 둠)

바꾼 점 (tc-v2 기준):
- 옆 이미지로만 판단하는 것과 옆 이미지 이름표(가로가 제일 넓은 이미지)는 tc-v2와 같다. 폭으로 고르므로 수정본처럼 이미지 순서가 달라도 맞다.
- 정면·뒤 이미지의 겹침은 **배경이 안 보여도** 닿음이 아니라고 적었다 (tc-v1 헛경보와 실기기 1차의 원인).
- 말리거나 들린 꼬리가 등 위에 떠 있고 아래로 배경이 보이면, 틈이 작아도 안 닿음이라고 적었다 (실기기 2차의 원인).
- 꼬리 뿌리를 "몸에서 나와 꼬리 굵기 한 개 정도까지"로 정했다. 뿌리는 닿음으로 세지 않고, 불확실의 이유로도 쓰지 않는다 (tc-v2 헛경보의 원인).
- 놓침 0을 지키는 규칙은 남겼다. 뿌리 밖에서 꼬리·털이 윤곽에 얹히거나 섞여 틈을 알 수 없으면 닿음이다.
- 시스템 프롬프트와 답 스키마는 tc-v2와 같다.

사용자 (이미지 뒤):
```
The images above show the same dog from different angles: one side view (profile) and front or back views.

Question: in 3D, does the tail, or any hair or fur of the tail, physically touch or rest on the dog's back, hips or hind legs?

How to judge:
- Judge contact from the side view only. The image labeled "side view" is the side view; if no image is labeled, use the image that shows the dog in profile.
- Ignore the front and back views for contact. In those views the tail is in front of or behind the body, so it overlaps the back or hips in the picture even when there is space between them in 3D. This overlap is NOT touching, even if no background is visible between the tail and the body in those views. Use them only to understand the tail's shape.
- The tail base is the part of the tail where it grows out of the body, up to about one tail-width away from the hips. The tail base is always attached to the body: never count it as touching, and do not let it make you unsure.
- touching = false if, in the side view, background is visible between the rest of the tail (everything beyond the base, including its fur and fur tips) and the outline of the back and hips. A curled or raised tail that floats above the back with background visible under it is NOT touching, even if the gap is small.
- touching = true if, in the side view, any part of the tail beyond the base, or its fur, meets, rests on or merges into the outline of the back, hips or hind legs with no background between them.
- If, beyond the base, you cannot tell whether there is background between the tail and the body (for example the tail fur and the body fur blend together), answer touching = true.

reason: one short sentence in Korean about the side view that names the part, for example "옆 이미지에서 꼬리 끝 털이 등 윤곽에 얹혀 있음" or "옆 이미지에서 말린 꼬리가 등 위에 떠 있고 뿌리 밖으로는 틈이 보임".
```

**채택 기준 (tc-v1 → tc-v3)**
- 정답표 14세트(닿음 4, 안 닿음 10. 실기기 `…ed9d`, `…ed9d/fix` 포함)로 tc-v1과 tc-v3를 같은 날 한 번씩 돌린다 (사용자가 시험 창에서 직접. 예상 각 약 $0.007).
- **놓침 0이면서 헛경보가 tc-v1보다 적을 때만** 채택한다. 실기기 2세트도 맞아야 한다. 놓침이 1개라도 있으면 채택하지 않는다.
- **주의: tc-v3는 이 14세트의 틀린 사례를 보고 만든 문구라, 14세트 통과는 잠정 채택 근거다.** 채택해도 이후 실기기 판단과 새 세트로 계속 확인한다. 새 세트는 정답표에 더해 다시 시험한다.
- 채택하면 `DefaultPromptVersion`을 바꾼다 (실제 모드·폰 개발 빌드가 같이 바뀜). 그 전까지 기본값은 tc-v1이다.
- 시험 창 `Tools/Tail Check Test`의 '판단 프롬프트'에서 tc-v1 / tc-v2 / tc-v3를 고른다. 결과 파일은 `Logs/tail-check/{시각}_claude-haiku-5-5_tc-v3.md/.csv`.
- 결과 비교: 두 결과 CSV를 세트별로 나란히 놓는다. 닿음 4세트를 맨 위에 따로 두어 놓침을 확인하고, 바뀐 세트와 놓침·헛경보 수를 적는다.

**꼬리 수정 프롬프트 `tail-detach` (검증 전)** (`MeshyDefaults.TailDetachPrompt`, 원문은 Docs/prompt-history.md)
- 방향: 꼬리 모양·말림·길이·굵기·털 길이·털 양은 그대로 둔다. 몸에 닿은 부분만, 꼬리를 한 덩어리로 조금만 옮겨 뗀다. 털·가시·말림을 더하거나 부풀리지 않는다. 이미 닿지 않은 뷰는 바꾸지 않는다.
- **검증 전**: 12/22에는 Meshy로 돌리지 않았다. 다음 Meshy 시험 때 ed9d 원래 이미지처럼 닿음 세트로 돌려 꼬리 모양이 유지되는지 본다.
- 파이프라인 자동 수정은 tail-detach를 쓴다 (`MeshyDefaults.AutoTailFixVersion`). tail-fur-fix는 디버그 창 '이전 이미지 고치기'의 비교용 선택지로 남겼다. job 화면에는 두 버튼이 있다 (요청은 보내지 않음).
- job.json 새 필드 `tailFixPrompt`: 자동 수정을 보낼 때 쓴 수정 프롬프트 버전이다. 새 이미지 세트가 되면 비운다. 값이 없는데 수정 작업이 있는 예전 job(예: ed9d)은 tail-fur-fix로 만든 것이다. 이어하기는 이미 있는 수정 작업 id를 그대로 쓰고, 새 POST를 할 때만 새 문구가 나간다.
- 시험 창의 수정본 세트(`{id}/fix`) 프롬프트 칸도 이 필드를 따른다 (예: `v3f+tail-detach`).

**fix_view 순서와 3D 입력 (코드 확인 결과)**
- 3D 요청(`MultiImageTo3DRequest`)은 `input_task_id`(수정했으면 수정 작업 id)만 보낸다. `image_urls`는 비워 둔다. 로컬 `fix_view_n.png`는 3D에 보내지 않는다.
- `fix_view_n` 번호는 Meshy가 돌려준 `image_urls` 순서를 그대로 따른다 (`DownloadPreviews`). 따라서 로컬 파일 순서는 3D 입력과 상관없다.
- Meshy 서버가 수정 작업의 뷰 순서를 3D에서 어떻게 쓰는지는 코드로 알 수 없다. 원래 이미지의 순서도 우리가 정하지 않는다.
- 꼬리 판단: tc-v1은 "순서가 다를 수 있음"이라고 적혀 있고, tc-v2·v3는 폭으로 옆 이미지를 찾으므로 순서와 상관없다.

**점검 (사용자가 Unity에서)**: 컴파일, `Tools/Meshy Pipeline Fake Check`(31개), `Tools/Dog Creation/재시작 이어하기 가짜 점검`(12개). 모두 무료다.
- 결과 (12/22): 가짜 점검 두 개 모두 통과.

**3차 시험 결과 (12/22, 14세트, 각 1회)** `Logs/tail-check/20261222-132113_…_tc-v1`, `20261222-132221_…_tc-v3`

| | 정확도 | 놓침 | 헛경보 | 오류 | 실기기 ed9d / ed9d/fix |
|---|---|---|---|---|---|
| tc-v1 | 6/14 | 1 (3dda) | 7 (모두 "뒤 이미지 겹침") | 0 | 헛경보 / 헛경보 |
| tc-v3 | 10/14 | 3 (b402, f865, 3dda) | 1 (352a) | 0 | 맞음 / 맞음 |

- tc-v3는 뒤 이미지 겹침 헛경보를 모두 없앴지만 놓침이 3개라 **채택 안 함**. tc-v1도 이번엔 3dda를 놓쳤다 (12/16에는 잡음). 같은 프롬프트도 결과가 흔들린다.
- tc-v3 놓침의 원인 추정 (옆 이미지를 열어 확인):
  - b402, f865: 말린 꼬리의 고리 안쪽 배경을 "꼬리 아래 틈"으로 읽었다. 꼬리 끝·늘어진 털은 등·엉덩이에 얹혀 있다. "떠 있는 말린 꼬리는 틈이 작아도 안 닿음" 규칙이 원인이다. 또 두 세트의 reason이 프롬프트의 안 닿음 예문과 거의 같았다 (f865 출력 62토큰). 예문을 베낀 것으로 본다.
  - 3dda: 꼬리 끝이 등 바로 위까지 와 있고 가는 틈이 보이는 경계 사례다. "틈이 작아도 안 닿음" 문구와 정면으로 부딪힌다.
  - 352a(헛경보): 풍성한 꼬리 뿌리가 엉덩이 털과 이어져 보여 "모르겠으면 닿음"이 걸렸다. 이번에는 건드리지 않는다 (놓침부터).
- **정답 기준 (12/22 결정)**: 3dda는 닿음 유지. **실처럼 가는 틈은 닿음**이다 (3D에서 붙을 가능성이 높음). 정답표 메모에도 적었다.

**판단 프롬프트 `tc-v4`** (`ClaudeTailContactChecker.QuestionPromptV4`. tc-v1~v3는 그대로)

바꾼 점 (tc-v3 기준):
- 유지: 옆 이미지로만 판단, 정면·뒤 겹침 무시(헛경보 7개를 없앤 핵심), 옆 이미지 이름표, 꼬리 뿌리 문장, 뿌리 밖에서 모르겠으면 닿음.
- 뺌: "말려서 떠 있는 꼬리는 틈이 작아도 안 닿음"과 그 예시, **reason 예문 전부**.
- 더함:
  - 말린 꼬리의 고리 안쪽 배경은 꼬리와 몸 사이의 틈이 아니다.
  - 꼬리 끝, 고리 끝, 늘어진 털이 등·엉덩이·뒷다리 윤곽에 얹히면 닿음이다.
  - 실처럼 가는 틈은 닿음이다.
  - 안 닿음은 꼬리 끝과 늘어진 털을 포함해 뿌리 밖 꼬리 전체가 윤곽과 분명한 배경 띠로 떨어져 있을 때만이다.
- **먼저 관찰하게 함**: 답 스키마에 관찰 칸 두 개를 touching 앞에 넣었다.
  - `tail_tip`: 옆 이미지에서 꼬리 끝과 가장 낮게 늘어진 털이 어디서 끝나는지
  - `below_tip`: 그 끝·털과 바로 아래 몸 윤곽 사이에 무엇이 보이는지 (분명한 배경 띠 / 실 같은 틈 / 없음)
  - 칸 순서대로 채우는지는 결과 CSV의 `raw` 열(답 원문)로 확인한다.
  - 파이프라인 기록은 지금처럼 touching·reason만 쓴다.
- 예상 비용 계산은 v4만 텍스트 1,100, 출력 1,000토큰으로 잡는다.

시스템 프롬프트는 tc-v2와 같다. 사용자 (이미지 뒤):
```
The images above show the same dog from different angles: one side view (profile) and front or back views.

Question: in 3D, does the tail, or any hair or fur of the tail, physically touch or rest on the dog's back, hips or hind legs?

How to judge:
- Judge contact from the side view only. The image labeled "side view" is the side view; if no image is labeled, use the image that shows the dog in profile.
- Ignore the front and back views for contact. In those views the tail is in front of or behind the body, so it overlaps the back or hips in the picture even when there is space between them in 3D. This overlap is NOT touching, even if no background is visible between the tail and the body in those views. Use them only to understand the tail's shape.
- The tail base is the part of the tail where it grows out of the body, up to about one tail-width away from the hips. The tail base is always attached to the body: never count it as touching, and do not let it make you unsure.
- A curled tail often shows background inside its loop. Background inside the loop of the curl is NOT a gap between the tail and the body. Only background between the tail and the outline of the back, hips or hind legs counts as a gap.
- touching = true if, in the side view, the tail tip, the end of the curl, or any hanging fur of the tail beyond the base rests on, meets or merges into the outline of the back, hips or hind legs.
- A gap as thin as a thread counts as touching, because in 3D it is likely to close.
- touching = false only if, in the side view, a clear band of background separates every part of the tail beyond the base, including the tip and any hanging fur, from the outline of the back, hips and hind legs.
- If, beyond the base, you cannot tell whether there is background between the tail and the body, answer touching = true.

Look at the side view first, then fill the fields in this order:
1. tail_tip: one short sentence in Korean saying where the tail tip and the lowest hanging fur of the tail end in the side view.
2. below_tip: one short sentence in Korean saying what is between that tip or fur and the outline of the body right below it: a clear band of background, a thread-thin gap, or nothing.
3. touching: your answer, following the rules above.
4. reason: one short sentence in Korean about the side view that names the part of the tail your answer is based on.
```

답 스키마 (tc-v4만):
```json
{"type":"object","properties":{"tail_tip":{"type":"string"},"below_tip":{"type":"string"},"touching":{"type":"boolean"},"reason":{"type":"string"}},"required":["tail_tip","below_tip","touching","reason"],"additionalProperties":false}
```

**반복 시험** (시험 창 '반복 횟수' 1~5)
- 1회차 전체 → 2회차 전체 순서로 돈다. 중지하면 끝난 것까지 저장한다.
- 세트마다 "닿음 k/N"과 회차별 답이 보인다. 판정은 맞음(모두 맞음) / 틀림(모두 틀림) / 흔들림(섞임)이다.
- 요약에는 회차별 놓침·헛경보와 그 평균·최악값이 나온다.
- 결과 파일: `{시각}_claude-haiku-5-5_{버전}_x3.md/.csv`. CSV는 회차마다 한 줄이고, `run`, `tail_tip`, `below_tip`, `raw` 열이 있다. md는 닿음 세트가 맨 위에 온다.

**채택 기준 (12/22 확정)**: 14세트 × 3회에서 **3회 모두 놓침 0**이면서 **평균 헛경보가 tc-v1보다 적을 때** 채택한다. 14세트로 만든 문구라 잠정 채택이고, 이후 새 세트로 계속 확인한다. 채택 전까지 기본값은 tc-v1이다.
- 다음 시험 (사용자): tc-v1, tc-v3, tc-v4를 각 14세트 × 3회 (126호출, 약 $0.06).

**4차 시험 결과 (12/22, 14세트 × 3회)** `Logs/tail-check/20261222-1337…_tc-v1_x3`, `…1340…_tc-v3_x3`, `…1342…_tc-v4_x3`

| | 놓침 평균 / 최악 | 헛경보 평균 / 최악 |
|---|---|---|
| tc-v1 | 0 / 0 | 4.67 / 6 |
| tc-v3 | 1.67 / 2 | 0 / 0 |
| tc-v4 | 0.67 / 1 | 2.67 / 4 |

- 채택 없음. 기본값 tc-v1 유지 (3회 모두 놓침 0).
- tc-v4 관찰 칸은 42개 답 모두 touching보다 먼저 채워졌다 (`raw` 열 확인). 그래도 말린 꼬리의 늘어진 털을 닿음으로 보는 헛경보가 남았다.
- **방향 (사용자 결정)**: 판단 기준을 더 다듬기보다, 헛경보 뒤에 도는 수정이 꼬리를 망치지 않게 한다. tail-detach가 안 닿은 꼬리를 그대로 두면 v3f + tc-v1 + tail-detach로 닮음을 지키면서 놓침 0이 된다. → tail-detach 검증을 먼저 한다.

### tail-detach 검증 + 이미지 프롬프트 v3h 준비 (12/22, 코드만, 유료 호출 없음)

**만료 확인 (job.json 기준, 네트워크 없음)**: ed9d의 이미지 작업은 12/20, 3464는 12/16에 만료됐다. 디버그 창 '이전 이미지 고치기'는 `input_task_id`로만 보내므로 두 job에는 그대로 쓸 수 없다. 로컬 이미지를 수정 입력으로 보내는 경로는 없다 (참고 사진으로 보내는 것은 "새로 그리기"라 파이프라인과 달라서 넣지 않음).

**시험 방법 (사용자 결정)**: 같은 사진으로 v3f를 다시 만들고, 그 작업에 tail-detach를 건다. 재생성 이미지가 닿았든 안 닿았든 두 마리 모두 건다. 안 닿은 꼬리를 그대로 두는지, 닿은 꼬리를 떼는지 둘 다 본다.
- 대상: ed9d(실기기, 12/17에는 헛경보), 3464(포메, 12/13에는 진짜 닿음). 새 이미지는 예전과 다를 수 있으니, 재생성 이미지의 닿음 여부는 사용자가 판정한다.
- 크레딧: 2마리 × (재생성 6 + tail-detach 6) = 24.
- v3h 시험 (tail-detach 결과를 보고 결정): 포메 3464, 송이 e8cf(사진 3장), 실기기 ed9d × 2회 = 36.

**코드**
- `MeshyDefaults.R2PromptV3h` 추가 (선택지만, 기본값 v3f). 원문은 Docs/prompt-history.md.
- Meshy Debug 파이프라인 탭 job 화면:
  - 리깅용 이미지 작업의 만료 시각을 보여 준다. 만료됐으면 '이전 이미지 고치기' 버튼을 끄고 안내한다.
  - **이 job 사진으로 다시 만들기 시험**: 단계별 탭에 job input 사진(전처리본, 파이프라인처럼 그대로 보냄)과 v3f를 채운다. 요청은 보내지 않는다.
- 단계별 탭: 시험 문맥이 있으면 위에 안내가 뜬다. 성공한 결과 칸에 **시험 세트로 저장**(다운로드만) 버튼이 생긴다. 저장한 재생성 세트에는 **이 결과에 tail-detach 걸기**(고치기 모드 채우기) 버튼이 생긴다. 꼬리 판단은 하지 않는다.
- 저장 위치: `persistentDataPath/trials/{시각}_{job}_{프롬프트}/view_n.png` + `trial.json`. 파이프라인 job 폴더는 건드리지 않는다. 시험 요청 기록은 `Library/MeshyDebug/trial-requests.json`(창을 다시 열어도 저장 가능).
- trial.json: 종류(regen/edit), 원본 job, 프롬프트, 작업 id, 입력 작업 id, 기준 trial, 보낸 사진, **사용자 판정 칸**(`verdictTouching` 재생성 이미지 닿음/안 닿음, `verdictShape` 꼬리 모양 유지/변형, `verdictSeparated` 떨어짐/안 떨어짐, `verdictNote`).
- 저장할 때 정답표에 정답이 빈 후보 줄(`trial/{폴더}`)을 덧붙인다.
- Tail Check Test: trial 세트를 목록에 넣는다. 크게 보기에서 기준(입력이 된 trial, 없으면 원본 job view_*)을 위에, 이 세트를 아래에 나란히 보여 준다. 판정 버튼이 trial.json에 저장되고 정답표 answer와 맞춰진다 (재생성 닿음/안 닿음 그대로, 고치기 떨어짐 → 안 닿음, 안 떨어짐 → 닿음).

**시험 실행 기록 (12/22 오후, 사용자 실행)** — 결론은 아직 정리하지 않음 (아래 "남은 것")

작업 6개 모두 SUCCEEDED (`Library/MeshyDebug/history.json`, `trial-requests.json`):

| 시각 | 대상 | 내용 | 작업 id | 시험 세트 저장 |
|---|---|---|---|---|
| 14:15 | ed9d | v3f 재생성 | `01a29c2d-6dfb…` | `trials/20261222-141743_…ed9d_v3f-regen` |
| 14:19 | ed9d | 위 작업에 tail-detach | `01a29c30-7074…` | `trials/20261222-141949_…ed9d_tail-detach` |
| 14:22 | 3464 포메 | v3f 재생성 | `01a29c33-2e59…` | `trials/20261222-142330_…3464_v3f-regen` |
| 14:23 | 3464 포메 | 위 작업에 tail-detach | `01a29c34-81f1…` | **저장 안 됨** |
| 14:26 | 3464 포메 | v3h 1회차 | `01a29c36-c142…` | **저장 안 됨** |
| 14:27 | 3464 포메 | v3h 2회차 | `01a29c37-ffad…` | **저장 안 됨** |

- 크레딧: 6회 × 6 = **36** (nano-banana-2 가격표 기준. 실제 consumed_credits는 GET으로 확인 가능).
- 저장 안 된 3개는 로컬에 이미지가 없다. Meshy 결과는 약 3일 뒤(12/25 무렵) 만료되므로 그 전에 저장해야 한다: 디버그 창 '만든 작업 기록' → 선택 → GET(무료) → '시험 세트로 저장'(무료).
- trial.json 판정 칸은 3개 모두 비어 있다 (정답표 후보 줄의 answer도 비어 있음).
- 관찰 (Claude가 이미지를 보고, 사용자 판정 전 참고):
  - ed9d 재생성(v3f): 말린 꼬리가 엉덩이 위에 서 있고 고리 아래로 배경이 보인다. 안 닿음으로 보인다.
  - ed9d tail-detach: 꼬리 모양·크기가 재생성 이미지와 거의 같고, 가시나 부풀림은 보이지 않는다. 안 닿은 꼬리를 거의 그대로 둔 것으로 보인다.
  - 수정 결과의 뷰 순서가 이번에도 앞·뒤·옆(view_3 = 옆)이었다. 12/17 tail-fur-fix와 같다. 3D 입력에는 영향 없음(작업 id만 감).
  - 3464 재생성(v3f): 꼬리 털 뭉치가 등 위에 얹혀 있다. 고리 안쪽에 작은 배경 구멍이 있지만 꼬리 앞쪽 끝이 등 윤곽에 닿아 보인다. 닿음으로 보인다. 앞모습은 비스듬하다.

- 12/22 14:3x: 저장 안 된 3개도 저장함. v3h는 저장 순서가 거꾸로라 폴더 `143213`이 1회차(14:26 작업), `143119`가 2회차(14:27 작업)다.
- Tail Check Test 메모 버그 (12/22 수정): 메모 칸 하나를 모든 세트가 같이 써서, 입력 중에 세트를 넘기면 다른 세트 trial.json에 써졌다. 세트마다 버퍼를 두고 읽어 온 세트에만 저장하게 고쳤다. 정답 버튼도 trial.json 판정에 맞춰 쓰게 했다. 사용자가 메모 6개를 다시 넣었다.

**사용자 판정 (trial.json, 12/22 14:43~14:45, 정답표와 일치)**

| 세트 | 기준 | 판정 | 메모 |
|---|---|---|---|
| ed9d v3f 재생성 | 원본 12/17 | 안 닿음 | |
| ed9d tail-detach | ed9d v3f 재생성 | 모양 유지, 떨어짐 | 앞모습에서 꼬리가 오른쪽 위로 보임 (원래는 가려짐) → 옆으로 틀어졌을 수 있음 |
| 3464 v3f 재생성 | 원본 12/13 | 닿음 | 앞모습 비스듬함 |
| 3464 tail-detach | 3464 v3f 재생성 | 모양 유지, 안 떨어짐 | 옆모습 거의 변화 없음 |
| 3464 v3h 1회차 | 원본 12/13 | 안 닿음 | 정면, 포메다움 유지. 등에 너무 조금 떨어져 있어 모델링 과정에서 붙을 가능성이 있음 |
| 3464 v3h 2회차 | 원본 12/13 | 안 닿음 | 정면, 포메다움 유지 |

**결론 (12/22, 강아지·조건마다 1~2회라 잠정)**
1. **tail-detach는 안전하지만 떼지는 못한다.**
   - 안 닿은 꼬리(ed9d): 모양을 유지하고 떨어진 채로 뒀다. tail-fur-fix처럼 말거나 부풀리지 않았다. 헛경보 뒤에 돌아도 품질을 망치지 않는다는 첫 근거다. 다만 앞모습에서 꼬리가 옆으로 틀어진 듯한 변화가 있었다.
   - 닿은 꼬리(3464 포메): 모양은 유지했지만 옆모습이 거의 그대로라 **떼지 못했다.**
   - 그래서 "v3f + tc-v1 + tail-detach"는 헛경보의 품질 피해는 막지만, 진짜 닿은 꼬리는 고치지 못한다. 진짜 닿음은 3D 단계의 안전장치(꼬리-등 거리 측정, 흔들기 축소)에 맡기게 된다.
2. **v3h는 포메 꼬리를 등에서 뗐다 (2/2), 포메다움도 남았다 (2/2).**
   - 같은 사진의 v3f 재생성은 닿음이었고, 원본 12/13 v3f도 닿음이었다.
   - 다만 1회차는 틈이 아주 작아 3D에서 붙을 수 있다 (12/22 기준: 실처럼 가는 틈은 닿음). 틈의 폭은 아직 안정적이지 않다.
3. **앞모습 각도**: v3f 재생성 포메는 비스듬했고, v3h 2회는 모두 정면이었다.
   - v3h 문구에는 각도에 대한 내용이 없다. 우연일 수 있다 (2회).
   - 3D 입력은 정면이 유리할 것으로 보지만, 확인하지 않았다.
4. 기본값은 바꾸지 않는다 (v3f, tc-v1, 자동 수정 tail-detach).

**다음 시험 제안 (크레딧은 사용자가 정함)**
- **v3h가 다른 꼬리 견종을 망가뜨리지 않는지** (각 2회, 1회 6크레딧)
  - 송이 e8cf (비숑, 말린 꼬리, 사진 3장): 말림 유지, 털 추가·가시 없음, 배경 띠. 12크레딧
  - 닥스훈트 8a10 (곧은 꼬리, 사진 1장): 꼬리가 곧게 남는지, 들리거나 말리거나 길어지지 않는지 (v3e·v3g의 실패 모양). 12크레딧
  - 선택: 실기기 ed9d (원래 계획) 12크레딧, 러처 ee42 12크레딧
  - 판정 칸은 지금과 같고, 메모에 틈 폭(분명한 띠 / 실 같은 틈)과 앞모습 각도를 적는다.
- **선택: v3h 포메 1회차를 3D로** (multi-image-to-3d 30크레딧): 작은 틈이 3D에서 붙는지 직접 본다. 리깅까지 보려면 remesh·rig-check·rig를 더해 41크레딧.
- 결과가 좋으면 v3h를 기본값 후보로 올리고, 그때 자동 꼬리 수정(tail-detach)을 계속 둘지 다시 정한다.

**v3h 추가 시험 (12/22 14:53~14:56, 송이·닥스훈트 각 2회, 사용자 판정)**

| 세트 (작업 시각) | 판정 | 메모 |
|---|---|---|
| 송이 e8cf v3h 1회차 (14:53, `…145431…`) | 안 닿음 | 틈 분명한 띠, 말림 유지, 꼬리 털이 곱슬 대신 가는 털로 바뀜, 정면 |
| 송이 e8cf v3h 2회차 (14:54, `…145522…`) | 안 닿음 | 틈 분명한 띠, 꼬리 털 끝이 뾰족한 불꽃 모양(가시 경향), 질감 변화, 정면 |
| 닥스훈트 8a10 v3h 1회차 (14:55, `…145607…`) | 안 닿음 | 꼬리가 낫처럼 높이 들림(견종과 안 맞음), 2번 뷰가 3/4 비스듬, 뒷모습 없음 |
| 닥스훈트 8a10 v3h 2회차 (14:56, `…145633…`) | 안 닿음 | 정상, 꼬리 자연스럽게 아래로, 앞·옆·뒤 정상 |

두 강아지 모두 원래 v3f(e8cf, 8a10)에서 이미 안 닿음이었다. 이번 시험은 "v3h가 망가뜨리지 않는지"를 본 것이다.

**오늘 시험 10세트 결론 (12/22)**

| 강아지 | v3f | tail-detach | v3h |
|---|---|---|---|
| 실기기 ed9d | 재생성 안 닿음 | 안 닿은 꼬리를 그대로 둠 (모양 유지, 앞모습에서 조금 틀어짐) | (안 함) |
| 포메 3464 | 재생성 닿음 (앞모습 비스듬) | 닿은 꼬리를 못 뗌 (옆모습 거의 그대로) | 2/2 분리, 포메다움 유지, 정면. 1회차는 틈이 아주 작음 |
| 송이 e8cf | (원래 안 닿음) | (안 함) | 2/2 분리. 꼬리 질감이 바뀜 (곱슬 → 가는 털), 2회차는 털끝이 불꽃 모양 (가시 경향) |
| 닥스훈트 8a10 | (원래 안 닿음) | (안 함) | 1/2 꼬리가 낫처럼 높이 들림 + 뷰 이상 (3/4 뷰, 뒷모습 없음). 1/2 정상 |

1. **tail-detach**: 헛경보 뒤에 돌아도 꼬리를 망치지 않았다 (ed9d). 하지만 진짜 닿은 꼬리는 떼지 못했다 (3464). "안전하지만 효과 없음"이다.
2. **v3h**: 포메처럼 등에 얹히는 말린 꼬리에는 효과가 있었다 (2/2 분리, 닮음 유지). 하지만 원래 안 닿던 견종은 망가뜨렸다.
   - 송이: 질감 변화, 가시 경향. 12/17 tail-fur-fix의 가시 꼬리와 같은 방향의 위험이다.
   - 닥스훈트: 꼬리 들림 1/2. v3e·v3g의 실패와 같다. 거기에 뷰 구성 이상까지 있었다.
3. **앞모습 각도**: v3h는 포메·송이 4회 모두 정면이었다. 닥스 1회차는 2번 뷰가 3/4이었다. v3f 재생성 포메는 비스듬했다. 각도 지시가 없는 문구라 원인은 모른다.
4. **결정 (사용자)**: **v3h를 전체 기본값으로 바꾸지 않는다.** 기본값은 v3f, tc-v1, 자동 수정 tail-detach 그대로다.

**다음 후보 (기록만, 구현 안 함)**: "v3f로 생성 → tc-v1이 닿음이면 tail-detach 대신 v3h로 재생성"
- 이유: tail-detach는 닿은 꼬리를 떼지 못했고, v3h는 닿는 꼬리(포메)에만 효과가 있었다. 원래 안 닿는 견종은 v3f에서 끝나니 v3h의 부작용(송이 질감, 닥스 들림)을 피할 수 있다.
- 비용: 지금 자동 수정과 같은 6크레딧 (이미지 1회). 1마리 최대 53 그대로.
- 구현 전에 볼 것:
  - tc-v1 헛경보(3회 평균 4.67/10)로 v3h 재생성이 나가면, 안 닿던 송이·닥스형 꼬리가 v3h 부작용을 받는다. 헛경보 비율과 v3h 부작용을 함께 봐야 한다.
  - v3h 재생성은 새 그림이라 얼굴·몸까지 바뀐다. 수정 모드처럼 꼬리만 바뀌지 않는다.
  - v3h 결과도 다시 판단할지 (2차 판단), 닿으면 어느 쪽 이미지로 진행할지.
  - 포메형 사례는 아직 3464 하나뿐이다 (2회). 다른 말린 꼬리 견종 사진이 필요하다 (예: 시바).

**오늘 크레딧 (12/22)**
- Meshy: image-to-image 10회 × 6 = **60크레딧** (history.json 기준, 모두 SUCCEEDED. 가격표 기준이고 실제 차감액은 GET으로 확인 가능)
  - ed9d v3f 재생성 + tail-detach 12, 포메 v3f 재생성 + tail-detach 12, 포메 v3h 2회 12, 송이 v3h 2회 12, 닥스 v3h 2회 12
- Anthropic (꼬리 판단 시험, 별도 과금): 1회씩 $0.0112 + 3회씩 $0.0546 = 약 **$0.066**

### 꼬리 뼈 조사·meshy-7 확인 (12/22, 무료)

**꼬리 뼈** (로컬 Meshy 리깅 결과 11개, GLB 스킨에서 tail로 시작하는 뼈)

| job | 강아지 | 프롬프트 | 꼬리 모양 | 뼈 |
|---|---|---|---|---|
| 12/7 A r2_v1 | 송이 | 기록 없음 | 말림, 등에 붙음 | 2 |
| 12/7 A r2 | 송이 | 기록 없음 | 말림, 끝이 등 가까이 | 3 |
| b402 | 송이 | v2~v3b | 말림, 끝이 등에 닿음 | 3 |
| 464c | 송이 | v3c | 곧음, 짧게 위로 | 4 |
| e8cf | 송이 | v3f | 위로 서고 끝 말림 | 4 |
| 352a | 송이 | v3e | 크게 말린 깃털 꼬리 | 5 |
| ed9d | 실기기 | v3f + tail-fur-fix | 크게 말린 깃털 꼬리 | 5 |
| 12/7 B r2 | 닥스훈트 | 기록 없음 | 곧음, 위로 | 6 |
| 12/7 C r2 | 러처 | 기록 없음 | 길고 끝만 갈고리 | 6 |
| ee42 | 러처 | v3f | 길고 아래로 | 6 |
| 8a10 | 닥스훈트 | v3f | 곧음, 아래로 | 8 |
| 425d 시험 (12/22 밤) | 포메 | v3i2 | 곧음, 등 높이로 뒤로 | 3 (tail2 > tail3 > tail_03) |

- 길고 곧은 꼬리 6~8개, 말린 꼬리 2~5개. 등에 붙은 꼬리가 가장 적음(2~3). 모양보다 몸에서 뻗은 길이를 따르는 것으로 보이고, 같은 조건에서도 2/3으로 흔들림.
- 이름이 일정하지 않음 (352a: tail_01 > tail1 > tail3 > …). 이름 대신 "tail로 시작하는 뼈를 계층 순서로"(DogBoneMap)를 계속 씀.

**meshy-7** (Meshy 문서 12/22 확인: docs.meshy.ai multi-image-to-3d v1·v2, deprecations, changelog)
- 우리 요청: `ai_model: "latest"`, `texture_model: "meshy-7"` (MeshyModels.cs MultiImageTo3DRequest, run.js 같음).
- 12/31에 끝나는 것은 **3D 생성 모델(ai_model) meshy-7**. 문서: "as a texture model it stays available". texture_model meshy-7은 계속 쓸 수 있음.
- `latest`는 지금 meshy-7.5를 가리킴 (12/4 changelog). meshy-7이 아니므로 종료 영향 없음. 다만 "7.5 GLB가 7.1보다 2~3배 큼", "latest는 새 모델이 나오면 결과가 바뀜"이라고 적혀 있음 (권고, 의무 아님).
- 결론: 문서가 바꾸라고 하지 않으므로 코드는 그대로 둠. 참고: v1 API는 2027-03-15 종료 (우리는 v2 multi-image-to-3d).

### 두 단계 꼬리 처리 구현 (12/22, 사용자 결정, 유료 호출 없음)

**사용자 결정**
- tc-v1 닿음 → 같은 이미지로 tc-v3 한 번 더.
  - 둘 다 닿음 → v3h로 이미지 재생성 (`tailFixPrompt` "v3h-regen")
  - tc-v3 안 닿음 → tail-detach (지금처럼)
- tc-v1 안 닿음 → 수정 없이 진행.
- 재생성·수정 뒤 재판단은 tc-v1 1회 (기록용, 결과와 상관없이 그 이미지로 진행. 그래도 닿으면 v3h 이미지로 진행).
- 이유: tc-v1은 놓침 0이지만 헛경보 평균 4.67, tc-v3는 헛경보 0. 둘 다 닿음일 때만 v3h로 가야 송이·닥스가 v3h 부작용을 받지 않음.
- 자동 처리 기본값이 바뀜 (tail-detach만 → 두 단계). 이미지 프롬프트 v3f, 1차 판단 tc-v1은 그대로.

**구현**
- `MeshyDefaults.AutoTailFixMode` = `two-step`. `detach-only`로 바꾸면 예전 방식 (확인 판단·v3h 없이 tail-detach만).
- `PipelineOptions.TailConfirmChecker`: 실제 모드 tc-v3 (`TailCheckers.ConfirmFor`), 가짜는 같은 프리셋의 확인 답. null이면 tail-detach.
- 경로는 `tail-fix` 단계 하나를 그대로 씀 (세트당 1회 상한, 이어하기, 수정본 미리보기 fix_, 3D 입력 = tail-fix 작업).
  - v3h-regen: job 사진 + R2 프롬프트 v3h, input_task_id 없음.
  - tail-detach: input_task_id = 리깅용 이미지 작업.
- job.json
  - `tailChecks`: 확인 판단은 `purpose: "confirm"`으로 함께 남음 (1차·확인·재판단 3개).
  - `tailFixRoute`: none / tail-detach / v3h-regen (예전 job은 tail-fur-fix). 판단으로 정한 경로이고, 실제로 그 이미지로 갔는지는 `tailFixUsed`.
- 이어하기: 정한 경로를 job.json에서 읽고 1차·확인 판단을 다시 하지 않음. 이미 수정 작업이 있는 예전 job은 확인 판단 없이 그 작업을 재사용.
- 사진 파일이 없으면 v3h 요청을 보내지 않고 원래 이미지로 진행 (FallBackToOriginal).
- 비용 확인 숫자는 그대로 최대 53 (47 + 6). 단계 이름만 "꼬리가 닿으면 자동으로 고치거나 다시 만들기(닿았을 때만)".
- Anthropic 판단은 이미지 세트당 최대 3회 (1차, 확인, 재판단), 1회 약 $0.0005.
- 가짜 점검
  - `ImageToImageRequest.IsTailFix`(보내지 않는 표시)로 가짜 서버가 재생성을 꼬리 처리로 셈.
  - 23을 v3h 경로로 바꿈. 32~35 추가: 확인 안 닿음 → tail-detach / 재생성본도 닿음 → 재생성본으로 진행 / 사진 없음 → 원래 이미지 / 예전 tail-detach job 재사용.
  - 이어하기 R3은 v3h 재생성 폴링 중 종료로 바뀜.
  - 24~30은 확인 판단기 없이(= tail-detach 경로) 그대로.

**남은 것**
- 사용자: 컴파일, 가짜 점검 (MeshyPipelineFakeCheck 35개, DogCreationResumeFakeCheck R1~R12).
- 실제 확인은 사용자가 정할 때: 포메 3464 사진으로 새 job (최대 53크레딧 + Anthropic 3회).

### 포메 실기 d51e와 확인 판단기 tc-v3 → tc-v4 (12/22)

**실기 결과 (job 20261222-062453-d51e, 사용자 실행, 확인 대기로 둠, '괜찮아요' 안 누름, 지우지 않음)**
- 사진 1장, 어깨 50cm, 프롬프트 v3f, 이미지 세트 1. Meshy image-to-image 6 + tail-fix 6 = 12크레딧 (job.json consumedCredits).
- 1차 tc-v1: **닿음**. "옆 이미지에서 꼬리 털 뭉치가 등 중간쯤에 닿아 있음"
- 확인 tc-v3: **안 닿음**. "옆 이미지에서 말린 꼬리가 등 위에 떠 있고 뿌리 밖으로는 꼬리와 등 윤곽 사이에 배경이 보임"
  - tc-v3 문구의 reason 예문을 그대로 베낀 문장.
- 그래서 경로 tail-detach (tailFixRoute, tailFixPrompt 모두 tail-detach).
- 2차 tc-v1: **닿음**. "옆 이미지에서 꼬리 털이 등과 엉덩이 쪽에 겹쳐 닿아 있음"
  - 사용자 확인: 꼬리가 그대로 붙어 있음. 12/22 시험(3464)과 같은 결과로, tail-detach는 닿은 포메 꼬리를 떼지 못함.

**tc-v4로 바꾼 이유**
- tc-v3는 말린 꼬리를 "떠 있다"고 보는 경향이 있다.
  - 14세트 3회 시험의 놓침 b402·f865가 모두 말린 꼬리였고, 예문을 베낀 이유였다.
  - d51e도 같은 방식으로 놓쳤다.
- 확인 판단의 일은 포메형(등에 얹힌 말린 꼬리)을 v3h로 보내는 것이라, 이 경향은 정확히 거르면 안 되는 쪽이다.
- tc-v4는 tc-v3에서 "떠 있는 말린 꼬리는 안 닿음"과 예문을 뺐다. 고리 안 배경은 틈이 아니고, 꼬리 끝·늘어진 털이 얹히면 닿음이며, 관찰을 먼저 적는다.
  - 14세트 3회: 놓침 평균 0.67(최악 1), 헛경보 평균 2.67(최악 4).
  - tc-v3: 놓침 1.67/2, 헛경보 0.
- 판단: tc-v4는 헛경보가 tc-v3보다 많다. 그만큼 송이·닥스형이 v3h로 갈 수 있다. 다만 1차 tc-v1과 **둘 다** 닿음일 때만 v3h로 가므로, 확인 단계에서는 포메형을 놓치지 않는 쪽을 우선한다.
  - 12/22 사용자 메모 "tc-v4는 등 쪽으로 말린 꼬리를 거의 다 닿음으로 봄"도 이 자리에서는 원하는 성질이다.

**바꾼 것**
- `TailCheckers.ConfirmPromptVersion = "tc-v4"` (상수 하나로 바꿈).
- 흐름, 1차·재판단(tc-v1), 비용 53은 그대로.
- 가짜 점검: 확인 판단기 버전을 보는 곳은 없었다 (가짜 판단기는 버전과 무관). 점검 23에 "ConfirmPromptVersion이 ClaudeTailContactChecker.PromptVersions에 있음" 한 줄 추가 (호출 없음).
- 확인 판단 비용: tc-v4는 관찰 칸이 있어 출력이 길다. 14세트 3회 $0.0202 → 1회 약 $0.0005로 비슷.
- d51e는 이미 확인 판단(tc-v3)과 경로가 job.json에 있어, 이어하기를 해도 다시 판단하지 않는다 (tail-detach 결과 그대로).

**남은 것**
- 사용자: 컴파일, 가짜 점검 35개.
- tc-v4 확인 판단 실기 (포메 새 job, 최대 53크레딧)는 사용자가 정할 때.
- Meshy 크레딧 없이 미리 보는 방법: Tail Check Test 창에서 tc-v4로 d51e 세트(원래 이미지)를 판단 (Anthropic 1회 약 $0.0005, 사용자가 정할 때).

### 꼬리 2번째 재생성·확인 막기 (12/22 저녁, 사용자 결정, 유료 호출 없음)

**결정**: 꼬리가 몸에 붙은 채로는 절대 3D로 넘어가지 않게 한다.

**포메 실기 425d (job 20261222-063643-425d, 사용자 실행, 확인 대기로 둠, '괜찮아요' 안 누름, 지우지 않음)**
- 사진 1장, 프롬프트 v3f, 실제 모드.
- 1차 tc-v1: **닿음**. "옆 이미지에서 꼬리 털 뭉치가 엉덩이 위쪽에 겹쳐 배경 틈 없이 닿아 있음"
- 확인 tc-v4: **닿음**. "측면 사진에서 꼬리 끝과 늘어진 털이 엉덩이 윤곽 가까이 닿아 있거나 맞닿은 것으로 보여…"
  - tc-v4로 바꾼 뒤 d51e와 달리 포메형을 제대로 v3h로 보냈다.
- 경로 v3h-regen → 2차 tc-v1: **닿음**. "옆 이미지에서 꼬리 털 끝이 엉덩이에 닿아 배경이 보이지 않음"
- 사용자 관찰: 425d와 v3h 시험 1회차처럼 닿은 경우는 꼬리 끝과 늘어진 털이 엉덩이 쪽으로 내려온 것이었다.

**이미지 프롬프트 v3h2 추가 (v3h는 그대로, 시험 전)**
- v3h 문장 유지. 말림·털 길이·털 양·질감은 사진 그대로, 털을 더하거나 가시·부풀림을 만들지 않는다.
- 더한 뜻:
  - 꼬리 끝과 모든 털 뭉치는 위나 뒤를 향하고, 엉덩이·뒷다리 쪽으로 처지거나 내려오지 않는다.
  - 옆모습에서 꼬리 전체(끝과 털 포함)와 등·엉덩이·뒷다리 윤곽 사이에 넓은 흰 배경 띠가 보인다.
- 원문은 `MeshyDefaults.R2PromptV3h2`, 디버그 창 프롬프트 목록에 있다.

**새 규칙 (구현)**

| 단계 | 판단 | 다음 |
|---|---|---|
| 원래 이미지 | tc-v1 닿음 + 확인(tc-v4) 닿음 | 1번째 처리 = v3h 재생성 (`TailRegenPromptVersion`) |
| 원래 이미지 | tc-v1 닿음 + 확인 안 닿음 | 1번째 처리 = tail-detach |
| 1번째 처리본 | tc-v1 + 확인 **둘 다** 닿음 | 2번째 처리 = v3h2 재생성 (`TailRegen2PromptVersion`) |
| 1번째 처리본 | 하나라도 안 닿음(판단 실패 포함) | 그 이미지로 진행 (지금과 같음) |
| 2번째 재생성본 | tc-v1 + 확인 둘 다 닿음 | **'괜찮아요' 막힘** (tailBlocked) |
| 2번째 재생성본 | 하나라도 안 닿음 | 2번째 재생성본으로 진행 |

- 꼬리 처리(Meshy image-to-image)는 이미지 세트당 최대 2번: 단계 `tail-fix` 1번 + `tail-fix-2` 1번. POST 직전에 단계별 횟수와 합계를 모두 본다.
- 막힘이면 확인 화면에 "꼬리가 몸에 붙어 있어요. 다시 만들기를 눌러 주세요"가 뜨고 '괜찮아요'가 꺼진다. 다시 만들기·사진 바꾸기만 된다.
  - `DogCreationPipeline.ConfirmAsync`도 거절하고, 확인 표시가 있는 job을 이어해도 3D로 가지 않는다.
  - 다시 만들기(새 이미지 세트)를 하면 풀린다.
- 아래 경우도 막는다 (붙은 채로 3D에 가지 않게):
  - 원래 이미지에서 둘 다 닿았는데 1번째 재생성을 못 했을 때 (실패, 사진 없음, 확인 창 취소).
  - 1번째 처리본에서 둘 다 닿았는데 2번째 재생성을 못 했을 때.
  - 예외: tail-detach 경로(확인 판단이 안 닿음)가 실패하면 지금처럼 원래 이미지로 진행한다.
- 재생성 프롬프트는 상수다: 1번째 `TailRegenPromptVersion = "v3h"`, 2번째 `TailRegen2PromptVersion = "v3h2"`. v3h2 시험 결과를 보고 바꾼다.
- 비용 확인
  - 시작 최대 59 = 47 + 꼬리 처리 최대 2번 × 6. 다시 만들기·이미지 이어하기는 18 = 6 + 12. 문구는 "최대 2번".
  - 확인 판단기가 없는 예전 방식(detach-only)은 53 그대로.
- 꼬리 판단(Anthropic)은 세트당 최대 6회 = 이미지 3개 × (tc-v1 + 확인).
- job.json에 새로 남기는 것
  - `tailFix2Attempts`, `tailFix2Used`, `tailFix2Prompt` (v3h2-regen), `tailBlocked`, `tailBlockedReason`.
  - 판단 기록 `tailChecks`: round 1(원래)·2(1번째 처리본)·3(2번째 재생성본), 확인 판단은 purpose "confirm".
  - 미리보기는 `preview/fix2_view_n`.
- 이미 3D로 넘어간 job에 주 판단만 있으면 확인 판단을 새로 하지 않는다. 확인 대기 job(425d, d51e 같은)은 다음 이어하기·'괜찮아요' 때 재판단 확인을 새로 한다.
  - 이때 Anthropic 1회가 든다.
  - 둘 다 닿음이면 v3h2 재생성 6크레딧을 확인 창으로 따로 묻는다.

**425d로 v3h2 시험 준비 (요청 안 보냄)**
- 디버그 창 파이프라인(실제) 탭에서 job 425d를 불러온다.
- "… v3h2로 (요청 안 보냄)" 버튼을 누르면 단계별 탭에 job 사진(input/photo_1.jpg)과 프롬프트 v3h2가 채워진다.
  - 창에서 v3f/v3h로도 바꿀 수 있다.
- 'image-to-image 생성'을 누르면 확인 창이 뜬다 (6크레딧, 사용자가 정할 때).
- 결과는 trial로 저장되고 Tail Check Test 창에서 판단·정답을 적는다.

**가짜 점검 (사용자가 돌림)**
- 파이프라인 38개
  - 고친 것: 23 (재판단 확인 판단 기록 2개), 31 (59/53/58/18), 32, 33 (둘 다 닿음 → v3h2 → 떨어짐, 과금 59), 34 (막힘), 35.
  - 새로 넣은 것:
    - 36: 2번 뒤에도 닿음 → 막힘, 진행 거절, 이어하기도 막힘, 다시 만들기로 풀림
    - 37: 재판단 하나라도 안 닿음 → 진행
    - 38: 2번째 재생성 중 취소 → 이어서
- 재시작 이어하기 14개
  - 고친 것: R3 (재판단 2회), R11 (18).
  - 새로 넣은 것: R13 (2번째 재생성 중 종료 → 이어서), R14 (확인 화면 막힘, 재시작해도 막힘, 사진 바꾸기).
- 가짜 판단기 프리셋 (디버그 창·생성 화면 개발 버튼):
  - 0 안 닿음
  - 1 v3h 후 떨어짐
  - 2 tail-detach 후 떨어짐
  - 3 v3h 후에도 둘 다 닿음 → v3h2 후 떨어짐
  - 4 v3h2 후에도 둘 다 닿음 → 막힘
  - 5 v3h 후 tc-v1만 닿음 → 진행
  - 6 판단 오류

**가짜 점검 1차 결과 (12/22 저녁, 사용자 실행, Logs/Editor.log)**
- 파이프라인 38개 중 37개 통과, 37 실패: `InvalidOperationException: 전처리한 사진(input/)이 없음. 새로 시작하세요`
  - 원인 (점검 코드): 37 뒤쪽 시험(확인 판단 실패)이 `NewFake()`를 먼저 불렀다. `NewFake()`는 job 폴더(BaseDir)와 가짜 서버 상태를 비운다. 그래서 첫 job(b391)의 input 사진과 작업이 지워진 뒤 그 job으로 '진행'을 불렀고, `RunCore` 시작의 사진 검사에 걸렸다.
  - 고침: 뒤쪽 시험을 첫 job의 진행·완료 확인 뒤로 옮김.
- 이어하기 14개 중 12개 통과. R5(리메시), R13(2번째 재생성) 실패: "이어서 폴링"이어야 할 작업이 "재사용"으로 나옴.
  - 원인 (점검 코드): 가짜 서버는 실제 시간으로 단계당 1.5초면 끝낸다. 이어하기가 그 단계에 닿기 전에 작업이 끝나면 재사용이 된다.
    - R13은 앞 단계 재사용·그림 받기를 거쳐 거의 매번 늦다.
    - R5는 이전 4번은 통과해서, 시간에 따라 갈리는 실패다.
    - POST·판단 수는 맞아 중복 과금은 없었다.
  - 고침: `FakeMeshyClient.HoldTask(id, ms)`(점검 전용)를 추가했다. 종료 흉내 직후 끊긴 작업이 지금부터 6초 뒤에 끝나게 늘린다. R1·R3·R5·R13에 넣었다. 늘리지 못했으면(이미 끝남) 그 줄이 실패로 남는다.
- 사진이 없을 때 규칙 확인: 지금 코드가 "꼬리가 붙은 채로는 3D로 안 넘어감"을 지키고 있어 파이프라인은 그대로 둔다.
  - 실행·이어하기·진행 때 사진이 없으면 Meshy 요청 전에 '실패'("새로 시작하세요")로 멈춘다.
  - 진행 중 사진이 없어져 재생성을 못 하면 '괜찮아요'를 막는다 (점검 34).
  - 꼬리가 안 닿은 job도 사진이 없으면 3D를 하지 않는다. 필요 이상으로 엄격하지만 안전한 쪽이라 그대로 둔다.

**남은 것**
- 사용자: 컴파일, 가짜 점검 다시 (37, R1·R3·R5·R13 확인).
- v3h2 시험 (425d 사진, 6크레딧/회)은 사용자가 정할 때. 결과를 보고 `TailRegenPromptVersion`(1번째)을 v3h2로 바꿀지 정한다.

### v3h2 결과와 방향 전환: 곧은 꼬리 v3i (12/22 밤)

- v3h2 시험 (425d 포메 사진, 3회, 사용자 실행·판정): **3/3 닿음**. 꼬리 끝이 등·엉덩이로 돌아와 닿았다.
- 결론 (사용자): 말림을 유지하는 방식으로는 포메형을 못 뗀다.
- 새 방향 (시험): 이미지는 꼬리를 곧게 → 앱에서 뼈로 말기.
- 이미지 프롬프트 v3i를 추가했다 (원문·위험은 Docs/prompt-history.md). v3f·v3h·v3h2는 그대로.
  - 모든 뷰에서 꼬리를 뿌리부터 뒤로 곧게 뻗는다. 등 높이 또는 살짝 위, 모든 뷰에서 같은 방향, 말지 않는다.
  - 털 질감·길이·양·색과 꼬리 길이는 사진 그대로. 펴면서 길어지거나 가늘어지거나 부풀지 않게 한다.
  - 옆모습에서 꼬리 전체와 등·엉덩이 사이에 넓은 배경 띠.
  - v3f의 옷 문장·비율 문장은 그대로.
- 디버그 창: job 425d를 불러와 곧은 꼬리 버튼을 누르면 단계별 탭에 425d 사진과 프롬프트가 채워진다. 이 버튼은 처음 v3i였고, 지금은 v3i2다 (v3i는 프롬프트 목록에서 고를 수 있음). 'image-to-image 생성'(6크레딧)은 사용자가 누를 때만.
- 바꾸지 않은 것: 파이프라인 기본값 v3f, 자동 재생성 상수 `TailRegenPromptVersion` v3h·`TailRegen2PromptVersion` v3h2.
- v3i 결과 (425d, 사용자 판정): 옆·뒤는 꼬리가 확실히 떨어지고 포메 털 질감도 유지됐다. 앞모습 2장은 모두 꼬리가 몸 옆으로 삐져나왔다 (3D에서 꼬리가 휘거나 갈라질 위험).
- v3i2 추가 (v3i는 그대로): 앞모습은 카메라 정면, 꼬리는 몸 뒤에 가려 보이지 않음(끝만 등 위로 보일 수 있음), 몸 옆으로 그리지 않음.
  - 디버그 창 job 425d → "… v3i2로 (요청 안 보냄)".
  - 이 버튼은 rig 높이(height_meters)도 job 값(425d 0.5)으로 채운다.
- v3i2 이미지로 단계별 탭에서 3D까지 시험하는 순서 (모두 확인 창을 거침):
  1. image-to-image (v3i2) 6크레딧
  2. multi-image-to-3d 30크레딧
  3. remesh 5크레딧
  4. rigging check 1크레딧
  5. rigging 5크레딧
  - 합계 47크레딧. 앞 결과 작업의 "다음 단계 입력에 넣기"로 다음 칸을 채운다.
### v3i2 포메 3D 시험과 리깅 확인 불가 (12/22 밤)

**결과 (사용자 실행, 단계별 탭, 425d 사진 1장, height 0.5)**
- 작업: image-to-image `01a29cd0-dcb2-7501-8a55-34fa446b0c51` (6) → multi-image-to-3d `01a29cd2-6eb4-7677-92f9-18527cb74b26` (30) → remesh `01a29cd3-a41c-7310-94ec-7a035ba1ef70` (5) → rigging check `01a29cd5-2a0e-7005-90a4-a13a94e304e5` (1). 42크레딧. 리깅(5)은 돌리지 않음.
- v3i2 판정:
  - 앞모습 해결.
  - 꼬리가 3D까지 몸에서 분리됨 (사용자가 Blender로 remesh model.glb 확인).
  - 꼬리 털이 매끈해짐 (사진의 포메 털 질감보다 덜 풍성).
  - **리깅 확인 불가**: riggable=False, reasons=[limbs_not_separated].
- 사용자 관찰 (Blender): 네 다리는 겉으로 따로 서 있다. 다만 포메라 가슴·허벅지 털이 다리 위쪽을 덮어 몸통 아래로 나온 다리가 아주 짧다.

**포메는 원래 리깅이 됐나**: 확인한 적이 없다. 포메 job 3464(12/13)는 이미지까지만 만들고 확인 대기에 멈췄다. 3D·리메시·리깅 확인 단계가 비어 있고, history에도 이미지 작업 1개뿐이다. 이번 v3i2가 포메의 첫 리깅 확인이다.

**지금까지 리깅 확인 결과** (job.json, run.js log.json, 디버그 창 history.json)

| job | 강아지 | 이미지 프롬프트 | riggable | reasons |
|---|---|---|---|---|
| 12/7 run.js A r1 | 송이 | 없음 (full.jpg 1장 → image-to-3d) | **False** | limbs_not_separated |
| 12/7 run.js A r2 (2회) | 송이 | 처음 기본 문구 (공통 4줄만) | True | - |
| 12/7 run.js A r3 (2회) | 송이 | 없음 (사진 전부 → multi-image-to-3d) | True | - |
| 12/7 run.js B r2 | 닥스훈트 | 처음 기본 문구 | True | - |
| 12/7 run.js C r2 | 러처 | 처음 기본 문구 | True | - |
| b402 | 송이 | v2 (필드 없음) | True | - |
| 464c | 송이 | v3c | True | - |
| 352a | 송이 | v3e | True | - |
| 8a10 | 닥스훈트 | v3f | True | - |
| e8cf | 송이 | v3f | True | - |
| ee42 | 러처 | v3f | True | - |
| ed9d | 실기기 | v3f (+ tail-fur-fix) | True | - |
| 425d 시험 | 포메 | v3i2 | **False** | limbs_not_separated |

- 디버그 창 단계별 탭의 리깅 확인 2건(12/08 `01a25382…`, 12/09 `01a259b1…`)은 결과가 로컬에 없다 (GET은 무료지만 이번에는 하지 않음).

**Meshy 문서 (12/22 확인, docs.meshy.ai/en/api/rigging-check, /rigging, /pricing)**
- 리깅 확인은 작업의 **미리보기 이미지**를 보고 판단한다. GLB 모양을 분석하지 않는다.
- limbs_not_separated: "The arms or legs touch the body or each other." 조건은 "팔다리가 몸과 서로에게서 떨어져 있음". 해결책으로 T-pose/A-pose를 든다. 틈 크기 같은 기준 수치는 문서에 없다.
- 다른 코드: not_a_character, unsupported_body_type, multiple_subjects, has_base, not_standing(네 발로 서지 않음), facing_away, too_many_faces.
- 확인이 False여도 리깅은 보낼 수 있다. 문서: 확인 결과는 "doesn't change what Rigging does". 확인 결과로 거절한다는 내용은 없다.
  - 네 발 리깅을 못 하면 작업이 FAILED가 되고, FAILED 작업은 크레딧을 돌려준다 (consumed_credits 0).
  - 성공하면 5크레딧. 뼈가 엉뚱하게 잡혀도 성공이면 5크레딧이 나간다.
- 비용: 리깅 확인 1, 리깅 5.

**remesh model.glb 다리 단면 (무료, node 스크립트, 높이별 수평 단면의 연결 덩어리 수)**
- v3i2 포메 (remesh, 높이 1.5 단위로 정규화됨)
  - 높이 2~18%: 4덩어리 (다리 4개 따로).
  - 20~23%: 5덩어리 (다리 4개 + 앞다리 사이로 늘어진 가슴 털).
  - 26%: 3덩어리 (앞다리 두 개가 가슴과 합쳐짐, 뒷다리는 아직 따로).
  - 30%: 거의 하나. 35% 이상: 몸통 하나.
- 리깅이 통과한 job 비교 (리깅 결과 model.glb 기본 자세, 높이 0.5m)
  - 다리 4개가 따로 있는 높이: 송이 e8cf·352a·실기기 ed9d 26%까지, 러처 ee42 30%까지.
  - 닥스훈트 8a10은 18%까지 (20%부터 귀 등 덩어리가 섞임).
- 해석:
  - 3D 모양으로는 포메 다리가 메시에서 떨어져 있다. 몸통 아래로 따로 나온 길이는 높이의 약 23%로, 송이(26%)보다 조금 짧고 닥스훈트(18%)보다 길다.
  - 문서대로 확인은 미리보기 이미지를 보므로, 가슴·허벅지 털이 다리 위쪽을 덮어 그림에서 다리가 몸에 붙어 보인 것이 원인으로 보인다 (추정).
- 스크립트: `glb_slice.js` (스크래치 폴더, 저장소 밖).

**이미지 프롬프트 제안 (아직 만들지 않음)**
- 다리:
  - 네 다리가 가슴·배 아래로 팔꿈치·무릎부터 발까지 다 보이게 한다.
  - 옆모습에서 앞다리와 뒷다리 사이, 앞모습에서 두 앞다리 사이, 뒷모습에서 두 뒷다리 사이에 흰 배경이 보이게 한다.
- 털: 털 양은 사진 그대로 둔다. 다만 가슴·허벅지 털은 자연스럽게 내려오되 팔꿈치·무릎 아래 다리를 덮지 않게 한다. 털을 깎거나 줄이지 않는다.
- 자세: 다리를 곧게 세우고 약간 넓게 벌려 선다 (네 발 동물의 A-pose에 해당).
  - 문서의 "limbs clear of the body"에 맞춘 것이다.
  - 몸 비율 문장(다리를 길게 만들지 않음)과 부딪힐 수 있다. "다리 길이는 그대로, 보이는 부분만 늘림"으로 써야 한다.
- 위험:
  - 다리가 실제보다 길어지거나 털이 줄어 포메답지 않게 될 수 있다.
  - 리깅 확인은 이미지를 보므로, 다리 사이 배경이 실제로 보이는지가 핵심이다.

**꼬리 메모 (다음 곧은 꼬리 버전 v3i3, 아직 만들지 않음)**
- "사진에서 꼬리가 풍성하면 같은 정도로 풍성하게, 털이 짧거나 가늘면 그대로" 조건을 넣는다.
- v3i2에서 포메 꼬리 털이 매끈해진 것에 대한 대응이다.

**리깅 (사용자 실행, 확인 False인 채로 보냄)**
- rigging `01a29cdf-40c3-739c-8b19-585072365899` (입력 remesh `01a29cd3…`, height 0.5): **SUCCEEDED**, 5크레딧.
- 사용자가 rigged.glb·walking.glb를 받아 Blender로 확인했다.
  - 걷는 모습 정상, 꼬리는 몸과 떨어져 따로 움직이고, 다리도 정상.
  - 꼬리 뼈를 굽혀 말아 봤다. 질감만 유지되면 괜찮아 보였다.
- 이 시험 전체: 6 + 30 + 5 + 1 + 5 = **47크레딧**.

**꼬리 뼈 (walking.glb 스킨 기본 자세, 무료 node 스크립트)**
- rigged.glb는 프로젝트 안에서 찾지 못해, 같은 리깅 작업의 walking.glb(`Temp/MeshyDebug/01a29cdf…/walking.glb`)로 봤다. 같은 작업이라 뼈대가 같다.
- 전체 뼈 27개. 꼬리 뼈는 3개: `tail2 > tail3 > tail_03`.
  - 부모는 `root`다. 8a10은 52개에 `hips`였다. 뼈대 구성이 다르다.
  - **주의 (앱 코드)**: `DogBoneMap.FindTailChain`은 hips가 있으면 hips 아래만 찾는다.
    - 이 뼈대에서는 꼬리가 hips 형제(root 아래)라 꼬리 0개로 잡힐 것으로 보인다. 코드를 읽고 한 추정이고, 앱에서 확인하지는 않았다.
    - 그렇게 되면 꼬리 흔들기·꼬리 측정이 빠진다. 꼬리 말기 구현 전에 고쳐야 한다.
- 기본 자세 위치 (m, y 위, -z 뒤):
  - root (0, 0.252, -0.112) → tail2 (0, 0.311, -0.130) → tail3 (0, 0.311, -0.193) → tail_03 (0, 0.309, -0.252).
  - tail2부터는 거의 수평으로 뒤를 향한다. 꺾임 2°, 높이 차 2mm. 뼈가 꼬리를 따라 **곧게** 놓였다.
  - root → tail2는 엉덩이 안에서 꼬리 뿌리로 올라가는 구간(74°)이다.
- 꼬리 메시와 비교 (꼬리 뼈 가중치 0.5 이상인 정점 1144개):
  - 뼈 선까지 거리: 중앙값 3.1cm, 최대 6.2cm (풍성한 털 두께).
  - 메시 끝이 마지막 뼈(tail_03) 위치보다 약 6cm 더 나간다. 마지막 뼈가 끝 부분을 맡는다.
- 말기에 대한 뜻:
  - 굽힐 수 있는 관절이 tail2·tail3·tail_03 셋뿐이다. 곧은 긴 꼬리(6~8개)보다 적고, 말린 꼬리(2~5개)와 비슷하다.
  - 한 관절에 각도가 몰리면 털이 늘어나거나 접힐 수 있다. 셋에 고르게 나눠 굽혀야 한다.

**오늘 Meshy 크레딧 합계 (12/22)**: **161** (사용자 계산과 같음)
- 단계별 탭 (Library/MeshyDebug/history.json, 12/22 기록): 137
  - image-to-image 16회 × 6 = 96 (오전 시험 10세트 60, v3h2·v3i 5회 30, v3i2 1회 6)
  - multi-image-to-3d 30, remesh 5, rigging check 1, rigging 5
- 파이프라인 실기 job: 24
  - d51e: image-to-image 6 + tail-fix 6 = 12
  - 425d: image-to-image 6 + v3h 재생성 6 = 12
- 단계별 탭은 기록된 요청 수 × 단가로 셌다. 파이프라인 job은 job.json의 consumedCredits다.

**남은 것** → 맨 위 "현재 결론"의 다음 할 일.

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
     - **확인 필요**: 3D 생성(multi-image-to-3d) 입력 순서에 영향이 있는지 본다. → 12/22 코드 확인: 3D에는 작업 id만 가므로 로컬 순서는 영향 없음 (위 "2번 … 재검토").
   - 다음 개발일: 꼬리 수정 프롬프트(`tail-fur-fix`)를 다시 본다. 꼬리의 모양과 길이는 그대로 두고 몸에서만 떼게 한다. → 12/22 `tail-detach` (검증 전).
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
