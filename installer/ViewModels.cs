using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Newtonsoft.Json.Linq;

namespace ChzzkChaosInstaller
{
    public abstract class Bindable : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        protected void Raise([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        protected void RaiseAll() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    public class Cmd : ICommand
    {
        private readonly Action<object> run;
        private readonly Func<object, bool> can;
        public Cmd(Action run, Func<bool> can = null) : this(_ => run(), can == null ? (Func<object, bool>)null : _ => can()) { }
        public Cmd(Action<object> run, Func<object, bool> can = null) { this.run = run; this.can = can; }
        public event EventHandler CanExecuteChanged { add => CommandManager.RequerySuggested += value; remove => CommandManager.RequerySuggested -= value; }
        public bool CanExecute(object p) => can?.Invoke(p) ?? true;
        public void Execute(object p) => run(p);
    }

    /// <summary>편집 중인 설정 문서. 값이 바뀌면 Changed 로 알리고, 창이 잠시 뒤 파일에 저장한다.</summary>
    public class Doc
    {
        public JObject Root;
        public event Action Changed;
        public void Touch() => Changed?.Invoke();
        public JObject EffectOverrides => (JObject)Root["effects"];
    }

    public static class Num
    {
        public static bool TryParse(string s, out double v)
        {
            s = (s ?? "").Trim().Replace(",", "");
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }

        public static JToken ToToken(double v) =>
            Math.Abs(v - Math.Round(v)) < 1e-9 && Math.Abs(v) < 1e15 ? (JToken)(long)Math.Round(v) : v;

        public static string Text(JToken t)
        {
            if (t == null || t.Type == JTokenType.Null) return "";
            if (t.Type == JTokenType.Float) return ((double)t).ToString("0.###", CultureInfo.InvariantCulture);
            return t.ToString();
        }

        public static double Get(JToken t, double def)
        {
            if (t == null || t.Type == JTokenType.Null) return def;
            try { return t.Value<double>(); } catch { return def; }
        }

        public static string Money(double v) => v.ToString("#,0", CultureInfo.InvariantCulture);

        public static string Pct(double p) =>
            p >= 99.95 ? "100%" : p <= 0 ? "0%" : p < 0.1 ? "<0.1%" : p.ToString("0.#", CultureInfo.InvariantCulture) + "%";
    }

    public class Choice
    {
        public string Value { get; set; }
        public string Label { get; set; }
        public override string ToString() => Label;
    }

    /// <summary>효과 파라미터 하나 (규칙 안의 효과 또는 효과 기본값 화면).</summary>
    public class ParamVM : Bindable
    {
        private readonly Doc doc;
        private readonly JObject target;
        private readonly Func<JToken> inherited;
        private readonly Action changed;

        public string Key { get; }
        public string Label { get; }
        public string Unit { get; }
        public string Type { get; }
        public double Min { get; }
        public double Max { get; }
        public List<Choice> Options { get; }
        public bool IsNum => Type == "num";
        public bool IsBool => Type == "bool";
        public bool IsSelect => Type == "select";

        public ParamVM(Doc doc, JObject target, JObject meta, Func<JToken> inherited, Action changed = null)
        {
            this.doc = doc;
            this.target = target;
            this.inherited = inherited;
            this.changed = changed;
            Key = (string)meta["key"];
            Label = (string)meta["label"];
            Unit = (string)meta["unit"] ?? "";
            Type = (string)meta["type"] ?? "num";
            Min = Num.Get(meta["min"], double.MinValue);
            Max = Num.Get(meta["max"], double.MaxValue);
            if (meta["options"] is JArray opts)
                Options = opts.Select(o => new Choice { Value = (string)o[0], Label = (string)o[1] }).ToList();
        }

        public string Placeholder => Num.Text(inherited());

        public bool IsSet => target[Key] != null;

        public string Text
        {
            get => Num.Text(target[Key]);
            set
            {
                if (string.IsNullOrWhiteSpace(value)) target.Remove(Key);
                else if (Num.TryParse(value, out double v)) target[Key] = Num.ToToken(Math.Max(Min, Math.Min(Max, v)));
                else return;
                Raise(); Raise(nameof(IsSet));
                changed?.Invoke();
                doc.Touch();
            }
        }

        public bool BoolValue
        {
            get => (target[Key] ?? inherited())?.Type == JTokenType.Boolean && (bool)(target[Key] ?? inherited());
            set
            {
                target[Key] = value;
                Raise(); Raise(nameof(IsSet));
                changed?.Invoke();
                doc.Touch();
            }
        }

        public Choice SelectValue
        {
            get
            {
                string v = (string)(target[Key] ?? inherited());
                return Options?.FirstOrDefault(o => o.Value == v) ?? Options?.FirstOrDefault();
            }
            set
            {
                if (value == null) return;
                target[Key] = value.Value;
                Raise(); Raise(nameof(IsSet));
                changed?.Invoke();
                doc.Touch();
            }
        }

        public void Reset()
        {
            target.Remove(Key);
            RaiseAll();
            changed?.Invoke();
        }
    }

    /// <summary>효과 항목들을 가진 것 (규칙 또는 묶음).</summary>
    public interface IEntryOwner
    {
        bool IsRandom { get; }
        void Recalc();
        void RemoveEntry(EntryVM e);
        void MoveEntry(EntryVM e, int delta);
    }

    public static class Targets
    {
        public static readonly List<Choice> All = new List<Choice>
        {
            new Choice { Value = "", Label = "기본값 따름" },
            new Choice { Value = "all", Label = "모두 (모드 설치한 전원)" },
            new Choice { Value = "self", Label = "후원 받은 사람만" },
            new Choice { Value = "random", Label = "한 명 랜덤" },
        };
        public static readonly List<Choice> NoInherit = All.Skip(1).ToList();
    }

    /// <summary>규칙 안의 효과 하나 / 묶음 하나 / 꽝.</summary>
    public class EntryVM : Bindable, IEntryOwner
    {
        private readonly Doc doc;
        public JObject J { get; }
        public IEntryOwner Owner { get; }
        public ObservableCollection<EntryVM> Children { get; } = new ObservableCollection<EntryVM>();
        public ObservableCollection<ParamVM> Params { get; } = new ObservableCollection<ParamVM>();
        public List<EffectInfo> AllEffects => Catalog.Effects;
        public string Badge => IsBundle ? (IsNone ? "꽝" : "묶음") : Effect?.KindLabel ?? "?";
        public List<Choice> TargetChoices => Targets.All;

        public ICommand RemoveCmd { get; }
        public ICommand UpCmd { get; }
        public ICommand DownCmd { get; }
        public ICommand AddChildCmd { get; }
        public ICommand ToggleCmd { get; }

        public EntryVM(Doc doc, JObject j, IEntryOwner owner)
        {
            this.doc = doc;
            J = j;
            Owner = owner;
            RemoveCmd = new Cmd(() => Owner.RemoveEntry(this));
            UpCmd = new Cmd(() => Owner.MoveEntry(this, -1));
            DownCmd = new Cmd(() => Owner.MoveEntry(this, 1));
            AddChildCmd = new Cmd(AddChild);
            ToggleCmd = new Cmd(() => Expanded = !Expanded);
            if (IsBundle)
            {
                foreach (var c in ((JArray)J["effects"]).OfType<JObject>()) Children.Add(new EntryVM(doc, c, this));
            }
            BuildParams();
        }

        public bool IsBundle => J["id"] == null && J["effects"] is JArray;
        public bool IsEffect => !IsBundle;
        public bool IsNone => IsBundle && Children.Count == 0;
        public bool HasChildren => IsBundle && Children.Count > 0;
        public bool ShowWeight => Owner.IsRandom;
        public bool ShowChance => !Owner.IsRandom;

        // ---- 효과 ----
        public EffectInfo Effect
        {
            get => Catalog.ById.TryGetValue((string)J["id"] ?? "", out var e) ? e : null;
            set
            {
                if (value == null || value.Id == (string)J["id"]) return;
                J["id"] = value.Id;
                // 다른 효과의 파라미터는 의미가 없으니 지운다 (확률/대상 값은 남긴다).
                foreach (var p in J.Properties().Select(p => p.Name).ToList())
                    if (p != "id" && p != "weight" && p != "chance" && p != "target") J.Remove(p);
                if (!value.IsLocal) J.Remove("target");
                BuildParams();
                Raise(); Raise(nameof(Badge)); Raise(nameof(Name)); Raise(nameof(IsLocalEffect)); Raise(nameof(Desc)); Raise(nameof(DetailHint)); Raise(nameof(HasParams));
                doc.Touch();
            }
        }

        public string UnknownId => IsEffect && Effect == null ? "알 수 없는 효과: " + (string)J["id"] : null;
        public string Desc => Effect?.Desc ?? "";
        public bool IsLocalEffect => Effect?.IsLocal ?? false;
        public bool HasParams => Params.Count > 0 || IsLocalEffect;

        private bool expanded;
        public bool Expanded { get => expanded; set { expanded = value; Raise(); } }

        /// <summary>규칙에서 바꾼 값 요약 (접혀 있을 때 보여 준다).</summary>
        public string DetailHint
        {
            get
            {
                if (!IsEffect) return "";
                var parts = new List<string>();
                foreach (var p in Params)
                    if (p.IsSet)
                        parts.Add(p.Label + " " + (p.IsBool ? (p.BoolValue ? "켬" : "끔") : p.IsSelect ? p.SelectValue?.Label : p.Text + p.Unit));
                string t = (string)J["target"];
                if (!string.IsNullOrEmpty(t)) parts.Add(Targets.All.FirstOrDefault(c => c.Value == t)?.Label ?? t);
                return string.Join(" · ", parts);
            }
        }

        public Choice Target
        {
            get => Targets.All.FirstOrDefault(c => c.Value == ((string)J["target"] ?? "")) ?? Targets.All[0];
            set
            {
                if (value == null) return;
                if (value.Value == "") J.Remove("target"); else J["target"] = value.Value;
                Raise(); Raise(nameof(DetailHint));
                doc.Touch();
            }
        }

        private void BuildParams()
        {
            Params.Clear();
            var info = Effect;
            if (info == null) return;
            foreach (JObject meta in info.Params)
            {
                string key = (string)meta["key"];
                Params.Add(new ParamVM(doc, J, meta,
                    () => doc.EffectOverrides[info.Id]?[key] ?? meta["default"],
                    () => Raise(nameof(DetailHint))));
            }
        }

        // ---- 묶음 ----
        public string Label
        {
            get => (string)J["label"] ?? "";
            set { J["label"] = value ?? ""; Raise(); Raise(nameof(Name)); Owner.Recalc(); doc.Touch(); }
        }

        bool IEntryOwner.IsRandom => (string)J["pick"] == "random";

        private void AddChild()
        {
            var j = new JObject { ["id"] = "shake" };
            ((JArray)J["effects"]).Add(j);
            Children.Add(new EntryVM(doc, j, this));
            Raise(nameof(IsNone)); Raise(nameof(HasChildren)); Raise(nameof(Badge)); Raise(nameof(Name));
            Owner.Recalc();
            doc.Touch();
        }

        public void RemoveEntry(EntryVM e)
        {
            e.J.Remove();
            Children.Remove(e);
            Raise(nameof(IsNone)); Raise(nameof(HasChildren)); Raise(nameof(Badge)); Raise(nameof(Name));
            Owner.Recalc();
            doc.Touch();
        }

        public void MoveEntry(EntryVM e, int delta) => RuleVM.Move((JArray)J["effects"], Children, e, delta, doc);

        public void Recalc()
        {
            RuleVM.Calc(Children, ((IEntryOwner)this).IsRandom, 1);
            Owner.Recalc();
        }

        // ---- 확률 ----
        public string Weight
        {
            get => Num.Text(J["weight"]);
            set
            {
                if (string.IsNullOrWhiteSpace(value)) J.Remove("weight");
                else if (Num.TryParse(value, out double v)) J["weight"] = Num.ToToken(Math.Max(0, v));
                else return;
                Raise(); Owner.Recalc(); doc.Touch();
            }
        }

        public string Chance
        {
            get => Num.Text(J["chance"]);
            set
            {
                if (string.IsNullOrWhiteSpace(value)) J.Remove("chance");
                else if (Num.TryParse(value, out double v)) J["chance"] = Num.ToToken(Math.Max(0, Math.Min(100, v)));
                else return;
                Raise(); Owner.Recalc(); doc.Touch();
            }
        }

        public double WeightValue => Num.Get(J["weight"], 1);
        public double ChanceValue => Num.Get(J["chance"], 100);

        private string percent;
        public string Percent { get => percent; set { percent = value; Raise(); } }

        public string Name => IsBundle ? (Label.Length > 0 ? Label : IsNone ? "꽝" : "묶음") : Effect?.Label ?? (string)J["id"];

        public void RefreshOwnerFlags() { Raise(nameof(ShowWeight)); Raise(nameof(ShowChance)); }
    }

    /// <summary>후원 규칙 하나.</summary>
    public class RuleVM : Bindable, IEntryOwner
    {
        private readonly Doc doc;
        public JObject J { get; }
        public ObservableCollection<EntryVM> Entries { get; } = new ObservableCollection<EntryVM>();
        public ICommand AddEffectCmd { get; }
        public ICommand AddBundleCmd { get; }
        public ICommand AddNoneCmd { get; }

        public RuleVM(Doc doc, JObject j)
        {
            this.doc = doc;
            J = j;
            if (!(J["effects"] is JArray)) J["effects"] = new JArray();
            foreach (var e in ((JArray)J["effects"]).OfType<JObject>()) Entries.Add(new EntryVM(doc, e, this));
            AddEffectCmd = new Cmd(() => Add(new JObject { ["id"] = "shake" }));
            AddBundleCmd = new Cmd(() => Add(new JObject { ["label"] = "새 묶음", ["effects"] = new JArray(new JObject { ["id"] = "shake" }) }));
            AddNoneCmd = new Cmd(() => Add(new JObject { ["label"] = "꽝", ["effects"] = new JArray() }));
            Recalc();
        }

        private void Add(JObject j)
        {
            if (IsRandom && j["weight"] == null && Entries.Count > 0) j["weight"] = 1;
            ((JArray)J["effects"]).Add(j);
            Entries.Add(new EntryVM(doc, j, this));
            Recalc();
            doc.Touch();
        }

        public string Name
        {
            get => (string)J["name"] ?? "";
            set { J["name"] = value ?? ""; Raise(); doc.Touch(); }
        }

        public bool Enabled
        {
            get => J["enabled"]?.Type != JTokenType.Boolean || (bool)J["enabled"];
            set { J["enabled"] = value; Raise(); doc.Touch(); }
        }

        public string Min
        {
            get => Num.Text(J["min"]);
            set
            {
                if (string.IsNullOrWhiteSpace(value)) J["min"] = 0;
                else if (Num.TryParse(value, out double v)) J["min"] = Num.ToToken(Math.Max(0, v));
                else return;
                Raise(); Raise(nameof(RangeText)); doc.Touch();
            }
        }

        public string Max
        {
            get => Num.Text(J["max"]);
            set
            {
                if (string.IsNullOrWhiteSpace(value)) J["max"] = null;
                else if (Num.TryParse(value, out double v)) J["max"] = Num.ToToken(Math.Max(0, v));
                else return;
                Raise(); Raise(nameof(RangeText)); doc.Touch();
            }
        }

        public double MinValue => Num.Get(J["min"], 0);

        public string RangeText
        {
            get
            {
                double min = Num.Get(J["min"], 0);
                var max = J["max"];
                if (max == null || max.Type == JTokenType.Null) return Num.Money(min) + " 치즈 이상";
                double mx = Num.Get(max, 0);
                return mx == min ? Num.Money(min) + " 치즈" : Num.Money(min) + " ~ " + Num.Money(mx) + " 치즈";
            }
        }

        public string Keyword
        {
            get => (string)J["keyword"] ?? "";
            set { if (string.IsNullOrEmpty(value)) J.Remove("keyword"); else J["keyword"] = value; Raise(); doc.Touch(); }
        }

        public bool IsRandom
        {
            get => (string)J["pick"] == "random";
            set
            {
                J["pick"] = value ? "random" : "all";
                Raise(); Raise(nameof(IsAll)); Raise(nameof(Pick)); Raise(nameof(ModeText));
                foreach (var e in Entries) e.RefreshOwnerFlags();
                Recalc();
                doc.Touch();
            }
        }

        public bool IsAll { get => !IsRandom; set => IsRandom = !value; }

        /// <summary>라디오 버튼용: "random" | "all". 선택이 풀릴 때(false)는 아무것도 쓰지 않는다.</summary>
        public string Pick
        {
            get => IsRandom ? "random" : "all";
            set { if (value == "random" || value == "all") { if (value != Pick) IsRandom = value == "random"; } }
        }

        public string Count
        {
            get => Num.Text(J["count"]);
            set
            {
                if (string.IsNullOrWhiteSpace(value)) J.Remove("count");
                else if (Num.TryParse(value, out double v)) J["count"] = (int)Math.Max(1, Math.Round(v));
                else return;
                Raise(); Raise(nameof(ModeText)); Recalc(); doc.Touch();
            }
        }

        public string RuleChance
        {
            get => Num.Text(J["chance"]);
            set
            {
                if (string.IsNullOrWhiteSpace(value)) J.Remove("chance");
                else if (Num.TryParse(value, out double v)) J["chance"] = Num.ToToken(Math.Max(0, Math.Min(100, v)));
                else return;
                Raise(); Recalc(); doc.Touch();
            }
        }

        public string ModeText => IsRandom ? "랜덤 " + Math.Max(1, (int)Num.Get(J["count"], 1)) + "개" : "전부 실행";

        private string summary;
        public string Summary { get => summary; private set { summary = value; Raise(); } }

        public void Recalc()
        {
            int count = Math.Max(1, (int)Num.Get(J["count"], 1));
            Calc(Entries, IsRandom, count);
            foreach (var e in Entries) if (e.IsBundle) Calc(e.Children, ((IEntryOwner)e).IsRandom, 1);

            double rc = Num.Get(J["chance"], 100);
            var parts = new List<string>();
            foreach (var e in Entries) parts.Add(e.Name + " " + e.Percent);
            string head = rc < 100 ? "후원 중 " + Num.Pct(rc) + "만 실행 · " : "";
            if (Entries.Count == 0) Summary = "효과가 없습니다. 아래에서 추가하세요.";
            else if (IsRandom) Summary = head + (count > 1 ? count + "개를 겹치지 않게 뽑음 · 한 번 뽑힐 확률: " : "") + string.Join(" · ", parts);
            else Summary = head + string.Join(" · ", parts);
        }

        /// <summary>각 항목의 확률 표시를 계산한다.</summary>
        public static void Calc(IList<EntryVM> list, bool random, int count)
        {
            if (random)
            {
                double total = list.Sum(e => Math.Max(0, e.WeightValue));
                foreach (var e in list)
                {
                    double p = total > 0 ? Math.Max(0, e.WeightValue) / total : 0;
                    if (count > 1) p = PickProb(list.Select(x => Math.Max(0, x.WeightValue)).ToList(), list.IndexOf(e), count);
                    e.Percent = Num.Pct(p * 100);
                }
            }
            else foreach (var e in list) e.Percent = Num.Pct(e.ChanceValue);
        }

        /// <summary>가중치 비복원 추출로 count 개 뽑을 때 i 가 한 번이라도 뽑힐 확률 (작은 목록은 정확히, 큰 목록은 근사).</summary>
        private static double PickProb(List<double> w, int i, int count)
        {
            int n = w.Count(x => x > 0);
            if (w[i] <= 0) return 0;
            if (count >= n) return 1;
            if (w.Count > 10)
            {
                // 근사: 몬테카를로 대신 단순 근사 (1 - (1-p)^count)
                double p = w[i] / w.Sum();
                return Math.Min(1, 1 - Math.Pow(1 - p, count));
            }
            double Rec(List<double> rest, int k)
            {
                if (k == 0) return 0;
                double total = rest.Sum();
                if (total <= 0) return 0;
                double sum = 0;
                for (int j = 0; j < rest.Count; j++)
                {
                    if (rest[j] <= 0) continue;
                    double pj = rest[j] / total;
                    if (j == 0) { sum += pj; continue; }      // 0 번이 i
                    var next = new List<double>(rest); next.RemoveAt(j);
                    sum += pj * Rec(next, k - 1);
                }
                return sum;
            }
            var order = new List<double> { w[i] };
            for (int j = 0; j < w.Count; j++) if (j != i) order.Add(w[j]);
            return Rec(order, count);
        }

        public void RemoveEntry(EntryVM e)
        {
            e.J.Remove();
            Entries.Remove(e);
            Recalc();
            doc.Touch();
        }

        public void MoveEntry(EntryVM e, int delta) { Move((JArray)J["effects"], Entries, e, delta, doc); Recalc(); }

        public static void Move(JArray arr, ObservableCollection<EntryVM> list, EntryVM e, int delta, Doc doc)
        {
            int i = list.IndexOf(e), j = i + delta;
            if (i < 0 || j < 0 || j >= list.Count) return;
            list.Move(i, j);
            e.J.Remove();
            arr.Insert(j, e.J);
            doc.Touch();
        }
    }

    /// <summary>효과 설정 화면의 효과 하나 (settings.effects[id]).</summary>
    public class EffectSettingVM : Bindable
    {
        private readonly Doc doc;
        public EffectInfo Info { get; }
        public ObservableCollection<ParamVM> Params { get; } = new ObservableCollection<ParamVM>();
        public ICommand ResetCmd { get; }
        public ICommand TestCmd { get; }
        public List<Choice> TargetChoices => Targets.NoInherit;

        public EffectSettingVM(Doc doc, EffectInfo info, Action<string> test)
        {
            this.doc = doc;
            Info = info;
            ResetCmd = new Cmd(Reset);
            TestCmd = new Cmd(() => test(info.Id));
            Build();
        }

        private JObject Over
        {
            get
            {
                if (!(doc.EffectOverrides[Info.Id] is JObject o)) doc.EffectOverrides[Info.Id] = o = new JObject();
                return o;
            }
        }

        private void Build()
        {
            Params.Clear();
            foreach (JObject meta in Info.Params)
            {
                var m = meta;
                Params.Add(new ParamVM(doc, Over, m, () => m["default"], () => Raise(nameof(Changed))));
            }
        }

        public string Label => Info.Label;
        public string Desc => Info.Desc;
        public string KindLabel => Info.KindLabel;
        public bool IsLocal => Info.IsLocal;

        public bool Enabled
        {
            get => Over["enabled"]?.Type != JTokenType.Boolean || (bool)Over["enabled"];
            set { if (value) Over.Remove("enabled"); else Over["enabled"] = false; Raise(); Raise(nameof(Changed)); doc.Touch(); }
        }

        public Choice Target
        {
            get => Targets.NoInherit.FirstOrDefault(c => c.Value == ((string)Over["target"] ?? "all")) ?? Targets.NoInherit[0];
            set
            {
                if (value == null) return;
                if (value.Value == "all") Over.Remove("target"); else Over["target"] = value.Value;
                Raise(); Raise(nameof(Changed)); doc.Touch();
            }
        }

        public bool Changed => Over.Properties().Any();

        private void Reset()
        {
            Over.RemoveAll();
            Build();
            RaiseAll();
            doc.Touch();
        }

        public bool Matches(string filter) =>
            string.IsNullOrWhiteSpace(filter) || Label.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0
            || Info.Id.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 || Desc.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
