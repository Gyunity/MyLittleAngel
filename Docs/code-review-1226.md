# MLA 코드 구조 검토 결과 (2026-12-26)

## 배경

프로토타입(2~3주)에 다리 길이·머리 크기 조절, 추억의 장소 배경, 점프, 엎드리기를 붙이기 전에, 지금 나눌 곳과 미룰 곳을 가리는 검토다.

- 검토만 했고 리팩터링은 하지 않았다. 줄 번호는 12/26 코드 기준이다.
- 코드를 읽기만 했다. Unity 실행과 유료 호출은 하지 않았다. 아래 "문제"는 코드로 판단한 것이고 재현한 것은 아니다.
- 전부 읽은 것: 질문에 나온 파일과 강아지·방·AR 런타임 코드. 자세히 읽지 않은 것: Meshy 클라이언트, `ClaudeTailContactChecker`, 실루엣 측정, 디버그 창과 가짜 점검 대부분.
- 경로는 `Assets/Scripts/` 기준이다.

## 결론

**먼저 나눌 것은 4개다.** `DogCreationPipeline`(1336줄)과 `PhotoFrameEditor`(414줄)는 크지만 이번 기능들이 건드리지 않으므로 미룬다. `GlbRuntimeLoader`(partial 포함 2046줄)는 전부가 아니라 **자세·애니메이션과 꼬리 한계만** 떼어 낸다.

| 새 기능 | 지금 구조에서 막히는 곳 | 필요한 항목 |
|---|---|---|
| 다리 길이·머리 크기 | 조절값과 꼬리 계산이 한 덩어리 | 1-2 |
| 엎드리기 | 로더가 "걷기 / 서기" 두 자세만 앎 | 1-3 |
| 점프 | 바닥 찾기가 `TapToPlace` 안에 private | 1-4 |
| 추억의 장소(사진) | 네모 바닥·단색 배경·도는 카메라가 전제 | 1-4, 1-1 |

---

## 1. 프로토타입 전에 나눌 것 (이 순서로)

시간은 제가 코드를 쓰고 고치는 시간의 어림값이다. Unity와 폰에서 직접 확인하는 시간은 뺐다.

### 1-1. "화면이 터치를 가렸나" 검사를 한곳으로 — 약 60줄, 5분 안팎, 위험 낮음

- 위치: `TapToPlace.cs:174-180`, `Memorial/MemorialSpace.cs:86-87`, `DogModelSwitcher.cs:87`, `DogAdjustPanel.cs:55`
- 문제: 화면을 하나 추가할 때마다 이 네 곳을 고쳐야 한다. 이미 어긋나 있다. 방 쪽 검사에는 `DogGroundShadow` 패널이 빠져 있다(씬에서 패널이 꺼져 있어 지금은 드러나지 않음).
- `Memorial/DogWander.cs:78`은 실제 기능이 디버그 패널(`DogAdjustPanel.IsOpen`)에 의존한다. 보호자용 조절 화면을 만들면 다시 고쳐야 한다.
- 방법: 화면이 켜질 때 자신을 등록하는 작은 `ScreenBlockers`(등록 / 해제 / `IsBlocked(pos)` / `IsFullScreenOpen`). `DogWander`에는 `Paused` 속성을 두고 밖에서 켠다.

### 1-2. 부위 조절값에서 꼬리 분리 — 약 250줄, 10분 안팎, 위험 중간

- 위치: `DogBodyAdjust.cs:12-35`, `DogBodyAdjuster.cs:12-19, 42-67, 92-119, 147-175`, `GlbRuntimeLoader.TailClearance.cs:205-222`, `TailLimitSolver.cs:229-246`
- 문제: 지금 필드만 추가하면 값이 조용히 사라진다.
  - `DogBodyAdjuster.cs:102-103` `Clamped`는 꼬리 3개만 담은 새 객체를 만든다. 다리·머리 값은 여기서 없어진다. `TailLimitSolver.cs:244`도 같다.
  - `SameAs`(`DogBodyAdjust.cs:33`)는 어느 쪽이든 문제다. 새 값을 넣으면 머리만 바꿔도 무거운 꼬리 계산이 다시 돈다. 넣지 않으면 "저장 안 됨" 표시가 틀리고, `LimitTail`(205-212)이 캐시된 옛 다리·머리 값을 돌려준다.
  - `DogBodyAdjuster`는 회전과 위치만 되돌린다. 머리 크기에는 스케일 저장·복원도 필요하다.
- 방법: `DogBodyAdjust` = 꼬리 + 다리 + 머리. 꼬리 계산에는 꼬리 값만 넘긴다. 적용은 부위별 클래스(`TailPart`, `LegPart`, `HeadPart`: `Bind / Apply / Restore`)로 나누고 `DogBodyAdjuster`는 순서만 맡는다.
- 저장 형식: `job.json`의 `tailLift`, `tailCurl`, `tailLength` 키는 그대로 둔다.
- **다리 길이는 구조만으로 끝나지 않는다.** `RefreshAdjustedPose`(`GlbRuntimeLoader.cs:362-376`)는 그림자 범위만 고친다. 어깨 높이와 바닥 기준점(`MeasureBase`, 1025-1030)은 조절 전 값이라, 다리를 늘리면 발이 바닥에 묻히고 실제 키가 입력값과 달라진다.
  - 권장: 입력한 어깨 높이를 지키고 몸 비율만 바뀌게 한다(조절 뒤 다시 재서 `ApplySize`). "실제 크기"가 핵심 차별점이기 때문이다.

### 1-3. 로더에서 자세·애니메이션과 꼬리 한계 떼기 — 약 700줄 이동, 20~30분, 위험 높음

- 위치
  - 자세·클립: `GlbRuntimeLoader.cs:360-666`, `GlbRuntimeLoader.StandPose.cs` 전체
  - 꼬리 한계: `GlbRuntimeLoader.TailClearance.cs:17-30, 49-202, 205-289`
- 문제: partial은 파일만 나눈 것이라 모든 private 필드를 함께 쓴다. 엎드리기를 넣으면 아래를 모두 고쳐야 한다.
  - 멈춘 자세가 하나라는 전제: `WithStandingPose`(380), `RebuildProceduralIdleIfChanged`(510), `StopWalk`(628)
  - 꼬리 계산에 쓸 자세 목록: `BuildTailClearance`(139-163)
  - 꼬리 한계 계산기가 하나: `tailSolver`(18). 계획은 자세별 한계다.
  - 캐시 파일도 하나: `TailLimitCache.cs:41-48, 59`. 서기와 엎드리기의 기준(basis)이 달라 서로 덮어쓰고 매번 새로 계산하게 된다. day6-plan의 "Rules를 1 올린다"만으로는 해결되지 않고, 자세별 파일이나 키가 필요하다.
- 방법: 두 단계로 나누고 단계마다 커밋한다.
  1. `DogAnimator`: 클립 재생, 코드 idle, 자세 목록(`Stand`, 나중에 `Lie`). `PlayWalk / StopWalk / SetPose`
  2. `TailLimiter`: 자세 묶음 하나의 한계. 서기용과 엎드리기용을 각각 만든다.
- `GlbRuntimeLoader`는 이름과 파일을 유지하고 불러오기·교체·크기·이벤트를 맡는다. 기존 공개 함수는 전달만 하게 남겨 호출하는 쪽과 씬 연결을 지킨다.
- **크기 측정(783-1551)은 지금 옮기지 않는다.** 양은 가장 많지만 새 기능이 거의 건드리지 않는다.
- 위험이 높은 이유: 되돌리기 → 애니메이션 → 덧씌우기 순서(`DogBodyAdjuster.cs:2-4`, 실행 순서 -50)와 `FinishLoad`(308-345)의 호출 순서가 결과를 바꾼다.

### 1-4. 바닥을 인터페이스로, 걷기를 상태로 — 약 250줄, 10~15분, 위험 중간

- 위치: `TapToPlace.cs:41-50, 201-217`, `DogWalker.cs:29-41, 54-79`, `Memorial/WalkArea.cs` 전체, `Memorial/DogWander.cs:46-51, 74, 82`
- 문제
  - `DogWalker.WalkTo`(32)가 목표 높이를 지금 높이로 덮어써서 높이차를 알 수 없다.
  - 점프에는 가장자리와 높이가 필요한데, 바닥 찾기는 `TapToPlace`의 private 함수이고 `#if UNITY_EDITOR` 분기가 네 곳에 있다(45, 158, 203, 239).
  - `WalkArea`는 높이 0인 네모 바닥 전용이라 사진 속 바닥에 맞지 않는다.
- 방법
  - `IFloor`(화면 좌표 → 바닥 점, 높이, 가장자리): `ArFloor`, `EditorFloor`, 방·사진용
  - `DogWalker`는 day6-plan에서 정한 걷기 / 오르내리기 / 점프 / 막힘 상태로 나누고, 점프는 별도 클래스로 둔다.
- 순서: 먼저 동작이 같은 채로 `IFloor`만 뺀다. 점프는 그다음 커밋이다.

**추억의 장소**: 기획서 7-C의 "사진 속 장소"로 보고 판단했다.
- 사진 장소는 `RoomTheme`에 억지로 넣지 않는 편이 낫다. `RoomTheme.Get(id)`(`RoomTheme.cs:24`)는 강아지별 사진을 받을 수 없고, `MemorialRoom.Build`(24-36)는 단색 배경, `MemorialSpace`는 도는 카메라가 전제다. 별도 `PlaceSpace`를 만들고 `DogWalker`, `DogWander`, `SelectedDog`를 다시 쓴다.
- 잔디 정원 같은 3D 테마라면 `RoomTheme` 상속 클래스와 `All` 한 줄이면 된다. 지금 구조로 충분하다.

### 검증 (항목마다)

1. 메뉴 `Tools/Dog/부위 조절 점검` 통과
2. 나누기 전후의 `Tools/Dog/옆모습 스크린샷` 비교, `[GlbLoader]` 로그의 어깨 높이·꼬리 거리·흔들기 배율이 같은지 비교 (SampleDog, 포메 6c5c)
3. 에디터 Play: 놓기 → 걷기 → 옮기기 → 방 이동 → 액자 편집 → AR로 복귀
4. 1-3과 1-4 뒤에는 폰에서 한 번 더

---

## 2. 프로토타입 뒤에 정리해도 되는 것

| 대상 | 위치 | 내용 | 미루는 이유 |
|---|---|---|---|
| `DogCreationPipeline` | `Creation/Pipeline/DogCreationPipeline.cs:405-781`(꼬리 흐름), `783-1025`(단계 실행), `1027-1057, 1279-1305`(비용), `1180-1234`(다운로드) | 네 가지 일. 나눈다면 꼬리 흐름부터 | 새 기능과 무관하고, 잘못 옮기면 이중 과금 위험이 있음 |
| 단계 추가 비용 | 같은 파일 `130-138, 163-170, 976-981, 1069-1150`, `DogCreationFlow.cs:570-585` | 단계 하나에 switch·표 6곳 수정 | Meshy 유료 동작을 넣기로 하면 그때 먼저 정리 |
| 크기 측정 | `GlbRuntimeLoader.cs:783-1551` | `DogSizeMeter`와 디버그 로그·표시선으로 분리. 스킨 정점 계산은 `StandPose.cs:133-158`과 겹침 | 안정적이고 변경이 적음 |
| `PhotoFrameEditor` | `Memorial/PhotoFrameEditor.cs:219-365` | 편집 상태와 화면 만들기가 섞임. 계산은 이미 `FramePhoto`로 분리됨 | 앞으로 늘어날 기능이 없음 |
| uGUI 도우미 중복 | `DogCreationUI.cs:471-476, 536-663`, `FloorPlacementUI.cs:59-147`, `SpaceSwitchButton.cs:65-99`, `PhotoFrameEditor.cs:305-365` | 버튼·글자·safeArea·색이 4벌 | **새 화면부터** 공용 `UiKit`을 쓰고, 옛 화면은 나중에 옮김 |
| 바닥 표시 꾸미기 | `TapToPlace.cs:84-109, 220-234` | 재질·탭 로그 분리 | 동작에 문제 없음 |
| 저장 경로 규칙 중복 | `DogBodyAdjust.cs:73-79`, `MemorialData.cs:43-49`, `TailLimitCache.cs:41-48` | "job 폴더면 여기, 아니면 GLB 옆" 규칙이 3벌 | 장소 저장 파일(4번째)을 만들 때 함께 합치기 |
| 두 씬에 나뉜 설정값 | `GlbRuntimeLoader.cs:9-81`(27개), `DogWalker.cs:9-13` | ARTest와 MemorialSpace가 값을 따로 저장. **ScriptableObject가 가장 잘 맞는 곳** | 지금 씬 값을 대조해 옮겨야 함 |

**함께 찾은 작은 문제 2개** (구조와 별개)
- 어깨 높이 최대값이 다르다. 입력 화면은 120cm(`DogCreationFlow.cs:43`), 로더는 110cm(`GlbRuntimeLoader.cs:20`)다. 115를 넣으면 화면 안내 없이 110으로 보인다.
- 석상을 넣을 때 주의: `PlaceItems`(`MemorialRoom.cs:39-63`)는 사진을 저장할 때마다 다시 불리는데 `WalkArea`의 금지 구역은 지우지 않는다. 물건이 `AddObstacle`을 부르면 계속 쌓인다.

### 의존성: EventBus와 ServiceLocator는 아직 넣지 않는 것을 권장

- `FindAnyObjectByType`은 시작, 씬 전환, 버튼을 누를 때만 쓰고 매 프레임 부르는 곳은 없다. 대부분 인스펙터가 비었을 때의 대비책이다.
- 고칠 static은 화면 쪽이다: `DogCreationUI.cs:38`, `PhotoFrameEditor.cs:21`, `DogAdjustPanel.cs:13`. 1-1에서 바깥의 직접 참조가 대부분 없어진다.
- `SelectedDog`와 `SpaceNavigator`는 씬을 넘기는 값이라 static이 맞고, Play 시작 때 초기화도 한다.
- 강아지 한 마리에 구독자가 몇 개뿐이라 지금의 C# `event`가 추적하기 쉽다. 여러 강아지, 서버, 로그인이 들어올 때 다시 판단한다.

---

## 3. 괜찮게 짜인 곳

- **유료 호출 경계**: `IMeshyClient`, `ITailContactChecker`, `PipelineOptions`(`DogCreationPipeline.cs:61-96`). 가짜로 바꿔 무료로 끝까지 점검할 수 있다. 의존성 역전의 좋은 예다.
- **화면과 흐름 분리**: `DogCreationFlow`(상태)와 `DogCreationUI`(그리기). 새 화면의 본보기로 쓰면 된다.
- **꼬리 계산**: `TailLimitSolver.cs:11-295`, `DogTailClearance.cs`. 컴포넌트에 기대지 않아 다른 스레드에서 돈다.
- **방 확장**: `RoomTheme.cs:15-39`, `MemorialItems.cs:16-35`. 테마와 물건은 추가만 하면 된다.
- **뼈 역할 매핑**: `DogBoneMap.cs:46-85`. 뼈 이름을 한곳에서 처리하고, 다리·머리 역할도 이미 있다.
- **걷기 공유**: `DogWalker`를 AR과 방이 함께 쓴다.
- **저장 안전성**: `AtomicFile`, `MemorialData`의 모르는 칸 보존(27, 38)과 깨진 파일 백업(94-102).
- **이벤트 정리**: 강아지 이벤트를 구독한 `TapToPlace`, `MemorialSpace`, `DogGroundShadow`, `DogWander`가 모두 해제한다.

---

## 4. CLAUDE.md에 넣을 규칙

```markdown
## 새 코드 규칙

1. `GlbRuntimeLoader`에 기능을 더하지 않는다. 자세, 부위 조절, 측정은 각각 별도 클래스로 만들고 로더는 불러오기와 연결만 맡는다. 새 partial 파일도 만들지 않는다.
2. 부위·자세·바닥·테마를 추가할 때는 새 클래스를 만들어 등록한다. 기존 switch나 if를 두 곳 넘게 고쳐야 하면 먼저 구조를 바꾸자고 제안한다.
3. 참조는 인스펙터나 `Bind()`로 넘기고, 알림은 C# event로 한다. `FindAnyObjectByType`은 시작할 때 대비책으로만 쓴다. 새 static 상태는 씬을 넘기는 값에만 쓰고 Play 시작 때 초기화한다.
4. 계산과 저장은 MonoBehaviour 밖의 일반 클래스에 둔다. 실제 기능이 디버그 패널에 의존하지 않게 한다.
5. 구조 변경과 기능 추가는 커밋을 나눈다. 구조 변경은 전후 동작이 같은지 확인하고, 저장 파일의 키 이름은 바꾸지 않는다.
```

## 다음 단계

1-1과 1-2를 먼저 하고 다리·머리 조절을 붙인다. 1-3은 엎드리기 직전, 1-4는 점프나 장소 작업 직전에 한다. 네 개를 한꺼번에 하지 않아야 문제가 생겼을 때 원인을 찾기 쉽다.
