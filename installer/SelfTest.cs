using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using Newtonsoft.Json.Linq;

namespace ChzzkChaosInstaller
{
    /// <summary>개발용: 화면 없이 편집 로직을 확인한다 (-selftest 게임폴더).</summary>
    internal static class SelfTest
    {
        public static int Run(Application app, string game)
        {
            int fails = 0;
            void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) fails++; }
            var vm = new MainVM();
            app.Startup += (s, e) =>
            {
                try
                {
                    if (File.Exists(Core.SettingsPath(game))) File.Delete(Core.SettingsPath(game));
                    vm.GameDir = game;
                    Check(vm.Rules.Count == 6, "기본 규칙 6개");
                    var bigRule = vm.Rules[4];
                    Check(bigRule.Entries.Count == 2 && bigRule.Entries[0].Percent == "90%" && bigRule.Entries[1].Percent == "10%", "묶음 90/10 표시: " + bigRule.Summary);

                    var r = vm.Rules[1]; // 조작 방해 8개 균등
                    Check(r.Entries[0].Percent == "12.5%", "균등 8개 → 12.5% 표시 " + r.Entries[0].Percent);
                    r.Entries[0].Weight = "9";   // 9/(9+7)
                    Check(r.Entries[0].Percent == "56.3%", "가중치 9 → 56.3% " + r.Entries[0].Percent);
                    r.Count = "2";
                    Check(r.ModeText == "랜덤 2개", "개수 2 표시");
                    r.Count = "";
                    r.AddNoneCmd.Execute(null);
                    Check(r.Entries.Last().IsNone && r.Entries.Last().Badge == "꽝", "꽝 추가");
                    r.AddBundleCmd.Execute(null);
                    var b = r.Entries.Last();
                    b.Label = "콤보";
                    b.AddChildCmd.Execute(null);
                    Check(b.Children.Count == 2, "묶음에 효과 추가");
                    b.Children[1].Effect = Catalog.ById["freeze"];
                    b.Children[1].Params.First(p => p.Key == "duration").Text = "3";
                    b.Children[1].Chance = "50";
                    Check((int)b.Children[1].J["duration"] == 3 && (int)b.Children[1].J["chance"] == 50 && (string)b.Children[1].J["id"] == "freeze", "묶음 안 효과 파라미터/확률: " + b.Children[1].J.ToString(Newtonsoft.Json.Formatting.None));
                    b.Children[1].Effect = Catalog.ById["untidy"];
                    Check(b.Children[1].J["duration"] == null && b.Children[1].J["chance"] != null && b.Children[1].J["target"] == null, "효과 바꾸면 예전 파라미터 지움");
                    r.Entries[1].Target = Targets.All.First(c => c.Value == "self");
                    Check((string)r.Entries[1].J["target"] == "self", "대상 self 저장");

                    r.IsRandom = false;
                    Check(r.Entries[0].ShowChance && r.Entries[0].Percent == "100%", "전부 실행으로 바꾸면 확률 100%");
                    r.IsRandom = true;

                    var fx = vm.EffectSettings.First(x => x.Info.Id == "shake");
                    fx.Params.First(p => p.Key == "duration").Text = "9";
                    fx.Enabled = false;
                    Check(fx.Changed, "효과 기본값 바꿈 표시");
                    var hint = vm.Rules[0].Entries.First(x => (string)x.J["id"] == "shake").Params.First(p => p.Key == "duration").Placeholder;
                    Check(hint == "9", "규칙 안 placeholder 가 효과 기본값을 따름: " + hint);

                    vm.Rules[0].Min = "1,500";
                    Check((long)vm.Rules[0].J["min"] == 1500 && vm.Rules[0].RangeText == "1,500 ~ 1,999 치즈", "금액 쉼표 입력");
                    vm.Rules[5].Max = "";
                    Check(vm.Rules[5].J["max"].Type == JTokenType.Null, "최대 비우면 null");

                    string code = SettingsStore.ToCode(vm.Doc.Root);
                    var back = SettingsStore.Import(code, vm.Doc.Root);
                    Check(JToken.DeepEquals(back["rules"], vm.Doc.Root["rules"]), "공유 코드 왕복 (길이 " + code.Length + ")");
                    Check(back["test"] != null && back["_exported"] == null, "불러오면 test 유지/_exported 제거");
                    try { SettingsStore.Import("CHZZKCHAOS1:abc", vm.Doc.Root); Check(false, "잘린 코드 거부"); } catch (FormatException) { Check(true, "잘린 코드 거부"); }
                    try { SettingsStore.Import("{\"a\":1}", vm.Doc.Root); Check(false, "rules 없는 파일 거부"); } catch (FormatException) { Check(true, "rules 없는 파일 거부"); }
                }
                catch (Exception ex) { Console.WriteLine("EXCEPTION " + ex); fails++; }

                // 자동 저장(0.6초) 기다린 뒤 파일 확인
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                t.Tick += (s2, e2) =>
                {
                    t.Stop();
                    try
                    {
                        var saved = JObject.Parse(File.ReadAllText(Core.SettingsPath(game)));
                        Check(saved["effects"]["shake"] != null && (int)saved["effects"]["shake"]["duration"] == 9 && (bool)saved["effects"]["shake"]["enabled"] == false, "자동 저장: 효과 기본값");
                        Check(((JObject)saved["effects"]).Count == 1, "빈 효과 설정은 저장 안 함 (" + ((JObject)saved["effects"]).Count + ")");
                        Check(((JArray)saved["rules"][1]["effects"]).Count == 10, "자동 저장: 규칙 항목 10개");
                        long n0 = (long)saved["test"]["nonce"];
                        vm.TestRuleCmd.Execute(null);
                        var after = JObject.Parse(File.ReadAllText(Core.SettingsPath(game)));
                        Check((long)after["test"]["nonce"] == n0 + 1 && (string)after["test"]["effect"] == "", "테스트 → nonce 증가, 즉시 저장 (금액 " + after["test"]["amount"] + ")");
                    }
                    catch (Exception ex) { Console.WriteLine("EXCEPTION " + ex); fails++; }
                    Console.WriteLine(fails == 0 ? "ALL PASS" : fails + " FAIL");
                    app.Shutdown(fails);
                };
                t.Start();
            };
            return app.Run();
        }
    }
}
