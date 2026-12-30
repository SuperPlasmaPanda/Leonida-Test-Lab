// One picture of each part of the benchmark, to lay two builds over each other (Compare, Pictures).
//
// Taken in the wait before a part is timed: its camera stands at the part's first point then, the cars are on their way by the game's clock,
// and no frame counts. Every run times a part at the same moment of the game's own clock (the route's begin, bench.rs `begins`), so a
// picture so long before that moment shows the same thing in every build. The clock is read from the game's memory, read only.
// It is kept as it was drawn (PNG, nothing lost), made into that file only when the flight is over, and stays on this PC: it is no part of
// a shared result or a bug report. A picture that can't be had is said, and the run counts all the same.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Ltl
{
    sealed class PartPictures
    {
        // So long before a part's timing, in seconds of the game's clock. (Its picture has come up by then, also in a slow build, and what
        // is left is enough to be done in a fast one)
        internal const double Before = 3.0;
        internal const long ClockAt = 0xABBEF40;        // (the game's own clock, ms, from the start of its image: version 1.0.2.1, the one StraightIn.Image looks for)
        const long Most = 2L << 30;            // (all runs' pictures together: the oldest go)

        readonly int pid; readonly string label; readonly List<(string Name, double At)> parts; readonly Func<bool> over; readonly Action<string> say;
        readonly List<(int Part, double Asked, double Left, Action Make)> taken = new List<(int, double, double, Action)>(); Thread thread;

        Func<IGameMemory> memory; Func<string, Size, Func<int>, (Action Make, string Why)> keep;
        internal PartPictures(int pid, string label, List<(string, double)> parts, Func<bool> over, Action<string> say) { this.pid = pid; this.label = label; this.parts = parts; this.over = over; this.say = say; }

        // Returns at once. null: this route has no fixed moments.
        internal static PartPictures Start(int pid, string label, string routeFile, Func<bool> over, Action<string> say)
        {
            var parts = string.IsNullOrEmpty(routeFile) ? new List<(string, double)>() : Moments(File.ReadLines(routeFile)); if (parts.Count < 2) { say($"{label}: no pictures of the parts: this route has no fixed moments"); return null; }
            return Start(new PartPictures(pid, label, parts, over, say));
        }
        // memory, keep: a self-check's, in place of a game's.
        internal static PartPictures Start(PartPictures p, Func<IGameMemory> memory = null, Func<string, Size, Func<int>, (Action Make, string Why)> keep = null)
        {
            p.memory = memory ?? (() => Os.GameMemory.Open(p.pid)); p.keep = keep ?? ((png, drawn, moment) => (Os.Windows.KeepPicture(p.pid, png, drawn, moment, out var why), why)); p.thread = new Thread(p.Watch) { IsBackground = true, Name = "part pictures" }; p.thread.Start(); return p;
        }

        // When each part is timed, on the game's clock in seconds: as bench.rs works it out (Route::begins). None: a route without such moments.
        internal static List<(string Name, double At)> Moments(IEnumerable<string> route)
        {
            double begin = -1, settle = 0; var zones = new List<(string Name, double Seconds, double? Hold, bool Own)>();
            foreach (var line in route)
            {
                var w = line.Split(new[] { ' ' }, 4, StringSplitOptions.RemoveEmptyEntries); if (w.Length == 0) continue; int last = zones.Count - 1;
                if (w[0] == "begin" && w.Length > 1) begin = U.D(w[1]);
                else if (w[0] == "settle" && w.Length > 1) settle = U.D(w[1]);
                else if (w[0] == "zone" && w.Length > 2) zones.Add((w[1], U.D(w[2]), null, false));
                else if (w[0] == "hold" && w.Length > 1 && last >= 0) zones[last] = (zones[last].Name, zones[last].Seconds, U.D(w[1]), zones[last].Own);
                else if (w[0] == "own" && last >= 0) zones[last] = (zones[last].Name, zones[last].Seconds, zones[last].Hold, true);
            }
            var at = new List<(string, double)>(); if (begin < 0) return at; double t = begin;
            for (int i = 0; i < zones.Count; t += zones[i].Seconds, i++) { if (i > 0) t += (zones[i].Hold ?? settle) + 3 + (zones[i].Own ? 45 : 0); at.Add((zones[i].Name, t)); }   // (3 and 45: SPARE and MAKING there)
            return at;
        }

        void Watch()
        {
            try
            {
                using var m = memory(); long image = m == null ? 0 : StraightIn.Image(m, true); var four = new byte[4];
                if (image == 0) { say($"{label}: no pictures of the parts: this game's clock can't be read"); return; }
                double Clock() => m.Read(image + ClockAt, four) ? BitConverter.ToUInt32(four, 0) / 1000.0 : double.NaN;
                for (int i = 0; i < parts.Count; i++)
                {
                    var wall = Stopwatch.StartNew(); double since = Clock(), rate = 1;
                    // Comes back with what is left to the timing once that is no more than this (in s of the game's clock, and in our own s on top); 0: the game or the run is over.
                    double Until(double left, double ours)
                    {
                        while (true)
                        {
                            double now = Clock(), rest = parts[i].At - now; if (over() || double.IsNaN(now)) return 0;
                            // (the game's clock against ours: in the last seconds each frame counts a 30th of a second, however long it takes)
                            if (wall.ElapsedMilliseconds >= 200) { double r = (now - since) / wall.Elapsed.TotalSeconds; if (r > 0.2 && r < 5) rate = r; since = now; wall.Restart(); }
                            if (rest <= left + ours * rate) return rest;
                            Thread.Sleep(rest > 9 ? 200 : 2);
                        }
                    }
                    double soon = Until(Before, 2), rest = soon; if (soon == 0) return;
                    if (soon < 1) { say($"{label}: no picture of {Shown(i)}: its moment was missed"); continue; }
                    var drawn = HeldSettings.Drawn(m, image); if (i == 0) say($"{label}: pictures of the parts: " + (drawn.IsEmpty ? "the size the game draws is not known, so in the size of its window" : OperatingSystem.IsLinux() ? $"in the size the game shows on the screen; it draws {drawn.Width}x{drawn.Height}" : $"in the size the game draws, {drawn.Width}x{drawn.Height}"));
                    // (done, or given up, before the timing begins)
                    var (make, why) = keep(Lab.R(FileName(label, i)), drawn, () => (int)Math.Max(0, Math.Min(1500, 1000 * ((rest = Until(Before, Os.Windows.PictureDelay)) / rate - 0.3))));
                    if (rest == 0) return;
                    if (make == null) say($"{label}: no picture of {Shown(i)}: {why}"); else lock (taken) taken.Add((i, rest, parts[i].At - Clock(), make));
                }
            }
            catch (Exception e) { Diagnostics.Log("part pictures", e, label); }
        }
        string Shown(int i) => FlightPlaces.Shown(parts[i].Name).ToLowerInvariant();
        string FileName(string label, int i) => $"{label}-part-{i + 1}-{Regex.Replace(parts[i].Name, @"[^\w]", "")}.png";

        // The flight is over: the files are made. routeLog: what the flight said, with the clock each part was really timed at.
        internal void Done(IEnumerable<string> routeLog)
        {
            thread.Join(3000); var began = Begun(routeLog);
            lock (taken)
                foreach (var (i, rest, left, make) in taken)
                    try
                    {
                        make();
                        if (Off(began, i, parts[i].At) is string off) { File.Delete(Lab.R(FileName(label, i))); say($"{label}: no picture of {Shown(i)}: {off}"); }
                        else say(FormattableString.Invariant($"{label}: picture of {Shown(i)}: asked for {rest:0.00} s before its timing by the game's clock, done {left:0.00} s before it"));
                    }
                    catch (Exception e) { say($"{label}: no picture of {Shown(i)}: {e.Message}"); }
        }
        // The game's clock as each part began (a part that began again: as it did last), by its number.
        internal static Dictionary<int, double> Begun(IEnumerable<string> routeLog)
        {
            var d = new Dictionary<int, double>(); int zone = 0;
            foreach (var l in routeLog)
                if (Regex.Match(l, @"bench route: clock (\d+) start ") is { Success: true } c) zone = int.Parse(c.Groups[1].Value);
                else if (zone > 0 && Regex.Match(l, @"the game's own clock was at (\d+) ms") is { Success: true } ms) { d[zone] = U.D(ms.Groups[1].Value) / 1000; zone = 0; }
            return d;
        }
        // Why a part's picture is not of the moment it should be; null: it is.
        internal static string Off(Dictionary<int, double> began, int part, double at) =>
            !began.TryGetValue(part + 1, out var was) ? "the part was not timed" : Math.Abs(was - at) > 0.3 ? "the part was timed at another moment than in other runs" : null;

        // ---- afterwards ----
        const string Pattern = "part-*.png";
        // Before a run: an earlier try's of this name, and what any run left unmade because the Lab was closed in the middle of it (.bmp, 11 MB each at 1440p).
        internal static void Forget(string label, string folder) { foreach (var f in Own(label).Concat(In(folder)).Concat(Directory.GetFiles(Lab.Results, "*-" + Pattern + ".bmp")).Distinct()) File.Delete(f); }
        static string[] Own(string label) => Directory.GetFiles(Lab.Results, label + "-" + Pattern + "*");   // (also what a try that broke off left)
        static string[] In(string folder) => Directory.Exists(folder) ? Directory.GetFiles(folder, Pattern) : new string[0];
        // Into the run's folder and the oldest of all runs away when they take too much room.
        // A copy first: a report that can't be finished is thrown away with all that is in it, and is written again later. (was: the run's
        // folder this one takes the place of. A report made a second time brings the pictures the first one had)
        internal static void Copy(string label, string folder, string was)
        {
            foreach (var f in In(was)) File.Copy(f, Path.Combine(folder, Path.GetFileName(f)), true);
            foreach (var f in Own(label).Where(f => f.EndsWith(".png"))) File.Copy(f, Path.Combine(folder, Path.GetFileName(f).Substring(label.Length + 1)), true);
        }
        // The report stands: the first ones go.
        internal static void Copied(string label, string folder)
        {
            var mine = Own(label).Where(f => f.EndsWith(".png") && File.Exists(Path.Combine(folder, Path.GetFileName(f).Substring(label.Length + 1)))).ToList(); if (mine.Count == 0) return;
            foreach (var f in mine) File.Delete(f);
            foreach (var f in TooMany(new DirectoryInfo(Lab.Export).EnumerateFiles(Pattern, SearchOption.AllDirectories).Select(f => (f.FullName, f.Length, f.LastWriteTimeUtc)), Most)) File.Delete(f);
        }
        internal static List<string> TooMany(IEnumerable<(string File, long Bytes, DateTime At)> all, long most)
        {
            long sum = 0; return all.OrderByDescending(f => f.At).Where(f => (sum += f.Bytes) > most).Select(f => f.File).ToList();
        }
        // A run's, or the newest run's of several that has any (labels: a|b|c): the part's name and its picture, in the order they were flown.
        public static List<(string Name, string File)> Of(string labels)
        {
            foreach (var l in labels.Split('|').Reverse()) if (InFolder(Path.Combine(Lab.Export, Report.BuildName(l), Report.RunName(l))) is { Count: > 0 } found) return found;
            return new List<(string, string)>();
        }
        internal static List<(string Name, string File)> InFolder(string folder) =>
            In(folder).Select(f => (Name: Regex.Match(Path.GetFileName(f), @"^part-\d+-(\w+)\.png$"), File: f)).Where(x => x.Name.Success).OrderBy(x => x.File, StringComparer.Ordinal).Select(x => (FlightPlaces.Shown(x.Name.Groups[1].Value), x.File)).ToList();
    }
}
