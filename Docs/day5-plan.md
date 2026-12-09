# 5일차 계획: Meshy 리그 모델을 ARTest에 연결

> 12/9 작성, 코드는 아직 작성하지 않음. automation-plan.md 5일차를 구현하는 계획. Meshy 유료 호출은 필요 없음.

## 목표
파이프라인이 만든 `persistentDataPath/dogs/{id}/model.glb`(Meshy quadruped 리그와 걷기 포함)를 ARTest 씬에서 불러온다. 지금 `dog_quad15k_transfer.glb`(SampleDog 뼈 이름)로 되는 배치, 걷기, 그림자, 실제 크기, idle이 그대로 동작해야 한다. 지금 코드는 뼈 이름(frontleg, backleg, chest, head, tail*)이 하드코딩되어 있고, 모델을 Start에서 한 번만 불러온다.

시험 모델: job `20261209-064446-b402`의 model.glb (v2 프롬프트, 꼬리 끝이 등에 닿아 있음)

## 시험 모델에서 미리 확인한 사실 (GLB를 직접 읽어 확인)
- 뼈 구조: root → hips 아래로 세 갈래가 나뉜다.
  - 꼬리: tail1 → tail2 → **tail_03** (3개)
  - 뒷다리: rearUpr.L/R → … → rearToe
  - 몸통: spine_02 → spine2 → spine_04 → chest. chest 아래에 neck_01 → neck1 → head(ear 포함)와 clavicle.L/R → frontLwr → frontHorselink → frontToe
- **frontFoot 뼈가 없음.** meshy-rig-bones.md의 기준점 표에는 있지만 이 모델에는 없다. chest, head, clavicle, rearUpr, frontToe, rearToe, tail*만 쓰면 문제없다. 문서 표 수정은 제안만 하고 직접 고치지 않는다.
- 클립 이름은 `Walking`이라 "walk" 키워드에 매칭된다 (대소문자 무시). 한 주기는 0.67초이고 root가 거의 움직이지 않는 제자리 걷기라 TapToPlace 이동과 충돌하지 않는다.
- 앞 방향은 +Z다 (head z +0.19, hips z −0.18). 노드에 회전이 없다. 메시 높이는 0.50m로 height_meters 0.5와 맞고, 정점 16,991개, 스킨 1개다.
- 꼬리: tail_03이 hips보다 10cm 위에 있고 앞쪽으로 말려 등 위에 놓여 있다. 꼬리 끝-등 거리 측정이 실제로 작동해야 하는 모델이다.
- clavicle.L/R 높이는 0.206m, 등 윗면은 약 0.29m다. clavicle은 어깨 관절이라 기갑보다 아래에 있다. 지금 방식(기준 본보다 높은 정점에서 등선이 꺾이는 곳을 찾음)에 그대로 쓸 수 있다.

## 설계

### 1. `Assets/Scripts/DogBoneMap.cs` (새 파일, 런타임)
- `enum DogRigProfile { MeshyQuadruped, SampleDog, Unknown }`
- 역할: `Hips`, `Chest`, `Head`, `Tail[]`(뿌리→끝 순서), `FrontLegL/R`, `BackLegL/R`, `FrontToeL/R`, `RearToeL/R`.
- `static DogBoneMap Build(Transform modelRoot)`: 이름 → Transform 사전을 만든 뒤 프로필을 자동으로 고른다.
  - **MeshyQuadruped**: clavicle.L/R와 rearUpr.L/R가 있을 때.
    - Chest=chest, Head=head, FrontLeg=clavicle.L/R, BackLeg=rearUpr.L/R
    - 발끝=frontToe.L/R, rearToe.L/R
    - Tail=hips 아래에서 이름이 `tail`로 시작하는 자식을 따라간 체인 (tail1→tail2→tail_03)
    - 이 밖의 뼈 이름은 쓰지 않는다 (meshy-rig-bones.md 매핑 그대로).
  - **SampleDog**: frontleg와 backleg가 있을 때.
    - FrontLeg=frontleg/R_frontleg, BackLeg=backleg/R_backleg
    - 발끝=frontleg2/R_frontleg2/backleg2/R_backleg2
    - Tail=Hips 아래 tail 체인 (tail→tailstart→tail1→tail2→tail3)
  - **Unknown**: 지금의 키워드 대체 방식을 그대로 쓴다 (FallbackShoulderKeywords, 이름에 leg/foot/paw가 들어간 끝 본).
- 꼬리가 2~6개가 아니면 경고한다. 못 찾은 역할도 하나씩 경고한다.
- `IsHeadOrTail(Transform bone)`: Head나 Tail[0]의 자손이면 true. 지금의 `shoulderExcludeBones` 키워드 검사를 대신한다.
- `ForwardHint`: hips→chest 방향. +Z가 아니면 경고한다 (TapToPlace yawOffset 확인용).
- `Describe()`: 프로필과 역할별 뼈 이름을 한 줄로 만들어 로드할 때마다 로그로 남긴다.

### 2. `GlbRuntimeLoader.cs` 다시 불러오기
- `public async Task<bool> LoadAsync(string path)`를 만든다. Start는 지금처럼 StreamingAssets에서 복사한 뒤 `LoadAsync(기본 경로)`를 부른다.
- 순서:
  1. 로딩 중이면 거부하고 경고한다.
  2. 새 `GltfImport.Load`를 실행한다. **실패하면 이전 모델을 유지한다** (automation-plan.md 4장 표).
  3. `LoadStarted` 이벤트를 보낸다.
  4. 이전 모델을 제거하고 상태를 초기화한다.
  5. 새 모델을 만들고 지금과 같은 측정, 크기 맞추기, 애니메이션 준비를 한다.
  6. `Loaded`를 보낸다 (매번).
- 모델은 자식 `Model` 오브젝트 아래에 만들어 통째로 Destroy한다. 이전 `GltfImport.Dispose()`로 메시와 텍스처를 해제한다. `ApplyNormalStrength`가 `r.materials`로 만든 복제 재질도 제거한다.
- 초기화할 상태:
  - `transform.localScale`과 `localPosition`은 Awake에서 저장한 초기값으로 돌린다. ApplySize가 자기 transform을 바꾸므로 꼭 필요하다.
  - `hasBase`, `fallbackApplied`, `firstClip`(`??=`로 채우므로 꼭 필요), `walkClip`, `idleClip`, `anim`, `isLoaded`, `appliedShoulderCm=-1`, `appliedNormalStrength=-1`, `hasMeasurement`, `LocalBounds`
  - 어깨 표시선은 남겨 두고 다시 그린다.
- `public DogBoneMap BoneMap`, `public string LoadedPath`, `public event Action LoadStarted`를 추가한다.

### 3. 하드코딩된 뼈 이름 교체 (GlbRuntimeLoader)
- `DefaultShoulderBones`/`DefaultHipBones` → `BoneMap.FrontLegs`/`BackLegs`. `shoulderBoneName`을 지정했으면 그 값이 계속 우선이다.
- `HasIdleMotion`/`IdleMotion`의 `"chest"`, `"head"`, `StartsWith("tail")` → BoneMap 역할 비교.
- `CollectVertices`의 제외 판정 → `BoneMap.IsHeadOrTail`. BoneMap이 Unknown이면 지금의 키워드 방식을 쓴다.
- `LogTopProfile`에 표시하는 뼈 이름 → BoneMap 역할.

### 4. 꼬리 흔들기 (BuildProceduralIdle)
- `idleTailWagAngle`(마디당 6°)을 `idleTailWagTotalAngle`(꼬리 전체 각도, 기본 30°)로 바꾼다. 마디당 각도는 전체를 꼬리 개수로 나눈 값이다. SampleDog는 꼬리 5개 × 6° = 30°라 지금과 같고, 3개짜리 Meshy 꼬리도 끝의 흔들림 폭이 같다. 위상 지연은 마디 순번 기준으로 준다.
- **꼬리 끝-등 거리**: MeasureBase의 CPU 스키닝 정점을 그대로 쓴다. CollectVertices에서 정점별 꼬리 가중치와 끝 뼈(Tail[^1]) 가중치도 함께 모은다.
  - 꼬리 끝 정점은 끝 뼈 가중치가 0.5 이상인 정점이다. 등 정점은 꼬리 가중치 합이 0.01 미만인 정점이다.
  - 최소 거리는 모든 쌍을 비교해 구한다 (끝 정점 수백 개 × 1.7만 개, 로드할 때 한 번).
  - 크기와 무관하게 판단하도록 거리를 몸 길이 대비 비율로 바꾼다. `tailClearanceSafeRatio`(기본 0.03, 50cm 강아지에서 약 1.5cm)보다 가까우면 흔들기 배율 = Lerp(`tailWagMinScale` 0.25, 1, 거리/안전거리).
  - 로그 예: `[GlbLoader] 꼬리 끝-등 최소 거리 0.4cm (몸 길이의 0.7%) → 흔들기 폭 x0.33 자동 축소`
- 디버그 조정: `tailWagScaleOverride`(−1이면 자동, 0~1이면 그 값으로 강제)와 `idleTailWagTotalAngle`. Play 중 값이 바뀌면 Update에서 감지해 걷기 첫 프레임 자세로 맞춘 뒤 idle 클립을 다시 만들어 재생한다 (normalStrength와 같은 방식).

### 5. 어깨 높이 (clavicle 기준과 대체 방식)
- 기준 본: Meshy는 앞쪽 clavicle.L/R 평균, 뒤쪽 rearUpr.L/R 평균. FindWithers와 단면 방식은 그대로 쓴다.
- 기준 본이 없거나 두 방식이 모두 실패하면 (automation-plan.md 6-3):
  - **전체 높이(정점 98% 지점) × `fallbackShoulderToTotalRatio`**를 어깨 높이로 보고 크기 맞추기를 계속한다.
  - 경고 로그를 남기고 `public bool SizeIsEstimate`를 true로 둔다 (6일차 UI의 "크기 추정값" 표시용).
  - 기본 비율은 오전에 SampleDog 로그의 "어깨/전체" 값으로 정한다.
  - 정점을 아예 읽지 못할 때만 기존 FitToHeight를 쓴다.
- 디버그 `debugIgnoreBoneMap`: 매핑을 일부러 빼고 대체 방식 로그를 확인한다 (automation-plan.md 8장 5일차 검증 항목).
- 로그에 `k = 전체/어깨`를 남긴다. ShoulderToRigHeight 계수를 정할 때 쓴다. 변환 클래스 자체는 6일차에 만든다.

### 6. 그림자, 배치 초기화
- `DogGroundShadow`:
  - `LoadStarted`에서 정리한다: container를 Destroy하고, feet를 비우고, `initialized=false`로 둔다. 재질과 쿼드 메시는 재사용한다.
  - `Loaded`에서 Init을 부른다. 지금은 `if (initialized) return` 때문에 두 번째 Loaded가 무시되는데, 이 문제가 해결된다.
  - 발 본은 `BoneMap`의 발끝 4개를 쓰고, 없으면 지금의 FindLegEnds를 쓴다. `footBoneNames`를 지정했으면 그 값이 계속 우선이다.
- `TapToPlace`:
  - `LoadStarted`에서 `placed=false`, `moving=false`로 두고, 숨긴 평면을 다시 켜고, DogRoot를 잠깐 켠다. 첫 로드와 같은 조건에서 측정하기 위해서다 (`anim.Sample`이 꺼진 오브젝트에서는 동작하지 않을 수 있음).
  - `Loaded`에서는 지금처럼 숨기고 첫 터치에 배치한다.
- 로딩하는 1~2프레임 동안 새 모델이 이전 위치에 보일 수 있다 (디버그용이라 허용).

### 7. 걷기 클립 확인
- SetupAnimation 로그에 "walk 키워드 매칭: 예 (Walking)" 또는 "아니오 (첫 클립 사용)"를 남긴다. 시험 모델의 클립 이름은 GLB에서 `Walking`으로 확인했으므로 매칭될 것이다.

### 8. 에디터에서 시험하는 방법
- `Assets/Scripts/Editor/DogModelMenu.cs` (새 파일), 메뉴는 Play 중에만 켜진다.
  - `Tools/Dog/마지막으로 만든 강아지 불러오기`: `DogCreationJob.ListAll(persistentDataPath)`(DogId 내림차순)에서 State=Done이고 model.glb가 있는 첫 job을 찾아 씬의 `GlbRuntimeLoader.LoadAsync`로 불러온다.
  - `Tools/Dog/기본 모델 다시 불러오기`: 다시 불러오기를 왕복으로 시험한다.
- Meshy Debug 창 [파이프라인] 탭의 job 표시 아래에 "이 job 모델 불러오기 (Play 중)" 버튼을 둔다.
- ARTest를 에디터 Play(XR Simulation)로 실행해 배치, 걷기, 그림자를 본다. 시뮬레이션에서 평면 터치가 안 되면 Scene 뷰에서 로그와 기즈모(초록 어깨선)만 확인한다.

### 9. 실기기 준비
- **MESHY_DIRECT_CLIENT는 5일차에 필요 없다.** 파일만 불러오고 Meshy를 호출하지 않으며, `DogCreationJob`과 `GlbRuntimeLoader`는 이 심볼 없이 컴파일된다. 기기에서 생성까지 하는 6일차에 Player Settings › Android › Scripting Define Symbols에 추가한다. 개발 빌드에서만 쓰고 릴리스 전에 뺀다.
- model.glb 넣기: job 폴더를 통째로 push한다. "마지막 강아지" 검색에 걸리려면 job.json이 있어야 한다.
  - 앱을 한 번 실행해 files 폴더가 생긴 뒤에 push한다.
  - `adb push "%USERPROFILE%\AppData\LocalLow\Gyunity\MyLittleAngel\dogs\20261209-064446-b402" /sdcard/Android/data/com.Gyunity.MyLittleAngel/files/dogs/`
  - adb는 Unity 6 경로(`F:\Unity\6000.6.8f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe`)에 있는지 확인한다. 예전 Unity 2022 경로는 더 이상 맞지 않을 수 있다.
- 기기에서 불러오는 방법: `DogModelSwitcher`(새 파일). 그림자 조절 패널처럼 IMGUI 디버그 패널로 만들고 `showPanel`로 켜고 끈다. "Sample"과 "Latest dog" 버튼으로 다시 불러오기와 배치 초기화를 기기에서 그대로 시험한다.
- 씬 저장값 주의: 씬을 저장하면 새 필드의 코드 기본값이 씬에 저장된 값에 덮인다. ARTest 인스펙터에서 `logMeasurement`를 켜고 새 필드 값을 확인한다.
- 실기기 로그는 adb logcat을 UTF-8로 받아 Claude가 직접 읽는다.

## 작업 순서 (하루)
| 시간 | 작업 | 끝났다는 기준 |
|---|---|---|
| 오전 1 (1.5h) | DogBoneMap 작성, GlbRuntimeLoader 하드코딩 교체 (설계 3). 기존 모델로 회귀 확인 | dog_quad15k_transfer 로드 로그의 어깨 높이와 idle 뼈 목록이 지금과 같음. SampleDog 어깨/전체 비율 기록 |
| 오전 2 (1.5h) | LoadAsync 다시 불러오기, LoadStarted, `Tools/Dog/...` 메뉴 | 에디터 Play에서 기본 → Meshy → 기본 왕복. 오류나 누수 경고 없음, Loaded가 매번 옴 |
| 오후 1 (1.5h) | 그림자와 TapToPlace 초기화, 걷기 매칭 로그, 대체 어깨 방식과 debugIgnoreBoneMap | 다시 불러온 뒤 그림자 크기가 새 모델에 맞고 배치가 다시 첫 터치를 기다림. 대체 방식 경고 로그 확인 |
| 오후 2 (1.5h) | 꼬리 흔들기 분배, 꼬리-등 거리 자동 축소, 디버그 조정 | 시험 모델에서 거리와 배율 로그가 나옴. Play 중 값을 바꾸면 바로 반영 |
| 저녁 (2h) | 기기 빌드: DogModelSwitcher, job 폴더 push, 실기기 확인 | 배치, 걷기, 그림자, idle 동작. 어깨 50cm 입력 → 줄자 측정. 로그 저장 |
| 여유 | automation-plan.md 5일차 결과 기록 (k값, clavicle 측정 결과, walk 매칭) | 문서 반영 |

## 고칠 파일
- 새 파일: `Assets/Scripts/DogBoneMap.cs`, `Assets/Scripts/DogModelSwitcher.cs`, `Assets/Scripts/Editor/DogModelMenu.cs`
- 수정:
  - `Assets/Scripts/GlbRuntimeLoader.cs`, `Assets/Scripts/DogGroundShadow.cs`, `Assets/Scripts/TapToPlace.cs`
  - `Assets/Scripts/Creation/Editor/MeshyDebugWindow.Pipeline.cs` (버튼 하나)
  - `Assets/Scenes/ARTest.unity` (인스펙터 값, DogModelSwitcher 추가)
- 재사용:
  - `DogCreationJob.ListAll`과 `ModelFile` (Creation/Pipeline/DogCreationJob.cs)
  - 기존 CollectVertices의 CPU 스키닝, FindWithers
  - 그림자 조절 패널의 IMGUI 방식
- 문서: `Docs/automation-plan.md`에는 결과만 기록한다. `Docs/rig-decision.md`는 건드리지 않는다. meshy-rig-bones.md의 frontFoot 기준점 문제는 제안만 한다.

## 검증
1. `dotnet build Assembly-CSharp-Editor.csproj`로 컴파일을 확인한다.
2. 가짜 시나리오 점검 21개를 실행한다 (배치 모드, 프로젝트 복사본). 파이프라인에 회귀가 없어야 한다.
3. 에디터 Play (ARTest): 기본 모델 회귀 확인 → 메뉴로 Meshy 모델 불러오기 → 다시 기본 모델.
   - 로그에서 확인할 것: 프로필 MeshyQuadruped, 꼬리 3개, 어깨 기준 clavicle.L/R, 걷기 클립 Walking 매칭, 꼬리-등 거리와 배율, k값
   - `debugIgnoreBoneMap`으로 대체 방식 경고를 확인한다.
4. 실기기:
   - 배치, 걷기, 그림자, idle (꼬리 흔들기 폭이 줄었는지)
   - 다시 불러온 뒤 배치가 초기화되는지
   - 어깨 50cm 입력 → 줄자 측정
   - 로그는 adb logcat으로 직접 읽는다.
