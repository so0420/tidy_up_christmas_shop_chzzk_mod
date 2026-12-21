using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ChzzkChaosInstaller
{
    /// <summary>설치/삭제 로직 (GUI 와 명령줄 모드가 함께 쓴다).</summary>
    public static class Core
    {
        public const string GameFolderName = "Tidy Up Christmas Shop";
        public const string GameExe = "TidyUp.exe";
        public const string AppId = "5535320";
        public const string PluginDirName = "ChzzkChaos";
        public const string CfgName = "so0420.tidyup.chzzkchaos.cfg";
        private const string MarkerName = "ChzzkChaos.installer.txt";

        // BepInEx 압축에 들어 있는, 게임 폴더 최상위에 풀리는 항목들.
        private static readonly string[] LoaderRootFiles = { "winhttp.dll", "doorstop_config.ini", ".doorstop_version", "changelog.txt" };

        public class Status
        {
            public bool GameFound, LoaderInstalled, ModInstalled, ModUpToDate, LoaderByUs, GameRunning;
            public List<string> OtherPlugins = new List<string>();
        }

        // ---- 게임 폴더 찾기 -----------------------------------------------

        public static string FindGameDir()
        {
            foreach (var lib in SteamLibraries())
            {
                string dir = Path.Combine(lib, "steamapps", "common", GameFolderName);
                if (IsGameDir(dir)) return dir;
            }
            return null;
        }

        public static bool IsGameDir(string dir)
        {
            try { return !string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, GameExe)); }
            catch { return false; }
        }

        private static IEnumerable<string> SteamLibraries()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var roots = new List<string>();
            foreach (var key in new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", @"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam" })
            {
                try { if (Registry.GetValue(key, "InstallPath", null) is string s && s.Length > 0) roots.Add(s); } catch { }
            }
            try
            {
                if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string s && s.Length > 0)
                    roots.Add(s.Replace('/', '\\'));
            }
            catch { }
            roots.Add(@"C:\Program Files (x86)\Steam");

            foreach (var root in roots)
            {
                if (seen.Add(root)) yield return root;
                string vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
                string text;
                try { text = File.Exists(vdf) ? File.ReadAllText(vdf) : null; } catch { text = null; }
                if (text == null) continue;
                foreach (Match m in Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\""))
                {
                    string p = m.Groups[1].Value.Replace(@"\\", @"\");
                    if (seen.Add(p)) yield return p;
                }
            }
        }

        // ---- 상태 ---------------------------------------------------------

        private static string PluginDir(string game) => Path.Combine(game, "BepInEx", "plugins", PluginDirName);
        private static string PluginDll(string game) => Path.Combine(PluginDir(game), "ChzzkChaos.dll");
        private static string Marker(string game) => Path.Combine(game, "BepInEx", MarkerName);
        public static string CfgPath(string game) => Path.Combine(game, "BepInEx", "config", CfgName);

        public static Status GetStatus(string game)
        {
            var s = new Status { GameFound = IsGameDir(game) };
            if (!s.GameFound) return s;
            s.GameRunning = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(GameExe)).Length > 0;
            s.LoaderInstalled = File.Exists(Path.Combine(game, "winhttp.dll"))
                                && File.Exists(Path.Combine(game, "BepInEx", "core", "BepInEx.dll"));
            s.LoaderByUs = File.Exists(Marker(game));
            string dll = PluginDll(game);
            s.ModInstalled = File.Exists(dll);
            if (s.ModInstalled)
            {
                try { s.ModUpToDate = Hash(File.ReadAllBytes(dll)) == Hash(Resource("ChzzkChaos.dll")); } catch { }
            }
            string plugins = Path.Combine(game, "BepInEx", "plugins");
            if (Directory.Exists(plugins))
            {
                foreach (var e in Directory.GetFileSystemEntries(plugins))
                {
                    string name = Path.GetFileName(e);
                    if (!string.Equals(name, PluginDirName, StringComparison.OrdinalIgnoreCase)) s.OtherPlugins.Add(name);
                }
            }
            return s;
        }

        private static byte[] Resource(string name)
        {
            using (var st = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (st == null) throw new InvalidOperationException("설치기에 " + name + " 이(가) 들어 있지 않습니다.");
                using (var ms = new MemoryStream())
                {
                    st.CopyTo(ms);
                    return ms.ToArray();
                }
            }
        }

        private static string Hash(byte[] data)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(data));
        }

        // ---- 설치 ---------------------------------------------------------

        public static void Install(string game, Action<string> log)
        {
            if (!IsGameDir(game)) throw new InvalidOperationException("게임 폴더가 아닙니다 (" + GameExe + " 없음).");
            var st = GetStatus(game);
            if (st.GameRunning) throw new InvalidOperationException("게임이 실행 중입니다. 게임을 끄고 다시 시도하세요.");

            if (!st.LoaderInstalled)
            {
                log("BepInEx(모드 로더) 설치 중...");
                using (var zip = new ZipArchive(new MemoryStream(Resource("BepInEx.zip")), ZipArchiveMode.Read))
                {
                    string root = Path.GetFullPath(game) + Path.DirectorySeparatorChar;
                    foreach (var entry in zip.Entries)
                    {
                        string dest = Path.GetFullPath(Path.Combine(game, entry.FullName));
                        if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;   // 폴더 밖으로 나가는 경로 방지
                        if (entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\"))
                        {
                            Directory.CreateDirectory(dest);
                            continue;
                        }
                        Directory.CreateDirectory(Path.GetDirectoryName(dest));
                        entry.ExtractToFile(dest, true);
                    }
                }
                Directory.CreateDirectory(Path.Combine(game, "BepInEx"));
                File.WriteAllText(Marker(game), "이 BepInEx 는 ChzzkChaos 설치기가 설치했습니다. 설치기의 삭제 기능이 이 파일을 보고 함께 지울지 판단합니다.\r\n");
                log("  완료");
            }
            else log("BepInEx 가 이미 설치되어 있어 그대로 둡니다.");

            log("ChzzkChaos 모드 복사 중...");
            Directory.CreateDirectory(PluginDir(game));
            File.WriteAllBytes(PluginDll(game), Resource("ChzzkChaos.dll"));
            log("  완료");

            log("설치가 끝났습니다. 게임을 실행하고 F8 을 누르면 테스트 메뉴가 열립니다.");
        }

        // ---- 설정 파일 ----------------------------------------------------

        public const string SettingsName = "ChzzkChaos.settings.json";
        public static string SettingsPath(string game) => Path.Combine(game, "BepInEx", "config", SettingsName);

        /// <summary>BepInEx 설정 파일(cfg)의 값 하나를 바꾼다. 파일이 없으면 최소 형태로 만든다.</summary>
        public static void WriteCfg(string game, string section, string key, string value)
        {
            string path = CfgPath(game);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string text = File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : "";
            text = SetValue(text, section, key, value ?? "");
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }

        private static string SetValue(string text, string section, string key, string value)
        {
            // 같은 이름의 키가 다른 섹션에 있을 수 있으므로 섹션 안에서만 찾는다.
            var head = new Regex(@"(?m)^\[" + Regex.Escape(section) + @"\][ \t]*(?=\r?$)");
            var m = head.Match(text);
            if (!m.Success)
                return text.TrimEnd() + (text.Trim().Length > 0 ? "\r\n\r\n" : "") + "[" + section + "]\r\n\r\n" + key + " = " + value + "\r\n";
            int start = m.Index + m.Length;
            var next = new Regex(@"(?m)^\[").Match(text, start);
            int end = next.Success ? next.Index : text.Length;
            string body = text.Substring(start, end - start);
            var line = new Regex("(?m)^" + Regex.Escape(key) + @"[ \t]*=[^\r\n]*");
            if (line.IsMatch(body)) body = line.Replace(body, (key + " = " + value).Replace("$", "$$"), 1);
            else body = "\r\n\r\n" + key + " = " + value + body;
            return text.Substring(0, start) + body + text.Substring(end);
        }

        public static string ReadCfg(string game, string section, string key)
        {
            try
            {
                string path = CfgPath(game);
                if (!File.Exists(path)) return "";
                string text = File.ReadAllText(path, Encoding.UTF8);
                var m = new Regex(@"(?m)^\[" + Regex.Escape(section) + @"\][ \t]*(?=\r?$)").Match(text);
                if (!m.Success) return "";
                int start = m.Index + m.Length;
                var next = new Regex(@"(?m)^\[").Match(text, start);
                string body = text.Substring(start, (next.Success ? next.Index : text.Length) - start);
                var v = Regex.Match(body, "(?m)^" + Regex.Escape(key) + @"[ \t]*=[ \t]*([^\r\n]*?)[ \t]*\r?$");
                return v.Success ? v.Groups[1].Value : "";
            }
            catch { return ""; }
        }

        // ---- 삭제 ---------------------------------------------------------

        public static void Uninstall(string game, bool removeLoader, bool removeConfig, Action<string> log)
        {
            if (!IsGameDir(game)) throw new InvalidOperationException("게임 폴더가 아닙니다 (" + GameExe + " 없음).");
            var st = GetStatus(game);
            if (st.GameRunning) throw new InvalidOperationException("게임이 실행 중입니다. 게임을 끄고 다시 시도하세요.");

            if (Directory.Exists(PluginDir(game)))
            {
                Directory.Delete(PluginDir(game), true);
                log("ChzzkChaos 모드 삭제됨");
            }
            else log("ChzzkChaos 모드는 설치되어 있지 않습니다.");

            if (removeConfig)
            {
                foreach (var name in new[] { CfgName, "ChzzkChaos.default-settings.json", SettingsName })
                {
                    string p = Path.Combine(game, "BepInEx", "config", name);
                    if (File.Exists(p)) { File.Delete(p); log("설정 파일 삭제됨: " + name); }
                }
            }

            if (removeLoader)
            {
                if (st.OtherPlugins.Count > 0)
                {
                    log("다른 모드(" + string.Join(", ", st.OtherPlugins) + ")가 있어 BepInEx 는 남겨 둡니다.");
                }
                else
                {
                    string bep = Path.Combine(game, "BepInEx");
                    if (Directory.Exists(bep)) Directory.Delete(bep, true);
                    foreach (var f in LoaderRootFiles)
                    {
                        string p = Path.Combine(game, f);
                        if (File.Exists(p)) File.Delete(p);
                    }
                    log("BepInEx(모드 로더) 삭제됨 — 게임이 원래 상태로 돌아갔습니다.");
                }
            }
            log("삭제가 끝났습니다.");
        }
    }
}
