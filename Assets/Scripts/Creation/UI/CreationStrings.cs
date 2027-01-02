// 6일차: 보호자 생성 화면 문구를 한곳에 모음 (planning.md 글로벌 준비: 나중에 영어 추가).
// 보호자에게는 크레딧·꼬리 판단 같은 내부 단계 이름을 보이지 않음 (Docs/day6-plan.md 1장).
namespace MyLittleAngel.Creation.UI
{
    public static class CreationStrings
    {
        public const string OpenButton = "내 강아지 만들기";
        public const string Close = "닫기";
        public const string Back = "이전";
        public const string Next = "다음";

        // 1. 사진
        public const string PhotosTitle = "사진을 골라 주세요";
        public const string PhotosGuide = "1~3장. 밝은 곳에서 찍은, 입을 다문 사진이 좋아요.\n몸 전체가 나온 사진을 한 장 넣어 주세요.";
        public const string AddPhoto = "사진 추가";
        public const string AddFromInputFolder = "input 폴더 사진 불러오기";
        public const string FillSample = "샘플 사진 A (개발용)";
        public const string RemovePhoto = "빼기";
        public static string PhotoCount(int n, int max) => $"{n} / {max}장";

        // 2. 키
        public const string HeightTitle = "어깨 높이를 알려 주세요";
        public const string HeightGuide = "바닥에서 어깨(앞다리 위 등선)까지의 높이예요. 이 크기로 내 방에 나타나요.";
        public const string HeightPlaceholder = "예: 35";
        public const string HeightUnit = "cm";
        public static readonly string HeightInvalid = $"{ShoulderHeightRange.MinCm}~{ShoulderHeightRange.MaxCm} 사이의 숫자로 적어 주세요";
        public const string StartCreate = "만들기 시작";

        // 3. 진행
        public const string ProgressTitle = "만들고 있어요";
        public const string StepImage = "이미지 만드는 중";
        public const string StepTailCheck = "꼬리 확인 중";
        public const string Step3D = "3D 만드는 중";
        public const string StepRig = "리깅 중";
        public const string StepDone = "완료";
        public static string Queue(int n) => $"대기열 {n}번째";
        public const string Stop = "잠시 멈추기";

        // 4. 확인
        public const string ConfirmTitle = "이 모습으로 만들까요?";
        public const string ConfirmGuide = "앞·옆·뒤 모습이에요. 이 그림으로 3D 강아지를 만들어요.";
        public const string ConfirmOk = "괜찮아요";
        public const string ConfirmRemake = "다시 만들기";
        /// <summary>12/22: 꼬리 문제(몸에 붙음, 뿌리 위치 실패)로 3D로 넘어가지 않을 때 (파이프라인 문구와 같음)</summary>
        public const string ConfirmTailBlocked = Pipeline.DogCreationPipeline.TailBlockedMessage;
        /// <summary>12/22 밤: 재생성본 꼬리 확인(tc-v5)을 다시 해도 못 해서 막을 때 (파이프라인 문구와 같음)</summary>
        public const string ConfirmTailUnchecked = Pipeline.DogCreationPipeline.TailUncheckedMessage;
        public const string ConfirmChangePhotos = "사진 바꾸기";
        public const string ConfirmExpired ="이 그림은 보관 기간이 지나서 3D로 만들 수 없어요. 다시 만들기를 눌러 새 그림을 만들어 주세요.";

        // 앱을 다시 켰을 때 (끝나지 않은 강아지)
        public const string ResumeTitle = "만들던 강아지가 있어요";
        public const string ResumeGuide = "이어서 만들면 이미 끝난 부분은 다시 하지 않아요.";
        public const string ResumeContinue = "이어서 만들기";
        public const string ResumeNew = "새로 만들기";
        public const string ResumeAtConfirm = "그림 확인을 기다리고 있어요";
        public const string ResumeAtBuild = "3D로 만드는 중에 멈췄어요";
        public const string ResumeAtImage = "그림을 만드는 중에 멈췄어요";
        public static string ResumeStarted(string localTime) => $"{localTime}에 시작";

        // 완료
        public const string DoneTitle = "완성됐어요!";
        public const string LoadToRoom = "내 방에 불러오기";
        public const string Loaded = "불러왔어요. 바닥을 눌러 강아지를 놓아 주세요.";
        public const string LoadFailed = "불러오지 못했어요";
        public const string NewDog = "처음으로";

        // AR 바닥 (FloorPlacementUI)
        public const string FloorReplace = "강아지 옮기기";
        public const string FloorCancel = "취소";
        public const string FloorRescan = "바닥 새로 찾기";
        public const string FloorShowArea = "바닥 영역 켜기";
        public const string FloorHideArea = "바닥 영역 끄기";
        public const string FloorSearching = "휴대폰을 천천히 움직이며 바닥을 비춰 주세요";
        public const string FloorTapToPlace = "강아지를 놓을 바닥을 눌러 주세요";
        public const string FloorTapToMove = "강아지를 옮길 바닥을 눌러 주세요";

        // 우리 아이 방 (MemorialSpace)
        public const string SpaceToRoom = "우리 아이 방";
        public const string SpaceToAr = "AR로 보기";
        public const string RoomLoading = "강아지를 데려오고 있어요";
        public const string RoomDefaultName = "우리 강아지";
        public const string RoomPhotoEmpty = "사진이 여기에 걸려요";

        // 추억의 장소 (PlaceSpace)
        public const string SpaceToPlace = "추억의 장소";
        public const string PlaceTitle = "추억의 장소";
        public const string PlaceGuide = "함께했던 곳의 사진을 골라 주세요.\n바닥이 멀리까지 보이는 사진이 좋아요.";
        public const string PlaceChange = "다른 사진 고르기";
        public const string PlaceUnavailable = "이 기기에서는 사진을 고를 수 없어요";

        // 액자 사진 (PhotoFrameEditor)
        public const string FrameTitle = "액자 사진";
        public const string FrameGuide = "모서리를 끌어 자르고, 안쪽을 끌어 자리를 옮겨요";
        public const string FramePick = "사진 고르기";
        public const string FrameOriginal = "만들 때 쓴 사진";
        public const string FrameTurn = "90도 돌리기";
        public const string FrameWhole = "전체 보기";
        public const string FrameSave = "걸기";
        public const string FrameEmpty = "액자에 걸 사진을 골라 주세요";
        public const string FrameReadFailed = "이 사진은 열 수 없어요. 다른 사진을 골라 주세요";
        public const string FrameSaveFailed = "저장하지 못했어요. 다시 눌러 주세요";

        // 오류
        public const string ErrorTitle = "잠깐 멈췄어요";
        public const string Resume = "이어하기";
        public const string Restart = "처음으로";
        public const string ErrStopped = "멈췄어요. 이어하기를 누르면 하던 곳부터 계속해요.";
        public const string ErrNetwork = "연결이 끊겼어요. 인터넷을 확인한 뒤 이어하기를 눌러 주세요.";
        public const string ErrCredits = "만들기 횟수가 부족해요.";
        public const string ErrSetting = "설정 오류예요. (개발: 키 확인)";
        public const string ErrPhoto = "이 사진으로는 만들기 어려워요. 다른 사진으로 다시 해 주세요.";
        public const string ErrNotRiggable = "뼈대를 넣기 어려운 모습이에요. 네 다리로 서 있는 사진으로 다시 만들어 주세요.";
        public const string ErrGeneric = "문제가 생겼어요. 이어하기를 눌러 다시 시도해 주세요.";

        // 비용 확인 (실제 모드, 개발용 화면. 출시 화면 문구는 결제 방식을 정한 뒤)
        public const string SpendTitle = "[개발] 유료 요청 확인";
        public const string SpendGuide = "아래 요청을 보내면 Meshy 크레딧을 씁니다. 실패한 작업은 환불됩니다.";
        public const string SpendOk = "진행 (크레딧 사용)";
        public const string SpendCancel = "취소";
        public const string SpendLowBalance = "잔액이 최대 예상 크레딧보다 적어요";
        public const string SpendDeclined = "취소했어요. 유료 요청은 보내지 않았어요.";

        // 개발용 (모드)
        public const string DevFakeMode = "가짜 시험 모드 (크레딧 없음)";
        public const string DevRealMode = "실제 모드 (Meshy 크레딧 사용)";
        public const string DevToReal = "실제 모드로";
        public const string DevToFake = "가짜 시험으로";
        public const string DevRealUnavailable = "이 빌드에는 실제 모드가 없음 (MESHY_DIRECT_CLIENT)";
        public static string DevTail(string label) => $"꼬리 판단: {label}";
        public static string DevStageSec(float s) => $"단계 소요 {s:0.#}초";
    }
}
