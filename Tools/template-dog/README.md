# template-dog

준비된 틀 모델에 사진 속 강아지의 무늬만 입히는 시험. Meshy Retexture **v2**, `meshy-7`, `uv_mode: preserve`, 2K를 쓴다.
앱 코드(`Assets`)와 따로 돌아가고, 결과는 `D:\MLA_results\20261231_template\`에 저장한다. Node 24와 Blender 4.4가 필요하다.

| 명령 (`node Tools\template-dog\run.mjs ...`) | 비용 | 하는 일 |
|---|---|---|
| `check` (기본값) | 무료 | 보낼 GLB를 만들고 파일, 설정, 예상 크레딧, 잔액을 보여 줌 |
| `send --test N --pay` | **10크레딧** | 시험 하나를 보내고 결과 받기, 차감과 UV 확인, 그림 교체까지 함 |
| `resume` | 무료 | 끊긴 작업을 이어서 받음 |
| `compare` | 무료 | 완료된 시험의 비교 그림을 만듦 |
| `bake --test N` | 무료 | UV가 달랐을 때만 색을 틀의 UV로 다시 구움 |
| `selftest.mjs` (따로 실행) | 무료 | 가짜 서버로 안전장치 확인 |

## 안전 규칙
- 요청은 시험마다 1번, 모두 3번, 합계 30크레딧까지. 기록은 `ledger.json`에 있고 지우면 안 된다.
- 시험 1의 `consumed_credits`가 10이고 UV 확인을 통과해야 2와 3을 보낼 수 있다.
- 응답을 못 받으면 다시 보내지 않는다. `resume`이 Meshy 작업 목록에서 찾는다.
- API 키는 루트 `.env`의 `MESHY_API_KEY`에서 읽고 출력하지 않는다.
- Meshy는 결과를 3일만 보관하므로 끊겼으면 그 안에 `resume`을 실행한다.

## 결과
- `testN_*/walking.glb`: Unity `Tools/Dog/GLB 골라 불러오기...`로 여는 모델
- `testN_*/walking_nonormal.glb`: 틀의 털 결(노멀)을 끈 것 (시험 2, 3)
- `test1_song/walking_emissive.glb`: SampleDog의 발광 설정을 그대로 둔 것. `walking.glb`는 비교 대상과 조건을 맞추려고 발광을 껐다.
- `compare/testN_compare.png`, `testN_face.png`: 이름표가 있는 비교와 얼굴 확대
- `blind_AB/questionN.png`: 다른 사람에게 보여 줄 A/B 그림
- `blind_answer/answers.json`: A/B 정답. 물어본 뒤에 연다.
