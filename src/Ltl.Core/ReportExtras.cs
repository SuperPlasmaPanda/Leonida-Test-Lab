// What a bug report says besides the crash record, the settings and the end of the game's log (BugReport.cs), all from files
// the Lab writes anyway; nothing is measured for it:
//   how far the game got; what was asked for and what its log proved; the first errors of its whole log; a benchmark's last 30
//   seconds (memory, video memory, card, fps; a Play session's stand in its crash record); the last time this build worked and
//   what is different since; free space, kind of drive and the overlays that are open (these few by name, no other program).
// Sent by itself only once the person was shown it (BugReport.More). Every line still goes through BugReport's scrubber.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class ReportExtras
    {
        internal const int Before = 30, ErrorsMax = 15, WarningsMax = 5, LineMax = 300; const long ReadMax = 16L << 20;   // (seconds; lines; letters; of each log)

        // dir: the run's or the session's folder; asked: what the game was started with; logs: its whole output.
        internal static List<string> Of(string dir, string build, string exe, IList<string> asked, params string[] logs)
        {
            var o = new List<string>();
            void part(string head, Func<IEnumerable<string>> lines)
            {
                try { var l = lines().Where(x => !string.IsNullOrWhiteSpace(x)).ToList(); if (l.Count == 0) return; if (o.Count > 0) o.Add(""); o.Add(head); o.AddRange(l.Select(x => "  " + (x.Length > LineMax ? x.Substring(0, LineMax) + "…" : x))); }
                catch (Exception e) { Diagnostics.Log("bug report: " + head, e); }
            }
            var run = Read(Path.Combine(dir, "run.json")); var label = Json.S(run, "label"); var log = new Scan(logs);
            part("How far it got:", () => run != null ? RunFar(run, label, log) : PlayFar(dir, log));
            part("Asked for, and what the game's log says:", () => Proved(run, dir));
            part("First errors in the whole log:", () => log.Errors());
            if (run != null) part($"The last {Before} seconds (each reading counted back from its own end):", () => LastSeconds(label, dir));
            part("The last time this build worked here:", () => run != null ? RunBefore(run, dir) : PlayBefore(dir, build, exe, asked));
            return o;
        }
        static object Read(string file) { try { return File.Exists(file) ? Json.Parse(U.Read(file)) : null; } catch (Exception skipped) { Diagnostics.Skipped(skipped); return null; } }

        // ---- how far ----
        static IEnumerable<string> RunFar(object run, string label, Scan log)
        {
            yield return "reached: " + Json.S(run, "reached"); yield return Json.S(run, "loading"); yield return "ended as: " + Json.S(run, "result");
            if (Json.S(run, "integrity_issue") is { Length: > 0 } why) yield return "not counted: " + why; if (FailCode.OfTest(label) is { } code) yield return "code: " + code;
            var state = U.Csv(Lab.R(label + "-state.csv")).LastOrDefault(); if (state != null) yield return $"last seen {state.Get("time_s")} s after its start: {state.Get("state")}";
            foreach (var l in log.Places()) yield return l;
        }
        static IEnumerable<string> PlayFar(string dir, Scan log)
        {
            var s = PlayTimeline.Rows(dir); if (s.Count > 0) { var first = s.FirstOrDefault(x => x.Fps > 0); yield return (first == null ? "no picture was counted" : $"first picture after {first.At} s") + $"; last seen {s[s.Count - 1].At} s after its start"; }
            foreach (var l in log.Places()) yield return l;
        }

        // ---- asked and proved ----
        static IEnumerable<string> Proved(object run, string dir)
        {
            if (Json.S(run, "route") is { Length: > 0 } route) yield return $"test: {route}, {(Json.S(run, "locked") is "true" ? "the fixed cars and people" : "the game's own cars and people")}";
            foreach (var i in Json.L(Read(Path.Combine(dir, "settings-check.json")), "items"))
            {
                var asked = string.Join(", ", Json.L(i, "asked").Select(Convert.ToString).Select(BugReport.Setting)); var said = Json.S(i, "log_says") ?? ""; var ok = Json.At(i, "ok") as bool?;
                if (asked == "" && said == "") continue;
                yield return $"{Json.S(i, "name")}: {(asked == "" ? "nothing asked" : asked)}: {(ok == true ? "applied" : ok == false ? "NOT APPLIED" : "not confirmed")}" + (said == "" || ok == true ? "" : $" ({(said.Length > 120 ? said.Substring(0, 120) + "…" : said)})");
            }
        }

        // ---- the last seconds of a benchmark ----
        static IEnumerable<string> LastSeconds(string label, string dir)
        {
            var cells = new SortedDictionary<int, string[]>(Comparer<int>.Create((a, b) => b.CompareTo(a)));
            void put(double back, int column, string text) { if (back < 0 || back > Before || text == null) return; int at = (int)Math.Round(back / 3) * 3; if (!cells.TryGetValue(at, out var row)) cells[at] = row = new string[7]; row[column] = text; }
            static string gb(string mb) => U.TryD(mb ?? "", out var v) ? U.F(v / 1024, "0.0") + " GB" : null;
            List<Dictionary<string, string>> csv(string own, string kept) { var l = U.Csv(Lab.R(label + own)); return l.Count > 0 ? l : U.Csv(Path.Combine(dir, kept)); }
            var memory = csv("-from-start.csv", "memory-from-start.csv"); double end = memory.Count == 0 ? 0 : U.D(memory[memory.Count - 1].Get("time_s"));
            foreach (var r in memory.Skip(Math.Max(0, memory.Count - Before - 5))) { double back = end - U.D(r.Get("time_s")); put(back, 1, gb(r.Get("game_ram_mb"))); put(back, 2, gb(r.Get("ram_free_mb"))); }
            var hook = U.Csv(Lab.R(label + "-hook.csv")); hook = hook.Skip(Math.Max(0, hook.Count - Before * 5)).ToList(); var shown = hook.Select(r => (At: When(r.Get("utc")), Ms: U.D(r.Get("period_ms")), N: U.D(r.Get("presents")))).Where(x => x.At != null && x.Ms > 0).ToList();
            foreach (var g in shown.GroupBy(x => (int)Math.Round((shown[shown.Count - 1].At.Value - x.At.Value).TotalSeconds / 3) * 3)) put(g.Key, 0, U.F(1000 * g.Sum(x => x.N) / g.Sum(x => x.Ms), "0"));
            // (nvidia-smi's column names carry their unit: "memory.used [MiB]")
            var card = U.Csv(Data.CardCsv(label, dir)); card = card.Skip(Math.Max(0, card.Count - 2 * Before)).ToList(); string cell(Dictionary<string, string> r, string name) => r.Where(k => k.Key.Trim().StartsWith(name, StringComparison.Ordinal)).Select(k => k.Value.Trim()).FirstOrDefault(v => v.Length > 0 && char.IsDigit(v[0]));
            var times = card.Select(r => When(cell(r, "timestamp"))).ToList(); var last = times.LastOrDefault(t => t != null);
            for (int i = 0; i < card.Count; i++) if (times[i] is DateTime t) { double back = (last.Value - t).TotalSeconds; put(back, 3, gb(cell(card[i], "memory.used"))); put(back, 4, cell(card[i], "temperature.gpu") is string c ? c + " °C" : null); put(back, 5, cell(card[i], "utilization.gpu") is string u ? u + "%" : null); put(back, 6, cell(card[i], "clocks.current.graphics") ?? cell(card[i], "clocks.gr")); }
            if (cells.Count == 0) yield break;
            string line(string at, string[] c) => at.PadLeft(10) + c[0].PadLeft(6) + c[1].PadLeft(11) + c[2].PadLeft(11) + c[3].PadLeft(14) + c[4].PadLeft(8) + c[5].PadLeft(7) + c[6].PadLeft(7);
            yield return line("before", new[] { "fps", "game RAM", "free RAM", "video memory", "card", "busy", "MHz" });
            foreach (var row in cells) yield return line(row.Key + " s", row.Value.Select(v => v ?? "-").ToArray());
        }
        static DateTime? When(string s) => DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;

        // ---- did it work before ----
        internal sealed class State { public string At, Lab, Driver, System, Program; public List<string> Settings = new List<string>(); }
        static State OfRun(object r) => new State { At = Json.S(r, "started"), Lab = Json.S(r, "test_lab_version"), Driver = Json.S(Json.At(r, "pc"), "gpu_driver"), System = Json.S(Json.At(r, "pc"), "windows") ?? Json.S(Json.At(r, "pc"), "system"), Program = Json.S(r, "build_fingerprint"), Settings = Json.L(r, "launcher_settings").Concat(Json.L(r, "extra_settings")).Select(Convert.ToString).ToList() };
        static IEnumerable<string> RunBefore(object run, string dir)
        {
            var now = OfRun(run); var good = Report.AllRuns(Path.GetDirectoryName(dir)).LastOrDefault(r => Json.At(r, "counted") is true && Json.S(r, "label") != Json.S(run, "label") && string.CompareOrdinal(Json.S(r, "started"), now.At) < 0);
            return good == null ? new[] { "no counted test of it is kept from before" } : Since("counted test " + Json.S(good, "label"), OfRun(good), now);
        }
        static State OfSession(string dir) { var s = Read(Path.Combine(dir, "session.json")); var pc = Json.At(s, "pc"); return s == null ? null : new State { At = Json.S(s, "started"), Lab = Json.S(pc, "lab"), Driver = Json.S(pc, "gpu_driver"), System = Json.S(pc, "windows") ?? Json.S(pc, "system"), Program = Json.S(s, "build_fingerprint"), Settings = U.Lines(Path.Combine(dir, "settings.txt")).ToList() }; }
        static IEnumerable<string> PlayBefore(string dir, string build, string exe, IList<string> asked)
        {
            // (a crash is reported before its session.json is written: then the state is the PC's as it is now)
            var now = OfSession(dir); if (now == null) { var h = Os.Pc.Hardware(); string hw(string k) => h.TryGetValue(k, out var v) ? Convert.ToString(v) : null; now = new State { Lab = Report.Version, Driver = hw("gpu_driver"), System = hw("windows") ?? hw("system"), Program = BuildPrint.Of(exe), Settings = asked.ToList() }; }
            var me = Path.GetFileName(dir.TrimEnd('\\', '/')); var rx = new Regex("^" + Regex.Escape(build ?? "") + @"-\d{8}-\d{6}$"); var folder = Path.GetDirectoryName(dir.TrimEnd('\\', '/'));
            var good = Directory.GetDirectories(folder).Where(d => rx.IsMatch(Path.GetFileName(d)) && string.CompareOrdinal(Path.GetFileName(d), me) < 0).OrderByDescending(Path.GetFileName, StringComparer.Ordinal).FirstOrDefault(d => Read(Path.Combine(d, "session.json")) is object s && Json.At(s, "normal_end") is true && U.D(Json.S(s, "seconds")) >= 60);
            return good == null ? new[] { "no Play that closed normally after a minute or more is kept from before" } : Since("Play", OfSession(good), now);
        }
        // Pure: what is different between the two, in words.
        internal static List<string> Since(string what, State then, State now)
        {
            var o = new List<string> { $"{what}, started {then.At}" }; int plain = o.Count;
            void changed(string name, string a, string b) { if (!string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && a != b) o.Add($"{name}: {a}, now {b}"); }
            changed("Test Lab", then.Lab, now.Lab); changed("graphics driver", then.Driver, now.Driver); changed("system", then.System, now.System); if (!string.IsNullOrEmpty(then.Program) && !string.IsNullOrEmpty(now.Program) && then.Program != now.Program) o.Add("the build's program is another file now");
            var a = then.Settings.Select(s => s.Trim()).Where(s => s != "").ToList(); var b = now.Settings.Select(s => s.Trim()).Where(s => s != "").ToList(); var gone = a.Except(b).ToList(); var come = b.Except(a).ToList();
            if (gone.Count > 0) o.Add("settings then, not now: " + string.Join(", ", gone.Take(10).Select(BugReport.Setting)) + (gone.Count > 10 ? $" and {gone.Count - 10} more" : "")); if (come.Count > 0) o.Add("settings now, not then: " + string.Join(", ", come.Take(10).Select(BugReport.Setting)) + (come.Count > 10 ? $" and {come.Count - 10} more" : ""));
            if (o.Count == plain) o.Add("nothing the Lab knows of is different since: same Lab, driver, system, program and settings"); return o;
        }

        // ---- the PC ----
        // Overlays and recorders known to get in a game's way, by their program's name. No other program is looked for or named.
        static readonly (string Program, string Name)[] Overlays = { ("Discord", "Discord"), ("RTSS", "RivaTuner"), ("MSIAfterburner", "MSI Afterburner"), ("GameOverlayUI", "Steam overlay"), ("GameOverlayUI64", "Steam overlay"), ("NVIDIA Overlay", "NVIDIA overlay"), ("RadeonSoftware", "AMD Software"), ("Overwolf", "Overwolf"), ("GameBar", "Xbox Game Bar"), ("Medal", "Medal"), ("obs", "OBS"), ("obs64", "OBS"), ("mangoapp", "MangoHud"), ("gpu-screen-recorder", "GPU Screen Recorder") };
        internal static List<string> Pc()
        {
            var o = new List<string>();
            void space(string what, string dir) { try { if (!string.IsNullOrEmpty(dir)) o.Add($"free on the drive of {what}: {U.F(new DriveInfo(Path.GetFullPath(dir)).AvailableFreeSpace / 1073741824.0, "0.0")} GB"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
            space("the Test Lab", Lab.Root); space("the game", Lab.GameDir);
            // (only its kind: "E: Samsung SSD 980 1TB (SSD, NVMe)" is told as "SSD, NVMe")
            try { if (Os.Pc.Hardware().TryGetValue("game_drive", out var d) && Regex.Matches(Convert.ToString(d) ?? "", @"\b(NVMe|SSD|HDD|USB)\b(?=[^()]*\))") is { Count: > 0 } kind) o.Add("the game's drive: " + string.Join(", ", kind.Select(m => m.Value).Distinct())); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            var open = new List<string>(); foreach (var (program, name) in Overlays) try { var p = Os.Processes.Named(program); if (p.Length > 0) open.Add(name); foreach (var x in p) x.Dispose(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            o.Add("overlays and recorders open now: " + (open.Count == 0 ? "none of the known ones" : string.Join(", ", open.Distinct()))); return o;
        }

        // ---- the whole log, read once ----
        sealed class Scan
        {
            static readonly Regex Error = new Regex(@"\b(ERROR|FATAL|CRITICAL)\b|panicked|[Uu]nhandled exception|^\s*Error:|DEVICE_(REMOVED|HUNG|LOST)|VK_ERROR_|[Oo]ut of memory", RegexOptions.Compiled), Warning = new Regex(@"\bWARN(ING)?\b|\bfailed\b", RegexOptions.Compiled);
            static readonly Regex Part = new Regex(@"bench route: (zone \d+ .+ start|screen faded in|finished:.*|.* loaded, \d+ zones?)", RegexOptions.Compiled), Shaders = new Regex(@"(?i)\b(shaders?|pipelines?|PSOs?)\b", RegexOptions.Compiled), World = new Regex(@"(?i)\b(save ?game|loading|loaded|world)\b", RegexOptions.Compiled);
            readonly List<(string Key, string Line, int At)> errors = new(), warnings = new(); readonly Dictionary<string, int> many = new(); string part, shaders, world; int all; bool cut;
            internal Scan(string[] logs)
            {
                foreach (var f in logs.Where(File.Exists)) try
                {
                    long read = 0; int n = 0;
                    using (var r = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
                        while (r.ReadLine() is string raw)
                        {
                            n++; if ((read += raw.Length) > ReadMax) { cut = true; break; }
                            var l = Report.Ansi.Replace(raw.Length > 1000 ? raw.Substring(0, 1000) : raw, "").Trim(); if (l == "") continue;
                            if (Error.IsMatch(l)) Keep(errors, ErrorsMax, l, n); else if (Warning.IsMatch(l)) Keep(warnings, WarningsMax, l, n);
                            if (Part.Match(l) is { Success: true } p) part = p.Groups[1].Value; else if (l.Contains("bench route:")) continue; else if (Shaders.IsMatch(l)) shaders = $"line {n}: {l}"; else if (World.IsMatch(l)) world = $"line {n}: {l}";
                        }
                    all += n;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Diagnostics.Skipped(e); }
            }
            // (the same line with another number in it is one line)
            void Keep(List<(string, string, int)> to, int most, string line, int n)
            {
                var key = Regex.Replace(line, @"^\S+Z\s+|0x[0-9a-fA-F]+|\d+", "#"); if (key.Length > 160) key = key.Substring(0, 160);
                if (many.TryGetValue(key, out var c)) { many[key] = c + 1; return; } if (to.Count < most) { many[key] = 1; to.Add((key, line, n)); }
            }
            internal IEnumerable<string> Errors()
            {
                if (all == 0) yield break; if (errors.Count == 0) yield return $"none in its {all} lines"; 
                foreach (var e in errors) yield return Say(e); if (warnings.Count > 0) { yield return "first warnings:"; foreach (var w in warnings) yield return Say(w); }
                if (cut) yield return $"(only the first {ReadMax >> 20} MB were read)";
            }
            string Say((string Key, string Line, int At) e) => $"line {e.At}{(many[e.Key] > 1 ? $" ({many[e.Key]} times)" : "")}: {e.Line}";
            internal IEnumerable<string> Places() { if (part != null) yield return "benchmark: " + part; if (shaders != null) yield return "last word of shaders, " + shaders; if (world != null) yield return "last word of loading, " + world; }
        }
    }
}
