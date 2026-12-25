# Meshy quadruped 리그 뼈 이름

> 12/7 A(비숑), B(닥스훈트), C(러처) 리깅 결과에서 확인. Meshy 공식 문서에는 quadruped 뼈 이름이 없음.
> 뼈 구성은 체형에 맞춰 바뀌므로, 세 마리 모두에 있는 기준점 뼈로만 매핑한다.

## 세 마리 비교

| 부위 | A 비숑 | B 닥스훈트 | C 러처 |
|---|---|---|---|
| 꼬리 | tail2 → tail4 (2개) | tail1 → tail2 → tail3 → tail_04 → tail_05 → tail4 (6개) | tail1 → tail2 → tail3 → tail4 → tail_05 → tail_06 (6개) |
| 척추 | spine2 → spine_03 → chest | spine2 → spine_03 → chest | spine2 → spine_03 → spine_04 → chest |
| 목 | neck_01 → neck1 → neck2 → head | neck1 → neck2 → head | neck_01 → neck1 → neck2 → head |
| 머리 | head만 | head + jaw_01 → jaw, ear.L/R (각 4개) | head + ear.L/R (각 4개) |
| 앞다리 | clavicle → frontLwr → frontHorselink → frontFoot → frontToe | clavicle → frontLwr → frontLeg_03 → frontFoot → frontToe | clavicle → frontUpr → frontHorselink → frontFoot → frontToe |
| 뒷다리 | rearUpr → rearLwr → rearHorselink → rearFoot → rearToe | rearUpr → rearLwr → rearHorselink → rearLeg_04 → rearFoot → rearToe | rearUpr → rearLwr → rearHorselink → rearFoot → rearToe |

공통 시작: root → hips (꼬리, 뒷다리, 척추가 hips 아래로 나뉨). 앞다리와 목은 chest 아래.

## 기준점 뼈 (세 마리 모두 있음)

`root`, `hips`, `chest`, `head`, `clavicle.L/R`, `frontToe.L/R`, `rearUpr.L/R`, `rearToe.L/R`, `tail`로 시작하는 뼈

> 12/9 수정: 12/9 파이프라인 모델(A, v2)에는 `frontFoot`이 없음 (clavicle → frontLwr → frontHorselink → frontToe). `frontFoot`, `rearFoot`은 기준점에서 제외

## 체형마다 바뀌는 뼈 (매핑에 쓰지 않음)

`frontUpr`, `frontLwr`, `frontHorselink`, `frontLeg_03`, `frontFoot`, `rearLwr`, `rearHorselink`, `rearLeg_04`, `rearFoot`, `spine_02`, `spine_03`, `spine_04`, `neck_01`, 귀·턱 뼈, 꼬리 중간 이름

## DogBoneMap 매핑 (MeshyQuadruped 프로필)

| 역할 | 찾는 방법 | 비고 |
|---|---|---|
| Chest | chest | 어깨 높이 기준 |
| Head | head | 크기 측정에서 제외 (head 아래 귀·턱 포함 전체) |
| Tail | hips 아래에서 이름이 tail로 시작하는 뼈를 순서대로 전부. 없으면 모델 전체에서 (12/22 v3i2 시험 포메는 root 아래) | 2~8개. 꼬리 흔들기는 개수에 맞춰 회전을 나눔 |
| FrontLegL / R | clavicle.L / clavicle.R | 앞다리 시작. 어깨 높이 기준점 확인 필요 |
| BackLegL / R | rearUpr.L / rearUpr.R | 뒷다리 시작 |
| 앞발 끝 L / R | frontToe.L / frontToe.R | 발 그림자용 |
| 뒷발 끝 L / R | rearToe.L / rearToe.R | 발 그림자용 |

## 12/9 파이프라인 모델 (A, v2) 추가 확인
- 꼬리 3개 (tail1 → tail2 → tail_03), 척추 spine_02 → spine2 → spine_04
- 앞다리 clavicle → frontLwr → frontHorselink → frontToe (frontFoot 없음)
- 걷기 클립 이름 `Walking` (walk 키워드 매칭), 0.67초 주기, 제자리 걷기
- 앞 방향 +Z, 메시 높이 0.50m (height_meters 0.5와 일치)
- clavicle 높이 0.206m, 등 윗면 약 0.29m → clavicle은 어깨 관절(기갑보다 아래)

## 기타
- 귀 뼈가 있는 강아지(B, C)는 나중에 idle에 귀 흔들기를 넣을 수 있음
- height_meters는 머리 꼭대기까지의 전체 높이 (0.5 요청 → A 0.494m, C 0.475m)

## 확인할 것
- clavicle 기준으로 어깨 높이 측정이 맞게 나오는지 (5일차)
- 걷기 클립 이름이 "walk" 키워드에 매칭되는지 (5일차)
