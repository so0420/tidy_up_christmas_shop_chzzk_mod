using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using FishNet.Connection;
using FishNet.Managing;
using FishNet.Transporting;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using TidyUp.Net;
using UnityEngine;

namespace ChzzkChaos
{
    /// <summary>
    /// 게임의 NetBlob 브로드캐스트에 모드 전용 타입(200)을 얹어 보낸다.
    /// 게임 쪽 핸들러는 모르는 타입을 무시하므로 모드가 없는 상대에게도 안전하다.
    /// </summary>
    internal static class Net
    {
        private const byte BlobType = 200;
        private static NetworkManager serverNm, clientNm;
        private static readonly Dictionary<int, float> modded = new Dictionary<int, float>();
        private static float nextHello;
        public static float HostHelloAt = -999f;

        public static bool HostHasMod => Time.unscaledTime - HostHelloAt < 20f;

        private static bool hostParty;
        /// <summary>호스트가 파티 후원 중복을 걸러 줄 수 있는 버전인지.</summary>
        public static bool HostChecksParty => HostHasMod && hostParty;

        public static void AttachServer(NetworkManager nm)
        {
            try
            {
                if (serverNm != null) serverNm.ServerManager.UnregisterBroadcast<NetBlob>(OnServerBlob);
            }
            catch { }
            serverNm = nm;
            modded.Clear();
            nm.ServerManager.RegisterBroadcast<NetBlob>(OnServerBlob);
            Plugin.Log.LogInfo("[Net] 호스트 핸들러 등록");
        }

        public static void AttachClient(NetworkManager nm)
        {
            try
            {
                if (clientNm != null) clientNm.ClientManager.UnregisterBroadcast<NetBlob>(OnClientBlob);
            }
            catch { }
            clientNm = nm;
            HostHelloAt = -999f;
            hostParty = false;
            nm.ClientManager.RegisterBroadcast<NetBlob>(OnClientBlob);
            Plugin.Log.LogInfo("[Net] 클라이언트 핸들러 등록");
        }

        // 호스트의 대기열을 게스트 화면에도 보여 준다. 바뀔 때마다, 그리고 비어 있지 않으면 5초마다 보낸다.
        private static string sentQueue = "";
        private static float nextQueue, hostQueueAt = -999f;
        private static List<string> hostQueue = new List<string>();
        private static readonly List<string> noQueue = new List<string>();

        public static List<string> HostQueue => Time.unscaledTime - hostQueueAt < 12f ? hostQueue : noQueue;

        private static void SendQueue()
        {
            var items = new JArray(Effects.WorldWaiting());
            string now = items.ToString(Newtonsoft.Json.Formatting.None);
            if (now == sentQueue && (items.Count == 0 || Time.unscaledTime < nextQueue)) return;
            sentQueue = now;
            nextQueue = Time.unscaledTime + 5f;
            SendToGuests(new JObject { ["t"] = "queue", ["items"] = items });
        }

        public static void Tick()
        {
            if (!CoopSession.Active) return;
            if (CoopSession.IsHost) { SendQueue(); return; }
            if (Time.unscaledTime < nextHello) return;
            nextHello = Time.unscaledTime + 5f;
            SendToHost(new JObject { ["t"] = "hello", ["v"] = Plugin.Version });
        }

        // ---- 보내기 -------------------------------------------------------

        private static NetBlob Pack(JObject msg) => new NetBlob
        {
            Type = BlobType,
            Data = Encoding.UTF8.GetBytes(msg.ToString(Newtonsoft.Json.Formatting.None)),
        };

        public static void SendToHost(JObject msg)
        {
            try
            {
                if (clientNm != null && clientNm.ClientManager.Started)
                    clientNm.ClientManager.Broadcast(Pack(msg));
            }
            catch (Exception e) { Plugin.Log.LogWarning("[Net] SendToHost: " + e.Message); }
        }

        public static void SendToGuest(NetworkConnection conn, JObject msg)
        {
            try
            {
                if (serverNm != null && conn != null && conn.IsActive)
                    serverNm.ServerManager.Broadcast(conn, Pack(msg), true, Channel.Reliable);
            }
            catch (Exception e) { Plugin.Log.LogWarning("[Net] SendToGuest: " + e.Message); }
        }

        public static void SendToGuests(JObject msg)
        {
            foreach (var c in Guests()) SendToGuest(c, msg);
        }

        private static List<NetworkConnection> Guests()
        {
            var list = new List<NetworkConnection>();
            if (serverNm == null) return list;
            int self = -1;
            try
            {
                if (serverNm.ClientManager.Started && serverNm.ClientManager.Connection != null)
                    self = serverNm.ClientManager.Connection.ClientId;
            }
            catch { }
            foreach (var kv in serverNm.ServerManager.Clients)
            {
                var c = kv.Value;
                if (c == null || !c.IsActive || c.IsLocalClient || c.ClientId == self) continue;
                list.Add(c);
            }
            return list;
        }

        public static List<NetworkConnection> ModdedGuests()
        {
            var list = new List<NetworkConnection>();
            foreach (var c in Guests())
                if (modded.TryGetValue(c.ClientId, out float at) && Time.unscaledTime - at < 20f)
                    list.Add(c);
            return list;
        }

        public static int GuestCount => Guests().Count;
        public static int ModdedGuestCount => ModdedGuests().Count;

        // ---- 받기 ---------------------------------------------------------

        private static JObject Unpack(NetBlob blob)
        {
            if (blob.Type != BlobType || blob.Data == null) return null;
            try { return JObject.Parse(Encoding.UTF8.GetString(blob.Data)); }
            catch { return null; }
        }

        private static void OnServerBlob(NetworkConnection conn, NetBlob blob, Channel channel)
        {
            var msg = Unpack(blob);
            if (msg == null || conn == null) return;
            try
            {
                switch (Settings.S(msg, "t", ""))
                {
                    case "hello":
                        modded[conn.ClientId] = Time.unscaledTime;
                        SendToGuest(conn, new JObject { ["t"] = "hello", ["v"] = Plugin.Version, ["party"] = true });
                        break;
                    case "party":
                        SendToGuest(conn, new JObject
                        {
                            ["t"] = "party", ["id"] = Settings.S(msg, "id", ""),
                            ["ok"] = Dispatcher.ClaimParty(Settings.S(msg, "key", ""), conn.ClientId),
                        });
                        break;
                    case "world":
                    {
                        var p = msg["p"] as JObject;
                        if (p != null && Effects.ById.TryGetValue(Settings.S(p, "id", ""), out var def) && def.World)
                            Effects.RunWorld(def, p);
                        break;
                    }
                    case "local":
                    {
                        var p = msg["p"] as JObject;
                        if (p != null && Effects.ById.TryGetValue(Settings.S(p, "id", ""), out var def) && !def.World)
                            Dispatcher.HostDistribute(def, p, Settings.S(p, "target", "all"));
                        break;
                    }
                    case "alert":
                    {
                        string text = Settings.S(msg, "text", ""), tpl = Settings.S(msg, "tpl", "");
                        if (tpl.Length > 0 && msg["labels"] is JArray labels)
                            text = Dispatcher.FillAlert(tpl, Dispatcher.JoinLabels(labels.Values<string>(), Settings.S(msg, "job", "")));
                        Dispatcher.Broadcast(text, Settings.S(msg, "sub", ""), Settings.F(msg, "sec", 6f));
                        break;
                    }
                }
            }
            catch (Exception e) { Plugin.Log.LogError("[Net] 서버 수신 처리: " + e); }
        }

        private static void OnClientBlob(NetBlob blob, Channel channel)
        {
            if (CoopSession.IsHost) return;
            var msg = Unpack(blob);
            if (msg == null) return;
            try
            {
                switch (Settings.S(msg, "t", ""))
                {
                    case "hello":
                        HostHelloAt = Time.unscaledTime;
                        hostParty = Settings.B(msg, "party", false);
                        break;
                    case "party":
                        Dispatcher.OnPartyReply(Settings.S(msg, "id", ""), Settings.B(msg, "ok", true));
                        break;
                    case "queue":
                        hostQueue = (msg["items"] as JArray)?.Values<string>().ToList() ?? new List<string>();
                        hostQueueAt = Time.unscaledTime;
                        break;
                    case "fx":
                    {
                        var p = msg["p"] as JObject;
                        if (p != null && Effects.ById.TryGetValue(Settings.S(p, "id", ""), out var def) && !def.World)
                            Effects.StartLocal(def, p);
                        break;
                    }
                    case "alert":
                        Runner.ShowAlert(Settings.S(msg, "text", ""), Settings.S(msg, "sub", ""), Settings.F(msg, "sec", 6f));
                        break;
                }
            }
            catch (Exception e) { Plugin.Log.LogError("[Net] 클라이언트 수신 처리: " + e); }
        }
    }

    [HarmonyPatch(typeof(CoopServer), nameof(CoopServer.Attach))]
    internal static class PatchServerAttach
    {
        private static void Postfix(NetworkManager manager) => Net.AttachServer(manager);
    }

    [HarmonyPatch(typeof(CoopClient), nameof(CoopClient.Attach))]
    internal static class PatchClientAttach
    {
        private static void Postfix(NetworkManager manager) => Net.AttachClient(manager);
    }
}
