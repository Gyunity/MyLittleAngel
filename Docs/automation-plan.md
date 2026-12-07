# 사진 → Meshy 3D → 리깅 → GLB → 앱 로딩 자동화 계획

> 한 줄 요약: 사진 1~3장을 넣으면 Meshy API v2로 생성·리메시·리깅을 거쳐 GLB를 받아 앱에서 바로 불러오는 흐름을 만든다. 처음 이틀은 SampleDog가 아닌 체형이 다른 강아지 3마리로, 원본 사진 바로 생성과 리깅용 이미지를 거친 생성을 비교하고, Meshy 리깅과 Blender 이식도 둘 다 시험해 기본 방식을 정한다.

## 1주차 일차별 목표

| 일차 | 목표 | 완료 기준 |
|---|---|---|
| 1일차 | 새 강아지 3마리 × 생성 경로 2가지 + Meshy 리깅 시험 | 리메시 GLB 6개 확보, R1·R2 닮은 정도 비교, Meshy 리깅 V자 접힘 여부, 실제 뼈 이름, height_meters 의미 기록 |
| 2일차 | Blender 이식 스크립트 시험 + 생성 경로·리깅 방식 결정 | 같은 6개 모델에 헤드리스 이식 실행, 비교표와 결정을 Docs/rig-decision.md에 기록 |
| 3일차 | Meshy 호출 기반 | MeshyDebugWindow에서 잔액·생성·조회 호출 성공 |
| 4일차 | 파이프라인 | 에디터에서 사진 1장 → persistentDataPath/dogs/{id}/model.glb 생성 |
| 5일차 | 앱 코드에 연결 | 다시 불러온 모델에서 그림자·배치·어깨 높이(줄자 50cm) 유지 |
| 6일차 | 생성 화면 + 실기기 E2E | 실기기에서 사진 1장·3장 각각 처음부터 끝까지 성공, 시간·크레딧·닮은 정도 기록 |

> 검증이 이틀로 늘어 6일차는 2주차 첫날로 넘어갈 수 있음.

---

## 0. 배경

- 기획서 10번 1주차 목표: "사진(1~3장) → 생성 → 뼈대 → 앱 다운로드" 자동화. 지금은 Node.js 스크립트(저장소 밖)와 Blender 수작업으로 하고 있음.
- README 결정: Meshy 리깅 API(quadruped)는 걸을 때 몸이 V자로 접혀서 Blender 뼈대 이식을 택했음. 이번에는 두 방식을 처음부터 같은 조건으로 비교하고, 결과로 기본 방식을 정함. 어느 쪽이든 바꿔 끼울 수 있게 IRigStep으로 분리함 (사용자 결정).
- 테스트는 SampleDog가 아닌 새 강아지 사진으로 처음부터 진행함. SampleDog는 이미 Blender 이식에 맞춰진 기준 모델이라, 실제 유저 사진에서 두 방식이 어떻게 동작하는지 알 수 없기 때문.
- API 키 입력 화면은 만들지 않음. 개발 단계에서는 로컬 파일에서 읽고, 출시 단계에서는 서버 경유로 바꾸는 것을 추후 작업으로 둠.
- 기준 문서: Meshy API v2 (https://api.meshy.ai/openapi/v2/). v1은 2027-01-15부터 신기능이 없고 2027-03-15에 종료됨. 이 계획이 끝나기 전에 v1이 꺼지므로 처음부터 v2로 작성.
- 이번 단계는 계획만 세우고 코드는 작성하지 않음.

---

## 1. 실제 엔드포인트 (v2, 공식 문서 확인함)

| 용도 | 호출 | 핵심 요청값 | 결과 위치 |
|---|---|---|---|
| 리깅용 이미지 만들기 | POST /openapi/v1/image-to-image (v2 문서에도 v1 경로로 표기됨, 확인 필요) | prompt(필수), image_urls(참고 사진 1~5장, data URI 가능), ai_model(nano-banana 계열 또는 GPT Image 계열, 필수), generate_multi_view:true(보통 3방향), remove_background(선택) | image_urls (멀티뷰면 방향마다 1장). multi-image-to-3d에 input_task_id로 바로 연결 가능 |
| 사진 1장 | POST /openapi/v2/image-to-3d | image_url(data URI 가능, 20MB 이하), ai_model:"latest"(7.5), should_texture:true, texture_model:"meshy-7"(v2에서 필수), enable_pbr:true, texture_resolution:"2k", pose_mode는 보내지 않음(확인 필요), target_formats:["glb"] | output.model_urls.glb |
| 사진 2~3장 | POST /openapi/v2/multi-image-to-3d | image_urls(1~4장, 첫 장은 정면), 나머지는 위와 같음 (texture_model은 meshy-7 또는 n1만 가능) | 같음 |
| 리메시 | POST /openapi/v2/remesh | input_task_id(생성 작업), topology:"quad", target_polycount:15000 (README에서 가장 좋았던 값) | output.model_urls.glb |
| 리깅 가능 여부 확인 | POST /openapi/v2/rigging/check | input_task_id(리메시 작업) | result.riggable, animation_type, reasons[] (v2의 정확한 출력 경로는 확인 필요) |
| 리깅 | POST /openapi/v2/rigging | input_task_id(리메시 작업), animation_type:"quadruped", height_meters(어깨 높이로 계산, 아래 참고). skeleton_template, include_fingers는 보내면 400 | output.rigged_character_glb_url, output.basic_animations.walking_glb_url / running_glb_url |
| 상태 조회 | GET /openapi/v2/tasks/{id} | 모든 작업 공통 | status: PENDING, IN_PROGRESS, SUCCEEDED, FAILED, CANCELED / progress 0~100 / task_error{type,code,message} / expires_at |
| 잔액 | GET /openapi/v2/balance (무료) | — | balance |
| 작업 목록 | GET /openapi/v2/tasks?type=...&sort_by=-created_at | 생성 요청 응답이 끊겼을 때 이중 과금을 막기 위해 확인 | data[] |

- 인증: Authorization: Bearer <key>. 생성 요청은 202 + 전체 작업 객체를 돌려줌. 작업 id는 id에 있고 Retry-After 헤더가 붙음.
- 결과 파일은 서명된 URL이고 expires_at(완료 후 최대 3일)에 만료됨. 따라서 완료되면 바로 다운로드함. URL을 저장해 두었다가 나중에 다시 쓰지 않음.
- 리깅은 리메시 결과(quad 15k, GLB에서는 삼각형 약 3만 개)를 input_task_id로 연결함. 38만 삼각형 제한 안에 들어감.
- walking_glb_url에는 메시와 걷기 클립이 함께 들어 있음. 앱은 이 파일 하나를 받아서 지금처럼 Legacy Animation으로 재생함. 리깅 결과의 클립 이름이 Walking이고 키워드 "walk"에 매칭되는지는 1일차에 확인.

---

## 2. 단계별 작업 순서 (하루 단위)

### 테스트 강아지 3마리

SampleDog 대신 체형이 다른 새 강아지 사진을 씀. 사진은 무료 사용 가능한 이미지나 지인 강아지 사진을 쓰고, 출처를 Docs/rig-decision.md에 적음.

| 구분 | 강아지 | 확인하려는 것 |
|---|---|---|
| A. 털 많은 소형견 | 우리 강아지 (비숑, 사진 3장) | 털에 다리가 가려질 때, 옷 입은 사진 처리 |
| B. 짧은 다리, 긴 몸 | 닥스훈트 (사진 1장) | SampleDog 뼈대 비율과 가장 다름. 이식 시 다리 길이가 맞는지 |
| C. 긴 다리, 마른 몸 | 러처 (사진 1장) | 다리가 길 때 이식·리깅 모두 관절 위치가 맞는지 |

- 강아지마다 사진 3장을 준비함: ① 얼굴 가까이 ② 서 있는 몸 전체 ③ 전체적인 모습.

### 생성 경로 2가지 (1일차에 비교)

| 경로 | 흐름 | 확인하려는 것 |
|---|---|---|
| R1. 원본 바로 생성 | 사진 ②(서 있는 전신) 1장 → image-to-3d | 기준선. 유저 사진을 그대로 쓸 때의 품질 |
| R2. 리깅용 이미지 거쳐 생성 | 사진 3장 → Meshy image-to-image(멀티뷰) → 유저 확인 → multi-image-to-3d(input_task_id로 연결) | 정면·측면·후면의 서 있는 자세 이미지가 리깅 품질과 닮은 정도를 올리는지 |

- R2 프롬프트 (영어가 결과가 더 안정적):

```
Using the reference photos of this specific dog, create the same dog standing on all four legs in a neutral pose.
Keep the exact coat color, markings, ear shape, face, and body proportions. Do not make the markings symmetric.
Legs straight and clearly separated, tail visible, head facing forward, mouth closed.
Plain white background, even lighting, no collar or accessories.
Keep the tail's natural shape (a curled tail stays curled), but hold it slightly raised so it does not touch or lie on the back, with a small visible gap between the tail and the back.
```

- 대칭은 자세만 해당함. 실제 강아지의 비대칭 무늬·반점은 그대로 유지해야 닮아 보임.
- 무료 AI 비교 (크레딧 없음): 같은 사진 3장과 프롬프트로 Gemini 앱(무료)에서도 이미지를 만들어 R2 이미지와 2D로만 비교함. 눈에 띄게 낫거나 같으면 2주차 이후 이미지 단계를 다른 AI로 바꾸는 것을 검토함 (6-5 참고).

### 1일차: 3마리 × 2경로 생성 + Meshy 리깅 시험 (앱 생성 흐름 코드 없이 진행)

기존 Node.js 스크립트나 curl로 v2 체인을 3마리에 각각, 경로 R1과 R2로 돌림. 예상 약 250크레딧 (41 × 6 + 이미지 단계 비용).

1. R1: image-to-3d → remesh(quad 15k). R2: image-to-image(generate_multi_view:true) → 결과 이미지 확인 → multi-image-to-3d → remesh(quad 15k). 리메시 GLB 6개는 2일차 Blender 이식에도 그대로 씀.
2. +Z 방향 확인: 리메시 GLB를 Blender에서 열어 얼굴이 +Z(glTF 정면)를 보는지 확인. rigging check의 reasons에 facing_away가 있는지도 확인.
3. rigging check(1크레딧): riggable이 true이고 animation_type이 quadruped로 나오는지 확인.
4. rigging quadruped(5크레딧): height_meters=0.5로 보낸 뒤 결과 모델에서 0.5m가 어디를 가리키는지 확인 (전체 높이인지, 머리·귀를 포함하는지).
5. V자 접힘 확인 (두 가지 모두):
   - (a) Meshy walking_glb_url의 걷기 클립 그대로: Blender 또는 Meshy 뷰어에서 확인.
   - (b) 앱의 기존 걷기 흐름: walking GLB를 StreamingAssets에 넣고 GlbRuntimeLoader.fileName을 바꾼 뒤 실기기 ARTest에서 확인. 확인할 것은 TapToPlace 이동, 속도 동기화, 도착 감속, 코드로 만든 idle.
   - 참고: SampleDog의 걷기 클립은 뼈 이름이 달라 Meshy 리그에 바로 적용할 수 없음. (b)는 Meshy 클립으로 앱의 이동 로직을 확인하는 것임.
6. 뼈 이름 추출: 디버그용 BoneDumpLogger(새로 만듦, 계층과 SkinnedMeshRenderer.bones를 로그로 출력)로 실제 뼈 이름을 뽑음. 결과는 Docs/meshy-rig-bones.md에 기록. 3마리의 뼈 이름이 같은지도 확인.
7. 1~6의 결과를 3마리 × 2경로별로 Docs/rig-decision.md에 기록. R1과 R2의 닮은 정도(원본 사진과 나란히 놓고 비교), rigging check 통과 여부, 생성 시간, 크레딧도 함께 적음.

### 2일차: Blender 이식 스크립트 시험 + 리깅 방식 결정

1. Tools/rig-transfer/transfer.py(Blender 헤드리스)를 작성. 내용은 Docs/rig-transfer-automation.md를 따름: gltf import, 정점 2~98% 범위 상자로 맞추기와 ICP, parent_set(ARMATURE_NAME), data_transfer, normalize, GLB export.
2. 1일차의 리메시 GLB 6개에 PC에서 blender -b -P transfer.py in.glb out.glb로 실행. 크레딧은 들지 않음.
3. 결과 GLB를 앱에 넣어 실기기 ARTest에서 SampleDog 걷기 클립으로 확인 (V자 접힘, 다리 길이, 발이 바닥에 닿는지, 어깨 높이 측정).
4. 비교표를 Docs/rig-decision.md에 작성.

| 항목 | Meshy 리깅 | Blender 이식 |
|---|---|---|
| 걷기 품질 (A/B/C × R1/R2 각각) | | |
| 체형 적응 (다리 길이, 관절 위치) | | |
| 기존 코드 수정량 (뼈 매핑 필요 여부) | | |
| 1마리 비용 | 41크레딧 | 35크레딧 |
| 출시 시 서버 필요 여부 | 키 보관용만 | Blender 실행까지 |

5. 결정 기준:
   - Blender 이식이 3마리 모두 자연스럽게 걸으면 Blender를 기본으로 함 (UseMeshyRig=false).
   - Blender 이식이 A나 B에서 깨지고 Meshy 리깅에 접힘이 없으면 Meshy를 기본으로 함.
   - 둘 다 문제가 있으면 덜 깨진 쪽으로 진행하고 문제를 2주차 과제로 남김.
6. 생성 경로 결정:
   - R2가 리깅 결과나 닮은 정도에서 R1보다 나으면 R2를 기본으로 함.
   - 차이가 없으면 단계와 비용이 적은 R1을 기본으로 하고, R2는 rigging check 실패 시 다시 시도하는 경로로 둠.

### 3일차: Meshy 호출 기반

- IMeshyKeyProvider와 DevKeyProvider, IMeshyClient와 MeshyDirectClient(v2), DTO, 오류 분류.
- 에디터 메뉴 MeshyDebugWindow에서 각 호출(잔액, 생성, 조회)을 하나씩 실행해 응답을 확인.

### 4일차: 파이프라인

- DogCreationPipeline 상태 머신을 만듦. 순서는 사진 전처리 → (R2면 리깅용 이미지 생성 → 유저 확인) → 생성 → 리메시 → 리깅 확인 → 리깅 → 다운로드. (Blender 기본이면 리메시 → 다운로드 → PC 이식)
- 폴링, 재시도, 작업 상태 저장과 재개, GlbDownloader.
- 에디터에서 사진 1장으로 처음부터 끝까지 실행해 persistentDataPath/dogs/{id}/model.glb가 생기는지 확인.

### 5일차: 앱 코드에 연결

- GlbRuntimeLoader가 런타임에 다른 경로의 GLB를 다시 불러올 수 있게 바꿈.
- DogBoneMap 레이어를 추가해 하드코딩된 뼈 이름을 대체. (Blender 기본이면 SampleDog 프로필만 써도 되므로 최소한으로)
- 어깨 높이를 height_meters와 SetShoulderHeightCm 둘 다에 연결.
- 그림자와 배치가 모델을 새로 불러온 뒤 다시 초기화되는지 확인.

### 6일차: 생성 화면과 실기기 E2E

- 사진 선택(1~3장, 안내 문구), 어깨 높이 입력, 생성 중 화면(진행률), 오류 화면.
- 실기기에서 1장과 3장으로 각각 생성해 닮은 정도와 비용을 비교 (기획서 6번 검증 항목).

### [분기] 2일차에 Blender 이식을 기본으로 정했을 때

- 파이프라인: 생성 → 리메시 → 다운로드에서 멈춤. rigging check와 rigging 단계는 끄고(PipelineOptions.UseMeshyRig=false) 비용은 35크레딧.
- 3~4일차 작업은 그대로 진행.
- 이식은 처음에는 PC에서 blender -b -P transfer.py in.glb out.glb로 실행하고 adb push로 앱에 넣음.
- 서버로 옮기는 작업 (2주차 이후): Blender를 돌릴 작업 서버(Docker + Blender)를 둠. 리메시 GLB를 받아 이식한 GLB를 돌려주는 엔드포인트를 만들고, IRigStep 인터페이스의 ServerRigTransferStep 구현을 추가함. 이 서버가 출시용 Meshy 프록시와 같은 서버가 됨.
- 뼈 이름은 SampleDog 그대로이므로 DogBoneMap은 SampleDog 프로필을 쓰고, 걷기 클립도 SampleDog 것을 씀.

---

## 3. 상태 확인 (폴링과 진행률)

- 생성 직후에는 Retry-After만큼 기다린 뒤 GET /tasks/{id}를 호출함. 이후 간격은 Retry-After 헤더가 있으면 그 값, 없으면 5초 (공식 권장값). GET 타임아웃은 30초, POST 타임아웃은 60초.
- SSE stream은 쓰지 않음. UnityWebRequest로는 구현이 복잡하고 폴링으로 충분함.
- 진행률 표시: 단계별 가중치를 정하고 그 안에서 작업의 progress(0~100)로 채움.

| 단계 | 비중 | 공식 중간값 |
|---|---|---|
| 생성 | 0~55% | 약 2분 |
| 리메시 | 55~80% | 약 2분 |
| 리깅 확인 | 80~83% | — |
| 리깅 | 83~95% | 약 40초 |
| 다운로드 | 95~100% | — |

- 화면 문구는 "모양 만드는 중 → 다듬는 중 → 뼈대 넣는 중 → 받는 중"과 남은 예상 시간. 전체는 약 5분이므로 기획서의 "약 2분"을 수정해야 함.
- PENDING 상태에서 preceding_tasks가 0보다 크면 "대기열 n번째"로 표시.
- 재개: 단계마다 작업 id를 persistentDataPath/dogs/{id}/job.json에 저장함. 앱을 다시 켜면 마지막 작업 id로 폴링을 이어감 (서버에서는 작업이 계속 진행됨).
- 10분이 지나면 "계속 기다리기 / 나중에 알림" 선택지를 보여줌. 공식 문서는 최대 60분까지 기다리라고 함.

---

## 4. 실패 처리

| 상황 | 감지 | 처리 |
|---|---|---|
| 키 오류 | 401, 403(ip_not_authorized) | 재시도하지 않음. 개발 로그에 "meshy.local.json / .env 키 확인"을 남기고 생성 화면에 "설정 오류"를 표시 |
| 크레딧 부족 | 시작 전 GET /balance가 필요 크레딧(41)보다 적음, 또는 402 | 시작을 막음. 402가 중간 단계에서 나면 그 단계에서 멈추고 job을 저장해 충전 후 이어서 진행 |
| 요청 제한 | 429 Rate limit exceeded | Retry-After만큼 기다린 뒤 재시도 |
| 동시 작업 초과 | 429 NoMorePendingTasks | 30초 간격으로 재시도 |
| 네트워크 끊김, 5xx | 예외 또는 타임아웃 | 지수 백오프(2, 4, 8, 16, 30초), 최대 6회. 그래도 안 되면 "연결 끊김"을 표시하고 job을 저장. POST 응답을 못 받은 경우 다시 만들기 전에 GET /tasks?type=..&sort_by=-created_at로 최근 2분 안에 같은 type 작업이 있는지 확인해 이중 과금을 막음 |
| 생성 실패 | status=FAILED, task_error.type | 실패한 작업은 환불되고 consumed_credits가 0이 됨. invalid_input(image_too_complex, moderation_blocked 등)이면 사진을 다시 고르도록 안내. timeout, service_unavailable, server_error면 자동으로 1회 재시도 |
| 리깅 불가 | rigging check riggable=false | 리깅 5크레딧을 쓰지 않음. reasons 코드를 문구로 바꿔 안내 (예: not_standing → "서 있는 사진을 써 주세요", limbs_not_separated, facing_away) |
| 리깅 실패 | 422(포즈 추정 실패, 과금 없음), 503(재시도) | 422면 리메시 GLB를 저장해 두고 "뼈대 넣기 실패"를 표시 (Blender 경로 후보). 503이면 1회 재시도 |
| 결과 만료 | 404, 또는 expires_at이 지남 | 가장 앞쪽의 아직 유효한 작업부터 다시 시작 |
| 다운로드 실패 | UnityWebRequest 오류 | GET /tasks/{id}로 URL을 다시 받아 3회 재시도 |
| 로딩 실패 | glTFast Load 실패 | 파일을 보관하고 이전 모델을 유지. 오류 표시 |

---

## 5. 1마리당 예상 크레딧 (v2 가격표, meshy-7.5/7.1 기준)

| 단계 | 크레딧 |
|---|---|
| 생성 (사진 1장, 2~3장 모두 2K 텍스처 기준) | 30 |
| 리메시 quad 15k | 5 |
| 리깅 확인 | 1 |
| 리깅 quadruped (걷기·달리기 포함) | 5 |
| **합계 (Meshy 리깅 경로)** | **41** |
| Blender 이식 경로 | 35 |
| 선택: 라이브러리 애니메이션 (예: 대기 동작) | 동작당 +3 |

- 8K 텍스처를 쓰면 +5, geometry_resolution 2k를 쓰면 +5.
- 실패한 작업은 환불됨. 리깅 확인에서 막힌 경우에는 36에서 멈춤.
- 리깅용 이미지 단계(R2): 모델마다 가격이 달라 가격표 확인 필요. 3D 생성 전에 유저가 이미지를 확인하므로, 마음에 들지 않으면 3D 생성 30크레딧을 쓰기 전에 멈출 수 있음.
- 1~2일차 테스트 비용: 3마리 × 2경로 × 41 = 246크레딧 + 이미지 단계 비용. Blender 이식 시험과 Gemini 앱 비교는 크레딧이 들지 않음.
- API 키는 Pro 플랜 이상에서만 만들 수 있음.

---

## 6. 스크립트 목록

### 6-1. 새로 만들 것 (Assets/Scripts/Creation/)

| 파일 | 역할 |
|---|---|
| Meshy/IMeshyClient.cs | 메서드: CreateImageTo3D, CreateMultiImageTo3D, CreateRemesh, CreateRigCheck, CreateRig, GetTask, ListTasks, GetBalance. 출시용 서버 프록시로 바꾸는 지점 |
| Meshy/MeshyDirectClient.cs | v2를 UnityWebRequest로 직접 호출. #if UNITY_EDITOR \|\| DEVELOPMENT_BUILD 안에서만 컴파일하므로 릴리스 빌드에는 직접 호출 코드가 들어가지 않음 |
| Meshy/IMeshyKeyProvider.cs, DevKeyProvider.cs | 에디터: 프로젝트 루트의 .env(이미 gitignore됨)에서 MESHY_API_KEY를 읽음. 실기기 개발 빌드: persistentDataPath/meshy.local.json을 adb push로 넣어 읽음. StreamingAssets와 Resources에는 절대 두지 않음 (APK에 포함되기 때문) |
| Meshy/MeshyModels.cs | v2 작업 객체 DTO (input/output, task_error, balance) |
| Meshy/MeshyException.cs | 오류 종류 enum: Auth, Credits, RateLimit, Concurrency, Network, Server, TaskFailed, NotRiggable, Expired |
| Meshy/MeshyTaskPoller.cs | Retry-After나 5초 간격으로 폴링, 진행률 콜백, 취소 토큰 |
| DogCreationPipeline.cs | 단계 상태 머신, 재시도와 재개, PipelineOptions(UseMeshyRig 등), IRigStep(Meshy 또는 서버 이식) |
| DogCreationJob.cs | job.json 저장과 읽기 (단계별 작업 id, 어깨 높이, 사진 수) |
| PhotoPreprocessor.cs | 긴 변을 2048px로 줄이고 JPEG로 인코딩해 data URI로 변환. 1장이면 image-to-3d, 2~3장이면 multi(정면을 첫 장으로) |
| GlbDownloader.cs | URL을 persistentDataPath/dogs/{id}/model.glb로 저장 (임시 파일에 받은 뒤 이름 변경) |
| DogBoneMap.cs | 역할(Chest, Head, TailPrefix, FrontLegL/R, BackLegL/R)과 실제 뼈 이름을 연결. SampleDog 프로필과 MeshyQuadruped 프로필(1일차에 채움)을 두고, 로딩 후 자동으로 골라 결과를 로그로 남김 |
| ShoulderToRigHeight.cs | 어깨 높이(cm)를 height_meters로 변환 |
| DogCreationUI.cs | 사진 선택, 어깨 높이, 진행률, 오류 화면 (uGUI) |
| Debug/BoneDumpLogger.cs | 1일차용. 뼈 계층을 로그로 출력 |
| Editor/MeshyDebugWindow.cs | 호출을 하나씩 테스트하는 에디터 창 |

### 6-2. 수정할 것

| 파일 | 수정 내용 |
|---|---|
| Assets/Scripts/GlbRuntimeLoader.cs | Start의 로딩을 public Task<bool> LoadAsync(string path)로 분리하고 이전 모델을 제거한 뒤 다시 불러오게 함. Loaded는 매번 발생. 하드코딩된 뼈 이름(59-60행, 220-221행, 266-274행, 896-897행)을 DogBoneMap 조회로 바꿈. 어깨를 못 찾았을 때 대체 방식 개선 (6-3 참고) |
| Assets/Scripts/DogGroundShadow.cs | Loaded가 두 번째로 올 때 기존 블롭을 없애고 다시 만듦. 다리 판정(227행)에 DogBoneMap을 함께 사용 |
| Assets/Scripts/TapToPlace.cs | 모델을 새로 불러오면 배치 상태를 초기화 (다시 숨기고 첫 터치에 배치) |
| Assets/Scenes/ARTest.unity | 생성 UI Canvas와 Pipeline 오브젝트 추가 |
| .gitignore | meshy.local.json, **/meshy.local.json, UserSettings/meshy* 추가 |
| Packages/manifest.json | com.unity.nuget.newtonsoft-json 추가 (JsonUtility는 null과 중첩 객체 처리가 약함) |
| README.md, Docs/planning.md | 비용(35 → 41)과 생성 시간(약 5분) 수정, 리깅 결정 업데이트 |

### 6-3. 뼈 매핑 실패 시 동작 (DogBoneMap이 역할을 못 찾을 때)

- 어깨 높이:
  - 앞다리·뒷다리 뼈가 없으면 지금 코드는 FindWithers와 앞다리 위 구간 방식이 모두 실패하고 FitToHeight로 넘어감. 이렇게 되면 입력한 cm가 머리·귀까지 포함한 전체 높이로 쓰여 강아지가 작게 보임.
  - 개선: 대체 방식으로 전체 정점 높이(98% 지점) × k를 어깨로 간주함. k는 SampleDog에서 측정한 어깨/전체 비율. 경고 로그를 남기고 UI에 "크기 추정값" 표시를 띄움.
- 머리·꼬리 제외: Head나 Tail이 없으면 퍼센타일 측정에 머리가 섞임. 앞다리가 있어도 측정값이 높게 나올 수 있으므로 같은 경고를 띄움.
- 코드로 만든 idle: 찾은 역할에만 커브를 붙임. 하나도 없으면 걷기 첫 프레임 자세로 정지.
- 그림자: 몸 아래 두 겹 블롭은 LocalBounds만 쓰므로 영향 없음. 발 블롭(현재 꺼져 있음)은 다리 끝을 못 찾으면 만들지 않음.

### 6-4. 어깨 높이 연결

- 생성 흐름에서 입력한 어깨 높이(cm)를 job에 저장함.
- 리깅 요청에는 height_meters = cm/100 × k를 보냄. k는 1일차 실험으로 정함. 실험 전 기본값은 SampleDog 측정값.
- 앱에서 로딩한 뒤 SetShoulderHeightCm(cm)를 호출해 최종 크기를 맞춤. Update에서 값 변경을 감지하고 ApplySize와 SizeChanged가 이어서 실행되며, 그림자와 이동 속도가 따라감.
- height_meters가 조금 틀려도 최종 크기는 앱이 정확히 맞춤.

### 6-5. 추후 작업 (출시 단계, 이번 범위 아님)

- 서버 프록시를 만들고 MeshyProxyClient : IMeshyClient를 구현함. 앱은 로그인 토큰만 보내고, 서버가 Meshy 키를 보관하며 사용자별 크레딧과 과금을 관리함.
- 서버가 생기면 웹훅을 받아 폴링을 대체할 수 있음.
- Blender 이식 서버와 같은 서버로 통합.
- 리깅용 이미지 단계를 다른 AI(예: Gemini API)로 바꾸는 것 검토. 1일차 2D 비교에서 품질이 같거나 나을 때만. 고려할 점:
  - 최신 이미지 모델은 무료 API 구간이 없거나 줄어드는 추세라 실제 비용 차이가 크지 않을 수 있음.
  - 무료 구간은 입력 데이터가 서비스 개선에 쓰일 수 있음. 유저의 반려견 사진이 들어가므로 개인정보 측면에서 확인 필요.
  - 바꾸면 multi-image-to-3d에 input_task_id로 바로 잇지 못하고 이미지를 다시 올려야 하며, 키와 오류 처리가 하나 더 늘어남.
  - 바꿀 수 있게 이미지 단계를 IImagePrepStep 인터페이스로 분리해 둠.

---

## 7. 아직 확인이 필요한 것

1. 1~2일차에 확인할 것:
   - V자 접힘 여부 (Meshy 클립, 앱 흐름)
   - Meshy quadruped 리그의 실제 뼈 이름 (문서에 없음), 견종마다 같은지
   - 걷기 클립 이름 (Walking?)
   - Blender 이식이 SampleDog와 체형이 다른 견종(짧은 다리, 긴 다리, 털 많은 몸)에서도 맞는지
   - 리깅용 이미지(R2)가 원본 강아지의 무늬·얼굴을 유지하는지, 리깅 결과를 실제로 개선하는지
   - image-to-image의 v2 경로와 모델별 크레딧, 어떤 ai_model이 강아지에 가장 잘 맞는지
2. 어깨 높이 → height_meters 변환:
   - quadruped에서 height_meters가 전체 높이인지, 머리·귀를 포함하는지
   - k값
   - 리깅 품질이 크기에 따라 달라지는지
3. 생성 GLB가 항상 +Z를 보는지. 아니라면 회전할 방법이 필요함 (v2 Resize에는 회전이 없음. 앱이나 Blender에서 회전한 GLB를 model_url로 보내는 방법).
4. v2 rigging check 결과가 output에 있는지 result에 있는지, v2 balance 경로 (마이그레이션 문서에서 추론한 것).
5. pose_mode(a-pose 등)를 넣으면 사족보행 모델에 도움이 되는지, 아니면 오히려 해가 되는지.
6. v2 quad 리메시 결과가 README의 quad 15k(v1)와 같은 품질인지. v2 GLB는 quad를 삼각형으로 나눠 저장함.
7. 사진 선택 방법: 실기기 갤러리를 열려면 NativeGallery(외부 플러그인)가 필요함. 추가할지 결정 필요. 그 전까지는 에디터 파일 선택 창과 persistentDataPath/input/ 폴더를 씀.
8. 텍스처가 리깅 후에도 유지되는지 (v2 리깅 출력에는 텍스처 URL이 없음. GLB에 포함되는지 확인).
9. consumed_credits 실제 합계가 41인지 1일차 로그로 확인.
10. 생성 도중 결과 URL 만료(3일)와 job 재개가 충돌하는 경우의 UX.

---

## 8. 검증 방법

- 1일차: 크레딧 사용 로그, Blender 확인 스크린샷, 3마리 × 2경로별 실기기 걷기 영상, 원본 사진과 R1·R2·Gemini 이미지를 나란히 놓은 비교 이미지, 뼈 이름 문서.
- 2일차: 3마리별 Blender 이식 결과 걷기 영상, 두 방식 비교표와 결정(Docs/rig-decision.md).
- 3~4일차: MeshyDebugWindow로 오류 상황을 하나씩 확인.
  - 잘못된 키로 401
  - 비행기 모드로 네트워크 오류와 재개
  - 앱을 강제 종료한 뒤 job.json으로 재개되는지
- 5일차: 모델을 다시 불러온 뒤 그림자, 배치, 어깨 높이(줄자 50cm 기준)가 유지되는지 확인. 매핑을 일부러 빼고 대체 방식 로그를 확인.
- 6일차: 실기기에서 사진 1장과 3장으로 처음부터 끝까지 실행. 소요 시간, 크레딧, 닮은 정도를 기록.
