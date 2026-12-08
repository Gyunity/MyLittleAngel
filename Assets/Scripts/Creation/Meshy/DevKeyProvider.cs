#if UNITY_EDITOR || MESHY_DIRECT_CLIENT // 기기 개발 빌드는 Player Settings에 MESHY_DIRECT_CLIENT 추가 (DEVELOPMENT_BUILD는 Unity 6.6에서 deprecated)
using System;
using System.IO;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace MyLittleAngel.Creation.Meshy
{
    /// <summary>
    /// 개발용 키 공급.
    /// 에디터: 프로젝트 루트 .env의 MESHY_API_KEY (run.js readApiKey와 같은 규칙).
    /// 기기 개발 빌드: persistentDataPath/meshy.local.json {"MESHY_API_KEY":"..."} (adb push로 넣음).
    /// StreamingAssets·Resources에는 절대 두지 않음 (APK에 포함됨).
    /// </summary>
    public class DevKeyProvider : IMeshyKeyProvider
    {
        const string KeyName = "MESHY_API_KEY";
        static readonly Regex EnvLine = new(@"^\s*MESHY_API_KEY\s*=\s*(.*)\s*$");

        public bool TryGetKey(out string key, out string source)
        {
#if UNITY_EDITOR
            source = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".env"));
            key = ReadEnv(source);
#else
            source = Path.Combine(Application.persistentDataPath, "meshy.local.json");
            key = ReadJson(source);
#endif
            return !string.IsNullOrEmpty(key);
        }

        static string ReadEnv(string path)
        {
            if (!File.Exists(path)) return null;
            foreach (var raw in File.ReadAllLines(path))
            {
                var line = raw.TrimStart('﻿');
                var m = EnvLine.Match(line);
                if (m.Success) return StripQuotes(m.Groups[1].Value);
            }
            return null;
        }

        static string ReadJson(string path)
        {
            if (!File.Exists(path)) return null;
            try
            {
                var o = JObject.Parse(File.ReadAllText(path).TrimStart('﻿'));
                return StripQuotes((string)o[KeyName]);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Meshy] {path} 읽기 실패: {e.Message}");
                return null;
            }
        }

        static string StripQuotes(string s)
        {
            if (s == null) return null;
            s = s.Trim();
            if (s.Length > 0 && (s[0] == '"' || s[0] == '\'')) s = s.Substring(1);
            if (s.Length > 0 && (s[^1] == '"' || s[^1] == '\'')) s = s.Substring(0, s.Length - 1);
            return s.Trim();
        }
    }
}
#endif
