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
            var d = new Dlg { W = (Window)XamlReader.Parse(xaml) }; if (win.IsVisible) d.W.Owner = win; else d.W.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            try { d.W.Icon = win.Icon; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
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
        // check: a self-check that gets the window in place of a person (it is not shown)
        void AddBuildDialog(string pre, Action<Dlg> check = null)
        {
            var d = OpenDialog("Add a build", "AddBuild.xaml", new[] { "Browse", "BrowseFile", "Path", "Name", "Compile", "Cancel", "Ok", "Err", "Says", "Kept", "KeptRow" });
            var comp = d.Get<CheckBox>("Compile"); comp.IsChecked = Lab.Get("Compile", "0") == "1";
            var path = d.Get<TextBox>("Path"); var name = d.Get<TextBox>("Name"); var err = d.Get<TextBlock>("Err");
            string made = "";   // (the name the Lab filled in: it goes with what is picked, until the person types one)
            void NameIt(string from) { if (from != "" && (name.Text == "" || name.Text == made)) name.Text = made = Data.NameFrom(from); }
            var says = d.Get<TextBlock>("Says"); var here = (E<ComboBox>("BuildBox").ItemsSource as IEnumerable<KnownBuild>)?.ToList() ?? new List<KnownBuild>();
            void Say() { says.Text = (AddBuildSays.Of(path.Text, here) + " " + AddBuildSays.NoVersion(path.Text, name.Text)).Trim(); says.Visibility = says.Text == "" ? Visibility.Collapsed : Visibility.Visible; }
            path.TextChanged += (s, e) => Say(); name.TextChanged += (s, e) => Say();
            if (!string.IsNullOrEmpty(pre)) { path.Text = pre; NameIt(pre); }
            var keptBox = d.Get<ComboBox>("Kept"); keptBox.Style = (Style)win.FindResource("Drop"); var kept = KeptDownloads.All(); if (kept.Count > 0) d.Get<FrameworkElement>("KeptRow").Visibility = Visibility.Visible;
            keptBox.Items.Add(new ComboBoxItem { Content = "Pick a kept download" }); keptBox.SelectedIndex = 0;
            foreach (var k in kept) keptBox.Items.Add(new ComboBoxItem { Tag = k, Content = k.Shown, ToolTip = k.Link });
            // (a build of that name that is still here is left alone: the one put back gets a name of its own)
            keptBox.SelectionChanged += (s, e) => { if ((keptBox.SelectedItem as ComboBoxItem)?.Tag is KeptDownload k) { path.Text = k.File; name.Text = made = Data.FreeName(k.Build, n => Directory.Exists(System.IO.Path.Combine(Lab.Builds, n))); comp.IsChecked = k.Compile; } };
            path.LostFocus += (s, e) => { NameIt(path.Text.Trim('"', ' ')); };
            d.Get<Button>("Browse").Click += (s, e) =>
            {
                var picked = FolderPick.Ask(d.W, Os.Name == "Linux" ? "Pick the build's folder (its source code, or the folder with the game's program)" : "Pick the build's folder (its source code, or the folder with the game's .exe)");
                if (picked != null) { path.Text = picked; NameIt(picked); }
            };
            d.Get<Button>("BrowseFile").Click += (s, e) =>
            {
                var o = Os.Name == "Linux" ? Shell.OpenFile(d.W, "Pick the file you downloaded, or a build's program", "A build", "*") : Shell.OpenFile(d.W, "Pick the .zip you downloaded, or a build's .exe", "A build (.zip or .exe)", "*.zip;*.exe");   // (a Linux program has no ending of its own)
                if (o != null) { path.Text = o; NameIt(o); }
            };
            d.Get<Button>("Cancel").Click += (s, e) => d.W.Close();
            d.Get<Button>("Ok").Click += (s, e) =>
            {
                var p = path.Text.Trim('"', ' ');
                NameIt(p);
                var n = Data.Clean(name.Text);
                bool isUrl = Regex.IsMatch(p, @"^https?://\S+$") || KeptDownloads.Of(p) != null || (File.Exists(p) && BuildFile.Packed(p));   // (a packed file on this PC is unpacked as a downloaded one is)
                bool isExe = !isUrl && File.Exists(p) && Os.Processes.IsProgram(p);
                if (!isExe && Os.Name == "Linux" && File.Exists(p) && p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { err.Text = "That is a Windows program. On Linux the Test Lab runs builds made for Linux: pick the build's Linux download."; return; }
                // (a launcher picked instead of the game, vodka-launcher.exe: its folder is added, and the game found in it)
                bool picked = isExe;
                if (isExe && !Engine.IsGameExe(p) && Engine.FindExe(System.IO.Path.GetDirectoryName(p)) != null) { p = System.IO.Path.GetDirectoryName(p); isExe = false; }
                bool isDir = !isUrl && Directory.Exists(p);
                if (!(isUrl || isExe || isDir)) { err.Text = $"Paste a link, or pick the downloaded file, a folder or the build's {Words.Exe}."; return; }
                if (!isUrl && OwnFolder.Refuse(isDir ? p : System.IO.Path.GetDirectoryName(p), picked) is string loose) { err.Text = loose; return; }
                if (n == "") { err.Text = "Give it a name."; return; }
                string target = isUrl ? System.IO.Path.Combine(Lab.Builds, n) : null;
                if (isUrl && Data.BeingAdded(target)) { err.Text = $"A build named {n} is being added already: pick another name."; return; }
                if (isUrl && Data.BuildThere(n)) { err.Text = $"There is a build named {n} already: pick another name."; return; }
                var lines = new List<string> { $"add-{n}-{DateTime.Now:MMddHHmmss}", $"WHY=Adds the build {n} (gets it, builds it, reads how its launcher starts it)" };
                if (isUrl) lines.AddRange(new[] { "REPO=" + System.IO.Path.Combine(Lab.Builds, n), "FETCH=" + p, "AUTO=1" });
                else if (isDir) lines.AddRange(new[] { "REPO=" + p, "AUTO=1" });
                else lines.AddRange(new[] { "REPO=" + System.IO.Path.GetDirectoryName(p), "PREBUILT=1", "EXE=" + p });
                lines.AddRange(new[] { "LAUNCHER=capture", "PREPARE=1", "ARGS=--console series-x" });
                if (!isExe) lines.Add(comp.IsChecked == true ? "COMPILE=1" : "COMPILE=0");
                // A folder or exe stays where it is, known by its folder's name; the name typed, when it is another, is the
                // name shown for it (the same as right-click > Rename), given once the build is found (Runner.ShownFor).
                // A link's build is put in a folder of the typed name.
                if (!isUrl) lines.Add("SHOWN=" + name.Text.Trim());
                Data.Enqueue($"0-add-{DateTime.Now:yyyyMMddHHmmssfff}.txt", lines); adding[lines[0]] = name.Text.Trim();
                selectWhenAdded = isExe ? BuildNames.For(System.IO.Path.GetDirectoryName(p)) : isDir ? BuildNames.For(p) : n; selectInside = isDir ? p : null;
                d.W.Close(); SafeRefresh(); EnsureRunner(false);
            };
            if (check != null) { check(d); d.W.Close(); return; }
            d.W.ShowDialog();
        }

        static readonly string HowBenchmark = "1. Warm-up: the first start of a build makes its shaders. That can take a while, once per build, and this run is not counted.\n\n"
            + "2. The game loads the benchmark save. The Test Lab presses through the start screens.\n\n"
            + "3. The camera visits five places after each other: the city by day, a street at night, the deck of Jason's house, a road and the coast. " + (Os.Name == "Linux" ? "The Lab's own frame timer" : "Intel's PresentMon") + " times every frame.\n\n"
            + "4. The result is the average of the five places, each counting the same. It goes on the leaderboard, with each place below it.\n\n"
            + "Leave the mouse, keyboard and controller alone while the game is open. One key or click by accident is fine. If you go on using the game, the run doesn't count.";
        void BenchmarkDialog() => BenchmarkDialog(false);
        // options: opened with everything unfolded, whatever was chosen last.
        // tutorial: shown whether or not it was seen before (window request open tutorial, for a picture).
        // check: a self-check that gets the window with what it would queue, in place of a person (nothing is shown or queued).
        void BenchmarkDialog(bool tutorial, Action<Dlg, Func<BenchmarkAsk>> check = null, bool options = false)
        {
            var k = E<ComboBox>("BuildBox").SelectedItem as KnownBuild;
            if (k == null && StillReading("Benchmark")) return;
            if (k == null) { Msg("Add a build first with Add build.", "Benchmark"); return; }
            var d = OpenDialog("Benchmark a build", "Benchmark.xaml", new[] { "Build", "Name", "ModeX", "ModeS", "Runs", "Warm", "Settings", "How", "Cancel", "Ok", "Err", "Preset", "SavePreset", "RecordWpr", "ExportWprCsv", "TestTime", "MoreOptions", "Options", "OptionsScroll", "CommunityRun", "CommunityNote", "FilmIt" });
            d.Get<ScrollViewer>("OptionsScroll").MaxHeight = Math.Max(160, SystemParameters.WorkArea.Height - 465);   // (a small screen: the buttons below stay in reach)
            // The build, the test and the number of runs; the rest unfolds, and stays so for the next time.
            // (no scroll bar while there is nothing to scroll: on Linux it came and went without end)
            void Unfold(bool on) { d.Get<FrameworkElement>("Options").Visibility = on ? Visibility.Visible : Visibility.Collapsed; d.Get<ScrollViewer>("OptionsScroll").VerticalScrollBarVisibility = on ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled; d.Get<Button>("MoreOptions").Content = on ? "Fewer options" : "More options"; }
            Unfold(options || Lab.Get("TestOptions", "0") == "1");
            d.Get<Button>("MoreOptions").Click += (s, e) => { bool on = d.Get<FrameworkElement>("Options").Visibility != Visibility.Visible; Unfold(on); Lab.Set("TestOptions", on ? "1" : "0"); };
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

            var film = d.Get<CheckBox>("FilmIt"); film.Visibility = Os.Name == "Windows" ? Visibility.Visible : Visibility.Collapsed; film.IsChecked = Os.Name == "Windows" && Lab.Get("FilmBenchmarks", "0") == "1";

            var presetBox = d.Get<ComboBox>("Preset");
            presetBox.Style = (Style)win.FindResource("Drop");
            presetBox.ItemsSource = new[] { "Current settings" }.Concat(BenchmarkPreset.Names()).ToArray();
            presetBox.SelectedIndex = 0;
            var editor = d.Get<TextBox>("Settings");
            var recordWpr = d.Get<CheckBox>("RecordWpr");
            var exportWprCsv = d.Get<CheckBox>("ExportWprCsv");
            string wprProfiles = RunTools.WprProfiles;
            if (Os.Name == "Linux") { recordWpr.Content = "Record the whole run"; exportWprCsv.Content = "Also as text (.csv)"; exportWprCsv.ToolTip = "Every event as a line of text: about 1 GB a minute."; d.Get<TextBlock>("SettingsHint").Text = "Use one setting per line. Common options include TIMED=44, INPUT_SCRIPT=path, WPR=1 and AFTER=1 (recordings). A saved preset keeps its timing and capture choices."; }
            void SyncWprOptions()
            {
                var lines = editor.Text.Split('\n');
                var wpr = U.Key(lines, "WPR")?.Trim();   // (as the runner reads it)
                if (!string.IsNullOrWhiteSpace(wpr) && wpr != "0") wprProfiles = wpr;
                recordWpr.IsChecked = wpr == null ? RunTools.On("wpr") : wpr != "" && wpr != "0";
                exportWprCsv.IsEnabled = recordWpr.IsChecked == true;
                exportWprCsv.IsChecked = exportWprCsv.IsEnabled && U.Key(lines, "WPR_CSV")?.Trim() == "1";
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
            // The test is the Benchmark (ROUTE=benchmark in the settings). A single one of its parts is for our own tries only: a ROUTE line typed,
            // or in a preset, or none (the deck spin). A build that can't run the Benchmark gets the deck spin, and is told so.
            bool byRoute = false;   // (the Lab put the line there, or left it out for this build: another build gets its own)
            void Usual()
            {
                var asked = U.Key(editor.Text.Split('\n'), "ROUTE"); if (asked != null && !(byRoute && LockedTest.IsBenchmark(asked))) { byRoute = false; return; }
                byRoute = true; SetWprOption("ROUTE", LockedTest.CanBenchmark(k.Exe) ? LockedTest.Benchmark : null);
            }
            void SayTest()
            {
                var lines = editor.Text.Split('\n').Select(x => x.Trim()).ToList(); var route = (U.Key(lines, "ROUTE") ?? "").Trim();
                var what = LockedTest.IsBenchmark(route) ? "Five places: " + LockedTest.PlacesShown : route != "" ? "Only " + RouteBench.Shown(route) : LockedTest.CanBenchmark(k.Exe) ? "Only the deck" : "The Lab's camera could not start in this build twice, so only the deck is timed. To try the whole Benchmark again, add the line LOCKED=1 under More options";
                d.Get<TextBlock>("TestTime").Text = what + $". About {Math.Round(SpinLength.MinutesOf(BenchmarkPreset.WithDefaults(lines, false)))} minutes a run." + (lines.Select(l => Regex.Match(l, @"RESOLUTION\s*=\s*(\d{3,5})\s*[xX×]\s*(\d{3,5})$")).FirstOrDefault(m => m.Success) is { } at ? $" At {at.Groups[1].Value} × {at.Groups[2].Value}." : "");
            }
            pickBox.SelectionChanged += (s, e) => { if (presetBox.SelectedIndex <= 0) Usual(); SayTest(); };
            editor.TextChanged += (s, e) => SyncWprOptions();
            editor.TextChanged += (s, e) => SayTest();
            recordWpr.Click += (s, e) =>
            {
                bool enabled = recordWpr.IsChecked == true;
                SetWprOption("WPR", enabled ? wprProfiles : "0");
                if (!enabled && U.Key(editor.Text.Split('\n'), "WPR_CSV") == "1") SetWprOption("WPR_CSV", "0");
            };
            exportWprCsv.Click += (s, e) => SetWprOption("WPR_CSV", exportWprCsv.IsChecked == true ? "1" : "0");
            // Community test: its lines (Community.CommunityLines: no cap, no card timer, COMMUNITY=1) in the settings; unticked, they come out again.
            var community = d.Get<CheckBox>("CommunityRun"); community.IsEnabled = !Report.Preview;
            List<string> NoCap() { var env = Engine.OfExe(k.Exe)?.Env ?? "VICTORY_"; return Community.CommunityLines(env, w => ExeWords.Has(k.Exe, w)); }
            List<string> communityLines = null;   // (the ones the box was last ticked for, by the build picked then)
            // (ticked is what the run is: COMMUNITY=1 alone makes it a Community test, also from a preset saved for a build with other setting names)
            bool IsCommunity() => U.Key(editor.Text.Split('\n'), "COMMUNITY") == "1";
            void SyncCommunity() { var lines = editor.Text.Split('\n').Select(x => x.Trim()).ToList(); var its = NoCap(); if (its.All(lines.Contains)) communityLines = its; community.IsChecked = IsCommunity(); SayCommunity(); }
            // Why this test can't go on the board, whatever comes out of it; null: it can.
            string NotOnBoard() { var lines = editor.Text.Split('\n').Select(x => x.Trim()).ToList(); var route = U.Key(lines, "ROUTE"); return Community.NotOnBoard(d.Get<RadioButton>("ModeS").IsChecked == true, route, string.IsNullOrWhiteSpace(route) ? Report.TimedSeconds(U.Key(lines, "TIMED")) : (double?)null, Community.VersionIn(k.Name)); }
            void SayCommunity() => d.Get<TextBlock>("CommunityNote").Text =
                Report.Preview ? "This is a preview: its results stay on this PC." :
                NotOnBoard() is string never ? "Can't go on the results website: " + never + "."
                : !IsCommunity() ? Stepwise ? "Stays on this PC." : "Stays on this PC. Analysis also shows where the graphics card's time goes and what caused each stutter."
                : (Community.On ? "Goes on the results website when it ends." : Community.Answered ? "Can go on the results website, but sharing is off in Settings." : "Can go on the results website. You are asked before anything is sent.") + (Stepwise ? "" : " The Lab's card timer stays out, so Analysis doesn't show where the graphics card's time goes or what caused each stutter.");
            // (on is read once, before the first line is written: each line written changes the text, and SyncCommunity sets the box by what is there so far)
            void PutCommunity(bool on) { var its = NoCap(); if (on) communityLines = its; foreach (var l in its) { var kv = l.Split(new[] { '=' }, 2); SetWprOption(kv[0], on ? kv[1] : null); } }
            // Ticked by the Lab itself where the board takes the test, until the person ticks, takes its line out or picks a preset. What they
            // chose last with the box is kept (CommunityTest); a person who said no to sharing gets the fuller Analysis instead.
            bool usual = Lab.Get("CommunityTest", Report.Preview || Community.Answered && !Community.On ? "0" : "1") != "0", byLab = usual, putByLab = false, chosenByHand = false;
            void TickByLab()
            {
                if (!byLab) return; if (putByLab && !IsCommunity()) { byLab = false; return; }
                bool want = NotOnBoard() == null; if (want != IsCommunity()) PutCommunity(want); putByLab = want; SayCommunity();
            }
            // (what the program knows is read behind the scenes: the lines are written again when it is another answer than the first)
            void ReadWords()
            {
                var asked = k; if (check != null) return;
                Reads.Ask("the build's frame settings", () => Community.CommunityLines(Engine.OfExe(asked.Exe)?.Env ?? "VICTORY_", w => ExeWords.Has(asked.Exe, w, true)), its => { if (k == asked && putByLab && IsCommunity() && !its.All(editor.Text.Split('\n').Select(x => x.Trim()).Contains)) NewLines(); }, e => Diagnostics.Log("the build's frame settings", e));
            }
            void NewLines()
            {
                foreach (var l in communityLines ?? new List<string>()) SetWprOption(l.Split('=')[0], null);
                PutCommunity(true);
            }
            community.Click += (s, e) => { byLab = false; chosenByHand = true; PutCommunity(community.IsChecked == true); };
            editor.TextChanged += (s, e) => SyncCommunity();
            // (another build names its settings another way, LARP_ for VICTORY_: the tick's lines are written anew for it)
            pickBox.SelectionChanged += (s, e) =>
            {
                if (IsCommunity()) NewLines(); else SyncCommunity();
                TickByLab(); ReadWords();
            };
            foreach (var n in new[] { "ModeS", "ModeX" }) d.Get<RadioButton>(n).Checked += (s, e) => { TickByLab(); SayCommunity(); };
            // The settings picked for every build (AllSettings.cs), in this one's names: lines like any other, to change or take out.
            var same = new List<string>();
            void PutSame()
            {
                var now = editor.Text.Split('\n').Select(x => x.Trim()).ToList();
                foreach (var l in same) if (now.Contains(l)) SetWprOption(l.Split('=')[0], null);
                same = SameForTests(k); foreach (var l in same) { var kv = l.Split(new[] { '=' }, 2); if (U.Key(editor.Text.Split('\n'), kv[0]) == null) SetWprOption(kv[0], kv[1]); }
            }
            Usual(); PutSame(); pickBox.SelectionChanged += (s, e) => { if (presetBox.SelectedIndex <= 0) PutSame(); };
            SyncWprOptions(); SayTest(); SyncCommunity();   // (that one asks what the build's program knows, so the answer is there when the box is ticked)
            TickByLab(); ReadWords();
            BenchmarkPreset chosen = null;
            string Mode() => d.Get<RadioButton>("ModeS").IsChecked == true ? "series-s" : "series-x";
            presetBox.SelectionChanged += (s, e) =>
            {
                chosen = null;
                if (presetBox.SelectedIndex <= 0)
                {
                    if (presetBox.SelectedIndex == 0) { byLab = usual && !chosenByHand; putByLab = false; byRoute = true; editor.Clear(); Usual(); PutSame(); TickByLab(); }
                    return;
                }
                try
                {
                    chosen = BenchmarkPreset.Load((string)presetBox.SelectedItem);
                    byLab = byRoute = false;   // (a preset is as it was saved)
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
                var a = new BenchmarkAsk { Name = Data.Clean(name.Text), Build = k.Name, Tree = tree, Mode = Mode(), Runs = SegIndex(d.Get<Panel>("Runs")) + 1, Warm = d.Get<CheckBox>("Warm").IsChecked == true, Film = film.IsChecked == true };
                try { var typed = BenchmarkPreset.Parse(editor.Text); a.OwnLength = U.Key(typed, "TIMED") != null; a.Settings = BenchmarkPreset.WithDefaults(typed, false); }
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
            d.Get<Button>("How").Click += (s, e) => { if (Box(HowBenchmark, "How a benchmark runs", "Show tutorial", owner: d.W, no: "Close")) { Unfold(true); Tutorial(d); } };
            d.Get<Button>("Ok").Click += (s, e) =>
            {
                err.Foreground = Brush("#FF8A8A");
                if (name.Text == made) freeName();   // (the Lab's own name, used since this window opened: another one, not a refusal)
                var n = Data.Clean(name.Text);
                if (n == "") { err.Text = "Give it a name."; return; }
                if (Data.NameUsed(n)) { err.Text = $"The name {n} was used before: pick another (runs are kept by name)."; return; }
                var ask = Asked(); if (ask.Problem != null) { err.Text = ask.Problem; return; }
                if (ask.Film && Film.NoRoom() is string full) { err.Text = "The run can't be filmed: " + full; return; }
                var preflight = Runner.CheckBenchmark(BenchmarkFiles(ask).Last(f => !f.Contains("VIDEO=1")));
                if (!preflight.Ready) { err.Text = preflight.Message; return; }
                if ((preflight.Warnings.Count > 0 || preflight.Board != null) && !Box(preflight.Message, "Benchmark preflight", "Queue test", owner: d.W)) return;
                var flown = (U.Key(ask.Settings, "ROUTE") ?? "").Trim();
                AskShaders(k, () => BusyThen(() => { if (!d.W.IsVisible) return; QueueBenchmark(ask); Lab.Set("FilmBenchmarks", ask.Film ? "1" : "0"); if (chosenByHand) Lab.Set("CommunityTest", U.Key(ask.Settings, "COMMUNITY") == "1" ? "1" : "0"); d.W.Close(); ShowBoardFor(flown); SafeRefresh(); EnsureRunner(false); }), d.W);
            };
            if (check != null) { try { check(d, Asked); } finally { d.W.Close(); } return; }
            if (tutorial)
            {
                Unfold(true);
                bool begun = false;   // (WPF says ContentRendered again when a window's content is replaced, which the tutorial does)
                d.W.ContentRendered += (s, e) => { if (begun) return; begun = true; Tutorial(d); };
            }
            d.W.ShowDialog();
        }

        sealed class BenchmarkAsk { public string Name, Build, Tree, Mode, Problem; public int Runs; public bool Warm, OwnLength, Film; public List<string> Settings; }
        // The queue files of a benchmark: the warm-up when it is asked for, then each run.
        static List<List<string>> BenchmarkFiles(BenchmarkAsk a)
        {
            // (a warm-up keeps its own length, SpinLength, unless one was typed or stands in the preset)
            IEnumerable<string> Settings(string r) => r != "warm" || a.OwnLength ? a.Settings : a.Settings.Select(l => QueueCheck.Key(l) == "TIMED" ? "TIMED=" + SpinLength.OfWarmUp : l);
            var runs = new List<string>(); if (a.Warm) runs.Add("warm"); for (int r = 1; r <= a.Runs; r++) runs.Add("r" + r); if (a.Film) runs.Add("video");
            return runs.Select(r => new List<string> { $"{a.Name}-{r}", $"WHY=Benchmark of {a.Build} ({(r == "warm" ? "warm-up" : r == "video" ? "only for its video" : $"run {r.Substring(1)} of {a.Runs}")})", "REPO=" + a.Tree, "AUTO=1", "LAUNCHER=1", "ARGS=--console " + a.Mode, "MAXSECONDS=" + (r == "warm" ? 420 : 300) }.Concat(r == "video" ? Settings(r).Where(l => QueueCheck.Key(l) != "COMMUNITY").Append("VIDEO=1") : Settings(r)).Append(LockedTest.FromWindow).ToList()).ToList();
        }
        static void QueueBenchmark(BenchmarkAsk a)
        {
            var stamp = DateTime.Now.ToString("yyyyMMddHHmmssfff"); int i = 0;
            foreach (var lines in BenchmarkFiles(a)) Data.Enqueue($"t{stamp}-{++i:D2}.txt", lines);
        }
    }
}
