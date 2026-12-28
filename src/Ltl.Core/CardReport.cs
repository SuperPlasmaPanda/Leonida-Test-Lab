// What a bug report says about the graphics card, so that one report is enough to find out what went wrong on a card we don't have.
//   CardNotes   what a card, its driver or its library refused, written down when it happens (card-notes.txt): each thing once
//               while the Lab is open, so it costs a timed game nothing, and it is still there after a crash
//   CardReport  the part of a report made from it: the cards and what they answer now, what the driver says it can do, what the
//               system wrote about the driver, and the last game played or tested (its readings, the card timer's log, the
//               settings check, and what the game's own log says about the card, from its first line on)
// Everything in it goes through BugReport's scrubber like the other logs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Ltl
{
    public static class CardNotes
    {
        internal static string File0 => Lab.R("card-notes.txt");
        const int Most = 200;   // (different ones, while the Lab is open)
        static readonly HashSet<string> said = new HashSet<string>();
        public static void Say(string what)
        {
            if (string.IsNullOrWhiteSpace(what) || Lab.Results == null) return;
            lock (said) { if (said.Count >= Most || !said.Add(what)) return; }
            U.Log(File0, $"{DateTime.Now:s} {what}");
        }

        // Which readings a card doesn't give. The first two are left out: a driver's counters start with the second one.
        static readonly Dictionary<string, (int Times, string Missing)> asked = new Dictionary<string, (int, string)>();
        internal static void Missing(Card c, CardReading r)
        {
            if (c == null || r == null || c.Software) return;
            var gone = string.Join(", ", Gone(r, c.Integrated)); var key = c.Name + c.BusId;
            lock (asked)
            {
                asked.TryGetValue(key, out var was); bool news = was.Times >= 2 && was.Missing != gone;
                asked[key] = (was.Times + 1, was.Times >= 2 ? gone : null); if (!news || gone == "") return;
            }
            Say($"{c.Name}: no reading of {gone}");
        }
        internal static IEnumerable<string> Gone(CardReading r, bool inProcessor = false) => new (string Name, double? Is)[] { ("power", r.PowerW ?? r.PowerShare), ("temperature", r.Temp), ("clock", r.CoreMhz), ("memory clock", r.MemMhz), ("how busy it is", r.Busy), ("memory in use", r.MemUsedMb), ("fan", r.FanPct ?? r.FanRpm ?? (inProcessor ? 0 : null)) }   // (one inside the processor has no fan of its own)
            .Where(x => x.Is == null).Select(x => x.Name);
    }

    public static class CardReport
    {
        public const string Name = "Graphics card";
        const int Most = 15000;

        // The slow half (it asks the driver and the system's log), made off the window's thread as the bug window opens.
        static Task<List<string>> now;
        public static void Prepare() { now = Task.Run(Now); }

        public static List<string> Lines()
        {
            var o = new List<string>(); if (now == null) Prepare();
            void part(Func<IEnumerable<string>> what) { try { o.AddRange(what()); } catch (Exception e) { o.Add($"(a part is missing: {e.GetType().Name}: {e.Message})"); } }
            part(() => now.Wait(6000) ? now.Result : new List<string> { "The card, its driver or the system's log did not answer within 6 seconds." });
            part(() => { var n = U.Tail(CardNotes.File0, 25); return n.Length == 0 ? new[] { "", "Refused or missing since: nothing noted" } : new[] { "", "Refused or missing (newest last):" }.Concat(n); });
            part(LastGame);
            // (the relay takes 60 KB for all logs together: this one keeps its beginning, the others their end)
            int room = Most; return o.Select(l => l.Length > 700 ? l.Substring(0, 700) + " …" : l).TakeWhile(l => (room -= l.Length + 1) > 0).ToList();
        }

        // ---------------- now ----------------
        static List<string> Now()
        {
            var o = new List<string>();
            void part(string what, Func<IEnumerable<string>> lines) { try { o.AddRange(lines()); } catch (Exception e) { o.Add($"{what}: {e.GetType().Name}: {e.Message}"); } }
            part("the cards", () =>
            {
                var all = Os.Cards.All(); var main = Os.Cards.Main(); if (all.Count == 0) return new[] { "No graphics card was found." };
                return all.Select(c => $"{(c == main ? "* " : "  ")}{c.Name} [{c.VendorId:X4}:{c.DeviceId:X4}] {c.VramMb:0} MB, driver {c.DriverShown}{(c.Driver != "" && c.Driver != c.DriverShown ? $" ({c.Driver})" : "")}{(c.Software ? ", no real card" : "")}").Append("(* games draw on it)");
            });
            part("the readings", () => Os.Cards.Describe().SelectMany(Answers));
            part("this PC", () => { var h = Os.Pc.Hardware(); return new[] { string.Join("; ", h.Where(x => Regex.IsMatch(x.Key, "^(gpu_|other_gpus|display|desktop_gpu|game_mode|power_plan|windows|system)") && x.Value != null).Select(x => $"{x.Key}: {x.Value}")) }; });
            part("the driver", () => new[] { "", "What the driver says it can do:" }.Concat(Os.Cards.DriverSays()));
            part("the system's log", () =>
            {
                // (the Lab's own program too: a driver can take the Lab down with it)
                var said = Os.Crashes.Since(DateTime.Now.AddDays(-2), Path.GetFileName(Environment.ProcessPath ?? "leonida-test-lab"), ""); int more = Math.Max(0, said.Count - 12);
                return new[] { "", $"What {Os.Name} wrote about the driver and the Lab, last 2 days:" + (said.Count == 0 ? " nothing" : more > 0 ? $" ({more} older ones left out)" : "") }.Concat(said.Skip(more));
            });
            return o;
        }

        // One card's answers; the long list of every number its driver gave stands below them, in lines that are not cut off.
        internal static IEnumerable<string> Answers(Dictionary<string, object> card)
        {
            yield return "answers: " + Json.Write(card.Where(x => !Raw.Contains(x.Key)).ToDictionary(x => x.Key, x => x.Value), false);
            foreach (var k in Raw) if (card.TryGetValue(k, out var v) && v is string all) for (int at = 0; at < all.Length; at += 600) yield return $"  {(at == 0 ? k + ": " : "")}{all.Substring(at, Math.Min(600, all.Length - at))}";
        }
        static readonly string[] Raw = { "amd_adl", "amd_raw" };

        // ---------------- the last game ----------------
        // The newest of a benchmark's files and a Play session's: <name>-ztrx.log in the results, <build>-<date>.log in "play".
        static IEnumerable<string> LastGame()
        {
            FileInfo newest(string dir, string what, string name) => !Directory.Exists(dir) ? null : new DirectoryInfo(dir).EnumerateFiles(what).Where(f => Regex.IsMatch(f.Name, name)).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
            var test = newest(Lab.Results, "*-ztrx.*", @"-ztrx\.(log|err)$"); var play = newest(Lab.R("play"), "*.log", @"-\d{8}-\d{6}\.log$");
            if (test == null && play == null) return new[] { "", "No game was played or tested yet." };
            if (play != null && (test == null || play.LastWriteTimeUtc > test.LastWriteTimeUtc))
            {
                var session = play.FullName.Substring(0, play.FullName.Length - 4); var build = Regex.Replace(play.Name, @"-\d{8}-\d{6}\.log$", "");
                return Game("Last game (Play): " + build, session, Lab.R(Path.Combine("play", build)), null, U.Lines(Path.Combine(session, "settings.txt")), play.FullName);
            }
            var label = Regex.Replace(test.Name, @"-ztrx\.(log|err)$", "");
            return Game("Last game (benchmark): " + label, Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label)), Lab.R(label), Lab.R(label + "-gpu.csv"), BugReport.AskedOf(label), Lab.R(label + "-ztrx.log"), Lab.R(label + "-ztrx.err"));
        }
        // dir: its folder with the settings check; files: what its own files' names begin with; readings: the card's; logs: the game's output.
        internal static IEnumerable<string> Game(string title, string dir, string files, string readings, IEnumerable<string> asked, params string[] logs)
        {
            var o = new List<string> { "", title }; var with = asked.ToList();
            foreach (var i in Json.L(Json.Parse(U.Read(Path.Combine(dir, "settings-check.json")) ?? ""), "items").Where(i => Regex.IsMatch(Json.S(i, "name") ?? "", "(?i)upscal|frame gen|resolution|cap|sync|ray|reflex|lag|hdr")))
                o.Add($"asked {string.Join(", ", Json.L(i, "asked"))} | {Json.S(i, "name")}: {Json.S(i, "log_says")}{(Json.At(i, "ok") is bool ok ? ok ? " (as asked)" : " (NOT as asked)" : " (can't tell)")}");
            o.AddRange(U.Lines(files + "-tools.txt").Concat(U.Lines(files + "-framegen.txt")).Concat(U.Lines(Path.Combine(dir, "tools.txt")).Where(_ => !File.Exists(files + "-tools.txt"))).Where(l => l.Trim() != "").Select(l => "  " + l));
            if (readings != null) o.Add("Readings while timed: " + Readings(U.Lines(readings)));
            var err = readings == null ? null : U.Tail(Path.ChangeExtension(readings, ".err"), 3); if (err?.Length > 0) o.AddRange(err);
            var timer = U.Lines(files + "-timer.log"); if (timer.Length == 0) o.Add("The Lab's card timer wrote no log: it was off, or it never got into the game."); else { var why = CardTimerLog.WhyNoTimes(timer); o.Add("The Lab's card timer" + (why == null ? ":" : $" gave no times: {why}")); if (CardTimerLog.NoCrashTrail(timer)) o.Add("  (a lost card would leave no trail)"); o.AddRange(Timer(timer).Select(l => "  " + l)); }
            var crash = U.Lines(files + "-gpu-crash.txt").Where(l => l.Trim() != "").Take(25).ToList(); if (crash.Count > 0) { o.Add("When the card was lost:"); o.AddRange(crash.Select(l => "  " + l)); }
            var said = OfTheCard(logs.Where(File.Exists).SelectMany(U.Lines)).ToList();
            o.Add(said.Count == 0 ? "The game's own log says nothing about the card." : "The game's own log about the card, its driver and the upscaler:"); o.AddRange(said.Select(l => "  " + l));
            return BugReport.Without(with, o);
        }
        // "power.draw [W] 35 to 212; fan.speed [%] none": what came of each reading, from <run>-gpu.csv.
        internal static string Readings(string[] csv)
        {
            if (csv.Length < 2) return csv.Length == 0 ? "no file" : "not one";
            var names = csv[0].Split(',').Select(x => x.Trim()).ToArray(); var rows = csv.Skip(1).Select(l => l.Split(',').Select(x => x.Trim()).ToArray()).ToList();
            return $"{rows.Count} rows; " + string.Join("; ", names.Select((n, i) => (n, i)).Skip(1).Select(x =>
            {
                var got = rows.Where(r => r.Length > x.i && r[x.i] != "" && !r[x.i].StartsWith("[")).Select(r => r[x.i]).ToList(); if (got.Count == 0) return x.n + " none";
                var v = got.Where(g => U.TryD(g, out _)).Select(g => U.D(g)).ToList(); var some = got.Count < rows.Count ? $" ({got.Count} of {rows.Count})" : "";
                return $"{x.n} {(v.Count == got.Count ? $"{U.F(v.Min(), "0.##")} to {U.F(v.Max(), "0.##")}" : string.Join("/", got.Distinct().Take(3)))}{some}";
            }));
        }
        // Its counts come every five seconds: the last one says it all.
        internal static IEnumerable<string> Timer(string[] log)
        {
            bool count(string l) => Regex.IsMatch(l, @"frames \d+, list"); var last = log.LastOrDefault(count);
            var rest = log.Where(l => l.Trim() != "" && !count(l) && !l.Contains("stutter")).ToList();
            return rest.Take(20).Concat(rest.Skip(Math.Max(20, rest.Count - 10))).Concat(last == null ? new string[0] : new[] { last });
        }
        const string Card = @"(?i)\b(adapter|gpu|graphics card|driver|radeon|amd|rdna|vulkan|radv|d3d12|dxgi|direct3d|agility|feature level|shader model|sm ?6|work ?graph|mesh shader|ray ?tracing|dxr|barrier|wave|fsr\d?|ffx|fidelityfx|xess|dlss|upscal\w*|frame ?gen\w*|anti-?lag|vram|video memory|budget|device (removed|lost|hung)|pso|pipelines?|out of memory|swap ?chain)\b|DEVICE_|0x887a";
        const string Bad = @"(?i)\b(error|fail\w*|warn\w*|refus\w*|unsupported|not supported|missing|not found|not there|can't|cannot|unable|invalid|lost|removed|hung|timed? ?out|fall\w* back|disabled|panick?\w*)\b";
        // The lines about the card, each kind once (numbers aside): those that tell of trouble before the others, all in the order written.
        internal static IEnumerable<string> OfTheCard(IEnumerable<string> log)
        {
            var seen = new HashSet<string>(); var all = new List<(string Line, bool Bad)>();
            foreach (var l in log) { if (!Regex.IsMatch(l, Card) || !seen.Add(Regex.Replace(l, @"[0-9a-fx]*\d[\w.:]*", "#"))) continue; all.Add((l.Trim(), Regex.IsMatch(l, Bad))); if (all.Count >= 4000) break; }
            const int most = 40; var bad = all.Count(x => x.Bad); int plain = Math.Max(most / 2, most - bad), wrong = most - Math.Min(plain, all.Count - bad);
            foreach (var x in all) { if (x.Bad ? wrong-- > 0 : plain-- > 0) yield return x.Line.Length > 220 ? x.Line.Substring(0, 220) + " …" : x.Line; }
        }
    }
}
