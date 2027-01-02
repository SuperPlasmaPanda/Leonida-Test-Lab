// The Lab checks itself: after a build ran, in Play and in a benchmark, what the Lab asked for is held against what really happened.
//   HeldAt     the rate the fps were stuck at, from one reading a second (by the frames themselves, not only the average)
//   Limit      such a rate that nobody chose
//   Settings   settings the build ignored or refused, by its log or its frames (SettingsCheck)
//   Remade     shaders made again although the finished ones were still there
//   Refusal    a build that closed because of a start option or setting (RefusedAtStart.cs)
// All of it is worked out once the game is closed, from what the Lab records anyway: nothing runs beside the game and nothing is sent.
// Kept as noticed.json beside the session or the run; a bug report the person sends has the lines (ReportState). General signals only.
// Sure: no everyday reason explains it (a slow PC, V-Sync, the screen, a limit the person chose, a menu), and it matters to the
// person: only that is told. The rest is written down for whoever looks for a fault.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class Noticed
    {
        public sealed class Finding { public string Kind, Words, Proof = ""; public bool Sure; }
        public sealed class Second { public double Fps, SlowestMs, Busy = double.NaN, Vram = double.NaN; }
        const string File_ = "noticed.json";

        // ---- the fps ----
        // Stuck: the fastest seconds sit on one rate, next to none are above it, their frames are as even as only a limit makes them, and
        // the card had room for more, whose work rose and fell meanwhile. A limit often holds only where the PC is fast enough (15 % of a
        // flight), so what counts is that the fps pile up at their top. Set by about 150 recorded runs of 29 builds (30 Dec 2026): the slowest
        // frame of a held second takes 1.02 to 1.05 times the average one, of a free second 1.19 times or more.
        // atLeast: so many held seconds. null: not stuck. sure: false where the card's work is not known.
        internal static double? HeldAt(IEnumerable<Second> all, int atLeast, out bool sure)
        {
            sure = false; var s = all.Where(x => x.Fps > 0 && x.SlowestMs > 0).ToList();
            // (loading screens and the start menu: the game holds far less video memory there than in its world)
            var full = s.Where(x => x.Vram > 0).Select(x => x.Vram).DefaultIfEmpty(0).Max(); if (full > 0) s = s.Where(x => x.Vram >= full * 0.8).ToList();
            if (s.Count < atLeast) return null;
            var fps = s.Select(x => x.Fps).OrderBy(v => v).ToList(); double top = fps[(int)((fps.Count - 1) * 0.99)];
            var near = fps.Where(v => v >= top * 0.98 && v <= top * 1.01).ToList(); double rate = near[near.Count / 2];
            if (rate < 20 || fps.Count(v => v > rate * 1.015) > Math.Max(1, fps.Count / 100)) return null;
            var at = s.Where(x => Math.Abs(x.Fps - rate) <= rate * 0.01).ToList(); var held = at.Where(x => x.SlowestMs * x.Fps <= 1120).ToList();
            if (held.Count < atLeast || held.Count * 2 < at.Count) return null;
            // (as many at the limit as in the four hundredths below it: without a limit they thin out towards the top)
            if (held.Count * 2 < s.Count && held.Count < fps.Count(v => v >= rate * 0.95 && v < rate * 0.99)) return null;
            var busy = held.Where(x => !double.IsNaN(x.Busy)).Select(x => x.Busy).OrderBy(v => v).ToList(); if (busy.Count < held.Count / 2) return rate;
            double low = busy[busy.Count / 10], high = busy[busy.Count * 9 / 10]; if (high >= 97) return null;
            sure = high - low >= 8;   // (a scene that never changes, such as a pause menu, holds its fps by itself)
            return rate;
        }
        // The same judgement of a recording by itself: a frametimes.csv, or the folder of a run or of a Play session (the command fps_limit).
        internal static Dictionary<string, object> InRecording(string path, int atLeast)
        {
            var dir = Directory.Exists(path) ? path : Path.GetDirectoryName(Path.GetFullPath(path)); var file = Directory.Exists(path) ? Path.Combine(path, "frametimes.csv") : path;
            var s = File.Exists(file) ? Seconds(file, Path.Combine(dir, "pc-activity.csv")) : OfTimeline(dir); if (s.Count == 0) throw new FileNotFoundException("No frames are recorded there: " + path);
            var rate = HeldAt(s, atLeast, out var sure);
            return new Dictionary<string, object> { ["held_at"] = rate == null ? null : (object)Math.Round(rate.Value, 1), ["sure"] = sure, ["seconds"] = s.Count, ["fastest_second"] = Math.Round(s.Max(x => x.Fps), 1) };
        }
        static bool Same(double a, double b) => Math.Abs(a - b) <= Math.Max(0.6, b * 0.01);
        static string Fps(double v) => U.F(v, Math.Abs(v - Math.Round(v)) < 0.3 ? "0" : "0.0");
        // asked: the settings as given. inGame: the numbers in the save's settings file, which the person sets in the game's menu; null: not
        // known. screens: every screen's refresh rate; empty: not known. timed: a benchmark, which V-Sync spoils as any other limit does.
        internal static Finding Limit(double? held, bool sure, IEnumerable<string> asked, ICollection<double> inGame, ICollection<double> screens, bool timed = false)
        {
            if (held is not double rate) return null;
            var caps = SettingsCheck.Asked(asked).Where(l => Community.CapName(QueueCheck.Key(l))).Select(l => QueueCheck.Value(l)).ToList();
            var chosen = caps.Where(v => !Community.NoCap(v)).Select(v => U.TryD(v, out var n) ? n : 0).Where(n => n > 0).ToList();
            // (with generated frames the shown fps are a whole multiple of the limit)
            if (chosen.Any(c => Enumerable.Range(1, 4).Any(k => Same(rate, c * k)))) return null;
            if (caps.Count == 0 && inGame != null && inGame.Any(n => Same(rate, n))) return null;
            bool screen = screens.Count == 0 || screens.Any(hz => rate >= hz * 0.88 && rate <= hz * 1.02 || Same(rate, hz / 2) || Same(rate, hz / 3));
            var why = chosen.Count > 0 ? $"although {Fps(chosen[chosen.Count - 1])} was chosen" : caps.Count > 0 ? "although the Lab asked for no limit" : "though no limit was chosen in the Lab";
            return new Finding { Kind = "fps limit", Sure = sure && (timed || !screen) && (caps.Count > 0 || inGame != null), Words = $"The fps stayed at {Fps(rate)}, {why}.",
                Proof = "even frames, and the card had room for more" + (sure ? "" : " (not sure: the card's work hardly changed or is not known)") + (screen ? " (it may be V-Sync: a screen has that rate, or the screens are not known)" : "") };
        }

        // ---- the settings ----
        // chosen: the names the person picked themselves; only those are told.
        static readonly Regex NotTaken = new Regex(@"(?i)\b(unknown|unrecogni[sz]ed|ignored|ignoring|not supported|unsupported|no longer (read|supported|used)|invalid|not recogni[sz]ed|not used|not a value|nothing \w+ can be)\b");
        // A build that keeps to a slower pace than its own cap says both in one line: "cap=1000 interval=16.667ms" (Visix).
        static readonly Regex Pace = new Regex(@"\bcap=(\d+)\b.*\binterval=([\d.]+) ?ms|\binterval=([\d.]+) ?ms.*\bcap=(\d+)\b");
        internal static IEnumerable<Finding> Settings(SettingsCheck.Result check, IEnumerable<string> asked, IEnumerable<string> log, ICollection<string> chosen, bool limitTold)
        {
            var told = new HashSet<string>(); log = log.ToList();
            foreach (var i in (check?.Items ?? new List<SettingsCheck.Item>()).Where(i => i.Ok == false && i.Name != "NVIDIA profile"))
            {
                var keys = i.Asked.Select(l => l.Split('=')[0]).ToList(); told.UnionWith(keys); if (limitTold && keys.Any(Community.CapName)) continue;
                var asks = string.Join(", ", i.Asked.Select(BugReport.Setting));
                yield return new Finding { Kind = "setting", Sure = keys.Any(chosen.Contains), Words = $"{i.Name}: the build didn't follow {asks}.", Proof = Crash.One(i.Said, 200) };
            }
            // (the last such line counts. Never sure: with generated frames the shown fps may still be the asked ones)
            var pace = log.Where(l => l.Length < 600).Select(l => Pace.Match(l)).LastOrDefault(m => m.Success);
            if (pace != null && !limitTold && SettingsCheck.Asked(asked).Any(l => Community.CapName(QueueCheck.Key(l))))
            {
                double cap = U.D(pace.Groups[1].Value + pace.Groups[4].Value), ms = U.D(pace.Groups[2].Value + pace.Groups[3].Value);
                if (cap > 0 && ms > 0 && 1000 / ms < cap * 0.95) yield return new Finding { Kind = "setting", Words = $"The build says it keeps to {Fps(1000 / ms)} fps, although its cap is {Fps(cap)}.", Proof = Crash.One(pace.Value, 200) };
            }
            var names = SettingsCheck.Asked(asked).Select(l => l.Split('=')[0]).Where(k => !told.Contains(k)).ToList();
            foreach (var l in log.Where(l => l.Length < 600 && NotTaken.IsMatch(l)))
                foreach (var k in names.Where(k => Regex.IsMatch(l, @"(?<!\w)" + Regex.Escape(k) + @"(?!\w)")).ToList())
                { names.Remove(k); yield return new Finding { Kind = "setting", Sure = chosen.Contains(k), Words = $"The build didn't take the setting {k}.", Proof = Community.IsPrivate(k) ? "" : Crash.One(l, 200) }; }
        }

        // ---- the shaders ----
        // One cache over one run, in MB: its size at the end and what the run added.
        public struct Cache { public double End, Added; public double Before => End - Added; }
        internal const double Much = 200;
        // earlier: the runs before with the same program and driver, newest first. Made again: each of them added that much too, and
        // nothing was deleted in between. times: so many of them (a flight sees the same places each time; a person walks on to new ones).
        internal static bool MadeAgain(Cache now, IEnumerable<Cache> earlier, int times)
        {
            var e = earlier.Take(times).ToList(); if (now.Added < Much || e.Count < times) return false;
            var after = now;
            foreach (var was in e) { if (was.Added < Much || now.Added < was.Added * 0.5 || after.Before < was.End * 0.9) return false; after = was; }
            return true;
        }
        static Finding Remade(Cache now, IEnumerable<Cache> earlier, int times, string where) => !MadeAgain(now, earlier, times) ? null
            : new Finding { Kind = "shaders", Sure = true, Words = "The shaders were made again, although the finished ones were still there.", Proof = $"{now.Added:0} MB more in {where}, as in the run before, with the same program and driver" };
        // From the words a run's report has of its caches (CacheWords).
        internal static Cache? InWords(string words, bool driver)
        {
            var m = Regex.Match(words ?? "", driver ? @"driver's own shader cache: (\d+) MB, this run added (-?[\d.]+) MB" : @"^(\d+) MB in \d+ files at the end; this run added (-?[\d.]+) MB");
            return m.Success ? new Cache { End = U.D(m.Groups[1].Value), Added = U.D(m.Groups[2].Value) } : (Cache?)null;
        }

        // ---- a build that closed at its start ----
        internal static Finding Refusal(string name, bool again) => name == null ? null : new Finding { Kind = "start", Sure = true, Words = RefusedAtStart.Said(name, again) };

        // ---- kept and read back ----
        internal static void Save(string dir, List<Finding> l)
        {
            U.Write(Path.Combine(dir, File_), Json.Write(l.Select(f => (object)new Dictionary<string, object> { ["kind"] = f.Kind, ["words"] = f.Words, ["proof"] = f.Proof, ["sure"] = f.Sure }).ToList()));
        }
        public static List<Finding> Read(string dir)
        {
            var f = Path.Combine(dir ?? "", File_); if (!File.Exists(f)) return new List<Finding>();
            try { return (Json.Parse(U.Read(f)) as System.Collections.IEnumerable).Cast<object>().Select(o => new Finding { Kind = Json.S(o, "kind"), Words = Json.S(o, "words"), Proof = Json.S(o, "proof"), Sure = Json.B(o, "sure") }).ToList(); }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); return new List<Finding>(); }
        }
        // For a bug report: everything, sure or not, with its proof.
        public static string InReport(string dir) => string.Join(" ", Read(dir).Select(f => $"NOTICED{(f.Sure ? "" : " (maybe)")}: {f.Words}" + (f.Proof == "" ? "" : $" [{f.Proof}]")));

        // ---- Play ----
        // refused: what RefusedAtStart.In found; again: it is started once more without it.
        public static List<Finding> OfPlay(string dir, string build, IList<string> asked, string logFile, SettingsCheck.Result check, string refused, bool again)
        {
            var l = new List<Finding>();
            try
            {
                var s = OfTimeline(dir);
                var own = PlaySets.Of(build);
                // (a cap the person chose that reaches the build in a file of its own, as Coroq's, is not among the settings passed)
                var limit = Limit(HeldAt(s, 60, out var sure), sure, own.Where(k => Community.CapName(k.Key) && k.Value != "" && !asked.Any(l => QueueCheck.Key(l) == k.Key)).Select(k => k.Key + "=" + k.Value).Concat(asked), InTheGame(asked), Screens());
                if (limit != null) l.Add(limit);
                l.AddRange(Settings(check, asked, SettingsCheck.Window(SettingsCheck.Plain(U.Lines(logFile))).Skip(3), own.Where(k => k.Value != "").Select(k => k.Key).ToHashSet(), limit != null));
                var now = Json.Parse(U.Read(Path.Combine(dir, "session.json"))); var before = Sessions(dir, build).Select(d => { try { return Json.Parse(U.Read(Path.Combine(d, "session.json"))); } catch { return null; } }).Where(x => x != null && SameProgram(now, x)).ToList();
                foreach (var (key, where) in new[] { ("shader_cache", "the build's shader folder"), ("driver_cache", "the driver's shader folder") })
                    if (Of(now, key) is Cache c && Remade(c, before.Select(b => Of(b, key)).TakeWhile(x => x != null).Select(x => x.Value), 2, where) is { } made) { l.Add(made); break; }
                if (Refusal(refused, again) is { } r) l.Add(r);
                Save(dir, l);
            }
            catch (Exception e) { Diagnostics.Log("what the Lab noticed", e, build); }
            return l;
        }
        // What to tell once Play is closed: the first sure finding the kept sessions of this build didn't have already.
        public static Finding ToTell(string dir, string build)
        {
            var before = Sessions(dir, build).SelectMany(Read).Where(f => f.Sure).Select(f => f.Words).ToHashSet();
            return Read(dir).FirstOrDefault(f => f.Sure && f.Kind != "start" && !before.Contains(f.Words));
        }
        static List<Second> OfTimeline(string dir) => PlayTimeline.Rows(dir).Select(r => new Second { Fps = r.Fps, SlowestMs = r.SlowestMs, Busy = r.Busy, Vram = r.Vram }).ToList();
        static IEnumerable<string> Sessions(string dir, string build)
        {
            var rx = new Regex("^" + Regex.Escape(build) + @"-\d{8}-\d{6}$"); var name = Path.GetFileName(dir);
            return Directory.GetDirectories(Path.GetDirectoryName(dir)).Where(d => rx.IsMatch(Path.GetFileName(d)) && string.CompareOrdinal(Path.GetFileName(d), name) < 0).OrderByDescending(d => d, StringComparer.Ordinal);
        }
        static string Driver(object run) => Json.S(Json.At(run, "pc"), "gpu_driver");
        static bool SameProgram(object a, object b) => Json.S(a, "build_fingerprint") is { Length: > 0 } p && p == Json.S(b, "build_fingerprint") && Driver(a) is { Length: > 0 } d && d == Driver(b);
        static Cache? Of(object session, string key) => Json.At(session, key) is Dictionary<string, object> c && c.GetValueOrDefault("mb_before") != null && c.GetValueOrDefault("mb_after") != null ? new Cache { End = Json.N(c, "mb_after").Value, Added = Json.N(c, "mb_after").Value - Json.N(c, "mb_before").Value } : (Cache?)null;
        // The numbers in the settings file of the save it was played with; null: the save's folder is not known.
        static List<double> InTheGame(IEnumerable<string> asked)
        {
            var dir = asked.Select(l => l.Split(new[] { '=' }, 2)).Where(p => p.Length == 2 && Regex.IsMatch(p[0], "(DATA|SAVE)_DIR$")).Select(p => p[1]).FirstOrDefault(Directory.Exists); if (dir == null) return null;
            return new[] { "settings.ini", Ini.Native }.SelectMany(f => Numbers(U.Lines(Path.Combine(dir, "7952987A", f)))).ToList();
        }
        internal static List<double> Numbers(IEnumerable<string> ini) => ini.Select(l => Regex.Match(l, @"^\s*(\w*(?:fps|frame)\w*)\s*=\s*""?(\d+(\.\d+)?)", RegexOptions.IgnoreCase)).Where(m => m.Success).Select(m => U.D(m.Groups[2].Value)).ToList();
        static List<double> Screens() { try { return Os.Windows.AllHz().Where(h => h > 0).Select(h => (double)h).ToList(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); return new List<double>(); } }

        // ---- a benchmark ----
        // dir: its report's folder, with run.json and the frames; earlier: the runs of its build before it, newest first (their run.json).
        public static List<Finding> OfRun(string dir, string label, IList<string> asked, SettingsCheck.Result check, IEnumerable<object> earlier)
        {
            var l = new List<Finding>();
            try
            {
                var run = Json.Parse(U.Read(Path.Combine(dir, "run.json")));
                var limit = Limit(HeldAt(Seconds(Path.Combine(dir, "frametimes.csv"), Path.Combine(dir, "pc-activity.csv")), 10, out var sure), sure, asked, null, Screens(), true); if (limit != null) l.Add(limit);
                l.AddRange(Settings(check, asked, SettingsCheck.Window(SettingsCheck.Plain(U.Lines(Path.Combine(dir, "game-log.txt")))), new HashSet<string>(U.Lines(Lab.R(label + "-switches.txt")).Where(x => !x.Contains("(from its launcher)")).Select(QueueCheck.Key).Where(k => k != null)), limit != null));
                var last = earlier.FirstOrDefault(e => Json.B(e, "counted") || Json.S(e, "run") == "warm");
                if (last != null && SameProgram(run, last) && Json.S(run, "run") != "warm")
                    foreach (var driver in new[] { false, true })
                        if (InWords(Json.S(run, "shader_cache"), driver) is Cache c && InWords(Json.S(last, "shader_cache"), driver) is Cache was && Remade(c, new[] { was }, 1, driver ? "the driver's shader folder" : "the build's shader folder") is { } made) { l.Add(made); break; }
                if (l.Count > 0) Save(dir, l);
            }
            catch (Exception e) { Diagnostics.Log("what the Lab noticed", e, label); }
            return l;
        }
        // A run's frames, second by second, with the card's work.
        static List<Second> Seconds(string frames, string activity)
        {
            var t = PmTable.Load(frames); if (t == null) return new List<Second>();
            var busy = (File.Exists(activity) ? U.Csv(activity) : new()).Select(r => U.D(r.Get("gpu_3d_pct"), double.NaN)).ToList();
            return PerSecond(Enumerable.Range(0, t.Count).Select(i => t.N(i, "MsBetweenPresents") ?? 0), busy);
        }
        internal static List<Second> PerSecond(IEnumerable<double> ms, IList<double> busy)
        {
            var l = new List<Second>(); double at = 0, sum = 0, slow = 0; int n = 0;
            foreach (var m in ms.Where(m => m > 0))
            {
                at += m; sum += m; n++; slow = Math.Max(slow, m); if (sum < 1000) continue;
                int i = (int)(at / 1000) - 1; l.Add(new Second { Fps = n * 1000 / sum, SlowestMs = slow, Busy = i >= 0 && i < busy.Count ? busy[i] : double.NaN }); sum = slow = 0; n = 0;
            }
            return l;
        }
    }
}
