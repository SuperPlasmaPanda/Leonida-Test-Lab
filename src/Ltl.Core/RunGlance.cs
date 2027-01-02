// One run at a glance, for a person who has never tested a build (the first test's result page, ResultPage.cs): how steady it
// was, its fps over time, what held it back, the memory it used, what it ran with, and its pictures. All of it comes from
// what the run left behind; what it did not leave is not here, so the page has no empty places.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    sealed class RunGlance
    {
        public sealed class Fact { public string Name, Says, Tip; public bool Wrong; }   // (Wrong: the build did not do what the test asked)
        public string Steady;                                                             // how steady it was, in a sentence
        public double Seconds;
        public List<(double At, double Fps)> Line = new List<(double, double)>();         // its fps, half a second each
        public List<(string Name, double From, double To, double Fps)> Parts = new List<(string, double, double, double)>();   // a benchmark's parts, in seconds of that line; empty: one place only
        public List<(double At, double Ms)> Stutters = new List<(double, double)>();      // each with its longest frame
        public List<Fact> Facts = new List<Fact>();
        public List<string> Pictures = new List<string>();

        // Reads the run's files: never on the window's own thread.
        public static RunGlance Of(string label)
        {
            var dir = Report.RunDir(label); if (dir == null) return null;
            var run = SavedResult.ReadReport(label); var g = new RunGlance();
            if (Data.FramesOf(label) is { } frames) g.Time(frames.Ms, frames.Places);
            if (g.Seconds > 0) g.Steady = InWords(g.Stutters, g.Seconds);
            g.Held(Frames.LimitOf(Json.At(run, "frames")));
            g.Memory(dir, Json.At(run, "pc"));
            g.Settings(SettingsRows.Load(dir, label));
            g.Pictures = TimedPictures(dir, U.Lines(Lab.R(label + "-timed.txt")));
            return g;
        }

        // ---------------- how steady ----------------
        const double Step = 0.5;
        internal void Time(double[] ms, IList<object> places = null)
        {
            var slow = Frames.Slow(ms, places); double at = 0, from = 0, spent = 0; int count = 0;
            for (int i = 0; i < ms.Length; i++)
            {
                at += ms[i] / 1000; spent += ms[i]; count++;
                // (slow frames right behind each other are one stutter: Frames.Hitches)
                if (slow[i]) { if (i > 0 && slow[i - 1]) Stutters[^1] = (Stutters[^1].At, Math.Max(Stutters[^1].Ms, ms[i])); else Stutters.Add((at, ms[i])); }
                if (at - from >= Step) { Line.Add(((from + at) / 2, count * 1000 / spent)); from = at; spent = 0; count = 0; }
            }
            Seconds = at;
            var ranges = FlightPlaces.Ranges(ms, places); if (ranges.Count < 2) return; double end = 0;
            foreach (var (r, place) in ranges.Zip(places)) { double began = end; for (int i = r.From; i < r.To; i++) end += ms[i] / 1000; Parts.Add((FlightPlaces.Shown(r.Name), began, end, Json.N(place, "fps_median") ?? 0)); }
        }
        internal static string InWords(List<(double At, double Ms)> stutters, double seconds)
        {
            string during = $" in {seconds:0} seconds"; if (stutters.Count == 0) return "Steady: no stutters" + during + ".";
            double longest = stutters.Max(s => s.Ms), aMinute = stutters.Count * 60 / seconds; bool brief = longest < 150;
            var how = brief && aMinute <= 10 ? "Mostly steady" : longest >= 500 || aMinute > 30 ? "Not steady" : "A bit uneven";
            return $"{how}: {stutters.Count}{(brief ? " short" : "")} stutter{(stutters.Count == 1 ? "" : "s")}{during}{(brief ? "" : $", the longest {U.F(longest / 1000, "0.0")} s")}.";
        }

        // ---------------- the facts ----------------
        void Add(string name, string says, string tip = null, bool wrong = false) => Facts.Add(new Fact { Name = name, Says = says, Tip = tip, Wrong = wrong });
        internal void Held(string by)
        {
            var says = by == "CPU" ? "The processor" : by == "GPU" ? "The graphics card" : by == "both" ? "Graphics card and processor equally" : null;
            if (says != null) Add("What limits the fps", says, "The part that needs the longest for each frame. A faster one, or less work for it, gives more fps");
        }
        internal void Memory(string dir, object pc)
        {
            var card = U.Csv(Data.CardCsvIn(dir)); var activity = U.Csv(Path.Combine(dir, "pc-activity.csv"));
            static List<double> Column(List<Dictionary<string, string>> rows, string starts)
            {
                var key = rows.Count == 0 ? null : rows[0].Keys.FirstOrDefault(k => k.Trim().StartsWith(starts));
                return key == null ? new List<double>() : rows.Select(r => r.Get(key)).Where(v => U.TryD(v, out _)).Select(v => U.D(v)).ToList();
            }
            string Gb(double used, double all) => all > 0 ? $"{U.F(used, "0.0")} of {U.F(all, "0")} GB" : U.F(used, "0.0") + " GB";
            var used = Column(card, "memory.used"); if (used.Count == 0) used = Column(activity, "vram_used_mb"); var total = Column(card, "memory.total");
            if (used.Count > 0 && used.Max() > 0) Add("Graphics memory used", Gb(used.Max() / 1024, total.Count > 0 ? total.Max() / 1024 : Json.N(pc, "gpu_vram_gb") ?? 0), "The most at one moment, by the game and everything else that was open");
            var free = Column(activity, "ram_free_mb"); double ram = Json.N(pc, "ram_gb") ?? 0;
            if (free.Count > 0 && ram > free.Min() / 1024) Add("RAM used", Gb(ram - free.Min() / 1024, ram), "The most at one moment, by the game and everything else that was open");
        }
        internal void Settings(SettingsRows.Page page)
        {
            if (page == null) return; var off = new List<string>();
            foreach (var r in page.Rows)
            {
                if (string.IsNullOrEmpty(r.Got) || r.Got == SettingsRows.Silent) continue; bool wrong = r.State == "bad";
                switch (r.Name)
                {
                    case LeftOut.Name: if (r.State == "warn") Add(r.Name, r.Got, r.Tip); break;   // (only when there is something to tell)
                    case "Resolution": Add("Resolution", r.Got, r.Tip, wrong); break;
                    case "Upscaler":
                        // ("DLSS, 0.50 (1920×1088)": the kind, the share of the output, the size it draws at. No kind: the size is the game's own word)
                        var m = Regex.Match(r.Got, @"^(?:([^,(]+), )?[\d.]+ \((\d+×\d+)\)$");
                        if (m.Success) Add("Drawn at", m.Groups[2].Value + (m.Groups[1].Success ? ", enlarged by " + m.Groups[1].Value : ""), r.Tip, wrong); else Add(r.Name, r.Got, r.Tip, wrong);
                        break;
                    case "Frame cap": case "Frame generation": case "Motion blur":
                        if (!wrong && (r.Got == "Off" || r.Got == "Uncapped")) off.Add(r.Name.ToLowerInvariant()); else Add(r.Name, r.Got, r.Tip, wrong);
                        break;
                }
            }
            if (off.Count > 0) { var all = string.Join(", ", off); Add("Turned off", char.ToUpperInvariant(all[0]) + all.Substring(1), "Off in every test, so that builds can be compared"); }
        }

        // ---------------- its pictures ----------------
        // The second of the run a picture was taken at; -1: its name doesn't tell.
        static double AtOf(string file) => Regex.Match(Path.GetFileName(file), @"-at-(\d+)s") is { Success: true } m ? U.D(m.Groups[1].Value) : -1;
        // One picture of each part of a benchmark, taken while it was timed, the nearest to the part's middle; null where a part has none.
        internal static List<string> PictureOfEachPart(string dir, IEnumerable<string> timed)
        {
            var lines = timed.ToArray(); var parts = FlightTrim.Zones(lines, "zones"); if (parts.Count < 2 || !U.TryD(U.Key(lines, "from_s"), out var from) || !Directory.Exists(dir)) return new List<string>();
            var all = Directory.GetFiles(dir, "screenshot-at-*s.jpg").Select(f => (File: f, At: AtOf(f) - from)).ToList();
            return parts.Select(z => all.Where(f => f.At >= z.From && f.At <= z.To).OrderBy(f => Math.Abs(f.At - (z.From + z.To) / 2)).FirstOrDefault().File).ToList();
        }
        // Three from the timed seconds, else the one of the moment the timing began or ended.
        internal static List<string> TimedPictures(string dir, IEnumerable<string> timed)
        {
            if (PartPictures.InFolder(dir) is { Count: >= 3 } own) return new List<string> { own[0].File, own[own.Count / 2].File, own[^1].File };
            if (U.TryD(U.Key(timed, "from_s"), out var from) && U.TryD(U.Key(timed, "seconds"), out var seconds))
            {
                var during = Directory.GetFiles(dir, "screenshot-at-*s.jpg").Select(f => (File: f, At: AtOf(f)))
                    .Where(x => x.At >= from && x.At <= from + seconds).OrderBy(x => x.At).Select(x => x.File).ToList();
                // (a benchmark: one of its first, its middle and its last part, each from the middle of that part. Between two parts the picture is dark)
                var parts = FlightTrim.Zones(timed.ToArray(), "zones");
                if (parts.Count >= 3)
                {
                    var of = new[] { parts[0], parts[parts.Count / 2], parts[^1] }.Select(z => during.Select(f => (File: f, At: AtOf(f) - from)).Where(f => f.At >= z.From && f.At <= z.To).OrderBy(f => Math.Abs(f.At - (z.From + z.To) / 2)).FirstOrDefault().File).Where(f => f != null).ToList();
                    if (of.Count > 0) return of.Count == 3 ? of : of.Take(1).ToList();
                }
                if (during.Count >= 3) return new List<string> { during[0], during[during.Count / 2], during[^1] };
                if (during.Count > 0) return during.Take(1).ToList();
            }
            return new[] { "screenshot-deck.jpg", "screenshot-end.jpg" }.Select(n => Path.Combine(dir, n)).Where(File.Exists).Take(1).ToList();
        }
    }
}
