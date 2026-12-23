// 6일차: 크레딧·비전 AI 없이 꼬리 판단을 흉내냄. 디버그 창과 가짜 점검에서 결과를 직접 고름.
// 원래 이미지, 1번째 꼬리 처리본(파일 이름 fix_), 2번째 재생성본(fix2_)에 각각 다른 답을 줌 → 앱을 다시 켜고 이어하기를 해도 같은 답.
// 12/22: 확인 판단(실제 모드 TailCheckers.ConfirmPromptVersion) 자리도 흉내냄. ConfirmChecker는 이미지마다 Confirm* 답을 줌 (호출 수는 따로).
// 12/22 저녁: 처리본 재판단도 tc-v1 + 확인 판단 둘 다 → 확인 판단기도 처리본·재생성본 답을 따로 가짐.
// 12/22 밤: 재생성본의 곧은 꼬리 검사(실제 모드 TailCheckers.StraightPromptVersion = tc-v5) 자리도 흉내냄.
//   StraightChecker는 처리본·재생성본에 Straight* 답을 줌 (없으면 같은 이미지의 주 판단 답). NotTouching = 통과, Touching = 실패.
// 12/23: 재생성본의 꼬리 뿌리 위치 측정(실제 모드 SilhouetteTailBaseMeter) 자리도 흉내냄 (BaseMeter). 프리셋은 모두 통과, 실패·못 잼은 점검에서 Base* 값으로.
//   꼬리-몸 틈 측정(실제 모드 SilhouetteTailGapMeter)도 같은 방식 (GapMeter, Gap* 값). 원래 이미지는 기록만이라 답이 흐름에 영향 없음.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MyLittleAngel.Creation.Pipeline
{
    public class FakeTailContactChecker : ITailContactChecker
    {
        public enum Answer
        {
            NotTouching,
            Touching,
            Error,
        }

        /// <summary>디버그 창에서 고르는 순서 그대로. Original/Confirm = 원래 이미지의 tc-v1·확인 판단,
        /// Fixed/ConfirmFixed = 1번째 처리본(tail-detach본 또는 v3i5 재생성본), Fixed2/ConfirmFixed2 = 2번째 재생성본(v3i5).
        /// 곧은 꼬리 검사(tc-v5 자리)는 처리본마다 Fixed·Fixed2를 씀 (안 닿음 = 통과)</summary>
        public static readonly (string Label, Answer Original, Answer Confirm, Answer Fixed, Answer ConfirmFixed, Answer Fixed2, Answer ConfirmFixed2)[] Presets =
        {
            ("안 닿음 (수정 없음)",
                Answer.NotTouching, Answer.NotTouching, Answer.NotTouching, Answer.NotTouching, Answer.NotTouching, Answer.NotTouching),
            ("닿음 → 확인 닿음 → v3i5 재생성 → tc-v5 통과",
                Answer.Touching, Answer.Touching, Answer.NotTouching, Answer.NotTouching, Answer.NotTouching, Answer.NotTouching),
            ("닿음 → 확인 안 닿음 → tail-detach 후 떨어짐",
                Answer.Touching, Answer.NotTouching, Answer.NotTouching, Answer.NotTouching, Answer.NotTouching, Answer.NotTouching),
            ("v3i5 재생성 tc-v5 실패 → 2번째 v3i5 재생성 → tc-v5 통과",
                Answer.Touching, Answer.Touching, Answer.Touching, Answer.Touching, Answer.NotTouching, Answer.NotTouching),
            ("v3i5 재생성 2번 모두 tc-v5 실패 → '괜찮아요' 막힘",
                Answer.Touching, Answer.Touching, Answer.Touching, Answer.Touching, Answer.Touching, Answer.Touching),
            ("tail-detach 후 둘 다 닿음 → v3i5 재생성 → tc-v5 통과",
                Answer.Touching, Answer.NotTouching, Answer.Touching, Answer.Touching, Answer.NotTouching, Answer.NotTouching),
            ("판단 오류 (수정 없이 진행)",
                Answer.Error, Answer.Error, Answer.Error, Answer.Error, Answer.Error, Answer.Error),
        };

        /// <summary>원래 이미지에 대한 답</summary>
        public Answer Original = Answer.NotTouching;
        /// <summary>확인 판단(ConfirmChecker)이 원래 이미지에 주는 답</summary>
        public Answer Confirm = Answer.Touching;
        /// <summary>1번째 처리본(fix_)에 대한 답</summary>
        public Answer Fixed = Answer.NotTouching;
        /// <summary>확인 판단이 1번째 처리본에 주는 답 (null = Fixed와 같음)</summary>
        public Answer? ConfirmFixed;
        /// <summary>2번째 재생성본(fix2_)에 대한 답 (null = Fixed와 같음)</summary>
        public Answer? Fixed2;
        /// <summary>확인 판단이 2번째 재생성본에 주는 답 (null = Fixed2와 같음)</summary>
        public Answer? ConfirmFixed2;
        /// <summary>곧은 꼬리 검사가 1번째 처리본에 주는 답 (null = Fixed와 같음). NotTouching = 통과</summary>
        public Answer? StraightFixed;
        /// <summary>곧은 꼬리 검사가 2번째 재생성본에 주는 답 (null = Fixed2, 그것도 없으면 Fixed)</summary>
        public Answer? StraightFixed2;
        /// <summary>12/22 밤: 곧은 꼬리 검사의 처음 N번 호출은 오류 (그 뒤로는 StraightFixed 등). 오류 뒤 다시 판단 점검용</summary>
        public int StraightErrorsFirst;
        /// <summary>12/23: 뿌리 위치 측정이 1번째·2번째 재생성본에 주는 답. NotTouching = 통과, Touching = 실패, Error = 못 잼 (BaseFixed2 null = BaseFixed)</summary>
        public Answer BaseFixed = Answer.NotTouching;
        public Answer? BaseFixed2;
        /// <summary>뿌리 위치 측정의 처음 N번은 못 잼 (다시 재기 점검용)</summary>
        public int BaseErrorsFirst;
        /// <summary>12/23: 틈 측정이 원래 이미지에 주는 답 (기록만). null = Original과 같음. NotTouching = 안 닿음, Touching = 닿음, Error = 못 잼</summary>
        public Answer? GapOriginal;
        /// <summary>틈 측정이 1번째 처리본·2번째 재생성본에 주는 답 (GapFixed2 null = GapFixed)</summary>
        public Answer GapFixed = Answer.NotTouching;
        public Answer? GapFixed2;
        /// <summary>처리본·재생성본 틈 측정의 처음 N번은 못 잼 (다시 재기 점검용. 원래 이미지는 세지 않음)</summary>
        public int GapErrorsFirst;
        public int DelayMs = 200;

        /// <summary>호출 횟수 (점검용)</summary>
        public int Calls { get; private set; }
        public List<IReadOnlyList<string>> Received { get; } = new();

        /// <summary>판단할 때마다 (점검용: 판단 사이에 사진을 지우는 등)</summary>
        public Action<IReadOnlyList<string>> OnCheck;

        enum Role { Main, Confirm, Straight }

        /// <summary>ConfirmChecker·StraightChecker이면 그 주인 (답·지연을 주인에게서 읽음)</summary>
        FakeTailContactChecker owner;
        Role role = Role.Main;
        FakeTailContactChecker confirmView, straightView;
        FakeTailBaseMeter baseMeter;
        FakeTailGapMeter gapMeter;

        public string Name => role switch { Role.Confirm => "fake-confirm", Role.Straight => "fake-straight", _ => "fake" };

        public FakeTailContactChecker() { }

        public FakeTailContactChecker(Answer original, Answer fixedAnswer)
        {
            Original = original;
            Fixed = fixedAnswer;
        }

        /// <summary>같은 설정의 확인 판단기 (PipelineOptions.TailConfirmChecker 자리). 프리셋을 바꾸면 함께 바뀜</summary>
        public FakeTailContactChecker ConfirmChecker =>
            owner != null ? owner.ConfirmChecker : confirmView ??= new FakeTailContactChecker { owner = this, role = Role.Confirm };

        /// <summary>12/22 밤: 같은 설정의 곧은 꼬리 검사기 (PipelineOptions.TailStraightChecker 자리, 실제 tc-v5). 프리셋을 바꾸면 함께 바뀜</summary>
        public FakeTailContactChecker StraightChecker =>
            owner != null ? owner.StraightChecker : straightView ??= new FakeTailContactChecker { owner = this, role = Role.Straight };

        /// <summary>12/23: 같은 설정의 꼬리 뿌리 위치 측정기 (PipelineOptions.TailBaseMeter 자리)</summary>
        public FakeTailBaseMeter BaseMeter => owner != null ? owner.BaseMeter : baseMeter ??= new FakeTailBaseMeter(this);

        /// <summary>12/23: 같은 설정의 꼬리-몸 틈 측정기 (PipelineOptions.TailGapMeter 자리)</summary>
        public FakeTailGapMeter GapMeter => owner != null ? owner.GapMeter : gapMeter ??= new FakeTailGapMeter(this);

        public void ApplyPreset(int index)
        {
            var p = Presets[Math.Clamp(index, 0, Presets.Length - 1)];
            Original = p.Original;
            Confirm = p.Confirm;
            Fixed = p.Fixed;
            ConfirmFixed = p.ConfirmFixed;
            Fixed2 = p.Fixed2;
            ConfirmFixed2 = p.ConfirmFixed2;
            StraightFixed = null;
            StraightFixed2 = null;
            StraightErrorsFirst = 0;
            BaseFixed = Answer.NotTouching;
            BaseFixed2 = null;
            BaseErrorsFirst = 0;
            GapOriginal = null;
            GapFixed = Answer.NotTouching;
            GapFixed2 = null;
            GapErrorsFirst = 0;
        }

        /// <summary>이미지 종류: 0 원래, 1 1번째 처리본(fix_), 2 2번째 재생성본(fix2_)</summary>
        public static int KindOf(IReadOnlyList<string> imagePaths)
        {
            bool AllStartWith(string prefix) => imagePaths.All(p => Path.GetFileName(p).StartsWith(prefix, StringComparison.Ordinal));
            // fix2_가 fix_로 시작하지 않으므로 순서는 상관없지만, 혹시 접두어가 바뀌어도 2번째를 먼저 봄
            if (AllStartWith(DogCreationPipeline.Fix2PreviewPrefix)) return 2;
            if (AllStartWith(DogCreationPipeline.FixPreviewPrefix)) return 1;
            return 0;
        }

        /// <summary>주 판단 자리의 답</summary>
        public Answer MainAnswer(int kind) => kind switch
        {
            2 => Fixed2 ?? Fixed,
            1 => Fixed,
            _ => Original,
        };

        /// <summary>확인 판단 자리의 답</summary>
        public Answer ConfirmAnswer(int kind) => kind switch
        {
            2 => ConfirmFixed2 ?? Fixed2 ?? ConfirmFixed ?? Fixed,
            1 => ConfirmFixed ?? Fixed,
            _ => Confirm,
        };

        /// <summary>곧은 꼬리 검사 자리의 답 (NotTouching = 통과). 원래 이미지는 검사하지 않지만 불리면 주 판단 답</summary>
        public Answer StraightAnswer(int kind) => kind switch
        {
            2 => StraightFixed2 ?? Fixed2 ?? StraightFixed ?? Fixed,
            1 => StraightFixed ?? Fixed,
            _ => Original,
        };

        public async Task<TailContactResult> CheckAsync(IReadOnlyList<string> imagePaths, CancellationToken ct = default)
        {
            Calls++;
            Received.Add(imagePaths?.ToList() ?? new List<string>());
            OnCheck?.Invoke(imagePaths);
            var delay = owner?.DelayMs ?? DelayMs;
            if (delay > 0) await Task.Delay(delay, ct);
            ct.ThrowIfCancellationRequested();
            if (imagePaths == null || imagePaths.Count == 0) throw new ArgumentException("판단할 이미지가 없음");

            var kind = KindOf(imagePaths);
            var src = owner ?? this;
            var answer = role switch
            {
                Role.Confirm => src.ConfirmAnswer(kind),
                Role.Straight => src.StraightAnswer(kind),
                _ => src.MainAnswer(kind),
            };
            var image = kind switch { 2 => "2번째 재생성본", 1 => "1번째 처리본", _ => "원래 이미지" };
            if (role == Role.Straight && Calls <= src.StraightErrorsFirst) answer = Answer.Error;
            if (answer == Answer.Error) throw new InvalidOperationException("가짜 판단 오류 (비전 AI 응답 없음 흉내)");

            if (role == Role.Straight)
            {
                var pass = answer == Answer.NotTouching;
                return new TailContactResult
                {
                    Pass = pass,
                    Touching = !pass,
                    FrontTailVisible = false,
                    TailTouchingBody = !pass,
                    TailBaseMisplaced = false,
                    FrontNote = $"가짜: {image} 앞모습에 꼬리 안 보임",
                    BaseNote = $"가짜: {image} 꼬리 뿌리가 엉덩이 끝에서 나옴",
                    SideNote = pass ? $"가짜: {image} 옆모습 꼬리가 뒤로 곧게, 몸과 사이에 배경" : $"가짜: {image} 옆모습 꼬리가 처져 엉덩이에 닿음",
                    Reason = pass ? $"가짜: {image} 곧은 꼬리 통과" : $"가짜: {image} 옆모습에서 꼬리가 엉덩이에 닿음",
                };
            }

            var what = role == Role.Confirm ? "확인: " + image : image;
            return answer == Answer.Touching
                ? new TailContactResult { Touching = true, Reason = $"가짜: {what} 옆 보기에서 꼬리털이 엉덩이에 닿음" }
                : new TailContactResult { Touching = false, Reason = $"가짜: {what} 꼬리와 몸 사이에 배경이 보임" };
        }
    }

    /// <summary>12/23: 가짜 꼬리 뿌리 위치 측정. 이미지를 보지 않고 FakeTailContactChecker의 Base* 답을 줌</summary>
    public class FakeTailBaseMeter : ITailBaseMeter
    {
        /// <summary>통과·실패일 때 주는 측정값 (%)</summary>
        public const float PassPercent = 10f, FailedPercent = 37.8f;

        readonly FakeTailContactChecker src;
        public string Name => "fake-base";
        public int Calls { get; private set; }
        public List<IReadOnlyList<string>> Received { get; } = new();

        public FakeTailBaseMeter(FakeTailContactChecker src) => this.src = src;

        public TailBaseResult Measure(IReadOnlyList<string> imagePaths)
        {
            Calls++;
            Received.Add(imagePaths.ToList());
            var answer = FakeTailContactChecker.KindOf(imagePaths) == 2 ? src.BaseFixed2 ?? src.BaseFixed : src.BaseFixed;
            if (answer == FakeTailContactChecker.Answer.Error || Calls <= src.BaseErrorsFirst)
                return new TailBaseResult { Error = "가짜: 옆모습을 찾지 못함" };
            return new TailBaseResult
            {
                Percent = answer == FakeTailContactChecker.Answer.NotTouching ? PassPercent : FailedPercent,
                SideImage = Path.GetFileName(imagePaths[Math.Min(1, imagePaths.Count - 1)]),
            };
        }
    }

    /// <summary>12/23: 가짜 꼬리-몸 틈 측정. 이미지를 보지 않고 FakeTailContactChecker의 Gap* 답을 줌</summary>
    public class FakeTailGapMeter : ITailGapMeter
    {
        /// <summary>안 닿음·닿음일 때 주는 측정값</summary>
        public static readonly TailGapSilhouette.Result Clear = new() { Root = 3, RootShare = 10, MinGapPx = 12, GapLimitPx = 6 },
            Stuck = new() { Narrow = 7.2f, Root = 3, RootShare = 7, MinGapPx = 0, GapLimitPx = 6 };

        readonly FakeTailContactChecker src;
        int fixedCalls;
        public string Name => "fake-gap";
        public int Calls { get; private set; }
        public List<IReadOnlyList<string>> Received { get; } = new();

        public FakeTailGapMeter(FakeTailContactChecker src) => this.src = src;

        public TailGapResult Measure(IReadOnlyList<string> imagePaths)
        {
            Calls++;
            Received.Add(imagePaths.ToList());
            var kind = FakeTailContactChecker.KindOf(imagePaths);
            var answer = kind switch { 2 => src.GapFixed2 ?? src.GapFixed, 1 => src.GapFixed, _ => src.GapOriginal ?? src.Original };
            if (kind > 0 && ++fixedCalls <= src.GapErrorsFirst) answer = FakeTailContactChecker.Answer.Error;
            if (answer == FakeTailContactChecker.Answer.Error) return new TailGapResult { Error = "가짜: 옆모습을 찾지 못함" };
            return new TailGapResult
            {
                Value = answer == FakeTailContactChecker.Answer.Touching ? Stuck : Clear,
                SideImage = Path.GetFileName(imagePaths[Math.Min(1, imagePaths.Count - 1)]),
            };
        }
    }
}
