using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ChzzkChaosInstaller
{
    public class EffectInfo
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public string Kind { get; set; }
        public string Desc { get; set; }
        public JArray Params { get; set; }
        public string KindLabel => Kind == "timed" ? "지속" : Kind == "world" ? "월드" : "즉발";
        public bool IsLocal => Kind != "world";
        public string Display => Label;
        public string Tooltip => Desc;
        public override string ToString() => Label;

        public JToken DefaultOf(string key) =>
            Params?.OfType<JObject>().FirstOrDefault(p => (string)p["key"] == key)?["default"];
    }

    /// <summary>효과 목록(shared/effects.json)과 기본 설정(shared/default-settings.json).</summary>
    public static class Catalog
    {
        public static readonly List<EffectInfo> Effects = new List<EffectInfo>();
        public static readonly Dictionary<string, EffectInfo> ById = new Dictionary<string, EffectInfo>();

        static Catalog()
        {
            var cat = JObject.Parse(Text("effects.json"));
            foreach (JObject e in (JArray)cat["effects"])
            {
                var info = new EffectInfo
                {
                    Id = (string)e["id"], Label = (string)e["label"], Kind = (string)e["kind"],
                    Desc = (string)e["desc"] ?? "", Params = e["params"] as JArray ?? new JArray(),
                };
                Effects.Add(info);
                ById[info.Id] = info;
            }
        }

        public static string Text(string resource)
        {
            using (var st = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
            using (var rd = new StreamReader(st, Encoding.UTF8))
                return rd.ReadToEnd();
        }

        public static JObject DefaultSettings() => JObject.Parse(Text("default-settings.json"));
    }

    public static class SettingsStore
    {
        public const string CodePrefix = "CHZZKCHAOS1:";

        /// <summary>빠진 항목을 기본값으로 채운다 (이전 버전 파일도 열리게).</summary>
        public static JObject Normalize(JObject root)
        {
            var def = Catalog.DefaultSettings();
            foreach (var key in new[] { "donation", "alert", "queue", "test" })
            {
                if (!(root[key] is JObject o)) root[key] = def[key].DeepClone();
                else foreach (var kv in (JObject)def[key]) if (o[kv.Key] == null) o[kv.Key] = kv.Value.DeepClone();
            }
            if (!(root["rules"] is JArray)) root["rules"] = new JArray();
            if (!(root["effects"] is JObject)) root["effects"] = new JObject();
            if (root["enabled"] == null) root["enabled"] = true;
            if (root["matchMode"] == null) root["matchMode"] = "highest";
            if (root["pollSeconds"] == null) root["pollSeconds"] = 5;
            root["_help"] = def["_help"].DeepClone();
            root["version"] = def["version"];
            return root;
        }

        public static JObject Load(string game, out string warning)
        {
            warning = null;
            string path = Core.SettingsPath(game);
            if (File.Exists(path))
            {
                try
                {
                    string text = File.ReadAllText(path, Encoding.UTF8);
                    if (!string.IsNullOrWhiteSpace(text)) return Normalize(JObject.Parse(text));
                }
                catch (Exception e)
                {
                    warning = "설정 파일을 읽지 못해 기본값으로 열었습니다 (" + e.Message + "). 저장하면 덮어씁니다.";
                }
            }
            return Normalize(Catalog.DefaultSettings());
        }

        public static void Save(string game, JObject root)
        {
            string path = Core.SettingsPath(game);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            // 화면이 만들어 둔 빈 효과 설정({})은 빼고 쓴다. 원본은 화면이 참조하고 있어 사본을 고친다.
            var copy = (JObject)root.DeepClone();
            if (copy["effects"] is JObject fx)
                foreach (var p in fx.Properties().Where(p => p.Value is JObject o && !o.HasValues).ToList()) p.Remove();
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, copy.ToString(Formatting.Indented), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        /// <summary>공유용 사본: 테스트 실행 정보는 뺀다.</summary>
        public static JObject ForExport(JObject root)
        {
            var o = (JObject)root.DeepClone();
            if (o["effects"] is JObject fx)
                foreach (var p in fx.Properties().Where(p => p.Value is JObject e && !e.HasValues).ToList()) p.Remove();
            o.Remove("test");
            o.Remove("_help");
            o["_exported"] = new JObject { ["by"] = "ChzzkChaos", ["at"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm") };
            return o;
        }

        public static string ToCode(JObject root)
        {
            var bytes = Encoding.UTF8.GetBytes(ForExport(root).ToString(Formatting.None));
            using (var ms = new MemoryStream())
            {
                using (var gz = new GZipStream(ms, CompressionLevel.Optimal, true)) gz.Write(bytes, 0, bytes.Length);
                return CodePrefix + Convert.ToBase64String(ms.ToArray());
            }
        }

        /// <summary>내보낸 JSON 파일 내용 또는 공유 코드를 읽는다. 현재 설정의 테스트 정보는 유지한다.</summary>
        public static JObject Import(string text, JObject current)
        {
            text = (text ?? "").Trim();
            string json;
            int at = text.IndexOf(CodePrefix, StringComparison.OrdinalIgnoreCase);
            if (at >= 0)
            {
                string b64 = new string(text.Substring(at + CodePrefix.Length).Where(c => !char.IsWhiteSpace(c)).ToArray());
                byte[] raw;
                try { raw = Convert.FromBase64String(b64); }
                catch { throw new FormatException("공유 코드가 잘렸거나 잘못되었습니다."); }
                using (var gz = new GZipStream(new MemoryStream(raw), CompressionMode.Decompress))
                using (var rd = new StreamReader(gz, Encoding.UTF8))
                    json = rd.ReadToEnd();
            }
            else json = text;

            JObject o;
            try { o = JObject.Parse(json); }
            catch (Exception e) { throw new FormatException("설정 파일 형식이 아닙니다: " + e.Message); }
            if (!(o["rules"] is JArray)) throw new FormatException("후원 규칙(rules)이 없는 파일입니다.");
            o.Remove("_exported");
            if (current?["test"] != null) o["test"] = current["test"].DeepClone();
            return Normalize(o);
        }
    }
}
