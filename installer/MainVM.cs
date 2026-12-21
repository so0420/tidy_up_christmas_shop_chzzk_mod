using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ChzzkChaosInstaller
{
    public class MainVM : Bindable
    {
        public Doc Doc { get; } = new Doc();
        private readonly DispatcherTimer saveTimer, statusTimer;

        public MainVM()
        {
            saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            saveTimer.Tick += (s, e) => { saveTimer.Stop(); SaveNow(); };
            statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            statusTimer.Tick += (s, e) => RefreshStatus(quiet: true);
            Doc.Changed += () =>
            {
                Dirty = true;
                saveTimer.Stop();
                saveTimer.Start();
            };

            BrowseCmd = new Cmd(Browse);
            InstallCmd = new Cmd(async () => await Install(), () => !Busy && Status.GameFound);
            UninstallCmd = new Cmd(async () => await Uninstall(), () => !Busy && Status.GameFound && (Status.ModInstalled || Status.LoaderInstalled));
            CheckChannelCmd = new Cmd(async () => await CheckChannel(), () => !Checking);
            SaveChannelCmd = new Cmd(SaveChannel, () => Status.GameFound);
            OpenChannelCmd = new Cmd(() => Open(ChannelResult?.Normalized ?? "https://chzzk.naver.com"));
            AddRuleCmd = new Cmd(AddRule);
            DupRuleCmd = new Cmd(DupRule, () => SelectedRule != null);
            DelRuleCmd = new Cmd(DelRule, () => SelectedRule != null);
            RuleUpCmd = new Cmd(() => MoveRule(-1), () => SelectedRule != null);
            RuleDownCmd = new Cmd(() => MoveRule(1), () => SelectedRule != null);
            SortRulesCmd = new Cmd(SortRules);
            TestRuleCmd = new Cmd(() => Test(null, SelectedRule?.MinValue ?? 1000), () => SelectedRule != null);
            ExportFileCmd = new Cmd(ExportFile);
            ImportFileCmd = new Cmd(ImportFile);
            CopyCodeCmd = new Cmd(CopyCode);
            PasteCodeCmd = new Cmd(PasteCode);
            ResetAllCmd = new Cmd(ResetAll);
            ApplyJsonCmd = new Cmd(ApplyJson);
            ReloadJsonCmd = new Cmd(() => JsonText = Doc.Root.ToString(Formatting.Indented));
            OpenFolderCmd = new Cmd(() => { if (Status.GameFound) Open(GameDir); });
            NavCmd = new Cmd(p => Page = p as string ?? "install");

            GameDir = Core.FindGameDir() ?? "";
            statusTimer.Start();
        }

        // ---- 페이지 ---------------------------------------------------------

        private string page = "install";
        public string Page { get => page; set { page = value; Raise(); Raise(nameof(ShareSummary)); if (value == "json") JsonText = Doc.Root.ToString(Formatting.Indented); } }
        public ICommand NavCmd { get; }

        // ---- 게임 폴더 / 상태 ----------------------------------------------

        private string gameDir;
        public string GameDir
        {
            get => gameDir;
            set
            {
                gameDir = (value ?? "").Trim();
                Raise();
                RefreshStatus(quiet: false);
                LoadSettings();
                Channel = Status.GameFound ? Core.ReadCfg(gameDir, "Chzzk", "Channel") : "";
                SavedChannel = Channel;
                RemoteUrl = Status.GameFound ? Core.ReadCfg(gameDir, "Settings", "RemoteUrl") : "";
                ChannelResult = null;
            }
        }

        public Core.Status Status { get; private set; } = new Core.Status();

        public string GameLine => Status.GameFound ? "찾음" : string.IsNullOrEmpty(GameDir) ? "자동으로 찾지 못했습니다. 폴더를 직접 골라 주세요." : "이 폴더에 TidyUp.exe 가 없습니다.";
        public string LoaderLine => Status.LoaderInstalled ? (Status.LoaderByUs ? "설치됨 (이 설치기가 설치)" : "설치됨") : "없음";
        public string ModLine => !Status.ModInstalled ? "설치 안 됨" : Status.ModUpToDate ? "최신 버전 설치됨" : "이전 버전 설치됨 · 업데이트하세요";
        public string RunLine => Status.GameRunning ? "실행 중 · 설치/삭제하려면 게임을 꺼 주세요" : "꺼져 있음";
        public string Headline =>
            !Status.GameFound ? "게임 폴더를 찾아 주세요" :
            Status.ModInstalled && Status.ModUpToDate ? "모드가 설치되어 있습니다" :
            Status.ModInstalled ? "새 버전으로 업데이트할 수 있습니다" : "아직 모드가 설치되지 않았습니다";
        public string InstallLabel => Status.ModInstalled ? (Status.ModUpToDate ? "다시 설치" : "업데이트") : "설치하기";
        public string SideStatus => !Status.GameFound ? "게임 폴더 없음" : !Status.ModInstalled ? "모드 미설치" : Status.ModUpToDate ? "모드 설치됨" : "업데이트 필요";
        public bool SideOk => Status.GameFound && Status.ModInstalled && Status.ModUpToDate;

        private void RefreshStatus(bool quiet)
        {
            var s = Core.GetStatus(GameDir);
            bool same = quiet && s.GameFound == Status.GameFound && s.LoaderInstalled == Status.LoaderInstalled
                        && s.ModInstalled == Status.ModInstalled && s.ModUpToDate == Status.ModUpToDate && s.GameRunning == Status.GameRunning;
            Status = s;
            if (same) return;
            Raise(nameof(Status)); Raise(nameof(GameLine)); Raise(nameof(LoaderLine)); Raise(nameof(ModLine)); Raise(nameof(RunLine));
            Raise(nameof(Headline)); Raise(nameof(InstallLabel)); Raise(nameof(SideStatus)); Raise(nameof(SideOk));
            CommandManager.InvalidateRequerySuggested();
        }

        public ICommand BrowseCmd { get; }
        public ICommand InstallCmd { get; }
        public ICommand UninstallCmd { get; }
        public ICommand OpenFolderCmd { get; }

        private bool removeLoader = true, removeConfig;
        public bool RemoveLoader { get => removeLoader; set { removeLoader = value; Raise(); } }
        public bool RemoveConfig { get => removeConfig; set { removeConfig = value; Raise(); } }

        private bool busy;
        public bool Busy { get => busy; set { busy = value; Raise(); CommandManager.InvalidateRequerySuggested(); } }

        private readonly StringBuilder log = new StringBuilder();
        public string Log => log.ToString();
        private void AddLog(string line)
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                log.AppendLine(line);
                Raise(nameof(Log));
            });
        }

        private void Browse()
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "Tidy Up Christmas Shop 이 설치된 폴더 (TidyUp.exe 가 있는 곳)",
                SelectedPath = Directory.Exists(GameDir) ? GameDir : "",
            })
            {
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) GameDir = dlg.SelectedPath;
            }
        }

        private async Task Install()
        {
            Busy = true;
            try
            {
                if (Dirty) SaveNow();
                string dir = GameDir;
                await Task.Run(() => Core.Install(dir, AddLog));
                if (!File.Exists(Core.SettingsPath(dir))) SaveNow();
                if (Channel.Trim().Length > 0 && Channel.Trim() != SavedChannel) SaveChannel();
            }
            catch (Exception e) { AddLog("오류: " + e.Message); }
            finally { Busy = false; RefreshStatus(false); }
        }

        private async Task Uninstall()
        {
            var ok = MessageBox.Show(Application.Current.MainWindow,
                "ChzzkChaos 모드를 삭제할까요?" + (RemoveLoader ? "\n모드 로더(BepInEx)도 함께 지웁니다." : "") +
                (RemoveConfig ? "\n후원 규칙과 채널 설정도 지웁니다. (필요하면 먼저 '공유'에서 내보내기 하세요)" : ""),
                "삭제 확인", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (ok != MessageBoxResult.OK) return;
            Busy = true;
            try
            {
                string dir = GameDir;
                bool l = RemoveLoader, c = RemoveConfig;
                await Task.Run(() => Core.Uninstall(dir, l, c, AddLog));
            }
            catch (Exception e) { AddLog("오류: " + e.Message); }
            finally { Busy = false; RefreshStatus(false); }
        }

        // ---- 치지직 ---------------------------------------------------------

        private string channel = "";
        public string Channel { get => channel; set { channel = value ?? ""; Raise(); Raise(nameof(ChannelDirty)); } }
        private string savedChannel = "";
        public string SavedChannel { get => savedChannel; set { savedChannel = value ?? ""; Raise(); Raise(nameof(ChannelDirty)); } }
        public bool ChannelDirty => Channel.Trim() != SavedChannel.Trim();

        private ChzzkCheck.Result channelResult;
        public ChzzkCheck.Result ChannelResult { get => channelResult; set { channelResult = value; Raise(); Raise(nameof(HasChannelResult)); } }
        public bool HasChannelResult => ChannelResult != null;

        private bool checking;
        public bool Checking { get => checking; set { checking = value; Raise(); CommandManager.InvalidateRequerySuggested(); } }

        private string channelMessage = "";
        public string ChannelMessage { get => channelMessage; set { channelMessage = value; Raise(); } }

        public ICommand CheckChannelCmd { get; }
        public ICommand SaveChannelCmd { get; }
        public ICommand OpenChannelCmd { get; }

        private async Task CheckChannel()
        {
            Checking = true;
            ChannelResult = null;
            ChannelMessage = "확인 중...";
            try
            {
                var r = await ChzzkCheck.CheckAsync(Channel);
                ChannelResult = r;
                if (r.ChatOk) ChannelMessage = "채팅방까지 연결을 확인했습니다. 저장하면 게임이 이 채널의 후원을 받습니다.";
                else ChannelMessage = r.Error ?? "확인하지 못했습니다.";
                if (r.InputOk && r.Normalized != null && r.ChannelOk) Channel = r.Normalized;
            }
            finally { Checking = false; }
        }

        private void SaveChannel()
        {
            try
            {
                string v = Channel.Trim();
                if (v.Length > 0 && !ChzzkCheck.Parse(v, out _, out _))
                {
                    ChannelMessage = "채널 주소 형식이 아니라 저장하지 않았습니다.";
                    return;
                }
                Core.WriteCfg(GameDir, "Chzzk", "Channel", v);
                SavedChannel = v;
                ChannelMessage = v.Length == 0 ? "채널 연결을 껐습니다." : "저장했습니다. 게임이 켜져 있으면 몇 초 안에 다시 연결합니다.";
            }
            catch (Exception e) { ChannelMessage = "저장 실패: " + e.Message; }
        }

        private string remoteUrl = "";
        public string RemoteUrl
        {
            get => remoteUrl;
            set
            {
                if (value == null || value == remoteUrl) return;
                remoteUrl = value.Trim();
                Raise();
                if (Status.GameFound) try { Core.WriteCfg(GameDir, "Settings", "RemoteUrl", remoteUrl); } catch { }
            }
        }

        // 후원 종류
        private bool HasType(string t) => (Doc.Root?["donation"]?["types"] as JArray)?.Any(x => (string)x == t) ?? false;
        private void SetType(string t, bool on)
        {
            var d = (JObject)Doc.Root["donation"];
            if (!(d["types"] is JArray arr)) d["types"] = arr = new JArray();
            var cur = arr.FirstOrDefault(x => (string)x == t);
            if (on && cur == null) arr.Add(t);
            if (!on && cur != null) cur.Remove();
            Doc.Touch();
        }
        public bool TypeChat { get => HasType("CHAT"); set { SetType("CHAT", value); Raise(); } }
        public bool TypeVideo { get => HasType("VIDEO"); set { SetType("VIDEO", value); Raise(); } }
        public bool TypeMission { get => HasType("MISSION"); set { SetType("MISSION", value); Raise(); } }
        public bool TypeMissionJoin { get => HasType("MISSION_PARTICIPATION"); set { SetType("MISSION_PARTICIPATION", value); Raise(); } }
        public bool TypeParty { get => HasType("PARTY"); set { SetType("PARTY", value); Raise(); } }
        public bool AcceptTest
        {
            get => Doc.Root?["donation"]?["acceptTest"]?.Type != JTokenType.Boolean || (bool)Doc.Root["donation"]["acceptTest"];
            set { Doc.Root["donation"]["acceptTest"] = value; Raise(); Doc.Touch(); }
        }

        // ---- 설정 문서 ------------------------------------------------------

        public ObservableCollection<RuleVM> Rules { get; } = new ObservableCollection<RuleVM>();
        public ObservableCollection<EffectSettingVM> EffectSettings { get; } = new ObservableCollection<EffectSettingVM>();
        public ICollectionView EffectsView { get; private set; }

        private RuleVM selectedRule;
        public RuleVM SelectedRule { get => selectedRule; set { selectedRule = value; Raise(); Raise(nameof(HasRule)); CommandManager.InvalidateRequerySuggested(); } }
        public bool HasRule => SelectedRule != null;

        private bool dirty;
        public bool Dirty { get => dirty; set { dirty = value; Raise(); } }
        private string saveStatus = "";
        public string SaveStatus { get => saveStatus; set { saveStatus = value; Raise(); } }

        private void LoadSettings()
        {
            saveTimer.Stop();
            Doc.Root = Status.GameFound ? SettingsStore.Load(GameDir, out string warn) : SettingsStore.Normalize(Catalog.DefaultSettings());
            Dirty = false;
            SaveStatus = !Status.GameFound ? "게임 폴더를 찾으면 저장됩니다"
                : File.Exists(Core.SettingsPath(GameDir)) ? "설정 파일을 불러왔습니다" : "기본 설정 (아직 저장 안 됨)";
            RebuildFromDoc();
        }

        private void RebuildFromDoc()
        {
            int sel = SelectedRule != null ? Rules.IndexOf(SelectedRule) : 0;
            Rules.Clear();
            foreach (var r in ((JArray)Doc.Root["rules"]).OfType<JObject>()) Rules.Add(new RuleVM(Doc, r));
            SelectedRule = Rules.Count == 0 ? null : Rules[Math.Max(0, Math.Min(sel, Rules.Count - 1))];

            EffectSettings.Clear();
            foreach (var e in Catalog.Effects) EffectSettings.Add(new EffectSettingVM(Doc, e, id => Test(id, 0)));
            EffectsView = CollectionViewSource.GetDefaultView(EffectSettings);
            EffectsView.GroupDescriptions.Clear();
            EffectsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(EffectSettingVM.KindLabel)));
            EffectsView.Filter = o => ((EffectSettingVM)o).Matches(EffectFilter);
            Raise(nameof(EffectsView));
            RaiseAll();
        }

        private string effectFilter = "";
        public string EffectFilter { get => effectFilter; set { effectFilter = value ?? ""; Raise(); EffectsView?.Refresh(); } }

        private void SaveNow()
        {
            if (!Status.GameFound) { SaveStatus = "게임 폴더가 없어 저장하지 못했습니다"; return; }
            try
            {
                SettingsStore.Save(GameDir, Doc.Root);
                Dirty = false;
                SaveStatus = "저장됨 " + DateTime.Now.ToString("HH:mm:ss");
            }
            catch (Exception e) { SaveStatus = "저장 실패: " + e.Message; }
        }

        // 전체 옵션
        public bool ModEnabled { get => Doc.Root?["enabled"]?.Type != JTokenType.Boolean || (bool)Doc.Root["enabled"]; set { Doc.Root["enabled"] = value; Raise(); Doc.Touch(); } }
        public bool MatchAll { get => (string)Doc.Root?["matchMode"] == "all"; set { Doc.Root["matchMode"] = value ? "all" : "highest"; Raise(); Raise(nameof(MatchHighest)); Raise(nameof(MatchMode)); Doc.Touch(); } }
        public bool MatchHighest { get => !MatchAll; set => MatchAll = !value; }
        /// <summary>라디오 버튼용: "highest" | "all".</summary>
        public string MatchMode
        {
            get => MatchAll ? "all" : "highest";
            set { if ((value == "all" || value == "highest") && value != MatchMode) MatchAll = value == "all"; }
        }

        private JObject Sec(string k) => Doc.Root?[k] as JObject;
        private string GetNum(string sec, string key) => Num.Text(Sec(sec)?[key]);
        private void SetNum(string sec, string key, string v, double min, double max, [System.Runtime.CompilerServices.CallerMemberName] string prop = null)
        {
            if (!Num.TryParse(v, out double d)) return;
            Sec(sec)[key] = Num.ToToken(Math.Max(min, Math.Min(max, d)));
            Raise(prop); Doc.Touch();
        }
        public bool AlertEnabled { get => Sec("alert")?["enabled"]?.Type != JTokenType.Boolean || (bool)Sec("alert")["enabled"]; set { Sec("alert")["enabled"] = value; Raise(); Doc.Touch(); } }
        public bool AlertShowMessage { get => Sec("alert")?["showMessage"]?.Type != JTokenType.Boolean || (bool)Sec("alert")["showMessage"]; set { Sec("alert")["showMessage"] = value; Raise(); Doc.Touch(); } }
        public string AlertSeconds { get => GetNum("alert", "seconds"); set => SetNum("alert", "seconds", value, 1, 60); }
        public string AlertFormat { get => (string)Sec("alert")?["format"] ?? ""; set { Sec("alert")["format"] = value ?? ""; Raise(); Doc.Touch(); } }
        public string GapSeconds { get => GetNum("queue", "gapSeconds"); set => SetNum("queue", "gapSeconds", value, 0, 60); }
        public string MaxHoldSeconds { get => GetNum("queue", "maxHoldSeconds"); set => SetNum("queue", "maxHoldSeconds", value, 0, 86400); }

        // ---- 규칙 편집 ------------------------------------------------------

        public ICommand AddRuleCmd { get; }
        public ICommand DupRuleCmd { get; }
        public ICommand DelRuleCmd { get; }
        public ICommand RuleUpCmd { get; }
        public ICommand RuleDownCmd { get; }
        public ICommand SortRulesCmd { get; }
        public ICommand TestRuleCmd { get; }

        private JArray RulesArr => (JArray)Doc.Root["rules"];

        private void AddRule()
        {
            double next = Rules.Count == 0 ? 1000 : Rules.Max(r => r.MinValue) + 1000;
            var j = new JObject
            {
                ["name"] = "새 규칙", ["enabled"] = true, ["min"] = Num.ToToken(next), ["max"] = null, ["pick"] = "random",
                ["effects"] = new JArray(new JObject { ["id"] = "shake" }),
            };
            RulesArr.Add(j);
            var vm = new RuleVM(Doc, j);
            Rules.Add(vm);
            SelectedRule = vm;
            Doc.Touch();
        }

        private void DupRule()
        {
            var j = (JObject)SelectedRule.J.DeepClone();
            j["name"] = SelectedRule.Name + " (복사)";
            int i = Rules.IndexOf(SelectedRule) + 1;
            RulesArr.Insert(i, j);
            var vm = new RuleVM(Doc, j);
            Rules.Insert(i, vm);
            SelectedRule = vm;
            Doc.Touch();
        }

        private void DelRule()
        {
            var r = SelectedRule;
            if (MessageBox.Show(Application.Current.MainWindow, "'" + r.Name + "' 규칙을 지울까요?", "규칙 삭제",
                    MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            int i = Rules.IndexOf(r);
            r.J.Remove();
            Rules.Remove(r);
            SelectedRule = Rules.Count == 0 ? null : Rules[Math.Min(i, Rules.Count - 1)];
            Doc.Touch();
        }

        private void MoveRule(int d)
        {
            var r = SelectedRule;
            int i = Rules.IndexOf(r), j = i + d;
            if (j < 0 || j >= Rules.Count) return;
            Rules.Move(i, j);
            r.J.Remove();
            RulesArr.Insert(j, r.J);
            SelectedRule = r;
            Doc.Touch();
        }

        private void SortRules()
        {
            var sorted = Rules.OrderBy(r => r.MinValue).ToList();
            var sel = SelectedRule;
            RulesArr.RemoveAll();
            Rules.Clear();
            foreach (var r in sorted) { RulesArr.Add(r.J); Rules.Add(r); }
            SelectedRule = sel;
            Doc.Touch();
        }

        private string testMessage = "";
        public string TestMessage { get => testMessage; set { testMessage = value; Raise(); } }

        /// <summary>test.nonce 를 올려 저장하면, 켜져 있는 게임이 바로 테스트를 실행한다.</summary>
        private void Test(string effect, double amount)
        {
            var t = (JObject)Doc.Root["test"];
            t["nonce"] = (long)Num.Get(t["nonce"], 0) + 1;
            t["effect"] = effect ?? "";
            t["amount"] = Num.ToToken(amount);
            t["user"] = "테스트";
            t["text"] = "설치기에서 보낸 테스트";
            saveTimer.Stop();
            SaveNow();
            string what = effect != null ? (Catalog.ById.TryGetValue(effect, out var e) ? e.Label : effect) : Num.Money(amount) + " 치즈 후원";
            TestMessage = Status.GameRunning
                ? what + " 테스트를 보냈습니다. 게임 화면을 확인하세요 (솔로 또는 호스트, 레벨 안에서 실행)."
                : what + " 테스트를 저장했지만 게임이 꺼져 있습니다. 게임을 켠 뒤 다시 눌러 주세요.";
        }

        // ---- 공유 -----------------------------------------------------------

        public ICommand ExportFileCmd { get; }
        public ICommand ImportFileCmd { get; }
        public ICommand CopyCodeCmd { get; }
        public ICommand PasteCodeCmd { get; }
        public ICommand ResetAllCmd { get; }

        private string shareMessage = "";
        public string ShareMessage { get => shareMessage; set { shareMessage = value; Raise(); } }

        private string pasteText = "";
        public string PasteText { get => pasteText; set { pasteText = value ?? ""; Raise(); } }

        public string ShareSummary =>
            "후원 규칙 " + Rules.Count + "개 · 바꾼 효과 설정 " + EffectSettings.Count(e => e.Changed) + "개";

        private void ExportFile()
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "설정 내보내기",
                FileName = "ChzzkChaos-설정-" + DateTime.Now.ToString("yyyyMMdd") + ".json",
                Filter = "ChzzkChaos 설정 (*.json)|*.json",
            };
            if (dlg.ShowDialog(Application.Current.MainWindow) != true) return;
            try
            {
                File.WriteAllText(dlg.FileName, SettingsStore.ForExport(Doc.Root).ToString(Formatting.Indented), new UTF8Encoding(false));
                ShareMessage = "내보냈습니다: " + dlg.FileName;
            }
            catch (Exception e) { ShareMessage = "내보내기 실패: " + e.Message; }
        }

        private void ImportFile()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "설정 불러오기", Filter = "ChzzkChaos 설정 (*.json)|*.json|모든 파일|*.*" };
            if (dlg.ShowDialog(Application.Current.MainWindow) != true) return;
            try { ImportText(File.ReadAllText(dlg.FileName, Encoding.UTF8), Path.GetFileName(dlg.FileName)); }
            catch (Exception e) { ShareMessage = "불러오기 실패: " + e.Message; }
        }

        private void CopyCode()
        {
            try
            {
                Clipboard.SetText(SettingsStore.ToCode(Doc.Root));
                ShareMessage = "공유 코드를 클립보드에 복사했습니다. 디스코드 등에 붙여넣어 같이 할 사람에게 보내세요.";
            }
            catch (Exception e) { ShareMessage = "복사 실패: " + e.Message; }
        }

        private void PasteCode()
        {
            string text = PasteText.Trim();
            if (text.Length == 0) { try { text = Clipboard.GetText(); } catch { } }
            if (string.IsNullOrWhiteSpace(text)) { ShareMessage = "붙여넣을 공유 코드가 없습니다."; return; }
            try { ImportText(text, "공유 코드"); PasteText = ""; }
            catch (Exception e) { ShareMessage = "불러오기 실패: " + e.Message; }
        }

        private void ImportText(string text, string from)
        {
            var o = SettingsStore.Import(text, Doc.Root);
            int n = ((JArray)o["rules"]).Count;
            if (MessageBox.Show(Application.Current.MainWindow,
                    from + "의 설정(후원 규칙 " + n + "개)으로 지금 설정을 바꿀까요?\n지금 설정은 사라집니다. 필요하면 먼저 내보내기 하세요.",
                    "설정 불러오기", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            Doc.Root = o;
            RebuildFromDoc();
            Doc.Touch();
            ShareMessage = from + "에서 불러왔습니다 (후원 규칙 " + n + "개).";
        }

        private void ResetAll()
        {
            if (MessageBox.Show(Application.Current.MainWindow, "후원 규칙과 효과 설정을 모두 처음 상태로 되돌릴까요?", "기본값으로",
                    MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
            var test = Doc.Root["test"]?.DeepClone();
            Doc.Root = SettingsStore.Normalize(Catalog.DefaultSettings());
            if (test != null) Doc.Root["test"] = test;
            RebuildFromDoc();
            Doc.Touch();
            ShareMessage = "기본 설정으로 되돌렸습니다.";
        }

        // ---- JSON 직접 편집 -------------------------------------------------

        public ICommand ApplyJsonCmd { get; }
        public ICommand ReloadJsonCmd { get; }
        private string jsonText = "";
        public string JsonText { get => jsonText; set { jsonText = value ?? ""; Raise(); } }
        private string jsonMessage = "";
        public string JsonMessage { get => jsonMessage; set { jsonMessage = value; Raise(); } }

        private void ApplyJson()
        {
            try
            {
                var o = JObject.Parse(JsonText);
                if (!(o["rules"] is JArray)) throw new FormatException("rules 배열이 없습니다.");
                Doc.Root = SettingsStore.Normalize(o);
                RebuildFromDoc();
                Doc.Touch();
                JsonMessage = "적용했습니다.";
            }
            catch (Exception e) { JsonMessage = "JSON 오류: " + e.Message; }
        }

        private static void Open(string target)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
        }

        public string Version => "v" + typeof(MainVM).Assembly.GetName().Version.ToString(3);

        public void OnClosing()
        {
            if (Dirty) { saveTimer.Stop(); SaveNow(); }
        }
    }
}
