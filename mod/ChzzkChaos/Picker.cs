using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace ChzzkChaos
{
    /// <summary>
    /// 규칙의 effects 목록에서 실제로 실행할 효과를 고른다 (가중치/확률/묶음). Unity 에 의존하지 않는다.
    ///
    /// 항목 하나는 둘 중 하나다:
    ///   효과:  { "id": "untidy", "count": 40, "weight": 10, "chance": 30 }
    ///   묶음:  { "label": "대박!", "weight": 10, "pick": "all", "effects": [ ...항목... ] }
    ///          effects 가 비어 있는 묶음은 "꽝" (아무 효과 없음, label 만 알림에 표시).
    ///
    /// pick = "random": weight(기본 1) 비율로 count(기본 1)개를 중복 없이 뽑는다.
    /// pick = "all":    전부 실행. chance(0~100)가 있는 항목은 그 확률로만 실행.
    /// </summary>
    internal static class Picker
    {
        public const string GroupKey = "_group";
        public const string NoneId = "_none";
        // 효과 항목에서 지울 뽑기용 키. count/pick 은 묶음에서만 뽑기 뜻이고, 효과에서는
        // 파라미터(예: untidy 의 count)이므로 지우면 안 된다.
        private static readonly string[] MetaKeys = { "weight", "chance" };
        private static readonly Random rng = new Random();

        /// <summary>0 이상 1 미만 난수. 테스트에서 바꿔 끼울 수 있다.</summary>
        public static Func<double> Next01 = () => rng.NextDouble();

        public static bool IsBundle(JObject e) => e["effects"] is JArray && e["id"] == null;

        public static List<JObject> Expand(JArray entries, string pick, int count, List<string> log, string group = null, int depth = 0)
        {
            var result = new List<JObject>();
            if (entries == null || depth > 8) return result;
            var list = entries.OfType<JObject>().Where(e => Bool(e, "enabled", true)).ToList();
            if (list.Count == 0) return result;

            if (string.Equals(pick, "random", StringComparison.OrdinalIgnoreCase))
            {
                var pool = list.Select(e => (e, w: Math.Max(0.0, Num(e, "weight", 1)))).Where(t => t.w > 0).ToList();
                for (int n = 0; n < Math.Max(1, count) && pool.Count > 0; n++)
                {
                    double total = pool.Sum(t => t.w);
                    double r = Next01() * total;
                    int idx = pool.Count - 1;
                    for (int i = 0; i < pool.Count; i++)
                    {
                        if (r < pool[i].w) { idx = i; break; }
                        r -= pool[i].w;
                    }
                    var chosen = pool[idx];
                    pool.RemoveAt(idx);
                    log?.Add("'" + Describe(chosen.e) + "' 뽑힘 (" + (chosen.w / total * 100).ToString("0.##") + "%)");
                    AddEntry(chosen.e, result, log, group, depth);
                }
            }
            else
            {
                foreach (var e in list)
                {
                    if (e["chance"] != null && e["chance"].Type != JTokenType.Null)
                    {
                        double c = Num(e, "chance", 100);
                        bool hit = Next01() * 100 < c;
                        log?.Add("'" + Describe(e) + "' " + c.ToString("0.##") + "% → " + (hit ? "당첨" : "꽝"));
                        if (!hit) continue;
                    }
                    AddEntry(e, result, log, group, depth);
                }
            }
            return result;
        }

        /// <summary>규칙 자체의 chance(0~100). 없으면 항상 통과.</summary>
        public static bool RollRule(JObject rule, List<string> log)
        {
            if (rule["chance"] == null || rule["chance"].Type == JTokenType.Null) return true;
            double c = Num(rule, "chance", 100);
            bool hit = Next01() * 100 < c;
            log?.Add("규칙 '" + Str(rule, "name", "?") + "' " + c.ToString("0.##") + "% → " + (hit ? "실행" : "꽝"));
            return hit;
        }

        private static void AddEntry(JObject e, List<JObject> result, List<string> log, string group, int depth)
        {
            if (IsBundle(e))
            {
                string label = Str(e, "label", "");
                string g = label.Length > 0 ? label : group;
                var sub = Expand((JArray)e["effects"], Str(e, "pick", "all"), (int)Num(e, "count", 1), log, g, depth + 1);
                if (sub.Count == 0 && !string.IsNullOrEmpty(g))
                    sub.Add(new JObject { ["id"] = NoneId, [GroupKey] = g });   // 꽝도 알림에는 보이게
                result.AddRange(sub);
                return;
            }
            var fx = (JObject)e.DeepClone();
            foreach (var k in MetaKeys) fx.Remove(k);
            if (!string.IsNullOrEmpty(group)) fx[GroupKey] = group;
            result.Add(fx);
        }

        private static string Describe(JObject e)
        {
            string label = Str(e, "label", "");
            if (label.Length > 0) return label;
            if (IsBundle(e)) return ((JArray)e["effects"]).Count == 0 ? "꽝" : "묶음";
            return Str(e, "id", "?");
        }

        private static double Num(JObject o, string key, double def)
        {
            try { var t = o[key]; return t == null || t.Type == JTokenType.Null ? def : t.Value<double>(); }
            catch { return def; }
        }

        private static bool Bool(JObject o, string key, bool def)
        {
            try { var t = o[key]; return t == null || t.Type == JTokenType.Null ? def : t.Value<bool>(); }
            catch { return def; }
        }

        private static string Str(JObject o, string key, string def)
        {
            try { var t = o[key]; return t == null || t.Type == JTokenType.Null ? def : t.ToString(); }
            catch { return def; }
        }
    }
}
