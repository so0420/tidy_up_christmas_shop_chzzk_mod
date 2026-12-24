using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using TidyUp.Audio;
using TidyUp.Cat;
using TidyUp.Core;
using TidyUp.Environment;
using TidyUp.Interaction;
using TidyUp.Net;
using TidyUp.Party;
using TidyUp.Player;
using TidyUp.Skills;
using TidyUp.Snow;
using TidyUp.Tidy;
using TidyUp.UI;
using UnityEngine;
using UnityEngine.UIElements;
using Random = UnityEngine.Random;

namespace ChzzkChaos
{
    /// <summary>현재 플레이어/레벨 접근 도우미.</summary>
    internal static class Game
    {
        private static FirstPersonController fpc;
        private static PlayerInventory inv;

        public static FirstPersonController Player
        {
            get
            {
                if (fpc == null) fpc = UnityEngine.Object.FindAnyObjectByType<FirstPersonController>();
                return fpc;
            }
        }

        public static PlayerInventory Inventory
        {
            get
            {
                if (inv == null) inv = UnityEngine.Object.FindAnyObjectByType<PlayerInventory>();
                return inv;
            }
        }

        public static Camera Cam
        {
            get
            {
                var p = Player;
                if (p == null || p.cameraRoot == null) return null;
                return p.cameraRoot.GetComponent<Camera>();
            }
        }

        public static bool InLevel
        {
            get
            {
                var p = Player;
                return p != null && p.isActiveAndEnabled && !CinematicMode.Active;
            }
        }

        public static bool Paused => GamePause.IsPaused || CinematicMode.Active;
    }

    internal static class Effects
    {
        public class Def
        {
            public string Id, Label;
            public bool World, Timed;
            public JObject Defaults;
        }

        public static readonly List<Def> Defs = new List<Def>();
        public static readonly Dictionary<string, Def> ById = new Dictionary<string, Def>();

        private class Active
        {
            public float Until;
            public JObject P;
        }

        private static readonly Dictionary<string, Active> active = new Dictionary<string, Active>();

        static Effects()
        {
            // 효과 목록은 shared/effects.json (모드와 설치기가 함께 쓰는 목록) 에서 읽는다.
            JObject cat;
            using (var st = typeof(Effects).Assembly.GetManifestResourceStream("ChzzkChaos.effects.json"))
            using (var rd = new System.IO.StreamReader(st, System.Text.Encoding.UTF8))
                cat = JObject.Parse(rd.ReadToEnd());
            foreach (JObject e in (JArray)cat["effects"])
            {
                string id = (string)e["id"], label = (string)e["label"], kind = (string)e["kind"];
                bool world = kind == "world";
                var d = new Def { Id = id, Label = label, World = world, Timed = kind == "timed", Defaults = new JObject() };
                d.Defaults["label"] = label;
                d.Defaults["enabled"] = true;
                d.Defaults["scope"] = world ? "world" : "local";
                if (!world) d.Defaults["target"] = "all";
                if (e["params"] is JArray ps)
                    foreach (JObject pm in ps) d.Defaults[(string)pm["key"]] = pm["default"]?.DeepClone();
                Defs.Add(d);
                ById[id] = d;
            }
        }

        // ---- 상태 조회 ----------------------------------------------------

        public static bool On(string id) => active.TryGetValue(id, out var a) && Time.unscaledTime < a.Until;

        public static JObject P(string id) => active.TryGetValue(id, out var a) ? a.P : null;

        public static float Left(string id) => active.TryGetValue(id, out var a) ? a.Until - Time.unscaledTime : 0f;

        public static IEnumerable<KeyValuePair<string, float>> ActiveList()
        {
            foreach (var kv in active)
                if (Time.unscaledTime < kv.Value.Until)
                    yield return new KeyValuePair<string, float>(kv.Key, kv.Value.Until - Time.unscaledTime);
        }

        public static void ClearAll() => active.Clear();

        // ---- 시작 ---------------------------------------------------------

        public static void StartLocal(Def def, JObject p)
        {
            Plugin.Log.LogInfo("[효과] " + def.Id + " " + p.ToString(Newtonsoft.Json.Formatting.None));
            if (def.Timed)
            {
                float dur = Mathf.Max(0.1f, Settings.F(p, "duration", 10f));
                float now = Time.unscaledTime;
                if (active.TryGetValue(def.Id, out var a) && now < a.Until)
                {
                    a.Until += dur;   // 같은 효과가 겹치면 시간 연장
                    a.P = p;
                }
                else active[def.Id] = new Active { Until = now + dur, P = p };
                return;
            }
            try
            {
                switch (def.Id)
                {
                    case "snow_screen": Runner.I.StartCoroutine(SnowScreen(p)); break;
                    case "snowballs": Runner.I.StartCoroutine(SnowballBarrage(p)); break;
                    case "drop_all": Game.Inventory?.DropAll(); break;
                    case "throw_all": Runner.I.StartCoroutine(ThrowAll(p)); break;
                    case "teleport_start":
                        Game.Player?.Teleport(FirstPersonController.SceneStartPosition + Vector3.up * 0.05f,
                            FirstPersonController.SceneStartYaw, 0f);
                        break;
                    case "confetti":
                    {
                        var cam = Game.Cam;
                        if (cam != null)
                            IndoorSnowBurst.PlayConfetti(cam.transform.position, PartyArt.Confetti, PartyArt.ConfettiColours,
                                Settings.F(p, "density", 1f), Settings.F(p, "seconds", 6f));
                        break;
                    }
                    case "indoor_snow":
                    {
                        var cam = Game.Cam;
                        var globe = UnityEngine.Object.FindAnyObjectByType<GiantSnowGlobe>();
                        if (cam != null && globe != null && globe.IndoorSnowMaterial != null)
                            IndoorSnowBurst.Play(cam.transform.position - Vector3.up * 1.5f, globe.IndoorSnowMaterial);
                        else Plugin.Log.LogInfo("[효과] indoor_snow: 이 레벨에는 스노우글로브가 없음");
                        break;
                    }
                    case "skill":
                    {
                        if (Enum.TryParse<SkillId>(Settings.S(p, "skill", "Insight"), true, out var sid))
                            Plugin.Log.LogInfo("[효과] skill " + sid + " → " + SkillEffects.Execute(sid));
                        break;
                    }
                    case "auto_place":
                    {
                        var inv = Game.Inventory;
                        if (inv == null) break;
                        if (CoopSession.IsGuest) SkillEffects.Execute(SkillId.AutoPlace);
                        else SkillEffects.PlaceAllNow(inv);
                        break;
                    }
                }
            }
            catch (Exception e) { Plugin.Log.LogError("[효과] " + def.Id + " 실패: " + e); }
        }

        // 게임은 한 번에 한 무더기만 흩뿌릴 수 있고(MessReshuffle.Busy), 날아가는 물건은 정리할 수도 없다.
        // 그래서 물건을 다루는 월드 효과는 버리지 않고 줄을 세워, 앞의 섞기가 끝나면 온 순서대로 실행한다.
        private class World
        {
            public Def Def;
            public JObject P;
            public string Job, Show, Tpl;   // 어느 후원의, 알림에 보인 이름, 알림 문구 틀
            public float AlertSeconds;
            public bool Waited;
            public string Key => Job + "|" + Show;
        }

        private static readonly Queue<World> worldQueue = new Queue<World>();
        private static readonly HashSet<string> worldStarted = new HashSet<string>();
        private static float worldWaited;

        public static int WorldWaitingCount => worldQueue.Count;

        public static IEnumerable<string> WorldWaiting() => worldQueue.Select(w => Settings.S(w.P, "label", w.Def.Label));

        /// <summary>그 후원에서 아직 하나도 실행되지 않고 기다리는 알림 이름들. 묶음의 일부가 이미 실행됐으면 빼 준다.</summary>
        public static HashSet<string> WaitingLabels(string job) =>
            new HashSet<string>(worldQueue.Where(w => w.Job == job && !worldStarted.Contains(w.Key)).Select(w => w.Show));

        private static string Take(JObject p, string key)
        {
            string v = Settings.S(p, key, "");
            p.Remove(key);
            return v;
        }

        public static void RunWorld(Def def, JObject p)
        {
            if (CoopSession.IsGuest) return;
            var w = new World
            {
                Def = def, P = p, AlertSeconds = Settings.F(p, Dispatcher.SecKey, 6f),
                Job = Take(p, Dispatcher.JobKey), Show = Take(p, Dispatcher.ShowKey), Tpl = Take(p, Dispatcher.TplKey),
            };
            p.Remove(Dispatcher.SecKey);
            if (def.Id == "money") { RunWorldNow(def, p); return; }   // 물건과 상관없는 효과
            worldQueue.Enqueue(w);
            TickWorld(0f);
            if (worldQueue.Count > 0) Plugin.Log.LogInfo("[월드 효과] " + def.Id + " 대기 (" + worldQueue.Count + "번째)");
        }

        /// <summary>섞기가 끝났으면 기다리던 월드 효과를 실행한다. 섞기를 시작하는 효과가 나오면 거기서 다시 멈춘다.</summary>
        public static void TickWorld(float dt)
        {
            var mess = MessReshuffle.Instance;
            bool busy = mess != null && mess.Busy;
            if (!busy) RestoreStorm();
            if (CoopSession.IsGuest) { worldQueue.Clear(); worldWaited = 0f; return; }
            while (worldQueue.Count > 0)
            {
                busy = mess != null && mess.Busy;
                if (Game.InLevel && !busy)
                {
                    worldWaited = 0f;
                    var next = worldQueue.Dequeue();
                    if (worldStarted.Count > 500) worldStarted.Clear();
                    bool first = worldStarted.Add(next.Key);
                    if (next.Waited && first && next.Tpl.Length > 0)
                        Dispatcher.Broadcast(Dispatcher.FillAlert(next.Tpl, next.Show + " (대기 실행)"), "", next.AlertSeconds);
                    RunWorldNow(next.Def, next.P);
                    continue;
                }
                foreach (var w in worldQueue) w.Waited = true;
                // 일시정지 중에는 섞기도 멈추므로 기다린 시간에 넣지 않는다.
                if (!GamePause.IsPaused) worldWaited += dt;
                if (worldWaited > Settings.F(Settings.Root["queue"] as JObject, "maxHoldSeconds", 600f))
                {
                    Plugin.Log.LogWarning("[월드 효과] 너무 오래 기다려 버림: " + string.Join(", ", worldQueue.Select(w => w.Def.Id)));
                    worldQueue.Clear();
                    worldWaited = 0f;
                }
                return;
            }
        }

        // 게임은 물건을 여러 덩어리로 나눠 "앞 덩어리가 65% 멈추면 다음"으로 터뜨려서 전부 섞기가 1분 반쯤 걸린다.
        // 모드가 시작한 섞기에서만 그 기다림을 없앤다. 동시에 움직이는 물건 수 제한(maxStormBodies)은 게임 값 그대로 둔다.
        private static MessReshuffle fastMess;
        private static float oldSleepFraction;

        private static void SpeedUpStorm(MessReshuffle mess)
        {
            if (mess == null || mess.Busy || fastMess == mess) return;
            fastMess = mess;
            oldSleepFraction = mess.sleepFraction;
            mess.sleepFraction = 0f;
        }

        private static void RestoreStorm()
        {
            if (fastMess != null) fastMess.sleepFraction = oldSleepFraction;
            fastMess = null;
        }

        private static void RunWorldNow(Def def, JObject p)
        {
            Plugin.Log.LogInfo("[월드 효과] " + def.Id + " " + p.ToString(Newtonsoft.Json.Formatting.None));
            try
            {
                var mess = MessReshuffle.Instance;
                SpeedUpStorm(mess);
                switch (def.Id)
                {
                    case "reshuffle":
                        if (mess == null || !MessReshuffle.Available || Blocked(p)) { Skip(def, "지금은 섞을 수 없음"); break; }
                        if (mess.Reshuffle() > 0) Sfx.Play("mess.reshuffle");
                        break;
                    case "scatter_misplaced":
                        if (mess == null || !MessReshuffle.Available || Blocked(p)) { Skip(def, "지금은 섞을 수 없음"); break; }
                        if (mess.ScatterMisplaced() > 0) Sfx.Play("mess.reshuffle");
                        break;
                    case "untidy": Untidy(p); break;
                    case "tidy_help": TidyHelp(p); break;
                    case "item_quake": ItemQuake(p); break;
                    case "money": Wallet.Add(Settings.N(p, "amount", 0)); break;
                    case "cat_help":
                    {
                        var cat = ShopCat.Current;
                        if (cat == null) { Skip(def, "고양이 없음"); break; }
                        cat.DebugArrive();
                        cat.DebugHelpNow();
                        break;
                    }
                }
            }
            catch (Exception e) { Plugin.Log.LogError("[월드 효과] " + def.Id + " 실패: " + e); }
        }

        /// <summary>튜토리얼 중에는 게임도 섞기를 막는다. force=true 면 무시.</summary>
        private static bool Blocked(JObject p) => TidyUp.Tutorial.Tutorial.Active && !Settings.B(p, "force", false);

        private static void TidyHelp(JObject p)
        {
            var fpc = Game.Player;
            if (fpc == null) return;
            int count = Mathf.Clamp(Settings.N(p, "count", 10), 1, 1000);
            Vector3 from = fpc.transform.position;
            var loose = MessReshuffle.LooseItems()
                .Where(g => g != null && !g.Flying && !g.Levitating && !g.Ephemeral)
                .OrderBy(g => (g.transform.position - from).sqrMagnitude).ToList();
            int placed = 0;
            foreach (var g in loose)
            {
                if (placed >= count) break;
                if (SkillEffects.FindHome(g, from, out var slot) == null || slot == null) continue;
                MagicFlight.WakeAbove(g);
                g.transform.SetParent(null, true);
                g.ReturnToHomeScene();
                if (slot.TryPlace(g, false, true)) placed++;
            }
            if (placed > 0) Sfx.Play("skill.autoplace");
            Plugin.Log.LogInfo("[월드 효과] tidy_help: " + placed + "개 정리");
        }

        private static void Skip(Def def, string why) => Plugin.Log.LogInfo("[월드 효과] " + def.Id + " 건너뜀: " + why);

        // ---- 즉발형 구현 --------------------------------------------------

        private static IEnumerator SnowScreen(JObject p)
        {
            int count = Mathf.Clamp(Settings.N(p, "count", 3), 1, 30);
            float gap = Mathf.Max(0.05f, Settings.F(p, "interval", 0.5f));
            for (int i = 0; i < count; i++)
            {
                if (Game.InLevel)
                {
                    SnowHitScreen.Show(Random.onUnitSphere);
                    Sfx.Play("snow.hit");
                    CameraShake.Add(0.12f, 0.35f);
                }
                yield return new WaitForSecondsRealtime(gap);
            }
        }

        private static IEnumerator SnowballBarrage(JObject p)
        {
            int count = Mathf.Clamp(Settings.N(p, "count", 10), 1, 100);
            float gap = Mathf.Max(0.03f, Settings.F(p, "interval", 0.25f));
            float dist = Mathf.Clamp(Settings.F(p, "distance", 2.5f), 1f, 8f);
            const float flight = 0.45f;
            for (int i = 0; i < count; i++)
            {
                var cam = Game.Cam;
                if (cam != null && Game.InLevel && !Game.Paused)
                {
                    Vector3 head = cam.transform.position;
                    // 앞쪽 반원에서 주로 날아오게 해서 화면에 보이도록 한다.
                    float ang = Random.Range(-110f, 110f);
                    Vector3 fwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
                    if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
                    Vector3 dir = Quaternion.Euler(0f, ang, 0f) * fwd;
                    Vector3 from = head + dir * dist + Vector3.up * Random.Range(0.1f, 0.6f);
                    Vector3 target = head - Vector3.up * 0.35f;
                    // 게임의 눈덩이 중력(7)을 보정한 포물선.
                    Vector3 vel = (target - from) / flight + Vector3.up * (0.5f * 7f * flight);
                    Snowballs.Fly(from, vel, -99);
                }
                yield return new WaitForSecondsRealtime(gap);
            }
        }

        private static IEnumerator ThrowAll(JObject p)
        {
            float gap = Mathf.Max(0.05f, Settings.F(p, "interval", 0.2f));
            float charge = Mathf.Clamp01(Settings.F(p, "charge", 1f));
            for (int i = 0; i < 60; i++)
            {
                var inv = Game.Inventory;
                if (inv == null || !inv.HasItems) yield break;
                if (!Game.Paused) inv.ThrowActive(charge);
                yield return new WaitForSecondsRealtime(gap);
            }
        }

        private static void Untidy(JObject p)
        {
            var mess = MessReshuffle.Instance;
            if (mess == null || mess.Busy || !MessReshuffle.Available || Blocked(p))
            {
                Plugin.Log.LogInfo("[월드 효과] untidy 건너뜀: 지금은 섞을 수 없음");
                return;
            }
            int count = Mathf.Clamp(Settings.N(p, "count", 15), 1, 500);
            var slots = PlacementSlot.All.Where(s => s != null && s.Occupant != null && s.Occupant.NeedsTidying
                                                     && !s.Occupant.IsCarried && !s.Occupant.Flying).ToList();
            if (slots.Count == 0) { Plugin.Log.LogInfo("[월드 효과] untidy: 꺼낼 물건 없음"); return; }
            for (int i = slots.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (slots[i], slots[j]) = (slots[j], slots[i]);
            }
            var items = new List<Grabbable>();
            StorageCompartment.BeginBatch();
            try
            {
                foreach (var slot in slots.Take(count))
                {
                    var occ = slot.Occupant;
                    if (occ == null) continue;
                    var tr = occ.transform;
                    Vector3 pos = tr.position;
                    Quaternion rot = tr.rotation;
                    slot.Release();
                    tr.localScale = occ.RealScale;
                    occ.LandAt(pos, rot);
                    items.Add(occ);
                }
            }
            finally { StorageCompartment.EndBatch(); }
            if (items.Count == 0) return;
            // 게임의 "잘못 놓인 것 흩뿌리기"와 같은 경로.
            mess.StartCoroutine(mess.InstantReady ? mess.Storm(items) : mess.Run(items));
            Sfx.Play("mess.reshuffle");
            Plugin.Log.LogInfo("[월드 효과] untidy: " + items.Count + "개 꺼냄");
        }

        private static void ItemQuake(JObject p)
        {
            float radius = Settings.F(p, "radius", 6f);
            float strength = Settings.F(p, "strength", 3f);
            int max = Mathf.Clamp(Settings.N(p, "max", 60), 1, 400);
            var centres = new List<Vector3>();
            if (Game.Player != null) centres.Add(Game.Player.transform.position);
            if (CoopSession.Active)
                foreach (var av in PlayerRegistry.Avatars)
                    if (av != null && !av.IsMine) centres.Add(av.transform.position);
            if (centres.Count == 0) return;
            int n = 0;
            foreach (var g in UnityEngine.Object.FindObjectsByType<Grabbable>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (n >= max) break;
                if (g == null || g.IsCarried || g.CurrentSlot != null || !g.CanWake) continue;
                Vector3 pos = g.transform.position;
                bool near = false;
                foreach (var c in centres)
                    if ((c - pos).sqrMagnitude < radius * radius) { near = true; break; }
                if (!near) continue;
                Vector3 v = new Vector3(Random.Range(-1f, 1f), Random.Range(0.8f, 1.6f), Random.Range(-1f, 1f)) * strength;
                g.Wake(v, true);
                n++;
            }
            Plugin.Log.LogInfo("[월드 효과] item_quake: " + n + "개");
        }

        // ---- 지속형: 매 프레임 적용 ---------------------------------------

        private class Originals
        {
            public float Walk, Sprint, Crouch, Gravity, Jump, Sens, Stand, CrouchH;
        }

        private static FirstPersonController captured;
        private static Originals orig;
        private static float jumpTimer, soundTimer, roll, rollVel;
        private static bool fovTouched, timeTouched, hudHidden;
        private static VisualElement hudRoot;

        private static readonly string[] SpamSounds =
        {
            "ui.deny", "ui.notify", "item.knock", "item.throw", "item.place.wrong", "money.earn", "gift.open",
            "skill.unlock", "cat.land", "mess.burst", "snow.burst", "snow.hit", "player.jump", "ui.pen", "ui.chalk",
            "world.globe.shake", "ticket.found",
        };

        public static void Update()
        {
            // 만료 정리
            if (active.Count > 0)
            {
                float now = Time.unscaledTime;
                List<string> dead = null;
                foreach (var kv in active)
                    if (now >= kv.Value.Until) (dead ?? (dead = new List<string>())).Add(kv.Key);
                if (dead != null) foreach (var k in dead) active.Remove(k);
            }

            // 시간 왜곡
            if (On("timescale") && !Game.Paused && Game.InLevel)
            {
                Time.timeScale = Mathf.Clamp(Settings.F(P("timescale"), "scale", 0.4f), 0.1f, 3f);
                timeTouched = true;
            }
            else if (timeTouched)
            {
                timeTouched = false;
                if (!GamePause.IsPaused || CoopSession.Active) Time.timeScale = 1f;
            }

            // HUD 숨김
            bool wantHide = On("hide_hud");
            if (wantHide != hudHidden || (wantHide && hudRoot == null))
            {
                try
                {
                    if (hudRoot == null)
                    {
                        var hud = UnityEngine.Object.FindAnyObjectByType<HUD>();
                        var doc = hud != null ? hud.GetComponent<UIDocument>() : null;
                        hudRoot = doc != null ? doc.rootVisualElement : null;
                    }
                    if (hudRoot != null)
                    {
                        hudRoot.style.display = wantHide ? DisplayStyle.None : DisplayStyle.Flex;
                        hudHidden = wantHide;
                    }
                    else if (!wantHide) hudHidden = false;
                }
                catch (Exception e) { Plugin.Log.LogWarning("[효과] hide_hud: " + e.Message); hudHidden = wantHide; }
            }

            var fpc = Game.Player;
            if (fpc == null) { captured = null; hudRoot = null; return; }
            if (captured != fpc)
            {
                captured = fpc;
                hudRoot = null;
                orig = new Originals
                {
                    Walk = fpc.walkSpeed, Sprint = fpc.sprintSpeed, Crouch = fpc.crouchSpeed, Gravity = fpc.gravity,
                    Jump = fpc.jumpHeight, Sens = fpc.lookSensitivity, Stand = fpc.standHeight, CrouchH = fpc.crouchHeight,
                };
            }

            // 속도
            float speed = 1f;
            if (On("slow")) speed *= Mathf.Clamp(Settings.F(P("slow"), "mult", 0.35f), 0.05f, 1f);
            if (On("fast")) speed *= Mathf.Clamp(Settings.F(P("fast"), "mult", 2.8f), 1f, 8f);
            fpc.walkSpeed = orig.Walk * speed;
            fpc.sprintSpeed = orig.Sprint * speed;
            fpc.crouchSpeed = orig.Crouch * speed;

            // 중력/점프
            if (On("low_gravity"))
            {
                var lp = P("low_gravity");
                fpc.gravity = orig.Gravity * Mathf.Clamp(Settings.F(lp, "gravityMult", 0.2f), 0.02f, 3f);
                fpc.jumpHeight = orig.Jump * Mathf.Clamp(Settings.F(lp, "jumpMult", 2.5f), 0.1f, 10f);
            }
            else
            {
                fpc.gravity = orig.Gravity;
                fpc.jumpHeight = orig.Jump;
            }

            // 감도
            fpc.lookSensitivity = orig.Sens * (On("sensitivity") ? Mathf.Clamp(Settings.F(P("sensitivity"), "mult", 6f), 0.05f, 30f) : 1f);

            // 키
            if (On("tiny"))
            {
                float h = Mathf.Clamp(Settings.F(P("tiny"), "height", 0.7f), 0.45f, orig.Stand);
                fpc.standHeight = h;
                fpc.crouchHeight = Mathf.Min(orig.CrouchH, h * 0.7f);
            }
            else
            {
                fpc.standHeight = orig.Stand;
                fpc.crouchHeight = orig.CrouchH;
            }

            if (Game.Paused) return;
            float dt = Time.unscaledDeltaTime;
            float t = Time.unscaledTime;

            if (On("spin")) fpc.yaw += Settings.F(P("spin"), "speed", 300f) * dt;

            if (On("drunk"))
            {
                float s = Mathf.Clamp(Settings.F(P("drunk"), "strength", 1f), 0f, 5f);
                fpc.yaw += Mathf.Sin(t * 0.9f) * 28f * s * dt;
                fpc.pitch = Mathf.Clamp(fpc.pitch + Mathf.Cos(t * 1.3f) * 14f * s * dt, fpc.minPitch, fpc.maxPitch);
            }

            if (On("jumpy"))
            {
                jumpTimer -= dt;
                if (jumpTimer <= 0f && fpc.motor != null && fpc.motor.GroundingStatus.IsStableOnGround)
                {
                    jumpTimer = Mathf.Max(0.1f, Settings.F(P("jumpy"), "interval", 0.7f));
                    fpc.jumpRequested = true;
                }
            }

            if (On("shake")) CameraShake.Add(Mathf.Clamp01(Settings.F(P("shake"), "strength", 0.9f)), 0.25f);

            if (On("sound_spam"))
            {
                soundTimer -= dt;
                if (soundTimer <= 0f)
                {
                    var sp = P("sound_spam");
                    soundTimer = Mathf.Max(0.05f, Settings.F(sp, "interval", 0.2f));
                    string id = SpamSounds[Random.Range(0, SpamSounds.Length)];
                    if (Sfx.Has(id)) Sfx.Play(id, Mathf.Clamp(Settings.F(sp, "volume", 1f), 0f, 2f), Random.Range(0.7f, 1.4f));
                }
            }
        }

        public static void LateUpdate()
        {
            var fpc = Game.Player;
            if (fpc == null || fpc.cameraRoot == null) return;

            // FOV
            bool fish = On("fisheye"), zoom = On("zoom");
            if (fish || zoom)
            {
                var cam = Game.Cam;
                if (cam != null)
                {
                    float fov = zoom ? Settings.F(P("zoom"), "fov", 18f) : Settings.F(P("fisheye"), "fov", 140f);
                    cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, Mathf.Clamp(fov, 5f, 170f), 1f - Mathf.Exp(-8f * Time.unscaledDeltaTime));
                    fovTouched = true;
                }
            }
            else if (fovTouched)
            {
                var cam = Game.Cam;
                if (cam != null)
                {
                    cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, GameSettings.FieldOfView, 1f - Mathf.Exp(-8f * Time.unscaledDeltaTime));
                    if (Mathf.Abs(cam.fieldOfView - GameSettings.FieldOfView) < 0.2f)
                    {
                        cam.fieldOfView = GameSettings.FieldOfView;
                        fovTouched = false;
                    }
                }
                else fovTouched = false;
            }

            // 화면 회전 (뒤집기 + 만취 기울기)
            float target = 0f;
            if (On("flip")) target += Settings.F(P("flip"), "angle", 180f);
            if (On("drunk")) target += Mathf.Sin(Time.unscaledTime * 1.1f) * 14f * Mathf.Clamp(Settings.F(P("drunk"), "strength", 1f), 0f, 5f);
            roll = Mathf.SmoothDampAngle(roll, target, ref rollVel, 0.25f, 2000f, Time.unscaledDeltaTime);
            if (Mathf.Abs(Mathf.DeltaAngle(roll, 0f)) > 0.05f)
                fpc.cameraRoot.rotation = fpc.cameraRoot.rotation * Quaternion.Euler(0f, 0f, roll);
        }
    }

    // ---- Harmony 패치: 입력/능력치 가로채기 --------------------------------

    [HarmonyPatch(typeof(PlayerInputReader), nameof(PlayerInputReader.Move), MethodType.Getter)]
    internal static class PatchMove
    {
        private static void Postfix(ref Vector2 __result)
        {
            if (Effects.On("freeze")) __result = Vector2.zero;
            else if (Effects.On("invert_move")) __result = -__result;
        }
    }

    [HarmonyPatch(typeof(PlayerInputReader), nameof(PlayerInputReader.Look), MethodType.Getter)]
    internal static class PatchLook
    {
        private static void Postfix(ref Vector2 __result)
        {
            if (Effects.On("invert_look")) __result = -__result;
        }
    }

    [HarmonyPatch(typeof(FirstPersonController), "OnJump")]
    internal static class PatchJump
    {
        private static bool Prefix() => !(Effects.On("no_jump") || Effects.On("freeze"));
    }

    [HarmonyPatch(typeof(SkillSystem), nameof(SkillSystem.CarryCapacity))]
    internal static class PatchCapacity
    {
        private static void Postfix(ref int __result)
        {
            if (Effects.On("one_hand"))
                __result = Mathf.Min(__result, Mathf.Max(1, Settings.N(Effects.P("one_hand"), "capacity", 1)));
        }
    }
}
