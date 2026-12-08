// 무료 호출만으로 Meshy 클라이언트를 점검 (크레딧 사용 없음).
// 1) 잔액 2) log.json의 5종 작업 GET → output 필드 파싱 3) 작업 목록 응답 형태 4) 잘못된 키 → Auth
// 에디터: 메뉴 Tools/Meshy Free Check
// 배치:  Unity -batchmode -projectPath . -executeMethod MyLittleAngel.Creation.EditorTools.MeshyFreeCheck.RunBatch -logFile <log>
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using MyLittleAngel.Creation.Meshy;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace MyLittleAngel.Creation.EditorTools
{
    public static class MeshyFreeCheck
    {
        class FixedKey : IMeshyKeyProvider
        {
            public bool TryGetKey(out string key, out string source)
            {
                key = "msy_invalid_key_for_401_test";
                source = "점검용 잘못된 키";
                return true;
            }
        }

        [MenuItem("Tools/Meshy Free Check")]
        static async void RunMenu()
        {
            var (ok, report) = await Run();
            Debug.Log(report);
            EditorUtility.DisplayDialog("Meshy Free Check", ok ? "모두 통과 (콘솔 참고)" : "실패 항목 있음 (콘솔 참고)", "확인");
        }

        /// <summary>배치 모드 진입점. 끝나면 결과에 따라 종료 코드 0/1로 에디터를 닫음.</summary>
        public static void RunBatch()
        {
            var task = Run();
            EditorApplication.update += Wait;

            void Wait()
            {
                if (!task.IsCompleted) return;
                EditorApplication.update -= Wait;
                bool ok = !task.IsFaulted && task.Result.ok;
                Debug.Log(task.IsFaulted ? $"[MeshyFreeCheck] 예외: {task.Exception}" : task.Result.report);
                EditorApplication.Exit(ok ? 0 : 1);
            }
        }

        static async Task<(bool ok, string report)> Run()
        {
            var sb = new StringBuilder("[MeshyFreeCheck]\n");
            bool allOk = true;
            void Line(bool ok, string text)
            {
                allOk &= ok;
                sb.AppendLine($"  {(ok ? "OK  " : "FAIL")} {text}");
            }

            var keys = new DevKeyProvider();
            keys.TryGetKey(out var key, out var src);
            sb.AppendLine($"  키 {MeshyKeyUtil.Mask(key)} ({src})");
            var client = new MeshyDirectClient(keys) { Verbose = false };

            // 1. 잔액
            try
            {
                var b = await client.GetBalance();
                Line(true, $"잔액 {b.Balance}");
            }
            catch (Exception e) { Line(false, $"잔액: {e.Message}"); }

            // 2. log.json 작업 5종
            foreach (var (label, id) in LatestTaskPerLabel())
            {
                try
                {
                    var t = (await client.GetTask(id)).Task;
                    var o = t.Output;
                    string fields = label switch
                    {
                        "image-to-image" => $"image_urls={o?.ImageUrls?.Count ?? 0}장",
                        "multi-image-to-3d" or "image-to-3d" or "remesh" => $"model_urls.glb={(o?.ModelUrls?.Glb != null ? "있음" : "없음")}",
                        "rigging-check" => $"riggable={o?.Riggable} animation_type={o?.AnimationType} reasons=[{string.Join(",", o?.Reasons?.Select(r => r.Code) ?? Enumerable.Empty<string>())}]",
                        "rigging" => $"rigged={(o?.RiggedCharacterGlbUrl != null ? "있음" : "없음")} walking={(o?.BasicAnimations?.WalkingGlbUrl != null ? "있음" : "없음")}",
                        _ => "",
                    };
                    bool parsed = t.Status == MeshyTaskStatus.Succeeded && label switch
                    {
                        "image-to-image" => o?.ImageUrls?.Count > 0,
                        "rigging-check" => o?.Riggable != null,
                        "rigging" => o?.RiggedCharacterGlbUrl != null,
                        _ => o?.ModelUrls?.Glb != null,
                    };
                    var exp = t.ExpiresTime is { } e ? $"expires {e.ToLocalTime():MM-dd HH:mm}{(t.IsExpired(DateTimeOffset.UtcNow) ? " (만료)" : "")}" : "expires -";
                    Line(parsed, $"GET {label} ({t.Type}) {t.StatusRaw} credits={t.ConsumedCredits} {fields} {exp}");
                }
                catch (MeshyException e) { Line(false, $"GET {label} {id}: [{e.Kind}] {e.Message}"); }
                catch (Exception e) { Line(false, $"GET {label} {id}: {e.Message}"); }
            }

            // 3. 목록 (응답 형태 확인용)
            try
            {
                var list = await client.ListTasks("remesh", 2);
                var token = JToken.Parse(list.RawJson);
                var shape = token is JArray ? "배열" : "객체 {" + string.Join(", ", ((JObject)token).Properties().Select(p => p.Name)) + "}";
                Line(true, $"목록 type=remesh: {list.Tasks.Count}개, 응답 형태 {shape}, 첫 항목 type={list.Tasks.FirstOrDefault()?.Type}");
            }
            catch (MeshyException e) { Line(false, $"목록: [{e.Kind}] {e.Message}"); }
            catch (Exception e) { Line(false, $"목록: {e.Message}"); }

            // 4. 잘못된 키 → Auth
            try
            {
                await new MeshyDirectClient(new FixedKey()) { Verbose = false }.GetBalance();
                Line(false, "잘못된 키인데 성공함");
            }
            catch (MeshyException e) { Line(e.Kind == MeshyErrorKind.Auth, $"잘못된 키 → [{e.Kind}] HTTP {e.HttpStatus}"); }

            sb.AppendLine(allOk ? "  결과: 모두 통과" : "  결과: 실패 있음");
            return (allOk, sb.ToString());
        }

        /// <summary>log.json에서 label별 마지막 SUCCEEDED 작업</summary>
        static List<(string label, string id)> LatestTaskPerLabel()
        {
            var path = Path.Combine(Application.dataPath, "..", "Tools", "meshy-test", "output", "log.json");
            var result = new List<(string, string)>();
            if (!File.Exists(path)) return result;
            var log = JObject.Parse(File.ReadAllText(path).TrimStart('﻿'));
            var labels = new[] { "image-to-image", "multi-image-to-3d", "remesh", "rigging-check", "rigging" };
            foreach (var label in labels)
            {
                var id = (log["runs"] as JArray ?? new JArray())
                    .SelectMany(r => r["tasks"] as JArray ?? new JArray())
                    .Where(t => (string)t["label"] == label && (string)t["status"] == "SUCCEEDED" && t["task_id"] != null)
                    .Select(t => (string)t["task_id"])
                    .LastOrDefault();
                if (id != null) result.Add((label, id));
            }
            return result;
        }
    }
}
