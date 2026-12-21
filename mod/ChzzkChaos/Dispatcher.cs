using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using TidyUp.Net;
using UnityEngine;

namespace ChzzkChaos
{
    /// <summary>후원 → 규칙 → 효과 실행. 멀티에서는 호스트를 거쳐 전원에게 나눠준다.</summary>
    internal static class Dispatcher
    {
        private class Job
        {
            public string User, Text;
            public int Amount;
            public float Queued;
            public List<JObject> Effects;   // null 이면 규칙으로 결정
        }

        private static readonly Queue<Job> pending = new Queue<Job>();
        private static float nextAt;
        public static int PendingCount => pending.Count;
        public static string LastDonation = "-";

        // ---- 입력 ---------------------------------------------------------

        public static void OnDonation(string user, int amount, string text)
        {
            LastDonation = user + " " + amount + " (" + DateTime.Now.ToString("HH:mm:ss") + ")";
            Plugin.Log.LogInfo("[후원] " + user + " " + amount + " : " + text);
            if (!Settings.Enabled) return;
            pending.Enqueue(new Job { User = user, Amount = amount, Text = text, Queued = Time.unscaledTime });
        }

        public static void OnRemoteTest(JObject test)
        {
            // 모든 클라이언트가 같은 settings.json 을 읽으므로, 중복 실행을 막기 위해 솔로/호스트만 처리.
            if (CoopSession.Active && !CoopSession.IsHost) return;
            string effect = Settings.S(test, "effect", "");
            string user = Settings.S(test, "user", "테스트");
            if (!string.IsNullOrEmpty(effect))
            {
                var fx = (JObject)test.DeepClone();
                fx.Remove("nonce"); fx.Remove("effect"); fx.Remove("amount"); fx.Remove("user"); fx.Remove("text");
                fx["id"] = effect;
                pending.Enqueue(new Job
                {
                    User = user, Amount = 0, Text = Settings.S(test, "text", ""), Queued = Time.unscaledTime,
                    Effects = new List<JObject> { fx },
                });
            }
            else
            {
                OnDonation(user, Settings.N(test, "amount", 1000), Settings.S(test, "text", ""));
            }
        }

        /// <summary>테스트 메뉴에서 효과 하나를 바로 실행.</summary>
        public static void FireManual(string id)
        {
            pending.Enqueue(new Job
            {
                User = "테스트", Amount = 0, Text = "", Queued = Time.unscaledTime,
                Effects = new List<JObject> { new JObject { ["id"] = id } },
            });
        }

        // ---- 처리 ---------------------------------------------------------

        public static void Tick()
        {
            if (pending.Count == 0) return;
            float now = Time.unscaledTime;
            var q = Settings.Root["queue"] as JObject;
            float hold = Settings.F(q, "maxHoldSeconds", 600f);

            var job = pending.Peek();
            if (!Game.InLevel)
            {
                // 레벨 밖(메뉴/로딩)에서는 들고 있다가 너무 오래되면 버린다.
                if (now - job.Queued > hold) pending.Dequeue();
                return;
            }
            if (now < nextAt) return;
            pending.Dequeue();
            nextAt = now + Mathf.Max(0f, Settings.F(q, "gapSeconds", 1.5f));
            try { Run(job); }
            catch (Exception e) { Plugin.Log.LogError("[Dispatcher] " + e); }
        }

        private static void Run(Job job)
        {
            var list = job.Effects ?? Match(job.Amount, job.Text);
            if (list.Count == 0)
            {
                Plugin.Log.LogInfo("[후원] " + job.Amount + " → 실행할 효과 없음 (맞는 규칙 없음 또는 확률 꽝)");
                return;
            }
            var labels = new List<string>();
            void AddLabel(string l) { if (!string.IsNullOrEmpty(l) && !labels.Contains(l)) labels.Add(l); }
            foreach (var fx in list)
            {
                string id = Settings.S(fx, "id", "");
                string group = Settings.S(fx, Picker.GroupKey, "");
                if (id == Picker.NoneId) { AddLabel(group); continue; }   // 꽝 (빈 묶음)
                if (!Effects.ById.TryGetValue(id, out var def))
                {
                    Plugin.Log.LogWarning("[Dispatcher] 모르는 효과 id: " + id);
                    continue;
                }
                var p = Settings.Resolve(def, fx);
                p.Remove(Picker.GroupKey);
                if (!Settings.B(p, "enabled", true)) continue;
                // 묶음에 label 이 있으면 알림에는 묶음 이름 하나만 보인다.
                AddLabel(group.Length > 0 ? group : Settings.S(p, "label", def.Label));
                Route(def, p);
            }
            if (labels.Count == 0) return;

            var a = Settings.Root["alert"] as JObject;
            if (Settings.B(a, "enabled", true))
            {
                string text = (job.Amount > 0 ? Settings.S(a, "format", "{user}님 {amount}치즈 → {effects}") : "[테스트] {effects}")
                    .Replace("{user}", job.User)
                    .Replace("{amount}", job.Amount.ToString("N0"))
                    .Replace("{effects}", string.Join(" + ", labels))
                    .Replace("{message}", job.Text ?? "");
                string sub = Settings.B(a, "showMessage", true) ? job.Text : "";
                float secs = Settings.F(a, "seconds", 6f);
                var msg = new JObject { ["t"] = "alert", ["text"] = text, ["sub"] = sub, ["sec"] = secs };
                if (!CoopSession.Active) Runner.ShowAlert(text, sub, secs);
                else if (CoopSession.IsHost) { Runner.ShowAlert(text, sub, secs); Net.SendToGuests(msg); }
                else Net.SendToHost(msg);   // 호스트가 전원(나 포함)에게 다시 뿌린다
            }
        }

        private static List<JObject> Match(int amount, string text)
        {
            var result = new List<JObject>();
            if (!(Settings.Root["rules"] is JArray rules)) return result;
            var hits = new List<JObject>();
            foreach (var t in rules)
            {
                if (!(t is JObject r) || !Settings.B(r, "enabled", true)) continue;
                int min = Settings.N(r, "min", 0);
                int max = Settings.N(r, "max", int.MaxValue);
                if (amount < min || amount > max) continue;
                string kw = Settings.S(r, "keyword", "");
                if (!string.IsNullOrEmpty(kw) && (text ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) < 0) continue;
                hits.Add(r);
            }
            if (hits.Count == 0) return result;
            if (Settings.S(Settings.Root, "matchMode", "highest") != "all")
                hits = new List<JObject> { hits.OrderByDescending(r => Settings.N(r, "min", 0)).First() };
            var rolls = new List<string>();
            foreach (var r in hits)
            {
                if (!Picker.RollRule(r, rolls)) continue;
                result.AddRange(Picker.Expand(r["effects"] as JArray, Settings.S(r, "pick", "all"),
                    Settings.N(r, "count", 1), rolls));
            }
            if (rolls.Count > 0) Plugin.Log.LogInfo("[확률] " + string.Join(" / ", rolls));
            return result;
        }

        // ---- 라우팅 -------------------------------------------------------

        /// <summary>효과를 받아야 할 곳으로 보낸다 (이 클라이언트가 발신자).</summary>
        public static void Route(Effects.Def def, JObject p)
        {
            if (!CoopSession.Active)
            {
                if (def.World) Effects.RunWorld(def, p); else Effects.StartLocal(def, p);
                return;
            }
            if (def.World)
            {
                if (CoopSession.IsHost) Effects.RunWorld(def, p);
                else Net.SendToHost(new JObject { ["t"] = "world", ["p"] = p });
                return;
            }
            string target = Settings.S(p, "target", "all");
            if (target == "self") { Effects.StartLocal(def, p); return; }
            if (CoopSession.IsHost) HostDistribute(def, p, target);
            else Net.SendToHost(new JObject { ["t"] = "local", ["p"] = p });
        }

        /// <summary>호스트: 로컬 효과를 대상에게 나눠준다.</summary>
        public static void HostDistribute(Effects.Def def, JObject p, string target)
        {
            var msg = new JObject { ["t"] = "fx", ["p"] = p };
            if (target == "random")
            {
                var guests = Net.ModdedGuests();
                int pick = UnityEngine.Random.Range(0, guests.Count + 1);
                if (pick == guests.Count) Effects.StartLocal(def, p);
                else Net.SendToGuest(guests[pick], msg);
                return;
            }
            Effects.StartLocal(def, p);
            Net.SendToGuests(msg);
        }
    }
}
