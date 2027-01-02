// Whole tests played second by second with made-up and recorded readings (MeasureLoop over a made-up game): when the timing starts, how the
// test ends, what the events say, what counts and what is run again. No game, no screen, no waiting.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class MeasureChecks
    {
        // A made-up game. The seconds are those since it was started; -1: never.
        sealed class Made : ITestedGame
        {
            public string Name = "zq-r1"; public string[] Asks = new string[0]; public Runner.RouteProgress Route;
            public double WindowAt = 5, WorldAt = 60, DeckAt = -1, EndsAt = -1, SkipAt = -1, LabClosesAt = -1, DeadAt = -1, QuietAt = -1, FullAt = -1, MemoryFullAt = -1, SecondAt = -1; public bool SecondDraws;
            public Func<double, bool> Making = t => t > 8 && t < 50, Touches = t => false; public bool Watched = true, NoFrames, TimesUntold, TitleTells, Lost, Generated, Black;
            public double Ms = 25, CardHeld = 7000, Behind = 0, FlightCut = 40; public string Draws = "2500", Refuses, Said = "done"; public Func<List<double>> FrameStarts; public Action<Made> Each = m => { };

            public readonly List<string> Events = new List<string>(), Pictures = new List<string>(), Files = new List<string>(), Done = new List<string>(); public readonly List<RunAgain> Queued = new List<RunAgain>(); public readonly List<int> FlightsWaited = new List<int>();
            public bool Locked; public string AskedScreen; public double Now, TimedFrom = -1; public int TimedFor; public bool Killed; double made = -1, change = -1; long shaders; bool followed; int seen; RunFacts facts;

            public RunFacts Play()
            {
                facts = new RunFacts { Label = Name, Lines = new[] { Name, "REPO=x", "FETCH=y", "LAUNCHER=capture" }.Concat(Asks).ToArray(), Measurement = new Measurement(), Locked = Locked, AskedScreen = AskedScreen };
                return new MeasureLoop(this, facts, Route != null, 8, "").Play();
            }
            public RunFacts Facts => facts;
            bool Past(double at) => at >= 0 && Now >= at;
            bool World => Past(WorldAt);
            public double Secs => Now;
            public void Wait(int ms) { Now += ms / 1000.0; if (Making(Now)) { made = Now; shaders += 2; } Each(this); if (Past(LabClosesAt)) throw new StopRunner(); if (Now > 40000) throw new Exception("the test never ends"); }
            public bool Skipped => Past(SkipAt);
            public void Say(string text) => Events.Add(text);
            public void Trouble(string text) => throw new Exception(text);
            public readonly List<string> Phases = new List<string>();
            public void Progress(string phase, double percent) { if (Phases.Count == 0 || Phases[^1] != phase) Phases.Add(phase); if (percent < 0 || percent > 100) throw new Exception($"{phase}: {percent}%"); }
            public bool Alive() => !Killed && !Past(EndsAt);
            public int Anew; public bool StartedAnew(bool follow) { if (Anew == 0) return false; if (follow) { Anew--; EndsAt = Anew > 0 ? Now + 20 : -1; } return true; }
            public void Kill() => Killed = true;
            public IntPtr Window() => Past(WindowAt) && (SecondAt < 0 || followed) ? (IntPtr)1 : IntPtr.Zero;
            public double DrawsAt = 0; public bool Beside; public double BesideMbS = 1.2, BesideThreads; public int Height(IntPtr window) => Past(DrawsAt) ? 1440 : 327;
            public string Title(IntPtr window) => window == IntPtr.Zero ? "" : "game" + (TitleTells ? $" {U.F(Ms, "0.0")} ms/frame" : "") + (Draws != "" ? $" {(World ? Draws : "100")} draws/frame" : "");
            public void Read(GameWatch watch, IntPtr window, double secs, bool light)
            {
                bool quiet = Past(QuietAt) || Past(DeadAt), making = Making(secs);
                var s = new GameSample { Cpu = quiet || !Past(DrawsAt) ? 0.5 : making || World ? 30 : 5, Threads = 12, Gpu = World ? 90 : 5, Vram = World ? 7000 : Past(DrawsAt) ? 900 : 44, Write = !Past(DrawsAt) ? 0 : making ? Math.Max(1, Math.Pow(1.03, secs - 50)) : 0.01, Read = quiet || !Past(DrawsAt) ? 0 : 1, Shader = making || Beside && !Past(DrawsAt) ? (making ? 1.2 : BesideMbS) : 0, Others = Beside && !Past(DrawsAt) ? BesideThreads : 0, Hung = !light && Past(DeadAt) };
                s.T = secs; s.Window = window != IntPtr.Zero; bool shot = change >= 0; double c = change; change = -1; watch.Add(s, shot ? c : (double?)null);
            }
            public MemoryReading Memory() => new MemoryReading { GameMb = 9000, GameInRamMb = 8000, UsedMb = Past(MemoryFullAt) ? 61000 : 20000, LimitMb = 64000, FreeMb = 5000 };
            public ShaderReading Shaders() => new ShaderReading { Watching = Watched, Quiet = made < 0 ? null : Now - made, Changes = shaders };
            public string ShaderFolders => "cache";
            public Func<double, CompileProgress.View> MakesShaders = _ => null; public double FollowedTo = -1;
            public CompileProgress.View MakingShaders(bool follow) { if (!follow) return null; FollowedTo = Now; return MakesShaders(Now); }
            public List<string> Log() => new List<string>();
            public bool DrawnByAnother => SecondDraws && Past(SecondAt) && !followed;
            public string SecondProgram() { if (!Past(SecondAt) || followed) return null; followed = true; return "victory"; }
            public double CardMb => 16000;
            public string NoRoom() => Past(FullAt) ? "only 1.0 GB free on C:" : null;
            public bool ByItself { get; set; }
            public uint InputTick() { if (Touches(Now)) seen++; return (uint)seen; }
            public Func<double, bool> CoveredAt = _ => false;
            public bool InFront() => Behind == 0 && !CoveredAt(Now);
            public bool Covered() => CoveredAt(Now);
            public string Screen; public string ShownOn() => Screen;
            public void Press(IntPtr window, bool space) => Done.Add(space ? "Enter+Space" : "Enter");
            public void KeepInView(IntPtr window, bool onTop) { }
            public void Picture(string name) => Pictures.Add(name);
            public bool Picture(GameWatch watch, int second) { Pictures.Add(second.ToString()); change = World && !Black ? 40 : 0; return true; }
            public bool ShowsDeck(int second) => DeckAt >= 0 && second >= DeckAt && second < DeckAt + 12;
            public List<double> Details(int from) => new List<double> { Black ? 0.2 : 6 };
            public void DropPictures(IEnumerable<int> seconds) => Pictures.RemoveAll(p => seconds.Any(s => s.ToString() == p));
            public Runner.RouteProgress Flight() => Route;
            public long FlightEnd() => 0;
            public long LastFrame() => NoFrames ? 0 : 1;
            public string CutToFlight(out double flown, out string readingsNotCut) { readingsNotCut = null; flown = FlightCut; return FlightCut < 0 ? "the capture began late" : null; }
            public string StartTiming(int seconds, bool flight) { if (Refuses != null) return Refuses; if (DrawnByAnother) return "error: the frame timer is not in this game"; TimedFrom = Now; TimedFor = seconds; return "ok"; }
            public void StartReadings(int seconds, int from, bool flight) { }
            public void WaitsAgain(int seconds, int start) => FlightsWaited.Add(start);
            public void EndReadings() { }
            public string ReadingsDone(int seconds) => "";
            public string EndTiming() { TimedFor = 0; return "ok"; }
            public bool TimingDone() => Said != "" && Now >= TimedFrom + TimedFor;
            public string TimingSaid() => Said;
            public FrameTimes Frames()
            {
                if (NoFrames) return new FrameTimes(); double length = Route != null ? FlightCut : facts.Measurement.Seconds;
                var f = Of(FrameStarts != null ? FrameStarts() : Even(0, length, Ms), length); if (TimesUntold) f.At = new double[0]; return f;
            }
            public void DropFrames() => Files.Remove("presentmon.csv");
            public double CardHeldMb() => CardHeld;
            public void Keep(string file, IEnumerable<string> lines) { lines.Count(); Files.Add(file); }
            public void Crashed(GameSample last, double memoryPct, bool ended) => Files.Add("crash.txt");
            public bool HasCrashRecord => Files.Contains("crash.txt");
            public bool CardLost() => Lost;
            public void Problem(string step, string what) => Done.Add(step);
            public void Again(RunAgain again) => Queued.Add(again);
            public void SetAside(string why) => Done.Add("set aside");
            public void PauseQueue() => Done.Add("queue paused");
            public void WatchingOver(GameWatch watch, IEnumerable<string> rows) => Done.Add("watching over");
            public void AfterTiming(int timedFrom) { }
            public void Cancel() => Done.Add("cancelled");
            public void Finish() { Killed = true; Done.Add("finished"); }
            public void ToolsUsed() { }
            public string DriverHurt() => null;
            public string[] ToolLines() => new string[0];
            public Dictionary<string, object> Stats() => NoFrames ? null : new Dictionary<string, object> { ["fps_median"] = 1000 / Ms };
            public string Missed; public string NotTheSame() => Missed;
            public string Unproven() => null; public IEnumerable<string> NotHeld() => new string[0];
            public string Blur = "off"; public string MotionBlur() => Blur;
            public string GeneratedFrames() => Generated ? "2x" : null;
            public string ToolSet() => "";
            public string CacheWords() => null;
            public string TimeOfDay => "10:00";
            public string Took => "02:00";
        }

        // Frames that begin every ms from one second to another; and those starts as the timer's file tells them, each frame as long as the wait for the next.
        static List<double> Even(double from, double to, double ms) => Enumerable.Range(0, (int)Math.Round((to - from) * 1000 / ms)).Select(i => from + i * ms / 1000).ToList();
        static FrameTimes Of(List<double> starts, double end) => new FrameTimes { At = starts.ToArray(), Ms = starts.Select((s, i) => (i + 1 < starts.Count ? starts[i + 1] - s : Math.Min(end - s, 0.1)) * 1000).Where(v => v > 0).ToArray() };

        // Played, and what it must have come to: words of its result ("!words": not in it), counted or not, and how it is run again (null: it is not).
        static Made Played(Made m, bool counted, string again, params string[] said)
        {
            var f = m.Play(); string All() => $"{f.Result} | {string.Join(" | ", m.Events)}";
            foreach (var w in said) if (w.StartsWith("!") ? All().Contains(w.Substring(1)) : !All().Contains(w)) throw new Exception($"\"{w}\" expected: {All()}");
            if ((f.Eligible == true) != counted) throw new Exception((counted ? "not counted: " : "counted: ") + All());
            if (counted != (f.Rejection == null && !string.IsNullOrEmpty(f.SummaryRow))) throw new Exception($"its reason is \"{f.Rejection}\", its row \"{f.SummaryRow}\"");
            var got = m.Queued.SingleOrDefault(); if ((got?.Lines.Last()) != again) throw new Exception($"run again as {got?.Lines.Last() ?? "nothing"} instead of {again ?? "nothing"}: {All()}");
            if (m.Done.Count(d => d == "watching over") != 1 || m.Done.Count(d => d == "finished" || d == "cancelled") != 1) throw new Exception("the game was not closed once: " + string.Join(", ", m.Done));
            return m;
        }
        static Runner.RouteProgress Flying(out Action<Made> each, double from = 70, double seconds = 40, string last = null, bool black = false)
        {
            var route = new Runner.RouteProgress(); last = last ?? $"bench route: finished: 1 zones, {(int)(seconds * 40)} frames in {U.F(seconds, "0.0")} s, 40.0 fps average, 1% low 30.0 fps, worst frame 50 ms, median 25.0 ms, 99th percentile 33.0 ms";
            double again = black ? from + 12 : from;
            each = m => { if (m.Now >= from - 8) route.InWorld = route.Started = true; if (black && m.Now >= from) { route.Tries = 1; route.Flying = m.Now < from + 5; } if (m.Now >= again) { route.Tries = black ? 2 : 1; route.Flying = true; } if (m.Now >= again + seconds && last != "") { route.Flying = false; route.Finished = last; route.Result = RouteResult.Parse(last); } };
            return route;
        }

        static void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
        internal static void Run(Action<string, Action> step)
        {
            step("whole test: a deck spin is timed 5 s after the deck and counts", () =>
            {
                var m = Played(new Made { DeckAt = 64, Asks = new[] { "TIMED=44" } }, true, null, "on the deck at", "for 44 s from the deck", "!run again");
                int seen = int.Parse(System.Text.RegularExpressions.Regex.Match(string.Join("|", m.Events), @"on the deck at (\d+) s").Groups[1].Value);
                if (seen < 64 || seen > 69 || m.TimedFrom < seen + 5 || m.TimedFrom >= seen + 7 || m.Facts.Measurement.Trigger != "deck" || m.Facts.Stage != "on the deck and timed") throw new Exception($"timed at {m.TimedFrom}, {m.Facts.Measurement.Trigger}, {m.Facts.Stage}");
                if (m.Done.Count(d => d == "Enter") < 10 || m.Done.Contains("Enter+Space") || !m.Pictures.Contains("deck") || !m.Pictures.Contains("end") || m.Pictures.Contains("20")) throw new Exception("keys or pictures: " + string.Join(", ", m.Pictures));
                if (new Made { Asks = new[] { "PRESS=0" } } is var quiet && quiet.Play() != null && quiet.Done.Contains("Enter")) throw new Exception("PRESS=0 and the Lab pressed");
            });
            step("whole test: a deck not recognised is timed from the world, or at 240 s and not counted", () =>
            {
                var m = Played(new Made { Asks = new[] { "EXTERNAL=deck" } }, true, null, "in the world at", "nothing is being compiled", "the deck was not recognised in the pictures"); if (m.TimedFrom > 120) throw new Exception("timed at " + m.TimedFrom);
                m = Played(new Made { WorldAt = -1, Draws = "" }, false, null, "not counted: the deck was not recognised"); if ((int)m.TimedFrom != 240) throw new Exception("timed at " + m.TimedFrom);
                m = Played(new Made { WorldAt = -1, Asks = new[] { "EXTERNAL=500" }, Draws = "" }, true, null, "from 500 s"); if ((int)m.TimedFrom != 500) throw new Exception("timed at " + m.TimedFrom);
            });
            step("whole test: a build that makes its shaders in its own small window first is waited for, and then timed on the deck", () =>
            {
                // (EngineHook, 30 Dec 2026. Without the wait: timed at 240 s, before the game was open)
                foreach (var opens in new[] { 65, 600 })
                {
                    var m = Played(new Made { DrawsAt = opens, Beside = true, Making = t => t > 8 && t < opens, WorldAt = opens + 60, DeckAt = opens + 64 }, true, null, "on the deck at", "!stopped after");
                    if (m.TimedFrom < opens + 64 || m.TimedFrom > opens + 80 || m.Facts.Measurement.Trigger != "deck") throw new Exception($"opens at {opens}, timed at {m.TimedFrom}, {m.Facts.Measurement.Trigger}");
                }
                var never = new Made { DrawsAt = 100000, WorldAt = -1, Draws = "" }; never.Play(); if (never.Now > 700) throw new Exception("one that does nothing ends only after " + never.Now);
            });
            step("whole test: the screen it was shown on is said, and when it is not the one asked for", () =>
            {
                var world = new[] { "EXTERNAL=world:30" }; const string there = "DP-1, 2560x1440 at 144 Hz; the game's window is 2560x1440 there";
                Played(new Made { Asks = world, Screen = there }, true, null, "shown on DP-1, 2560x1440", "!that is not"); Played(new Made { Asks = world, Screen = there, AskedScreen = "DP-1" }, true, null, "shown on DP-1", "!that is not");
                Played(new Made { Asks = world, Screen = there, AskedScreen = "DP-10" }, true, null, "shown on DP-1", "that is not DP-10, the screen the game was asked to open on");
            });
            step("whole test: a start screen is not a result", () =>
            {
                Made Menu(double ms, string draws, double card, params string[] asks) => new Made { WorldAt = -1, Ms = ms, Draws = draws, CardHeld = card, Asks = asks.Append("EXTERNAL=100").ToArray() };
                Played(Menu(33.33, "", 7000), false, null, "a flat 30 fps, and the deck was never seen"); Played(Menu(10, "100", 7000), false, null, "only 100 draws a frame");
                Played(Menu(10, "", 7000, "LARP_FPS_CAP=60", "CAP=keep"), false, null, "above its own 60 fps cap"); Played(Menu(10, "", 7000, "LARP_FPS_CAP=60"), true, null);   // (without CAP=keep the Lab took that cap off)
                 Played(Menu(20, "", 1500), false, null, "the graphics card held only 1.5 GB"); Played(Menu(20, "", -1), true, null);
                Played(new Made { WorldAt = 60, Ms = 33.33, Draws = "", CardHeld = 1500 }, true, null);   // (seen in its world: the game, at any rate)
            });
            step("whole test: shaders compiled while timed: once more, and the second time kept", () =>
            {
                Made Late(params string[] asks) => new Made { Making = t => t > 8 && t < 50 || t > 96, Asks = asks.Append("EXTERNAL=world:30").ToArray() };
                var m = Played(Late(), false, "REDO=1", "not counted: shaders were compiled while timed", "run again");
                if (m.Queued[0].File != "a-redo-zq-r1.txt" || string.Join("|", m.Queued[0].Lines) != "zq-r1|REPO=x|LAUNCHER=1|EXTERNAL=world:30|REDO=1") throw new Exception(m.Queued[0].File + ": " + string.Join("|", m.Queued[0].Lines));
                Played(Late("REDO=1"), true, null, "on its repeat: kept");
                Played(Late("REDO=1", "TOUCHED=1"), false, "REDO=2", "run again"); Played(Late("REDO=2", "TOUCHED=1"), true, null, "on its repeat: kept");   // (a touch takes no other repeat away)
                m = Played(new Made { Making = t => t > 8, Asks = new[] { "EXTERNAL=world:30" } }, true, null, "timed anyway", "still writing to disk when timed"); if (m.TimedFrom < 244 || m.TimedFrom > 247) throw new Exception("timed at " + m.TimedFrom);
            });
            step("whole test: a warm-up tells how far the game is with its shaders until it is in its world; a timed run never looks", () =>
            {
                Made One(string name) => new Made { Name = name, WorldAt = 90, Asks = new[] { "EXTERNAL=world:30" }, MakesShaders = t => t > 20 && t < 80 ? new CompileProgress.View { Minutes = 4, InGame = true, MinutesLeft = 12, At = new CompileProgress.Said(ShaderStep.Pipelines, 0, 400, 80000) } : null };
                var m = One("zq-warm"); m.Play(); if (!m.Phases.Contains("The game is making shaders: making pipelines, 400 of 80k, 0%, about 12 min left, 4 min so far")) throw new Exception(string.Join(" | ", m.Phases)); if (m.FollowedTo < 85 || m.FollowedTo > 120) throw new Exception("looked at until " + m.FollowedTo);
                m = One("zq-r1"); m.Play(); if (m.FollowedTo >= 0) throw new Exception("a timed run was looked at");
            });
            step("whole test: a person's hand on the game: run again twice, then no more; not when the game was behind", () =>
            {
                Made Used(params string[] asks) => new Made { Asks = asks, Touches = t => t > 105 && t < 106.5 };
                Played(Used(), false, "REDO=1", "a person's keyboard or mouse reached the game's window", "run again"); Played(Used("REDO=1"), false, "REDO=2"); Played(Used("REDO=2", "TOUCHED=2"), false, null, "!run again");
                var hand = Played(Used("REDO=2", "TOUCHED=1"), false, "REDO=3").Queued[0].Lines; if (hand.Count(l => l == "TOUCHED=2") != 1 || hand.Contains("TOUCHED=1")) throw new Exception(string.Join("|", hand));
                var m = Used(); m.Behind = 1; m.FrameStarts = () => { var l = new List<double>(); for (double t = 0; t < 30; t += 0.022 + l.Count % 40 * 0.0006) l.Add(t); return l; }; Played(m, true, null, "!keyboard or mouse reached");
                m = Used(); m.Touches = t => t < 60; Played(m, true, null);   // (before the timing: nobody minds)
            });
            step("whole test: stuck or frozen before its world: closed and run once more; the second time its other tests wait", () =>
            {
                Made Stuck(params string[] asks) => new Made { WorldAt = -1, QuietAt = 20, Making = t => false, Asks = asks };
                var m = Played(Stuck("EXTERNAL=world"), false, "RETRY=1", "presses Space as well as Enter", "stuck on a menu", "run once more"); if (!m.Done.Contains("Enter+Space") || !m.Pictures.Contains("stuck") || m.Now > 330) throw new Exception("not closed after 5 min: " + m.Now);
                m = Played(Stuck("EXTERNAL=world", "RETRY=1"), false, null, "stuck on a menu", "!run once more"); if (!m.Done.Contains("set aside")) throw new Exception("its other tests go on");
                m = Stuck("EXTERNAL=world"); m.WindowAt = -1; Played(m, false, "RETRY=1", "the game never opened a window");
                m = Played(new Made { WorldAt = -1, DeadAt = 30 }, false, "RETRY=1", "the game froze: its window stopped answering"); if (!m.Files.Contains("crash.txt") || !m.Done.Contains("run froze") || m.Now > 100) throw new Exception("no record of the freeze");
            });
            step("whole test: a build's own window before the game's: no key while its shaders are made there, and it is not taken for stuck", () =>
            {
                var keys = new List<double>(); int n = 0; var far = new[] { "EXTERNAL=world", "MAXSECONDS=1500" }; void Each(Made m) { if (m.Done.Count(d => d.StartsWith("Enter")) is var now && now > n) { n = now; keys.Add(m.Now); } }
                var g = new Made { DrawsAt = 400, Beside = true, WorldAt = 460, Asks = far, Making = t => false, Each = Each }; g.Play();
                Must(keys.Count > 0 && keys[0] >= 400 && !g.Done.Contains("Enter+Space") && !g.Done.Contains("run stuck on a menu"), $"first key at {keys.FirstOrDefault()} s; {string.Join(", ", g.Done.Distinct())}");
                // (Nerr 7.2, 27 Dec 2026: next to nothing is written while 10 threads make its shaders, a line in a list after each: 0.0003 to 0.003 MB/s)
                keys.Clear(); n = 0; g = new Made { DrawsAt = 400, Beside = true, BesideMbS = 0.0003, WorldAt = 460, Asks = far, Making = t => false, Each = Each }; g.Play();
                Must(keys.All(k => k >= 400), "a key while shaders were made with little written, first at " + keys.FirstOrDefault());
                // (Engine Hook Enhanced 3.3: nothing written until the end, a second program of its own at work)
                keys.Clear(); n = 0; g = new Made { DrawsAt = 400, Beside = true, BesideMbS = 0, BesideThreads = 9, WorldAt = 460, Asks = far, Making = t => false, Each = Each }; g.Play();
                Must(keys.Count > 0 && keys[0] >= 400 && !g.Done.Contains("run stuck on a menu"), $"its second program at work: first key at {keys.FirstOrDefault()} s; {string.Join(", ", g.Done.Distinct())}");
                keys.Clear(); n = 0; g = new Made { DrawsAt = 400, Beside = true, WorldAt = 900, Asks = far, ByItself = true, Making = t => false, Each = Each }; g.Play();
                Must(keys.Count > 0 && keys[0] >= 510, $"a game that passes its start screens by itself: first key at {keys.FirstOrDefault()} s");
                // (a small window that does nothing at all does wait for a key)
                keys.Clear(); n = 0; g = new Made { DrawsAt = 200, WorldAt = 260, Asks = far, Making = t => false, Each = Each }; g.Play();
                Must(keys.Count > 0 && keys[0] >= 58 && keys[0] < 90, $"a window waiting for a key: first at {keys.FirstOrDefault()} s");
            });
            step("whole test: a build that starts itself anew: the new one is followed; on the Lab's way in it is run again, as no crash", () =>
            {
                var way = new[] { "EXTERNAL=world:30" };
                var m = Played(new Made { EndsAt = 20, Anew = 2, WorldAt = 90, Asks = way }, true, null, "started itself anew after 20 s", "started itself anew after 40 s"); Must(!m.HasCrashRecord, "a crash record");
                m = Played(new Made { EndsAt = 20, Anew = 1, ByItself = true, Asks = way }, false, "RETRY=1", "run once more"); Must(!m.HasCrashRecord && m.Facts != null, "a crash record of a build that only started anew");
                m = Played(new Made { EndsAt = 20, Anew = 99, Asks = way }, false, "RETRY=1", "started itself anew"); Must(m.Now < 100, "followed without end");
                string exe = Path.GetFullPath("larp.exe"); Must(StartedAnew.Is(exe, exe, "larp.exe run \"E:\\x y\\g.exe\" --execute -- -skipToIIS\n" + exe) && !StartedAnew.Is(exe, exe, "larp.exe precompile --tier all\n" + exe) && !StartedAnew.Is(exe, exe + "x", "-skipToIIS"), "which program is the new one");
            });
            // (a real second program, from the build's own file: the first one ends a moment later, one that only makes shaders is no new start)
            if (File.Exists("/bin/sh")) step("a build that starts itself anew: its second program is found among this PC's", () =>
            {
                var exe = Path.Combine(Path.GetFullPath(Lab.Results), "selftest-anew-" + Guid.NewGuid().ToString("N").Substring(0, 6)); File.Copy("/bin/sh", exe); var since = DateTime.Now.AddSeconds(-1);
                System.Diagnostics.Process Start(string word) { var psi = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false }; foreach (var a in new[] { "-c", "sleep 20; :", "game", word }) psi.ArgumentList.Add(a); return System.Diagnostics.Process.Start(psi); }
                using var first = Start("one"); using var maker = Start("precompile"); System.Diagnostics.Process second = null;
                try
                {
                    System.Threading.Thread.Sleep(300); Must(StartedAnew.Of(exe, first.Id, since) == null, "a program that only makes shaders was taken for the game");
                    second = Start(StraightIn.Argument); System.Threading.Thread.Sleep(300); first.Kill(true); first.WaitForExit();
                    Must(StartedAnew.Of(exe, first.Id, since)?.Id == second.Id, "the second one was not found"); Must(StartedAnew.Of(exe, first.Id, DateTime.Now.AddMinutes(1)) == null, "an older one was taken");
                    second.Kill(true); second.WaitForExit(); Must(StartedAnew.Of(exe, first.Id, since) == null, "one that ended was taken");
                }
                finally { foreach (var p in new[] { first, maker, second }) try { if (p != null && !p.HasExited) { p.Kill(true); p.WaitForExit(); } } catch (Exception skipped) { Diagnostics.Skipped(skipped); } File.Delete(exe); }
            });
            step("overlay: waits for the game's own picture", () =>
            {
                var w = new StartWindow.Game(); for (int s = 0; s < 200; s++) Must(!w.Look(s, s > 100, 44, 327), "shown over a build's own small window");
                Must(!w.Look(200, false, 900, 1440) && w.Look(203, true, 900, 1440) && w.Look(204, false, 44, 327), "not shown at the game's first frame, or not kept");
                w = new StartWindow.Game(); Must(!w.Look(0, false, 900, 1440) && !w.Look(19, false, 900, 1440) && w.Look(20, false, 900, 1440), "never shown where frames can't be counted");
                w = new StartWindow.Game(); Must(!w.Look(0, true, -1, 327) && w.Look(1, true, -1, 1440), "wrong where the card's memory isn't told");
            });
            step("whole test: a game that closes by itself: once more before the timing, never after it began", () =>
            {
                Played(new Made { EndsAt = 40 }, false, "RETRY=1", "the game closed by itself after 40 s", "run once more"); Played(new Made { EndsAt = 40, Asks = new[] { "RETRY=1" } }, false, null, "!run once more");
                var m = Played(new Made { EndsAt = 105 }, false, null, "the game closed by itself after 105 s", "!run once more"); if (!m.Files.Contains("crash.txt")) throw new Exception("no crash record");
                Played(new Made { EndsAt = 40, MemoryFullAt = 20 }, false, "RETRY=1", "is nearly out of memory at", Os.Name + " was nearly out of memory: 59.6 of 62.5 GB");
            });
            step("whole test: skipped, and cut off by the Lab closing", () =>
            {
                foreach (int at in new[] { 1, 30, 100 }) { var m = Played(new Made { SkipAt = at }, false, null, "done (skipped", "!run once more"); if (!m.Done.Contains("cancelled") || m.Files.Contains("crash.txt")) throw new Exception("a skip at " + at + " s left a crash record or its captures"); }
                var c = new Made { LabClosesAt = 100 }; bool stopped = false; try { c.Play(); } catch (StopRunner) { stopped = true; }
                if (!stopped || c.Facts.Result != null || c.Queued.Count > 0 || !c.Done.SequenceEqual(c.Done.Where(d => d != "finished")) || !c.Done.Contains("watching over")) throw new Exception("a test cut off was given a result, or its watchers go on");
            });
            step("whole test: the time limit, and who goes on past it", () =>
            {
                Made Slow(string name, double until, params string[] asks) => new Made { Name = name, WorldAt = -1, Making = t => t < until, Asks = asks.Append("EXTERNAL=world").ToArray() };
                var m = Played(Slow("zq-r1", 9999), false, "RETRY=1", "stopped after 420 s"); if (m.Now > 422) throw new Exception("ended at " + m.Now);
                m = Played(Slow("zq-r1", 2000, "FROM=agent", "MAXSECONDS=600"), false, "RETRY=1", "past its 600 s limit; queued by an agent", "no shader made for 5 min"); if (m.Now < 2290 || m.Now > 2305) throw new Exception("ended at " + m.Now);
                var warm = Slow("zq-warm", 2000); warm.Asks = new string[0]; warm.Draws = ""; m = Played(warm, false, null, "the warm-up goes on until it has made none for a minute", "past its 420 s limit; a warm-up"); if (m.TimedFrom < 2055 || m.TimedFrom > 2065) throw new Exception("a warm-up was timed at " + m.TimedFrom);
                var blind = Slow("zq-r1", 9999, "FROM=agent"); blind.Watched = false; blind.Making = t => t < 1000; Played(blind, false, "RETRY=1", "the game's CPU and disk writes are used", "goes on while the game is still compiling");
            });
            step("whole test: a camera flight is cut to its own seconds; begun again after a black picture, it counts from there", () =>
            {
                var route = Flying(out var each); var m = Played(new Made { Route = route, Each = each }, true, null, "capture cut to the flight's own 40.0 s", "bench route: finished: 1 zones");
                if (m.Facts.Stage != "route completed" || m.Facts.Measurement.Seconds != 40 || m.Facts.Measurement.Trigger != "route" || m.FlightsWaited.Count != 1) throw new Exception("stage " + m.Facts.Stage);
                route = Flying(out each); m = Played(new Made { Route = route, Each = each, Locked = true }, true, null, "capture cut to the flight's own 40.0 s");   // (a locked deck spin: flown by the add-on, and timed as a deck spin is)
                foreach (var asLocked in new[] { true, false })
                {
                    route = Flying(out each); var late = new Made { Route = route, Each = each, Locked = asLocked, Missed = "it started 4 s late" }; late.Play();   // (never a result of the older version either: its streets are emptier)
                    if (late.Now > 100 == asLocked || late.Queued.Count != (asLocked ? 1 : 0) || late.Facts.Eligible != !asLocked || late.Facts.Rejection != (asLocked ? "it started 4 s late" : null) || string.IsNullOrEmpty(late.Facts.SummaryRow) != asLocked) throw new Exception($"a {(asLocked ? "locked" : "usual")} test that started late: {late.Facts.Result}");
                }
                route = Flying(out each); var twice = new Made { Route = route, Each = each, Locked = true, Missed = "it started 4 s late", Asks = new[] { "REDO=1" } }; twice.Play(); if (twice.Queued.Count != 0 || twice.Facts.Eligible == true) throw new Exception("run a third time");
                // (motion blur on although it was turned off: a locked test is not counted, and not run again for the same; one that can't be locked is, as what it was)
                foreach (var (asLocked, blur, counts) in new[] { (true, "on", false), (false, "on", true), (true, null, true) })
                {
                    route = Flying(out each); var blurred = new Made { Route = route, Each = each, Locked = asLocked, Blur = blur }; blurred.Play(); var f = blurred.Facts;
                    if (f.Eligible != counts || blurred.Queued.Count != 0 || f.Blur != (blur ?? "off") || f.BlurSeen != (blur != null) || counts != (f.Rejection == null)) throw new Exception($"blur {blur ?? "not told"}, locked {asLocked}: {f.Result}, {f.Rejection}");
                }
                if (m.Facts.Method != FrameTimer.Name || m.Facts.Measurement.Seconds != 40) throw new Exception("a locked test timed by " + m.Facts.Method);
                route = Flying(out each, black: true); m = Played(new Made { Route = route, Each = each }, true, null); if (string.Join(",", m.FlightsWaited) != "1,2") throw new Exception("the threads' waits were not begun again: " + string.Join(",", m.FlightsWaited));
            });
            step("whole test: a camera flight that failed, never ended, was touched, compiled or could not be cut does not count", () =>
            {
                Made Fly(Runner.RouteProgress route, Action<Made> each, params string[] asks) => new Made { Route = route, Each = each, Asks = asks };
                var r = Flying(out var e, last: "bench route: FAILED: no camera"); Played(Fly(r, e), false, null, "bench route: FAILED: no camera", "!run again");
                r = Flying(out e, last: "bench route: finished: 1 zones, nonsense"); Played(Fly(r, e), false, null, "not counted: invalid route summary");
                r = Flying(out e, last: ""); Played(Fly(r, e), false, null, "the camera flight did not end in");
                r = Flying(out e); var m = Fly(r, e); m.Touches = t => t > 80 && t < 81.5; Played(m, false, "REDO=1", "keyboard or mouse while timed");
                // (where every run is the same, the camera follows nobody: one key is let pass and told, a person who goes on is not)
                foreach (bool goesOn in new[] { false, true })
                {
                    r = Flying(out e); m = Fly(r, e); m.Locked = true; m.Touches = t => t > 80 && t < (goesOn ? 95 : 81.5);
                    if (goesOn) Played(m, false, "REDO=1", "keyboard or mouse while timed", "DS4Windows"); else Played(m, true, null, "doesn't follow them", "!not counted");
                }
                r = Flying(out e); m = Fly(r, e); m.Making = t => t > 60; Played(m, false, "REDO=1", "shaders were compiled while it flew", "run once more"); r = Flying(out e); m = Fly(r, e, "REDO=1"); m.Making = t => t > 60; Played(m, true, null, "on its repeat: kept");
                // (a benchmark's wait between two parts: shaders of the next place and a window over the game there hurt no timed frame)
                foreach (bool inPart in new[] { false, true })
                {
                    bool Wait(double t) => t > 82 && t < 98; bool When(double t) => inPart ? t > 100 && t < 106 : t > 84 && t < 96;
                    r = Flying(out e, seconds: 60); var each = e; m = Fly(r, x => { each(x); if (Wait(x.Now)) r.Flying = false; }); m.FlightCut = 60; m.Making = When;
                    if (inPart) Played(m, false, "REDO=1", "shaders were compiled while it flew"); else Played(m, true, null, "!shaders were compiled");
                    r = Flying(out e, seconds: 60); var too = e; m = Fly(r, x => { too(x); if (Wait(x.Now)) r.Flying = false; }); m.FlightCut = 60; m.CoveredAt = When;
                    if (inPart) Played(m, false, null, "another window was over the game"); else Played(m, true, null, "!another window");
                }
                r = Flying(out e); m = Fly(r, e); m.FlightCut = -1; m.NoFrames = false; m.FrameStarts = () => new List<double>(); Played(m, false, null, "could not be cut to the flight"); if (m.Done.Contains("queue paused")) throw new Exception("the queue waits, though the frames were seen");
                // (the timer lost frames that the add-on saw: 1546 of 1605 came with a 1% low of 16.5 fps that never was, 24 Dec 2026)
                List<double> Lost(int every) => Even(0, 40, 25).Where((_, i) => i % every != 0).ToList();
                r = Flying(out e); m = Fly(r, e); m.FrameStarts = () => Lost(27); Played(m, false, "REDO=1", "of the flight's 1600 frames", "run once more");
                r = Flying(out e); m = Fly(r, e, "REDO=1"); m.FrameStarts = () => Lost(27); Played(m, false, null, "of the flight's 1600 frames", "on its repeat too", "!run once more"); if (m.Facts.Eligible != false) throw new Exception("it counts");
                r = Flying(out e); m = Fly(r, e); m.FrameStarts = () => Lost(200); Played(m, true, null, "!lost");
                // (another game script took the flight over after 2 s, and the game drew on: 3 of 6 runs on Linux, 26 Dec 2026)
                string Worst(int ms) => $"bench route: finished: 1 zones, 1520 frames in 40.0 s, 38.0 fps average, 1% low 30.0 fps, worst frame {ms} ms, median 25.0 ms, 99th percentile 33.0 ms";
                r = Flying(out e, last: Worst(2013)); m = Played(Fly(r, e), false, "REDO=1", "the camera stood still for 2.0 s while timed", "run once more"); if (m.Facts.Eligible != false) throw new Exception("it counts");
                r = Flying(out e, last: Worst(2013)); Played(Fly(r, e, "REDO=1"), false, null, "the camera stood still for 2.0 s while timed", "!run once more");
                r = Flying(out e, last: Worst(200)); Played(Fly(r, e), true, null, "!stood still");
                r = Flying(out e, last: Worst(2013)); m = Fly(r, e); m.FrameStarts = () => Even(0, 40, 25).Where(t => t < 10 || t > 12).ToList(); Played(m, true, null, "!stood still");   // (the game itself froze)
            });
            step("whole test: an add-on that never finds the game's code ends the test with a reason, but not while shaders are made", () =>
            {
                Runner.RouteProgress Up(bool known) => new Runner.RouteProgress { HostUp = true, Known = known };
                var m = Played(new Made { Route = Up(false) }, false, null, "the camera flight never started"); if (m.Now < 600 || m.Now > 620) throw new Exception($"ended after {m.Now} s");
                m = Played(new Made { Route = Up(false), Making = t => t < 700 }, false, null, "the camera flight never started"); if (m.Now < 990) throw new Exception($"ended after {m.Now} s, 700 s of them making shaders");
                var late = Up(true); Played(new Made { Route = late, Each = x => { if (x.Now > 900 && late.Finished == null) late.Finished = "bench route: FAILED: over"; } }, false, null, "!never started");
            });
            step("whole test: no frames seen: the queue waits, unless the game's card crashed", () =>
            {
                var m = Played(new Made { NoFrames = true }, false, null, "recorded no frames"); if (!m.Done.Contains("queue paused")) throw new Exception("the next tests run for nothing");
                m = Played(new Made { NoFrames = true, Lost = true }, false, null, "the graphics card crashed, and the game hung"); if (m.Done.Contains("queue paused")) throw new Exception("one crash stopped the queue");
                m = Played(new Made { NoFrames = true, TitleTells = true, DeckAt = 64 }, true, null, "timed from the game's window title for 30 s from the deck"); if (m.Facts.Method != "Window title" || !m.Files.Contains("caption.csv")) throw new Exception(m.Facts.Method);
                Played(new Made { Refuses = "error: the frame timer is not in this game" }, false, null, "not timed: error: the frame timer is not in this game"); Played(new Made { Said = "" }, false, null, "not counted: capture timed out");
            });
            step("whole test: a full disk ends it, a broken picture and generated frames do not count, a second program is followed", () =>
            {
                Played(new Made { FullAt = 30 }, false, null, "stopped: only 1.0 GB free on C:"); Played(new Made { Black = true, DeckAt = 64 }, false, null, "the picture was broken while timed");
                var m = new Made { Generated = true }; if (m.Play().Eligible != false || m.Facts.Rejection != "frame generation was on" || string.IsNullOrEmpty(m.Facts.SummaryRow)) throw new Exception("generated frames: " + m.Facts.Result);
                Played(new Made { SecondAt = 9 }, true, null, "the game runs as a second process (victory.exe)");
                // (it draws in the second program, and is in its world before the Lab has looked for one: PengVIn, 27 Dec 2026)
                // (whose frames count where the system doesn't tell: a small starter beside the game it started, Tequila 0.8.2; a game with a small tool of its own; a game still loading alone)
                foreach (var (own, others, game) in new[] { (60.0, new[] { (7, 9000.0, true), (8, 40.0, true) }, 7), (60, new[] { (7, 9000.0, false) }, 5), (60, new[] { (7, 300.0, true) }, 5), (9000, new[] { (7, 9500.0, true) }, 5), (300, new (int, double, bool)[0], 5) })
                    if (GameStarter.Game(5, own, others) is var g && g != game) throw new Exception($"a program of {own} MB: {g} is taken for the game, not {game}");
                // (and the add-on goes where that second program loads it from: Tequila 0.8.1's flight never started, its add-on lay beside the starter alone)
                var top = Lab.R("selftest-starter"); try
                {
                    foreach (var d in new[] { "native", "tools" }) Directory.CreateDirectory(Path.Combine(top, d));
                    foreach (var file in new[] { "tequila.exe", Path.Combine("native", "tequila.exe"), Path.Combine("tools", "other.exe") }) File.WriteAllText(Path.Combine(top, file), "");
                    var inner = string.Join(",", Runner.InnerFolders(Path.Combine(top, "tequila.exe")).Select(Path.GetFileName)); if (inner != "native") throw new Exception("the programs it may start lie in: " + inner);
                    if (Runner.InnerFolders(Path.Combine(top, "native", "tequila.exe")).Count > 0) throw new Exception("the game itself has none inside");
                }
                finally { if (Directory.Exists(top)) Directory.Delete(top, true); }
                foreach (var from in new[] { 2.0, 12 }) { var r = Flying(out var e, from); Played(new Made { SecondAt = 0, SecondDraws = true, WindowAt = 0, Making = t => false, Route = r, Each = e }, true, null, "the game runs as a second process (victory.exe)"); }
            });
            step("whole test: a game that froze before the test ended does not count; a hitch, a slow game and a file that ends early do", () =>
            {
                // (frames every ms, but none from one second to another; length: the seconds asked)
                List<double> Gap(double length, double ms, double from, double to) => Even(0, length, ms).Where(t => t <= from || t >= to).ToList();
                Made Spin(int length, List<double> starts) => new Made { DeckAt = 64, Asks = new[] { "TIMED=" + length }, FrameStarts = () => starts };
                const string froze = "not counted: the game froze before the test ended: ";
                var m = Played(Spin(30, Gap(30, 25, 25, 99)), false, null, froze + "5.0 s without a frame from second 25 of 30", "!run again"); if (m.Done.Contains("queue paused") || m.Facts.Rejection == null || m.Facts.SummaryRow != null) throw new Exception("not treated as other uncounted runs");
                Played(Spin(30, Gap(30, 25, 24, 29.5)), false, null, froze); Played(Spin(44, Gap(44, 25, 36, 99)), false, null, froze); Played(Spin(30, Gap(30, 25, 10, 99)), false, null, froze); Played(Spin(30, Gap(30, 100, 26, 99)), false, null, froze);
                Played(Spin(30, Even(0, 30, 100)), true, null); Played(Spin(30, Even(0, 30, 400)), true, null);   // (10 fps, and slower still)
                Played(Spin(30, Gap(30, 25, 27, 28.5)), true, null); Played(Spin(30, Gap(30, 25, 28.4, 29.9)), true, null);   // (a hitch that recovers)
                Played(Spin(30, Gap(30, 25, 10, 14)), true, null);   // (over long before the end: in its frame times, as ever)
                Played(Spin(30, Even(0, 29, 25)), true, null); Played(Spin(30, Even(1.5, 30, 25)), true, null);   // (a file that ends, or begins, a moment off)
                m = Spin(30, Gap(30, 25, 25, 99)); m.TimesUntold = true; Played(m, true, null);   // (no start times in the file: nothing is guessed)
                var r = Flying(out var e, seconds: 40.4); m = new Made { Route = r, Each = e, FlightCut = 40.4, FrameStarts = () => Even(0, 40.4, 25) }; Played(m, true, null);
                r = Flying(out e, last: r.Finished.Replace("1616 frames in 40.4 s", "1360 frames in 40.0 s")); m = new Made { Route = r, Each = e, FrameStarts = () => Gap(40, 25, 34, 99) }; Played(m, false, null, froze + "6.0 s without a frame from second 34 of 40");
                if (RunQuality.Froze(new double[0], new[] { 25.0 }, 30) != null || RunQuality.Froze(null, null, 30) != null) throw new Exception("a freeze without a frame's time");
            });
            step("whole test: a recorded run is timed when the watch alone says so", () =>
            {
                foreach (var name in new[] { "legend020-a", "winner162-b", "light-world" })
                {
                    string[] csv; using (var s = typeof(CoreChecks).Assembly.GetManifestResourceStream("Ltl.rec." + name + ".csv")) using (var r = new StreamReader(s)) csv = r.ReadToEnd().Split('\n').Select(l => l.Trim()).Where(l => l != "").ToArray();
                    var want = GameWatch.Replay(csv); var head = csv[0].Split(','); int At(string n) => Array.IndexOf(head, n); string shot = "";
                    double N(string[] p, string n) => At(n) >= 0 && At(n) < p.Length && U.TryD(p[At(n)], out var v) ? v : -1;
                    var rows = csv.Skip(1).Select(l => l.Split(',')).Where(p => p.Length > At("picture_change")).ToList(); var m = new Recording(rows.Select(p => { bool fresh = p[At("picture_change")] != "" && p[At("picture_change")] != shot; shot = p[At("picture_change")]; return (N(p, "time_s"), new GameSample { Cpu = N(p, "game_cpu_pct_of_pc"), Threads = 12, Gpu = Math.Max(0, N(p, "gpu_pct")), Vram = N(p, "game_vram_mb"), Write = N(p, "game_disk_write_mb_s"), Read = N(p, "game_disk_read_mb_s"), Shader = N(p, "shader_write_mb_s"), Window = true }, fresh ? N(p, "picture_change") : (double?)null); }).ToList());
                    var world = m.Play(out var timed); if (Math.Abs(world - want[0]) > 2 || (want[1] >= 0 && Math.Abs(timed - want[1]) > 2)) throw new Exception($"{name}: in the world at {world} and timed at {timed}, the watch says {want[0]} and {want[1]}");
                }
            });
            step("whole test: whatever happens it ends, is judged once and is queued again at most once", () =>
            {
                var x = new Random(23); double Some(double p, double to) => x.NextDouble() < p ? x.NextDouble() * to : -1;
                for (int i = 0; i < 300; i++)
                {
                    double quiet = Some(0.6, 200), late = Some(0.3, 400), hand = Some(0.3, 200); var m = new Made { Name = x.Next(5) == 0 ? "zq-warm" : "zq-r1", WorldAt = Some(0.8, 200), DeckAt = Some(0.5, 250), EndsAt = Some(0.15, 400), SkipAt = Some(0.1, 300), DeadAt = Some(0.1, 300), QuietAt = Some(0.15, 300), Watched = x.Next(4) > 0, NoFrames = x.Next(9) == 0, TitleTells = x.Next(3) == 0, Black = x.Next(9) == 0,
                        Making = t => t < quiet || late >= 0 && t > late && t < late + 60, Touches = t => hand >= 0 && t > hand && t < hand + 3, Asks = new[] { new[] { "EXTERNAL=deck", "EXTERNAL=world", "EXTERNAL=90" }[x.Next(3)], x.Next(2) == 0 ? "FROM=agent" : "REDO=1", x.Next(4) == 0 ? "RETRY=1" : "TIMED=20" } };
                    if (x.Next(3) == 0) { m.Route = Flying(out var each, 40 + x.Next(200), 5 + x.Next(60), x.Next(6) == 0 ? "" : null, x.Next(4) == 0); m.Each = each; }
                    var f = m.Play(); if (f.Eligible == true && (m.Queued.Count > 0 || f.Rejection != null || f.SummaryRow == null) || m.Queued.Count > 1 || f.Eligible != true && f.Rejection == null && m.Name != "zq-warm" || m.Done.Count(d => d == "finished" || d == "cancelled") != 1)
                        throw new Exception($"test {i}: {f.Result}, reason \"{f.Rejection}\", queued {m.Queued.Count} times: {string.Join(" | ", m.Events)}");
                }
            });
        }

        // A recorded run given to the watching and timing parts reading by reading.
        sealed class Recording
        {
            readonly List<(double T, GameSample S, double? Change)> rows; public Recording(List<(double, GameSample, double?)> rows) { this.rows = rows; }
            public double Play(out double timed)
            {
                var timing = new RunTiming("zq-r1", new[] { "EXTERNAL=world:30" }, false); var watch = new RunWatching("zq-r1", new GameWatch()); timed = -1;
                foreach (var (t, s, change) in rows)
                {
                    s.T = t; watch.Game.Add(s, change); if (watch.World == null) watch.LookForWorld(t, "", false, 30);
                    if (timed < 0 && timing.StartsNow(t, watch, new ShaderReading(), out _) && !timing.Unsettled) timed = t;
                }
                return watch.World ?? -1;
            }
        }
    }
}
