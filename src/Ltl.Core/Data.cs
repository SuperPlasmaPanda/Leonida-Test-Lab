// What the window and the agent read about runs: their settings, pictures, PresentMon numbers,
// frames, and the builds tested before.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public class RunInfo { public string Mode = "X", Build = "", Why = ""; }
    public class RunFrames { public double[] Ms; public string Label; public Dictionary<string, object> Stats; public double? Ram; internal List<object> Places => SavedResult.PlacesOf(Label); }

    public static class Data
    {
        static readonly Dictionary<string, RunInfo> infoCache = new Dictionary<string, RunInfo>();
        public static RunInfo Info(string label)
        {
            lock (infoCache) if (infoCache.TryGetValue(label, out var c)) return c;
            var r = new RunInfo(); var f = Lab.R(label + "-switches.txt");
            if (File.Exists(f))
            {
                foreach (var l in U.Lines(f))
                {
                    var t = l.Trim('﻿').Trim();
                    if (t.StartsWith("ARGS=")) r.Mode = t.Contains("series-s") ? "S" : "X";
                    else if (t.StartsWith("REPO=")) r.Build = U.BuildName(t.Substring(5));
                    else if (t.StartsWith("WHY=") && r.Why == "") r.Why = t.Substring(4);
                }
                lock (infoCache) infoCache[label] = r;
            }
            return r;
        }

        // A run's graphics card readings (nvidia-smi's columns, any maker: Gpu.cs): <run>-gpu.csv, or nvidia.csv in runs made before.
        public static string CardCsv(string label, string dir = null)
        {
            foreach (var p in new[] { Lab.R(label + "-gpu.csv"), dir == null ? null : Path.Combine(dir, "gpu.csv"), Lab.R(label + "-nvidia.csv"), dir == null ? null : Path.Combine(dir, "nvidia.csv") })
                if (p != null && File.Exists(p)) return p;
            return Lab.R(label + "-gpu.csv");
        }
        public static string CardCsvIn(string dir) { var g = Path.Combine(dir, "gpu.csv"); return File.Exists(g) ? g : Path.Combine(dir, "nvidia.csv"); }
        // A run is over when its last status is its result: not a phase of a run going on ("Flight done: PresentMon finishing
        // (96%, 04:10)"), not one that waits, nor one whose report is still to be written.
        public static bool Done(string label) => label != Runner.Current && Over(U.Read(Lab.R(label + "-status.txt")));
        internal static bool Over(string status)
        {
            var s = (status ?? "").Trim();
            return s != "" && !s.StartsWith("waiting") && !s.StartsWith("Report pending") && !Going(s);
        }
        // A test's status while it goes on ends in how far it is and how long it took: "(85%, 05:00)", over an hour "(85%, 75:12)" and "(85%, 125:00)" (Runner.Minutes).
        public static bool Going(string status) => Regex.IsMatch(status ?? "", @"\(\d+%, \d+:\d\d\)$");

        // What was read of a run is kept until the Lab closes. A run done again under its name has new files: when a try starts
        // (the earlier one's files are deleted) and when it ends, all that was kept of it is dropped, here and in the window.
        public static Action<string> Forgotten;
        internal static void Forget(string label)
        {
            lock (infoCache) infoCache.Remove(label);
            lock (frameCache) frameCache.Remove(label);
            lock (picCache) { picCache.Remove(label); picSoft.Remove(label); }
            lock (pmGate)
            {
                pmCache?.Remove(label);
                // (a line with the name alone: what stands before it is no longer the run's)
                try { var cf = Lab.R("pm-cache.csv"); if (U.Lines(cf).LastOrDefault(l => l == label || l.StartsWith(label + ",", StringComparison.Ordinal)) is { } last && last != label) U.Append(cf, label); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            }
            lock (DeepView.deepCache) DeepView.deepCache.Remove(label);
            RunTools.Forget(label); SavedResult.Forget(label);
            Forgotten?.Invoke(label);
        }

        // Pictures by run name (rebuilt on every refresh).
        static Dictionary<string, List<FileInfo>> imgIndex;
        public static void ResetIndex() { imgIndex = null; }
        public static void RenewIndex() => imgIndex = ReadIndex();   // (read first, then put in its place: whoever asks meanwhile has the one before)
        public static Dictionary<string, List<FileInfo>> Index() => imgIndex ?? (imgIndex = ReadIndex());   // (read once)
        static Dictionary<string, List<FileInfo>> ReadIndex()
        {
            var d = new Dictionary<string, List<FileInfo>>();
            try
            {
                foreach (var f in Directory.EnumerateFiles(Lab.Results))
                {
                    var m = Regex.Match(Path.GetFileName(f), @"^(.+)-(shot-[a-z0-9]+\.jpg|burst-\d+\.jpg|shot-game\.png|deck\.jpg)$");
                    if (!m.Success) continue;
                    if (!d.TryGetValue(m.Groups[1].Value, out var l)) d[m.Groups[1].Value] = l = new List<FileInfo>();
                    l.Add(new FileInfo(f));
                }
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return d;
        }

        static volatile bool deckLoaded; static bool deckOk; static readonly object deckGate = new object();
        public static bool DeckOk()
        {
            if (deckLoaded) return deckOk;
            lock (deckGate)   // (read once, and nobody gets an answer before it is read: the window, its workers and the runner all ask)
            {
                if (deckLoaded) return deckOk;
                try
                {
                    var dir = Path.Combine(Lab.AppDir, "Deck"); if (!Directory.Exists(dir)) return false;   // (a Lab opened for the first time has yet to write them: asked again)
                    if (Directory.Exists(dir))
                    {
                        foreach (var f in Directory.GetFiles(dir, "deck-*.jpg")) { try { LabDeck.AddReference(f); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }   // (one unreadable picture leaves the others)
                    }
                    deckOk = LabDeck.References > 0;
                }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                deckLoaded = true;
                return deckOk;
            }
        }

        // The benchmark's spot: <label>-deck.jpg; for older runs, the last of the first stretch of
        // pictures recognised as the deck. None: no picture (rather than a wrong one).
        // (a finished run's choice is kept in Results\Internal\pic-cache.txt, label|path, so a start looks at no screenshots)
        static volatile Dictionary<string, string> picCacheD; static readonly object picCacheGate = new object();
        static Dictionary<string, string> picCache
        {
            get
            {
                if (picCacheD != null) return picCacheD;
                lock (picCacheGate)   // (read once: the window and the picture worker can both ask first)
                {
                    if (picCacheD != null) return picCacheD;
                    var d = new Dictionary<string, string>();
                    try { foreach (var l in File.ReadAllLines(Lab.R("pic-cache.txt"))) { int i = l.IndexOf('|'); if (i > 0 && (l.Length == i + 1 || File.Exists(l.Substring(i + 1)))) d[l.Substring(0, i)] = l.Substring(i + 1); } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    return picCacheD = d;
                }
            }
        }
        static readonly Dictionary<string, Tuple<string, string>> picSoft = new Dictionary<string, Tuple<string, string>>();
        public static bool PictureKnown(string label) { lock (picCache) return picCache.ContainsKey(label) || picSoft.TryGetValue(label, out var soft) && soft.Item1 == PicturesNow(label, out _); }
        // Which pictures a run has now. (None is an answer too: a run just started has none, and the page that shows it asked again at once, some 280 times a second, all through its test)
        static string PicturesNow(string label, out List<FileInfo> files)
        {
            if (!Index().TryGetValue(label, out files)) files = new List<FileInfo>();
            return files.Count + "|" + (files.Count == 0 ? 0 : files.Max(x => x.LastWriteTimeUtc.Ticks));
        }
        public static string Picture(string label)
        {
            lock (picCache) if (picCache.TryGetValue(label, out var c)) return c;
            // (a run not done is kept in memory only, for as long as its pictures are the same ones: looked at again when one is added)
            var mark = PicturesNow(label, out var files);
            lock (picCache) if (picSoft.TryGetValue(label, out var soft) && soft.Item1 == mark) return soft.Item2;
            string best = "";
            var deck = files.FirstOrDefault(f => f.Name == label + "-deck.jpg");
            if (deck != null) best = deck.FullName;
            else if (DeckOk())
            {
                bool inRun = false;
                foreach (var f in files.Where(f => Regex.IsMatch(f.Name, @"shot-[a-z0-9]+\.jpg$|burst-\d+\.jpg$") && !f.Name.Contains("shot-busy")).OrderBy(f => f.LastWriteTime))
                {
                    bool isDeck = false; try { isDeck = LabDeck.IsDeck(f.FullName, ShotCrop.TopOf(f.FullName)); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    if (isDeck) { best = f.FullName; inRun = true; } else if (inRun) break;
                }
            }
            // (a run timed in the world, not on the deck, has no deck picture: its last picture of the game is used, the end's first)
            // (a run never timed keeps none: its last picture would be a loading or menu screen)
            if (best == "" && File.Exists(Lab.R(label + "-timed.txt"))) best = files.Where(f => f.Name == label + "-shot-end.jpg").Concat(files.Where(f => Regex.IsMatch(f.Name, @"-shot-t\d+\.jpg$")).OrderByDescending(f => f.Name)).Select(f => f.FullName).FirstOrDefault() ?? "";
            if (Done(label)) lock (picCache) { picCache[label] = best; try { File.AppendAllText(Lab.R("pic-cache.txt"), label + "|" + best + "\r\n"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
            else lock (picCache) picSoft[label] = Tuple.Create(mark, best);
            return best;
        }

        // PresentMon's median fps and 1% low for a run (cached in pm-cache.csv once it is over).
        static Dictionary<string, double[]> pmCache; static readonly object pmGate = new object();   // (the window, its workers and the runner all ask)
        public static double[] PmStats(string label)
        {
            var cf = Lab.R("pm-cache.csv");
            lock (pmGate)
            {
                if (pmCache == null)
                {
                    var kept = new Dictionary<string, double[]>();
                    foreach (var l in U.Lines(cf)) { var p = l.Split(','); if (p.Length == 1) kept.Remove(p[0]); if (p.Length == 3) kept[p[0]] = p[1] != "" ? new[] { U.D(p[1]), U.D(p[2]) } : null; }
                    pmCache = kept;
                }
                if (pmCache.TryGetValue(label, out var c)) return c;
            }
            double[] r = null; var f = Lab.R(label + "-presentmon.csv");
            if (File.Exists(f))
            {
                try
                {
                    using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var sr = new StreamReader(fs))
                    {
                        var head = (sr.ReadLine() ?? "").Trim('﻿').Split(','); int col = Array.IndexOf(head, "MsBetweenPresents");
                        var ms = new List<double>(); string line;
                        while (col >= 0 && (line = sr.ReadLine()) != null) { var cc = line.Split(','); if (cc.Length > col && U.TryD(cc[col], out var v) && v > 0) ms.Add(v); }
                        if (ms.Count >= 30) { ms.Sort(); r = new[] { 1000 / ms[ms.Count / 2], 1000 / ms[Math.Min(ms.Count - 1, (int)(ms.Count * 0.99))] }; }
                    }
                }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            }
            if (Done(label))
            {
                lock (pmGate) pmCache[label] = r;
                U.Append(cf, label + "," + (r != null ? U.F(r[0], "0.00") : "") + "," + (r != null ? U.F(r[1], "0.00") : ""));
            }
            return r;
        }

        // Set by the window: true when a run's files would be read on its own thread, which the window then reads in the
        // background instead (a whole PresentMon file or game log per run would hold the window for seconds).
        public static Func<string, bool> Defer;
        static readonly Dictionary<string, RunFrames> frameCache = new Dictionary<string, RunFrames>();
        public static RunFrames FramesOf(string label)
        {
            if (string.IsNullOrEmpty(label)) return null;   // (no run picked yet: a Lab with no results)
            lock (frameCache) if (frameCache.TryGetValue(label, out var c)) return c; if (Data.Defer?.Invoke(label) == true) return null;
            RunFrames r = null; var pm = Lab.R(label + "-presentmon.csv");
            var t = PmTable.Load(pm);
            if (t != null && t.Count >= 30)
            {
                var times = t.Times();
                var ms = Enumerable.Range(0, t.Count).Select(i => t.N(i, "MsBetweenPresents") ?? 0).Where(v => v > 0).ToArray();
                var tel = Telemetry.Load(Lab.R(label + "-telemetry.csv"), CardCsv(label));
                var ram = tel.T.Select(x => U.TryD(x.Get("game_ram_mb"), out var d) ? d : (double?)null).Where(x => x != null).Select(x => x.Value).OrderBy(x => x).ToArray();
                r = new RunFrames { Ms = ms, Label = label, Stats = SavedResult.StatsFor(label, () => Frames.Stats(t)), Ram = Frames.Pct(ram, 0.5) };
            }
            if (r != null || Done(label)) lock (frameCache) frameCache[label] = r;
            return r;
        }

        // Notes on setups (Results\Internal\notes.txt: "mode|setup<tab>note") and the archived ones (archived.txt: "mode|setup").
        // Both are kept under the runs' own names ("name-a", "name-b"), never under the name of the row such repeats share
        // (HandRepeats): that name comes and goes with the runs there are. What a row has is worked out from its runs: archived
        // when all of them are, its note theirs. (3.0.0 looked for the row's name alone, so archived runs came back and notes
        // were gone; what it wrote under a row's name still counts.)
        static Dictionary<string, string> NotesKept()
        {
            var d = new Dictionary<string, string>();
            foreach (var l in U.Lines(Lab.R("notes.txt"))) { var i = l.IndexOf('\t'); if (i > 0 && l.Substring(i + 1).Trim() != "") d[l.Substring(0, i)] = l.Substring(i + 1).Trim(); }
            return d;
        }
        public static Dictionary<string, string> Notes()
        {
            var d = NotesKept();
            foreach (var row in Rows()) foreach (var mode in new[] { "X", "S" })
            {
                var said = row.Where(k => d.ContainsKey(mode + "|" + k)).Select(k => d[mode + "|" + k]).Distinct().ToList();
                if (said.Count > 0 && !d.ContainsKey(mode + "|" + row.Key)) d[mode + "|" + row.Key] = string.Join("; ", said);
            }
            return d;
        }
        public static string Note(string mode, string key) => Notes().TryGetValue(mode + "|" + key, out var n) ? n : "";
        // One writer of the notes, the archive and the hidden builds at a time, the window's or an agent's: each reads the file, changes it and
        // writes it back. (a file that is there but cannot be read is not written over: IOException, tried again)
        internal static void Alone(string file, Action change)
        {
            var f = Lab.R(file);
            for (int i = 0; ; i++)
                try
                {
                    using (new FileStream(f + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)) { if (File.Exists(f)) using (File.Open(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { } change(); return; }
                }
                catch (IOException) when (i < 50) { System.Threading.Thread.Sleep(50); }
        }
        public static void SetNote(string mode, string key, string note) => Alone("notes.txt", () =>
        {
            var d = NotesKept(); note = (note ?? "").Replace("\r", " ").Replace("\n", " ").Replace("\t", " ").Trim();
            d.Remove(mode + "|" + key); foreach (var k in RunsOf(key)) { if (note == "") d.Remove(mode + "|" + k); else d[mode + "|" + k] = note; }
            U.Write(Lab.R("notes.txt"), string.Join("\r\n", d.Select(kv => kv.Key + "\t" + kv.Value)) + "\r\n");
        });
        public static HashSet<string> ArchivedKept() => new HashSet<string>(U.Lines(Lab.R("archived.txt")).Select(l => l.Trim()).Where(l => l != ""));
        public static HashSet<string> Archived()
        {
            var a = ArchivedKept();
            foreach (var row in Rows()) foreach (var mode in new[] { "X", "S" }) if (row.All(k => a.Contains(mode + "|" + k))) a.Add(mode + "|" + row.Key);
            return a;
        }
        // Whether this run itself is archived, whatever row it is in.
        public static bool ArchivedRun(string mode, string label, HashSet<string> kept = null) => (kept ?? ArchivedKept()).Contains(mode + "|" + OwnKey(label));
        public static void ToggleArchived(string mode, string key) => Alone("archived.txt", () =>
        {
            bool back = Archived().Contains(mode + "|" + key); var a = ArchivedKept();
            a.Remove(mode + "|" + key); foreach (var k in RunsOf(key)) { if (back) a.Remove(mode + "|" + k); else a.Add(mode + "|" + k); }
            KeepArchived(a);
        });
        internal static void KeepArchived(IEnumerable<string> all) => U.Write(Lab.R("archived.txt"), string.Join("\r\n", all) + "\r\n");
        public static double? Sd(IEnumerable<double> v)
        {
            var x = v.ToList(); if (x.Count < 2) return null; double m = x.Average();
            return Math.Sqrt(x.Sum(q => (q - m) * (q - m)) / (x.Count - 1));
        }

        // What a setup, or a build's row on the board, shows for its runs: the plain average, every counted run once (Max,
        // 22 Dec 2026: "the fps stats be an average of every run", the row opens to the runs themselves). It was the middle
        // run. NaN for no runs. One place, so the board, Compare, its export and the agent's lists cannot disagree.
        public static double OfRuns(IEnumerable<double> runs) { var v = runs.ToList(); return v.Count == 0 ? double.NaN : v.Average(); }
        // A run's setup: its name without the repeat's number. Repeats named by hand, "name-a", "name-b", "name-c", are one
        // setup too where everything they ran with is the same (HandRepeats, told by whoever last read all the runs).
        public static string GroupKey(string label) { var k = OwnKey(label); return handRepeats.TryGetValue(k, out var stem) ? stem : k; }
        static string OwnKey(string label) => Regex.Replace(label, @"(-r\d+|-round\d+)$", "");
        static volatile Dictionary<string, string> handRepeats = new Dictionary<string, string>();
        // The rows made of repeats named by hand, each with its runs' own names; and the own names behind one row's name.
        static IEnumerable<IGrouping<string, string>> Rows() => handRepeats.GroupBy(kv => kv.Value, kv => kv.Key);
        internal static List<string> RunsOf(string key) { var l = handRepeats.Where(kv => kv.Value == key).Select(kv => kv.Key).ToList(); return l.Count > 0 ? l : new List<string> { key }; }
        public static void SetHandRepeats(Dictionary<string, string> map) => handRepeats = map ?? new Dictionary<string, string>();
        // Pure. runs: each run's label and everything that must be the same for two runs to be repeats (console, build,
        // tools, what was timed, the settings); null for a run that does not tell. Names that differ only in a last "-a",
        // "-b" ... and are the same in all of it count as one setup, named without the letter: the board showed each as a
        // row of its own, and a build's best row was its luckiest run, not its usual one (22 Dec 2026). An A/B test's "-a"
        // and "-b" differ in what they ran with and stay apart. archived: whether a run is archived by its own name. Where only
        // some of the repeats are, those stay rows of their own: hidden, and out of the others' average.
        public static Dictionary<string, string> HandRepeats(IEnumerable<KeyValuePair<string, string>> runs, Func<string, bool> archived = null)
        {
            var map = new Dictionary<string, string>();
            var named = runs.Where(r => r.Value != null).Select(r => new { Key = OwnKey(r.Key), Same = r.Value, Hidden = archived != null && archived(r.Key), M = Regex.Match(OwnKey(r.Key), @"^(.+)-([a-z])$") }).Where(r => r.M.Success).ToList();
            named = named.GroupBy(r => r.M.Groups[1].Value).SelectMany(g => g.All(r => r.Hidden) ? g : g.Where(r => !r.Hidden)).ToList();
            foreach (var g in named.GroupBy(r => r.M.Groups[1].Value + "\n" + r.Same))
                if (g.Select(r => r.Key).Distinct().Count() > 1) foreach (var r in g) map[r.Key] = r.M.Groups[1].Value;
            // (a letter name whose settings are another's, or a plain run already named as the stem, keeps the stem free of doubt: all or none)
            foreach (var stem in map.Values.Distinct().ToList())
                if (named.Where(r => r.M.Groups[1].Value == stem).Select(r => r.Same).Distinct().Count() > 1 || runs.Any(r => OwnKey(r.Key) == stem))
                    foreach (var k in map.Where(kv => kv.Value == stem).Select(kv => kv.Key).ToList()) map.Remove(k);
            return map;
        }

        // Whether a build's program has come into a folder in Builds that was made in the last half hour and is not listed yet: a
        // folder is made first and unpacked into for minutes after, and only its making shows in the Builds folder's own time.
        public static bool BuildArrived(IEnumerable<KnownBuild> listed, string builds, DateTime utc)
        {
            try
            {
                return Directory.Exists(builds) && Directory.GetDirectories(builds).Any(t => !U.Leaf(t).StartsWith("_") && (utc - Directory.GetCreationTimeUtc(t)).TotalMinutes < 30
                    && !listed.Any(b => string.Equals(b.Name, U.Leaf(t), StringComparison.OrdinalIgnoreCase) || BuildSettings.Inside(b.Dir, t)) && Engine.FindExe(t) != null);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
        }

        // Whether a folder made in the last day is whole: nothing in it was written in the last seconds, and none of its newest files
        // is still open for writing (Windows; a big file being copied there has its full size and an old time from the start).
        internal static double QuietSeconds = 10;
        public static bool Settled(string tree, DateTime utc)
        {
            try
            {
                var top = new DirectoryInfo(tree); if ((utc - top.CreationTimeUtc).TotalDays > 1) return true;
                bool Fresh(DateTime t) { var age = (utc - t).TotalSeconds; return age > -2 && age < QuietSeconds; }   // (a time further ahead came with the file)
                var all = top.EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).Append(top).ToList();
                if (all.Any(f => Fresh(f.LastWriteTimeUtc) || Fresh(f.CreationTimeUtc))) return false;
                foreach (var f in all.OfType<FileInfo>().OrderByDescending(f => f.CreationTimeUtc).Take(8))
                    try { using (f.Open(FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete)) { } } catch (UnauthorizedAccessException) { }
                return true;
            }
            catch (IOException) { return false; }
        }
        // The builds to show: a new one (not in listed) that is still being copied or unpacked waits. waiting: how many do.
        public static List<KnownBuild> WholeBuilds(List<KnownBuild> all, IEnumerable<KnownBuild> listed, out int waiting)
        {
            var had = new HashSet<string>((listed ?? new KnownBuild[0]).Select(b => b.Dir ?? ""), StringComparer.OrdinalIgnoreCase); var whole = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            bool Whole(KnownBuild b)
            {
                if (string.IsNullOrEmpty(b.Dir) || had.Contains(b.Dir) || !Paths.In(b.Dir, Lab.Builds) || !(SettingsInfo.TopDir(b.Dir) is string top)) return true;
                return whole.TryGetValue(top, out var is_) ? is_ : whole[top] = Settled(top, DateTime.UtcNow);
            }
            var show = all.Where(Whole).ToList(); waiting = whole.Values.Count(w => !w); return show;
        }

        // Builds tested before (Results\Internal\launchers): folder, victory.exe, arguments, settings.
        static readonly Dictionary<string, string> exeIn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); static Engine[] exeInBy;   // (a folder's game exe, looked for once with the kinds of build known then)
        public static void ForgetPrograms() { lock (exeIn) exeIn.Clear(); BuildProgram.Forget(); }
        public static List<KnownBuild> KnownBuilds()
        {
            var list = new List<KnownBuild>();
            var dir = Lab.R("launchers");
            // (a fresh Lab has no launchers folder until its first run: the builds put into Builds by hand are still listed below)
            // (one entry per program, from its newest record: tests queued from a build's folder and from the bin folder inside it
            //  leave a record each, and the build was listed twice)
            var programs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.Exists(dir) ? Directory.GetFiles(dir, "*.txt").OrderByDescending(File.GetLastWriteTimeUtc).ToArray() : new string[0])
            {
                var c = U.Lines(f); if (c.Length < 4) continue;
                var exe = c[1]; var d = c[3].TrimEnd('\\', '/');
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe) || !programs.Add(Path.GetFullPath(exe))) continue;
                if (string.IsNullOrEmpty(d) || !Directory.Exists(d)) d = Path.GetDirectoryName(exe);
                var folder = U.Leaf(Paths.OutOfTarget(d)); var name = BuildProgram.Full(U.BuildName(d), exe);
                string src = "";
                foreach (var l in U.Lines(Path.Combine(d, "downloaded-from.txt"))) if (l.StartsWith("link: ")) src = Regex.Replace(l, @"^link: (https?://)?(github\.com/)?", "");
                list.Add(new KnownBuild { Name = name, Folder = folder, Label = $"{name}   ({Regex.Replace(c[0], @" \(.*$", "")})", Info = src != "" ? src : "local build", Dir = d, Exe = exe, Args = c[2], Settings = c.Skip(4).ToArray() });
            }
            // Presets (Data\Presets\<name>.txt): a build tested before, played with settings of its own on top of its
            // launcher's. Line 1: the build's folder name (as in Data\Builds); then KEY=value lines (VICTORY_ settings;
            // HOME=user plays in the player's own victory folder, where a launcher release keeps its warmed shaders).
            var pdir = Path.Combine(Lab.Data, "Presets");
            if (Directory.Exists(pdir))
                foreach (var f in Directory.GetFiles(pdir, "*.txt"))
                {
                    var c = U.Lines(f).Select(l => l.Trim()).Where(l => l != "" && !l.StartsWith("#")).ToArray(); if (c.Length < 1) continue;
                    // The build's folder and its saved launcher (exe line empty: `victory play` builds run their own victory.exe).
                    var tree = Path.Combine(Lab.Builds, c[0]);
                    var lf = Runner.LaunchFileOf(tree);
                    string exe = null; string[] lc = new string[0];
                    if (File.Exists(lf)) { lc = U.Lines(lf); if (lc.Length < 4) continue; exe = lc[1]; if (string.IsNullOrEmpty(exe)) exe = Engine.Victory.Built(tree); }
                    else { var match = list.FirstOrDefault(x => string.Equals(x.Name, c[0], StringComparison.OrdinalIgnoreCase) || string.Equals(x.Folder, c[0], StringComparison.OrdinalIgnoreCase)); if (match != null) { exe = match.Exe; lc = new[] { "", "", "", "" }.Concat(match.Settings).ToArray(); } else if (Directory.Exists(tree)) exe = Engine.FindExe(tree); }
                    if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) continue;
                    var keys = new HashSet<string>(c.Skip(1).Select(l => l.Split('=')[0]), StringComparer.OrdinalIgnoreCase);
                    var name = Path.GetFileNameWithoutExtension(f);
                    list.Add(new KnownBuild { Name = name, Label = $"{name}   (preset: {c[0]} + {c.Length - 1} settings)", Info = "preset of " + c[0], Dir = Path.GetDirectoryName(exe), Exe = exe, Args = "",
                        Settings = lc.Skip(4).Where(l => !keys.Contains(l.Split('=')[0])).Concat(c.Skip(1)).ToArray() });
                }
            // Builds\<name> folders never benchmarked: listed too, with the game exe found inside (no launcher settings yet)
            try
            {
                var bdir = Lab.Builds;
                if (Directory.Exists(bdir))
                    foreach (var tree in Directory.GetDirectories(bdir))
                    {
                        var bn = U.Leaf(tree); if (list.Any(b => string.Equals(b.Name, bn, StringComparison.OrdinalIgnoreCase) && (b.IsPreset || Paths.In(b.Dir, tree)))) continue;   // (one of that name that lies elsewhere is another build: BuildIds gives it a name of its own)
                        string exe; lock (exeIn) { var kinds = Engine.All; if (exeInBy != kinds) { exeIn.Clear(); exeInBy = kinds; } if (!exeIn.TryGetValue(tree, out exe) || !File.Exists(exe)) { exe = Engine.FindExe(tree); if (exe != null && Settled(tree, DateTime.UtcNow)) exeIn[tree] = exe; } }   // (kept once the folder is whole: a better one may still come; nor is one that is gone: an update can bring a program of another name)
                        if (exe == null || !File.Exists(exe)) continue;
                        // a launcher saved with no exe line (`victory play`, launch.ps1): benchmarked before, so its settings are used
                        var lc = U.Lines(Runner.LaunchFileOf(tree));
                        if (lc.Length >= 4)
                            list.Add(new KnownBuild { Name = bn, Folder = bn, Label = $"{bn}   ({Regex.Replace(lc[0], @" \(.*$", "")})", Info = "local build", Dir = Path.GetDirectoryName(exe), Exe = exe, Args = lc[2], Settings = lc.Skip(4).ToArray() });
                        else
                            list.Add(new KnownBuild { Name = bn, Folder = bn, Label = bn + "   (not benchmarked yet)", Info = "not benchmarked yet: Play uses its default settings", Dir = Path.GetDirectoryName(exe), Exe = exe, Args = "", Settings = new string[0] });
                    }
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            // (Builds\_name: a work folder with sources and tools, not a build to play or test; Clean up space keeps it too)
            list.RemoveAll(b => (U.BuildName(b.Dir) ?? "").StartsWith("_"));
            // two folders of one build (Builds\x\Larp\bin and Builds\x\src): the ready one keeps the name; a source tree (its exe
            // under target\) is "x (source)", listed last; any other is told apart by its own folder
            Func<KnownBuild, bool> built = b => BuildProgram.Compiled.IsMatch(b.Exe ?? "");
            foreach (var g in list.GroupBy(b => b.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).ToList())
            {
                var main = g.OrderBy(built).ThenByDescending(b => Paths.In(b.Dir, Lab.Builds)).ThenBy(b => (b.Exe ?? "").Length).ThenBy(b => b.Exe, StringComparer.OrdinalIgnoreCase).First();   // (always the same one, whichever was tested last)
                foreach (var b in g.Where(b => b != main))
                {
                    b.Source = built(b); b.Name = b.Name + " (" + (b.Source ? "source" : b.Folder) + ")";
                    b.Label = b.Name + "   " + Regex.Replace(b.Label, @"^\S+\s+", "");
                }
            }
            return list.OrderBy(b => b.Source).ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // Whether a build of this name is there: in Builds, or one that lies in a folder of the person's. (A name stands for one build: its results, cache and settings go by it.)
        public static bool BuildThere(string name) => Directory.Exists(Path.Combine(Lab.Builds, name)) || Outside(name);
        static bool Outside(string name) => KnownBuilds().Any(b => !Paths.In(b.Dir, Lab.Builds) && (BuildNames.Same(U.BuildName(b.Dir), name) || string.Equals(U.PrettyFull(b.Name), U.PrettyFull(name), StringComparison.OrdinalIgnoreCase)));
        // The folder in Builds a download goes to: the one asked for, or one with a number behind it while that name is another build's. again: a later test of the same download, which is there already.
        internal static string FolderFor(string tree, bool again)
        {
            if (!Paths.In(tree, Lab.Builds) || Directory.Exists(tree) || !Outside(U.Leaf(tree))) return tree;
            for (int i = 2; ; i++) { var other = Paths.Bare(tree) + "-" + i; if (again && Directory.Exists(other) || !BuildThere(U.Leaf(other))) return other; }
        }
        // Whether another build is shown by this name.
        internal static bool ShownAlready(string shown, string build) => KnownBuilds().Any(b => !string.Equals(U.BuildName(b.Dir), build, StringComparison.OrdinalIgnoreCase) && string.Equals(U.PrettyFull(b.Name), shown.Trim(), StringComparison.OrdinalIgnoreCase));

        public static string NameFrom(string p)
        {
            if (KeptDownloads.Of(p) is { } kept) return kept.Build;
            string n;
            // (a release's tag goes in the name too: v1.5.2 and v1.5.3 of one fork are two builds, not one written over the other)
            var m = Regex.Match(p, @"^https?://github\.com/[^/]+/([^/#?]+)(?:/(?:tree|releases/tag|releases/download)/([^/#?]+))?");
            if (m.Success) n = m.Groups[1].Value + (m.Groups[2].Success && m.Groups[2].Value != "" ? "-" + m.Groups[2].Value : "");
            else if ((m = Regex.Match(p, @"^https?://[^/]+/[^/]+/([^/#?]+)/(?:(?:src/branch|releases/tag|releases/download)/([^/#?]+)|releases(?:/latest)?/?$)")).Success) n = Regex.Replace(m.Groups[1].Value, @"\.git$", "") + (m.Groups[2].Success ? "-" + m.Groups[2].Value : "");   // (a Forgejo site's)
            else if (Regex.IsMatch(p, "^https?://")) { try { n = Path.GetFileNameWithoutExtension(new Uri(p).AbsolutePath); } catch { n = "build"; } }
            else if (File.Exists(p) && BuildFile.Packed(p)) n = Path.GetFileName(p);
            else if (p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || Os.Processes.IsProgram(p)) n = BuildNames.For(Path.GetDirectoryName(p));
            else n = BuildNames.For(p);
            n = Regex.Replace(n, @"\.(zip|tar|tgz|txz|7z|AppImage)$|\.tar\.\w+$", "", RegexOptions.IgnoreCase);
            return Regex.Replace(Regex.Replace(n, @"\.git$", ""), "[^A-Za-z0-9._-]", "-");
        }
        public static string Clean(string name) => Regex.Replace((name ?? "").Trim(), "[^A-Za-z0-9._-]", "-");
        // A run's name that a finished run has (its status "done ..."): its files would be written over by another run.
        public static bool LabelTaken(string label) { try { return U.Read(Lab.R(label + "-status.txt")).TrimStart().StartsWith("done"); } catch { return false; } }
        // Has any test finished on this PC?
        public static bool AnyFinished() { try { return Directory.EnumerateFiles(Lab.Results, "*-status.txt").Any(f => LabelTaken(Path.GetFileName(f).Replace("-status.txt", ""))); } catch { return false; } }
        // A test that was refused before anything of it began (its queue file, or too little room on the disk): its name is free again.
        internal static bool NeverBegan(string status) => Regex.IsMatch(status ?? "", @"^\s*not run: (queue file refused|only [\d.,]+ GB free)");
        public static bool NameUsed(string name)
        {
            if (Used(Lab.R(name + "-status.txt"))) return true; static bool Used(string f) { try { return File.Exists(f) && !NeverBegan(U.Read(f)); } catch { return true; } }
            // (the test just taken from the queue: it has no status file for a moment)
            try { var cur = Lab.R("current-run.txt"); if (File.Exists(cur) && U.First(cur).StartsWith(name + "-")) return true; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            try { if (Directory.GetFiles(Lab.Results, name + "-*-status.txt").Any(Used)) return true; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            // (queued, paused or held: a set waiting anywhere has the name too)
            foreach (var d in new[] { Lab.Queue, Lab.Paused, Lab.R("queue-held") }) try { if (Directory.Exists(d) && Directory.GetFiles(d, "*.txt").Any(f => U.First(f).StartsWith(name + "-"))) return true; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return false;
        }
        // Is a build of this folder being downloaded now, or about to be? (its folder is not there yet: a second one of that name replaced it)
        public static bool BeingAdded(string folder) => Lab.QueueFiles(Lab.Queue).Concat(Lab.QueueFiles(Lab.Paused)).Concat(new[] { Lab.R("current-run.txt") })
            .Any(f => { var l = U.Lines(f); return l.Any(x => x.StartsWith("FETCH=")) && l.Any(x => x.Equals("REPO=" + folder, StringComparison.OrdinalIgnoreCase)); });
        // A name the Lab makes itself (a build and the time to the minute, say) that is free: as wanted, else with _2, _3, ...
        // ('_', not '-': a set's tests are found by "<name>-", so x-2 would count as one of x's). Only for names the Lab made:
        // one a person or an agent gave is refused when it is used, never changed. used: another test than NameUsed.
        public static string FreeName(string wanted, Func<string, bool> used = null)
        {
            used = used ?? NameUsed; if (!used(Clean(wanted))) return wanted;
            for (int i = 2; ; i++) if (!used(Clean($"{wanted}_{i}"))) return $"{wanted}_{i}";
        }
        public static string TreeOf(string dir) => Paths.OutOfTarget((dir ?? "").TrimEnd('\\', '/'));

        // A queued test: written in queue-staging, then moved in (the runner never sees half a file). A queued file of
        // the same name is never replaced: this one gets _02, _03, ... before .txt (so it runs right after the first).
        public static string Enqueue(string fileName, IEnumerable<string> lines, string into = null)
        {
            var staging = Lab.R("queue-staging"); Directory.CreateDirectory(staging);
            var f = Path.Combine(staging, Guid.NewGuid().ToString("N") + ".txt"); U.Write(f, string.Join("\r\n", lines) + "\r\n");   // (CRLF, no BOM: as a queue file written by hand)
            into ??= Lab.Queue; Directory.CreateDirectory(into);
            for (int tries = 0; ; tries++)
            {
                var dest = FreePath(into, fileName);
                try { File.Move(f, dest); return dest; }
                catch (IOException) when (File.Exists(dest) && tries < 20) { }   // (another took the name in this very moment: the next one)
                catch { File.Delete(f); throw; }
            }
        }
        // Several that belong together: all or none. One that can't be queued takes those before it out again.
        public static void EnqueueAll(IList<string> names, IList<List<string>> files)
        {
            var done = new List<string>();
            try { for (int i = 0; i < files.Count; i++) done.Add(Enqueue(names[i], files[i])); }
            catch { foreach (var d in done) try { File.Delete(d); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } throw; }
        }
        // A path in dir for fileName that no file has yet: name.txt, else name_02.txt, name_03.txt, ... (nothing is written
        // over). '_' (0x5F) sorts after '.' (0x2E), so in the queue's ordinal name order the copy runs right after the
        // original (a '-2' would sort before it, '-' being 0x2D), and two digits keep _02 .. _99 in order.
        public static string FreePath(string dir, string fileName)
        {
            var p = Path.Combine(dir, fileName); if (!File.Exists(p)) return p;
            string stem = Path.GetFileNameWithoutExtension(fileName), ext = Path.GetExtension(fileName);
            for (int i = 2; ; i++) { p = Path.Combine(dir, $"{stem}_{i:D2}{ext}"); if (!File.Exists(p)) return p; }
        }
    }
}
