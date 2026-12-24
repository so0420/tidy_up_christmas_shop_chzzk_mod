using System;
using System.Collections.Concurrent;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace ChzzkChaos
{
    [BepInPlugin(Id, "ChzzkChaos", Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Id = "so0420.tidyup.chzzkchaos";
        public const string Version = "0.2.3";

        internal static Plugin I;
        internal static ManualLogSource Log;
        internal static readonly ConcurrentQueue<Action> MainThread = new ConcurrentQueue<Action>();

        internal static ConfigEntry<string> SettingsUrl;
        internal static ConfigEntry<string> Channel;
        internal static ConfigEntry<string> MenuKey;

        private void Awake()
        {
            I = this;
            Log = Logger;

            SettingsUrl = Config.Bind("Settings", "RemoteUrl", "",
                "(선택) 설정 JSON 을 인터넷 주소에서 읽을 때만 적습니다. 비우면 BepInEx/config/ChzzkChaos.settings.json 을 씁니다 (설치기에서 편집).");
            Channel = Config.Bind("Chzzk", "Channel", "",
                "후원을 받을 치지직 채널 주소 (https://chzzk.naver.com/live/채널ID) 또는 채팅창 오버레이 주소. 후원을 받는 사람만 채우면 됩니다.");
            MenuKey = Config.Bind("Debug", "MenuKey", "F8",
                "테스트 메뉴 여닫기 키 (Unity InputSystem Key 이름).");

            try
            {
                new Harmony(Id).PatchAll(typeof(Plugin).Assembly);
            }
            catch (Exception e)
            {
                Log.LogError("Harmony 패치 실패: " + e);
            }

            try
            {
                File.WriteAllText(Path.Combine(Paths.ConfigPath, "ChzzkChaos.default-settings.json"),
                    Settings.DefaultJson());
            }
            catch (Exception e)
            {
                Log.LogWarning("기본 설정 파일 기록 실패: " + e.Message);
            }

            var go = new GameObject("ChzzkChaos");
            go.hideFlags = HideFlags.HideAndDontSave;
            DontDestroyOnLoad(go);
            go.AddComponent<Runner>();
            Log.LogInfo("ChzzkChaos " + Version + " 로드됨. 효과 " + Effects.Defs.Count + "종.");
        }
    }
}
