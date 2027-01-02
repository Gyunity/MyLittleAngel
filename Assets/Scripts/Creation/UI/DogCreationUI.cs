// 6일차: 보호자 생성 화면 (uGUI를 코드로 만듦 → 씬 파일을 손으로 고치지 않음). 상태와 흐름은 DogCreationFlow.
// 붙이는 법: 메뉴 Tools/Dog Creation/생성 화면 추가 (현재 씬). SampleScene처럼 AR이 없는 씬에서도 가짜 시험이 끝까지 돌아감.
// 한글 폰트: 12/17부터 KoreanFonts(Noto Sans KR, Resources/Fonts). font·boldFont 칸에 넣으면 그걸 씀.
//   FontStyle.Bold로 부른 글자는 Bold 폰트 파일로 그림 (가짜 굵게 대신).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MyLittleAngel.Creation.Meshy;
using MyLittleAngel.Creation.Pipeline;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace MyLittleAngel.Creation.UI
{
    public class DogCreationUI : MonoBehaviour, IScreenBlocker
    {
        [Tooltip("비우면 KoreanFonts.Regular (Noto Sans KR Regular)")]
        [SerializeField] Font font;
        [Tooltip("제목·버튼 등 굵은 글자. 비우면 KoreanFonts.Bold (Noto Sans KR Bold)")]
        [SerializeField] Font boldFont;
        [Tooltip("Play를 누르면 바로 생성 화면을 염 (에디터 시험용). 끄면 아래 '내 강아지 만들기' 버튼만 보임")]
        [SerializeField] bool openOnStart = true;
        [Tooltip("완료 뒤 '내 방에 불러오기'에 씀. 비우면 씬에서 찾음 (없으면 버튼을 숨김)")]
        [SerializeField] GlbRuntimeLoader loader;

        static readonly Color Bg = new(0.97f, 0.96f, 0.94f, 1f);
        static readonly Color Ink = new(0.16f, 0.15f, 0.14f, 1f);
        static readonly Color Muted = new(0.45f, 0.43f, 0.41f, 1f);
        static readonly Color Primary = new(0.93f, 0.55f, 0.36f, 1f);
        static readonly Color Secondary = new(0.87f, 0.85f, 0.82f, 1f);
        static readonly Color Done = new(0.30f, 0.58f, 0.38f, 1f);
        static readonly Color Warn = new(0.80f, 0.30f, 0.25f, 1f);
        static readonly Color DevBg = new(0.90f, 0.92f, 0.96f, 1f);

        static DogCreationUI instance;

        DogCreationFlow flow;
        RectTransform panel, content, openButton;
        RectTransform safeRoot, viewport;  // Screen.safeArea에 맞춤 (상태 표시줄·노치·아래 내비게이션 피함)
        Rect appliedSafe;
        Vector2Int appliedScreen;
        bool open, dirty = true;
        CreationScreen? drawn;
        string note;          // 화면 안 짧은 안내 (입력 오류 등)
        bool loading;

        // 진행 화면에서 매번 다시 만들지 않고 값만 바꾸는 것
        readonly List<Text> stepTexts = new();
        RectTransform barFill;
        Text barLabel;
        InputField heightInput;
        readonly List<Texture2D> textures = new();

        ScreenBlockers blockers;

        /// <summary>생성 화면이 열려 있음. 터치를 가리는지는 ScreenBlockers에 묻는다</summary>
        public static bool IsOpen => instance != null && instance.isActiveAndEnabled && instance.open;

        /// <summary>강아지를 만드는 중 (씬을 옮기면 끊기므로 막음)</summary>
        public static bool IsBusy => instance != null && instance.flow != null && instance.flow.Busy;

        public bool IsFullScreen => open;

        /// <summary>닫혀 있을 때의 '내 강아지 만들기' 버튼 (열려 있으면 IsFullScreen)</summary>
        public bool Blocks(Vector2 screenPos) =>
            openButton != null && openButton.gameObject.activeInHierarchy
            && RectTransformUtility.RectangleContainsScreenPoint(openButton, screenPos, null);

        void OnEnable() => (blockers = ScreenBlockers.FindOrCreate()).Register(this);

        void OnDisable()
        {
            if (blockers != null) blockers.Unregister(this);
        }

        void Awake()
        {
            instance = this;
            if (loader == null) loader = FindAnyObjectByType<GlbRuntimeLoader>(FindObjectsInactive.Include);
            if (font == null) font = KoreanFonts.Regular;
            if (boldFont == null) boldFont = KoreanFonts.Bold;
            flow = new DogCreationFlow();
            flow.Changed += () => dirty = true;
            EnsureEventSystem();
            BuildCanvas();
            // 우리 아이 방에서 AR로 돌아온 경우에는 만들기 화면으로 덮지 않는다
            SetOpen(openOnStart && !SelectedDog.Exists);
        }

        void OnDestroy()
        {
            flow?.Dispose();
            ClearTextures();
            if (instance == this) instance = null;
        }

        void Update()
        {
            ApplySafeArea();
            if (!open || !dirty) return;
            dirty = false;
            if (drawn == CreationScreen.Progress && flow.Screen == CreationScreen.Progress) UpdateProgress();
            else Rebuild();
        }

#if UNITY_EDITOR
        /// <summary>에디터: GLB 골라 불러오기 뒤 생성 화면을 숨김 (이번 Play에서만, 씬 값은 그대로).
        /// 만드는 중이면 '닫기' 버튼처럼 닫지 않고 false</summary>
        public static bool TryCloseForEditor()
        {
            if (!IsOpen) return true;
            if (instance.flow.Busy) return false;
            instance.SetOpen(false);
            return true;
        }
#endif

        void SetOpen(bool value)
        {
            open = value;
            panel.gameObject.SetActive(open);
            openButton.gameObject.SetActive(!open);
            dirty = true;
            drawn = null;
        }

        // =====================================================================
        // 화면
        // =====================================================================

        void Rebuild()
        {
            foreach (Transform c in content.Cast<Transform>().ToList())
            {
                c.SetParent(null, false);
                Destroy(c.gameObject);
            }
            ClearTextures();
            stepTexts.Clear();
            barFill = null;
            barLabel = null;
            heightInput = null;

            var top = Row(content, 90);
            AddText(top, "", 30);
            AddButton(top, CreationStrings.Close, () => SetOpen(false), false, !flow.Busy, 90, 220);

            switch (flow.Screen)
            {
                case CreationScreen.Photos: DrawPhotos(); break;
                case CreationScreen.Height: DrawHeight(); break;
                case CreationScreen.Progress: DrawProgress(); break;
                case CreationScreen.Confirm: DrawConfirm(); break;
                case CreationScreen.Done: DrawDone(); break;
                case CreationScreen.Error: DrawError(); break;
                case CreationScreen.Spend: DrawSpend(); break;
                case CreationScreen.ResumeOffer: DrawResumeOffer(); break;
            }
            if (!string.IsNullOrEmpty(note)) AddText(content, note, 34, FontStyle.Normal, Warn);
            if (!string.IsNullOrEmpty(flow.Notice)) AddText(content, flow.Notice, 34, FontStyle.Normal, Warn);
            DrawDev();
            drawn = flow.Screen;
        }

        void DrawPhotos()
        {
            AddText(content, CreationStrings.PhotosTitle, 60, FontStyle.Bold);
            AddText(content, CreationStrings.PhotosGuide, 36, FontStyle.Normal, Muted);
            AddText(content, CreationStrings.PhotoCount(flow.Photos.Count, DogCreationFlow.MaxPhotos), 36, FontStyle.Bold);

            for (int i = 0; i < flow.Photos.Count; i++)
            {
                int idx = i;
                var row = Row(content, 220);
                AddImage(row, flow.Photos[i], 220);
                AddText(row, Path.GetFileName(flow.Photos[i]), 32);
                AddButton(row, CreationStrings.RemovePhoto, () => { note = null; flow.RemovePhoto(idx); }, false, true, 110, 200);
            }

            bool canAdd = flow.Photos.Count < DogCreationFlow.MaxPhotos;
            if (PhotoPicker.Available) AddButton(content, CreationStrings.AddPhoto, PickPhoto, false, canAdd);
#if UNITY_EDITOR
            AddButton(content, CreationStrings.FillSample, FillSample, false, true, 100);
#endif
            AddButton(content, CreationStrings.AddFromInputFolder, AddFromInputFolder, false, canAdd, 100);
            AddButton(content, CreationStrings.Next, () => { note = null; flow.GoToHeight(); }, true, flow.PhotosReady);
        }

        void DrawHeight()
        {
            AddText(content, CreationStrings.HeightTitle, 60, FontStyle.Bold);
            AddText(content, CreationStrings.HeightGuide, 36, FontStyle.Normal, Muted);
            var row = Row(content, 140);
            heightInput = AddInput(row, flow.ShoulderCm?.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) ?? "", CreationStrings.HeightPlaceholder);
            var unit = AddText(row, CreationStrings.HeightUnit, 44, FontStyle.Bold).GetComponent<LayoutElement>();
            unit.preferredWidth = 120;
            unit.flexibleWidth = 0;

            var buttons = Row(content, 130);
            AddButton(buttons, CreationStrings.Back, () => { note = null; flow.BackToPhotos(); }, false);
            AddButton(buttons, CreationStrings.StartCreate, StartCreate, true, !flow.Busy);
        }

        void DrawProgress()
        {
            AddText(content, CreationStrings.ProgressTitle, 60, FontStyle.Bold);
            foreach (var (_, label) in DogCreationFlow.Steps)
                stepTexts.Add(AddText(content, label, 42));

            // 진행 막대
            var barBg = NewUI("Bar", content);
            barBg.gameObject.AddComponent<Image>().color = Secondary;
            Layout(barBg, 56);
            barFill = NewUI("Fill", barBg);
            barFill.gameObject.AddComponent<Image>().color = Primary;
            barFill.anchorMin = Vector2.zero;
            barFill.anchorMax = new Vector2(0, 1);
            barFill.offsetMin = barFill.offsetMax = Vector2.zero;
            barLabel = AddText(content, "", 32, FontStyle.Normal, Muted);

            AddButton(content, CreationStrings.Stop, flow.Stop, false, flow.Busy, 110);
            UpdateProgress();
        }

        void UpdateProgress()
        {
            int cur = (int)flow.Step;
            for (int i = 0; i < stepTexts.Count; i++)
            {
                var label = DogCreationFlow.Steps[i].Label;
                var t = stepTexts[i];
                if (i < cur) { t.text = "✓  " + label; t.color = Done; SetStyle(t, FontStyle.Normal); }
                else if (i == cur) { t.text = "●  " + label; t.color = Ink; SetStyle(t, FontStyle.Bold); }
                else { t.text = "○  " + label; t.color = Muted; SetStyle(t, FontStyle.Normal); }
            }
            if (barFill != null) barFill.anchorMax = new Vector2(Mathf.Clamp01(flow.Percent / 100f), 1);
            if (barLabel != null)
                barLabel.text = $"{flow.Detail} {flow.Percent:0}%" + (flow.QueuePosition > 0 ? $"  ({CreationStrings.Queue(flow.QueuePosition)})" : "");
        }

        void DrawConfirm()
        {
            AddText(content, CreationStrings.ConfirmTitle, 60, FontStyle.Bold);
            AddText(content, CreationStrings.ConfirmGuide, 36, FontStyle.Normal, Muted);
            var row = Row(content, 300);
            foreach (var f in flow.Job?.PreviewFiles() ?? Array.Empty<string>())
                AddImage(row, f, 300);

            if (flow.PreviewExpired)
            {
                // 이미지 작업이 만료돼 3D 입력으로 쓸 수 없음: 다시 만들기만
                AddText(content, CreationStrings.ConfirmExpired, 34, FontStyle.Normal, Warn);
                AddButton(Row(content, 140), CreationStrings.ConfirmRemake, () => _ = flow.RemakeAsync(), true, !flow.Busy);
                return;
            }
            if (flow.TailBlocked)
            {
                // 꼬리가 몸에 붙은 채: '괜찮아요'를 막고 다시 만들기·사진 바꾸기만
                AddText(content, flow.TailBlockedText, 34, FontStyle.Normal, Warn);
                var blocked = Row(content, 140);
                AddButton(blocked, CreationStrings.ConfirmChangePhotos, flow.ChangePhotos, false, !flow.Busy);
                AddButton(blocked, CreationStrings.ConfirmRemake, () => _ = flow.RemakeAsync(), true, !flow.Busy);
                AddButton(blocked, CreationStrings.ConfirmOk, () => { }, false, false);
                return;
            }
            var buttons = Row(content, 140);
            AddButton(buttons, CreationStrings.ConfirmRemake, () => _ = flow.RemakeAsync(), false, !flow.Busy);
            AddButton(buttons, CreationStrings.ConfirmOk, () => _ = flow.ConfirmAsync(), true, !flow.Busy);
        }

        /// <summary>앱을 켰을 때 끝나지 않은 job: 이어서 만들기 / 새로 만들기 (폴더는 지우지 않음)</summary>
        void DrawResumeOffer()
        {
            var job = flow.ResumeCandidate;
            AddText(content, CreationStrings.ResumeTitle, 60, FontStyle.Bold);
            AddText(content, CreationStrings.ResumeGuide, 36, FontStyle.Normal, Muted);
            if (job != null)
            {
                var first = job.PreviewFiles().FirstOrDefault(File.Exists)
                            ?? job.InputPhotos().FirstOrDefault();
                if (first != null) AddImage(Row(content, 300), first, 300);
                var where = job.State == JobState.AwaitingConfirm ? CreationStrings.ResumeAtConfirm
                    : job.Confirmed ? CreationStrings.ResumeAtBuild
                    : CreationStrings.ResumeAtImage;
                var started = DateTime.TryParse(job.CreatedUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out var t)
                    ? CreationStrings.ResumeStarted(t.ToLocalTime().ToString("M/d HH:mm"))
                    : "";
                AddText(content, where, 40, FontStyle.Bold);
                if (started != "") AddText(content, started, 32, FontStyle.Normal, Muted);
            }
            var buttons = Row(content, 140);
            AddButton(buttons, CreationStrings.ResumeNew, () => { note = null; flow.DismissSaved(); }, false, !flow.Busy);
            AddButton(buttons, CreationStrings.ResumeContinue, () => { note = null; _ = flow.ContinueSavedAsync(); }, true, !flow.Busy);
        }

        void DrawDone()
        {
            AddText(content, CreationStrings.DoneTitle, 64, FontStyle.Bold, Done);
            var job = flow.Job;
            var first = job?.PreviewFiles().FirstOrDefault();
            if (first != null) AddImage(Row(content, 300), first, 300);
            if (job?.ShoulderHeightCm is { } cm) AddText(content, $"어깨 높이 {cm:0.#}cm", 36, FontStyle.Normal, Muted);
            if (loader != null && job != null && File.Exists(job.ModelFile))
                AddButton(content, CreationStrings.LoadToRoom, () => LoadToRoom(job), true, !loading);
            if (job != null && File.Exists(job.ModelFile))
                AddButton(content, CreationStrings.SpaceToRoom, () => SpaceNavigator.Go(SpaceNavigator.RoomScene, job.ModelFile, job.ShoulderHeightCm ?? 0f), false, !loading);
            AddButton(content, CreationStrings.NewDog, () => { note = null; flow.Reset(); }, false);
        }

        void DrawError()
        {
            AddText(content, CreationStrings.ErrorTitle, 60, FontStyle.Bold);
            AddText(content, flow.ErrorMessage ?? CreationStrings.ErrGeneric, 38);
            if (flow.CanResume) AddButton(content, CreationStrings.Resume, () => _ = flow.ResumeAsync(), true, !flow.Busy);
            AddButton(content, CreationStrings.Restart, () => { note = null; flow.Reset(); }, false, !flow.Busy);
        }

        /// <summary>실제 모드: 유료 요청 전 비용 확인. 파이프라인이 답을 기다림 (진행 / 취소)</summary>
        void DrawSpend()
        {
            var plan = flow.PendingSpend;
            AddText(content, CreationStrings.SpendTitle, 56, FontStyle.Bold);
            AddText(content, CreationStrings.SpendGuide, 34, FontStyle.Normal, Muted);
            if (plan == null) return;
            AddText(content, plan.Reason, 36, FontStyle.Bold);
            AddText(content, $"최대 {plan.Credits}크레딧 · 잔액 {plan.Balance?.ToString() ?? "?"}", 44, FontStyle.Bold, Primary);
            if (plan.Balance is { } b && b < plan.Credits) AddText(content, CreationStrings.SpendLowBalance, 34, FontStyle.Bold, Warn);
            AddText(content, "단계: " + string.Join(" → ", plan.Stages), 30, FontStyle.Normal, Muted);
            if (!string.IsNullOrEmpty(flow.PendingSpendTail)) AddText(content, flow.PendingSpendTail, 30, FontStyle.Normal, Muted);
            AddText(content, "server_error·timeout은 같은 요청으로 1회 자동 재시도. 꼬리 판단이 실패하면 수정 없이 진행 (크레딧 안 씀).", 26, FontStyle.Normal, Muted);

            var buttons = Row(content, 140);
            AddButton(buttons, CreationStrings.SpendCancel, () => flow.AnswerSpend(false), false);
            AddButton(buttons, CreationStrings.SpendOk, () => flow.AnswerSpend(true), true);
        }

        /// <summary>개발용 칸: 모드, 가짜 시험 설정 또는 실제 모드 키 상태, 꼬리 판단·코드 검사 기록 (보호자 화면에는 나중에 숨김)</summary>
        void DrawDev()
        {
            var box = NewUI("Dev", content);
            box.gameObject.AddComponent<Image>().color = DevBg;
            var v = box.gameObject.AddComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(24, 24, 16, 16);
            v.spacing = 8;
            v.childControlWidth = v.childControlHeight = true;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;

            var modeRow = Row(box, 80);
            AddText(modeRow, $"[개발] {(flow.RealMode ? CreationStrings.DevRealMode : CreationStrings.DevFakeMode)}", 26, FontStyle.Bold, flow.RealMode ? Warn : Muted);
            if (DogCreationFlow.FakeModeAvailable && DogCreationFlow.RealModeAvailable)
                AddButton(modeRow, flow.RealMode ? CreationStrings.DevToFake : CreationStrings.DevToReal,
                    () => { note = null; flow.SetRealMode(!flow.RealMode); }, false, flow.CanSwitchMode, 80, 300);

            if (flow.RealMode)
            {
                AddText(box, flow.RealStatusLine, 24, FontStyle.Normal, Muted);
            }
            else
            {
                if (!DogCreationFlow.FakeModeAvailable) AddText(box, "가짜 시험은 에디터에서만 됨", 26, FontStyle.Normal, Warn);
                if (!DogCreationFlow.RealModeAvailable) AddText(box, CreationStrings.DevRealUnavailable, 24, FontStyle.Normal, Muted);
                var row = Row(box, 80);
                AddButton(row, CreationStrings.DevTail(flow.TailPresetLabel), flow.NextTailPreset, false, !flow.Busy, 80);
                AddButton(row, CreationStrings.DevStageSec(flow.FakeStageSeconds), () =>
                {
                    flow.FakeStageSeconds = flow.FakeStageSeconds < 1f ? 2f : flow.FakeStageSeconds < 4f ? 5f : 0.5f;
                    dirty = true;
                    drawn = null;
                }, false, !flow.Busy, 80, 280); // 폭 고정: 남는 폭을 글자가 긴 꼬리 판단 버튼에 줌
                AddText(box, "단계 소요는 다음 '만들기 시작'부터 적용", 24, FontStyle.Normal, Muted);
            }

            var job = flow.Job ?? flow.ResumeCandidate;
            if (job != null)
            {
                AddText(box, $"job {job.DogId} ({job.EffectiveMode}) {job.State} · 어깨 {job.ShoulderHeightCm?.ToString() ?? "-"}cm · 이미지 세트 {job.ImageSet} · " +
                             $"꼬리 {job.TailFixRoute ?? "-"}{(job.TailFix2Prompt != null ? "+" + job.TailFix2Prompt : "")} {job.TailFixTotalAttempts}/{MeshyDefaults.TailFixRounds} · " +
                             $"3D 입력 {(job.TailFix2Used ? "2번째 재생성본" : job.TailFixUsed ? "수정본" : "원래 이미지")}{(job.TailBlocked ? " · 막힘" : "")}", 24, FontStyle.Normal, Muted);
                foreach (var (text, _) in job.TailLog().Take(DogCreationJob.MaxTailLogPerSet))
                    AddText(box, "  " + text, 24, FontStyle.Normal, Muted);
            }
        }

        // =====================================================================
        // 동작
        // =====================================================================

        void StartCreate()
        {
            if (!flow.TrySetShoulder(heightInput != null ? heightInput.text : "", out var err))
            {
                note = err;
                drawn = null;
                dirty = true;
                return;
            }
            note = null;
            _ = flow.StartAsync();
        }

        void PickPhoto() => PhotoPicker.Pick(path =>
        {
            if (path == null || this == null) return;
            note = flow.TryAddPhoto(path, out var err) ? null : err;
            dirty = true;
            drawn = null;
        });

#if UNITY_EDITOR
        void FillSample()
        {
            var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Tools", "meshy-test", "input", "A"));
            foreach (var i in Enumerable.Range(0, flow.Photos.Count).Reverse()) flow.RemovePhoto(i);
            var errors = new List<string>();
            foreach (var n in new[] { "full.jpg", "face.jpg", "clothes.jpg" })
                if (!flow.TryAddPhoto(Path.Combine(dir, n), out var err)) errors.Add(err);
            note = errors.Count > 0 ? string.Join("\n", errors) : null;
            dirty = true;
            drawn = null;
        }
#endif

        /// <summary>기기 갤러리 연동 전 대안: persistentDataPath/input/의 jpg·png를 이름순으로</summary>
        void AddFromInputFolder()
        {
            var dir = Path.Combine(Application.persistentDataPath, "input");
            Directory.CreateDirectory(dir);
            var files = Directory.GetFiles(dir)
                .Where(PhotoPreprocessor.IsSupported)
                .OrderBy(f => f, StringComparer.Ordinal)
                .ToList();
            int added = 0;
            foreach (var f in files)
            {
                if (flow.Photos.Count >= DogCreationFlow.MaxPhotos) break;
                if (flow.TryAddPhoto(f, out _)) added++;
            }
            note = files.Count == 0 ? $"사진 없음: {dir}" : added == 0 ? "새로 넣은 사진 없음" : null;
            dirty = true;
            drawn = null;
        }

        async void LoadToRoom(DogCreationJob job)
        {
            loading = true;
            note = null;
            dirty = true;
            drawn = null;
            try
            {
                // 앞 강아지를 아직 불러오는 중이면 끝난 뒤에 바꾼다
                while (loader != null && loader.IsLoading) await System.Threading.Tasks.Task.Yield();
                if (this == null || loader == null) return;
                if (job.ShoulderHeightCm is { } cm) loader.SetShoulderHeightCm(cm);
                bool ok = await loader.LoadAsync(job.ModelFile);
                Debug.Log($"[DogCreationUI] {(ok ? "불러옴" : "불러오기 실패")}: {job.ModelFile} (어깨 {job.ShoulderHeightCm?.ToString() ?? "-"}cm)");
                if (ok) SetOpen(false);
                else note = CreationStrings.LoadFailed;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                note = CreationStrings.LoadFailed;
            }
            finally
            {
                loading = false;
                dirty = true;
                drawn = null;
            }
        }

        // =====================================================================
        // 만들기 도움
        // =====================================================================

        public static void EnsureEventSystem()
        {
            if (FindAnyObjectByType<EventSystem>() != null) return;
            var go = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            go.GetComponent<InputSystemUIInputModule>().AssignDefaultActions();
        }

        void BuildCanvas()
        {
            var go = new GameObject("DogCreationCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(transform, false);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080, 1920);
            scaler.matchWidthOrHeight = 0.5f;
            var root = (RectTransform)go.transform;

            // safeArea 영역 (앵커는 ApplySafeArea가 맞춤)
            safeRoot = NewUI("SafeArea", root);
            Stretch(safeRoot);

            // 닫혀 있을 때: 아래 가운데 버튼 (safeArea 아래쪽 기준)
            var ob = AddButton(safeRoot, CreationStrings.OpenButton, () => SetOpen(true), true);
            openButton = (RectTransform)ob.transform;
            openButton.anchorMin = openButton.anchorMax = new Vector2(0.5f, 0f);
            openButton.pivot = new Vector2(0.5f, 0f);
            openButton.sizeDelta = new Vector2(560, 130);
            openButton.anchoredPosition = new Vector2(0, 80);

            // 열려 있을 때: 화면 전체를 덮는 패널 + 세로 스크롤
            panel = NewUI("Panel", root);
            Stretch(panel);
            panel.gameObject.AddComponent<Image>().color = Bg;

            // 바탕은 화면 전체, 내용(스크롤 영역)은 safeArea 안 → '닫기' 등 위쪽 버튼이 상태 표시줄·노치에 가리지 않음
            viewport = NewUI("Viewport", panel);
            Stretch(viewport);
            viewport.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0); // 드래그를 받기 위함
            viewport.gameObject.AddComponent<RectMask2D>();

            content = NewUI("Content", viewport);
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = new Vector2(1, 1);
            content.pivot = new Vector2(0.5f, 1);
            content.offsetMin = content.offsetMax = Vector2.zero;
            var v = content.gameObject.AddComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(64, 64, 64, 64);
            v.spacing = 28;
            v.childControlWidth = v.childControlHeight = true;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scroll = panel.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 40;
            ApplySafeArea();
        }

        /// <summary>Screen.safeArea를 앵커로 옮김. 회전·해상도가 바뀔 때만 다시 계산</summary>
        void ApplySafeArea()
        {
            var sa = Screen.safeArea;
            var screen = new Vector2Int(Screen.width, Screen.height);
            if (sa == appliedSafe && screen == appliedScreen) return;
            if (screen.x <= 0 || screen.y <= 0) return;
            appliedSafe = sa;
            appliedScreen = screen;
            var min = new Vector2(sa.xMin / screen.x, sa.yMin / screen.y);
            var max = new Vector2(sa.xMax / screen.x, sa.yMax / screen.y);
            foreach (var rt in new[] { safeRoot, viewport })
            {
                if (rt == null) continue;
                rt.anchorMin = min;
                rt.anchorMax = max;
                rt.offsetMin = rt.offsetMax = Vector2.zero;
            }
        }

        static RectTransform NewUI(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        static LayoutElement Layout(RectTransform rt, float height, float width = -1)
        {
            // UnityEngine.Object는 ??로 비교하면 안 됨 (에디터의 가짜 null)
            if (!rt.gameObject.TryGetComponent<LayoutElement>(out var le)) le = rt.gameObject.AddComponent<LayoutElement>();
            if (height > 0) le.minHeight = le.preferredHeight = height;
            if (width > 0) le.minWidth = le.preferredWidth = width;
            return le;
        }

        RectTransform Row(Transform parent, float height)
        {
            var rt = NewUI("Row", parent);
            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 20;
            h.childAlignment = TextAnchor.MiddleLeft;
            h.childControlWidth = h.childControlHeight = true;
            // 남는 폭은 flexibleWidth가 있는 것(글자, 폭 없는 버튼, 입력칸)만 나눠 가짐. 사진·폭 고정 버튼은 그대로
            h.childForceExpandWidth = false;
            h.childForceExpandHeight = false;
            Layout(rt, height);
            return rt;
        }

        Text AddText(Transform parent, string s, int size, FontStyle style = FontStyle.Normal, Color? color = null)
        {
            var rt = NewUI("Text", parent);
            var t = rt.gameObject.AddComponent<Text>();
            t.fontSize = size;
            SetStyle(t, style);
            t.text = s;
            t.color = color ?? Ink;
            t.alignment = TextAnchor.MiddleLeft;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            rt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1;
            return t;
        }

        /// <summary>굵게는 Bold 폰트 파일로 (Noto Sans KR은 굵은 글꼴이 따로 있음). 기울임은 Regular에 가짜 기울임</summary>
        void SetStyle(Text t, FontStyle style)
        {
            bool bold = style == FontStyle.Bold || style == FontStyle.BoldAndItalic;
            bool realBold = bold && boldFont != null && boldFont != font;
            t.font = realBold ? boldFont : font;
            t.fontStyle = !realBold ? style : style == FontStyle.BoldAndItalic ? FontStyle.Italic : FontStyle.Normal;
        }

        Button AddButton(Transform parent, string label, Action onClick, bool primary, bool interactable = true, float height = 130, float width = -1)
        {
            var rt = NewUI("Button", parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = primary ? Primary : Secondary;
            var b = rt.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            b.interactable = interactable;
            b.onClick.AddListener(() => onClick());
            Layout(rt, height, width).flexibleWidth = width > 0 ? 0 : 1;

            var t = AddText(rt, label, 40, FontStyle.Bold, primary ? Color.white : Ink);
            t.alignment = TextAnchor.MiddleCenter;
            Stretch((RectTransform)t.transform);
            Destroy(t.GetComponent<LayoutElement>());
            // 한 줄에 맞춤: 버튼 높이에 맞춘 최대 크기에서 22까지 줄임 (두 줄로 넘쳐 버튼 밖으로 나가던 문제)
            var fit = t.gameObject.AddComponent<OneLineText>();
            fit.MaxSize = Mathf.Min(40, Mathf.FloorToInt(height * 0.4f));
            fit.MinSize = Mathf.Min(22, fit.MaxSize);
            return b;
        }

        InputField AddInput(Transform parent, string value, string placeholder)
        {
            var rt = NewUI("Input", parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = Color.white;
            var input = rt.gameObject.AddComponent<InputField>();
            input.targetGraphic = img;

            var text = AddText(rt, "", 48);
            Stretch((RectTransform)text.transform);
            ((RectTransform)text.transform).offsetMin = new Vector2(24, 0);
            text.supportRichText = false;
            var ph = AddText(rt, placeholder, 48, FontStyle.Italic, Muted);
            Stretch((RectTransform)ph.transform);
            ((RectTransform)ph.transform).offsetMin = new Vector2(24, 0);

            input.textComponent = text;
            input.placeholder = ph;
            input.contentType = InputField.ContentType.DecimalNumber;
            input.characterLimit = 5;
            input.text = value;
            Layout(rt, 130).flexibleWidth = 1;
            return input;
        }

        /// <summary>칸(size×size, 폭이 모자라면 줄어듦) 안에 비율을 지켜 그림. 칸이 줄어도 줄 밖으로 나가지 않음</summary>
        void AddImage(Transform parent, string file, float size)
        {
            var cell = NewUI("Image", parent);
            var le = Layout(cell, size, size);
            le.minWidth = 0;          // 한 줄의 사진 폭 합이 화면보다 넓으면 줄어들게 (세로로 긴 폰)
            le.flexibleWidth = 0;
            var rt = NewUI("Raw", cell);
            Stretch(rt);
            var raw = rt.gameObject.AddComponent<RawImage>();
            raw.raycastTarget = false;
            var fitter = rt.gameObject.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fitter.aspectRatio = 1f;
            try
            {
                var tex = new Texture2D(2, 2);
                var bytes = File.Exists(file) ? File.ReadAllBytes(file) : null;
                // 폰 사진은 EXIF 방향대로 바로 세워 보여 준다 (보내는 사진과 같게)
                if (bytes != null && PhotoOrientation.Read(bytes) != 1) bytes = PhotoPreprocessor.FromBytes(bytes).Jpeg;
                if (bytes != null && tex.LoadImage(bytes))
                {
                    textures.Add(tex);
                    raw.texture = tex;
                    fitter.aspectRatio = (float)tex.width / Mathf.Max(1, tex.height);
                }
                else Destroy(tex);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[DogCreationUI] 이미지 읽기 실패 {file}: {e.Message}");
            }
        }

        void ClearTextures()
        {
            foreach (var t in textures)
                if (t != null) Destroy(t);
            textures.Clear();
        }
    }
}
