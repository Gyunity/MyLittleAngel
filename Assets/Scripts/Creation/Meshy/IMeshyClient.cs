using System.Threading;
using System.Threading.Tasks;

namespace MyLittleAngel.Creation.Meshy
{
    /// <summary>
    /// Meshy v2 호출. 개발 단계는 MeshyDirectClient(키 직접 사용),
    /// 출시 단계는 서버 프록시 구현으로 바꿔 끼우는 지점.
    /// 실패는 MeshyException으로 던짐.
    /// </summary>
    public interface IMeshyClient
    {
        /// <summary>가짜 서버(크레딧 없음). job.json의 mode(fake/real)를 정하고, 다른 모드 job을 이어 가지 않게 막는 데 씀</summary>
        bool IsFake { get; }

        Task<MeshyCreateResult> CreateImageToImage(ImageToImageRequest req, CancellationToken ct = default);
        Task<MeshyCreateResult> CreateMultiImageTo3D(MultiImageTo3DRequest req, CancellationToken ct = default);
        Task<MeshyCreateResult> CreateRemesh(RemeshRequest req, CancellationToken ct = default);
        Task<MeshyCreateResult> CreateRigCheck(RigCheckRequest req, CancellationToken ct = default);
        Task<MeshyCreateResult> CreateRig(RigRequest req, CancellationToken ct = default);

        Task<MeshyGetResult> GetTask(string taskId, CancellationToken ct = default);
        /// <param name="type">image-to-image, multi-image-to-3d, remesh, rigging ... (null이면 전체)</param>
        Task<MeshyTaskList> ListTasks(string type, int pageSize = 10, CancellationToken ct = default);
        Task<MeshyBalance> GetBalance(CancellationToken ct = default);
    }
}
