using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;

namespace ChzzkChaosInstaller
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            // Newtonsoft.Json 은 exe 안에 리소스로 들어 있다. 처음 쓰기 전에 풀어 주도록 등록한다.
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                string name = new AssemblyName(e.Name).Name + ".dll";
                using (var st = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                {
                    if (st == null) return null;
                    using (var ms = new MemoryStream())
                    {
                        st.CopyTo(ms);
                        return Assembly.Load(ms.ToArray());
                    }
                }
            };
            return Run(args);
        }

        private static string Arg(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int Run(string[] args)
        {
            // 명령줄 모드 (자동화/테스트용):
            //   --status [폴더]
            //   --install [폴더] [--channel 주소]
            //   --uninstall [폴더] [--keep-loader] [--keep-config]
            //   --check-channel 주소
            //   --export [폴더] 파일   /   --import [폴더] 파일또는코드
            if (args.Length > 0 && args[0].StartsWith("--"))
            {
                try
                {
                    string dir = args.Length > 1 && !args[1].StartsWith("--") ? args[1] : Core.FindGameDir();
                    Action<string> log = Console.WriteLine;
                    switch (args[0])
                    {
                        case "--status":
                        {
                            var s = Core.GetStatus(dir);
                            Console.WriteLine("dir=" + dir);
                            Console.WriteLine("game=" + s.GameFound + " loader=" + s.LoaderInstalled + " mod=" + s.ModInstalled
                                              + " upToDate=" + s.ModUpToDate + " loaderByUs=" + s.LoaderByUs
                                              + " running=" + s.GameRunning + " others=" + s.OtherPlugins.Count);
                            Console.WriteLine("channel=" + Core.ReadCfg(dir, "Chzzk", "Channel"));
                            return 0;
                        }
                        case "--install":
                        {
                            Core.Install(dir, log);
                            string ch = Arg(args, "--channel");
                            if (ch != null)
                            {
                                if (!ChzzkCheck.Parse(ch, out _, out _)) { Console.WriteLine("오류: 채널 주소 형식이 아닙니다."); return 1; }
                                Core.WriteCfg(dir, "Chzzk", "Channel", ch.Trim());
                                Console.WriteLine("채널 저장됨");
                            }
                            if (!File.Exists(Core.SettingsPath(dir)))
                                SettingsStore.Save(dir, SettingsStore.Normalize(Catalog.DefaultSettings()));
                            return 0;
                        }
                        case "--uninstall":
                            Core.Uninstall(dir, Array.IndexOf(args, "--keep-loader") < 0, Array.IndexOf(args, "--keep-config") < 0, log);
                            return 0;
                        case "--check-channel":
                        {
                            var r = ChzzkCheck.Check(args.Length > 1 ? args[1] : "");
                            Console.WriteLine("input=" + r.InputOk + " channel=" + r.ChannelOk + " chat=" + r.ChatOk
                                              + " name=" + r.ChannelName + " live=" + r.LiveStatus + " url=" + r.Normalized);
                            if (r.Error != null) Console.WriteLine("error=" + r.Error);
                            return r.ChatOk ? 0 : 1;
                        }
                        case "--export":
                        {
                            var root = SettingsStore.Load(dir, out _);
                            string file = args[args.Length - 1];
                            File.WriteAllText(file, SettingsStore.ForExport(root).ToString(Newtonsoft.Json.Formatting.Indented));
                            Console.WriteLine(SettingsStore.ToCode(root));
                            return 0;
                        }
                        case "--import":
                        {
                            string src = args[args.Length - 1];
                            string text = File.Exists(src) ? File.ReadAllText(src) : src;
                            var root = SettingsStore.Import(text, SettingsStore.Load(dir, out _));
                            SettingsStore.Save(dir, root);
                            Console.WriteLine("불러옴: 규칙 " + ((Newtonsoft.Json.Linq.JArray)root["rules"]).Count + "개");
                            return 0;
                        }
                        default:
                            Console.WriteLine("알 수 없는 옵션: " + args[0]);
                            return 2;
                    }
                }
                catch (Exception e)
                {
                    Console.WriteLine("오류: " + e.Message);
                    return 1;
                }
            }

            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/ChzzkChaosInstaller;component/Theme.xaml", UriKind.Absolute),
            });
            if (args.Length > 1 && args[0] == "-selftest") return SelfTest.Run(app, args[1]);
            if (args.Length > 1 && args[0] == "-snapshot") return Snapshot.Run(app, args[1], args.Length > 2 ? args[2] : null);
            app.DispatcherUnhandledException += (s, e) =>
            {
                MessageBox.Show("예상하지 못한 오류가 났습니다:\n\n" + e.Exception.Message, "ChzzkChaos 설치기", MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };
            return app.Run(new MainWindow());
        }
    }
}
