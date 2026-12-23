// The home line and buttons, builds as cards, the live graph of a run going on, and the settings check.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace Ltl
{
    public class SortOpt { public string Key { get; set; } public string Name { get; set; } public string Icon { get; set; } public SortOpt(string k, string n, string i) { Key = k; Name = n; Icon = i; } public override string ToString() => "\u21C5  " + Name; }
    public class CardTag { public string Text { get; set; } public Brush Fg { get; set; } public Brush Bg { get; set; } public string Tip { get; set; } }
    public class BuildCard
    {
        public string Build { get; set; } public bool Picked { get; set; } public BoardRow Row { get; set; } public string RankText { get; set; } public Brush RankColor { get; set; } public string Tests { get; set; }
        public string Title { get; set; } public string Version { get; set; } public string VersionLine => Version == "" ? " " : Version; public string VersionGap => Version == "" ? "" : "   " + Version;
        public ImageSource Pic { get; set; } public Brush Placeholder { get; set; } public Brush RankBg { get; set; } public Brush RankFg { get; set; }
        public string MemLine { get; set; } public string Fps { get; set; } public string FpsUnit { get; set; } public string LowText { get; set; } public Brush FpsColor { get; set; } public string Tip { get; set; }
        public bool IsAdd { get; set; } public bool List { get; set; } public string AddTitle { get; set; } = "Add a build"; public string AddSub { get; set; } = "a link, a folder or " + Words.AnExe;
        public Visibility AddVis => IsAdd ? Visibility.Visible : Visibility.Collapsed; public Visibility CardVis => IsAdd ? Visibility.Collapsed : Visibility.Visible;
        public Visibility GridVis => List ? Visibility.Collapsed : Visibility.Visible; public Visibility ListVis => List ? Visibility.Visible : Visibility.Collapsed;
        // the fps bar (against #1), the change since the build's previous version, the frame-time line
        public double BarFrac { get; set; } public string BarTip { get; set; } public Visibility BarVis => Visibility.Collapsed;   // (the fps bar was taken off the cards: the owner found it crowded them)
        public string DeltaText { get; set; } public Brush DeltaColor { get; set; } public string DeltaTip { get; set; } public Visibility DeltaVis => string.IsNullOrEmpty(DeltaText) ? Visibility.Collapsed : Visibility.Visible;
        public Geometry Spark { get; set; } public string SparkTip { get; set; } public Visibility SparkVis => Spark != null ? Visibility.Visible : Visibility.Collapsed; public Visibility NoSparkVis => Spark != null ? Visibility.Collapsed : Visibility.Visible;
        public List<CardTag> Tags { get; set; } public Visibility TagsVis => Tags != null && Tags.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        public string MetaLine { get; set; } public string ListMeta { get; set; }
        public string FairText { get; set; } public string FairTip { get; set; } public Visibility FairVis => string.IsNullOrEmpty(FairText) ? Visibility.Collapsed : Visibility.Visible;
        public bool Pinned { get; set; } public string PinTag => "pin:" + Build; public string PinTip => Pinned ? "Pinned: always first. Click to unpin" : "Pin: always first";
        public string StarText => Pinned ? "\uE735" : "\uE734"; public Brush StarFg => MainUi.Brush(Pinned ? "#FFD24A" : "#EEE8F2"); public Visibility StarVis => Pinned ? Visibility.Visible : Visibility.Hidden; public string StarInline => Pinned ? "\u2605 " : null;
        public bool CanPlay { get; set; } public string PlayTag => "play:" + Build; public Visibility PlayVis => CanPlay ? Visibility.Visible : Visibility.Hidden;
        public double Dim { get; set; } = 1; public string Family { get; set; }
    }
    public partial class MainUi
    {
        bool playMode;
        void SetMode(bool play)
        {
            playMode = play; Lab.Set("UiMode", play ? "play" : "bench"); ShowSeries(); SafeRefresh(); Enter((FrameworkElement)ui[play ? "PlayView" : "BenchView"]);
        }

        // The library's header: count, order, Add build. A build can also be dropped on the window or pasted (a link).
        void WireLibrary()
        {
            var sort = (ComboBox)win.FindName("LibSort");
            var opts = new[] { new SortOpt("fps", "Best fps", "\uE9D9"), new SortOpt("name", "Name", "\uE8D2"), new SortOpt("new", "Newest", "\uE787") };
            sort.ItemsSource = opts;
            // the box as wide as its longest choice: the text, its 10 px sides, and the arrow with its gap
            sort.Loaded += (s, e) =>
            {
                double text = 0;
                foreach (var o in opts) text = Math.Max(text, Paint.TextWidth(o.ToString(), new Typeface(sort.FontFamily, sort.FontStyle, sort.FontWeight, sort.FontStretch), sort.FontSize, sort));
                var arrow = Paint.TextWidth("\uE70D", new Typeface(LabFont.Icons, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 8, sort);
                sort.Width = Math.Ceiling(10 + text + 8 + arrow + 10 + 2);   // (+2: the border)
            };
            libSort = Lab.Get("LibSort", "fps"); sort.SelectedIndex = Math.Max(0, Array.FindIndex(opts, o => o.Key == libSort));
            sort.SelectionChanged += (s, e) => { libSort = opts[Math.Max(0, sort.SelectedIndex)].Key; Lab.Set("LibSort", libSort); cardsSig = null; Refresh(); };
            ((Button)win.FindName("LibAdd")).Click += (s, e) => AddBuildDialog();
            var host = (FrameworkElement)win.FindName("DropHost");
            Func<DragEventArgs, string> what = e =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] f && f.Length == 1)
                    return Directory.Exists(f[0]) || BuildFile.Named(f[0]) ? f[0] : null;
                var tx = e.Data.GetDataPresent(DataFormats.UnicodeText) ? (e.Data.GetData(DataFormats.UnicodeText) as string ?? "").Trim() : "";
                return Regex.IsMatch(tx, @"^https?://\S+$") ? tx : null;
            };
            win.AllowDrop = true;
            win.PreviewDragEnter += (s, e) => { if (what(e) == null) return; host.Visibility = Visibility.Visible; };
            win.PreviewDragOver += (s, e) => { if (host.Visibility != Visibility.Visible) return; e.Effects = DragDropEffects.Copy; e.Handled = true; };
            win.PreviewDragLeave += (s, e) => { var p = e.GetPosition(win); if (p.X <= 0 || p.Y <= 0 || p.X >= win.ActualWidth || p.Y >= win.ActualHeight) host.Visibility = Visibility.Collapsed; };
            win.PreviewDrop += (s, e) => { if (host.Visibility != Visibility.Visible) return; host.Visibility = Visibility.Collapsed; var v = what(e); if (v == null) return; e.Handled = true; win.Dispatcher.BeginInvoke(new Action(() => AddBuildDialog(v))); };
            win.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.V || (Keyboard.Modifiers & ModifierKeys.Control) == 0 || Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is ComboBox) return;
                string v = null;
                try { if (Clipboard.ContainsText()) { var tx = Clipboard.GetText().Trim(); if (Regex.IsMatch(tx, @"^https?://\S+$")) v = tx; } else if (Clipboard.ContainsFileDropList() && Clipboard.GetFileDropList().Count == 1) v = Clipboard.GetFileDropList()[0]; } catch { }
                if (v == null) return; e.Handled = true; AddBuildDialog(v);
            };
        }
        void WireHome()
        {
            WireLibrary();
            // The two halves: Play (launcher) and Benchmark (the technical side); remembered.
            playMode = Lab.Get("UiMode", "play") != "bench";
            E<RadioButton>(playMode ? "ModePlay" : "ModeBench").IsChecked = true;
            E<RadioButton>("ModePlay").Checked += (s, e) => SetMode(true); E<RadioButton>("ModeBench").Checked += (s, e) => SetMode(false);
            picsReady = () => { cardsSig = null; ShowBest(); };
            E<Button>("PlayBig").Click += (s, e) => { if (playPick != null) PlayBuild(playPick); else AddBuildDialog(); };
            WirePlaySettings(); WireBench(); WireCardLift(); WireLibraryView(); WireSwitcher(); WirePad();
            // the hero's rounded corners clip its picture
            var hero = E<Grid>("PlayHero"); hero.SizeChanged += (s, e) => hero.Clip = Paint.Rounded(hero.ActualWidth, hero.ActualHeight, 12);
            // A double-click on a card (not on its star or Play button) plays that build; a click picks it (the big panel on the left shows it).
            ui["BuildCards"].PreviewMouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount != 2 || Up<ButtonBase>(e.OriginalSource as DependencyObject) != null) return; var card = Up<Border>(e.OriginalSource as DependencyObject, x => x.Tag is string); if (card == null) return;
                e.Handled = true; PlayBuild((string)card.Tag);
            };
            ui["CardsScroll"].SizeChanged += (s, e) => LayoutCards();
            // the warm-up row under Play
            if (win.FindName("PlayWarm") is Button pwr) pwr.Click += (s, e) => { var k = FindBuild(pwr.Tag as string); if (k == null) return; if (warming == null) WarmShaders(k); else if (warming == k.Name) StopWarm(); };
            System.Threading.Tasks.Task.Run(() => StopLeftWarmups());   // (a warm-up runs only while the Lab that started it is open)
            // right-click a card: the build's menu (Play, Run a test, Compare with, Open folder, Rename, Archive)
            ui["BuildCards"].PreviewMouseRightButtonUp += (s, e) =>
            {
                var card = Up<Border>(e.OriginalSource as DependencyObject, x => x.Tag is string); if (card == null) return;
                e.Handled = true; var m = BuildMenu((string)card.Tag, null); m.PlacementTarget = card; m.Placement = PlacementMode.MousePoint; Shell.OpenMenu(m);
            };
            ui["BuildCards"].AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) => { if ((e.OriginalSource as FrameworkElement)?.Tag as string == "add-build") AddBuildDialog(); }));
            // Advanced: every setting raw, and the newest test's check (closed until opened)
            var adv = E<ToggleButton>("PlayAdvBtn");
            adv.Checked += (s, e) => { ui["PlayAdv"].Visibility = Visibility.Visible; TB("PlayAdvIcon").Text = ""; };
            adv.Unchecked += (s, e) => { ui["PlayAdv"].Visibility = Visibility.Collapsed; TB("PlayAdvIcon").Text = ""; };
            adv.Checked += (s, e) => Lab.Set("PlayAdvOpen", "1"); adv.Unchecked += (s, e) => Lab.Set("PlayAdvOpen", "0");
            if (Lab.Get("PlayAdvOpen", "0") == "1") adv.IsChecked = true;
            // the wheel scrolls the panel even over a text box or a dropdown (they would keep it)
            var sv = E<ScrollViewer>("PlayScroll");
            sv.PreviewMouseWheel += (s, e) => { if (Mouse.Captured is ComboBox) return; sv.ScrollToVerticalOffset(sv.VerticalOffset - e.Delta * 0.6); e.Handled = true; };
            // A click on a card picks that build (the big panel on the left shows it).
            ui["BuildCards"].MouseLeftButtonUp += (s, e) =>
            {
                var card = Up<Border>(e.OriginalSource as DependencyObject, x => x.Tag is string); if (card == null) return;
                playPick = (string)card.Tag; playPicked = true; Lab.Set("PlayPick", playPick); var k = FindBuild(playPick); if (k != null) E<ComboBox>("BuildBox").SelectedItem = k;
                SafeRefresh();
            };
        }
        // (up to the window, no further: on Linux what is above a window has the window above it again, and the search never ended)
        static T Up<T>(DependencyObject d, Func<T, bool> ok = null) where T : DependencyObject
        {
            while (d != null && !(d is T t && (ok == null || ok(t)))) d = d is Window ? null : Shell.Above(d);
            return d as T;
        }
        List<BoardRow> BoardRows() => (E<ItemsControl>("Board" + Series).ItemsSource as List<BoardRow>) ?? new List<BoardRow>();
        BoardRow BestRow() => BoardRows().Where(r => !r.Archived).OrderByDescending(r => r.Med).FirstOrDefault();

        KnownBuild FindBuild(string build)
        {
            var items = (E<ComboBox>("BuildBox").ItemsSource as IEnumerable<KnownBuild>)?.ToList() ?? new List<KnownBuild>();
            // (a folder merged into another of the same clean name, in the menu: that one)
            var hidden = (allBuilds ?? new List<KnownBuild>()).FirstOrDefault(x => x.Name == build && !items.Contains(x));
            if (hidden != null) { var rep = items.FirstOrDefault(x => string.Equals(U.PrettyFull(x.Name), U.PrettyFull(hidden.Name), StringComparison.OrdinalIgnoreCase)); if (rep != null) return rep; }
            return items.FirstOrDefault(x => x.Name == build) ?? items.FirstOrDefault(x => string.Equals(Path.GetFileName((x.Dir ?? "").TrimEnd('\\')), build, StringComparison.OrdinalIgnoreCase))
                ?? items.FirstOrDefault(x => string.Equals(U.BuildName(x.Dir), build, StringComparison.OrdinalIgnoreCase));   // (a build with two folders: "popstar-rr (bin)")
        }
        void PlayBuild(string build)
        {
            var box = E<ComboBox>("BuildBox"); var k = FindBuild(build);
            if (k == null) { Msg($"{build} is not among the builds on this PC (its folder may be gone), so the Test Lab does not know how to start it.", "Play"); return; }
            box.SelectedItem = k; E<Button>("BtnPlay").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }

        // Called on every refresh (from ShowBest), for the board shown.
        void HomeExtras(List<BoardRow> rows, BoardRow best, string m)
        {
            TB("BuildsTitle").Text = $"by Series {m} fps";
            var pick = ShowPlayView(rows, m); Mark(" play view");
            // (the cards only in Play mode: switching to it refreshes them, so the Benchmark view does not wait on them)
            if (playMode) FillBuildCards(rows); Mark(" cards");
            ShowSay(); ToastTick();
            ShowLive(); Mark(" say, toasts, live");
            FillSettingsCheck(playMode ? pick : cmp[0] ?? best); Mark(" settings check");
            ShowBench(); Mark(" benchmark view");
            // Play mode: the benchmark side is tucked away (Refresh shows its top cards again each time)
            if (playMode) foreach (var n in new[] { "IdleStrip", "NowCard", "NextCard" }) ui[n].Visibility = Visibility.Collapsed;
        }

        void ShowSeries()
        {
            var m = Series;
            ui["PlayView"].Visibility = playMode ? Visibility.Visible : Visibility.Collapsed;
            ui["BenchBar"].Visibility = ui["BenchView"].Visibility = playMode ? Visibility.Collapsed : Visibility.Visible; if (win.FindName("PlayBar") is UIElement pb) pb.Visibility = playMode ? Visibility.Visible : Visibility.Collapsed; { var q = playMode ? "" : E<TextBox>("HeadSearch").Text; foreach (var sm in new[] { "S", "X" }) if (E<TextBox>("Search" + sm).Text != q) E<TextBox>("Search" + sm).Text = q; }   // (the boards take the search in Benchmark only)
            // (the runs counter is Benchmark's; in Play its place is kept, empty, so the title bar's right part, and with it
            //  the left, is the same width in both modes and nothing moves when the mode changes)
            ui["HeaderInfo"].Visibility = Visibility.Collapsed;   // (its text, the runs count, is shown at the top of More)
            // (the old leaderboards, Recent tests and Compare stay filled for agents, sharing and export; the Benchmark view shows them its own way)
            foreach (var n in new[] { "RecentCard", "CmpCard", "SplitXR", "SplitCmp", "SplitSX", "CardS", "CardX" }) if (win.FindName(n) is UIElement el) el.Visibility = Visibility.Collapsed;
            benchSig = null;
            ShowBest();
        }

        // The picked build, big: its picture, its best result, Play, its settings. Opens on the best build; a card click picks another.
        string playPick, countedPick; bool playPicked;   // (picked by a card click; until then the best build, once the boards are filled)
        BoardRow ShowPlayView(List<BoardRow> rows, string m)
        {
            var live = rows.Where(r => !r.Archived).ToList();
            bool loading = E<ComboBox>("BuildBox").ItemsSource == null;   // (the first seconds after start: the builds are being read. A picked build with no result yet stays picked)
            if (!playPicked || playPick == null || (!loading && !live.Any(r => r.Build == playPick) && FindBuild(playPick) == null))
                playPick = live.OrderByDescending(r => r.Med).FirstOrDefault()?.Build ?? (E<ComboBox>("BuildBox").SelectedItem as KnownBuild)?.Name;
            Mark("   pick"); var k = playPick == null ? null : FindBuild(playPick); Mark("   find build");
            // (the BUILD menu shows the build the panel shows, also before a card is clicked)
            if (playMode && !playPicked && k != null && !ReferenceEquals(E<ComboBox>("BuildBox").SelectedItem, k)) E<ComboBox>("BuildBox").SelectedItem = k;
            Mark("   menu"); var mine = live.Where(r => r.Build == playPick).OrderByDescending(r => r.Med).FirstOrDefault();
            var ranked = live.GroupBy(r => r.Build).Select(g => g.Max(r => r.Med)).OrderByDescending(v => v).ToList();
            var pretty = U.Pretty(playPick ?? "");
            TB("PlayKeyHint").Text = playPick == null ? "" : $"{OverlayKey.Shown()} in the game shows live readings";
            TB("PlayName").Text = playPick == null ? (loading ? "Reading your builds..." : "No build yet") : pretty[0]; TB("PlayName").ToolTip = playPick;
            ui["PlayVerChip"].Visibility = Visibility.Collapsed;   // (the version sits right after the name, smaller)
            if (pretty[1] != "") { var nm = TB("PlayName"); nm.Text = ""; nm.Inlines.Clear(); nm.Inlines.Add(new Run(pretty[0])); nm.Inlines.Add(new Run("   " + pretty[1]) { FontSize = 20, FontWeight = FontWeights.Normal, Foreground = Brush("#E4DDEE") }); }   // (on the picture: as bright as the lines below it, or it is lost on a bright sky)
            // one line: its fps big, its 1% low, its place among the builds
            var stat = TB("PlayStat"); stat.Inlines.Clear();
            if (mine != null)
            {
                var fr = new Run(mine.Fps) { FontSize = 32, FontWeight = FontWeights.SemiBold, Foreground = Brush("#FFA45C") }; stat.Inlines.Add(fr);
                if (countedPick != playPick + mine.Fps && U.TryD(mine.Fps, out var fv)) { countedPick = playPick + mine.Fps; CountUp(fr, fv, "0.0"); }
                stat.Inlines.Add(new Run(" fps") { FontSize = 13, Foreground = Brush("#D9D2E2") });
                stat.Inlines.Add(new Run($"     1% low {mine.Low}     #{ranked.IndexOf(mine.Med) + 1} of {ranked.Count} on Series {m}") { FontSize = 13, Foreground = Brush("#D9D2E2") });
            }
            var info = playPick == null ? (loading ? "" : "Add one from a link, a folder or " + Words.AnExe + ".") : mine == null ? NoFps(playPick, k, m) + (boardEvery.TryGetValue(m, out var tested) && tested.Any(o => o.Item1 == playPick) ? "." : ": Benchmark mode tests it.") : "";
            if (playPick != null && k == null && !loading) info += (info == "" ? "" : " ") + "It isn't among the builds on this PC, so Play can't start it.";
            TB("PlayInfo").Text = info; ui["PlayInfo"].Visibility = info == "" ? Visibility.Collapsed : Visibility.Visible;
            TB("PlayBigText").Text = playPick == null ? "Add a build" : "Play " + pretty[0];
            // the picture: the newest deck picture of any of its runs, else its own colours with its name
            Mark("   text"); var nd = NewestDeck(live.Where(r => r.Build == playPick)); Mark("   newest deck"); var pic = E<Image>("PlayPic"); var th = BigPic(nd); if (!ReferenceEquals(pic.Source, th)) pic.Source = th;
            ((Border)ui["PlayNoPic"]).Background = Placeholder(playPick ?? ""); TB("PlayPhTitle").Text = pretty[0]; TB("PlayPhVer").Text = pretty[1];
            var cur = Runner.Current; ui["PlayRunningBox"].Visibility = cur != null ? Visibility.Visible : Visibility.Collapsed;
            if (cur != null) TB("PlayRunning").Text = $"A test is running ({Shown(cur)}). Play waits until it is done; Benchmark shows how it is going.";
            ui["PlayBig"].IsEnabled = k != null || (playPick == null && !loading);   // (no build yet: the button adds one)
            Mark("  play hero"); FillPlayMore(k, playPick); Mark("  play extras");
            if (playMode) try { FillPlaySettings(playPick, k, mine); } catch { }   // (Play mode only, as the cards)
            Mark("  play settings");
            return mine;
        }

        const string ArchivedFps = "Its results are archived";
        // Why a build has no fps on the board shown: said on its card and in the big panel.
        string NoFps(string build, KnownBuild k, string m)
        {
            bool mine(string b) => b != null && (b == build || b == k?.Name || (k != null && b == U.BuildName(k.Dir)));
            if (boardEvery.TryGetValue(m, out var every) && every.Any(o => mine(o.Item1)))
                return every.FirstOrDefault(o => mine(o.Item1) && every.Any(n => BuildVersion.Newer(n.Item1, o.Item1))) is { } old ? $"An older version ({U.F(every.Where(o => o.Item1 == old.Item1).Max(o => o.Item2), "0.0")} fps)" : ArchivedFps;
            var runs = boardable.Where(r => mine(r.Build)).ToList();
            return runs.Any(r => r.Mode == m) ? "No result on the leaderboard chosen" : runs.Count > 0 ? $"Not benchmarked on Series {m} yet" : "Not benchmarked yet";
        }

        string cardsSig; string libSort = "fps";
        // every setup of each board, older versions too (the cards' "+2.0 fps vs 1.0.7"); filled with the boards
        internal readonly Dictionary<string, List<Tuple<string, double>>> boardEvery = new Dictionary<string, List<Tuple<string, double>>>();
        static readonly Dictionary<string, string> familyNames = new Dictionary<string, string> { ["larp"] = "Larp forks", ["darner"] = "Darner", ["victory"] = "VIctory", [""] = "Other" };
        // The order of the Play page's cards. They come in as the fps order has them: benchmarked builds best first, then the ones
        // never benchmarked. By name and by newest (a build never benchmarked counts from when it was added) every card is sorted,
        // and a pinned one is first whether it was benchmarked or not.
        internal static List<string> CardOrder(string sort, ICollection<string> pins, IList<(string Build, bool Fresh, DateTime When)> cards)
        {
            var all = cards.ToList();
            if (sort == "name") all = all.OrderBy(c => U.Pretty(c.Build)[0], StringComparer.OrdinalIgnoreCase).ToList(); else if (sort == "new") all = all.OrderByDescending(c => c.When).ToList();
            return all.Where(c => pins.Contains(c.Build)).Concat(all.Where(c => !pins.Contains(c.Build))).Select(c => c.Build).ToList();
        }
        void FillBuildCards(List<BoardRow> rows)
        {
            var groups = rows.Where(r => !r.Archived).GroupBy(r => r.Build).Select(g => new { Build = g.Key, Best = g.OrderByDescending(r => r.Med).First(), N = g.Sum(r => r.Runs), Newest = g.Max(r => (r.Labels ?? "").Split('|').Where(l => l != "").Select(FileTime).DefaultIfEmpty(DateTime.MinValue).Max()) }).OrderByDescending(x => x.Best.Med).ToList();
            Mark("   card groups"); var rank = groups.Select((g, n) => new { g.Build, n }).ToDictionary(x => x.Build, x => x.n + 1);
            var pins = Pins();
            // builds added but never benchmarked: a card each too, after the others (else a new user's builds are nowhere in Play)
            var known = (E<ComboBox>("BuildBox").ItemsSource as IEnumerable<KnownBuild>) ?? new List<KnownBuild>();
            var fresh = known.Where(b => !groups.Any(g => g.Build == b.Name || g.Build == U.BuildName(b.Dir)) && (b.New || NoFps(b.Name, b, Series) != ArchivedFps)).ToList();   // (New is as of when the builds were last read; one just archived goes)
            // the family of each build (from its program: the same switches, the same family), for the chips above the cards
            var kOf = groups.Select(g => g.Build).Concat(fresh.Select(b => b.Name)).Distinct().ToDictionary(b => b, b => FindBuild(b));
            var fam = kOf.ToDictionary(x => x.Key, x => x.Value == null || string.IsNullOrEmpty(x.Value.Exe) || !File.Exists(x.Value.Exe) ? "" : Family(x.Value.Exe));
            var libFam = "all";   // (no family filter: every build is shown)
            if (libFam != "all") { groups = groups.Where(g => fam[g.Build] == libFam).ToList(); fresh = fresh.Where(b => fam[b.Name] == libFam).ToList(); }
            // the search in the title bar: cards whose name or version has it
            var find = (win.FindName("HeadSearch") as TextBox)?.Text.Trim() ?? "";
            if (find != "") { bool has(string s) => (s ?? "").IndexOf(find, StringComparison.OrdinalIgnoreCase) >= 0; groups = groups.Where(g => has(g.Build)).ToList(); fresh = fresh.Where(b => has(b.Name)).ToList(); }
            cardsAll = kOf.Count;   // (columns are chosen for every build, so a search does not blow the cards up)
            bool list = Lab.Get("LibView", "grid") == "list";
            int shown = groups.Count + fresh.Count, all = kOf.Count;
            if (win.FindName("LibCount") is TextBlock lc) lc.Text = E<ComboBox>("BuildBox").ItemsSource == null && shown == 0 ? "reading builds..." : (shown < all ? $"{shown} of {all}" : shown.ToString()) + (all == 1 ? " build" : " builds");
            var every = boardEvery.TryGetValue(Series, out var ev) ? ev : new List<Tuple<string, double>>();
            var plays = Sessions(); var all0 = rows.Where(r => !r.Archived).ToList();
            double top = groups.Count == 0 ? 1 : Math.Max(1, rank.Count == 0 ? 1 : rows.Where(r => !r.Archived).Max(r => r.Med));
            // (what can change without the boards changing: pictures, frame lines, fair checks, shader caches, updates, sessions)
            Func<string, string> live = b =>
            {
                var k = kOf.TryGetValue(b, out var kk) ? kk : null;
                return (shaderSize.TryGetValue(k?.Name ?? b, out var sz) ? (sz > 0 ? "s" : "0") : "?") + (k == null ? "" : Lab.Get("UpdChk:" + UpdateRepo(k), "")) + CardPic(b);
            };
            var sig = libSort + ";" + libFam + ";" + find + ";" + list + ";" + string.Join(",", pins) + ";" + playPick + ";" + plays.Count + ";" + Series + ";" + string.Join(";", groups.Select(g => g.Build + "|" + g.Best.Key + "|" + g.Best.Fps + "|" + g.N + "|" + live(g.Build) + "|" + (FairCached(NewestTimed(g.Best))?.Ok) + "|" + (sparks.ContainsKey(NewestTimed(g.Best) ?? "") ? 1 : 0)))
                + ";" + string.Join(";", fresh.Select(b => b.Name + NoFps(b.Name, b, Series) + live(b.Name))) + ";" + (E<ComboBox>("BuildBox").ItemsSource == null) + ";" + (picsLoading.Count == 0);
            Mark("   card sig"); if (sig == cardsSig) return; cardsSig = sig;
            ((RadioButton)win.FindName(list ? "LibList" : "LibGrid")).IsChecked = true;
            DateTime added(KnownBuild b) { try { return Directory.GetCreationTime(b.Dir); } catch { return DateTime.MinValue; } }
            var order = CardOrder(libSort, pins, groups.Select(g => (g.Build, false, g.Newest)).Concat(fresh.Select(b => (b.Name, true, added(b)))).ToList());
            E<ItemsControl>("BuildCards").ItemsSource = groups.Select(g =>
            {
                int i = rank[g.Build]; var p = U.Pretty(g.Build); var k = kOf[g.Build]; var label = NewestTimed(g.Best);
                var c = NewCard(g.Build, k, p, list, pins.Contains(g.Build), plays, fam[g.Build]);
                c.Row = g.Best; c.Pic = CardImage(g.Build, all0.Where(r => r.Build == g.Build));
                c.RankText = "#" + i; c.RankBg = Brush(i == 1 ? "#FFD24A" : "#B3120F18"); c.RankFg = Brush(i == 1 ? "#17141E" : "#D9D2E2");
                c.Fps = g.Best.Fps; c.FpsUnit = " fps"; c.LowText = "   1% low " + g.Best.Low; c.FpsColor = Brush(i == 1 ? AccC : TxtC);
                c.BarFrac = Math.Max(0.02, Math.Min(1, g.Best.Med / top)); c.BarTip = $"{g.Best.Fps} fps, {g.Best.Med / top * 100:0}% of the fastest build";
                // the change since this build's previous version (the newest older one on the board)
                var older = every.Where(o => o.Item1 != g.Build && BuildVersion.Newer(g.Build, o.Item1)).ToList();
                var prev = older.Where(o => !older.Any(q => BuildVersion.Newer(q.Item1, o.Item1))).OrderByDescending(o => o.Item2).FirstOrDefault();
                if (prev != null)
                {
                    double d = g.Best.Med - prev.Item2; var pv = U.Pretty(prev.Item1)[1]; if (pv == "") pv = prev.Item1;
                    c.DeltaText = (d >= 0 ? "+" : "\u2212") + U.F(Math.Abs(d), "0.0") + " fps vs " + pv;
                    c.DeltaColor = Brush(Math.Abs(d) < Math.Max(0.5, typicalNoise) ? Txt3C : d > 0 ? GoodC : BadC);
                    c.DeltaTip = $"Its previous version {prev.Item1}: {U.F(prev.Item2, "0.0")} fps on Series {Series}" + (Math.Abs(d) < Math.Max(0.5, typicalNoise) ? " (within the noise)" : "");
                }
                // tags: RR, stutters (on top of NewCard's)
                if (label != null && Chips(label).Contains("DLSS RR")) c.Tags.Insert(0, Tag("RR", "#C9A2FF", "#2A2140", "Its best run used DLSS Ray Reconstruction"));
                if (U.TryD(g.Best.Low, out var low) && g.Best.Med > 0 && low / g.Best.Med < 0.6) c.Tags.Add(Tag("Stutters", WarnC, "#33261A", $"Its 1% low ({g.Best.Low}) is only {low / g.Best.Med * 100:0}% of its fps: it hitches"));
                // a frame-time line (flat: smooth; spiky: stutters), from its best setup's newest timed run
                c.Spark = SparkOf(label); c.SparkTip = c.Spark == null ? null : "Frame times of its newest timed run: flat is smooth, spikes are stutters";
                // a ⚠ when that run's settings did not all take (the leaderboard's Fair column)
                var f = label == null ? null : FairCached(label); if (f == null && label != null) ReadLater(label);
                if (f?.Ok == false) { c.FairText = "\u26A0 Not at standard settings"; c.FairTip = f.Why + "\nSo its fps is not like for like with the others."; }
                var mem = MemLineOf(g.Best); var memLine = Regex.Replace(Regex.Replace(mem, @"([\d.]+) GB RAM", "RAM $1 GB"), @"([\d.]+) GB VRAM", "VRAM $1 GB");
                var parts = new[] { c.MetaLine, memLine }.Where(x => !string.IsNullOrEmpty(x)).ToArray();
                c.ListMeta = string.Join("  \u00B7  ", parts); c.MetaLine = string.Join("\n", parts);   /* (a card puts each on its own line, so nothing is cut off) */ c.Tip = $"{g.Build}\n{g.N} run{(g.N == 1 ? "" : "s")}, best: {g.Best.Name}\nClick to pick, double-click to play, right-click for more";
                return c;
            }).Concat(fresh.Select(b =>
            {
                var c = NewCard(b.Name, b, U.Pretty(b.Name), list, pins.Contains(b.Name), plays, fam[b.Name]);
                c.Pic = CardImage(b.Name, new BoardRow[0]); c.RankText = b.New && c.LowText == "Not benchmarked yet" ? "new" : "–"; c.RankBg = Brush("#B3120F18"); c.RankFg = Brush("#D9D2E2");
                c.Fps = ""; c.FpsUnit = ""; c.LowText = NoFps(b.Name, b, Series); c.FpsColor = Brush(TxtC); c.ListMeta = c.MetaLine;
                c.Tip = $"{b.Name}\n{c.LowText}\nClick to pick, double-click to play, right-click for more";
                return c;
            })).OrderBy(c => order.IndexOf(c.Build)).Concat(shown == 0 && E<ComboBox>("BuildBox").ItemsSource != null && libFam == "all" ? new[] { new BuildCard { IsAdd = true, AddTitle = find != "" ? "No build matches \u201C" + find + "\u201D" : "Add your first build", AddSub = (find != "" ? "Add one: a link, a folder or " : "a link, a folder or ") + Words.AnExe } } : new BuildCard[0]).ToList();
            Mark("   card items");
            LayoutCards();
        }
        static string NewestTimed(BoardRow r) => Timed(r).OrderByDescending(FileTime).FirstOrDefault();
        static CardTag Tag(string text, string fg, string bg, string tip) => new CardTag { Text = text, Fg = Brush(fg), Bg = Brush(bg), Tip = tip };
        // What a card shows whether or not the build was benchmarked: tags (DualSense, New, Needs warm-up, Update available), last played.
        BuildCard NewCard(string build, KnownBuild k, string[] p, bool list, bool pinned, List<PlaySession> plays, string family)
        {
            var c = new BuildCard { Build = build, Picked = build == playPick, Title = p[0], Version = p[1], Placeholder = Placeholder(build), List = list, Pinned = pinned, CanPlay = k != null, Family = family, Tags = new List<CardTag>() };
            if (k != null && !string.IsNullOrEmpty(k.Exe) && File.Exists(k.Exe))
            {
                var eng = Engine.OfExe(k.Exe) ?? Engine.Victory;
                if (ExeWords.Has(k.Exe, HookReader.Magic)) c.Tags.Add(Tag("Lab-ready", "#7FE0C2", "#143029", "It carries the Lab hook: it tells the Test Lab its own timings (time per game phase on the card, its CPU jobs, compiling, menu or world), for exact numbers in reports and the overlay"));
                if (ExeWords.Has(k.Exe, eng.Env + "DS_TRIGGERS") || ExeWords.Has(k.Exe, eng.Env + "DS_LIGHTBAR")) c.Tags.Add(Tag("DualSense", "#7FB8FF", "#17263A", "Its own DualSense support: trigger resistance and the light bar"));
                try { var made = Directory.GetCreationTime(k.Dir); if ((DateTime.Now - made).TotalDays < 2) c.Tags.Add(Tag("New", GoodC, "#14302A", "Added to this PC " + Ago(made))); } catch { }
                // shaders: an empty cache means a stutter whenever the game meets a new one; Warm up makes them all first
                ShaderSizeLater(k);
                if (shaderSize.TryGetValue(k.Name, out var sz) && sz == 0 && WarmCmd(k.Exe) != null && warming != k.Name)
                { c.Dim = 0.6; c.Tags.Add(Tag("Needs warm-up", WarnC, "#33261A", "No shaders made yet for this build: it stutters until they are. Right-click > Warm up makes them all first")); }
                var bug = BugReport.BuildBug(k.Name, BugReport.Issues()); if (bug != null) c.Tags.Add(Tag("Known bug", WarnC, "#33261A", $"A confirmed bug in this build (GitHub issue #{bug.Number}): {bug.Title}"));
                var up = UpdateOf(k); if (up != null) c.Tags.Add(Tag("Update available", "#7FB8FF", "#17263A", "A newer release is out: " + up.Item1 + (string.IsNullOrEmpty(up.Item2) ? "" : "\n" + up.Item2)));
            }
            var last = plays.Where(s => s.Build == build).OrderByDescending(s => s.Start).FirstOrDefault();
            c.MetaLine = last == null ? "Never played" : "Played " + Ago(last.Start);
            return c;
        }
        // The family chips above the cards: All, then each family of the builds on this PC (only when there are two or more).
        string chipsSig;
        void FillFamilyChips(List<string> fams, string libFam)
        {
            var sp = (StackPanel)win.FindName("LibChips"); var sig = string.Join(",", fams.OrderBy(x => x)) + "|" + libFam; if (sig == chipsSig) return; chipsSig = sig; sp.Children.Clear();
            if (fams.Count < 2) return;
            foreach (var f in new[] { "all" }.Concat(fams.OrderBy(x => x == "" ? "zz" : x)))
            {
                bool on = f == libFam; var name = f == "all" ? "All" : familyNames.TryGetValue(f, out var nm) ? nm : f;
                var b = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(11, 4, 11, 5), Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand, Background = Brush(on ? "#3A2A1C" : RaisedC), BorderBrush = Brush(on ? AccC : LineC), BorderThickness = new Thickness(1),
                    Child = new TextBlock { Text = name, FontSize = 12, Foreground = Brush(on ? AccC : Txt2C) }, ToolTip = f == "all" ? "Every build" : "Only " + name };
                var fam = f; b.MouseLeftButtonUp += (s, e) => { e.Handled = true; Lab.Set("LibFamily", fam); cardsSig = null; chipsSig = null; SafeRefresh(); };
                sp.Children.Add(b);
            }
        }
        void WireLibraryView()
        {
            ((RadioButton)win.FindName("LibGrid")).Checked += (s, e) => { if (Lab.Get("LibView", "grid") == "grid") return; Lab.Set("LibView", "grid"); cardsSig = null; SafeRefresh(); };
            ((RadioButton)win.FindName("LibList")).Checked += (s, e) => { if (Lab.Get("LibView", "grid") == "list") return; Lab.Set("LibView", "list"); cardsSig = null; SafeRefresh(); };
            // a card's own buttons: Play (on hover) and the pin star
            ui["BuildCards"].AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var t = (e.OriginalSource as FrameworkElement)?.Tag as string; if (t == null) return;
                if (t.StartsWith("play:")) { e.Handled = true; PlayBuild(t.Substring(5)); }
                else if (t.StartsWith("pin:")) { e.Handled = true; TogglePin(t.Substring(4)); }
            }));
        }

        // A frame-time line for a card: the run's frame times in 90 slices, each its slowest frame (so a stutter shows).
        static readonly Dictionary<string, Geometry> sparks = new Dictionary<string, Geometry>();
        Geometry SparkOf(string label)
        {
            if (label == null) return null; lock (sparks) if (sparks.TryGetValue(label, out var have)) return have;
            var f = Data.FramesOf(label); if (f == null) { ReadLater(label); return null; }
            Geometry g = null;
            if (f.Ms != null && f.Ms.Length >= 90)
            {
                int n = 90; var v = new double[n]; for (int i = 0; i < n; i++) { int a = i * f.Ms.Length / n, b = Math.Max(a + 1, (i + 1) * f.Ms.Length / n); double m = 0; for (int j = a; j < b; j++) m = Math.Max(m, f.Ms[j]); v[i] = m; }
                double med = U.Median(f.Ms.ToList()), hi = Math.Max(med * 3, 1);   // (the line's top: three times the usual frame; a worse hitch is cut there)
                var sg = new StreamGeometry();
                using (var ctx = sg.Open())
                {
                    ctx.BeginFigure(new Point(0, 0), false, false); ctx.LineTo(new Point(n - 1, 0), false, false);   // (the frame of the drawing: 0 at the top)
                    ctx.BeginFigure(new Point(0, 1 - Math.Min(v[0], hi) / hi), false, false);
                    for (int i = 1; i < n; i++) ctx.LineTo(new Point(i, 1 - Math.Min(v[i], hi) / hi), true, true);
                }
                sg.Freeze(); g = sg;
            }
            lock (sparks) sparks[label] = g; return g;
        }

        // The cards fill the library: as few columns as fit without scrolling (the biggest cards), never cards narrower than
        // 205 px (a narrow window gets fewer columns and scrolls; the pictures keep their shape). The list is one column.
        int cardsAll;
        void LayoutCards()
        {
            var sv = E<ScrollViewer>("CardsScroll"); var ic = E<ItemsControl>("BuildCards"); int n = Math.Max(cardsAll, (ic.ItemsSource as System.Collections.ICollection)?.Count ?? 0);
            double w = sv.ActualWidth - 2, h = sv.ActualHeight; if (w < 100 || n == 0) return;
            int cols;
            if (Lab.Get("LibView", "grid") == "list" || (ic.ItemsSource as IEnumerable<BuildCard>)?.All(b => b.IsAdd) == true) cols = 1;   // (the add tile alone: one column, so it keeps its size)
            else
            {
                int most = Math.Max(1, (int)(w / 205)); cols = Math.Max(1, Math.Min(most, (int)(w / 360)));
                for (; cols < most; cols++)
                {
                    double cw = w / cols, cardH = (cw - 16) * 9 / 16 + 140;   // (margins and border 16; the numbers under the picture 140)
                    if (Math.Ceiling(n / (double)cols) * cardH <= h * 1.03) break;
                }
            }
            if (!Equals(ic.Tag, cols)) ic.Tag = cols;
        }

        // A card's picture: the build's own picture kept for it (Data\Results\Internal\card-pics: a copy of its newest deck
        // picture, or a moment of a Play session), so it stays when Free up space takes the runs' screenshots.
        static string CardPicDir => Lab.R("card-pics");
        static string CardPicFile(string build) => Path.Combine(CardPicDir, Regex.Replace(build, @"[^\w.\-]", "_") + ".jpg");
        static string CardPic(string build) { var f = CardPicFile(build); return File.Exists(f) ? File.GetLastWriteTimeUtc(f).Ticks.ToString() : ""; }
        static readonly Dictionary<string, long> keptSeen = new Dictionary<string, long>();
        ImageSource CardImage(string build, IEnumerable<BoardRow> rows)
        {
            var deck = NewestDeck(rows); var kept = CardPicFile(build);
            try
            {
                if (deck != null && (!File.Exists(kept) || File.GetLastWriteTimeUtc(deck) > File.GetLastWriteTimeUtc(kept)))
                {
                    var from = deck; System.Threading.Tasks.Task.Run(() => { try { Directory.CreateDirectory(CardPicDir); File.Copy(from, kept, true); File.SetLastWriteTimeUtc(kept, File.GetLastWriteTimeUtc(from)); } catch { } });
                    return BigPic(deck);
                }
            }
            catch { }
            if (File.Exists(kept)) { var t = File.GetLastWriteTimeUtc(kept).Ticks; lock (bigPics) { if (keptSeen.TryGetValue(kept, out var o) && o != t) bigPics.Remove(kept); keptSeen[kept] = t; } return BigPic(kept); }
            return BigPic(deck);
        }

        // The newest deck picture of a build's runs (any of them, not only its best), big enough for a card; cached.
        // Deck pictures not found yet are looked for one at a time on one worker (finding one can mean looking at each of a
        // run's screenshots); the cards are filled again when the line is empty. True: being looked for now.
        static readonly HashSet<string> deckAsked = new HashSet<string>(); static readonly Queue<string> deckLine = new Queue<string>(); static bool deckWorking;
        static bool DeckLater(string label)
        {
            lock (deckAsked)
            {
                // (looked for again when it is not known: a run still going on gets new pictures)
                if (deckLine.Contains(label) || deckNow == label) return true;
                deckAsked.Add(label); deckLine.Enqueue(label); if (deckWorking) return true; deckWorking = true;
            }
            System.Threading.Tasks.Task.Run(() =>
            {
                while (true)
                {
                    string l; lock (deckAsked) { if (deckLine.Count == 0) { deckWorking = false; deckNow = null; break; } l = deckNow = deckLine.Dequeue(); }
                    try { Data.Picture(l); } catch { }
                }
                Application.Current?.Dispatcher.BeginInvoke(new Action(() => picsReady?.Invoke()), DispatcherPriority.Background);
            });
            return true;
        }
        static string deckNow;
        static string NewestDeck(IEnumerable<BoardRow> rows)
        {
            string best = null; DateTime when = DateTime.MinValue;
            try
            {
                var idx = Data.Index();
                foreach (var r in rows) foreach (var l in (r.Picture ?? "").Split('|'))
                {
                    if (l == "" || !idx.TryGetValue(l, out var files)) continue;
                    // (finding a run's deck picture can mean looking at each of its screenshots: on a worker, the first time)
                    if (!Data.PictureKnown(l)) { DeckLater(l); continue; }   // (never on the window's thread)
                    var p = Data.Picture(l); var f = p == "" ? null : new FileInfo(p);
                    if (f != null && f.Exists && f.LastWriteTimeUtc > when) { when = f.LastWriteTimeUtc; best = f.FullName; }
                }
            }
            catch { }
            return best;
        }
        // A card's memory line: each timed run's pc-activity.csv, read in the background (ReadLater); blank until all are in
        string MemLineOf(BoardRow r)
        {
            bool all; lock (memCache) all = Timed(r).Where(l => !string.IsNullOrEmpty(l)).All(memCache.ContainsKey);
            var m = SetupMem(r); if (!all) return ""; return m.Item1 == null && m.Item2 == null ? "" : (m.Item1 != null ? G(m.Item1) + " GB RAM" : "") + (m.Item1 != null && m.Item2 != null ? " · " : "") + (m.Item2 != null ? G(m.Item2) + " GB VRAM" : ""); }
        static readonly Dictionary<string, ImageSource> bigPics = new Dictionary<string, ImageSource>();
        // A picture not read yet is read on a worker (none for now: the card shows its colours), and the cards are
        // filled again once every asked-for picture is in; wait: read it here (one picture, a run's own page)
        static readonly HashSet<string> picsLoading = new HashSet<string>();
        static Action picsReady;
        static ImageSource BigPic(string path, bool wait = false)
        {
            if (path == null) return null; lock (bigPics) if (bigPics.TryGetValue(path, out var have)) return have;
            if (wait) { ImageSource img = null; try { img = GameCrop.Pic(path, 720); } catch { } lock (bigPics) bigPics[path] = img; return img; }
            lock (bigPics) { if (!picsLoading.Add(path)) return null; }
            System.Threading.Tasks.Task.Run(() =>
            {
                ImageSource img = null; try { img = GameCrop.Pic(path, 720); } catch { }
                bool last; lock (bigPics) { bigPics[path] = img; picsLoading.Remove(path); last = picsLoading.Count == 0; }
                if (last) Application.Current?.Dispatcher.BeginInvoke(new Action(() => picsReady?.Invoke()), DispatcherPriority.Background);
            });
            return null;
        }
        // A build with no picture yet gets its own colours: a dark diagonal gradient in a hue from its name.
        static readonly Dictionary<string, Brush> placeholders = new Dictionary<string, Brush>();
        internal static Brush Placeholder(string build)
        {
            var key = U.Pretty(build, false)[0];   // (the same colours for every version of a build)
            if (placeholders.TryGetValue(key, out var b)) return b;
            uint hash = 2166136261; foreach (var c in key.ToLowerInvariant()) hash = (hash ^ c) * 16777619;
            double hue = hash % 360;
            return placeholders[key] = Paint.Gradient(1, 1, (Hsl(hue, 0.55, 0.34), 0), (Hsl(hue + 35, 0.6, 0.16), 0.7), (Hsl(hue + 50, 0.6, 0.11), 1));
        }
        static Color Hsl(double h, double s, double l)
        {
            h = ((h % 360) + 360) % 360 / 360; double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
            Func<double, double> f = t => { t = t < 0 ? t + 1 : t > 1 ? t - 1 : t; return t < 1 / 6.0 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2 / 3.0 ? p + (q - p) * (2 / 3.0 - t) * 6 : p; };
            return Color.FromRgb((byte)(f(h + 1 / 3.0) * 255), (byte)(f(h) * 255), (byte)(f(h - 1 / 3.0) * 255));
        }

        // The newest test in plain words, against the best on its leaderboard.
        readonly TextBlock sayBlock = new TextBlock();   // (the newest test in plain words: shown at the top of Recent tests)
        void ShowSay()
        {
            var say = sayBlock; var r0 = (E<ItemsControl>("Recent").ItemsSource as List<RecentRow>)?.FirstOrDefault();
            if (r0 == null) { say.Text = "Pick a build and press Benchmark."; return; }
            var board = (E<ItemsControl>("Board" + r0.Mode).ItemsSource as List<BoardRow>) ?? new List<BoardRow>();
            var last = (r0.Labels ?? "").Split('|').LastOrDefault() ?? "";
            var br = board.FirstOrDefault(x => (x.Labels ?? "").Split('|').Contains(last)); var top = board.Where(x => !x.Archived).OrderByDescending(x => x.Med).FirstOrDefault();
            string text;
            if (br == null || top == null) text = $"Newest test: {r0.Name}, {r0.Fps} fps.";
            else if (ReferenceEquals(br, top)) text = $"Newest test: {br.Name} ({br.Build}) is the best so far.";
            else
            {
                double gap = top.Med - br.Med; bool noise = gap < Math.Max(br.Noise, top.Noise);
                text = $"Newest test: {br.Name} ({br.Build}) got {br.Fps} fps, " + (noise ? $"as fast as the best ({top.Name}, {top.Build}) within the noise" : $"{gap:0.0} fps slower than the best ({top.Name}, {top.Build})");
                if (U.TryD(br.Low, out var l1) && U.TryD(top.Low, out var l2) && Math.Abs(l1 - l2) >= 1) text += l1 > l2 ? $", and steadier (1% low {br.Low} against {top.Low})." : $", and less steady (1% low {br.Low} against {top.Low}).";
                else text += ".";
            }
            say.Text = text; say.ToolTip = text;
        }

        // While a run is timed: its fps second by second so far, and the time left.
        void ShowLive()
        {
            var live = ui["NowLive"]; var cur = Runner.Current; var timed = cur == null ? null : Lab.R(cur + "-timed.txt");
            if (cur == null || !File.Exists(timed)) { live.Visibility = Visibility.Collapsed; return; }
            DateTime start = DateTime.MinValue; double secs = 30;
            foreach (var l in U.Lines(timed)) { if (l.StartsWith("start_utc=")) DateTime.TryParse(l.Substring(10), null, System.Globalization.DateTimeStyles.RoundtripKind, out start); if (l.StartsWith("seconds=")) U.TryD(l.Substring(8), out secs); }
            if (start == DateTime.MinValue) { live.Visibility = Visibility.Collapsed; return; }
            live.Visibility = Visibility.Visible;
            double left = (start.ToUniversalTime().AddSeconds(secs) - DateTime.UtcNow).TotalSeconds;
            TB("NowLeft").Text = left > 0 ? $"{Math.Ceiling(left):0} s left of {secs:0}" : "timed, finishing";
            // fps per second from PresentMon's frames so far
            var perSec = new List<double>();
            try
            {
                var f = Lab.R(cur + "-presentmon.csv");
                if (File.Exists(f))
                    using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var sr = new StreamReader(fs))
                    {
                        var head = (sr.ReadLine() ?? "").Trim('﻿').Split(','); int col = Array.IndexOf(head, "MsBetweenPresents"); string line; double t = 0; int n = 0;
                        while (col >= 0 && (line = sr.ReadLine()) != null)
                        {
                            var cc = line.Split(','); if (cc.Length <= col || !U.TryD(cc[col], out var ms) || ms <= 0) continue;
                            t += ms; n++; if (t >= 1000) { perSec.Add(n * 1000 / t); t = 0; n = 0; }
                        }
                    }
            }
            catch { }
            var cv = E<Canvas>("NowGraph"); cv.Children.Clear();
            TB("NowFps").Text = perSec.Count > 0 ? U.F(perSec[perSec.Count - 1], "0.0") + " fps" : "";
            double w = cv.ActualWidth, h = cv.ActualHeight; if (perSec.Count < 2 || w < 20 || h < 10) return;
            double hi = Math.Max(10, perSec.Max() * 1.15); int total = Math.Max(perSec.Count, (int)Math.Ceiling(secs));
            var pts = new PointCollection(); for (int i = 0; i < perSec.Count; i++) pts.Add(new Point(w * i / Math.Max(1, total - 1), h - h * perSec[i] / hi));
            var pl = new Polyline { Stroke = Brush("#FFA45C"), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, Points = pts };
            cv.Children.Add(pl);
        }

        // The settings that matter most, as the test asked for them and as the game's own log reports them.
        string checkFor;
        void FillSettingsCheck(BoardRow row)
        {
            var note = TB("CheckNote"); var table = E<ItemsControl>("CheckTable");
            if (row == null) { note.Text = "Mark a build A on the leaderboard (or run a test) to check its settings."; table.ItemsSource = null; E<ItemsControl>("PlayCheck").ItemsSource = null; TB("PlayCheckNote").Text = "Not tested yet: a benchmark of this build makes the check."; checkFor = null; return; }
            var label = (row.Labels ?? "").Split('|').Where(l => l != "" && !l.EndsWith("-warm")).LastOrDefault() ?? "";
            var dir = Path.Combine(Lab.Export, label == "" ? row.Key : Report.BuildName(label));   // (the results folder is named after the run, not the row: they differ for -roundN runs)
            // (this run's own log first: the newest log of the build can belong to another setup of it)
            var own = label == "" ? null : Report.RunDir(label); var runDir = own != null && File.Exists(Path.Combine(own, "game-log.txt")) ? own : Directory.Exists(dir) ? Directory.GetDirectories(dir).Where(d => File.Exists(Path.Combine(d, "game-log.txt"))).OrderByDescending(d => File.GetLastWriteTime(Path.Combine(d, "game-log.txt"))).FirstOrDefault() : null;
            var sw = Lab.R(label + "-switches.txt"); var key = label + "|" + runDir + "|" + (File.Exists(sw) ? File.GetLastWriteTimeUtc(sw).Ticks : 0);
            if (key == checkFor) return; checkFor = key;
            var asked = SettingsCheck.Asked(U.Lines(sw));
            var log = runDir == null ? new string[0] : File.ReadLines(Path.Combine(runDir, "game-log.txt")).Take(5000).ToArray();
            string val(List<string> a) => string.Join(" ", a.Select(l => l.Substring(l.IndexOf('=') + 1).Trim().ToLowerInvariant()));
            var rows = new List<CmpRow>();
            Action<string, string, string, Func<string, string, bool?>> add = (name, keyRx, said, judge) =>
            {
                var a = asked.Where(l => Regex.IsMatch(l.Split('=')[0], keyRx)).ToList(); string status, color;
                if (said == "") { status = a.Count > 0 ? "can't tell: not in the log" : "–"; color = a.Count > 0 ? "#FFB36B" : "#877D98"; }
                else
                {
                    var ok = judge(val(a), said.ToLowerInvariant());
                    if (ok == null) { status = a.Count > 0 ? "see the log" : "the build's default"; color = "#ADA4BC"; }
                    else { status = ok.Value ? "yes" : "NO: check the log"; color = ok.Value ? "#4FD1C5" : "#FF8A8A"; }
                }
                rows.Add(new CmpRow { Name = name, A = a.Count > 0 ? string.Join(", ", a) : "–", B = said == "" ? "–" : said, Diff = status, DiffColor = Brush(color) });
            };
            foreach (var c in CheckRule.All) add(c.Name, c.KeyRx, c.Find(log, val(asked.Where(l => Regex.IsMatch(l.Split('=')[0], c.KeyRx)).ToList())), c.Judge);
            table.ItemsSource = rows; E<ItemsControl>("PlayCheck").ItemsSource = rows; TB("PlayCheckNote").Text = runDir == null ? "No game log was kept for its newest test, so nothing can be checked." : "What its newest test asked for, and whether the game's own log shows it took effect. Hover a row for the log line.";
            note.Text = $"{Shown(row.Key)} ({row.Build}), its newest run" + (runDir == null ? ": no game log was kept for it, so nothing can be checked." : ". Mark another build A on the leaderboard to check that one instead.");
        }
    }
}
