// One picture of each part of the benchmark: the moment it belongs to, when one is thrown away, and which run's are shown.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    // A game's memory with nothing in it but the code that tells its version and a clock: four times as fast as ours, set forward from 5 s to 12 s.
    sealed class MadeUpClock : IGameMemory
    {
        readonly System.Diagnostics.Stopwatch t = System.Diagnostics.Stopwatch.StartNew();
        public double Now { get { double s = t.Elapsed.TotalSeconds * 4; return s < 5 ? s : s + 7; } }
        public bool Read(long at, byte[] into)
        {
            if (at == 0x140000000 + StraightIn.CodeAt) StraightIn.Code.CopyTo(into, 0); else if (at == 0x140000000 + PartPictures.ClockAt) BitConverter.GetBytes((uint)(Now * 1000)).CopyTo(into, 0); else return false;
            return true;
        }
        public bool Write(long at, byte[] bytes) => false;
        public IEnumerable<long> Areas() => new long[0];
        public bool Kinds(out double ownMb, out double mappedMb, out double filesMb) { ownMb = mappedMb = filesMb = 0; return false; }
        public void Dispose() { }
    }

    sealed class Painted : IPicture
    {
        readonly Func<int, int, System.Drawing.Color> at; public Painted(Func<int, int, System.Drawing.Color> at) { this.at = at; }
        public int Width => 2064; public int Height => 1574;
        public System.Drawing.Color Pixel(int x, int y) => at(x, y);
        public IPicture Small(int w, int h, Shrink how, double cropTop) => throw new NotSupportedException();
        public byte[] Jpeg() => throw new NotSupportedException();
        public void Dispose() { }
    }

    static class PartPicturesChecks
    {
        internal static void Run(Action<string, Action> step)
        {
            void Is(object got, object want) { if (!Equals(got, want)) throw new Exception($"{got}, not {want}"); }
            step("pictures of the parts: each part's moment on the game's clock, and a picture of another moment is none", () =>
            {
                string Said(params string[] l) => string.Join(" ", PartPictures.Moments(l).Select(m => m.Name + "=" + U.F(m.At, "0.#")));
                Is(Said("settle 62", "begin 150", "zone downtown 67", "own", "car 1 2", "zone night 30", "hold 45", "own", "zone deck 44", "spin 1"), "downtown=150 night=310 deck=405");
                Is(Said("settle 62", "zone downtown 67", "zone deck 44"), "");
                var route = Runner.RouteFile("benchmark-locked"); if (File.Exists(route)) Is(string.Join(" ", PartPictures.Moments(File.ReadLines(route)).Select(m => m.Name + "=" + U.F(m.At, "0.#"))), "downtown=150 night=310 deck=433 road=570 coast=693");
                var began = PartPictures.Begun(new[] { "bench route: clock 1 start 99", "bench route: the game's own clock was at 150004 ms", "bench route: clock 1 end 100", "bench route: clock 2 start 101", "bench route: the game's own clock was at 311000 ms" });
                Is(PartPictures.Off(began, 0, 150), null); Is(PartPictures.Off(began, 1, 310) != null, true); Is(PartPictures.Off(began, 2, 433) != null, true);
            });
            step("pictures of the parts: each is taken 3 s before its part by the game's clock, also when that is set forward, and one of a part never timed is dropped", () =>
            {
                var id = "selftest-shots-" + Guid.NewGuid().ToString("N").Substring(0, 8); var game = new MadeUpClock(); var at = new List<double>(); var said = new List<string>(); void Say(string s) { lock (said) said.Add(s); }
                try
                {
                    var p = PartPictures.Start(new PartPictures(0, id, PartPictures.Moments(new[] { "settle 1", "begin 20", "zone downtown 2", "zone night 2", "zone deck 2" }), () => at.Count == 3, Say), () => game,
                        (png, drawn, moment) => { System.Threading.Thread.Sleep(at.Count * 60); if (moment() <= 0) return (null, "too late"); lock (at) at.Add(game.Now); return (() => File.WriteAllText(png, "x"), null); });
                    if (!System.Threading.SpinWait.SpinUntil(() => { lock (at) return at.Count == 3; }, 20000)) throw new Exception("only " + at.Count + ": " + string.Join(" | ", said));
                    p.Done(new[] { "bench route: clock 1 start 1", "bench route: the game's own clock was at 20001 ms", "bench route: clock 2 start 2", "bench route: the game's own clock was at 26002 ms" });
                    double early = Os.Windows.PictureDelay; double[] want = { 17, 23, 29 };
                    for (int i = 0; i < 3; i++) if (at[i] < want[i] - early * 5 - 0.1 || at[i] > want[i] + 0.15) throw new Exception($"part {i + 1} at {at[i]:0.00}, not {want[i]}");
                    Is(File.Exists(Lab.R(id + "-part-2-night.png")), true); Is(File.Exists(Lab.R(id + "-part-3-deck.png")), false); Is(said.Count(s => s.Contains(": picture of ")), 2); Is(said.Count(s => s.Contains("no picture of deck: the part was not timed")), 1);
                }
                finally { foreach (var f in Directory.GetFiles(Lab.Results, id + "*")) File.Delete(f); }
            });
            step("pictures of the parts: a wide picture on a 4:3 screen is found whole when it is stretched, between its black bars when it isn't, and a dark street is no bar", () =>
            {
                var window = new System.Drawing.Rectangle(8, 30, 2048, 1536); var wide = new System.Drawing.Size(2560, 1440); System.Drawing.Color Grey(int v) => System.Drawing.Color.FromArgb(v, v, v);
                Is(ShotCrop.Shown(new Painted((x, y) => Grey(y > 1300 ? 0 : 90)), window, wide), window);
                Is(ShotCrop.Shown(new Painted((x, y) => Grey(y >= 30 + 192 && y < 30 + 192 + 1152 ? 90 : 0)), window, wide), new System.Drawing.Rectangle(8, 222, 2048, 1152));
                Is(ShotCrop.Shown(new Painted((x, y) => Grey(0)), window, new System.Drawing.Size(1600, 1200)), window);
            });
            step("pictures of the parts: copied into the run's folder and only then taken away, a second report keeps them, the newest run's are shown, the oldest go when there are too many", () =>
            {
                var id = "selftest-parts-" + Guid.NewGuid().ToString("N").Substring(0, 8); string a = id + "-r1", b = id + "-r2", c = id + "-r3"; string Folder(string l) => Path.Combine(Lab.Export, Report.BuildName(l), Report.RunName(l));
                try
                {
                    foreach (var l in new[] { a, b, c }) Directory.CreateDirectory(Folder(l));
                    foreach (var l in new[] { a, b }) foreach (var p in new[] { "2-night", "1-downtown" }) File.WriteAllText(Lab.R($"{l}-part-{p}.png"), l);
                    string failed = Path.Combine(Folder(a), "failed"), second = Path.Combine(Folder(a), "second"); Directory.CreateDirectory(failed); Directory.CreateDirectory(second);
                    PartPictures.Copy(a, failed, Folder(a)); Directory.Delete(failed, true); Is(File.Exists(Lab.R(a + "-part-1-downtown.png")), true);   // (a report that was not finished)
                    foreach (var l in new[] { a, b, c }) { PartPictures.Copy(l, Folder(l), Folder(l) + "-none"); PartPictures.Copied(l, Folder(l)); }
                    PartPictures.Copy(a, second, Folder(a)); Is(Directory.GetFiles(second).Length, 2); Directory.Delete(second, true);
                    var of = PartPictures.Of($"{a}|{b}|{c}"); Is(string.Join(" ", of.Select(p => p.Name)), "City Night"); Is(File.ReadAllText(of[0].File), b); Is(PartPictures.Of(c).Count, 0); Is(File.Exists(Lab.R(a + "-part-1-downtown.png")), false);
                    File.WriteAllText(Lab.R(c + "-part-1-downtown.png.bmp"), ""); PartPictures.Forget(b, Folder(b)); Is(File.Exists(Lab.R(c + "-part-1-downtown.png.bmp")), false); Is(PartPictures.Of(b).Count, 0); Is(PartPictures.Of(a).Count, 2);
                    var day = new DateTime(2026, 12, 28); Is(string.Join(" ", PartPictures.TooMany(new[] { ("old", 5L, day), ("new", 5L, day.AddDays(2)), ("mid", 5L, day.AddDays(1)) }, 10)), "old");
                }
                finally { foreach (var l in new[] { a, b, c }) if (Directory.Exists(Folder(l))) Directory.Delete(Folder(l), true); foreach (var f in Directory.GetFiles(Lab.Results, id + "*")) File.Delete(f); try { Directory.Delete(Path.Combine(Lab.Export, Report.BuildName(a))); } catch (IOException) { } }
            });
        }
    }
}
