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
    public class BuildCard
    {
        public string Build { get; set; } public bool Picked { get; set; } public BoardRow Row { get; set; } public string RankText { get; set; } public Brush RankColor { get; set; } public string Tests { get; set; }
        public string Title { get; set; } public string Version { get; set; } public string VersionLine => Version == "" ? " " : Version;
        public ImageSource Pic { get; set; } public Brush Placeholder { get; set; } public Brush RankBg { get; set; } public Brush RankFg { get; set; }
        public string MemLine { get; set; } public string Fps { get; set; } public string FpsUnit { get; set; } public string LowText { get; set; } public Brush FpsColor { get; set; } public string Tip { get; set; }
        public bool IsAdd { get; set; }
        public Visibility AddVis => IsAdd ? Visibility.Visible : Visibility.Collapsed; public Visibility CardVis => IsAdd ? Visibility.Collapsed : Visibility.Visible;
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
            var opts = new[] { new KeyValuePair<string, string>("fps", "Best fps"), new KeyValuePair<string, string>("name", "Name"), new KeyValuePair<string, string>("new", "Newest") };
            sort.ItemsSource = opts.Select(o => o.Value).ToList();
            libSort = Lab.Get("LibSort", "fps"); sort.SelectedIndex = Math.Max(0, Array.FindIndex(opts, o => o.Key == libSort));
            sort.SelectionChanged += (s, e) => { libSort = opts[Math.Max(0, sort.SelectedIndex)].Key; Lab.Set("LibSort", libSort); cardsSig = null; Refresh(); };
            ((Button)win.FindName("LibAdd")).Click += (s, e) => AddBuildDialog();
            var host = (FrameworkElement)win.FindName("DropHost");
            Func<DragEventArgs, string> what = e =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] f && f.Length == 1)
                    return Directory.Exists(f[0]) || Regex.IsMatch(f[0], @"\.(zip|exe)$", RegexOptions.IgnoreCase) ? f[0] : null;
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
            WirePlaySettings(); WireBench(); WireCardLift(); WireSwitcher(); WirePad();
            // the hero's rounded corners clip its picture
            var hero = E<Grid>("PlayHero"); hero.SizeChanged += (s, e) => hero.Clip = new RectangleGeometry(new Rect(0, 0, hero.ActualWidth, hero.ActualHeight), 12, 12);
            // A double-click on a card plays that build; a click picks it (the big panel on the left shows it).
            ui["BuildCards"].PreviewMouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount != 2) return; var card = Up<Border>(e.OriginalSource as DependencyObject, x => x.Tag is string); if (card == null) return;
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
                e.Handled = true; var m = BuildMenu((string)card.Tag, null); m.PlacementTarget = card; m.Placement = PlacementMode.MousePoint; m.IsOpen = true;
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
        static T Up<T>(DependencyObject d, Func<T, bool> ok = null) where T : DependencyObject
        {
            while (d != null && !(d is T t && (ok == null || ok(t)))) d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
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
            FillBuildCards(rows); Mark(" cards");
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
            ui["BenchBar"].Visibility = ui["BenchView"].Visibility = playMode ? Visibility.Collapsed : Visibility.Visible;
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
            if (!playPicked || playPick == null || (!live.Any(r => r.Build == playPick) && FindBuild(playPick) == null))
                playPick = live.OrderByDescending(r => r.Med).FirstOrDefault()?.Build ?? (E<ComboBox>("BuildBox").SelectedItem as KnownBuild)?.Name;
            Mark("   pick"); var k = playPick == null ? null : FindBuild(playPick); Mark("   find build");
            // (the BUILD menu shows the build the panel shows, also before a card is clicked)
            if (playMode && !playPicked && k != null && !ReferenceEquals(E<ComboBox>("BuildBox").SelectedItem, k)) E<ComboBox>("BuildBox").SelectedItem = k;
            Mark("   menu"); var mine = live.Where(r => r.Build == playPick).OrderByDescending(r => r.Med).FirstOrDefault();
            var ranked = live.GroupBy(r => r.Build).Select(g => g.Max(r => r.Med)).OrderByDescending(v => v).ToList();
            var pretty = U.Pretty(playPick ?? "");
            bool loading = E<ComboBox>("BuildBox").ItemsSource == null;   // (the first seconds after start: the builds are being read)
            TB("PlayName").Text = playPick == null ? (loading ? "Reading your builds..." : "No build yet") : pretty[0]; TB("PlayName").ToolTip = playPick;
            ui["PlayVerChip"].Visibility = Visibility.Collapsed;   // (the version sits right after the name, smaller)
            if (pretty[1] != "") { var nm = TB("PlayName"); nm.Inlines.Clear(); nm.Inlines.Add(new System.Windows.Documents.Run(pretty[0])); nm.Inlines.Add(new System.Windows.Documents.Run("   " + pretty[1]) { FontSize = 20, FontWeight = FontWeights.Normal, Foreground = Brush("#B5ACC4") }); }
            // one line: its fps big, its 1% low, its place among the builds
            var stat = TB("PlayStat"); stat.Inlines.Clear();
            if (mine != null)
            {
                var fr = new System.Windows.Documents.Run(mine.Fps) { FontSize = 32, FontWeight = FontWeights.SemiBold, Foreground = Brush("#FFA45C") }; stat.Inlines.Add(fr);
                if (countedPick != playPick + mine.Fps && U.TryD(mine.Fps, out var fv)) { countedPick = playPick + mine.Fps; CountUp(fr, fv, "0.0"); }
                stat.Inlines.Add(new System.Windows.Documents.Run(" fps") { FontSize = 13, Foreground = Brush("#D9D2E2") });
                stat.Inlines.Add(new System.Windows.Documents.Run($"     1% low {mine.Low}     #{ranked.IndexOf(mine.Med) + 1} of {ranked.Count} on Series {m}") { FontSize = 13, Foreground = Brush("#D9D2E2") });
            }
            var info = playPick == null ? (loading ? "" : "Add one from a link, a folder or an exe.") : mine == null ? $"Not benchmarked on Series {m} yet: Benchmark mode tests it." : "";
            if (playPick != null && k == null) info += (info == "" ? "" : " ") + "It isn't among the builds on this PC, so Play can't start it.";
            TB("PlayInfo").Text = info; ui["PlayInfo"].Visibility = info == "" ? Visibility.Collapsed : Visibility.Visible;
            TB("PlayBigText").Text = playPick == null ? "Add a build" : "Play " + pretty[0];
            // the picture: the newest deck picture of any of its runs, else its own colours with its name
            Mark("   text"); var nd = NewestDeck(live.Where(r => r.Build == playPick)); Mark("   newest deck"); var pic = E<Image>("PlayPic"); var th = BigPic(nd); if (!ReferenceEquals(pic.Source, th)) pic.Source = th;
            ((Border)ui["PlayNoPic"]).Background = Placeholder(playPick ?? ""); TB("PlayPhTitle").Text = pretty[0]; TB("PlayPhVer").Text = pretty[1];
            var cur = Runner.Current; ui["PlayRunningBox"].Visibility = cur != null ? Visibility.Visible : Visibility.Collapsed;
            if (cur != null) TB("PlayRunning").Text = $"A test is running ({Shown(cur)}). Play waits until it is done; Benchmark shows how it is going.";
            ui["PlayBig"].IsEnabled = k != null || (playPick == null && !loading);   // (no build yet: the button adds one)
            Mark("  play hero"); FillPlayMore(k, playPick); Mark("  play extras");
            try { FillPlaySettings(playPick, k, mine); } catch { }
            Mark("  play settings");
            return mine;
        }

        string cardsSig; string libSort = "fps";
        void FillBuildCards(List<BoardRow> rows)
        {
            var groups = rows.Where(r => !r.Archived).GroupBy(r => r.Build).Select(g => new { Build = g.Key, Best = g.OrderByDescending(r => r.Med).First(), N = g.Sum(r => r.Runs), Newest = g.Max(r => (r.Labels ?? "").Split('|').Where(l => l != "").Select(FileTime).DefaultIfEmpty(DateTime.MinValue).Max()) }).OrderByDescending(x => x.Best.Med).ToList();
            Mark("   card groups"); var rank = groups.Select((g, n) => new { g.Build, n }).ToDictionary(x => x.Build, x => x.n + 1);
            var pins = Pins(); if (libSort == "name") groups = groups.OrderBy(g => U.Pretty(g.Build)[0], StringComparer.OrdinalIgnoreCase).ToList(); else if (libSort == "new") groups = groups.OrderByDescending(g => g.Newest).ToList();
            groups = groups.Where(g => pins.Contains(g.Build)).Concat(groups.Where(g => !pins.Contains(g.Build))).ToList();
            // builds added but never benchmarked: a card each too, after the others (else a new user's builds are nowhere in Play)
            var fresh = ((E<ComboBox>("BuildBox").ItemsSource as IEnumerable<KnownBuild>) ?? new List<KnownBuild>()).Where(b => b.New && !groups.Any(g => g.Build == b.Name || g.Build == U.BuildName(b.Dir))).ToList();
            int shown = groups.Count + fresh.Count;
            if (win.FindName("LibCount") is TextBlock lc) lc.Text = E<ComboBox>("BuildBox").ItemsSource == null && shown == 0 ? "reading builds..." : shown + (shown == 1 ? " build" : " builds");
            var sig = libSort + ";" + string.Join(",", pins) + ";" + playPick + ";" + string.Join(";", groups.Select(g => g.Build + "|" + g.Best.Key + "|" + g.Best.Fps + "|" + g.N)) + ";" + string.Join(";", fresh.Select(b => b.Name)) + ";" + (E<ComboBox>("BuildBox").ItemsSource == null);
            Mark("   card sig"); if (sig == cardsSig) return; cardsSig = sig;
            int i = 0; var all = rows.Where(r => !r.Archived).ToList();
            E<ItemsControl>("BuildCards").ItemsSource = groups.Select(g =>
            {
                i = rank[g.Build]; var p = U.Pretty(g.Build); bool medal = i <= 3;
                return new BuildCard
                {
                    Build = g.Build, Row = g.Best, Picked = g.Build == playPick, Title = (pins.Contains(g.Build) ? "\u2605 " : "") + p[0], Version = p[1],
                    Pic = BigPic(NewestDeck(all.Where(r => r.Build == g.Build))), Placeholder = Placeholder(g.Build),
                    RankText = "#" + i, RankBg = Brush(i == 1 ? "#FFD24A" : i == 2 ? "#D5D8E0" : i == 3 ? "#CD8A4B" : "#B3120F18"), RankFg = Brush(medal ? "#17141E" : "#EEE8F2"),
                    Fps = g.Best.Fps, FpsUnit = " fps", LowText = "   1% low " + g.Best.Low, FpsColor = Brush(i == 1 ? "#FFA45C" : "#EEE8F2"),
                    MemLine = MemLineOf(g.Best), Tip = $"{g.Build}\n{g.N} run{(g.N == 1 ? "" : "s")}, best: {g.Best.Name}\nClick to pick, double-click to play",
                };
            }).Concat(fresh.Select(b =>
            {
                var p = U.Pretty(b.Name);
                return new BuildCard
                {
                    Build = b.Name, Picked = b.Name == playPick, Title = p[0], Version = p[1], Placeholder = Placeholder(b.Name),
                    RankText = "new", RankBg = Brush("#B3120F18"), RankFg = Brush("#EEE8F2"), Fps = "", FpsUnit = "", LowText = "not benchmarked yet", FpsColor = Brush("#EEE8F2"),
                    MemLine = "", Tip = $"{b.Name}\nNot benchmarked yet\nClick to pick, double-click to play",
                };
            })).Concat(shown == 0 && E<ComboBox>("BuildBox").ItemsSource != null ? new[] { new BuildCard { IsAdd = true } } : new BuildCard[0]).ToList();
            Mark("   card items");
            LayoutCards();
        }

        // The cards fill the library: the fewest columns (so the biggest cards) that still fit without scrolling, at least 2.
        void LayoutCards()
        {
            var sv = E<ScrollViewer>("CardsScroll"); var ic = E<ItemsControl>("BuildCards"); int n = (ic.ItemsSource as System.Collections.ICollection)?.Count ?? 0;
            double w = sv.ActualWidth - 2, h = sv.ActualHeight; if (w < 100 || n == 0) return;
            int cols = Math.Max(2, (int)(w / 360)), most = Math.Max(cols, (int)(w / 200));
            for (; cols < most; cols++)
            {
                double cw = w / cols, cardH = (cw - 28) * 9 / 16 + 108;   // (margins, border and padding 28; the text under the picture 108 with margins)
                if (Math.Ceiling(n / (double)cols) * cardH <= h * 1.03) break;
            }
            if (!Equals(ic.Tag, cols)) ic.Tag = cols;
        }

        // The newest deck picture of a build's runs (any of them, not only its best), big enough for a card; cached.
        // Deck pictures not found yet are looked for one at a time on one worker (finding one can mean looking at each of a
        // run's screenshots); the cards are filled again when the line is empty. True: being looked for now.
        static readonly HashSet<string> deckAsked = new HashSet<string>(); static readonly Queue<string> deckLine = new Queue<string>(); static bool deckWorking;
        static bool DeckLater(string label)
        {
            lock (deckAsked)
            {
                if (deckAsked.Contains(label)) return deckLine.Contains(label) || deckWorking && !Data.PictureKnown(label) && deckNow == label;
                deckAsked.Add(label); deckLine.Enqueue(label); if (deckWorking) return true; deckWorking = true;
            }
            System.Threading.Tasks.Task.Run(() =>
            {
                while (true)
                {
                    string l; lock (deckAsked) { if (deckLine.Count == 0) { deckWorking = false; deckNow = null; break; } l = deckNow = deckLine.Dequeue(); }
                    try { Data.Picture(l); } catch { }
                }
                Application.Current?.Dispatcher.BeginInvoke(new Action(() => picsReady?.Invoke()), System.Windows.Threading.DispatcherPriority.Background);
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
                    if (!Data.PictureKnown(l) && DeckLater(l)) continue;
                    var p = Data.Picture(l); var f = p == "" ? null : new FileInfo(p);
                    if (f != null && f.Exists && f.LastWriteTimeUtc > when) { when = f.LastWriteTimeUtc; best = f.FullName; }
                }
            }
            catch { }
            return best;
        }
        // A card's memory line reads each timed run's pc-activity.csv (big): on a worker, the cards filled again when read
        readonly HashSet<string> memAsked = new HashSet<string>(); int memPending;
        string MemLineOf(BoardRow r)
        {
            var want = Timed(r).Where(l => !string.IsNullOrEmpty(l)).ToList(); bool have; lock (memCache) have = want.All(memCache.ContainsKey);
            if (!have)
            {
                var ask = want.Where(memAsked.Add).ToList();
                if (ask.Count > 0)
                {
                    System.Threading.Interlocked.Increment(ref memPending);
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        foreach (var l in ask) try { MemOf(l); } catch { }
                        // (the cards filled again once, when every card's memory is read)
                        if (System.Threading.Interlocked.Decrement(ref memPending) == 0) win.Dispatcher.BeginInvoke(new Action(() => { cardsSig = null; ShowBest(); }), System.Windows.Threading.DispatcherPriority.Background);
                    });
                }
                return "";
            }
            var m = SetupMem(r); return m.Item1 == null && m.Item2 == null ? "" : (m.Item1 != null ? G(m.Item1) + " GB RAM" : "") + (m.Item1 != null && m.Item2 != null ? " · " : "") + (m.Item2 != null ? G(m.Item2) + " GB VRAM" : ""); }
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
                if (last) Application.Current?.Dispatcher.BeginInvoke(new Action(() => picsReady?.Invoke()), System.Windows.Threading.DispatcherPriority.Background);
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
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            g.GradientStops.Add(new GradientStop(Hsl(hue, 0.55, 0.34), 0)); g.GradientStops.Add(new GradientStop(Hsl(hue + 35, 0.6, 0.16), 0.7)); g.GradientStops.Add(new GradientStop(Hsl(hue + 50, 0.6, 0.11), 1));
            g.Freeze(); return placeholders[key] = g;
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
            var own = label == "" ? null : RunDir(label); var runDir = own != null && File.Exists(Path.Combine(own, "game-log.txt")) ? own : Directory.Exists(dir) ? Directory.GetDirectories(dir).Where(d => File.Exists(Path.Combine(d, "game-log.txt"))).OrderByDescending(d => File.GetLastWriteTime(Path.Combine(d, "game-log.txt"))).FirstOrDefault() : null;
            var sw = Lab.R(label + "-switches.txt"); var key = label + "|" + runDir + "|" + (File.Exists(sw) ? File.GetLastWriteTimeUtc(sw).Ticks : 0);
            if (key == checkFor) return; checkFor = key;
            var asked = U.Lines(sw).Select(l => Regex.Replace(l.Trim('﻿').Trim(), @"\s*\(from its launcher\)\s*$", "")).Where(l => Regex.IsMatch(l, @"^[A-Z0-9_]+=") && !Regex.IsMatch(l, @"^[A-Z0-9_]*(PATH|DIR|FILE|HOME)=|=[A-Za-z]:\\")).ToList();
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
            foreach (var c in CheckRule.All) add(c.Name, c.KeyRx, c.Find(log), c.Judge);
            table.ItemsSource = rows; E<ItemsControl>("PlayCheck").ItemsSource = rows; TB("PlayCheckNote").Text = runDir == null ? "No game log was kept for its newest test, so nothing can be checked." : "What its newest test asked for, and whether the game's own log shows it took effect. Hover a row for the log line.";
            note.Text = $"{Shown(row.Key)} ({row.Build}), its newest run" + (runDir == null ? ": no game log was kept for it, so nothing can be checked." : ". Mark another build A on the leaderboard to check that one instead.");
        }
    }
}
