using System;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ChzzkChaosInstaller
{
    /// <summary>치지직 채널 주소 확인 (모드의 Chzzk.cs 와 같은 순서로 실제 채팅방까지 붙어 본다).</summary>
    public static class ChzzkCheck
    {
        private const string UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/160.0.0.0 Safari/537.36";
        private const string Api = "https://api.chzzk.naver.com";
        private const string CommApi = "https://comm-api.game.naver.com/nng_main/v1";

        public class Result
        {
            public bool InputOk, ChannelOk, ChatOk;
            public bool IsOverlay;
            public string ChannelName, LiveStatus, LiveTitle, Error, Normalized;
            public int Followers;
        }

        /// <summary>입력 → (채널 uid 또는 채팅창 오버레이 해시). 둘 다 아니면 false.</summary>
        public static bool Parse(string input, out string uid, out string hash)
        {
            uid = hash = null;
            input = (input ?? "").Trim();
            var m = Regex.Match(input, @"chzzk\.naver\.com/chat/([0-9a-fA-F]{32})");
            if (m.Success) { hash = m.Groups[1].Value.ToLowerInvariant(); return true; }
            m = Regex.Match(input, @"(?<![0-9a-fA-F])([0-9a-fA-F]{32})(?![0-9a-fA-F])");
            if (m.Success) { uid = m.Groups[1].Value.ToLowerInvariant(); return true; }
            return false;
        }

        private static JObject GetJson(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = UA;
            req.Accept = "application/json";
            req.Timeout = 10000;
            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return JObject.Parse(rd.ReadToEnd());
            }
            catch (WebException e) when (e.Response is HttpWebResponse r)
            {
                throw new Exception("HTTP " + (int)r.StatusCode);
            }
        }

        public static Task<Result> CheckAsync(string input) => Task.Run(() => Check(input));

        public static Result Check(string input)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var r = new Result();
            if (!Parse(input, out string uid, out string hash))
            {
                r.Error = "치지직 채널 주소가 아닙니다. https://chzzk.naver.com/live/채널ID 형태로 붙여넣어 주세요.";
                return r;
            }
            r.InputOk = true;
            r.IsOverlay = hash != null;
            r.Normalized = hash != null ? "https://chzzk.naver.com/chat/" + hash : "https://chzzk.naver.com/live/" + uid;

            string cid;
            try
            {
                if (hash != null)
                {
                    cid = (string)GetJson(Api + "/manage/v1/chats/sources/" + hash)["content"]?["chatChannelId"];
                    r.ChannelName = "채팅창 오버레이";
                    r.ChannelOk = cid != null;
                    if (cid == null) { r.Error = "채팅창 오버레이 주소로 채팅방을 찾지 못했습니다."; return r; }
                }
                else
                {
                    var ch = GetJson(Api + "/service/v1/channels/" + uid)["content"] as JObject;
                    if (ch == null || ch["channelId"] == null) { r.Error = "없는 채널입니다."; return r; }
                    r.ChannelOk = true;
                    r.ChannelName = (string)ch["channelName"];
                    r.Followers = ch.Value<int?>("followerCount") ?? 0;
                    JObject live;
                    try { live = GetJson(Api + "/polling/v3/channels/" + uid + "/live-status")["content"] as JObject; }
                    catch (Exception e) when (e.Message == "HTTP 404") { r.ChannelOk = false; r.Error = "없는 채널입니다."; return r; }
                    r.LiveStatus = (string)live?["status"];
                    r.LiveTitle = (string)live?["liveTitle"];
                    cid = (string)live?["chatChannelId"];
                    if (cid == null)
                    {
                        r.Error = r.LiveStatus == "OPEN"
                            ? "성인/권한 방송이라 채팅방에 익명으로 들어갈 수 없습니다."
                            : "아직 방송한 기록이 없어 채팅방이 없습니다. 방송을 한 번 켜면 연결됩니다.";
                        return r;
                    }
                }
            }
            catch (Exception e)
            {
                r.Error = "치지직 서버에 연결하지 못했습니다: " + e.Message;
                return r;
            }

            try
            {
                string access = (string)GetJson(CommApi + "/chats/access-token?channelId=" + Uri.EscapeDataString(cid) + "&chatType=STREAMING")["content"]?["accessToken"];
                if (string.IsNullOrEmpty(access)) { r.Error = "채팅 토큰을 받지 못했습니다."; return r; }
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
                using (var ws = new ClientWebSocket())
                {
                    var ct = cts.Token;
                    ws.Options.SetRequestHeader("Origin", "https://chzzk.naver.com");
                    ws.ConnectAsync(new Uri("wss://kr-ss" + new Random().Next(1, 11) + ".chat.naver.com/chat"), ct).GetAwaiter().GetResult();
                    var hello = new JObject
                    {
                        ["ver"] = "3", ["cmd"] = 100, ["svcid"] = "game", ["cid"] = cid, ["sid"] = null, ["tid"] = 1,
                        ["bdy"] = new JObject
                        {
                            ["uid"] = null, ["devType"] = 2001, ["accTkn"] = access, ["auth"] = "READ",
                            ["devName"] = "ChzzkChaosInstaller", ["libVer"] = "4.11.0",
                            ["locale"] = "ko", ["osVer"] = "Windows/10", ["timezone"] = "Asia/Seoul",
                        },
                    };
                    var bytes = Encoding.UTF8.GetBytes(hello.ToString(Formatting.None));
                    ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct).GetAwaiter().GetResult();
                    var buf = new byte[32768];
                    while (true)
                    {
                        var sb = new StringBuilder();
                        WebSocketReceiveResult res;
                        do
                        {
                            res = ws.ReceiveAsync(new ArraySegment<byte>(buf), ct).GetAwaiter().GetResult();
                            if (res.MessageType == WebSocketMessageType.Close) throw new Exception("서버가 연결을 닫음");
                            sb.Append(Encoding.UTF8.GetString(buf, 0, res.Count));
                        } while (!res.EndOfMessage);
                        JObject f;
                        try { f = JObject.Parse(sb.ToString()); } catch { continue; }
                        if (f.Value<int?>("cmd") != 10100) continue;
                        r.ChatOk = (f.Value<int?>("retCode") ?? -1) == 0;
                        if (!r.ChatOk) r.Error = "채팅방 접속이 거절되었습니다: " + f.Value<string>("retMsg");
                        break;
                    }
                    try { ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None).Wait(2000); } catch { }
                }
            }
            catch (Exception e)
            {
                r.Error = "채팅방에 접속하지 못했습니다: " + (e is OperationCanceledException ? "시간 초과" : e.Message);
            }
            return r;
        }
    }
}
