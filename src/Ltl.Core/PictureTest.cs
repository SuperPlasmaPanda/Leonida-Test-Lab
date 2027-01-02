// The picture test: what builds look like, side by side. One start of the game goes to each spot of a route (places/spots.txt), whose cars,
// people, time and weather are the same in every run, and a picture is taken there as in each part of the benchmark (PartPictures).
// Nothing is timed, so such a run is on no leaderboard and never shared. There is no score: people judge (Ui/PictureQuality.cs).
//   Lines    what a run is started with: 4K and DLAA, in the build's own names
//   Quality  what the game really drew with, from its memory and its log: a build that can't do DLAA is labelled, not refused
//   Marked   the second picture, in colour only where it differs from the first
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class PictureTest
    {
        internal const string Route = "picture-spots" + LockedTest.Suffix, NotTimed = "a picture test: nothing in it is timed";

        // Whether a route takes pictures instead of being timed: the Lab's own, or one of this PC's to look for new spots (picture-...-locked.txt).
        internal static bool Is(string route) => Path.GetFileNameWithoutExtension((route ?? "").Trim()) is var n && n.StartsWith("picture-", StringComparison.OrdinalIgnoreCase) && LockedTest.Is(n);
        static List<(string Name, double At)> Moments() { var f = RouteBench.Route(Route); return File.Exists(f) ? PartPictures.Moments(File.ReadLines(f)) : new List<(string, double)>(); }
        internal static int Spots() => Moments().Count;
        // About how long a run takes: the last spot's moment, and the game's start and end.
        internal static int Minutes() => (int)Math.Ceiling(Moments().Select(m => m.At).DefaultIfEmpty().Last() / 60) + 3;

        // ---- what a run is started with ----
        // Each build as its maker ships it, all at one size, drawn in full and without motion blur (which every test turns off). DLAA is DLSS at
        // the shown size: a build with a scale of its own is told that, one that only knows the word, the word; the rest draw without an
        // upscaler, with the anti-aliasing they have. A build that comes with Ray Reconstruction keeps it. (dlss: the card can do it.)
        internal const string Size = "3840x2160";
        internal static List<string> Lines(SameSettings.Build b, bool dlss)
        {
            string key(string id) => SameSettings.Key(SameSettings.Of(id), b); string size = key("resolution"), up = key("upscaler"), scale = key("scale"); var l = new List<string>();
            if (size != null) l.Add(size + "=" + Size);
            if (up != null)
            {
                var own = b.Now(up).Trim().ToLowerInvariant(); bool full = scale != null && b.Has("dlss");
                l.Add(up + "=" + (dlss && full ? own.StartsWith("dlss") ? own : "dlss" : dlss && b.Has("dlaa") ? "dlaa" : "off"));
            }
            if (scale != null) l.Add(scale + "=1");
            return l;
        }
        // The file of the queue. (No recordings: they slow the game down, and nothing is timed.)
        internal static List<string> Queued(string name, string build, string tree, string mode, IEnumerable<string> lines) =>
            new[] { name + "-r1", $"WHY=Pictures of {build}, to compare how builds look (not ranked)", "REPO=" + tree, "AUTO=1", "LAUNCHER=1", "ARGS=--console " + mode, "ROUTE=" + Route, "TOOLS=0" }.Concat(lines).ToList();

        // ---- what a run left ----
        internal sealed class Taken { public string Label, Build, Quality; public DateTime At; public List<(string Name, string File)> Files = new List<(string, string)>(); public Dictionary<string, string> Game = new Dictionary<string, string>(); }
        // Every run with pictures of the spots, newest first.
        internal static List<Taken> All()
        {
            var all = new List<Taken>(); if (!Directory.Exists(Lab.Export)) return all;
            foreach (var dir in Directory.GetDirectories(Lab.Export).Where(d => !Path.GetFileName(d).StartsWith('.')).SelectMany(Directory.GetDirectories))
                try { if (Of(dir) is Taken t) all.Add(t); } catch (Exception e) { Diagnostics.Log("a run's pictures", e, dir); }
            return all.OrderByDescending(t => t.At).ToList();
        }
        internal static Taken Of(string dir)
        {
            var files = PartPictures.InFolder(dir); if (files.Count == 0) return null;
            var run = Json.Parse(U.Read(Path.Combine(dir, "run.json"))); if (!Is(Json.S(run, "route"))) return null; var check = U.Read(Path.Combine(dir, "settings-check.json"));
            var t = new Taken { Label = Json.S(run, "label"), Build = Json.S(run, "benchmark_build") ?? Json.S(run, "build"), Files = files, At = DateTime.TryParse(Json.S(run, "started"), U.Inv, System.Globalization.DateTimeStyles.None, out var at) ? at : File.GetLastWriteTime(files[0].File) };
            t.Game = HeldSettings.Of(t.Label); var u = check == "" ? null : Json.At(Json.Parse(check), "upscaler");
            t.Quality = Quality(t.Game, Json.S(u, "kind"), u == null ? 0 : Json.N(u, "ratio") ?? SettingsMode(u) ?? 0); return t;
        }
        static double? SettingsMode(object upscaler) => Upscale.RatioOf(Json.S(upscaler, "mode")) is > 0 and var r ? r : null;

        // In a few words, from the game's memory (the size shown and the size drawn) and what the log says of the upscaler (its name, and
        // how much of the size it draws at; 0: not told).
        internal static string Quality(Dictionary<string, string> game, string upscaler, double ratio)
        {
            game.TryGetValue("picture size", out var shown); game.TryGetValue("drawn at", out var drawn); var size = shown == null ? "" : ", " + shown.Replace("x", " × ");
            bool? full = shown != null && drawn != null ? shown == drawn : ratio > 0 ? ratio >= 0.99 : null; bool dlaa = full == true && upscaler == "dlss";
            if (full == null) return "not known if DLAA was on" + size;
            if (full == false) return "NOT full resolution: " + (drawn != null ? $"drawn at {drawn.Replace("x", " × ")}, shown at {shown.Replace("x", " × ")}" : $"drawn at {ratio * 100:0}% of the size");
            return (dlaa ? "DLAA" : upscaler != null ? Upscale.Name(upscaler) + " at full resolution, no DLAA" : "full resolution, no DLAA seen") + size;
        }
        // The game's own settings two runs don't share: name, the first's, the second's.
        internal static List<(string Name, string A, string B)> Differ(Taken a, Taken b) =>
            a.Game.Count == 0 || b.Game.Count == 0 ? new List<(string, string, string)>() : a.Game.Keys.Intersect(b.Game.Keys).Where(k => a.Game[k] != b.Game[k] && k != "drawn at" && k != "wanted fps" && k != "frame limit" && k != "vsync").Select(k => (k, a.Game[k], b.Game[k])).ToList();

        // ---- the changes ----
        internal const int Block = 8, Enough = 10;
        // B's pixels (0xRRGGBB, row by row) where it differs from A, and A in dark grey elsewhere. Looked at in squares, so that grain of a
        // pixel or two is none: a square is marked when its pixels differ by Enough of 255 on average. share: how much of the picture is marked.
        internal static int[] Marked(int[] a, int[] b, int width, out double share)
        {
            if (a.Length != b.Length || width <= 0 || a.Length % width != 0) throw new ArgumentException("two pictures of different sizes");
            int height = a.Length / width, marked = 0; var o = new int[a.Length];
            for (int y0 = 0; y0 < height; y0 += Block)
                for (int x0 = 0; x0 < width; x0 += Block)
                {
                    int x1 = Math.Min(width, x0 + Block), y1 = Math.Min(height, y0 + Block); long sum = 0;
                    for (int y = y0; y < y1; y++) for (int i = y * width + x0; i < y * width + x1; i++) sum += Math.Abs((a[i] >> 16 & 255) - (b[i] >> 16 & 255)) + Math.Abs((a[i] >> 8 & 255) - (b[i] >> 8 & 255)) + Math.Abs((a[i] & 255) - (b[i] & 255));
                    int n = (x1 - x0) * (y1 - y0); bool differs = sum >= 3L * Enough * n; if (differs) marked += n;
                    for (int y = y0; y < y1; y++) for (int i = y * width + x0; i < y * width + x1; i++) { int g = ((a[i] >> 16 & 255) * 3 + (a[i] >> 8 & 255) * 6 + (a[i] & 255)) / 30; o[i] = differs ? b[i] & 0xFFFFFF : g << 16 | g << 8 | g; }
                }
            share = (double)marked / a.Length; return o;
        }
    }
}
