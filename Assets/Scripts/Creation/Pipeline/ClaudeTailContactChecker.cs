#if UNITY_EDITOR || ANTHROPIC_DIRECT_CLIENT // 에디터 + 폰 개발 빌드만 (출시 빌드에는 이 코드가 없음. 빌드 가드가 확인). 출시 단계에서는 서버 프록시로 옮김 (Docs/day6-plan.md 3장)
// 키: 에디터는 프로젝트 루트 .env, 기기 개발 빌드는 persistentDataPath/anthropic.local.json (adb push). APK 안에는 절대 두지 않음.
// 6일차: Claude Haiku 5.5로 꼬리 붙음 판단. 정면·옆·뒤 이미지를 한 요청에 보내고 JSON {touching, reason}으로 받음.
// 유료 호출: 이 클래스를 만들기만 해서는 호출하지 않음. CheckAsync를 부를 때만 1회 요청 (자동 재시도 없음).
// 12/23: 모델을 고를 수 있음 (Haiku 5.5 기본, Sonnet 5.5는 시험 창의 tc-v5·tc-v5s에서만). 파이프라인은 모델을 넘기지 않으므로 항상 DefaultModel.
// 모델·가격 출처 (12/16 확인): https://platform.claude.com/docs/en/models/haiku-5-5/overview , (12/23 확인) .../models/sonnet-5-5/overview
// 요청 형식 출처: https://platform.claude.com/docs/en/build-with-claude/structured-outputs , .../build-with-claude/vision
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;
using Debug = UnityEngine.Debug;

namespace MyLittleAngel.Creation.Pipeline
{
    /// <summary>판단 실패 (키 없음, HTTP 오류, 거절, 형식 오류). 파이프라인은 이 예외를 기록하고 수정 없이 진행</summary>
    public sealed class TailCheckException : Exception
    {
        public readonly int Status;
        public TailCheckException(string message, int status = 0) : base(message) => Status = status;
    }

    /// <summary>1회 판단의 상세 (시험 도구용): 결과 + 실제 토큰·비용</summary>
    public sealed class TailCheckOutcome
    {
        public TailContactResult Result;
        public long InputTokens, OutputTokens;
        public double CostUsd;
        public string StopReason;
        public string RawText;
        public double Seconds;
        /// <summary>tc-v4 관찰 칸 (판단 전에 먼저 적게 한 것). 다른 버전은 null</summary>
        public string TailTip, BelowTip;
    }

    public sealed class ClaudeTailContactChecker : ITailContactChecker
    {
        // ---------- 모델·가격 (공식 문서 값, Haiku 12/16, Sonnet 12/23) ----------
        public const string ModelHaiku = "claude-haiku-5-5", ModelSonnet = "claude-sonnet-5-5";
        /// <summary>파이프라인(실제 모드)과 모델을 안 고른 호출이 쓰는 모델. Sonnet 시험 결과를 보고 정하기 전까지 Haiku</summary>
        public const string DefaultModel = ModelHaiku;
        public static readonly string[] Models = { ModelHaiku, ModelSonnet };
        public const string ApiUrl = "https://api.anthropic.com/v1/messages";
        public const string ApiVersion = "2026-10-21";
        public const string KeyName = "ANTHROPIC_API_KEY";
        /// <summary>$ / 1M 토큰. Haiku는 프롬프트 10만 토큰 이하 구간 (판단 1회는 수천 토큰)</summary>
        public static (double Input, double Output) UsdPerMTok(string model) => model switch
        {
            ModelHaiku => (0.10, 0.50),
            ModelSonnet => (2.00, 10.00),
            _ => throw new ArgumentException($"모르는 모델: {model}"),
        };
        /// <summary>화면용 짧은 이름</summary>
        public static string ModelLabel(string model) => model switch
        {
            ModelHaiku => "Haiku 5.5",
            ModelSonnet => "Sonnet 5.5",
            _ => model,
        };
        /// <summary>두 모델 모두 medium으로 명시 (문서 기본값은 Haiku 5.5 medium, Sonnet 5.5 high). 모델만 바꿔 비교하려는 것</summary>
        public const string Effort = "medium";
        /// <summary>생각(adaptive thinking) + JSON 답이 들어갈 여유. Sonnet은 생각이 길어져 잘리지 않게 더 크게 (과금은 실제로 쓴 토큰만)</summary>
        public static int MaxTokensOf(string model) => model == ModelSonnet ? 8192 : 4096;
        public const int TimeoutSec = 120;

        // ---------- 판단 프롬프트 (원문은 Docs/day6-plan.md에도 있음. 바꾸면 새 버전으로 추가하고 문서도 같이. 예전 버전은 지우지 않음) ----------
        public const string PromptV1 = "tc-v1", PromptV2 = "tc-v2", PromptV3 = "tc-v3", PromptV4 = "tc-v4", PromptV5 = "tc-v5", PromptV5s = "tc-v5s";
        public static readonly string[] PromptVersions = { PromptV1, PromptV2, PromptV3, PromptV4, PromptV5, PromptV5s };
        /// <summary>12/16 확정: tc-v1 (1·2차 시험 모두 놓침 0, 헛경보 4. tc-v2는 채택 기준 미통과). 실제 모드가 이 값을 씀.
        /// tc-v3(12/22)는 14세트 재시험 뒤 채택 여부를 정함 (Docs/day6-plan.md)</summary>
        public const string DefaultPromptVersion = PromptV1;

        // tc-v1 (12/16 1차 시험: 놓침 0, 헛경보 4 — 뒤 이미지에서 겹쳐 보이는 꼬리를 닿음으로 셈)
        public const string SystemPrompt =
"You inspect reference images of a dog before they are turned into a rigged 3D model. " +
"Report only one defect: whether the tail touches the body. Ignore everything else (style, colors, anatomy, background).";

        public const string QuestionPrompt =
@"The images above show the same dog from different angles (front, side, back; the order may vary).

Question: in any of the images, does the tail, or any hair or fur of the tail, touch or lie on the dog's back, hips or hind legs?

- touching = true if, in at least one image, some part of the tail (including its long fur or plume) has no visible background between it and the back, hips or hind legs.
- touching = false if, in every image where the tail is visible, the background is clearly visible between the whole tail, fur included, and the body.
- The base of the tail, where it grows out of the body, does not count as touching.
- If the tail is hidden behind the body in one image, judge from the images where it is visible.

reason: one short sentence in Korean that names the image and the part, for example ""옆 이미지에서 꼬리 털 끝이 엉덩이에 닿음"" or ""모든 이미지에서 꼬리와 등 사이에 틈이 보임"".";

        // tc-v2: 옆 이미지로만 닿음 판단, 정면·뒤의 겹침은 닿음 아님, 틈이 확실하지 않으면 닿음 (놓침이 헛경보보다 비쌈)
        public const string SystemPromptV2 =
"You inspect reference images of a dog before they are turned into a rigged 3D model. " +
"Report only one defect: whether the tail physically touches the body. Ignore everything else (style, colors, anatomy, background).";

        public const string QuestionPromptV2 =
@"The images above show the same dog from different angles: one side view (profile) and front or back views.

Question: does the tail, or any hair or fur of the tail, physically touch or lie on the dog's back, hips or hind legs?

How to judge:
- Judge contact from the side view only. The image labeled ""side view"" is the side view; if no image is labeled, use the image that shows the dog in profile.
- In the front and back views the tail is in front of or behind the body, so it naturally overlaps the back or hips in the picture. This overlap is normal and is NOT touching. Use the front and back views only to understand the tail's shape.
- touching = false only if, in the side view, the background is clearly visible between the whole tail, including its long fur and fur tips, and the outline of the back and hips.
- touching = true if, in the side view, any part of the tail or its fur meets or lies on the outline of the back, hips or hind legs with no background between them.
- If the gap in the side view is not clearly visible (very thin, hidden by fur, or you are unsure), answer touching = true.
- The base of the tail, where it grows out of the body, does not count as touching.

reason: one short sentence in Korean about the side view, for example ""옆 이미지에서 꼬리 털 끝이 엉덩이 윤곽에 닿음"" or ""옆 이미지에서 꼬리 전체와 등 사이에 틈이 분명히 보임"".";

        // tc-v3 (12/22): 옆 이미지로만 판단(tc-v2와 같음) + 뒤·정면 겹침은 배경이 안 보여도 닿음 아님 + 말려서 등 위에 떠 있어도 틈이 보이면 안 닿음
        //   + 꼬리 뿌리 구간(꼬리 굵기 한 개 정도)을 정해 그 밖에만 "모르겠으면 닿음" 적용 (tc-v2 헛경보 원인: 뿌리를 불확실로 셈)
        public const string SystemPromptV3 = SystemPromptV2;

        public const string QuestionPromptV3 =
@"The images above show the same dog from different angles: one side view (profile) and front or back views.

Question: in 3D, does the tail, or any hair or fur of the tail, physically touch or rest on the dog's back, hips or hind legs?

How to judge:
- Judge contact from the side view only. The image labeled ""side view"" is the side view; if no image is labeled, use the image that shows the dog in profile.
- Ignore the front and back views for contact. In those views the tail is in front of or behind the body, so it overlaps the back or hips in the picture even when there is space between them in 3D. This overlap is NOT touching, even if no background is visible between the tail and the body in those views. Use them only to understand the tail's shape.
- The tail base is the part of the tail where it grows out of the body, up to about one tail-width away from the hips. The tail base is always attached to the body: never count it as touching, and do not let it make you unsure.
- touching = false if, in the side view, background is visible between the rest of the tail (everything beyond the base, including its fur and fur tips) and the outline of the back and hips. A curled or raised tail that floats above the back with background visible under it is NOT touching, even if the gap is small.
- touching = true if, in the side view, any part of the tail beyond the base, or its fur, meets, rests on or merges into the outline of the back, hips or hind legs with no background between them.
- If, beyond the base, you cannot tell whether there is background between the tail and the body (for example the tail fur and the body fur blend together), answer touching = true.

reason: one short sentence in Korean about the side view that names the part, for example ""옆 이미지에서 꼬리 끝 털이 등 윤곽에 얹혀 있음"" or ""옆 이미지에서 말린 꼬리가 등 위에 떠 있고 뿌리 밖으로는 틈이 보임"".";

        // tc-v4 (12/22): tc-v3에서 옆 이미지만 보기·정면/뒤 겹침 무시·꼬리 뿌리 문장은 유지.
        //   빼기: "말려서 떠 있는 꼬리는 틈이 작아도 안 닿음"과 그 예시, reason 예문 전부 (tc-v3 놓침 b402·f865는 예문을 그대로 베낌).
        //   더하기: 고리 안쪽 배경은 틈 아님, 꼬리 끝·늘어진 털이 윤곽에 얹히면 닿음, 실처럼 가는 틈은 닿음(3dda),
        //   답 스키마에 관찰 칸(tail_tip, below_tip)을 touching 앞에 두어 먼저 적게 함
        public const string SystemPromptV4 = SystemPromptV2;

        public const string QuestionPromptV4 =
@"The images above show the same dog from different angles: one side view (profile) and front or back views.

Question: in 3D, does the tail, or any hair or fur of the tail, physically touch or rest on the dog's back, hips or hind legs?

How to judge:
- Judge contact from the side view only. The image labeled ""side view"" is the side view; if no image is labeled, use the image that shows the dog in profile.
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
4. reason: one short sentence in Korean about the side view that names the part of the tail your answer is based on.";

        // tc-v5 (12/22 밤): 곧은 꼬리 재생성본(v3i5) 전용. 닿음 하나가 아니라 두 질문으로 통과/실패.
        //   질문 1: 앞모습(얼굴이 카메라를 보는 이미지)에 꼬리가 보이면 실패 (v3i5는 꼬리가 몸 뒤에 가려 안 보이는 것이 정상).
        //   질문 2: 옆모습(가장 넓은 이미지)에서 뿌리 밖 꼬리가 처지거나 올라가 엉덩이·등·뒷다리에 닿으면 실패.
        //     12/22 밤 수정 (10세트×3회 헛경보 7/18, 사용자 결정): 뿌리 구간 = 꼬리 길이 약 1/3 (좁은 쐐기 틈은 정상),
        //     그 밖에서 꼬리 아래 털이 몸 털과 한 덩어리로 이어지면 닿음, 좁아도 배경이 보이면 안 닿음.
        //     "실 같은 틈도 닿음"·"모르겠으면 닿음"은 뺌 (tc-v1~v4는 그대로). 관찰 칸은 뿌리 밖 꼬리 아래 배경 구간을 먼저 적게 함.
        //   질문 3 (12/22 밤 추가, 사용자 결정): 옆모습에서 꼬리 뿌리가 엉덩이 맨 끝(척추 끝)에서 나오는가. 등 중간·허리에서 솟아나면 실패
        //     (포메 실제 job b907 재생성본: 등 중간에서 솟은 꼬리를 질문 1·2가 통과시킴). 관찰 칸 tail_base_note를 먼저. 셋 중 하나라도 실패면 실패.
        //   뒷모습의 엉덩이 위 동그란 털 뭉치(뒤로 뻗은 꼬리)는 정상. 이미지 순서는 바뀔 수 있어 얼굴·폭으로 찾게 함.
        //   관찰 두 칸을 먼저 적게 하고, reason 예문은 넣지 않음 (tc-v3 예문 베낌).
        public const string SystemPromptV5 =
"You inspect reference images of a dog before they are turned into a rigged 3D model. " +
"The dog was drawn with its tail extending straight backward. Report only whether the tail is drawn correctly for that. " +
"Ignore everything else (style, colors, fur texture, anatomy, background).";

        public const string QuestionPromptV5 =
@"The images above show the same dog from three angles: front, side and back. The order of the images may vary.

Find the views first:
- The front view is the image in which the dog's face looks toward the camera, with both eyes visible.
- The side view is the image that shows the dog in profile. It is the widest image. If an image is labeled ""side view"", that is the side view.
- The remaining image is the back view.

The tail was meant to extend straight backward from its base, level with the back.

Question 1 (front view): is the tail, or any fur of the tail, visible in the front view?
- Because the tail points straight backward, it should be hidden behind the body in the front view. A hidden tail is correct.
- front_tail_visible = true if the tail or its fur is visible beside the body, between the legs, or above the head in the front view.
- A small tip showing just above the outline of the back, directly behind the body, does not count as visible.

Question 2 (side view): beyond its base section, does the tail or its fur droop down or rise up so that it joins the hips, back or hind legs?
- The base section is the first third of the tail's length, measured from where the tail grows out of the body. The base section is attached to the body, and when a straight tail is lifted slightly, a narrow wedge-shaped gap above or below the base is normal. Never count anything in the base section as touching, whether the gap there is narrow or missing.
- Beyond the base section, look at the underside of the tail and its hanging fur.
- tail_touching_body = true if, beyond the base section, the fur on the underside of the tail runs into the fur of the hips, back or hind legs so that they look like one connected mass, with no background between them.
- tail_touching_body = false if background can be seen between the tail beyond the base section and the body, even where that gap is narrow.

Question 3 (side view): does the tail grow out of the very end of the back, at the top of the hips (the base of the spine)?
- In the side view, find the rear end of the body: the back of the hips, above the hind legs. The tail should start there, at the last part of the back line.
- tail_base_misplaced = true if the tail grows out of the middle of the back or the waist, clearly in front of the rear end of the hips, so that part of the back line continues behind the tail base.
- tail_base_misplaced = false if the tail starts at the rear end of the back, at the top of the hips.

Back view: a round tuft of fur seen above the hips in the back view is the tail pointing straight back toward the camera. This is normal. Do not use the back view to answer any question.

pass = true only if front_tail_visible is false, tail_touching_body is false and tail_base_misplaced is false. If any of the three is true, pass = false.

Look at the front view and the side view first, then fill the fields in this order:
1. front_tail_visible_note: one short sentence in Korean saying whether the tail appears in the front view and, if so, where.
2. tail_base_note: one short sentence in Korean saying where on the body the tail grows out in the side view (for example, how far it is from the rear end of the hips).
3. side_tail_note: one or two short sentences in Korean. First say from where to where along the tail, beyond the base section, background can be seen below the tail (or that none can be seen), then say which way the tail points in the side view.
4. front_tail_visible: your answer to question 1.
5. tail_touching_body: your answer to question 2.
6. tail_base_misplaced: your answer to question 3.
7. pass: following the rule above.
8. reason: one short sentence in Korean naming the view and the part of the tail your answer is based on.";

        // tc-v5s (12/23, 시험 창 전용. 파이프라인은 TailCheckers.StraightPromptVersion = tc-v5 그대로): tc-v5에서 질문 3과 tail_base_note만 바꿈.
        //   뿌리 = 꼬리 윗선이 등선에서 갈라져 올라가기 시작하는 지점 (아랫선이 몸에 닿는 지점이 아님). 엉덩이 맨 끝보다 앞(등 쪽)이면 실패.
        //   이유: b907/fix는 두꺼운 꼬리의 아랫선이 엉덩이 끝 근처라 Haiku·Sonnet 모두 "엉덩이 끝"으로 봄.
        //   결과 (12/23, Sonnet 5.5): b907/fix를 질문 3으로 6번 모두 놓침 → 뿌리 위치는 코드로 잼 (TailBaseSilhouette). 이 버전은 시험 창에만 남겨 둠
        //   꼬리가 등과 같은 높이라 윗선이 올라가지 않는 경우(통과 세트 일부)는 갈라지는 지점이 없으므로 엉덩이 끝을 지나는 지점으로 정해 둠
        public const string QuestionPromptV5s =
@"The images above show the same dog from three angles: front, side and back. The order of the images may vary.

Find the views first:
- The front view is the image in which the dog's face looks toward the camera, with both eyes visible.
- The side view is the image that shows the dog in profile. It is the widest image. If an image is labeled ""side view"", that is the side view.
- The remaining image is the back view.

The tail was meant to extend straight backward from its base, level with the back.

Question 1 (front view): is the tail, or any fur of the tail, visible in the front view?
- Because the tail points straight backward, it should be hidden behind the body in the front view. A hidden tail is correct.
- front_tail_visible = true if the tail or its fur is visible beside the body, between the legs, or above the head in the front view.
- A small tip showing just above the outline of the back, directly behind the body, does not count as visible.

Question 2 (side view): beyond its base section, does the tail or its fur droop down or rise up so that it joins the hips, back or hind legs?
- The base section is the first third of the tail's length, measured from where the tail grows out of the body. The base section is attached to the body, and when a straight tail is lifted slightly, a narrow wedge-shaped gap above or below the base is normal. Never count anything in the base section as touching, whether the gap there is narrow or missing.
- Beyond the base section, look at the underside of the tail and its hanging fur.
- tail_touching_body = true if, beyond the base section, the fur on the underside of the tail runs into the fur of the hips, back or hind legs so that they look like one connected mass, with no background between them.
- tail_touching_body = false if background can be seen between the tail beyond the base section and the body, even where that gap is narrow.

Question 3 (side view): does the tail start at the very end of the hips?
- For this question, the tail base is the point where the TOP edge of the tail separates from the line of the back and starts to rise. It is not the point where the bottom edge of the tail meets the body.
- Find that point by following the line of the back from the shoulders toward the rear until the top edge of the tail starts to rise from it. If the top edge of the tail stays level with the back and never rises, use the point where the tail passes the rear end of the hips.
- The rear end of the hips is the end of the rounded outline of the hips, above the hind legs.
- tail_base_misplaced = true if the tail base is in front of the rear end of the hips, that is, on the back.
- tail_base_misplaced = false if the tail base is at the rear end of the hips.

Back view: a round tuft of fur seen above the hips in the back view is the tail pointing straight back toward the camera. This is normal. Do not use the back view to answer any question.

pass = true only if front_tail_visible is false, tail_touching_body is false and tail_base_misplaced is false. If any of the three is true, pass = false.

Look at the front view and the side view first, then fill the fields in this order:
1. front_tail_visible_note: one short sentence in Korean saying whether the tail appears in the front view and, if so, where.
2. tail_base_note: one or two short sentences in Korean. First say where on the body the top edge of the tail separates from the line of the back in the side view, then say how far that point is from the rear end of the hips.
3. side_tail_note: one or two short sentences in Korean. First say from where to where along the tail, beyond the base section, background can be seen below the tail (or that none can be seen), then say which way the tail points in the side view.
4. front_tail_visible: your answer to question 1.
5. tail_touching_body: your answer to question 2.
6. tail_base_misplaced: your answer to question 3.
7. pass: following the rule above.
8. reason: one short sentence in Korean naming the view and the part of the tail your answer is based on.";

        /// <summary>시험 창 설명 한 줄</summary>
        public static string Describe(string version) => version switch
        {
            PromptV5 => "tc-v5 (곧은 꼬리 재생성본 전용): 앞모습(얼굴)에 꼬리가 보이면 실패, 옆모습(가장 넓은 이미지)에서 뿌리 구간(꼬리 길이 1/3) 밖 꼬리 아래 털이 몸 털과 한 덩어리면 실패 (좁아도 배경이 보이면 통과). 옆모습에서 꼬리 뿌리가 엉덩이 끝이 아니라 등 중간·허리에서 나오면 실패. 뒷모습 털 뭉치는 정상. 관찰 3칸 먼저, 셋 중 하나라도 실패면 실패",
            PromptV5s => "tc-v5s (시험용, 파이프라인은 안 씀): tc-v5에서 질문 3만 바꿈. 꼬리 뿌리 = 옆모습에서 꼬리 윗선이 등선에서 갈라져 올라가기 시작하는 지점 (아랫선이 몸에 닿는 지점 아님). 그 지점이 엉덩이 맨 끝보다 앞(등 쪽)이면 실패. 관찰 칸에 그 지점을 먼저 적게 함",
            PromptV4 => "tc-v4: tc-v3에서 '떠 있는 말린 꼬리는 안 닿음'과 예문을 빼고, 고리 안 배경은 틈 아님·꼬리 끝/늘어진 털이 얹히면 닿음·실 같은 틈도 닿음. 관찰(tail_tip, below_tip)을 먼저 적게 함",
            PromptV1 => "tc-v1 (기본값): 어느 이미지든 꼬리와 몸 사이에 배경이 안 보이면 닿음. 뒤 이미지 겹침을 닿음으로 세는 헛경보가 있음",
            PromptV2 => "tc-v2 (채택 안 함): 옆 이미지로만 판단, 정면·뒤 겹침은 닿음 아님, 틈이 확실하지 않으면 닿음",
            PromptV3 => "tc-v3: 옆 이미지로만 판단, 정면·뒤 겹침은 무시, 말린 꼬리가 떠 있어도 틈이 보이면 안 닿음, 꼬리 뿌리는 제외하고 그 밖만 '모르겠으면 닿음'",
            _ => version,
        };

        /// <summary>이 버전이 가로가 제일 넓은 이미지에 side view 이름표를 붙이는지</summary>
        public static bool UsesSideLabel(string version) => version == PromptV2 || version == PromptV3 || version == PromptV4 || IsStraightCheck(version);

        /// <summary>판단 전에 관찰 칸을 먼저 채우게 하는 버전 (tc-v4 스키마)</summary>
        public static bool UsesObservation(string version) => version == PromptV4;

        /// <summary>곧은 꼬리 검사 (답이 닿음이 아니라 통과/실패, 두 질문·관찰 2칸). 정답표도 "통과/실패"</summary>
        public static bool IsStraightCheck(string version) => version == PromptV5 || version == PromptV5s;

        static (string System, string Question) PromptsOf(string version) => version switch
        {
            PromptV2 => (SystemPromptV2, QuestionPromptV2),
            PromptV3 => (SystemPromptV3, QuestionPromptV3),
            PromptV4 => (SystemPromptV4, QuestionPromptV4),
            PromptV5 => (SystemPromptV5, QuestionPromptV5),
            PromptV5s => (SystemPromptV5, QuestionPromptV5s),
            _ => (SystemPrompt, QuestionPrompt),
        };

        static JObject SchemaOf(string version) =>
            IsStraightCheck(version) ? OutputSchemaV5 : UsesObservation(version) ? OutputSchemaV4 : OutputSchema;


        static readonly JObject OutputSchema = JObject.Parse(@"{
  ""type"": ""object"",
  ""properties"": {
    ""touching"": { ""type"": ""boolean"" },
    ""reason"": { ""type"": ""string"" }
  },
  ""required"": [""touching"", ""reason""],
  ""additionalProperties"": false
}");

        /// <summary>tc-v4: 관찰 두 칸을 touching 앞에 둠 (스키마 순서대로 채우게 하려는 것. 결과 원문 RawText로 순서를 확인)</summary>
        static readonly JObject OutputSchemaV4 = JObject.Parse(@"{
  ""type"": ""object"",
  ""properties"": {
    ""tail_tip"": { ""type"": ""string"" },
    ""below_tip"": { ""type"": ""string"" },
    ""touching"": { ""type"": ""boolean"" },
    ""reason"": { ""type"": ""string"" }
  },
  ""required"": [""tail_tip"", ""below_tip"", ""touching"", ""reason""],
  ""additionalProperties"": false
}");

        /// <summary>tc-v5: 관찰 두 칸 → 두 질문 답 → pass → reason 순서</summary>
        static readonly JObject OutputSchemaV5 = JObject.Parse(@"{
  ""type"": ""object"",
  ""properties"": {
    ""front_tail_visible_note"": { ""type"": ""string"" },
    ""tail_base_note"": { ""type"": ""string"" },
    ""side_tail_note"": { ""type"": ""string"" },
    ""front_tail_visible"": { ""type"": ""boolean"" },
    ""tail_touching_body"": { ""type"": ""boolean"" },
    ""tail_base_misplaced"": { ""type"": ""boolean"" },
    ""pass"": { ""type"": ""boolean"" },
    ""reason"": { ""type"": ""string"" }
  },
  ""required"": [""front_tail_visible_note"", ""tail_base_note"", ""side_tail_note"", ""front_tail_visible"", ""tail_touching_body"", ""tail_base_misplaced"", ""pass"", ""reason""],
  ""additionalProperties"": false
}");

        public readonly string PromptVersion;
        public readonly string Model;

        public ClaudeTailContactChecker(string promptVersion = DefaultPromptVersion, string model = DefaultModel)
        {
            if (Array.IndexOf(PromptVersions, promptVersion) < 0)
                throw new ArgumentException($"모르는 프롬프트 버전: {promptVersion}");
            if (Array.IndexOf(Models, model) < 0)
                throw new ArgumentException($"모르는 모델: {model}");
            PromptVersion = promptVersion;
            Model = model;
        }

        /// <summary>job 기록용 (예: claude-haiku-5-5/tc-v2)</summary>
        public string Name => $"{Model}/{PromptVersion}";

        /// <summary>요청·응답 한 줄 로그 (키와 이미지 데이터는 남기지 않음)</summary>
        public bool Verbose = true;

        // ---------- 키 ----------

        public const string DeviceKeyFileName = "anthropic.local.json";

        public static string EnvPath => Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".env"));

        /// <summary>기기 개발 빌드의 키 파일 {"ANTHROPIC_API_KEY":"..."} (meshy.local.json과 같은 폴더)</summary>
        public static string DeviceKeyPath => Path.Combine(Application.persistentDataPath, DeviceKeyFileName);

        /// <summary>이 빌드가 키를 읽는 곳 (화면·로그용)</summary>
        public static string KeySourceLabel =>
#if UNITY_EDITOR
            ".env 키";
#else
            $"키 파일 {DeviceKeyFileName}";
#endif

        /// <summary>키 읽기. 에디터: 루트 .env의 ANTHROPIC_API_KEY. 기기: anthropic.local.json. 호출하지 않고 있는지만 확인할 때도 씀</summary>
        public static bool TryGetKey(out string key, out string error)
        {
#if UNITY_EDITOR
            return TryReadEnv(out key, out error);
#else
            return TryReadDeviceFile(out key, out error);
#endif
        }

#if !UNITY_EDITOR
        static bool TryReadDeviceFile(out string key, out string error)
        {
            key = null;
            var path = DeviceKeyPath;
            if (!File.Exists(path))
            {
                error = $"API 키 없음: {path} 파일이 없습니다. adb push로 {{\"{KeyName}\":\"...\"}} 파일을 넣어 주세요.";
                return false;
            }
            try
            {
                var o = JObject.Parse(File.ReadAllText(path).TrimStart('﻿'));
                key = ((string)o[KeyName])?.Trim().Trim('"', '\'').Trim();
            }
            catch (Exception e)
            {
                // 메시지에 파일 내용(키)을 넣지 않음
                error = $"API 키 파일 읽기 실패: {path} ({e.GetType().Name})";
                return false;
            }
            if (string.IsNullOrEmpty(key))
            {
                error = $"API 키 없음: {path}에 {KeyName}가 없거나 비어 있습니다.";
                return false;
            }
            error = null;
            return true;
        }
#endif

        static bool TryReadEnv(out string key, out string error)
        {
            key = null;
            var path = EnvPath;
            if (!File.Exists(path))
            {
                error = $"API 키 없음: 프로젝트 루트 .env 파일이 없습니다 ({path}). .env에 {KeyName}=... 한 줄을 넣어 주세요 (커밋하지 않음).";
                return false;
            }
            var re = new Regex(@"^\s*" + KeyName + @"\s*=\s*(.*)\s*$");
            foreach (var raw in File.ReadAllLines(path))
            {
                var m = re.Match(raw.TrimStart('﻿'));
                if (!m.Success) continue;
                key = m.Groups[1].Value.Trim().Trim('"', '\'').Trim();
                break;
            }
            if (string.IsNullOrEmpty(key))
            {
                error = $"API 키 없음: .env에 {KeyName}가 없거나 비어 있습니다 ({path}). {KeyName}=... 한 줄을 넣어 주세요.";
                return false;
            }
            error = null;
            return true;
        }

        // ---------- 판단 ----------

        public async Task<TailContactResult> CheckAsync(IReadOnlyList<string> imagePaths, CancellationToken ct = default)
            => (await CheckDetailedAsync(imagePaths, ct)).Result;

        /// <summary>유료 호출 1회. 실패하면 TailCheckException</summary>
        public async Task<TailCheckOutcome> CheckDetailedAsync(IReadOnlyList<string> imagePaths, CancellationToken ct = default)
        {
            if (imagePaths == null || imagePaths.Count == 0) throw new TailCheckException("이미지가 없습니다.");
            if (!TryGetKey(out var key, out var keyError)) throw new TailCheckException(keyError, 401);

            var body = BuildRequest(imagePaths);
            var payload = Encoding.UTF8.GetBytes(body.ToString(Formatting.None));

            var sw = Stopwatch.StartNew();
            using var req = new UnityWebRequest(ApiUrl, "POST");
            req.uploadHandler = new UploadHandlerRaw(payload) { contentType = "application/json" };
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("x-api-key", key);
            req.SetRequestHeader("anthropic-version", ApiVersion);
            req.timeout = TimeoutSec;

            if (Verbose) Debug.Log($"[TailCheck] POST {Model} 이미지 {imagePaths.Count}장 ({payload.Length / 1024}KB), 프롬프트 {PromptVersion}");
            using (ct.Register(() => { try { req.Abort(); } catch { /* 이미 끝남 */ } }))
                await req.SendWebRequest();
            ct.ThrowIfCancellationRequested();

            var status = (int)req.responseCode;
            var text = req.downloadHandler?.text;
            if (req.result == UnityWebRequest.Result.ConnectionError || status == 0)
                throw new TailCheckException($"전송 오류: {req.error}");
            if (status < 200 || status >= 300)
                throw new TailCheckException(DescribeHttpError(status, text), status);

            var outcome = ParseResponse(text, Model, IsStraightCheck(PromptVersion));
            outcome.Seconds = sw.Elapsed.TotalSeconds;
            if (Verbose)
                Debug.Log($"[TailCheck] → {outcome.Result} (입력 {outcome.InputTokens}, 출력 {outcome.OutputTokens}토큰, ${outcome.CostUsd:0.00000}, {outcome.Seconds:0.0}s)");
            return outcome;
        }

        JObject BuildRequest(IReadOnlyList<string> imagePaths)
        {
            var (systemPrompt, questionPrompt) = PromptsOf(PromptVersion);
            int side = -1;
            if (UsesSideLabel(PromptVersion))
            {
                side = FindSideView(imagePaths, out var why);
                if (side < 0) Debug.LogWarning($"[TailCheck] 옆 이미지 이름표 없이 보냄: {why}");
                else if (Verbose) Debug.Log($"[TailCheck] 옆 이미지 = Image {side + 1} ({Path.GetFileName(imagePaths[side])}), {why}");
            }

            var content = new JArray();
            for (int i = 0; i < imagePaths.Count; i++)
            {
                var path = imagePaths[i];
                if (!File.Exists(path)) throw new TailCheckException($"이미지 파일 없음: {path}");
                // 이미지마다 앞에 이름표 (vision 문서: 여러 장일 때 Image 1:, Image 2: 로 구분). tc-v2·v3는 옆 이미지를 구분할 수 있을 때 view도 적음
                var label = side < 0 ? $"Image {i + 1}:" : i == side ? $"Image {i + 1} (side view):" : $"Image {i + 1} (front or back view):";
                content.Add(new JObject { ["type"] = "text", ["text"] = label });
                content.Add(new JObject
                {
                    ["type"] = "image",
                    ["source"] = new JObject
                    {
                        ["type"] = "base64",
                        ["media_type"] = MediaType(path),
                        ["data"] = Convert.ToBase64String(File.ReadAllBytes(path)),
                    },
                });
            }
            content.Add(new JObject { ["type"] = "text", ["text"] = questionPrompt });

            // temperature·top_p·top_k는 보내지 않음 (Haiku 5.5 문서: Omit, Sonnet 5.5는 400). thinking은 기본 adaptive
            return new JObject
            {
                ["model"] = Model,
                ["max_tokens"] = MaxTokensOf(Model),
                ["system"] = systemPrompt,
                ["messages"] = new JArray { new JObject { ["role"] = "user", ["content"] = content } },
                ["output_config"] = new JObject
                {
                    ["effort"] = Effort,
                    ["format"] = new JObject { ["type"] = "json_schema", ["schema"] = SchemaOf(PromptVersion).DeepClone() },
                },
            };
        }

        /// <summary>가로가 제일 넓은 이미지를 옆 이미지로 (못 찾으면 -1). 규칙은 TailSideView.Find (뿌리 위치 측정과 같이 씀)</summary>
        public static int FindSideView(IReadOnlyList<string> imagePaths, out string why) => TailSideView.Find(imagePaths, out why);

        /// <param name="straight">tc-v5 답 (pass·두 질문·관찰 칸). 아니면 touching</param>
        static TailCheckOutcome ParseResponse(string text, string model, bool straight = false)
        {
            JObject o;
            try { o = JObject.Parse(text); }
            catch (Exception e) { throw new TailCheckException($"응답이 JSON이 아님: {e.Message}"); }

            var outcome = new TailCheckOutcome
            {
                StopReason = (string)o["stop_reason"],
                InputTokens = (long?)o["usage"]?["input_tokens"] ?? 0,
                OutputTokens = (long?)o["usage"]?["output_tokens"] ?? 0,
            };
            outcome.CostUsd = Cost(model, outcome.InputTokens, outcome.OutputTokens);

            // 답 텍스트 (thinking 블록은 건너뜀)
            var sb = new StringBuilder();
            foreach (var block in o["content"] as JArray ?? new JArray())
                if ((string)block["type"] == "text") sb.Append((string)block["text"]);
            outcome.RawText = sb.ToString();

            if (outcome.StopReason == "refusal")
                throw new TailCheckException($"모델이 답을 거절함 (refusal, {(string)o["stop_details"]?["category"] ?? "분류 없음"})");
            if (outcome.StopReason == "max_tokens")
                throw new TailCheckException($"답이 max_tokens({MaxTokensOf(model)})에서 잘림");

            JObject answer;
            try { answer = JObject.Parse(outcome.RawText); }
            catch (Exception e) { throw new TailCheckException($"답이 JSON이 아님 ({e.Message}): {Truncate(outcome.RawText, 200)}"); }
            if (straight)
            {
                foreach (var k in new[] { "pass", "front_tail_visible", "tail_touching_body", "tail_base_misplaced" })
                    if (answer[k]?.Type != JTokenType.Boolean)
                        throw new TailCheckException($"답에 {k}(true/false)가 없음: {Truncate(outcome.RawText, 200)}");
                var modelPass = (bool)answer["pass"];
                bool front = (bool)answer["front_tail_visible"], touch = (bool)answer["tail_touching_body"], misplaced = (bool)answer["tail_base_misplaced"];
                bool questionsPass = !front && !touch && !misplaced;
                // 12/22 밤: 세 질문 중 하나라도 실패면 실패 (사용자 결정). 모델 pass가 세 답과 어긋나면 경고하고,
                // 질문 쪽이 실패인데 pass=true로 적었으면 실패로 둠 (붙음·뿌리 문제를 놓치지 않게). 반대(질문은 통과, pass=false)는 모델 pass를 따름
                var pass = modelPass && questionsPass;
                if (modelPass != questionsPass)
                    Debug.LogWarning($"[TailCheck] tc-v5 pass({modelPass})가 세 질문 답과 맞지 않음 → {(pass ? "통과" : "실패")}로 둠: {Truncate(outcome.RawText, 200)}");
                outcome.Result = new TailContactResult
                {
                    Pass = pass,
                    Touching = !pass,
                    FrontTailVisible = front,
                    TailTouchingBody = touch,
                    TailBaseMisplaced = misplaced,
                    FrontNote = OneLine((string)answer["front_tail_visible_note"]),
                    BaseNote = OneLine((string)answer["tail_base_note"]),
                    SideNote = OneLine((string)answer["side_tail_note"]),
                    Reason = OneLine((string)answer["reason"]) ?? "",
                };
                return outcome;
            }
            if (answer["touching"]?.Type != JTokenType.Boolean)
                throw new TailCheckException($"답에 touching(true/false)이 없음: {Truncate(outcome.RawText, 200)}");

            outcome.Result = new TailContactResult
            {
                Touching = (bool)answer["touching"],
                Reason = ((string)answer["reason"] ?? "").Replace('\n', ' ').Trim(),
            };
            // tc-v4 관찰 칸 (없으면 null)
            outcome.TailTip = ((string)answer["tail_tip"])?.Replace('\n', ' ').Trim();
            outcome.BelowTip = ((string)answer["below_tip"])?.Replace('\n', ' ').Trim();
            return outcome;
        }

        static string DescribeHttpError(int status, string body)
        {
            string type = null, message = null;
            try
            {
                var e = JObject.Parse(body ?? "{}")["error"];
                type = (string)e?["type"];
                message = (string)e?["message"];
            }
            catch { /* 본문이 JSON이 아님 */ }
            var hint = status switch
            {
                401 => " → .env의 ANTHROPIC_API_KEY가 맞는지 확인",
                403 => " → 키의 권한·워크스페이스 확인",
                400 when (message ?? "").IndexOf("credit", StringComparison.OrdinalIgnoreCase) >= 0 => " → Console의 크레딧 잔액 확인",
                429 => " → 요청 한도. 잠시 뒤 다시",
                529 => " → 서버 과부하. 잠시 뒤 다시",
                _ => "",
            };
            return $"HTTP {status} {type}: {Truncate(message ?? body, 300)}{hint}";
        }

        // ---------- 비용 ----------

        public static double Cost(string model, long inputTokens, long outputTokens)
        {
            var (input, output) = UsdPerMTok(model);
            return inputTokens * input / 1_000_000 + outputTokens * output / 1_000_000;
        }

        /// <summary>호출 전 예상 비용용 토큰 추정 (실제 값은 응답 usage).
        /// 이미지: ⌈w/28⌉ × ⌈h/28⌉ (vision 문서). Haiku 5.5·Sonnet 5.5는 긴 변 2,576px까지 줄이지 않고 1장 최대 4,784토큰.
        /// 텍스트: 프롬프트 + 구조화 출력이 붙이는 시스템 프롬프트 ≈ 800. 출력: 생각 + JSON ≈ 800 (12/16 1차 시험 평균 516)</summary>
        public const int EstTextTokens = 800, EstOutputTokens = 800;
        /// <summary>tc-v4는 관찰 두 칸과 긴 프롬프트만큼 더 잡음</summary>
        public const int EstOutputTokensV4 = 1000, EstTextTokensV4 = 1100;

        /// <summary>tc-v5 추정. Haiku 실측(질문 3 추가 뒤 36회) 출력 평균 896, 최대 1,394. Sonnet은 실측 전이라 같은 값을 씀 (생각이 길면 더 나올 수 있음)</summary>
        public const int EstOutputTokensV5 = 1300, EstTextTokensV5 = 1650;

        public static int EstOutputTokensOf(string version) =>
            IsStraightCheck(version) ? EstOutputTokensV5 : UsesObservation(version) ? EstOutputTokensV4 : EstOutputTokens;
        public static int EstTextTokensOf(string version) =>
            IsStraightCheck(version) ? EstTextTokensV5 : UsesObservation(version) ? EstTextTokensV4 : EstTextTokens;
        const int UnknownImageTokens = 1600, MaxLongSide = 2576, MaxImageTokens = 4784;

        public static long EstimateImageTokens(string path)
        {
            if (!TailSideView.TryReadSize(path, out var w, out var h)) return UnknownImageTokens;
            var longSide = Math.Max(w, h);
            if (longSide > MaxLongSide)
            {
                var s = (double)MaxLongSide / longSide;
                w = (int)Math.Round(w * s);
                h = (int)Math.Round(h * s);
            }
            long t = (long)Math.Ceiling(w / 28.0) * (long)Math.Ceiling(h / 28.0);
            return Math.Min(t, MaxImageTokens);
        }

        public static double EstimateCost(IReadOnlyList<string> imagePaths, out long inputTokens, out long outputTokens, string version = null, string model = DefaultModel)
        {
            inputTokens = EstTextTokensOf(version);
            foreach (var p in imagePaths) inputTokens += EstimateImageTokens(p);
            outputTokens = EstOutputTokensOf(version);
            return Cost(model, inputTokens, outputTokens);
        }

        static string MediaType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            var ext => throw new TailCheckException($"지원하지 않는 이미지 형식: {ext} ({path})"),
        };

        static string OneLine(string s) => s?.Replace('\n', ' ').Trim();

        static string Truncate(string s, int n) => s == null ? "" : s.Length <= n ? s : s.Substring(0, n) + "…";
    }
}
#endif
