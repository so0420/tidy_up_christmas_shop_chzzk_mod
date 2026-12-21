using System;
using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace ChzzkChaos
{
    /// <summary>설정 JSON (로컬 파일 또는 원격 URL) 을 주기적으로 읽어 실시간 반영한다.</summary>
    internal static class Settings
    {
        public static JObject Root = JObject.Parse(DefaultJson());
        public static string Status = "아직 읽지 않음";
        public static string Source = "내장 기본값";
        public static DateTime LastOk;

        private static string etag;
        private static string lastText;
        private static long? lastNonce;
        private static bool firstLoad = true;

        public static bool Enabled => B(Root, "enabled", true);
        public static float PollSeconds => Mathf.Max(2f, F(Root, "pollSeconds", 5f));

        public static string LocalPath => System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "ChzzkChaos.settings.json");

        public static IEnumerator PollLoop()
        {
            DateTime lastWrite = DateTime.MinValue;
            long lastLen = -1;
            while (true)
            {
                string url = Plugin.SettingsUrl.Value.Trim();
                if (url.Length > 0)
                {
                    string bust = url + (url.Contains("?") ? "&" : "?") + "t=" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    using (var req = UnityWebRequest.Get(bust))
                    {
                        req.timeout = 10;
                        if (etag != null) req.SetRequestHeader("If-None-Match", etag);
                        yield return req.SendWebRequest();
                        if (req.responseCode == 304)
                        {
                            LastOk = DateTime.Now;
                        }
                        else if (req.result == UnityWebRequest.Result.Success)
                        {
                            string text = req.downloadHandler.text ?? "";
                            etag = req.GetResponseHeader("ETag");
                            LastOk = DateTime.Now;
                            if (text != lastText)
                            {
                                lastText = text;
                                Apply(text, "원격 URL");
                            }
                        }
                        else
                        {
                            Status = "읽기 실패: " + req.error;
                        }
                    }
                    yield return new WaitForSecondsRealtime(PollSeconds);
                    continue;
                }

                // 로컬 파일 (설치기가 고치는 파일). 1초마다 바뀌었는지 보고 다시 읽는다.
                string path = LocalPath;
                try
                {
                    if (!System.IO.File.Exists(path))
                    {
                        System.IO.File.WriteAllText(path, DefaultJson(), new System.Text.UTF8Encoding(false));
                        Plugin.Log.LogInfo("[Settings] 설정 파일이 없어 기본값으로 만듦: " + path);
                    }
                    var fi = new System.IO.FileInfo(path);
                    if (fi.LastWriteTimeUtc != lastWrite || fi.Length != lastLen)
                    {
                        string text;
                        using (var fs = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete))
                        using (var rd = new System.IO.StreamReader(fs, System.Text.Encoding.UTF8))
                            text = rd.ReadToEnd();
                        lastWrite = fi.LastWriteTimeUtc;
                        lastLen = fi.Length;
                        LastOk = DateTime.Now;
                        if (text != lastText)
                        {
                            lastText = text;
                            Apply(text, "로컬 파일");
                        }
                    }
                }
                catch (Exception e)
                {
                    Status = "설정 파일 읽기 실패: " + e.Message;   // 설치기가 쓰는 중일 수 있다. 다음에 다시 읽는다.
                }
                yield return new WaitForSecondsRealtime(1f);
            }
        }

        private static void Apply(string text, string source)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                Root = JObject.Parse(DefaultJson());
                Source = "내장 기본값 (" + source + "이 비어 있음)";
                Status = "OK";
                Plugin.Log.LogInfo("[Settings] 설정이 비어 있어 기본값 사용");
                return;
            }
            JObject parsed;
            try
            {
                parsed = JObject.Parse(text);
            }
            catch (Exception e)
            {
                Status = "JSON 오류 (이전 설정 유지): " + e.Message;
                Plugin.Log.LogWarning("[Settings] " + Status);
                return;
            }
            Root = parsed;
            Source = source;
            Status = "OK";
            Plugin.Log.LogInfo("[Settings] 설정 반영됨 (규칙 " + ((Root["rules"] as JArray)?.Count ?? 0) + "개)");

            // test.nonce 가 바뀌면 테스트 후원/효과를 실행한다 (처음 읽을 때는 실행하지 않음).
            var test = Root["test"] as JObject;
            long? nonce = test?.Value<long?>("nonce");
            if (!firstLoad && nonce.HasValue && nonce != lastNonce)
            {
                var t = test;
                Plugin.MainThread.Enqueue(() => Dispatcher.OnRemoteTest(t));
            }
            lastNonce = nonce;
            firstLoad = false;
        }

        // ---- JSON helpers -------------------------------------------------

        public static float F(JObject o, string key, float def)
        {
            try { var t = o?[key]; return t == null || t.Type == JTokenType.Null ? def : t.Value<float>(); }
            catch { return def; }
        }

        public static int N(JObject o, string key, int def)
        {
            try { var t = o?[key]; return t == null || t.Type == JTokenType.Null ? def : (int)Math.Round(t.Value<double>()); }
            catch { return def; }
        }

        public static bool B(JObject o, string key, bool def)
        {
            try { var t = o?[key]; return t == null || t.Type == JTokenType.Null ? def : t.Value<bool>(); }
            catch { return def; }
        }

        public static string S(JObject o, string key, string def)
        {
            try { var t = o?[key]; return t == null || t.Type == JTokenType.Null ? def : t.ToString(); }
            catch { return def; }
        }

        /// <summary>효과 파라미터 = 내장 기본값 ← settings.effects[id] ← 규칙에 적힌 값.</summary>
        public static JObject Resolve(Effects.Def def, JObject fromRule)
        {
            var p = (JObject)def.Defaults.DeepClone();
            if (Root["effects"] is JObject table && table[def.Id] is JObject over)
                foreach (var kv in over) p[kv.Key] = kv.Value?.DeepClone();
            if (fromRule != null)
                foreach (var kv in fromRule) p[kv.Key] = kv.Value?.DeepClone();
            p["id"] = def.Id;
            return p;
        }

        // ---- 기본 설정 ----------------------------------------------------

        /// <summary>내장 기본 설정 (shared/default-settings.json).</summary>
        public static string DefaultJson()
        {
            using (var st = typeof(Settings).Assembly.GetManifestResourceStream("ChzzkChaos.default-settings.json"))
            using (var rd = new System.IO.StreamReader(st, System.Text.Encoding.UTF8))
                return rd.ReadToEnd();
        }
    }
}
