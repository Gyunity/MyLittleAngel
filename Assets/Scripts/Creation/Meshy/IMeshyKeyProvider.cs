namespace MyLittleAngel.Creation.Meshy
{
    /// <summary>Meshy API 키 공급. 출시 단계에서는 서버 프록시로 바뀌어 앱에 키가 없음.</summary>
    public interface IMeshyKeyProvider
    {
        /// <param name="source">키를 읽은 위치 (로그·디버그 창 표시용. 키 자체는 표시하지 않음)</param>
        bool TryGetKey(out string key, out string source);
    }

    public static class MeshyKeyUtil
    {
        /// <summary>끝 4자리만 보이게 가림</summary>
        public static string Mask(string key) =>
            string.IsNullOrEmpty(key) ? "(없음)" : key.Length <= 4 ? "****" : "****" + key.Substring(key.Length - 4);
    }
}
