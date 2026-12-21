using System;
using System.Collections.Generic;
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
            nm.ClientManager.RegisterBroadcast<NetBlob>(OnClientBlob);
            Plugin.Log.LogInfo("[Net] 클라이언트 핸들러 등록");
        }

        public static void Tick()
        {
            if (!CoopSession.Active || CoopSession.IsHost) return;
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
                        SendToGuest(conn, new JObject { ["t"] = "hello", ["v"] = Plugin.Version });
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
                        Runner.ShowAlert(Settings.S(msg, "text", ""), Settings.S(msg, "sub", ""), Settings.F(msg, "sec", 6f));
                        SendToGuests(msg);
                        break;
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
