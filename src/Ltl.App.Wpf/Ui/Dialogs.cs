// The + (add a build) and Benchmark dialogs, in the window's own look.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace Ltl
{
    public partial class MainUi
    {
        class Dlg { public Window W; public Dictionary<string, FrameworkElement> F = new Dictionary<string, FrameworkElement>(); public T Get<T>(string n) where T : class => (F.TryGetValue(n, out var e) ? e : F[n] = W.FindName(n) as FrameworkElement) as T; }
        Dlg OpenDialog(string title, string bodyRes, string[] names)
        {
            var xaml = Res("Dialog.xaml").Replace("{TITLE}", SecurityElement.Escape(title)).Replace("{BODY}", Res(bodyRes));
            var d = new Dlg { W = (Window)XamlReader.Parse(xaml) }; d.W.Owner = win;
            try { d.W.Icon = win.Icon; } catch { }
            foreach (var n in names.Concat(new[] { "DlgClose", "DlgTitle" })) d.F[n] = d.W.FindName(n) as FrameworkElement;
            ((Button)d.F["DlgClose"]).Click += (s, e) => d.W.Close();
            d.W.KeyDown += (s, e) => { if (e.Key == Key.Escape) d.W.Close(); };
            return d;
        }

        const string AdminNote = "Windows will ask for its permission once when the first test starts: timing the frames needs it. Only the frame timer gets it, and nothing on this PC is changed.";
        static int SegIndex(Panel p) => p.Children.OfType<RadioButton>().ToList().FindIndex(r => r.IsChecked == true);
        static void SegSet(Panel p, int i) { var l = p.Children.OfType<RadioButton>().ToList(); if (i >= 0 && i < l.Count) l[i].IsChecked = true; }
        void AddBuildDialog() => AddBuildDialog(null);
        // pre: a dropped or pasted folder, exe, .zip or link, filled in for the user to check
        void AddBuildDialog(string pre)
        {
            var d = OpenDialog("Add a build", "AddBuild.xaml", new[] { "Browse", "BrowseExe", "Path", "Name", "Compile", "Cancel", "Ok", "Err" });
            var comp = d.Get<CheckBox>("Compile"); comp.IsChecked = Lab.Get("Compile", "0") == "1";
            var path = d.Get<TextBox>("Path"); var name = d.Get<TextBox>("Name"); var err = d.Get<TextBlock>("Err");
            if (!string.IsNullOrEmpty(pre)) { path.Text = pre; name.Text = Data.NameFrom(pre); }
            path.LostFocus += (s, e) => { if (name.Text == "" && path.Text.Trim('"', ' ') != "") name.Text = Data.NameFrom(path.Text.Trim('"', ' ')); };
            d.Get<Button>("Browse").Click += (s, e) =>
            {
                var picked = FolderPick.Ask(d.W, Os.Name == "Linux" ? "Pick the build's folder (its source code, or the folder with its program: victory, xcl, or a PS5 emulator)" : "Pick the build's folder (its source code, or the folder with its exe: victory.exe, xcl.exe, or a PS5 emulator)");
                if (picked != null) { path.Text = picked; if (name.Text == "") name.Text = Data.NameFrom(picked); }
            };
            d.Get<Button>("BrowseExe").Click += (s, e) =>
            {
                var o = Os.Name == "Linux" ? Shell.OpenFile(d.W, "Pick a build's program", "Game program (victory, xcl, kyty, app)", "*") : Shell.OpenFile(d.W, "Pick a build's exe", "Game exe (victory, xcl, kyty, app)", "*.exe");   // (a Linux program has no ending of its own)
                if (o != null) { path.Text = o; if (name.Text == "") name.Text = Data.NameFrom(o); }
            };
            d.Get<Button>("Cancel").Click += (s, e) => d.W.Close();
            d.Get<Button>("Ok").Click += (s, e) =>
            {
                var p = path.Text.Trim('"', ' ');
                if (name.Text == "" && p != "") name.Text = Data.NameFrom(p);
                var n = Data.Clean(name.Text);
                bool isUrl = Regex.IsMatch(p, @"^https?://\S+$") || (File.Exists(p) && BuildFile.Packed(p));   // (a packed file on this PC is unpacked as a downloaded one is)
                bool isExe = !isUrl && File.Exists(p) && Os.Processes.IsProgram(p);
                if (!isExe && Os.Name == "Linux" && File.Exists(p) && p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { err.Text = "That is a Windows program. On Linux the Test Lab runs builds made for Linux: pick the build's Linux download."; return; }
                // (a launcher picked instead of the game, vodka-launcher.exe: its folder is added, and the game found in it)
                if (isExe && !Engine.IsGameExe(p) && Engine.FindExe(System.IO.Path.GetDirectoryName(p)) != null) { p = System.IO.Path.GetDirectoryName(p); isExe = false; }
                bool isDir = !isUrl && Directory.Exists(p);
                if (!(isUrl || isExe || isDir)) { err.Text = $"Paste a link, or pick a folder or the build's {Words.Exe}."; return; }
                if (n == "") { err.Text = "Give it a name."; return; }
                string target = isUrl ? System.IO.Path.Combine(Lab.Builds, n) : null;
                if (isUrl && Lab.QueueFiles(Lab.Queue).Concat(Lab.QueueFiles(Lab.Paused)).Concat(new[] { Lab.R("current-run.txt") }).Any(f => U.Lines(f).Any(l => l.Equals("REPO=" + target, StringComparison.OrdinalIgnoreCase)))) { err.Text = $"A build named {n} is being added already: pick another name."; return; }
                if (isUrl && Directory.Exists(System.IO.Path.Combine(Lab.Builds, n))) { err.Text = $"There is a build named {n} already: pick another name."; return; }
                var lines = new List<string> { $"add-{n}-{DateTime.Now:MMddHHmmss}", $"WHY=Adds the build {n} (gets it, builds it, reads how its launcher starts it)" };
                if (isUrl) lines.AddRange(new[] { "REPO=" + System.IO.Path.Combine(Lab.Builds, n), "FETCH=" + p, "AUTO=1" });
                else if (isDir) lines.AddRange(new[] { "REPO=" + p, "AUTO=1" });
                else lines.AddRange(new[] { "REPO=" + System.IO.Path.GetDirectoryName(p), "PREBUILT=1", "EXE=" + p });
                lines.AddRange(new[] { "LAUNCHER=capture", "PREPARE=1", "ARGS=--console series-x" });
                if (!isExe) lines.Add(comp.IsChecked == true ? "COMPILE=1" : "COMPILE=0");
                Data.Enqueue($"0-add-{DateTime.Now:yyyyMMddHHmmssfff}.txt", lines);
                selectWhenAdded = isExe ? U.BuildName(System.IO.Path.GetDirectoryName(p)) : isDir ? U.BuildName(p) : n;
                // A folder or exe stays where it is, known by its folder's name; the name typed, when it is another, is the
                // name shown for it (the same as right-click > Rename). A link's build is put in a folder of the typed name.
                var typed = name.Text.Trim(); if (!isUrl && typed != "" && !typed.Equals(selectWhenAdded, StringComparison.OrdinalIgnoreCase) && !typed.Equals(Data.NameFrom(p), StringComparison.OrdinalIgnoreCase)) U.SetName(selectWhenAdded, typed);
                d.W.Close(); SafeRefresh(); EnsureRunner(false);
            };
            d.W.ShowDialog();
        }

        static readonly string HowBenchmark = "1. Warm-up: the first start of a build makes its shaders. That can take a while, once per build, and this run is not counted.\n\n"
            + "2. The game loads the benchmark save. The Test Lab presses through the start screens.\n\n"
            + "3. On the deck of Jason's house, the camera turns by itself while " + (Os.Name == "Linux" ? "the Lab's own frame timer" : "Intel's PresentMon") + " times every frame. 44 s is two full turns; Settings sets the length.\n\n"
            + "4. The numbers go on the leaderboard and in Recent tests.\n\n"
            + "Leave the game's window alone while it runs: a click or a key there moves the view, and the run is done again.";
        void BenchmarkDialog() => BenchmarkDialog(false);
        // tutorial: shown whether or not it was seen before (window request open tutorial, for a picture).
        // check: a self-check that gets the window with what it would queue, in place of a person (nothing is shown or queued).
        void BenchmarkDialog(bool tutorial, Action<Dlg, Func<BenchmarkAsk>> check = null)
        {
            var k = E<ComboBox>("BuildBox").SelectedItem as KnownBuild;
            if (k == null) { Msg("Add a build first with Add build.", "Benchmark"); return; }
            var d = OpenDialog("Benchmark a build", "Benchmark.xaml", new[] { "Build", "Name", "ModeX", "ModeS", "Runs", "Warm", "Settings", "How", "Cancel", "Ok", "Err", "Preset", "SavePreset", "RecordWpr", "ExportWprCsv", "TestDeck", "TestFlight", "Route" });
            var name = d.Get<TextBox>("Name"); var err = d.Get<TextBlock>("Err");
            // which build: every build on this PC by its clean name, one line each; the current pick chosen
            var pickBox = d.Get<ComboBox>("Build"); pickBox.Style = (Style)win.FindResource("Drop"); pickBox.HorizontalAlignment = HorizontalAlignment.Stretch;
            var builds = (E<ComboBox>("BuildBox").ItemsSource as IEnumerable<KnownBuild>)?.ToList() ?? new List<KnownBuild> { k };
            foreach (var b in builds) { var p = U.Pretty(b.Name); pickBox.Items.Add(new ComboBoxItem { Tag = b, ToolTip = b.Name, Content = p[1] == "" ? p[0] : p[0] + "   " + p[1] }); }
            pickBox.SelectedIndex = Math.Max(0, builds.IndexOf(k));
            string tree = null, wanted = null, made = null;   // (wanted: the name the Lab makes; made: the free one it filled in for it)
            Action freeName = () => name.Text = made = Data.FreeName(wanted);
            Action setBuild = () =>
            {
                k = (pickBox.SelectedItem as ComboBoxItem)?.Tag as KnownBuild ?? k; tree = Data.TreeOf(k.Dir);
                bool typed = made != null && name.Text != made && name.Text.Trim() != "";   // (a name of the person's own stays)
                wanted = $"{k.Name}-{DateTime.Now:MMdd-HHmm}"; if (!typed) freeName();
            };
            setBuild(); pickBox.SelectionChanged += (s, e) => { setBuild(); if (!ReferenceEquals(E<ComboBox>("BuildBox").SelectedItem, k)) E<ComboBox>("BuildBox").SelectedItem = k; };
            bool s0 = E<RadioButton>("PlayS").IsChecked == true; d.Get<RadioButton>("ModeS").IsChecked = s0; d.Get<RadioButton>("ModeX").IsChecked = !s0;
            SegSet(d.Get<Panel>("Runs"), Lab.GetInt("DefaultRuns", 1, 1, 5) - 1); d.Get<CheckBox>("Warm").IsChecked = Lab.Get("WarmUp", "1") != "0";

            var presetBox = d.Get<ComboBox>("Preset");
            presetBox.Style = (Style)win.FindResource("Drop");
            presetBox.ItemsSource = new[] { "Current settings" }.Concat(BenchmarkPreset.Names()).ToArray();
            presetBox.SelectedIndex = 0;
            var editor = d.Get<TextBox>("Settings");
            var recordWpr = d.Get<CheckBox>("RecordWpr");
            var exportWprCsv = d.Get<CheckBox>("ExportWprCsv");
            string wprProfiles = RunTools.WprProfiles;
            if (Os.Name == "Linux") { recordWpr.Content = "Record the whole run"; exportWprCsv.Content = "Also as text (.csv)"; exportWprCsv.ToolTip = "Every event as a line of text: about 1 GB a minute."; d.Get<TextBlock>("SettingsHint").Text = "Use one setting per line. Common options include TIMED=30, INPUT_SCRIPT=path, WPR=1 and AFTER=1 (recordings). A saved preset keeps its timing and capture choices."; }
            void SyncWprOptions()
            {
                var lines = editor.Text.Split('\n');
                var wpr = U.Key(lines, "WPR");
                if (!string.IsNullOrWhiteSpace(wpr) && wpr != "0") wprProfiles = wpr;
                recordWpr.IsChecked = wpr == null ? RunTools.On("wpr") : wpr != "" && wpr != "0";
                exportWprCsv.IsEnabled = recordWpr.IsChecked == true;
                exportWprCsv.IsChecked = exportWprCsv.IsEnabled && U.Key(lines, "WPR_CSV") == "1";
            }
            void SetWprOption(string key, string value)
            {
                var lines = editor.Text.Replace("\r\n", "\n").Split('\n').ToList();
                int i = lines.FindIndex(line => QueueCheck.Key(line.Trim()) == key);
                if (value == null) { if (i >= 0) lines.RemoveAt(i); }
                else if (i >= 0) lines[i] = key + "=" + value;
                else
                {
                    if (lines.Count == 1 && lines[0] == "") lines.Clear();
                    lines.Add(key + "=" + value);
                }
                editor.Text = string.Join("\r\n", lines);
            }
            // The test: the deck spin (the leaderboard's own) or a camera flight, a route over the city (ROUTE= in the
            // settings; the two never share a leaderboard). Picking one writes the line; a typed or preset line picks it.
            var testDeck = d.Get<RadioButton>("TestDeck"); var testFlight = d.Get<RadioButton>("TestFlight"); var routeBox = d.Get<ComboBox>("Route");
            routeBox.Style = (Style)win.FindResource("Drop"); routeBox.MinWidth = 220;
            var routes = RouteBench.Routes();
            foreach (var rt in routes) routeBox.Items.Add(new ComboBoxItem { Tag = rt, Content = RouteBench.Shown(rt), ToolTip = rt });
            bool syncingTest = false;
            void SyncTest()
            {
                syncingTest = true;
                var route = (U.Key(editor.Text.Split('\n'), "ROUTE") ?? "").Trim();
                testFlight.IsChecked = route != ""; testDeck.IsChecked = route == "";
                if (route != "")
                {
                    var name = Path.GetFileNameWithoutExtension(route);
                    var item = routeBox.Items.OfType<ComboBoxItem>().FirstOrDefault(it => string.Equals((string)it.Tag, name, StringComparison.OrdinalIgnoreCase));
                    if (item == null) { item = new ComboBoxItem { Tag = name, Content = RouteBench.Shown(name), ToolTip = route }; routeBox.Items.Add(item); }
                    routeBox.SelectedItem = item;
                }
                routeBox.Visibility = route != "" ? Visibility.Visible : Visibility.Collapsed;
                syncingTest = false;
            }
            void PickTest()
            {
                if (syncingTest) return;
                if (testFlight.IsChecked == true)
                {
                    if (routeBox.SelectedIndex < 0 && routeBox.Items.Count > 0)
                        routeBox.SelectedItem = routeBox.Items.OfType<ComboBoxItem>().FirstOrDefault(it => (string)it.Tag == Lab.Get("LastRoute", "virage-downtown-60s")) ?? routeBox.Items[0];
                    var rt = (routeBox.SelectedItem as ComboBoxItem)?.Tag as string;
                    if (rt == null) { err.Text = "No camera flight route is on this PC (" + Words.Folder("Data\\App\\RouteBench") + " has none)."; testDeck.IsChecked = true; return; }
                    SetWprOption("ROUTE", rt);
                }
                else SetWprOption("ROUTE", null);
            }
            testDeck.Checked += (s, e) => PickTest(); testFlight.Checked += (s, e) => PickTest();
            routeBox.SelectionChanged += (s, e) => { if (!syncingTest && testFlight.IsChecked == true) PickTest(); };
            editor.TextChanged += (s, e) => SyncWprOptions();
            editor.TextChanged += (s, e) => SyncTest();
            recordWpr.Click += (s, e) =>
            {
                bool enabled = recordWpr.IsChecked == true;
                SetWprOption("WPR", enabled ? wprProfiles : "0");
                if (!enabled && U.Key(editor.Text.Split('\n'), "WPR_CSV") == "1") SetWprOption("WPR_CSV", "0");
            };
            exportWprCsv.Click += (s, e) => SetWprOption("WPR_CSV", exportWprCsv.IsChecked == true ? "1" : "0");
            // Community test: its lines (Community.CommunityLines: no cap, no card timer, COMMUNITY=1) in the settings; unticked, they come out again.
            var community = d.Get<CheckBox>("CommunityRun");
            List<string> NoCap() { var env = Engine.OfExe(k.Exe)?.Env ?? "VICTORY_"; return Community.CommunityLines(env, w => ExeWords.Has(k.Exe, w)); }
            List<string> communityLines = null;   // (the ones the box was last ticked for, by the build picked then)
            // (ticked is what the run is: COMMUNITY=1 alone makes it a Community test, also from a preset saved for a build with other setting names)
            bool IsCommunity() => U.Key(editor.Text.Split('\n'), "COMMUNITY") == "1";
            void SyncCommunity() { var lines = editor.Text.Split('\n').Select(x => x.Trim()).ToList(); var its = NoCap(); if (its.All(lines.Contains)) communityLines = its; community.IsChecked = IsCommunity(); }
            // (on is read once, before the first line is written: each line written changes the text, and SyncCommunity sets the box by what is there so far)
            community.Click += (s, e) => { bool on = community.IsChecked == true; foreach (var l in NoCap()) { var kv = l.Split(new[] { '=' }, 2); SetWprOption(kv[0], on ? kv[1] : null); } };
            editor.TextChanged += (s, e) => SyncCommunity();
            // (another build names its settings another way, LARP_ for VICTORY_: the tick's lines are written anew for it)
            pickBox.SelectionChanged += (s, e) =>
            {
                if (!IsCommunity()) { SyncCommunity(); return; }
                foreach (var l in communityLines ?? new List<string>()) SetWprOption(l.Split('=')[0], null);
                foreach (var l in NoCap()) { var kv = l.Split(new[] { '=' }, 2); SetWprOption(kv[0], kv[1]); }
            };
            SyncWprOptions(); SyncTest(); SyncCommunity();   // (that one asks what the build's program knows, so the answer is there when the box is ticked)
            if (IsFlightBoard(BoardSet) && routeBox.Items.Count > 0) testFlight.IsChecked = true;   // (opened from the camera flight leaderboard)
            BenchmarkPreset chosen = null;
            string Mode() => d.Get<RadioButton>("ModeS").IsChecked == true ? "series-s" : "series-x";
            presetBox.SelectionChanged += (s, e) =>
            {
                chosen = null;
                if (presetBox.SelectedIndex <= 0)
                {
                    if (presetBox.SelectedIndex == 0) editor.Clear();
                    return;
                }
                try
                {
                    chosen = BenchmarkPreset.Load((string)presetBox.SelectedItem);
                    editor.Text = string.Join("\r\n", chosen.Settings);
                    d.Get<RadioButton>(chosen.Mode == "series-s" ? "ModeS" : "ModeX").IsChecked = true;
                    err.Text = "";
                }
                catch (Exception ex) { err.Text = ex.Message; presetBox.SelectedIndex = 0; }
            };
            d.Get<Button>("SavePreset").Click += (s, e) =>
            {
                var presetName = Ask("Name for these benchmark settings.", "Save benchmark preset", chosen?.Name ?? "", "Save", d.W)?.Trim();
                if (string.IsNullOrWhiteSpace(presetName)) return;
                if (BenchmarkPreset.Names().Contains(presetName, StringComparer.OrdinalIgnoreCase) &&
                    !Box("Replace the saved settings for " + presetName + "?", "Replace preset", "Replace", owner: d.W)) return;
                try
                {
                    var saved = BenchmarkPreset.Save(presetName, Mode(), BenchmarkPreset.Parse(editor.Text), tree);
                    presetBox.ItemsSource = new[] { "Current settings" }.Concat(BenchmarkPreset.Names()).ToArray();
                    presetBox.SelectedItem = saved.Name;
                }
                catch (Exception ex) { err.Text = ex.Message; }
            };

            // What is asked for now, as "Queue it" reads the window; Problem: why it cannot be queued.
            BenchmarkAsk Asked()
            {
                var a = new BenchmarkAsk { Name = Data.Clean(name.Text), Build = k.Name, Tree = tree, Mode = Mode(), Runs = SegIndex(d.Get<Panel>("Runs")) + 1, Warm = d.Get<CheckBox>("Warm").IsChecked == true };
                try { a.Settings = BenchmarkPreset.WithDefaults(BenchmarkPreset.Parse(editor.Text), false); }
                catch (InvalidDataException ex) { a.Problem = ex.Message; return a; }
                if (chosen != null && chosen.Mode == a.Mode && a.Settings.SequenceEqual(chosen.Settings)) a.Settings.Add("BENCHMARK_PRESET=" + chosen.Name);
                var problems = BenchmarkFiles(a).SelectMany(f => QueueCheck.Problems(f)).Distinct().ToList();   // (every file as it is queued, its first lines too)
                if (problems.Count > 0) a.Problem = string.Join("\n", problems);
                return a;
            }

            // Said up front: Windows asks once when the first test starts.
            if (!Os.Helper.Running())   // (never on Linux: timing asks for nothing there)
                 { err.Foreground = Brush("#A39AB3"); err.Text = AdminNote; }
            d.Get<Button>("Cancel").Click += (s, e) => d.W.Close();
            d.Get<Button>("How").Click += (s, e) => { if (Box(HowBenchmark, "How a benchmark runs", "Show tutorial", owner: d.W, no: "Close")) Tutorial(d); };
            d.Get<Button>("Ok").Click += (s, e) =>
            {
                err.Foreground = Brush("#FF8A8A");
                if (name.Text == made) freeName();   // (the Lab's own name, used since this window opened: another one, not a refusal)
                var n = Data.Clean(name.Text);
                if (n == "") { err.Text = "Give it a name."; return; }
                if (Data.NameUsed(n)) { err.Text = $"The name {n} was used before: pick another (runs are kept by name)."; return; }
                var ask = Asked(); if (ask.Problem != null) { err.Text = ask.Problem; return; }
                var preflight = Runner.CheckBenchmark(BenchmarkFiles(ask).Last());
                if (!preflight.Ready) { err.Text = preflight.Message; return; }
                if (preflight.Warnings.Count > 0 && !Box(preflight.Message, "Benchmark preflight", "Queue test", owner: d.W)) return;
                var flown = (U.Key(ask.Settings, "ROUTE") ?? "").Trim();
                BusyThen(() => { if (!d.W.IsVisible) return; QueueBenchmark(ask); if (d.W.Content is not DockPanel) Lab.Set("BenchmarkExplained", "1");   /* (queued from the tutorial's last step, without its "Got it") */ d.W.Close(); if (flown != "") Lab.Set("LastRoute", Path.GetFileNameWithoutExtension(flown)); ShowBoardFor(flown); SafeRefresh(); EnsureRunner(false); });
            };
            if (check != null) { try { check(d, Asked); } finally { d.W.Close(); } return; }
            // The tutorial: once, for a person with no finished test yet; the ? button shows it again.
            if (tutorial || (Lab.Get("BenchmarkExplained", "0") != "1" && !Data.AnyFinished()))
            {
                bool begun = false;   // (WPF says ContentRendered again when a window's content is replaced, which the tutorial does)
                d.W.ContentRendered += (s, e) => { if (begun) return; begun = true; Tutorial(d); };
            }
            d.W.ShowDialog();
        }

        sealed class BenchmarkAsk { public string Name, Build, Tree, Mode, Problem; public int Runs; public bool Warm; public List<string> Settings; }
        // The queue files of a benchmark: the warm-up when it is asked for, then each run.
        static List<List<string>> BenchmarkFiles(BenchmarkAsk a)
        {
            var runs = new List<string>(); if (a.Warm) runs.Add("warm"); for (int r = 1; r <= a.Runs; r++) runs.Add("r" + r);
            return runs.Select(r => new List<string> { $"{a.Name}-{r}", $"WHY=Benchmark of {a.Build} ({(r == "warm" ? "warm-up" : $"run {r.Substring(1)} of {a.Runs}")})", "REPO=" + a.Tree, "AUTO=1", "LAUNCHER=1", "ARGS=--console " + a.Mode, "MAXSECONDS=" + (r == "warm" ? 420 : 300) }.Concat(a.Settings).ToList()).ToList();
        }
        static void QueueBenchmark(BenchmarkAsk a)
        {
            var stamp = DateTime.Now.ToString("yyyyMMddHHmmssfff"); int i = 0;
            foreach (var lines in BenchmarkFiles(a)) Data.Enqueue($"t{stamp}-{++i:D2}.txt", lines);
        }
    }
}
