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
        class Dlg { public Window W; public Dictionary<string, FrameworkElement> F = new Dictionary<string, FrameworkElement>(); public T Get<T>(string n) where T : class => F.TryGetValue(n, out var e) ? e as T : null; }
        Dlg OpenDialog(string title, string bodyRes, string[] names)
        {
            var xaml = Res("Dialog.xaml").Replace("{TITLE}", SecurityElement.Escape(title)).Replace("{BODY}", Res(bodyRes));
            var d = new Dlg { W = (Window)XamlReader.Parse(xaml) }; d.W.Owner = win;
            try { d.W.Icon = win.Icon; } catch { }
            foreach (var n in names.Concat(new[] { "DlgClose", "DlgTitle" })) d.F[n] = d.W.FindName(n) as FrameworkElement;
            ((Button)d.F["DlgClose"]).Click += (s, e) => d.W.Close();
            d.W.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Escape) d.W.Close(); };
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
                var picked = FolderPick.Ask(d.W, "Pick the build's folder (its source code, or the folder with its exe: victory.exe, xcl.exe, or a PS5 emulator)");
                if (picked != null) { path.Text = picked; if (name.Text == "") name.Text = Data.NameFrom(picked); }
            };
            d.Get<Button>("BrowseExe").Click += (s, e) =>
            {
                var o = new Microsoft.Win32.OpenFileDialog { Filter = "Game exe (victory, xcl, kyty, app)|*.exe", Title = "Pick a build's exe" };
                if (o.ShowDialog(d.W) == true) { path.Text = o.FileName; if (name.Text == "") name.Text = Data.NameFrom(o.FileName); }
            };
            d.Get<Button>("Cancel").Click += (s, e) => d.W.Close();
            d.Get<Button>("Ok").Click += (s, e) =>
            {
                var p = path.Text.Trim('"', ' ');
                if (name.Text == "" && p != "") name.Text = Data.NameFrom(p);
                var n = Data.Clean(name.Text);
                bool isUrl = Regex.IsMatch(p, @"^https?://\S+$");
                bool isExe = !isUrl && p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(p);
                bool isDir = !isUrl && Directory.Exists(p);
                if (!(isUrl || isExe || isDir)) { err.Text = "Paste a link, or pick a folder or the build's exe."; return; }
                if (n == "") { err.Text = "Give it a name."; return; }
                if (isUrl && Directory.Exists(System.IO.Path.Combine(Lab.Builds, n))) { err.Text = $"There is a build named {n} already: pick another name."; return; }
                var lines = new List<string> { $"add-{n}-{DateTime.Now:MMddHHmmss}", $"WHY=Adds the build {n} (gets it, builds it, reads how its launcher starts it)" };
                if (isUrl) lines.AddRange(new[] { "REPO=" + System.IO.Path.Combine(Lab.Builds, n), "FETCH=" + p, "AUTO=1" });
                else if (isDir) lines.AddRange(new[] { "REPO=" + p, "AUTO=1" });
                else lines.AddRange(new[] { "REPO=" + System.IO.Path.GetDirectoryName(p), "PREBUILT=1", "EXE=" + p });
                lines.AddRange(new[] { "LAUNCHER=capture", "PREPARE=1", "ARGS=--console series-x" });
                if (!isExe) lines.Add(comp.IsChecked == true ? "COMPILE=1" : "COMPILE=0");
                Data.Enqueue($"0-add-{DateTime.Now:yyyyMMddHHmmssfff}.txt", lines);
                selectWhenAdded = isExe ? U.Leaf(System.IO.Path.GetDirectoryName(p)) : isDir ? U.Leaf(p) : n;
                d.W.Close(); SafeRefresh(); EnsureRunner(false);
            };
            d.W.ShowDialog();
        }

        const string HowBenchmark = "1. Warm-up: the first start of a build makes its shaders. That can take a while, once per build, and this run is not counted.\n\n"
            + "2. The game loads the benchmark save. The Test Lab presses through the start screens.\n\n"
            + "3. On the deck of Jason's house, the camera turns by itself while Intel's PresentMon times every frame. 44 s is two full turns; Settings sets the length.\n\n"
            + "4. The numbers go on the leaderboard and in Recent tests.\n\n"
            + "Leave the game's window alone while it runs: a click or a key there moves the view, and the run is done again.";
        void BenchmarkDialog()
        {
            var k = E<ComboBox>("BuildBox").SelectedItem as KnownBuild;
            if (k == null) { Msg("Add a build first with the + next to the BUILD menu.", "Benchmark"); return; }
            var d = OpenDialog("Benchmark a build", "Benchmark.xaml", new[] { "Build", "Name", "ModeX", "ModeS", "Runs", "Warm", "Tracy", "Settings", "How", "Cancel", "Ok", "Err" });
            var name = d.Get<TextBox>("Name"); var err = d.Get<TextBlock>("Err"); var tracy = d.Get<CheckBox>("Tracy");
            // which build: every build on this PC by its clean name, one line each; the current pick chosen
            var pickBox = d.Get<ComboBox>("Build"); pickBox.Style = (Style)win.FindResource("Drop"); pickBox.HorizontalAlignment = HorizontalAlignment.Stretch;
            var builds = (E<ComboBox>("BuildBox").ItemsSource as IEnumerable<KnownBuild>)?.ToList() ?? new List<KnownBuild> { k };
            foreach (var b in builds) { var p = U.Pretty(b.Name); pickBox.Items.Add(new ComboBoxItem { Tag = b, ToolTip = b.Name, Content = p[1] == "" ? p[0] : p[0] + "   " + p[1] }); }
            pickBox.SelectedIndex = Math.Max(0, builds.IndexOf(k));
            string tree = null;
            Action setBuild = () =>
            {
                k = (pickBox.SelectedItem as ComboBoxItem)?.Tag as KnownBuild ?? k; tree = Data.TreeOf(k.Dir);
                name.Text = $"{k.Name}-{DateTime.Now:MMdd-HHmm}";
            };
            setBuild(); pickBox.SelectionChanged += (s, e) => { setBuild(); if (!ReferenceEquals(E<ComboBox>("BuildBox").SelectedItem, k)) E<ComboBox>("BuildBox").SelectedItem = k; };
            bool s0 = E<RadioButton>("PlayS").IsChecked == true; d.Get<RadioButton>("ModeS").IsChecked = s0; d.Get<RadioButton>("ModeX").IsChecked = !s0;
            SegSet(d.Get<Panel>("Runs"), Lab.GetInt("DefaultRuns", 1, 1, 5) - 1); d.Get<CheckBox>("Warm").IsChecked = Lab.Get("WarmUp", "1") != "0";
            // A VIctory-family build with source code gets its Tracy markers on the run itself (it is then compiled with them).
            bool src = File.Exists(System.IO.Path.Combine(tree, "Cargo.toml")), canCompile = Lab.Get("Compile", "0") == "1";
            bool markers = Data.TracyCapable(tree) || (src && canCompile && Lab.Get("TracyMarkers", "1") == "1" && Data.MarkersPossible(tree)); tracy.IsEnabled = markers && AdvancedReady();
            System.Windows.Controls.ToolTipService.SetShowOnDisabled(tracy, true);
            // (starts ticked when Tracy is on in every run, Settings: the window and the setting agree; the tick decides this benchmark)
            tracy.IsChecked = tracy.IsEnabled && RunTools.On("tracy");
            if (markers && !tracy.IsEnabled) tracy.ToolTip = "Tracy captures need more files first: Settings (the cog) > Tracy captures > Download its files.";
            else if (!tracy.IsEnabled) tracy.ToolTip = !src ? "A Tracy capture needs the build's source code: this one is a ready game." : !canCompile ? "A Tracy capture compiles the build with its markers: turn on compiling in Settings (the cog) > Compiling." : Lab.Get("TracyMarkers", "1") != "1" ? "Tracy markers are turned off in Settings (the cog) > Tracy captures." : File.Exists(System.IO.Path.Combine(tree, ".ltl-no-tracy")) ? "This build did not compile with the Tracy markers, so they were taken out (delete .ltl-no-tracy in its folder to try again)." : "This build's code is not VIctory's: the Tracy markers do not fit it.";
            // Said up front: Windows asks once when the first test starts.
            if (!Helper.Running()) { err.Foreground = Brush("#A39AB3"); err.Text = AdminNote; }
            d.Get<Button>("Cancel").Click += (s, e) => d.W.Close();
            d.Get<Button>("How").Click += (s, e) => Box(HowBenchmark, "How a benchmark runs", owner: d.W);
            d.Get<Button>("Ok").Click += (s, e) =>
            {
                // (said once, before the first benchmark; the ? button shows it again)
                if (Lab.Get("BenchmarkExplained", "0") != "1") { if (!Box(HowBenchmark, "How a benchmark runs", "Queue it", owner: d.W)) return; Lab.Set("BenchmarkExplained", "1"); }
                err.Foreground = Brush("#FF8A8A");
                var n = Data.Clean(name.Text);
                if (n == "") { err.Text = "Give it a name."; return; }
                if (Data.NameUsed(n)) { err.Text = $"The name {n} was used before: pick another (runs are kept by name)."; return; }
                var settings = d.Get<TextBox>("Settings").Text.Replace("\r\n", "\n").Split('\n').Select(x => x.Trim()).Where(x => Regex.IsMatch(x, "^[A-Z][A-Z0-9_]*=") && QueueCheck.GameSetting(x)).ToList();   // (VICTORY_, or a fork's own prefix: LARP_, DARNER_)
                if (!BusyOk()) return;
                QueueBenchmark(n, k.Name, tree, d.Get<RadioButton>("ModeS").IsChecked == true ? "series-s" : "series-x", SegIndex(d.Get<Panel>("Runs")) + 1, d.Get<CheckBox>("Warm").IsChecked == true, tracy.IsChecked == true, settings);
                d.W.Close(); SafeRefresh(); EnsureRunner(false);
            };
            d.W.ShowDialog();
        }

        public static List<string> QueueBenchmark(string name, string buildName, string tree, string mode, int n, bool warm, bool tracy, IEnumerable<string> settings, string why = null)
        {
            var stamp = DateTime.Now.ToString("yyyyMMddHHmmssfff"); var runs = new List<string>(); if (warm) runs.Add("warm"); for (int r = 1; r <= n; r++) runs.Add("r" + r);
            int i = 0; var labels = new List<string>();
            foreach (var r in runs)
            {
                i++;
                var lines = new List<string> { $"{name}-{r}", $"WHY={(why ?? "Benchmark of " + buildName)} ({(r == "warm" ? "warm-up" : $"run {r.Substring(1)} of {n}")})", "REPO=" + tree, "AUTO=1", "LAUNCHER=1", "ARGS=--console " + mode, "MAXSECONDS=" + (r == "warm" ? 420 : 300) };
                lines.AddRange(settings); lines.Add("EXTERNAL=deck"); int timed = Lab.GetInt("TimedSeconds", 20, 10, 180); if (timed != 30) lines.Add("TIMED=" + timed); if (tracy) { lines.Add("TRACY=1"); lines.Add("COMPILE=1"); } else if (RunTools.On("tracy")) lines.Add("TRACY=0");   // (unticked: no Tracy, whatever Settings says)
                Data.Enqueue($"t{stamp}-{i:D2}.txt", lines); labels.Add($"{name}-{r}");
            }
            return labels;
        }
    }
}
