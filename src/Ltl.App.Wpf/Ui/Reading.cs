// What the window shows, read in the background (BackgroundReads): the results and the builds on this PC. Its own thread asks,
// and makes the leaderboards and the BUILD menu from the finished answers.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Ltl
{
    public partial class MainUi
    {
        BackgroundReads readsOnce;
        internal BackgroundReads Reads => readsOnce ??= new BackgroundReads(a => { if (!win.Dispatcher.HasShutdownStarted) win.Dispatcher.BeginInvoke(a); });   // (the window closed during a read: its answer is dropped)

        // ---------------- the results ----------------
        // A run on the leaderboards or in the recent tests.
        class Row { public string Label, Mode, Build, Why, When, Pic, Method, Board, ToolSet = ""; public double Fps; public double? Low; public SpinKind Spin; public bool Ext, OffSpot; public DateTime Started; public (string Size, string Upscaler) Picture;
            // The test and the settings it ran with: only runs where both are the same tell that a build got slower. Null: a run that does not say.
            public string Test; }
        // The runs as last read, the results they were read from, and that no leaderboard was made of them yet; resultsIn: the first read is over (resultsWrong: why it failed).
        List<Row> runs; long runsStamp = long.MinValue; bool runsNew, resultsIn; string resultsWrong, boardsOf;
        // The first lists are in: until then nothing is said to be missing, and requests that pick from them wait.
        bool ListsIn => resultsIn && buildsIn;
        // A button that needs the lists, pressed in the first seconds after the start.
        bool StillReading(string title)
        {
            if (ListsIn) return false;
            Msg("The Test Lab is still reading your builds and results. Try again in a few seconds.", title); return true;
        }

        void ReadRunsLater(long stamp) => Reads.Ask("the results", ReadRuns, read =>
        {
            Timing($"the results read in the background: {read.Told}");
            runs = read.Rows; runsStamp = stamp; runsNew = resultsIn = runsRead = true; resultsWrong = null;
            lock (readAsked) readAsked.Clear();   // (new results: runs not read in full before may be now)
            runInfo = runs.GroupBy(r0 => r0.Label).ToDictionary(gr => gr.Key, gr => gr.Last()); Data.SetHandRepeats(read.Repeats);
            lock (startCache) foreach (var r in runs) if (r.Started != DateTime.MinValue) startCache[r.Label] = r.Started;   // (the progress chart asks for every run's)
            SafeRefresh();
        }, e => { resultsIn = true; resultsWrong = e.Message; ShowBuilds(); SafeRefresh(); });

        // Every counted run, and which of those named by hand are repeats of one setup. (Not on the window's thread: a run.json file for each run.)
        static (List<Row> Rows, Dictionary<string, string> Repeats, string Told) ReadRuns()
        {
            var took = System.Diagnostics.Stopwatch.StartNew(); using var kept = KeptReads.Start();
            Data.RenewIndex();
            var vis = new Dictionary<string, string>(); foreach (var v in U.Csv(Lab.R("visual.csv"))) vis[v.Get("label")] = v.Get("verdict");
            var rows = new List<Row>();
            foreach (var r in SavedResult.Ranked())
            {
                bool route = r.Flown;
                var boardName = !route ? r.Tools : !r.Tools.Contains(RunTools.GenFrames) ? Measurement.RouteBoard(r.Label, r.Tools) : null;
                bool external = r.Result.Contains("external:");
                bool offSpot = r.Result.Contains("deck was not recognised") || (external && !r.Result.Contains("from the deck") && Regex.IsMatch(r.Label, @"^xcl|-(warm|auto)$"));
                rows.Add(new Row { Label = r.Label, Started = r.Started, Board = boardName, ToolSet = r.Tools, Fps = r.Fps, Low = r.Low, Spin = r.Spin, Test = TestOf(r, boardName),
                    Method = r.Method, Mode = r.Mode, Build = r.Build, Picture = r.Picture, Why = r.Why, When = r.When, Ext = external, OffSpot = offSpot,
                    Pic = vis.TryGetValue(r.Label, out var pv) ? pv : null });
            }
            rows = InOrder(rows);
            // A test's purpose (its WHY line): "Repeat of x" is read through to x's own purpose; no "claude-" in it.
            var whyOf = new Dictionary<string, string>(); foreach (var r0 in rows) if (!string.IsNullOrEmpty(r0.Why)) whyOf[r0.Label] = r0.Why;
            Func<string, string> purpose = w0 =>
            {
                var w = w0 ?? "";
                for (int hop = 0; hop < 4; hop++) { var mr = Regex.Match(w, @"^\s*Repeat of (\S+?)[.,;:]?\s*$", RegexOptions.IgnoreCase); if (!mr.Success || !whyOf.TryGetValue(mr.Groups[1].Value, out var w2)) break; w = w2; }
                return Regex.Replace(w, @"\bclaude-", "").Trim();
            };
            foreach (var r0 in rows) r0.Why = purpose(r0.Why);
            // (repeats named by hand, "name-a", "name-b": one setup where all they ran with is the same. Only names with such a
            //  letter are read for it.)
            var archived = Data.ArchivedKept(); var hidden = new HashSet<string>(rows.Where(r => Data.ArchivedRun(r.Mode, r.Label, archived)).Select(r => r.Label));
            var lettered = rows.Where(r => Regex.IsMatch(r.Label, @"-[a-z](-r\d+|-round\d+)?$")).ToList();
            var repeats = Data.HandRepeats(lettered.GroupBy(r => Regex.Replace(r.Label, @"-[a-z](-r\d+|-round\d+)?$", "")).Where(g => g.Select(r => r.Label).Distinct().Count() > 1).SelectMany(g => g).Select(r =>
            {
                return new KeyValuePair<string, string>(r.Label, r.Test == null ? null : r.Build + "|" + r.Test);
            }), hidden.Contains);
            BuildVersion.ReadAhead(rows.Select(r => r.Build).Where(b => b != null));   // (the leaderboards ask which build is the newer one)
            return (rows, repeats, $"{took.ElapsedMilliseconds} ms, {rows.Count} runs, {kept.Opened} files opened, {kept.Unchanged} unchanged since the last time");
        }

        // The runs in the order they were made: one copied in later (from Linux) stands last in the list of results. One that does not say which day ("14:05" alone would be read as today) stays behind the one before it.
        static List<Row> InOrder(IEnumerable<Row> rows)
        {
            var at = DateTime.MinValue;
            return rows.Select(r => (Run: r, At: at = r.Started != DateTime.MinValue ? r.Started : Regex.IsMatch(r.When ?? "", @"\d{4}") && DateTime.TryParse(r.When, U.Inv, System.Globalization.DateTimeStyles.None, out var when) ? when : at)).OrderBy(r => r.At).Select(r => r.Run).ToList();
        }
        static string TestOf(SavedResult r, string board)
        {
            if (r.Work == null) return null; var set = Setups.SettingsOf(new Setup { Labels = r.Label }); if (set.Count == 0) return null;
            return string.Join("|", new[] { r.Mode, board, r.Tools, r.Method, r.Work }.Concat(set.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + "=" + k.Value)));
        }
        // A run clearly slower (3%, and more than its runs differ) than the best this build had before it in the same test at the same
        // settings: that best. Null: it is not, or there is no such earlier run. runs: in the order they were made.
        static double? SlowerThan(IEnumerable<Row> runs, Row run)
        {
            if (run.Board == null || run.Test == null) return null;
            var before = runs.TakeWhile(o => o.Label != run.Label).Where(o => o.Build == run.Build && o.Test == run.Test && o.Spin.Rules == run.Spin.Rules && o.Fps > 0 && !o.Label.EndsWith("-warm")).Select(o => o.Fps).ToList(); if (before.Count == 0) return null;
            double best = before.Max(), spread = before.Count > 1 ? (best - before.Min()) / 2 : best * 0.02;
            return run.Fps < best * 0.97 && best - run.Fps > spread ? best : null;
        }

        // The leaderboards and the recent tests, from the runs as last read.
        void MakeBoards(List<Row> rows, string chosenSet)
        {
            var idx = Data.Index(); Mark("  picture index");
            // One leaderboard per set of capture tools (captures cost frames: only like with like); the chosen one is shown.
            boardable = rows.Where(r => r.Board != null && (SingleTests || IsBenchmarkBoard(r.Board)) && !r.OffSpot && !Regex.IsMatch(r.Label, @"-warm\d*$|prewarm|profile|nsys") && !Regex.IsMatch(r.Why, "first play|first start")).ToList();
            // (the leaderboard of a route last looked at may have no run left: the flights from before 3.0.1 moved to "older runs", or its runs were removed)
            bool gone = IsFlightBoard(chosenSet) && chosenSet != NoBenchmark && !boardable.Any(r => r.Board == chosenSet);
            boardSets = boardable.Select(r => r.Board).Concat(new[] { RunTools.Plain, gone ? NoBenchmark : chosenSet }).Distinct().OrderBy(x => x == "" ? "" : "~" + x).ToList();
            // (the benchmark or a camera flight queued from Run a test: its route's leaderboard once its first run is on it)
            var nextRoute = Lab.Get("BoardRouteNext", "");
            if (nextRoute != "" && FlightBoardFor(nextRoute) is string nb) { Lab.Set("BoardRouteNext", ""); if (nb != chosenSet) win.Dispatcher.BeginInvoke(new Action(() => ShowBoard(nb))); }
            // (the first benchmark the same every run: its page takes those whose cars differed, OnBoard)
            else if (boardSets.FirstOrDefault(o => o != chosenSet && OnBoard(chosenSet, o) && HasRuns(o)) is string same) win.Dispatcher.BeginInvoke(new Action(() => ShowBoard(same)));
            else if (gone || (chosenSet == NoBenchmark && boardable.Any(r => IsBenchmarkBoard(r.Board)))) win.Dispatcher.BeginInvoke(new Action(() => ShowKind(IsBenchmarkBoard(chosenSet) || NewestSeparate == null)));
            // (a deck spin leaderboard without a run, while another one has some)
            else if (!IsFlightBoard(chosenSet) && !HasRuns(chosenSet) && boardable.Count > 0) win.Dispatcher.BeginInvoke(new Action(() => { if (BoardSet == chosenSet) ShowKind(NewestSeparate == null); }));
            // (a build shows its results of one length and version of the test and of one picture, for each system: the newest version's, and of that its
            //  newest test's. The others stand under its runs, not counted in its number. What a run doesn't say of its picture is taken to be as in the newest that does)
            var archived = Data.Archived(); var kinds = boardable.Where(r => OnBoard(r.Board, chosenSet) && !archived.Contains(r.Mode + "|" + Data.GroupKey(r.Label))).GroupBy(r => (r.Mode, r.Build, Linux: RunTools.OnLinux(r.ToolSet))).ToDictionary(g => g.Key, g =>
            {
                var spin = g.GroupBy(r => r.Spin.Age).MinBy(a => a.Key).Last().Spin; var like = g.Where(r => r.Spin == spin).ToList();
                return (Spin: spin, Size: like.LastOrDefault(r => r.Picture.Size != null)?.Picture.Size, Upscaler: like.LastOrDefault(r => r.Picture.Upscaler != null)?.Picture.Upscaler);
            });
            (string Size, string Upscaler) pictureOf(Row r) => kinds.TryGetValue((r.Mode, r.Build, RunTools.OnLinux(r.ToolSet)), out var k) ? (r.Picture.Size ?? k.Size, r.Picture.Upscaler ?? k.Upscaler) : r.Picture;
            var board = boardable.Where(r => OnBoard(r.Board, chosenSet))
                .GroupBy(r => r.Mode + "|" + Data.GroupKey(r.Label) + "|" + r.Spin + "|" + pictureOf(r) + "|" + RunTools.OnLinux(r.ToolSet) + "|" + r.Build)   // (runs of one name can be of two builds: another program, path tracing)
                .Select(g =>
                {
                    var lows = g.Where(x => x.Low != null).Select(x => x.Low.Value).ToList(); var methods = g.Select(x => x.Method).Distinct().ToList(); var first = g.First();
                    return new { Why = g.Select(x => x.Why ?? "").LastOrDefault(x => x != "") ?? "", Low = lows.Count > 0 ? Data.OfRuns(lows) : (double?)null, Method = methods.Count == 1 ? methods[0] : "mixed timers", first.Mode, first.ToolSet, first.Spin, Picture = pictureOf(first), Key = Data.GroupKey(first.Label), first.Build, Med = Data.OfRuns(g.Select(x => x.Fps)), Sd = Data.Sd(g.Select(x => x.Fps)), Fpss = g.Select(x => x.Fps).ToList(), N = g.Count(), first.Ext, Test = g.Select(x => x.Test).Distinct().Count() == 1 ? first.Test : null, Labels = g.Select(x => x.Label).ToList() };
                }).ToList();
            Mark("  board groups");
            // Noise: how much a setup's own runs differ; the usual of all setups stands in for one with a single run.
            var notes = Data.Notes(); var arch = archived;
            var sds = board.Where(b => b.Sd != null).Select(b => b.Sd.Value).ToList(); typicalNoise = sds.Count >= 3 ? Math.Max(0.2, U.Median(sds)) : 0.5;
            Func<string, string, string> noteOf = (m0, k0) => notes.TryGetValue(m0 + "|" + k0, out var nn) ? nn : "";
            foreach (var m in new[] { "S", "X" })
            {
                bool Aside(string build, SpinKind kind, (string Size, string Upscaler) picture, string tools) => kinds.TryGetValue((m, build, RunTools.OnLinux(tools)), out var now) && now != (kind, picture.Size, picture.Upscaler);
                otherLength[m] = board.Where(b => b.Mode == m && Aside(b.Build, b.Spin, b.Picture, b.ToolSet)).Select(b => new BoardRow { Key = b.Key, Mode = m, Build = b.Build, Tools = b.ToolSet, Spin = b.Spin, Size = b.Picture.Size, Upscaler = b.Picture.Upscaler, Labels = string.Join("|", b.Labels) }).ToList();
                var every = board.Where(b => b.Mode == m && !Aside(b.Build, b.Spin, b.Picture, b.ToolSet)).OrderBy(b => b.Spin.Age).ThenByDescending(b => b.Med).ToList();
                boardEvery[m] = every.Select(b => Tuple.Create(b.Build, b.Med, b.Test)).ToList();
                // (only the newest version of each build is shown, unless the switch above the leaderboard asks for all: an older one goes with the archived, kept, not deleted)
                var builds = every.Select(b => b.Build).Distinct().ToList(); var past = BuildVersion.Past(builds);
                var older = new HashSet<string>(every.Where(b => past.Contains(b.Build)).Select(b => b.Key));
                hasOlder[m] = every.Any(b => older.Contains(b.Key) && !arch.Contains(m + "|" + b.Key));
                var list = every.Where(b => !(arch.Contains(m + "|" + b.Key) || !OlderVersions && older.Contains(b.Key))).ToList();   // (all of them, whatever the search says: a build's average and place, its Play card and the agents' lists are made from these rows)
                int newest = list.Count == 0 ? 0 : list.Min(b => b.Spin.Age), i = 0; var items = list.Select(b =>
                {
                    var note = noteOf(m, b.Key);
                    return new BoardRow
                    {
                        Rank = b.Spin.Age > newest ? 0 : ++i, Older = b.Spin.Age > newest, Name = Shown(b.Key), Key = b.Key, Mode = m, Build = b.Build, Tools = b.ToolSet, Spin = b.Spin, Size = b.Picture.Size, Upscaler = b.Picture.Upscaler, Method = b.Method, Runs = b.N, Labels = string.Join("|", b.Labels), Note = note, Archived = arch.Contains(m + "|" + b.Key),
                        Fps = U.F(b.Med, "0.0"), Med = b.Med, Low = b.Low != null ? U.F(b.Low.Value, "0.0") : "-", Samples = b.Fpss.ToArray(), Noise = b.Sd ?? typicalNoise, NoiseKnown = b.Sd != null,
                        Picture = string.Join("|", b.Labels.Where(idx.ContainsKey).Reverse()),
                        Tip = $"{b.Key}\n{b.Build} · {b.N} run{(b.N != 1 ? "s" : "")}{(b.Method != "PresentMon" ? " · " + b.Method : "")}" + (b.Why != "" ? "\n" + b.Why : "") + (note != "" ? "\nNote: " + note : "") + (b.Sd != null ? $"\nIts runs differ by about ±{U.F(b.Sd.Value, "0.0")} fps" : "\nOne run: how much it varies is not known yet") + "\n\nClick: compare. Right-click: more."
                    };
                }).ToList();
                Mark("  board rows " + m);
                // Only when something changed: the rows marked A and B stay the ones on the board.
                if (Sig(items) != Sig(boards[m])) boards[m] = items;
            }
            // Recent tests: runs of one setup made in a row are one line.
            var groups = new List<List<Row>>();
            foreach (var r in rows.Skip(Math.Max(0, rows.Count - 120)))
            {
                if (groups.Count > 0 && groups[groups.Count - 1][0].Mode == r.Mode && groups[groups.Count - 1][0].Board == r.Board && groups[groups.Count - 1][0].Spin == r.Spin && groups[groups.Count - 1][0].Picture == r.Picture && groups[groups.Count - 1][0].Build == r.Build && RunTools.OnLinux(groups[groups.Count - 1][0].ToolSet) == RunTools.OnLinux(r.ToolSet) && Data.GroupKey(groups[groups.Count - 1][0].Label) == Data.GroupKey(r.Label)) groups[groups.Count - 1].Add(r);
                else groups.Add(new List<Row> { r });
            }
            recentTests = groups.Skip(Math.Max(0, groups.Count - 30)).Select(g =>
            {
                var r = g[g.Count - 1];
                return new RecentRow { Name = Shown(g.Count > 1 ? Data.GroupKey(r.Label) : r.Label), Mode = r.Mode, Fps = U.F(Data.OfRuns(g.Select(x => x.Fps)), "0.0"), Why = string.IsNullOrEmpty(r.Why) ? null : r.Why, Labels = string.Join("|", g.Select(x => x.Label)),
                    Dim = g.All(x => x.OffSpot) || Regex.IsMatch(r.Label, @"-warm\d*$|prewarm") ? 0.5 : 1 };
            }).Reverse().ToList();
            Mark("  recent");
            // New results: A, B and C in Compare follow their setups.
            for (int ci = 0; ci < 2; ci++) if (cmp[ci] != null) cmp[ci] = Ticked(AllRows().FirstOrDefault(x => Same(x, cmp[ci]))) ?? cmp[ci];
            if (cmpC != null) { var nc = AllRows().FirstOrDefault(x => Same(x, cmpC)); if (nc != null && !ReferenceEquals(nc, cmpC)) { cmpC = nc; benchSig = null; } }
            measured = rows.Count;
        }

        // ---------------- the builds ----------------
        List<KnownBuild> allBuilds;   // (every build the menu knows, also the folders it shows as one)
        string buildsStamp; bool buildsIn; DateTime buildsAt, arrivedAt;
        string buildsReadIn; int buildsWaiting; bool buildsAsked;   // (the test the builds were last read in; new ones still being copied; the refresh button was pressed)
        // (a build that is new here, or updated, has its settings read)
        static (List<KnownBuild> All, int Waiting) ReadBuilds(List<KnownBuild> listed) { if (Runner.Current == null) BuildIds.Settle(); var all = Data.WholeBuilds(Data.KnownBuilds(), listed, out var waiting); BuildSettings.Notice(all); return (all, waiting); }
        // The refresh button: every folder is looked through again, now.
        void LookForBuilds()
        {
            if (Testing) { buildsStamp = null; Toast("A test is running", "New builds show when it is over, so its fps are not disturbed", AccC, null); return; }
            Data.ForgetPrograms(); buildsStamp = null; buildsAsked = true; ReadBuildsLater();
        }
        static bool Testing => Runner.Current is string c && !c.StartsWith("add-");
        void ReadBuildsLater()
        {
            // (not while a test runs, looking through folders costs it frames; once as each test starts, its game is loading then)
            if (allBuilds != null && Testing && Runner.Current == buildsReadIn) return;
            // (read again only when a build folder, a build pack, what is known of a build or the results changed, another test started, or every 5 min)
            var bst = ""; try { bst = Directory.GetLastWriteTimeUtc(Lab.Builds).Ticks + "|" + Directory.GetLastWriteTimeUtc(Lab.R("launchers")).Ticks + "|" + resultsStamp + "|" + testSeen + "|" + Engine.PacksSeen; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            if (bst == buildsStamp && (DateTime.Now - buildsAt).TotalMinutes < 5)
            {
                // (a build still being unpacked into Builds shows within 10 s of its program being there)
                if (allBuilds == null || (DateTime.Now - arrivedAt).TotalSeconds < 10) return;
                arrivedAt = DateTime.Now; var listed = allBuilds; bool again = buildsWaiting > 0; Reads.Ask("a build just added", () => again || Data.BuildArrived(listed, Lab.Builds, DateTime.UtcNow), there => { if (there) { buildsStamp = null; ReadBuildsLater(); } }); return;
            }
            buildsStamp = bst; buildsAt = DateTime.Now; buildsReadIn = Runner.Current; var before = allBuilds;
            Reads.Ask("the builds", () => ReadBuilds(before), read =>
            {
                allBuilds = read.All; buildsWaiting = read.Waiting; buildsIn = true; ShowBuilds(); ShowBest();
                if (!buildsAsked) return; buildsAsked = false;   // (a new one says so itself: ToastTick)
                if (read.Waiting > 0) Toast("A build is still being copied", "It shows here by itself when that is done", AccC, null);
                else if (before != null && read.All.All(b => before.Any(o => o.Name == b.Name))) Toast("No new builds", $"{read.All.Count(b => !b.Source)} found", AccC, null);
            }, e => { buildsIn = true; buildsStamp = null; DrawError("the builds", e); });   // (asked again at the next refresh)
        }
        // The BUILD menu, from the builds and the leaderboards as last read. (It stays empty, "Reading your builds...", until both are in: a
        // build would show as not benchmarked before its results are there.)
        void ShowBuilds()
        {
            var box = E<ComboBox>("BuildBox"); if (allBuilds == null || !resultsIn) return;
            // One line per build: source trees left out, folders with the same clean name as one (the one with results, else a
            // launcher); by name, the newest version of a build first (KnownBuild.ByName).
            var fps = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in BoardRows().Where(r => !r.Archived && r.Build != null)) if (!fps.TryGetValue(r.Build, out var v) || r.Med > v) fps[r.Build] = r.Med;
            double best(KnownBuild b) => fps.TryGetValue(b.Name, out var v) ? v : fps.TryGetValue(b.Tested ?? "", out var w) ? w : 0;
            var builds = allBuilds.Where(b => !b.Source).GroupBy(b => U.PrettyFull(b.Name), StringComparer.OrdinalIgnoreCase)
                .Select(g => g.OrderByDescending(best).ThenBy(b => (b.Info ?? "").StartsWith("not benchmarked") ? 1 : 0).First()).ToList();
            foreach (var b in builds) b.New = best(b) <= 0;
            builds = KnownBuild.ByName(builds); var fastest = builds.OrderByDescending(best).FirstOrDefault();   // (picked until the person picks one)
            var sig = string.Join(";", builds.Select(b => b.Name + "|" + b.Dir + "|" + best(b)));
            int added = selectWhenAdded == null ? -1 : builds.FindIndex(b => b.Name == selectWhenAdded); if (added < 0 && selectWhenAdded != null && selectInside != null) added = builds.FindIndex(b => BuildSettings.Inside(b.Dir, selectInside)); if (added >= 0) { selectWhenAdded = null; start.Picked = builds[added].Name; }   // (on the first test's page too)
            if (box.Tag is string ts && ts == sig) { if (added >= 0) box.SelectedIndex = added; return; }   // (added again: it was in the list already)
            var had = box.SelectedItem as KnownBuild; var want = had != null ? had.Dir : U.First(Lab.R("selected-build.txt"));
            box.ItemsSource = builds; box.Tag = sig;
            int i = added >= 0 ? added : had == null ? -1 : builds.FindIndex(b => b.Dir == want && b.Name == had.Name);   // (a preset has the folder of its build)
            if (i < 0) i = builds.FindIndex(b => b.Dir == want);
            box.SelectedIndex = i >= 0 ? i : builds.IndexOf(fastest);
            ui["BtnPlay"].IsEnabled = builds.Count > 0;
        }

        // A build an agent named: from the list as last read, or, when it is not there (just added), from the builds read again. Its answer
        // is the request's line in the agent log, written later in the second case.
        string WithBuild(string name, string request, Func<KnownBuild, string> act)
        {
            var k = allBuilds?.FirstOrDefault(x => x.Name == name); if (k != null) return act(k);
            Reads.Ask($"the build of a request, {name}, {request}", Data.KnownBuilds, all => { string said; try { said = act(all.FirstOrDefault(x => x.Name == name)); } catch (Exception e) { said = "failed: " + e.Message; } U.Log(Lab.R("agent-log.txt"), $"{DateTime.Now:s} {request}: {said}"); });
            return "looking for the build: a line saying what came of it follows";
        }
    }
}
