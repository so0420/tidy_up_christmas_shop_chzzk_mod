using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ChzzkChaos
{
    /// <summary>
    /// 치지직 비공식 채팅 소켓으로 후원을 받는다 (로그인/쿠키 불필요, 익명 READ 접속).
    /// 채널 주소(채널 uid) → live-status → chatChannelId, 또는 채팅창 오버레이 주소 → chats/sources → chatChannelId.
    /// → access-token → wss://kr-ssN.chat.naver.com/chat 에 cmd 100 → 93102(msgTypeCode 10) 후원.
    /// </summary>
    internal static class Chzzk
    {
        public static volatile string Status = "꺼짐";
        public static volatile bool Connected;
        public static volatile string ChannelName = "";

        // comm-api.game.naver.com 의 WAF 가 오래된 Chrome UA 를 막는다. 실제 배포보다 앞선 버전을 쓴다.
        private const string UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/160.0.0.0 Safari/537.36";
        private const string Api = "https://api.chzzk.naver.com";
        private const string CommApi = "https://comm-api.game.naver.com/nng_main/v1";

        private static CancellationTokenSource cts;
        private static readonly Random rng = new Random();
        private static readonly object seenLock = new object();
        private static readonly HashSet<string> seen = new HashSet<string>();
        private static readonly Queue<string> seenOrder = new Queue<string>();

        public class Target
        {
            public string ChannelUid;   // 32자 hex (채널 주소)
            public string SourceHash;   // 32자 hex (채팅창 오버레이 주소)
        }

        /// <summary>채널 주소/uid/채팅창 오버레이 주소를 알아본다.</summary>
        public static Target Parse(string input)
        {
            input = (input ?? "").Trim();
            if (input.Length == 0) return null;
            var m = Regex.Match(input, @"chzzk\.naver\.com/chat/([0-9a-fA-F]{32})");
            if (m.Success) return new Target { SourceHash = m.Groups[1].Value.ToLowerInvariant() };
            m = Regex.Match(input, @"(?<![0-9a-fA-F])([0-9a-fA-F]{32})(?![0-9a-fA-F])");
            if (m.Success) return new Target { ChannelUid = m.Groups[1].Value.ToLowerInvariant() };
            return null;
        }

        public static void Start()
        {
            Stop();
            string input = Plugin.Channel.Value;
            var target = Parse(input);
            if (target == null)
            {
                Status = string.IsNullOrWhiteSpace(input) ? "꺼짐 (치지직 채널 미설정)" : "채널 주소를 알아볼 수 없음";
                return;
            }
            cts = new CancellationTokenSource();
            var ct = cts.Token;
            Task.Run(() => Loop(target, ct));
        }

        public static void Stop()
        {
            try { cts?.Cancel(); } catch { }
            cts = null;
            Connected = false;
        }

        // ---- HTTP ---------------------------------------------------------

        private static JObject GetJson(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = UA;
            req.Accept = "application/json";
            req.Timeout = 10000;
            req.ReadWriteTimeout = 10000;
            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return JObject.Parse(rd.ReadToEnd());
            }
            catch (WebException e) when (e.Response is HttpWebResponse r)
            {
                throw new Exception("HTTP " + (int)r.StatusCode + " (" + new Uri(url).AbsolutePath + ")");
            }
        }

        /// <summary>chatChannelId 를 얻는다. 방송이 꺼져 있어도 마지막 채팅방이 온다.</summary>
        private static string ResolveChatChannel(Target t, out string liveStatus)
        {
            liveStatus = null;
            if (t.SourceHash != null)
                return (string)GetJson(Api + "/manage/v1/chats/sources/" + t.SourceHash)["content"]?["chatChannelId"];
            var content = GetJson(Api + "/polling/v3/channels/" + t.ChannelUid + "/live-status")["content"] as JObject;
            if (content == null) return null;
            liveStatus = (string)content["status"];
            return (string)content["chatChannelId"];
        }

        // ---- 연결 루프 ----------------------------------------------------

        private static async Task Loop(Target t, CancellationToken ct)
        {
            int backoff = 2;
            if (t.ChannelUid != null)
            {
                try { ChannelName = (string)GetJson(Api + "/service/v1/channels/" + t.ChannelUid)["content"]?["channelName"] ?? ""; }
                catch { }
            }
            else ChannelName = "채팅창 오버레이";

            while (!ct.IsCancellationRequested)
            {
                try
                {
                    Status = "채팅방 찾는 중";
                    string cid = ResolveChatChannel(t, out string live);
                    if (string.IsNullOrEmpty(cid))
                        throw new Exception(live == "OPEN" ? "채팅방을 받지 못함 (성인/권한 방송은 지원하지 않음)" : "채팅방을 찾지 못함 (방송 기록 없음)");
                    var tok = GetJson(CommApi + "/chats/access-token?channelId=" + Uri.EscapeDataString(cid) + "&chatType=STREAMING")["content"];
                    string access = (string)tok?["accessToken"];
                    if (string.IsNullOrEmpty(access)) throw new Exception("채팅 토큰 발급 실패");

                    await RunSocket(t, cid, access, live, ct).ConfigureAwait(false);
                    backoff = 2;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning("[치지직] " + e.GetType().Name + ": " + e.Message);
                    Status = "오류: " + e.Message;
                }
                Connected = false;
                if (ct.IsCancellationRequested) return;
                try { await Task.Delay(backoff * 1000, ct).ConfigureAwait(false); } catch { return; }
                backoff = Math.Min(backoff * 2, 30);
            }
        }

        private static async Task RunSocket(Target t, string cid, string access, string live, CancellationToken outer)
        {
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(outer))
            using (var ws = new ClientWebSocket())
            {
                var ct = linked.Token;
                try { ws.Options.SetRequestHeader("Origin", "https://chzzk.naver.com"); } catch { }
                try { ws.Options.SetRequestHeader("User-Agent", UA); } catch { }
                int server;
                lock (rng) server = rng.Next(1, 11);
                Status = "접속 중";
                await ws.ConnectAsync(new Uri("wss://kr-ss" + server + ".chat.naver.com/chat"), ct).ConfigureAwait(false);

                var sendLock = new SemaphoreSlim(1, 1);
                async Task Send(string text)
                {
                    var bytes = Encoding.UTF8.GetBytes(text);
                    await sendLock.WaitAsync(ct).ConfigureAwait(false);
                    try { await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct).ConfigureAwait(false); }
                    finally { sendLock.Release(); }
                }

                var hello = new JObject
                {
                    ["ver"] = "3", ["cmd"] = 100, ["svcid"] = "game", ["cid"] = cid, ["sid"] = null, ["tid"] = 1,
                    ["bdy"] = new JObject
                    {
                        ["uid"] = null, ["devType"] = 2001, ["accTkn"] = access, ["auth"] = "READ",
                        ["devName"] = "ChzzkChaos/" + Plugin.Version, ["libVer"] = "4.11.0",
                        ["locale"] = "ko", ["osVer"] = "Windows/10", ["timezone"] = "Asia/Seoul",
                    },
                };
                await Send(hello.ToString(Formatting.None)).ConfigureAwait(false);

                long lastFrame = Environment.TickCount;
                // 20초마다 ping. 70초 동안 아무것도 안 오면 끊고 다시 붙는다.
                // 방송이 다시 시작되면 chatChannelId 가 바뀌므로 주기적으로 확인한다.
                var background = Task.Run(async () =>
                {
                    int tick = 0;
                    while (!ct.IsCancellationRequested)
                    {
                        await Task.Delay(10000, ct).ConfigureAwait(false);
                        tick++;
                        if (tick % 2 == 0) await Send("{\"ver\":\"3\",\"cmd\":0}").ConfigureAwait(false);
                        if (unchecked(Environment.TickCount - Interlocked.Read(ref lastFrame)) > 70000)
                        {
                            Plugin.Log.LogWarning("[치지직] 응답 없음, 다시 연결");
                            linked.Cancel();
                            return;
                        }
                        if (tick % (t.SourceHash != null ? 1 : 3) == 0)
                        {
                            try
                            {
                                string now = ResolveChatChannel(t, out _);
                                if (!string.IsNullOrEmpty(now) && now != cid)
                                {
                                    Plugin.Log.LogInfo("[치지직] 채팅방 변경 " + cid + " → " + now + ", 다시 연결");
                                    linked.Cancel();
                                    return;
                                }
                            }
                            catch { }
                        }
                    }
                }, ct);

                var buf = new byte[32768];
                try
                {
                    while (ws.State == WebSocketState.Open)
                    {
                        string text;
                        using (var ms = new MemoryStream())
                        {
                            WebSocketReceiveResult r;
                            do
                            {
                                r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), ct).ConfigureAwait(false);
                                if (r.MessageType == WebSocketMessageType.Close) throw new Exception("서버가 연결을 닫음");
                                ms.Write(buf, 0, r.Count);
                            } while (!r.EndOfMessage);
                            text = Encoding.UTF8.GetString(ms.ToArray());
                        }
                        Interlocked.Exchange(ref lastFrame, Environment.TickCount);
                        JObject f;
                        try { f = JObject.Parse(text); } catch { continue; }
                        int cmd = f.Value<int?>("cmd") ?? -1;
                        switch (cmd)
                        {
                            case 0:
                                await Send("{\"ver\":\"2\",\"cmd\":10000}").ConfigureAwait(false);
                                break;
                            case 10100:
                                if ((f.Value<int?>("retCode") ?? -1) != 0)
                                    throw new Exception("채팅 접속 거절: " + f.Value<string>("retMsg"));
                                Connected = true;
                                Status = "연결됨" + (live != null && live != "OPEN" ? " (방송 꺼짐, 대기 중)" : "");
                                Plugin.Log.LogInfo("[치지직] " + (ChannelName.Length > 0 ? ChannelName + " " : "") + "채팅방 " + cid + " 연결됨");
                                break;
                            case 93102:
                                if (f["bdy"] is JArray items)
                                    foreach (var it in items)
                                        if (it is JObject o && (o.Value<int?>("msgTypeCode") ?? 0) == 10)
                                            OnDonationFrame(o);
                                break;
                            case 90102:
                                throw new Exception("서버가 연결 종료를 지시함");
                        }
                    }
                }
                finally
                {
                    linked.Cancel();
                    try { await background.ConfigureAwait(false); } catch { }
                    if (ws.State == WebSocketState.Open)
                    {
                        try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None).ConfigureAwait(false); } catch { }
                    }
                }
            }
        }

        private static JObject Inner(JToken t)
        {
            if (t is JObject o) return o;
            if (t == null || t.Type != JTokenType.String) return new JObject();
            try { return JObject.Parse((string)t); } catch { return new JObject(); }
        }

        /// <summary>파티 후원인지. 종류가 다르게 와도 party… 항목이 채워져 있으면 파티 후원으로 본다.</summary>
        private static bool IsParty(string type, JObject extras)
        {
            if (type.IndexOf("PARTY", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            foreach (var x in extras.Properties())
            {
                if (!x.Name.StartsWith("party", StringComparison.OrdinalIgnoreCase)) continue;
                string v = x.Value.Type == JTokenType.Null ? "" : x.Value.ToString();
                if (v.Length > 0 && v != "0" && v != "False" && v != "{}" && v != "[]") return true;
            }
            return false;
        }

        private static void OnDonationFrame(JObject item)
        {
            var extras = Inner(item["extras"]);
            var profile = Inner(item["profile"]);
            string uid = item.Value<string>("uid") ?? "";
            bool isTest = uid == "@TEST";
            string type = extras.Value<string>("donationType") ?? "CHAT";
            int amount = 0;
            try { amount = (int)Math.Round(extras["payAmount"]?.Value<double>() ?? 0); } catch { }
            string name = extras.Value<string>("nickname") ?? profile.Value<string>("nickname");
            if (isTest) name = "테스트";
            else if (extras.Value<bool?>("isAnonymous") == true || string.IsNullOrEmpty(name)) name = "익명";
            string msg = item.Value<string>("msg") ?? "";
            if (type == "MISSION" || type == "MISSION_PARTICIPATION")
                msg = extras.Value<string>("missionText") ?? msg;

            // 같은 후원이 두 번 오지 않게 (재연결 직후 등).
            string key = (extras.Value<string>("donationId") ?? "") + "|" + (item["msgTime"]?.ToString() ?? "") + "|" + uid + "|" + amount;
            lock (seenLock)
            {
                if (!seen.Add(key)) return;
                seenOrder.Enqueue(key);
                while (seenOrder.Count > 500) seen.Remove(seenOrder.Dequeue());
            }

            bool party = IsParty(type, extras);
            if (party) Plugin.Log.LogInfo("[치지직] 파티 후원 항목: " + string.Join(", ", extras.Properties().Select(x => x.Name)));
            Plugin.Log.LogInfo("[치지직] 후원 " + type + (isTest ? " (테스트)" : "") + " " + name + " " + amount + "치즈: " + msg);
            Plugin.MainThread.Enqueue(() =>
            {
                var d = Settings.Root["donation"] as JObject;
                if (isTest && !Settings.B(d, "acceptTest", true))
                {
                    Plugin.Log.LogInfo("[치지직] 테스트 후원은 받지 않도록 설정됨");
                    return;
                }
                if (d?["types"] is JArray types)
                {
                    bool ok = false;
                    foreach (var x in types) if (string.Equals(x?.ToString(), type, StringComparison.OrdinalIgnoreCase)) ok = true;
                    if (!ok)
                    {
                        Plugin.Log.LogInfo("[치지직] " + type + " 후원은 받지 않도록 설정됨");
                        return;
                    }
                }
                else if (type != "CHAT" && type != "VIDEO") return;
                if (party) Dispatcher.OnPartyDonation(name, amount, msg);
                else Dispatcher.OnDonation(name, amount, msg);
            });
        }
    }
}
