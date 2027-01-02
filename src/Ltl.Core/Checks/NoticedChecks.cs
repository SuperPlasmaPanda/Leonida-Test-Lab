// The Lab checks itself (Noticed.cs) and starts a build again without what it refused (RefusedAtStart.cs). Most of this is about what must NOT be told.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class NoticedChecks
    {
        internal static void Run(Action<string, Action> step)
        {
            void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
            // n seconds: their fps, slowest frame and card use by the second.
            List<Noticed.Second> play(int n, Func<int, double> fps, Func<int, double> slowest, Func<int, double> busy, Func<int, double> vram = null) =>
                Enumerable.Range(0, n).Select(i => new Noticed.Second { Fps = fps(i), SlowestMs = slowest(i), Busy = busy(i), Vram = vram?.Invoke(i) ?? 9000 }).ToList();
            double wave(int i, double mid, double by) => mid + by * Math.Sin(i / 7.0);
            Noticed.Finding limit(List<Noticed.Second> s, string[] asked, double[] inGame, double[] screens, int atLeast = 60) => Noticed.Limit(Noticed.HeldAt(s, atLeast, out var sure), sure, asked, inGame, screens);
            var none = new double[0]; var at144 = new[] { 144.0 }; var ask120 = new[] { "LARP_FRAME_RATE=120" };
            var stuck60 = play(300, i => 60 + 0.1 * Math.Sin(i), i => 17.4, i => wave(i, 60, 15));

            step("fps stuck at a limit nobody chose are noticed (Vodka Continued at 60, Coroq at 60 on the road)", () =>
            {
                var f = limit(stuck60, ask120, none, at144); Must(f?.Sure == true && f.Words == "The fps stayed at 60, although 120 was chosen.", "120 chosen: " + f?.Words + " " + f?.Proof);
                Must(limit(stuck60, new[] { "LARP_FRAME_RATE=unlimited" }, null, at144) is { Sure: true } u && u.Words.Contains("asked for no limit"), "no limit asked for");
                Must(limit(stuck60, new string[0], none, at144) is { Sure: true } n && n.Words.Contains("no limit was chosen"), "nothing chosen");
                // held only where the PC is fast enough: 25 s of 40 at 60, the rest slower
                Must(limit(play(40, i => i < 25 ? 60 : 42 + i % 5, i => i < 25 ? 17.5 : 40, i => i < 25 ? wave(i, 70, 14) : 98), new[] { "LARP_FRAME_RATE=1000" }, null, at144, 10)?.Sure == true, "a limit on a part of the way");
                // (as recorded in Coroq and Visix: 27 s of 198 at 60, on the road, with room on the card)
                var road = play(198, i => i is >= 140 and < 167 ? 60 : wave(i, 42, 7), i => i is >= 140 and < 167 ? 17.2 : 31, i => i is >= 140 and < 167 ? 64 + i % 20 : 90);
                Must(limit(road, new[] { "LARP_FRAME_RATE=unlimited" }, null, at144, 10)?.Sure == true, "a limit on the road only");
                Must(Noticed.Limit(Noticed.HeldAt(road, 10, out var known), known, new[] { "LARP_FRAME_RATE=unlimited" }, null, new[] { 60.0 }, true) is { Sure: true } v && v.Proof.Contains("V-Sync"), "V-Sync in a benchmark");
                Must(limit(play(198, i => i is >= 140 and < 167 ? 60 : wave(i, 42, 7), i => i is >= 140 and < 167 ? 19.9 : 31, i => 60 + i % 20), new[] { "LARP_FRAME_RATE=unlimited" }, null, at144, 10) == null, "as fast by chance: the frames are not even");
                var d = Path.Combine(Lab.Root, "one recording"); Directory.CreateDirectory(d); File.WriteAllLines(Path.Combine(d, "frametimes.csv"), new[] { "MsBetweenPresents,MsGPUBusy" }.Concat(Enumerable.Repeat("33.3333,20", 900)));
                var said = Noticed.InRecording(Path.Combine(d, "frametimes.csv"), 10); Must(said["held_at"] is 30.0 && said["sure"] is false && said["seconds"] is 29 or 30, "a recording by itself: " + Json.Write(said));
            });
            step("no false alarm: a slow PC, V-Sync, the screen, a chosen limit, generated frames, menus and loading are not an unwanted fps limit", () =>
            {
                var r = new Random(4); double some(double a, double b) => a + r.NextDouble() * (b - a);
                Must(limit(play(400, i => wave(i, 58, 5) + some(-1, 1), i => some(18, 30), i => 99), ask120, none, at144) == null, "a slow card near 60");
                Must(limit(play(400, i => wave(i, 60, 3) + some(-1, 1), i => some(20, 45), i => wave(i, 60, 15)), ask120, none, at144) == null, "a slow processor near 60");
                Must(limit(play(400, i => 60, i => 17, i => 99), ask120, none, at144) == null, "a still scene with the card flat out");
                Must(limit(play(400, i => 60, i => 17, i => 40), ask120, none, at144)?.Sure != true, "a still scene");
                foreach (var hz in new[] { 60.0, 59.94, 120, 62 }) Must(limit(stuck60, ask120, none, new[] { 144, hz })?.Sure != true, "a screen of " + hz);
                Must(limit(stuck60, ask120, none, none)?.Sure != true, "screens not known");
                foreach (var own in new[] { "60", "30", "20" }) Must(limit(stuck60, new[] { "LARP_FRAME_RATE=" + own }, none, at144) == null, "chosen, or generated frames over it: " + own);
                Must(limit(stuck60, new string[0], new[] { 60.0 }, at144) == null, "chosen in the game's menu");
                Must(limit(stuck60, new string[0], null, at144)?.Sure != true, "the save's settings are not known");
                Must(limit(play(400, i => i < 100 ? 60 : wave(i, 85, 10), i => 18, i => 70 + i % 20, i => i < 100 ? 2000 : 9000), ask120, none, at144) == null, "a menu at 60 before the game");
                Must(limit(play(400, i => i % 40 == 0 ? 75 : 60, i => 17, i => wave(i, 60, 15)), ask120, none, at144) == null, "faster now and then");
                Must(limit(play(400, i => 60, i => i % 2 == 0 ? 60 : 30, i => wave(i, 60, 15)), ask120, none, at144) == null, "60 on average only, frames uneven");
                Must(limit(play(30, i => 60, i => 17, i => wave(i, 60, 15)), ask120, none, at144) == null, "too short");
                Must(limit(stuck60.Select(s => new Noticed.Second { Fps = s.Fps, SlowestMs = s.SlowestMs }).ToList(), ask120, none, at144)?.Sure != true, "the card's work is not known");
                Must(Noticed.HeldAt(new Noticed.Second[0], 10, out _) == null, "nothing recorded");
                Must(Noticed.Numbers(new[] { "; frame_rate = 30", "frame_rate = 60", "motion_blur = 60" }).SequenceEqual(new[] { 60.0 }), "the game's own settings file");
                var secs = Noticed.PerSecond(Enumerable.Repeat(1000 / 60.0, 600), Enumerable.Repeat(50.0, 11).ToList()); Must(secs.Count is 9 or 10 && Math.Abs(secs[3].Fps - 60) < 0.1 && secs[3].Busy == 50, "a run's frames by the second");
            });
            step("a setting the build didn't take is noticed, and told only when the person chose it", () =>
            {
                var log = new[] { "WARN LARP_FOO is no longer read", "INFO LARP_BAR=1 taken", "WARN unknown setting LARP_FOOBAR" }; var asked = new[] { "LARP_FOO=1", "LARP_BAR=1" };
                var l = Noticed.Settings(null, asked, log, new[] { "LARP_FOO" }, false).ToList(); Must(l.Count == 1 && l[0].Sure && l[0].Words.Contains("LARP_FOO."), "told: " + string.Join(" ", l.Select(x => x.Words)));
                Must(Noticed.Settings(null, asked, log, new string[0], false).Single().Sure == false, "not chosen by the person");
                var check = new SettingsCheck.Result(); check.Items.Add(new SettingsCheck.Item { Name = "Frame cap", Ok = false, Said = "60", Asked = { "LARP_FRAME_RATE=120" } });
                Must(!Noticed.Settings(check, ask120, new string[0], new[] { "LARP_FRAME_RATE" }, true).Any() && Noticed.Settings(check, ask120, new string[0], new[] { "LARP_FRAME_RATE" }, false).Single().Sure, "the same limit is not told twice");
                // (the builds' own words, from their fact sheets and logs: tools/build-sheets)
                foreach (var no in new[] { "WARN settings: LARP_FRAME_RATE=x is not a value this option takes, not used", "WARN settings: LARP_FRAME_RATE=x is nothing frame_rate can be; the file counts" })
                    Must(Noticed.Settings(null, ask120, new[] { no }, new[] { "LARP_FRAME_RATE" }, false).SingleOrDefault()?.Sure == true, no);
                string[] pace(string ms) => new[] { "INFO larp_gpu::frame: frame interval: asked by the title interval=33.333ms asked_us=33333 cap=30", $"INFO larp_gpu::frame: frame interval: asked by the title interval={ms}ms asked_us=16667 cap=1000" };
                Must(Noticed.Settings(null, ask120, pace("16.667"), new[] { "LARP_FRAME_RATE" }, false).Single() is { Sure: false, Words: "The build says it keeps to 60 fps, although its cap is 1000." }, "a pace of its own (Visix)");
                Must(!Noticed.Settings(null, ask120, pace("1"), new string[0], false).Any() && !Noticed.Settings(null, new string[0], pace("16.667"), new string[0], false).Any() && !Noticed.Settings(null, ask120, pace("16.667"), new string[0], true).Any(), "a pace as its cap, no cap asked for, the limit told already");
                Must(!Noticed.Settings(null, new[] { "LARP_GAMERTAG=Somebody" }, new[] { "invalid LARP_GAMERTAG Somebody" }, new string[0], false).Single().Proof.Contains("Somebody"), "a private value");
            });
            step("shaders made again are noticed, new ones, a cleared folder and small amounts are not", () =>
            {
                Noticed.Cache c(double end, double added) => new Noticed.Cache { End = end, Added = added };
                Must(Noticed.MadeAgain(c(3000, 900), new[] { c(2100, 1000) }, 1), "made twice");
                Must(!Noticed.MadeAgain(c(1000, 900), new[] { c(2100, 1000) }, 1), "deleted in between");
                Must(!Noticed.MadeAgain(c(2150, 50), new[] { c(2100, 1000) }, 1) && !Noticed.MadeAgain(c(2400, 300), new[] { c(2100, 1000) }, 1), "only a few new ones");
                Must(!Noticed.MadeAgain(c(1000, 1000), new Noticed.Cache[0], 1) && !Noticed.MadeAgain(c(3000, 900), new[] { c(2100, 1000) }, 2), "the first time, or only one before");
                Must(Noticed.MadeAgain(c(4000, 900), new[] { c(3100, 1000), c(2100, 1000) }, 2), "three sessions in a row");
                const string words = "2100 MB in 12 files at the end; this run added 1000.5 MB and 7 files (/x); NVIDIA driver's own shader cache: 900 MB, this run added -3 MB (/y)";
                Must(Noticed.InWords(words, false) is { } a && a.End == 2100 && a.Added == 1000.5 && Noticed.InWords(words, true) is { } b && b.End == 900 && b.Added == -3 && Noticed.InWords("", false) == null, "read from a run's report");
            });

            const string args = "run \"/games/GTA VI/game_scarlett_master.exe\" --console series-x --strict --execute -- -skipToIIS --console x"; var given = new[] { "LARP_FRAME_RATE", "LARP_DATA_DIR", "LARP_HUD" };
            string In(int? code, params string[] last) => RefusedAtStart.In(code, 3, false, last, args, given);
            step("a build that closes because it doesn't know a start option or setting: which one, by its own words only", () =>
            {
                foreach (var (says, name) in new[] {
                    ("error: unexpected argument '--console' found", "--console"), ("error: unrecognized option '--strict'", "--strict"), ("Unknown argument: --console", "--console"), ("error: invalid value 'series-x' for '--console <CONSOLE>'", "--console"),
                    ("Error: LARP_DATA_DIR is no longer read: LARP_HOME names the whole data folder", "LARP_DATA_DIR"), ("\u001b[31mERROR\u001b[0m unknown setting LARP_HUD", "LARP_HUD"), ("LARP_FRAME_RATE is not supported", "LARP_FRAME_RATE") })
                    Must(In(2, says, "", "Usage: larp.exe run [OPTIONS] <EXE>", "For more information, try '--help'.") == name, says + ": " + In(2, says));
                Must(RefusedAtStart.In(2, 1, false, new[] { "error: unexpected argument '--console' found" }, "run \"game_scarlett_master.exe\" --console series-x --execute", given) == "--console", "EngineHook's own words");
                Must(RefusedAtStart.In(1, 3, false, new[] { "Error: LARP_HUD is not supported" }, args, given) == "LARP_HUD", "exit code 1 with clear words");
                foreach (var other in new[] { "error: unexpected argument '--other' found", "error: unexpected argument 'series-x' found", "WARN LARP_HUD is no longer read", "LARP_HUD is not supported, ignored", "LARP_HUD=1", "thread 'main' panicked at src/main.rs", "invalid shader value", "" }) Must(In(2, other) == null, "not a refusal: " + other);
                const string clear = "error: unexpected argument '--console' found";
                foreach (int? code in new int?[] { null, 0, -1, unchecked((int)0xC0000005) }) Must(In(code, clear) == null, "a crash, or closed by a person: " + code);
                Must(RefusedAtStart.In(2, 300, false, new[] { clear }, args, given) == null && RefusedAtStart.In(2, 3, true, new[] { clear }, args, given) == null, "it had started");
                Must(RefusedAtStart.In(2, 3, false, new[] { "unknown argument -skipToIIS" }, args, given) == null, "the game's own argument");
            });
            step("only what was refused is left out, once and for that version, never the game, a folder or the save", () =>
            {
                Must(RefusedAtStart.LeaveOut(new[] { "--console" }, args) == args.Replace("--console series-x ", ""), "with its value: " + RefusedAtStart.LeaveOut(new[] { "--console" }, args));
                Must(RefusedAtStart.LeaveOut(new[] { "--strict" }, args) == args.Replace("--strict ", "") && RefusedAtStart.LeaveOut(new[] { "--strict" }, "run --strict /g/game.exe --execute") == "run /g/game.exe --execute" && RefusedAtStart.LeaveOut(new[] { "--a" }, "run --a=\"b c\" --d") == "run --d", "without one");
                var env = new Dictionary<string, string> { ["LARP_HUD"] = "1", ["LARP_DATA_DIR"] = "/copy", ["LARP_FRAME_RATE"] = "0" };
                Must(RefusedAtStart.LeaveOut(new[] { "LARP_HUD", "LARP_DATA_DIR", "--execute" }, args, env) == args && env.Count == 2 && env["LARP_DATA_DIR"] == "/copy", "the save's folder stays");
                foreach (var stays in new[] { "LARP_DATA_DIR", "ENGINEHOOK_HOME", "NATIV_SAVE", "LARP_CACHE_DIR", "--data-dir", "--execute" }) Must(RefusedAtStart.Fixed(stays), stays);

                var dir = Path.Combine(Lab.Scratch, "selftest-refused"); if (Directory.Exists(dir)) Directory.Delete(dir, true); Directory.CreateDirectory(dir); var exe = Path.Combine(dir, "larp.exe");
                try
                {
                    File.WriteAllText(exe, "one"); Must(RefusedAtStart.For(exe).Count == 0 && RefusedAtStart.Remember(exe, "--console") && !RefusedAtStart.Remember(exe, "--console") && !RefusedAtStart.Remember(exe, "LARP_DATA_DIR") && !RefusedAtStart.Remember(exe, null), "a second start only for something new");
                    Must(RefusedAtStart.For(exe).SequenceEqual(new[] { "--console" }), "remembered");
                    var made = new KnownBuild { Name = "selftest-refused", Dir = dir, Exe = exe, Args = "", Settings = new string[0] }; var kin = new Engine { Name = "larp", Shown = "larp", Exe = "larp.exe", Exes = new[] { "larp.exe" }, Env = "LARP_", Console = true, Run = Engine.Victory.Run };
                    var g = GameStart.Of(made, StartFor.Play, "series-x", new Dictionary<string, string>(), false, () => "DP-1", kin); Must(!g.Args.Contains("--console") && g.Args.Contains("--execute") && g.LeftOut.Count == 1 && g.Env["LARP_DATA_DIR"] == Lab.MySave, "Play: " + g.Args);
                    File.WriteAllText(exe, "a newer one"); Must(RefusedAtStart.For(exe).Count == 0, "an update is asked anew");
                }
                finally { try { Directory.Delete(dir, true); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
            });
            step("a benchmark without a setting that matters doesn't count and says why", () =>
            {
                foreach (var n in new[] { "LARP_FRAME_RATE", "LARP_VSYNC", "LARP_UPSCALER", "LARP_RENDER_SCALE", "LARP_FRAME_GENERATION", "LARP_MOTION_BLUR", "LARP_ROUTE_FILE_LIST" }) Must(RefusedAtStart.Matters(new[] { n }, new string[0])?.Contains(n) == true, n);
                Must(RefusedAtStart.Matters(new[] { "--console", "LARP_HUD" }, new[] { "WHY=x" }) == null && RefusedAtStart.Matters(new[] { "LARP_HUD" }, new[] { "LARP_HUD=1" }) != null && RefusedAtStart.Matters(null, null) == null, "others count, unless the test asked for them");
                Must(Crash.Cause("exit code: 0x00000002 (2)\n" + RefusedAtStart.Line + "--console\n" + Crash.LastLines + "\n  x")?.Contains("doesn't know --console") == true, "the crash record's cause");
                Must(FailCode.Of("exit code: 0x00000002 (2)\n" + RefusedAtStart.Line + "--console\n" + Crash.LastLines + "\n  x", "", "")?.Code == "E99" && FailCode.Of(null, "done", RefusedAtStart.Matters(new[] { "LARP_VSYNC" }, null))?.Code == "E71", "their codes");
            });
        }
    }
}
