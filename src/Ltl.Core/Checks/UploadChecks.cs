using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Ltl
{
    // The same example uploads through the Lab's rules and the relay's. tools/report-relay/fixtures/uploads.json holds what the
    // Lab makes of the runs below and what it says about sharing them; the relay's test.mjs asks the relay about each. A run
    // the Lab shares must be one the relay takes, and a limit both have must be the same limit.
    //     LTL_WRITE_UPLOADS=<file> selftest     writes the file again (after a change of the upload that is meant)
    static class UploadChecks
    {
        static Dictionary<string, object> D(params object[] kv) { var d = new Dictionary<string, object>(); for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1]; return d; }

        // Frames of ms, every 50th of slow ms, for so many seconds; and the run and settings check that go with them.
        static double[] Of(double ms, double slow, double seconds) { var l = new List<double>(); for (double at = 0; at < seconds * 1000; at += l[l.Count - 1]) l.Add(l.Count % 50 == 49 ? slow : ms); return l.ToArray(); }
        static Dictionary<string, object> Run(double[] frames, string route = "", params string[] extra)
        {
            var sorted = frames.OrderBy(x => x).ToArray(); double At(double q) => sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * q))]; double mid = At(0.5);
            return D("counted", true, "route", route, "build", "vodka-0.9.1", "exe", "", "build_fingerprint", "0011223344556677", "test_lab_version", "3.2.0", "locked", true, "motion_blur", "off",
                "frames", D("fps_median", 1000 / mid, "fps_average", 1000 / frames.Average(), "fps_1pct_low", 1000 / At(0.99), "fps_01pct_low", 1000 / At(0.999), "stutters", 3.0, "frametime_p99_ms", At(0.99), "seconds", frames.Sum() / 1000,
                    "cpu_busy_ms_median", mid * 0.7, "gpu_busy_ms_median", mid * 0.95),
                "extra_settings", extra.Cast<object>().ToList(), "measurement", D("key", (route == "" ? "v1" : Measurement.LockedKind) + "/deck/44///1"),
                "pc", D("gpu", "NVIDIA GeForce RTX 5070 Ti", "gpu_vram_gb", 16.0, "cpu", "AMD Ryzen 7 7800X3D", "ram_gb", 32.0, "gpu_driver", "617.14", "windows", "Windows 11 Pro 26100"),
                "gpu_card", D("name", "NVIDIA GeForce RTX 5070 Ti", "maker", "nvidia"));
        }
        static Dictionary<string, object> Check(string kind = null, string mode = "quality") => D("upscaler", D("mode", mode, "ratio", 0.667, "ray_reconstruction", kind == null, "output_width", 2560.0, "output_height", 1440.0, "kind", kind), "items", new List<object>());

        static object Case(string name, Dictionary<string, object> run, Dictionary<string, object> check, double[] frames)
        {
            var up = Community.Make(run, check, "fedcba9876543210", "0011223344556677", frames); up["system"] = "windows";   // (the same file on both systems)
            return D("name", name, "lab_says", Community.Why(run, check, frames, 144), "upload", up);
        }
        static List<object> Cases()
        {
            var usual = Of(24.27, 33.9, 44); var list = new List<object>();
            void Add(string name, Dictionary<string, object> run, Dictionary<string, object> check = null, double[] frames = null) => list.Add(Case(name, run, check ?? Check(), frames ?? usual));
            Add("a deck spin", Run(usual));
            Add("a camera flight", Run(usual, LockedTest.Flight));
            // (the five parts, each with its own numbers, and the average of them as the run's)
            Dictionary<string, object> Whole(double seconds) { var parts = new (string Name, double[] F)[] { ("downtown", Of(24.27, 33.9, seconds)), ("night", Of(23.1, 31.4, 30)), ("deck", Of(20.45, 28.1, 44)), ("road", Of(22.6, 35.2, 30)), ("coast", Of(21.3, 29.7, 30)) }; var all = parts.SelectMany(p => p.F).ToArray(); var run = Run(all, LockedTest.Benchmark);
                run["places"] = parts.Select(p => (object)Part(p.Name, p.F)).ToList(); run["frames"] = FlightPlaces.Overall((Dictionary<string, object>)run["frames"], Json.L(run, "places")); run["all"] = all; return run; }
            Dictionary<string, object> Part(string name, double[] f) { var p = new Dictionary<string, object>((Dictionary<string, object>)Run(f)["frames"]); p["name"] = name; p["frames"] = (double)f.Length; return p; }
            void Five(string name, double seconds, Action<Dictionary<string, object>> change = null) { var run = Whole(seconds); var all = (double[])run["all"]; change?.Invoke(run); Add(name, run, null, all); }
            Five("the benchmark", 67); Five("the benchmark, not locked", 67, r => r.Remove("locked")); Five("the benchmark with motion blur", 67, r => { r.Remove("locked"); r["motion_blur"] = "on"; }); Five("the benchmark, its first part cut short", 19.3);
            Add("XeSS, balanced", Run(usual), Check("xess", "balanced"));
            var old = Run(usual); old.Remove("locked"); old.Remove("motion_blur"); Add("the older version of the test", old);
            var free = Run(usual); free.Remove("locked"); Add("a test that could not be locked, without motion blur", free);
            var blurred = Run(usual); blurred["motion_blur"] = "on"; Add("a locked test with motion blur", blurred);
            var fast = Of(5.13, 7.4, 44); Add("a fast PC", Run(fast), null, fast);
            var slow = Of(95.3, 140.2, 44); Add("a slow PC", Run(slow), null, slow);
            var brief = Of(24.27, 33.9, 19.6); Add("the shortest test", Run(brief), null, brief);
            var under = Of(24.27, 33.9, 19.3); Add("just under the shortest", Run(under), null, under);
            var why = Run(usual, "", "BEER_PRESENT_QUEUE=0"); why["board_why"] = "BEER_PRESENT_QUEUE: crashes  when <on>"; Add("a changed setting with its reason", why);
            Add("a folder and a name in a setting", Run(usual, "", @"BEER_WHERE=C:\Users\max\x y\z", "BEER_NAME=max"));
            Add("one setting given twice", Run(usual, "", "BEER_THIN=1", "BEER_THIN=2"));
            Add("a value of 60 letters", Run(usual, "", "BEER_LIST=" + new string('a', 60))); Add("a value of 61 letters", Run(usual, "", "BEER_LIST=" + new string('a', 61)));
            Add("a setting's name of 60 letters", Run(usual, "", "BEER_" + new string('A', 55) + "=1")); Add("a setting's name of 61 letters", Run(usual, "", "BEER_" + new string('A', 56) + "=1"));
            string[] many(int n) => Enumerable.Range(1, n).Select(i => $"BEER_X{i}=1").ToArray();
            Add("60 changed settings", Run(usual, "", many(60))); Add("61 changed settings", Run(usual, "", many(61)));
            return list;
        }

        internal static void Run(Action<string, Action> step)
        {
            step("community: a benchmark with three parts held at 60 is found, one steady part near 48 is not", () =>
            {
                string why(params double[][] parts)
                {
                    var all = parts.SelectMany(f => f).ToArray(); var run = Run(all, LockedTest.Benchmark);
                    run["places"] = parts.Select((f, i) => { var p = new Dictionary<string, object>((Dictionary<string, object>)Run(f)["frames"]); p["name"] = "p" + i; p["frames"] = (double)f.Length; return (object)p; }).ToList();
                    run["frames"] = FlightPlaces.Overall((Dictionary<string, object>)run["frames"], Json.L(run, "places")); return Community.Why(run, Check(), all, 144);
                }
                double[] held(double fps) => Enumerable.Repeat(1000 / fps, 1500).ToArray(); var free = Of(24.27, 33.9, 44);
                var capped = why(held(60), Of(22.6, 35.2, 30), held(60), held(60), free); if (capped == null || !capped.Contains("held at 60")) throw new Exception("three parts at 60: " + capped);
                var one = why(free, held(48), free, Of(22.6, 35.2, 30), Of(21.3, 29.7, 30)); if (one != null) throw new Exception("one steady part: " + one);
            });
            step("community: example uploads are the ones the relay is tried with (tools/report-relay/fixtures/uploads.json)", () =>
            {
                var made = Cases().Select(c => Json.Write(c)).ToList(); var write = Environment.GetEnvironmentVariable("LTL_WRITE_UPLOADS");
                if (!string.IsNullOrEmpty(write)) File.WriteAllText(write, "[\n" + string.Join(",\n", made.Select(m => string.Join(" ", m.Split('\n').Select(l => l.Trim())))) + "\n]\n", new UTF8Encoding(false));
                object all; using (var s = typeof(Community).Assembly.GetManifestResourceStream("Ltl.uploads.json")) using (var r = new StreamReader(s, Encoding.UTF8)) all = Json.Parse(r.ReadToEnd());
                var kept = ((List<object>)all).Select(c => Json.Write(c)).ToList();
                for (int i = 0; i < Math.Max(made.Count, kept.Count); i++)
                {
                    var now = i < made.Count ? Json.Write(Json.Parse(made[i])) : "nothing"; var was = i < kept.Count ? kept[i] : "nothing";
                    if (now != was) throw new Exception($"case {i + 1}: the file has\n{was}\nthe Lab makes\n{now}\n(meant? LTL_WRITE_UPLOADS writes the file again; then run node tools/report-relay/test.mjs)");
                }
            });
        }
    }
}
