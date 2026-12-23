// Meshy Debug 창의 [파이프라인 (실제)] 탭과 [가짜 시험] 탭.
// 실제: MeshyDirectClient (유료). 시작 46, 진행 40, 다시 만들기 6크레딧을 확인 창으로 묻고, job은 persistentDataPath/dogs/{id}/
//       꼬리 판단은 Claude Haiku 5.5 tc-v1 (.env 키). 키가 없거나 실패하면 수정 없이 진행
// 가짜 탭의 꼬리 판단은 FakeTailContactChecker (결과를 직접 고름)
// 가짜: FakeMeshyClient (크레딧 없음, 서버 상태는 Temp/MeshyFake/state.json, job은 Temp/MeshyFakeDogs/dogs/{id}/)
// 두 탭은 파이프라인·job 상태를 따로 가짐 (탭을 바꿔도 보던 job이 남음).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MyLittleAngel.Creation.Meshy;
using MyLittleAngel.Creation.Pipeline;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MyLittleAngel.Creation.EditorTools
{
    public partial class MeshyDebugWindow
    {
        static string FakeDogsBase => Path.Combine(ProjectRoot, "Temp", "MeshyFakeDogs");

        static readonly string[] InjectNames =
        {
            "없음 (정상)",
            "생성 server_error 1회 (자동 재시도)",
            "생성 server_error 계속",
            "생성 invalid_input (재시도 안 함)",
            "리메시 POST 응답 없음 (서버엔 생성됨)",
            "리메시 POST 응답 없음 (서버엔 없음)",
            "리메시 응답 없음 + 목록 실패 (중지 → 이어하기)",
            "리메시 402 1회 (중지 → 이어하기)",
            "리깅 실패 (FAILED, 0크레딧 → NotRiggable)",
            "리깅 422",
            "walking URL 만료 1회",
            "walking URL 계속 깨짐",
            "꼬리 수정 server_error (원래 이미지로 진행)",
            "꼬리 수정 POST 응답 없음 (서버엔 없음)",
        };

        /// <summary>탭 하나의 파이프라인 상태 (도메인 리로드 때 사라짐 = 앱 재시작. 이어하기 목록에서 다시 불러옴)</summary>
        class PipeSlot
        {
            public readonly bool Fake;
            public DogCreationPipeline Pipeline;
            public DogCreationJob Job;
            public PipelineProgress Progress;
            public bool HasProgress;
            public List<DogCreationJob> Jobs = new();
            public int Pick;
            /// <summary>가짜 탭의 꼬리 판단. 고른 답은 다음 판단부터 바로 적용</summary>
            public readonly FakeTailContactChecker FakeChecker = new();
            public int TailPreset;
            /// <summary>실제 탭의 꼬리 판단: Claude Haiku 5.5 tc-v1 (TailCheckers.ForRealMode)</summary>
            public ITailContactChecker RealChecker;
            public string RealCheckerNote;
            public ITailContactChecker Checker => Fake ? FakeChecker : RealChecker ??= TailCheckers.ForRealMode(out RealCheckerNote);
            public PipeSlot(bool fake) => Fake = fake;
        }

        readonly PipeSlot realSlot = new(false);
        readonly PipeSlot fakeSlot = new(true);

        FakeMeshyClient fake;
        float fakeSeconds = 5f;
        int fakeBalance = 977;
        int injectIdx;
        int expireStageIdx;
        string pipeCheckLine;
        int pipePromptIdx = MeshyDefaults.PromptIndex(MeshyDefaults.DefaultPromptVersion); // 새 job 프롬프트 (리깅용만)
        Texture2D[] previewTex = Array.Empty<Texture2D>();
        string previewKey;

        FakeMeshyClient Fake => fake ??= new FakeMeshyClient();
        static string BaseDir(PipeSlot s) => s.Fake ? FakeDogsBase : Application.persistentDataPath;
        DogCreationPipeline Pipe(PipeSlot s) => s.Pipeline ??= NewPipeline(s);

        DogCreationPipeline NewPipeline(PipeSlot s)
        {
            IMeshyClient c = s.Fake ? Fake : Client;
            var p = new DogCreationPipeline(c, new PipelineOptions
            {
                BaseDir = BaseDir(s),
                PromptVersion = MeshyDefaults.R2Prompts[pipePromptIdx].Version,
                ConfirmSpend = s.Fake ? null : ConfirmSpendDialog,
                TailChecker = s.Checker,
                TailConfirmChecker = TailCheckers.ConfirmFor(s.Checker), // 12/22: 1차 닿음이면 확인 판단기(TailCheckers.ConfirmPromptVersion, 가짜는 같은 프리셋)로 한 번 더
                TailStraightChecker = TailCheckers.StraightFor(s.Checker), // 12/22 밤: 재생성본은 곧은 꼬리 검사(tc-v5, 가짜는 같은 프리셋)
                TailBaseMeter = TailCheckers.BaseFor(s.Checker), // 12/23: 재생성본의 꼬리 뿌리 위치를 코드로 잼 (무료, 가짜는 항상 통과)
                TailGapMeter = TailCheckers.GapFor(s.Checker), // 12/23: 꼬리-몸 틈도 코드로 잼 (재생성본·tail-detach본은 판정, 처음 이미지는 기록만)
            });
            p.Progress += pr =>
            {
                s.Progress = pr;
                s.HasProgress = true;
                statusLine = $"파이프라인{(s.Fake ? " (가짜)" : "")}: {pr}";
                Repaint();
            };
            p.JobChanged += j =>
            {
                s.Job = j;
                Repaint();
            };
            return p;
        }

        Task<bool> ConfirmSpendDialog(SpendPlan plan)
        {
            var msg = plan.ToString();
            msg += "\n\n" + TailCheckers.SpendLine(realSlot.Checker, realSlot.RealCheckerNote);
            if (plan.Balance < plan.Credits) msg += "\n\n! 잔액이 예상 크레딧보다 적음";
            return Task.FromResult(EditorUtility.DisplayDialog("유료 요청 확인 (실제 Meshy)", msg, "진행", "취소"));
        }

        void RefreshJobs()
        {
            foreach (var s in new[] { realSlot, fakeSlot })
            {
                s.Jobs = DogCreationJob.ListAll(BaseDir(s));
                s.Pick = Mathf.Clamp(s.Pick, 0, Math.Max(0, s.Jobs.Count - 1));
            }
        }

        // ---------------- GUI ----------------
        void DrawFakeTab()
        {
            Section("가짜 서버 (크레딧 없음)");
            using (new EditorGUI.DisabledScope(busy))
                DrawFakeControls();

            DrawPipeline(fakeSlot);

            Section("점검");
            using (new EditorGUI.DisabledScope(busy))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("앱 재시작 흉내")) SimulateRestart();
                    if (GUILayout.Button("전체 시나리오 점검 (52개)")) Run("가짜 시나리오 점검", DoFakeCheck);
                }
                EditorGUILayout.LabelField(pipeCheckLine ?? "", EditorStyles.miniLabel);
            }
        }

        void DrawPipeline(PipeSlot s)
        {
            Section(s.Fake ? "파이프라인 (가짜)" : "파이프라인 (실제 Meshy, 유료)");
            var job = s.Job;

            using (new EditorGUI.DisabledScope(busy))
            {
                if (!s.Fake)
                    EditorGUILayout.HelpBox($"실제 Meshy 호출: 시작 {MeshyDefaults.R2TotalCost} (꼬리가 닿아 자동으로 고치거나 다시 만들면 {MeshyDefaults.R2MaxCost}), 진행 {MeshyDefaults.R2TotalCost - MeshyDefaults.ImageToImageCost(MeshyDefaults.ImageModel)}, 다시 만들기 6 (+꼬리 최대 {MeshyDefaults.TailFixRounds}번 × 6). 유료 요청마다 확인 창이 뜸.\n" +
                                            "job 위치: persistentDataPath/dogs/{id}/", MessageType.Warning);

                if (s.Fake)
                {
                    // 가짜 탭: 판단 결과를 여기서 고름
                    EditorGUI.BeginChangeCheck();
                    s.TailPreset = EditorGUILayout.Popup("꼬리 판단 (가짜)", s.TailPreset, FakeTailContactChecker.Presets.Select(p => p.Label).ToArray());
                    if (EditorGUI.EndChangeCheck()) s.FakeChecker.ApplyPreset(s.TailPreset);
                    EditorGUILayout.LabelField($"원래 이미지, 1번째 처리본(fix_), 2번째 재생성본(fix2_)마다 tc-v1 자리·확인 판단({TailCheckers.ConfirmPromptVersion} 자리)에 각각 고른 답을 줌. " +
                                               $"재생성본의 곧은 꼬리 검사({TailCheckers.StraightPromptVersion} 자리)는 그 이미지의 tc-v1 자리 답을 씀 (안 닿음 = 통과). 이어하기 때 이미 한 판단은 job 기록을 씀" +
                                               (MeshyDefaults.AutoTailFixMode == MeshyDefaults.TailFixModeTwoStep ? "" : " (지금은 예전 방식: 확인 판단 없이 tail-detach)"),
                        EditorStyles.wordWrappedMiniLabel);
                }
                else
                {
                    // 실제 탭: Claude Haiku 5.5 (tc-v1). 판단은 이미지가 나올 때 자동 (판단당 약 $0.0005, Anthropic 별도 과금)
                    _ = s.Checker;
                    EditorGUILayout.LabelField("꼬리 판단", s.RealCheckerNote ?? "없음", EditorStyles.wordWrappedLabel);
                    EditorGUILayout.LabelField(
                        $"tc-v1이 닿음이면 {TailCheckers.ConfirmPromptVersion}로 한 번 더 보고, 둘 다 닿음이면 {MeshyDefaults.TailRegenPromptVersion}로 다시 만들기, " +
                        $"{TailCheckers.ConfirmPromptVersion}가 안 닿음이면 tail-detach. 재생성본은 {TailCheckers.StraightPromptVersion}(곧은 꼬리 검사) 한 번 + 꼬리 뿌리 위치 측정(코드, 무료, {TailBaseSilhouette.FailPercent:0}% 이상 실패) + 꼬리-몸 틈 측정(코드, 무료, 닿음이면 실패), " +
                        $"tail-detach본은 tc-v1·{TailCheckers.ConfirmPromptVersion} 둘 다 다시 보고 틈도 재서, 실패(둘 다 닿음 또는 틈이 닿음)면 {MeshyDefaults.TailRegen2PromptVersion}로 한 번 더 다시 만들기, " +
                        $"그 결과도 {TailCheckers.StraightPromptVersion}·뿌리 위치·틈 중 하나라도 실패면 '괜찮아요'를 막음 " +
                        $"(꼬리 처리 1번 = 실제 Meshy {MeshyDefaults.ImageToImageCost(MeshyDefaults.ImageModel)}크레딧, 세트당 최대 {MeshyDefaults.TailFixRounds}번). " +
                        $"판단은 세트당 최대 {TailCheckers.MaxChecksPerSet}회, 1회 약 $0.0005 (Anthropic). 키가 없거나 1차 판단이 실패하면 수정 없이 진행",
                        EditorStyles.wordWrappedMiniLabel);
                    if (GUILayout.Button("키 다시 확인", GUILayout.Width(100))) { s.RealChecker = null; s.Pipeline = null; }
                }

                DrawPhotoList(3);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("사진 A(3장) + v3f로 채우기")) FillPhotoSet("A", "v3f", null, "full.jpg", "face.jpg", "clothes.jpg");
                    // B, C 높이: 12/7 run.js 실행과 같은 값 (run.js RIG_HEIGHT_METERS 0.5, 세 마리 모두)
                    if (GUILayout.Button("사진 B(닥스훈트) + v3f로 채우기")) FillPhotoSet("B", "v3f", Run0712HeightMeters, "full.png");
                    if (GUILayout.Button("사진 C(러처) + v3f로 채우기")) FillPhotoSet("C", "v3f", Run0712HeightMeters, "full.png");
                    // D: 말린 꼬리 견종 시험용 포메라니안
                    if (GUILayout.Button("사진 D(포메) + v3f로 채우기")) FillPhotoSet("D", "v3f", PomHeightMeters, "full.jpg");
                }
                EditorGUILayout.LabelField("채우기 버튼은 화면만 바꾸고 요청을 보내지 않음", EditorStyles.miniLabel);
                rigHeight = EditorGUILayout.FloatField("height_meters (전체 높이)", rigHeight);
                pipePromptIdx = EditorGUILayout.Popup("프롬프트 (새 job)", pipePromptIdx, MeshyDefaults.R2Prompts.Select(p => p.Label).ToArray());
                EditorGUILayout.LabelField("다시 만들기·이어하기는 job을 시작한 프롬프트를 그대로 씀", EditorStyles.miniLabel);

                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(photos.Count < 1 || photos.Count > 3))
                        if (GUILayout.Button("시작")) Run("파이프라인 시작", () => DoPipeStart(s));
                    // 꼬리가 몸에 붙은 채(tailBlocked)면 3D로 넘어가지 않음: '진행'을 끄고 다시 만들기·사진 바꾸기만
                    using (new EditorGUI.DisabledScope(job?.State != JobState.AwaitingConfirm || job.TailBlocked))
                        if (GUILayout.Button("진행")) Run("진행", () => Pipe(s).ConfirmAsync(job, cts.Token));
                    using (new EditorGUI.DisabledScope(job == null || job.State == JobState.Done || !MeshyDefaults.CanGenerate(job.PromptVersion)))
                        if (GUILayout.Button("다시 만들기")) Run("다시 만들기", () => Pipe(s).RegenerateAsync(job, cts.Token));
                    using (new EditorGUI.DisabledScope(job == null))
                        if (GUILayout.Button("이어하기")) Run("이어하기", () => Pipe(s).RunAsync(job, cts.Token));
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (s.Jobs.Count > 0)
                    {
                        s.Pick = EditorGUILayout.Popup("job", s.Pick, s.Jobs.Select(j => $"{j.DogId}  {j.State}").ToArray());
                        if (GUILayout.Button("불러오기", GUILayout.Width(70)))
                        {
                            s.Job = DogCreationJob.Load(s.Jobs[s.Pick].Dir);
                            s.HasProgress = false;
                        }
                    }
                    else EditorGUILayout.LabelField("저장된 job 없음");
                    if (GUILayout.Button("새로고침", GUILayout.Width(70))) RefreshJobs();
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(job == null))
                        if (GUILayout.Button("폐기")) DiscardJob(s);
                    if (GUILayout.Button("폴더 열기"))
                    {
                        var dir = job?.Dir ?? DogCreationJob.DogsDir(BaseDir(s));
                        Directory.CreateDirectory(dir);
                        EditorUtility.RevealInFinder(dir);
                    }
                }
            }

            using (new EditorGUI.DisabledScope(!busy))
                if (GUILayout.Button("중지 (job 저장, 이어하기 가능)")) cts?.Cancel();

            if (job != null) DrawJob(s, job);
        }

        void DrawFakeControls()
        {
            var sc = Fake.Scenario;
            EditorGUILayout.LabelField($"가짜 서버: 잔액 {Fake.Balance}, 작업 {Fake.TaskCount}개, {Fake.Stats}", EditorStyles.miniLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                fakeSeconds = EditorGUILayout.FloatField("단계 소요(초)", fakeSeconds);
                fakeBalance = EditorGUILayout.IntField("잔액", fakeBalance);
            }
            injectIdx = EditorGUILayout.Popup("주입", injectIdx, InjectNames);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("시나리오 적용")) ApplyInject(false);
                if (GUILayout.Button("가짜 서버 초기화")) ApplyInject(true);
            }
            EditorGUILayout.LabelField($"현재: 소요 {sc.StageSeconds}초, 실패1회[{string.Join(",", sc.FailOnce.Keys)}] 실패계속[{string.Join(",", sc.FailAlways.Keys)}] " +
                $"응답없음[{string.Join(",", sc.PostNoResponse.Keys)}] 402[{string.Join(",", sc.Http402Once)}] 422={sc.RigPoseFailed422} " +
                $"URL깨짐={sc.BrokenUrlType ?? "-"}{(sc.BrokenUrlAlways ? "(계속)" : "")} 목록실패={sc.ListFailOnce} " +
                $"꼬리수정실패={sc.TailFixFail ?? "-"} 꼬리수정응답없음={(sc.TailFixNoResponse.HasValue ? sc.TailFixNoResponse.ToString() : "-")}", EditorStyles.wordWrappedMiniLabel);

            using (new EditorGUILayout.HorizontalScope())
            {
                expireStageIdx = EditorGUILayout.Popup("작업 만료", Mathf.Min(expireStageIdx, StageNames.Display.Length - 1), StageNames.Display);
                var job = fakeSlot.Job;
                using (new EditorGUI.DisabledScope(job?.Stage(StageNames.Display[expireStageIdx]).TaskId == null))
                    if (GUILayout.Button("현재 job의 이 단계 만료", GUILayout.Width(160)))
                    {
                        var id = job.Stage(StageNames.Display[expireStageIdx]).TaskId;
                        Fake.ExpireTask(id);
                        statusLine = $"가짜 작업 만료: {id}. '이어하기'로 확인";
                    }
            }
        }

        void ApplyInject(bool reset)
        {
            var sc = reset ? new FakeScenario() : Fake.Scenario;
            sc.FailOnce.Clear();
            sc.FailAlways.Clear();
            sc.PostNoResponse.Clear();
            sc.Http402Once.Clear();
            sc.NotRiggable = sc.RigPoseFailed422 = sc.BrokenUrlAlways = sc.ListFailOnce = false;
            sc.BrokenUrlType = null;
            sc.TailFixFail = null;
            sc.TailFixNoResponse = null;
            sc.StageSeconds = Mathf.Max(0.1f, fakeSeconds);
            sc.RetryAfterSec = 1;
            sc.LatencyMs = 50;

            switch (injectIdx)
            {
                case 1: sc.FailOnce[FakeTypes.MultiImageTo3D] = "server_error"; break;
                case 2: sc.FailAlways[FakeTypes.MultiImageTo3D] = "server_error"; break;
                case 3: sc.FailAlways[FakeTypes.MultiImageTo3D] = "invalid_input"; break;
                case 4: sc.PostNoResponse[FakeTypes.Remesh] = true; break;
                case 5: sc.PostNoResponse[FakeTypes.Remesh] = false; break;
                case 6: sc.PostNoResponse[FakeTypes.Remesh] = true; sc.ListFailOnce = true; break;
                case 7: sc.Http402Once.Add(FakeTypes.Remesh); break;
                case 8: sc.FailAlways[FakeTypes.Rig] = "pose_estimation_failed"; break;
                case 9: sc.RigPoseFailed422 = true; break;
                case 10: sc.BrokenUrlType = FakeTypes.Rig; break;
                case 11: sc.BrokenUrlType = FakeTypes.Rig; sc.BrokenUrlAlways = true; break;
                case 12: sc.TailFixFail = "server_error"; break;
                case 13: sc.TailFixNoResponse = false; break;
            }

            if (reset)
            {
                Fake.Reset(sc, fakeBalance);
                statusLine = "가짜 서버 초기화 (작업·호출 횟수 비움)";
            }
            else
            {
                Fake.Balance = fakeBalance; // 저장 포함
                statusLine = $"시나리오 적용: {InjectNames[injectIdx]}";
            }
        }

        void DrawJob(PipeSlot s, DogCreationJob j)
        {
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField($"job {j.DogId}   {j.State}{(j.Confirmed ? " (확인함)" : "")}   사진 {j.PhotoCount}장   height {j.HeightMeters}   프롬프트 {j.PromptVersion}", EditorStyles.boldLabel);
            if (!MeshyDefaults.CanGenerate(j.PromptVersion))
                EditorGUILayout.HelpBox(MeshyDefaults.CannotGenerateMessage(j.PromptVersion) +
                                        "\n'진행'·'이어하기'(이미 만든 이미지로 3D부터)는 됨.", MessageType.Info);

            var pr = s.Progress;
            bool has = s.HasProgress;
            float preview = has && pr.Phase == PipelinePhase.Preview ? pr.Percent
                : j.Stage(StageNames.ImageToImage).Status == "SUCCEEDED" && j.PreviewImages.Count > 0 ? 100 : 0;
            float build = has && pr.Phase == PipelinePhase.Build ? pr.Percent
                : j.State == JobState.Done ? 100 : 0;
            var msg = has ? pr.Message + (pr.QueuePosition > 0 ? $" (대기열 {pr.QueuePosition}번째)" : "") : "";
            Bar(preview, $"리깅용 이미지 {preview:0}%{(has && pr.Phase == PipelinePhase.Preview ? "  " + msg : "")}");
            Bar(build, $"3D·리깅 {build:0}%{(has && pr.Phase == PipelinePhase.Build ? "  " + msg : "")}");

            foreach (var name in StageNames.Display)
            {
                var r = j.Stage(name);
                if (name == StageNames.TailFix && r.IsEmpty && j.TailFixAttempts == 0) continue;
                if (name == StageNames.TailFix2 && r.IsEmpty && j.TailFix2Attempts == 0) continue;
                var id = r.TaskId == null ? "-" : r.TaskId.Length > 12 ? r.TaskId.Substring(0, 12) : r.TaskId;
                var line = $"{name,-18} {r.Mode ?? "-",-6} {id,-13} {r.Status ?? "-"} {r.Progress}%";
                if (r.RetryCount > 0) line += $"  재시도(이전 {r.RetryOf})";
                if (r.Error != null) line += $"  ! {r.Error}";
                EditorGUILayout.LabelField(line, EditorStyles.miniLabel);
            }
            if (j.TailChecks.Count > 0 || j.TailFixAttempts > 0)
            {
                var input = j.TailFix2Used ? "2번째 재생성본" : j.TailFixUsed ? "1번째 처리본" : "원래 이미지";
                EditorGUILayout.LabelField($"꼬리: 이미지 세트 {j.ImageSet}, 경로 {j.TailFixRoute ?? "-"}, 꼬리 처리 {j.TailFixTotalAttempts}/{MeshyDefaults.TailFixRounds}번" +
                                           $"{(j.TailFixPrompt != null ? $" (1번째 {j.TailFixPrompt}" + (j.TailFix2Prompt != null ? $", 2번째 {j.TailFix2Prompt})" : ")") : "")}, " +
                                           $"3D 입력 {input}", EditorStyles.miniLabel);
                // AI 판단 + 코드 검사(뿌리 위치, 틈), 최근 것부터. note = 곧은 꼬리 검사(tc-v5) 관찰 칸
                foreach (var (text, note) in j.TailLog().Take(DogCreationJob.MaxTailLogPerSet))
                {
                    EditorGUILayout.LabelField("  " + text, EditorStyles.wordWrappedMiniLabel);
                    if (note != null) EditorGUILayout.LabelField("      " + note, EditorStyles.wordWrappedMiniLabel);
                }
            }
            if (j.TailBlocked)
                EditorGUILayout.HelpBox($"{DogCreationPipeline.BlockedMessageOf(j)}\n('진행' 막힘: {j.TailBlockedReason})", MessageType.Warning);
            if (j.ShoulderHeightCm.HasValue)
                EditorGUILayout.LabelField($"어깨 높이 {j.ShoulderHeightCm}cm (저장만, height_meters 변환 전)", EditorStyles.miniLabel);
            if (j.Riggable == false)
                EditorGUILayout.LabelField($"예전 리깅 확인 (지금은 안 봄): riggable=false  reasons [{string.Join(", ", j.RigReasons ?? new List<string>())}]", EditorStyles.miniLabel);
            if (j.LastError != null)
                EditorGUILayout.HelpBox(j.LastError.ToString(), j.State == JobState.Paused ? MessageType.Warning : MessageType.Error);
            if (j.State == JobState.Done)
                EditorGUILayout.LabelField($"모델: {j.ModelFile}", EditorStyles.miniLabel);

            var i2i = j.Stage(StageNames.ImageToImage);
            if (!s.Fake && i2i.Status == "SUCCEEDED" && i2i.TaskId != null)
            {
                // 요청은 보내지 않음. 단계별 탭에 채우기만 (tail-detach = 자동 수정과 같은 문구, tail-fur-fix = 비교용).
                // 만료된 작업은 input_task_id로 고칠 수 없으므로 버튼을 끔 (job.json의 expires_at 기준, 네트워크 없음)
                var exp = ExpiryNote(i2i, out var expired);
                EditorGUILayout.LabelField($"리깅용 이미지 작업 {i2i.TaskId}: {exp}", EditorStyles.miniLabel);
                if (expired)
                    EditorGUILayout.HelpBox("이미지 작업이 만료돼 '이전 이미지 고치기'(input_task_id)를 쓸 수 없음. " +
                                            "아래 '이 job 사진으로 다시 만들기 시험'으로 새 이미지를 만든 뒤 그 작업에 고치기를 거는 방식을 씀. " +
                                            "만료가 의심되면 단계별 탭 'GET'(무료)으로 확인.", MessageType.Info);
                using (new EditorGUILayout.HorizontalScope())
                using (new EditorGUI.DisabledScope(expired))
                {
                    if (GUILayout.Button("이 job 이미지를 '이전 이미지 고치기'로 (tail-detach, 요청 안 보냄)"))
                        PrepareFix(j, MeshyDefaults.TailDetachVersion);
                    if (GUILayout.Button("… (tail-fur-fix 비교용, 요청 안 보냄)"))
                        PrepareFix(j, MeshyDefaults.TailFurFixVersion);
                }
            }
            if (!s.Fake && j.InputPhotos().Length > 0)
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button($"이 job 사진으로 다시 만들기 시험 (사진 {j.InputPhotos().Length}장, 단계별 탭 채우기, 요청 안 보냄)"))
                        PrepareRegenTrial(j);
                    // 12/22: 425d처럼 꼬리 끝·털이 엉덩이로 내려와 닿은 job으로 v3h2 시험 (12/22 밤부터 재생성 상수는 v3i5라 이름을 직접 씀)
                    if (GUILayout.Button("… v3h2로 (요청 안 보냄)", GUILayout.Width(150)))
                        PrepareRegenTrial(j, "v3h2");
                    // 12/22 밤: 꼬리를 곧게 뻗은 이미지 → 앱에서 뼈로 말기 방향 시험
                    if (GUILayout.Button($"… {TailStraightTrialVersion}로 (요청 안 보냄)", GUILayout.Width(150)))
                        PrepareRegenTrial(j, TailStraightTrialVersion);
                    // 12/22 밤: 곧은 꼬리 + 꼬리 털 양은 사진 기준 (v3i2에서 포메 꼬리 털이 매끈해짐)
                    if (GUILayout.Button($"… {TailStraightFurTrialVersion}로 (요청 안 보냄)", GUILayout.Width(150)))
                        PrepareRegenTrial(j, TailStraightFurTrialVersion);
                    // 12/22 밤: v3i3가 꼬리를 다시 말아 올림 → 털 기준을 몸 털로, 곧은 꼬리 앞·뒤 강조
                    if (GUILayout.Button($"… {TailStraightBodyFurTrialVersion}로 (요청 안 보냄)", GUILayout.Width(150)))
                        PrepareRegenTrial(j, TailStraightBodyFurTrialVersion);
                    // 12/22 밤: v3i4 꼬리는 성공, 털 색이 흔들림 → 색과 무늬만 사진에 묶음
                    if (GUILayout.Button($"… {TailStraightColorTrialVersion}로 (요청 안 보냄)", GUILayout.Width(150)))
                        PrepareRegenTrial(j, TailStraightColorTrialVersion);
                }

            DrawPreviews(j);
        }

        /// <summary>곧은 꼬리 시험 프롬프트 (시험용 버튼만. 파이프라인 기본값·자동 재생성 상수와 무관)</summary>
        const string TailStraightTrialVersion = "v3i2";
        /// <summary>곧은 꼬리 + 꼬리 털 양 사진 기준 시험 프롬프트 (시험용 버튼만)</summary>
        const string TailStraightFurTrialVersion = "v3i3";
        /// <summary>곧은 꼬리(앞·뒤 강조) + 꼬리 털은 몸 털 기준 시험 프롬프트 (시험용 버튼만)</summary>
        const string TailStraightBodyFurTrialVersion = "v3i4";
        /// <summary>v3i4 + 털 색과 무늬는 사진 그대로 시험 프롬프트 (시험용 버튼만)</summary>
        const string TailStraightColorTrialVersion = "v3i5";

        static void Bar(float percent, string label)
        {
            var r = EditorGUILayout.GetControlRect(false, 18);
            EditorGUI.ProgressBar(r, Mathf.Clamp01(percent / 100f), label);
        }

        void DrawPreviews(DogCreationJob j)
        {
            var files = j.PreviewFiles();
            var key = string.Join("|", files.Select(f => File.Exists(f) ? f + File.GetLastWriteTimeUtc(f).Ticks : f));
            if (key != previewKey)
            {
                previewKey = key;
                ClearPreviewTextures();
                previewTex = files.Where(File.Exists).Select(f =>
                {
                    var t = new Texture2D(2, 2) { hideFlags = HideFlags.HideAndDontSave };
                    t.LoadImage(File.ReadAllBytes(f));
                    return t;
                }).ToArray();
            }
            if (previewTex.Length == 0) return;

            var which = j.TailFix2Used ? " (꼬리 2번째 재생성본)" : j.TailFixUsed ? " (꼬리 자동 수정본)" : "";
            EditorGUILayout.LabelField(j.State == JobState.AwaitingConfirm ? $"리깅용 이미지{which} 확인: '진행' 또는 '다시 만들기'" : $"리깅용 이미지{which}", EditorStyles.miniBoldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                foreach (var t in previewTex)
                {
                    var r = GUILayoutUtility.GetRect(128, 128, GUILayout.Width(128), GUILayout.Height(128));
                    GUI.DrawTexture(r, t, ScaleMode.ScaleToFit);
                }
                GUILayout.FlexibleSpace();
            }
        }

        void ClearPreviewTextures()
        {
            foreach (var t in previewTex)
                if (t != null) Object.DestroyImmediate(t);
            previewTex = Array.Empty<Texture2D>();
            previewKey = null;
        }

        // ---------------- 실행 ----------------
        async Task DoPipeStart(PipeSlot s)
        {
            s.Pipeline = NewPipeline(s); // 지금 고른 프롬프트로
            s.HasProgress = false;
            try
            {
                await s.Pipeline.StartAsync(photos.ToList(), rigHeight, cts.Token);
            }
            finally
            {
                RefreshJobs();
            }
        }

        /// <summary>12/7 run.js로 A/B/C를 리깅할 때 보낸 height_meters (run.js RIG_HEIGHT_METERS)</summary>
        const float Run0712HeightMeters = 0.5f;

        /// <summary>사진 D(포메라니안, 말린 꼬리 시험)에 쓸 height_meters</summary>
        const float PomHeightMeters = 0.5f;

        /// <summary>Tools/meshy-test/input/{set}의 사진으로 목록을 바꾸고 프롬프트(와 높이)를 고름. 화면만 바꾸고 Meshy 호출은 없음.
        /// heightMeters가 null이면 높이 칸은 그대로 둠.</summary>
        void FillPhotoSet(string set, string promptVersion, float? heightMeters, params string[] names)
        {
            var dir = Path.Combine(ProjectRoot, "Tools", "meshy-test", "input", set);
            var files = names.Select(f => Path.Combine(dir, f)).ToList();
            var missing = files.Where(f => !File.Exists(f)).ToList();
            if (missing.Count > 0)
            {
                errorLine = $"사진 {set} 없음: " + string.Join(", ", missing);
                return;
            }
            photos.Clear();
            photos.AddRange(files);
            pipePromptIdx = MeshyDefaults.PromptIndex(promptVersion);
            if (heightMeters.HasValue) rigHeight = heightMeters.Value;
            statusLine = $"사진 {set} {files.Count}장({string.Join(", ", names)}) + 프롬프트 {promptVersion}" +
                         $"{(heightMeters.HasValue ? $" + height_meters {heightMeters.Value}" : "")} 준비됨. '시작'을 누르면 확인 창이 뜸";
        }

        /// <summary>단계별 탭의 '이전 이미지 고치기'에 이 job의 image-to-image id·모델·수정 프롬프트를 채우고 탭을 옮김. 요청은 보내지 않음.
        /// 고친 결과는 별도 작업이라 job에는 들어가지 않음.</summary>
        void PrepareFix(DogCreationJob j, string editVersion)
        {
            var idx = Array.FindIndex(StepPrompts, p => p.Version == editVersion);
            if (idx < 0)
            {
                errorLine = $"수정 프롬프트 없음: {editVersion}";
                return;
            }
            i2iFixMode = true;
            fixInput = j.Stage(StageNames.ImageToImage).TaskId;
            stepPromptIdx = idx;
            // 결과를 시험 세트로 저장할 수 있게 (원본 job의 view_*와 나란히 비교)
            trialCtx = new TrialContext { Kind = TailTrial.KindEdit, JobId = j.DogId, JobDir = j.Dir };
            i2iModel = j.ImageModel ?? MeshyDefaults.ImageModel;
            showPrompt = true;
            tab = Tab.Steps;
            statusLine = $"고치기 준비: job {j.DogId} (프롬프트 {j.PromptVersion}) image-to-image {fixInput}, {i2iModel}, {editVersion}. '고치기 생성'을 누르면 확인 창이 뜸";
        }

        void SimulateRestart()
        {
            // 가짜 탭의 파이프라인·가짜 클라이언트 객체를 버리고 job.json과 가짜 서버 상태 파일에서 다시 읽음
            var s = fakeSlot;
            s.Pipeline = null;
            fake = null;
            s.HasProgress = false;
            if (s.Job != null) s.Job = DogCreationJob.Load(s.Job.Dir);
            RefreshJobs();
            statusLine = "앱 재시작 흉내: job.json과 가짜 서버 상태를 다시 읽음. '이어하기'로 계속";
        }

        void DiscardJob(PipeSlot s)
        {
            var job = s.Job;
            var note = s.Fake ? "" : "\n\nMeshy 서버 작업은 취소되지 않고, 이미 쓴 크레딧은 돌아오지 않음.";
            if (!EditorUtility.DisplayDialog("job 폐기", $"{job.DogId} 폴더를 지웁니다.\n{job.Dir}{note}", "폐기", "취소"))
                return;
            job.Delete();
            s.Job = null;
            s.HasProgress = false;
            RefreshJobs();
            statusLine = "job 폐기함";
        }

        async Task DoFakeCheck()
        {
            pipeCheckLine = "실행 중...";
            var (ok, report) = await MeshyPipelineFakeCheck.Run((name, passed) =>
            {
                statusLine = $"점검: {(passed ? "OK" : "FAIL")} {name}";
                Repaint();
            });
            Debug.Log(report);
            pipeCheckLine = ok ? "전체 통과" : "실패 있음 (콘솔 참고)";
            if (!ok) errorLine = report;
        }
    }
}
