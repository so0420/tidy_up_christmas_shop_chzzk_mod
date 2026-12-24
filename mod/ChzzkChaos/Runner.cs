using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using TidyUp.Net;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ChzzkChaos
{
    /// <summary>매 프레임 처리, 화면 표시(알림/오버레이/테스트 메뉴).</summary>
    internal class Runner : MonoBehaviour
    {
        public static Runner I;

        private class Alert { public string Text, Sub; public float Until, Start; }
        private static readonly List<Alert> alerts = new List<Alert>();

        private bool menuOpen;
        private int cursor;
        private List<MenuItem> items = new List<MenuItem>();
        private class MenuItem { public string Text; public Action Run; }

        private Key menuKey = Key.F8;
        private Texture2D white, vignette;
        private GUIStyle big, small, menuStyle, selStyle, headStyle, queueStyle;
        private Font font;

        private void Awake()
        {
            I = this;
            if (!Enum.TryParse(Plugin.MenuKey.Value, true, out menuKey)) menuKey = Key.F8;
        }

        private void Start()
        {
            StartCoroutine(Settings.PollLoop());
            StartCoroutine(WatchConfig());
            startedChannel = Plugin.Channel.Value;
            Chzzk.Start();
        }

        private void OnDestroy()
        {
            Chzzk.Stop();
        }

        private string startedChannel;

        /// <summary>설치기가 게임 실행 중에 채널을 바꾸면 cfg 를 다시 읽고 다시 연결한다.</summary>
        private System.Collections.IEnumerator WatchConfig()
        {
            string path = Plugin.I.Config.ConfigFilePath;
            DateTime last = System.IO.File.Exists(path) ? System.IO.File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            while (true)
            {
                yield return new WaitForSecondsRealtime(3f);
                DateTime now;
                try { now = System.IO.File.Exists(path) ? System.IO.File.GetLastWriteTimeUtc(path) : DateTime.MinValue; }
                catch { continue; }
                if (now == last) continue;
                last = now;
                try { Plugin.I.Config.Reload(); } catch (Exception e) { Plugin.Log.LogWarning("cfg 다시 읽기 실패: " + e.Message); continue; }
                if (Plugin.Channel.Value != startedChannel)
                {
                    startedChannel = Plugin.Channel.Value;
                    Plugin.Log.LogInfo("[치지직] 채널 설정이 바뀌어 다시 연결");
                    Chzzk.Start();
                }
            }
        }

        public static void ShowAlert(string text, string sub, float seconds)
        {
            if (string.IsNullOrEmpty(text)) return;
            alerts.Add(new Alert { Text = text, Sub = sub ?? "", Start = Time.unscaledTime, Until = Time.unscaledTime + Mathf.Max(1f, seconds) });
            if (alerts.Count > 4) alerts.RemoveAt(0);
        }

        private void Update()
        {
            while (Plugin.MainThread.TryDequeue(out var a))
            {
                try { a(); } catch (Exception e) { Plugin.Log.LogError(e); }
            }
            try
            {
                Dispatcher.Tick();
                Net.Tick();
                Effects.TickWorld(Time.unscaledDeltaTime);
                Effects.Update();
                MenuInput();
            }
            catch (Exception e) { Plugin.Log.LogError("[Runner.Update] " + e); }
        }

        private void LateUpdate()
        {
            try { Effects.LateUpdate(); }
            catch (Exception e) { Plugin.Log.LogError("[Runner.LateUpdate] " + e); }
        }

        // ---- 테스트 메뉴 --------------------------------------------------

        private void BuildItems()
        {
            items = new List<MenuItem>();
            if (Settings.Root["rules"] is JArray rules)
                foreach (var r in rules.OfType<JObject>())
                {
                    int min = Settings.N(r, "min", 0);
                    string name = Settings.S(r, "name", "규칙");
                    items.Add(new MenuItem
                    {
                        Text = "[후원 시뮬레이션] " + min.ToString("N0") + " 치즈 — " + name,
                        Run = () => Dispatcher.OnDonation("테스트", min, "테스트 후원"),
                    });
                }
            foreach (var d in Effects.Defs)
            {
                string id = d.Id;
                items.Add(new MenuItem
                {
                    Text = (d.World ? "[월드] " : d.Timed ? "[지속] " : "[즉발] ") + d.Label + "  (" + id + ")",
                    Run = () => Dispatcher.FireManual(id),
                });
            }
            items.Add(new MenuItem { Text = "[관리] 진행 중인 지속 효과 모두 끄기 (내 화면만)", Run = Effects.ClearAll });
            items.Add(new MenuItem { Text = "[관리] 치지직 다시 연결", Run = () => { Plugin.I.Config.Reload(); startedChannel = Plugin.Channel.Value; Chzzk.Start(); } });
            cursor = Mathf.Clamp(cursor, 0, items.Count - 1);
        }

        private void MenuInput()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb[menuKey].wasPressedThisFrame)
            {
                menuOpen = !menuOpen;
                if (menuOpen) BuildItems();
            }
            if (!menuOpen || items.Count == 0) return;
            if (kb[Key.DownArrow].wasPressedThisFrame) cursor = (cursor + 1) % items.Count;
            if (kb[Key.UpArrow].wasPressedThisFrame) cursor = (cursor - 1 + items.Count) % items.Count;
            if (kb[Key.PageDown].wasPressedThisFrame) cursor = Mathf.Min(items.Count - 1, cursor + 10);
            if (kb[Key.PageUp].wasPressedThisFrame) cursor = Mathf.Max(0, cursor - 10);
            if (kb[Key.Enter].wasPressedThisFrame || kb[Key.NumpadEnter].wasPressedThisFrame)
            {
                try { items[cursor].Run(); }
                catch (Exception e) { Plugin.Log.LogError("[메뉴] " + e); }
            }
        }

        // ---- 그리기 -------------------------------------------------------

        private void EnsureGui()
        {
            if (white != null && big != null) return;
            white = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            white.SetPixel(0, 0, Color.white);
            white.Apply();
            white.hideFlags = HideFlags.HideAndDontSave;

            const int n = 256;
            vignette = new Texture2D(n, n, TextureFormat.RGBA32, false);
            vignette.wrapMode = TextureWrapMode.Clamp;
            vignette.hideFlags = HideFlags.HideAndDontSave;
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);            // 0 가운데 ~ 1 가장자리
                float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.3f, 0.95f, r));
                px[y * n + x] = new Color32(0, 0, 0, (byte)(255f * a));
            }
            vignette.SetPixels32(px);
            vignette.Apply();

            try { font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "맑은 고딕", "Arial" }, 20); }
            catch { font = null; }

            GUIStyle Make(int size, FontStyle fs, TextAnchor anchor)
            {
                var s = new GUIStyle(GUI.skin.label) { fontSize = size, fontStyle = fs, alignment = anchor, wordWrap = true, richText = false };
                if (font != null) s.font = font;
                s.normal.textColor = Color.white;
                return s;
            }
            big = Make(30, FontStyle.Bold, TextAnchor.MiddleCenter);
            small = Make(20, FontStyle.Normal, TextAnchor.MiddleCenter);
            menuStyle = Make(15, FontStyle.Normal, TextAnchor.MiddleLeft);
            menuStyle.wordWrap = false;
            queueStyle = new GUIStyle(menuStyle) { alignment = TextAnchor.MiddleRight, clipping = TextClipping.Overflow };
            selStyle = new GUIStyle(menuStyle) { fontStyle = FontStyle.Bold };
            selStyle.normal.textColor = new Color(1f, 0.9f, 0.3f);
            headStyle = new GUIStyle(menuStyle);
            headStyle.normal.textColor = new Color(0.7f, 0.95f, 1f);
        }

        private void Fill(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, white);
            GUI.color = old;
        }

        private void Shadowed(Rect r, string text, GUIStyle style, float alpha)
        {
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, alpha * 0.85f);
            GUI.Label(new Rect(r.x + 2, r.y + 2, r.width, r.height), text, style);
            GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.Label(r, text, style);
            GUI.color = old;
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            try
            {
                EnsureGui();
                float sw = Screen.width, sh = Screen.height;
                GUI.depth = -1000;

                // 암전 / 터널 시야 (게임 중에만)
                if (Game.InLevel && !Game.Paused)
                {
                    if (Effects.On("darkness"))
                    {
                        float fade = Mathf.Clamp01(Effects.Left("darkness") / 0.6f);
                        Fill(new Rect(0, 0, sw, sh), new Color(0, 0, 0, Mathf.Clamp01(Settings.F(Effects.P("darkness"), "alpha", 0.93f)) * fade));
                    }
                    if (Effects.On("tunnel"))
                    {
                        // size = 보이는 구멍의 화면 높이 대비 반지름
                        float size = Mathf.Clamp(Settings.F(Effects.P("tunnel"), "size", 0.35f), 0.05f, 2f);
                        float fade = Mathf.Clamp01(Effects.Left("tunnel") / 0.6f);
                        float half = sh * size * 1.6f;
                        var rect = new Rect(sw / 2f - half, sh / 2f - half, half * 2f, half * 2f);
                        var old = GUI.color;
                        GUI.color = new Color(1, 1, 1, fade);
                        // 가운데는 투명, 바깥으로 갈수록 검게. 텍스처 밖은 완전히 검게 채운다.
                        GUI.DrawTexture(rect, vignette);
                        GUI.color = old;
                        var black = new Color(0, 0, 0, fade);
                        if (rect.x > 0) { Fill(new Rect(0, 0, rect.x + 1f, sh), black); Fill(new Rect(rect.xMax - 1f, 0, sw - rect.xMax + 1f, sh), black); }
                        if (rect.y > 0) { Fill(new Rect(0, 0, sw, rect.y + 1f), black); Fill(new Rect(0, rect.yMax - 1f, sw, sh - rect.yMax + 1f), black); }
                    }
                }

                // 후원 알림
                float now = Time.unscaledTime;
                alerts.RemoveAll(a => now >= a.Until);
                float y = sh * 0.12f;
                foreach (var a in alerts)
                {
                    float alpha = Mathf.Clamp01((now - a.Start) / 0.25f) * Mathf.Clamp01((a.Until - now) / 0.6f);
                    float w = Mathf.Min(sw * 0.8f, 1100f);
                    float h1 = big.CalcHeight(new GUIContent(a.Text), w - 40f);
                    float h2 = string.IsNullOrEmpty(a.Sub) ? 0f : small.CalcHeight(new GUIContent(a.Sub), w - 40f) + 4f;
                    var box = new Rect((sw - w) / 2f, y, w, h1 + h2 + 24f);
                    Fill(box, new Color(0.05f, 0.08f, 0.12f, 0.78f * alpha));
                    Fill(new Rect(box.x, box.y, box.width, 4f), new Color(0.2f, 0.95f, 0.6f, alpha));
                    Shadowed(new Rect(box.x + 20f, box.y + 12f, w - 40f, h1), a.Text, big, alpha);
                    if (h2 > 0f) Shadowed(new Rect(box.x + 20f, box.y + 12f + h1 + 2f, w - 40f, h2), a.Sub, small, alpha * 0.9f);
                    y += box.height + 8f;
                }

                // 진행 중인 효과 (왼쪽 아래)
                float ay = sh - 40f;
                foreach (var kv in Effects.ActiveList().OrderBy(k => k.Value))
                {
                    string label = Effects.ById.TryGetValue(kv.Key, out var d) ? Settings.S(Effects.P(kv.Key), "label", d.Label) : kv.Key;
                    Shadowed(new Rect(16f, ay, 420f, 24f), label + "  " + kv.Value.ToString("0") + "s", menuStyle, 0.95f);
                    ay -= 22f;
                }
                DrawQueue(sw, sh);

                if (menuOpen) DrawMenu(sw, sh);
            }
            catch (Exception e) { Plugin.Log.LogError("[Runner.OnGUI] " + e); }
        }

        /// <summary>섞기가 끝나기를 기다리는 효과 목록. 오른쪽 위 돈 표시 바로 아래에 작게.</summary>
        private void DrawQueue(float sw, float sh)
        {
            var list = CoopSession.IsGuest ? Net.HostQueue : Effects.WorldWaiting().ToList();
            if (list.Count == 0) return;
            const int max = 5;
            float k = sh / 1080f, line = 21f * k, w = 260f * k, y = 92f * k;
            queueStyle.fontSize = Mathf.Max(10, Mathf.RoundToInt(15f * k));
            void Row(string text, float alpha)
            {
                Shadowed(new Rect(sw - w - 40f * k, y, w, line), text, queueStyle, alpha);
                y += line;
            }
            Row("대기열 " + list.Count, 0.95f);
            int shown = list.Count > max ? max - 1 : list.Count;
            for (int i = 0; i < shown; i++) Row((i + 1) + ". " + list[i], 0.75f);
            if (shown < list.Count) Row("외 " + (list.Count - shown) + "개", 0.6f);
        }

        private void DrawMenu(float sw, float sh)
        {
            const float line = 21f;
            int visible = Mathf.Max(5, Mathf.FloorToInt((sh - 260f) / line));
            float w = 620f, h = 200f + visible * line;
            var box = new Rect(sw - w - 20f, 20f, w, h);
            Fill(box, new Color(0.03f, 0.04f, 0.07f, 0.9f));
            float x = box.x + 14f, y = box.y + 10f;

            void Line(string text, GUIStyle style)
            {
                GUI.Label(new Rect(x, y, w - 28f, line), text, style);
                y += line;
            }

            string role = !CoopSession.Active ? "솔로" : CoopSession.IsHost
                ? "호스트 (게스트 " + Net.GuestCount + "명 중 모드 " + Net.ModdedGuestCount + "명)"
                : "게스트 (호스트 모드: " + (Net.HostHasMod ? "있음" : "확인 안 됨") + ")";
            Line("ChzzkChaos " + Plugin.Version + "   [" + menuKey + "] 닫기   [↑↓ PgUp PgDn] 이동   [Enter] 실행", headStyle);
            Line("설정: " + Settings.Status + " · " + Settings.Source + " · 마지막 확인 " + (Settings.LastOk == default ? "-" : Settings.LastOk.ToString("HH:mm:ss")), menuStyle);
            Line("치지직: " + (Chzzk.ChannelName.Length > 0 ? Chzzk.ChannelName + " · " : "") + Chzzk.Status + "   마지막 후원: " + Dispatcher.LastDonation, menuStyle);
            Line("멀티: " + role + "   대기 중: " + (Dispatcher.PendingCount + Effects.WorldWaitingCount) + "   레벨 안: " + (Game.InLevel ? "예" : "아니오"), menuStyle);
            Line("모드 켜짐: " + (Settings.Enabled ? "예" : "아니오 (settings.json enabled=false)"), menuStyle);
            y += 6f;

            int first = Mathf.Clamp(cursor - visible / 2, 0, Mathf.Max(0, items.Count - visible));
            for (int i = first; i < Mathf.Min(items.Count, first + visible); i++)
            {
                bool sel = i == cursor;
                if (sel) Fill(new Rect(box.x + 6f, y, w - 12f, line), new Color(1f, 1f, 1f, 0.12f));
                Line((sel ? "▶ " : "   ") + items[i].Text, sel ? selStyle : menuStyle);
            }
        }
    }
}
