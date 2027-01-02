// The game under test on this PC (ITestedGame): its program, window, pictures and memory, the frame timer, the readings that go
// with it, and what the run leaves behind. When to do any of it is MeasureLoop's to say.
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
    public static partial class Runner
    {
        // 5. Find the deck, time 30 s, take pictures (or run the fixed camera route when ROUTE= is set). 6. Results.
        static RunFacts MeasureGame(BenchmarkSession session, int pid)
        {
            var game = new RealGame(session, pid); var r = session.Run;
            var tools = RunTools.SetName(new[] { r.Has("DEEP=1") ? "Deep" : null, session.Wpr ? RunTools.Recorder : null, session.Rgp != null ? "RGP" : null, session.Environment.ContainsKey("VICTORY_CARD_TIMES") ? "Card times" : null });
            if (!r.Has("PRESS=0") && !r.Has("OWNWAY=0")) OwnWayIn.Follow(pid, session.Facts.Exe, line => Event(r.Label + ": " + line), session.RouteLog != null ? OwnWayIn.Way.InTest : 0, () => game.Press(game.Window(), false), on => game.ByItself = on);
            try { return new MeasureLoop(game, session.Facts, session.RouteLog != null, EnterFrom(r, 8), tools).Play(); }
            finally { game.FilmOver(); ForAway = false; }   // (its game is over: whoever comes back now takes nothing from it)
        }
        // A flight's outcome (RunJudging), under the name its checks know it by.
        internal static void FlightOutcome(string finished, bool person, ref RouteResult result, ref double[] ms, ref string why) => RunJudging.FlightOutcome(finished, person, ref result, ref ms, ref why);

        sealed class RealGame : ITestedGame
        {
            readonly BenchmarkSession session; readonly Run r; readonly RunFacts facts; readonly string label, exe, cacheDir; readonly bool deep, overlay, readings;   // (OVERLAY=0, READINGS=0: without them, to see what they cost)
            readonly DateTime started; readonly double begun; int pid; bool adopted, focusBack; readonly bool deckKnown;
            readonly Card card0; readonly long driver0, cache0; readonly int cacheFiles0; readonly CacheWatch caches; readonly List<string> disks;
            Thread pc, card, waits, hook; bool over, closed, timed, flies, flying; int smiPid, waitsFor; Dictionary<int, double> cpu0;

            string In(string file) => Lab.R(label + "-" + file);
            public RealGame(BenchmarkSession session, int pid)
            {
                this.session = session; this.pid = pid; r = session.Run; facts = session.Facts; label = r.Label; exe = facts.Exe; cacheDir = session.Cache; deep = r.Has("DEEP=1"); overlay = !r.Has("OVERLAY=0"); readings = !r.Has("READINGS=0");
                if (overlay) LabScreen.Now.BenchOverlayOn(pid, label);
                deckKnown = Data.DeckOk(); started = DateTime.Now; begun = Clock;
                // (the driver's own shader cache too: a game that fills it while timed is still making shaders)
                try { card0 = Os.Cards.Main(); driver0 = Os.Cards.DriverCacheBytes(card0); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                try { if (Directory.Exists(cacheDir)) { var fi = new DirectoryInfo(cacheDir).GetFiles("*", SearchOption.AllDirectories); cache0 = fi.Sum(x => x.Length); cacheFiles0 = fi.Length; } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                // Whether the game is still making shaders, from its shader caches (CacheWatch): the build's own and the driver's.
                var folders = new List<string> { cacheDir }; foreach (var ck in new[] { "VICTORY_CACHE_DIR", (session.Prefix ?? "VICTORY_") + "CACHE_DIR" }) if (session.Environment.TryGetValue(ck, out var cdw)) folders.Add(cdw);
                foreach (var cf in folders) if (!string.IsNullOrEmpty(cf)) try { Directory.CreateDirectory(cf); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                string[] driverFolders = null; try { driverFolders = Os.Cards.DriverCacheDirs(card0); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                caches = new CacheWatch(folders, driverFolders); disks = folders.Append(Lab.Results).ToList();
                route.Trying = Trial.Is(r.Lines); route.StopTrial = r.Has("TRIAL_STOP=1");
                StartMemory.Start(label, () => Volatile.Read(ref this.pid), () => Secs, () => Volatile.Read(ref timed) && (!Volatile.Read(ref flies) || Volatile.Read(ref flying)), () => stop || Volatile.Read(ref closed));
            }

            public double Secs => Clock - begun;
            public void Wait(int ms) => Sleep(ms);
            public bool Skipped => r.Skipped;
            public void Say(string text) => Event(text);
            public void Trouble(string text) => Err(text);
            public void Progress(string phase, double percent) => r.Progress(phase, percent);

            // ---- the program and its window ----
            public bool Alive() { Os.Processes.WatchExit(pid); if (Os.Processes.Alive(pid)) return true; Check(); return false; }   // (closed by the Lab's own end, which says so before it closes the game: that is no crash;
            // a game adopted from its launcher gets its handle here)
            public bool StartedAnew(bool follow)
            {
                using var next = Ltl.StartedAnew.Of(exe, pid, started.AddSeconds(-2)); if (next == null || !Os.OwnGames.Is(next.Id)) return false;
                if (follow) { pid = next.Id; Os.OwnGames.Add(pid); if (overlay) LabScreen.Now.BenchOverlayOn(pid, label); } return true;
            }
            public void Kill() => U.KillGame();
            public IntPtr Window() => Os.Windows.Largest((uint)pid);
            public int Height(IntPtr window) => Os.Windows.Height(window);
            public string Title(IntPtr window) => Os.Windows.Caption(window);
            public void Read(GameWatch watch, IntPtr window, double secs, bool light) { watch.ShaderBytes = watch.ShaderBytes ?? (() => caches.ShaderBytes); watch.Take(pid, window, secs, light); }
            public ShaderReading Shaders() => new ShaderReading { Watching = caches.Watching, Quiet = caches.QuietSeconds, Changes = caches.Changes };
            public string ShaderFolders => string.Join(", ", caches.Folders);
            CompileProgress making;
            public CompileProgress.View MakingShaders(bool follow)
            {
                if (!follow) { making?.Dispose(); making = null; return null; }
                making = making ?? new CompileProgress(U.BuildName(r.Tree ?? Path.GetDirectoryName(exe)), In("ztrx.log"), In("ztrx.err"), caches, r.Shaders);
                var v = making.Follow(pid); return ReferenceEquals(CompileProgress.Now, making) ? v : null;
            }
            public List<string> Log() => new[] { "ztrx.log", "ztrx.err" }.SelectMany(x => U.Head(In(x), 1 << 20)).ToList();
            // (the card the game draws on, once its readings began; the main one until then)
            public double CardMb => (drawsOn ?? Os.Cards.Main())?.VramMb ?? 0;
            Card drawsOn;
            public string NoRoom() => DiskRoom.Short(disks, DiskRoom.StopGb);
            public MemoryReading Memory()
            {
                try
                {
                    using var p = Process.GetProcessById(pid); double game = p.PrivateMemorySize64 / 1048576.0, inRam = p.WorkingSet64 / 1048576.0;
                    return Os.Pc.Memory(out var used, out var limit, out var free) ? new MemoryReading { GameMb = game, GameInRamMb = inRam, UsedMb = used, LimitMb = limit, FreeMb = free, Stall = Os.Pc.MemoryStall() } : null;
                }
                catch { return null; }
            }
            public bool DrawnByAnother => !adopted && Os.Processes.Drawing(pid) != pid;
            // The one that hands over the frames, where this system tells; else the one with a window, started after this run began, from the Builds folder, is followed.
            public string SecondProgram()
            {
                if (adopted) return null;
                try
                {
                    int drawing = Os.Processes.Drawing(pid); if (drawing != pid) { using var d = Process.GetProcessById(drawing); Adopt(drawing); NameOf(d); return d.ProcessName; }
                    foreach (var (_, p) in Os.Processes.NamedAny(Engine.ProcNames)) using (p)
                    {
                        // (only a game of the runner's own: one started by the build's program, in the runner's job; never the person's)
                        if (p.Id == pid || p.StartTime < started.AddSeconds(-2) || !U.GameProc(p) || !Os.OwnGames.Is(p.Id) || Os.Windows.Largest((uint)p.Id) == IntPtr.Zero) continue;
                        Adopt(p.Id); return p.ProcessName;
                    }
                }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                return null;
            }

            // A build's starter that opens another program of the same name in its folder (tequila.exe, native\tequila.exe): the run is that program's, and is named and compared as one.
            void NameOf(Process game)
            {
                try { var f = Os.Processes.ProgramOf(game); if (Path.GetFileName(f).Equals(Path.GetFileName(facts.Exe), StringComparison.OrdinalIgnoreCase) && BuildSettings.Inside(Path.GetDirectoryName(f), facts.Tree)) facts.Exe = f; }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            }

            void Adopt(int id) { pid = id; adopted = true; Os.OwnGames.Add(pid); if (overlay) LabScreen.Now.BenchOverlayOn(pid, label); }

            // ---- the keyboard and the screen ----
            public uint InputTick() => Os.Windows.LastInputTick();
            public bool InFront() => Os.Windows.FrontProcess() == (uint)pid;
            public bool Covered() { try { return Os.Windows.Over(Os.Windows.Front(), Window()); } catch { return false; } }
            public string ShownOn() { try { return Os.Windows.ShownOn(Window()); } catch { return null; } }
            volatile bool byItself; public bool ByItself { get => byItself; set => byItself = value; }
            public void Press(IntPtr window, bool space)
            {
                Os.Windows.PressEnter(window); if (space) Os.Windows.PressKey(window, 0x20, 0x39);
                if (session.Prefix != null && session.Environment.TryGetValue(session.Prefix + KeyScripts.KeysFile, out var keys)) try { KeyScripts.Press(keys); } catch (IOException) { }   // (the game reads it just now: the next press is two seconds away)
            }
            public void KeepInView(IntPtr window, bool onTop)
            {
                Os.Windows.KeepAwake();   // (the PC and its screen stay awake while a game is tested: system + display required)
                if (window == IntPtr.Zero) return;
                // The window that was in front before the game opened gets the focus back (once).
                var before = session.PreviousWindow;
                if (!focusBack) { focusBack = true; if (before != IntPtr.Zero && Os.Windows.Exists(before) && !Os.Windows.Over(before, window)) Os.Windows.GiveFocus(before); }
                // (the keyboard goes back to the person's window, but the game stays visible above it: covered, 96% of its
                //  frames never reached the screen and the recording showed one-second gaps, 12 Dec 2026. ONTOP=0: not kept above.)
                if (onTop) Os.Windows.KeepOnTop(Window(), LabScreen.Now.OverlayWindow);   // (asked again each time: a build can open its game window after a first one)
            }

            // ---- pictures ----
            string Shot(int second) => In($"shot-t{second:D4}.jpg");
            public void Picture(string name) => SaveShot(pid, In(name == "deck" ? "deck.jpg" : $"shot-{name}.jpg"));
            public bool Picture(GameWatch watch, int second) { var file = Shot(second); SaveShot(pid, file); if (!File.Exists(file)) return false; watch.Shot(file); return true; }
            public bool ShowsDeck(int second) { try { return deckKnown && LabDeck.IsDeck(Shot(second), 0); } catch { return false; } }
            public List<double> Details(int from)
            {
                try
                {
                    return Directory.GetFiles(Lab.Results, label + "-shot-t*.jpg").Where(p => int.TryParse(Regex.Match(Path.GetFileName(p), @"-t(\d+)\.jpg$").Groups[1].Value, out var t) && t >= from).Select(PictureDetail).ToList();
                }
                catch { return new List<double>(); }
            }
            public void DropPictures(IEnumerable<int> seconds) { if (File.Exists(In("deck.jpg"))) foreach (var t in seconds) try { File.Delete(Shot(t)); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }

            // ---- a camera flight ----
            readonly RouteProgress route = new RouteProgress();
            public RouteProgress Flight() { session.Flight?.Poll(); route.Again = RunAgain.Is(r.Lines); route.Poll(label, session.RouteLog); return route; }
            public long FlightEnd() => FlightTrim.Clocks(File.Exists(session.RouteLog) ? File.ReadAllLines(session.RouteLog) : null).Select(z => z.Item2).DefaultIfEmpty(0).Max();
            public long LastFrame() => FlightTrim.LastQpc(In("presentmon.csv"));
            public string CutToFlight(out double flown, out string readingsNotCut)
            {
                var log = session.RouteLog != null && File.Exists(session.RouteLog) ? session.RouteLog : In("ztrx.err"); readingsNotCut = null;
                var why = FlightTrim.CutFile(In("presentmon.csv"), log, out flown); if (why == null) readingsNotCut = FlightTrim.CutReadings(label, log);
                return why;
            }

            // ---- the frame timer ----
            public string StartTiming(int seconds, bool flight)
            {
                File.Delete(In("presentmon.done")); if (r.Has("VIDEO=1")) StartFilm(flight);
                // (a flight's capture has each frame's start on Windows' performance counter, to be cut to the zones: FlightTrim)
                return Os.Helper.Request("time", flight ? new[] { pid.ToString(), seconds.ToString(), label, "qpc" } : new[] { pid.ToString(), seconds.ToString(), label }, 15000);
            }
            Film film;
            // (a flight's timing begins long before it flies, so its film has time to begin; the deck spin's is waited for)
            void StartFilm(bool flight)
            {
                if (Os.Name != "Windows") return;   // (said before the game was started: GetFfmpeg)
                var drawn = Size.Empty; try { using var m = Os.GameMemory.Open(pid); if (m != null && StraightIn.Image(m, true) is var image && image != 0) drawn = HeldSettings.Drawn(m, image); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                var route = session.RouteFile; var test = route == null ? "deck spin" : LockedTest.IsBenchmark(FlightName(route)) ? "whole benchmark" : RouteBench.Shown(FlightName(route)).ToLowerInvariant();
                film = new Film(label, U.BuildName(r.Tree) ?? Report.BuildName(label), test, (Os.Cards.GameCard(pid) ?? Os.Cards.Main())?.Vendor ?? "", Window, drawn, AddTool, Event); if (!flight) film.Wait(10000);
            }
            static string FlightName(string file) { var n = Path.GetFileNameWithoutExtension(file); return n.EndsWith("-locked") ? n.Substring(0, n.Length - 7) : n; }
            // The run is over, however it ended: nothing films on, and a recording nobody kept goes.
            public void FilmOver() => film?.Discard();
            public string EndTiming() => Os.Helper.Request("time_end", new string[0], 20000);
            public bool TimingDone() => File.Exists(In("presentmon.done"));
            public string TimingSaid() => U.Read(In("presentmon.done")).Trim();
            public FrameTimes Frames() => FrameTimes.Of(PmTable.Load(In("presentmon.csv")));
            public void DropFrames() { try { File.Delete(In("presentmon.csv")); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }

            // ---- the readings that go with it ----
            PartPictures parts;   // (one of each part of the benchmark)
            bool Over => stop || Volatile.Read(ref over);
            public void StartReadings(int seconds, int from, bool flight)
            {
                facts.ScreenHz = Os.Windows.PrimaryHz(); Volatile.Write(ref flies, flight); Volatile.Write(ref timed, true);   // (a flight is recorded from long before it flies: WaitsAgain)
                // (the timed window, for checks against the game's log and memory.csv: ab_summary)
                try { U.Write(In("timed.txt"), $"start_utc={DateTime.UtcNow:o}\r\nstart_qpc={Stopwatch.GetTimestamp()}\r\nseconds={seconds}\r\nfrom_s={from}\r\n{(Os.Windows.Locked() ? "pc_locked=1\r\n" : "")}"); } catch (Exception ex) { Err($"{label}: could not save timed.txt: {ex.Message}"); }
                if (flight && facts.Locked) try { parts = PartPictures.Start(pid, label, session.RouteFile, () => Over || Volatile.Read(ref closed), Event); } catch (Exception e) { Diagnostics.Log("part pictures", e, label); }
                cpu0 = CpuTimes(); if (!readings) { Event($"{label}: without the readings of the PC and the card (READINGS=0)"); return; }
                HeldSettings.Watch(pid, label, seconds, () => Over, Event);   // (the settings the game itself holds, at the start and at the end)
                pc = Os.Counters.Record(pid, seconds, In("telemetry.csv"), () => Over, () => caches.ShaderBytes);
                if (!flight) waits = Os.Counters.RecordWaits(pid, seconds, In("thread-waits.csv"), () => Over);   // (a flight's: from its own start, WaitsAgain)
                // A build with the Lab hook (HookReader) tells its own timings: <run>-hook.csv and .json.
                hook = HookRecord.Start(pid, seconds, label, r.Has("HOOK=2") || r.Has("CARDTIMES=1") ? HookReader.Detail : HookReader.Frames, overlay && LabScreen.Now.BenchOverlayMode == "detailed" && LabScreen.Now.Open && !r.Has("HOOK=1"), () => Over, Event);   // (over: also when a flight ends before its capture's length)   // (the Detailed overlay shows the card's heaviest work: the Lab's own timer in detail, a build's hook never, which costs a few percent; HOOK=1 keeps both light)
                StartCard(seconds);
            }
            // The card the game draws on (where its video memory is), and its readings once a second: nvidia-smi for an
            // NVIDIA card (told which card), the Test Lab's own reader for any other (Gpu.cs), into one file of nvidia-smi's columns.
            void StartCard(int seconds)
            {
                // (a driver that does not tell what a game uses, such as nouveau: on a PC with one card it is that one)
                var meant = Os.Cards.Main(); var used = Os.Cards.GameCard(pid) ?? (Os.Cards.All().Count == 1 ? meant : null); over = false; drawsOn = used;
                if (used != null && meant != null && used.BusId != meant.BusId) Event($"{label}: the game draws on {used.Name}, not on {meant.Name}: its result is that card's");
                try { if (used == null) File.Delete(In("gpu-card.txt")); else U.Write(In("gpu-card.txt"), $"name={used.Name}\r\nmaker={used.Vendor}\r\ndriver={used.DriverShown}\r\ndriver_windows={used.Driver}\r\nluid={used.Luid}\r\npci_bus={used.Bus}\r\nvram_mb={Math.Round(used.VramMb)}\r\n"); } catch (Exception ex) { Err($"{label}: could not save gpu-card.txt: {ex.Message}"); }
                var smi = Os.Cards.NvidiaSmi; if (!session.Plan.Smi && !deep) return;
                if (used != null && (used.Vendor != "nvidia" || smi == null))   // (an NVIDIA card with the free driver, nouveau, has no nvidia-smi)
                {
                    card = Os.Cards.Record(used, seconds + 5, deep ? 100 : 1000, In("gpu.csv"), () => Over);
                    Event($"{label}: the game draws on {used.Name}: its readings from {(Os.Name != "Windows" ? "its driver" : used.Vendor == "amd" ? "AMD's display library and Windows" : used.Vendor == "intel" ? "Intel's graphics library and Windows" : "Windows")}");
                }
                else if (smi != null)
                {
                    const string basic = "timestamp,power.draw,power.limit,temperature.gpu,clocks.gr,clocks.mem,utilization.gpu,utilization.memory,memory.used,memory.total,fan.speed,pstate";
                    var more = deep ? session.SmiDeep : ""; more += string.Concat(session.SmiLight.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Where(f => !(deep ? session.SmiDeep : "").Contains(f)).Select(f => "," + f));   // (DEEP=1: its extra fields, checked before the game started)
                    try
                    {
                        smiPid = Os.Processes.Start(smi, $"--query-gpu={basic}{more} --format=csv,nounits -lms {(deep ? 100 : 1000)}{(used != null && used.Vendor == "nvidia" && used.BusId != "" ? " --id=" + used.BusId : "")}", Lab.Results, In("gpu.csv"), In("gpu.err"));
                        AddTool(smiPid);
                    }
                    catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                }
            }
            public void WaitsAgain(int seconds, int start)
            {
                Volatile.Write(ref flying, true); Volatile.Write(ref waitsFor, start); if (!readings) return; waits?.Join(3000);
                waits = Os.Counters.RecordWaits(pid, seconds, In("thread-waits.csv"), () => Over || Volatile.Read(ref waitsFor) != start);
            }
            public void EndReadings() { Volatile.Write(ref over, true); Volatile.Write(ref timed, false); }
            void StopSmi() { if (smiPid != 0) StopTool(smiPid); smiPid = 0; }
            public string ReadingsDone(int seconds)
            {
                StopSmi(); EndReadings(); card?.Join(3000); pc?.Join(8000); waits?.Join(3000); hook?.Join(3000);
                return Background(cpu0, seconds);
            }
            public double CardHeldMb()
            {
                try
                {
                    var file = Data.CardCsv(label); if (!File.Exists(file)) return -1;
                    var rows = File.ReadAllLines(file); int at = rows.Length == 0 ? -1 : Array.FindIndex(rows[0].Split(','), h => h.Trim().StartsWith("memory.used")); if (at < 0) return -1;
                    var held = rows.Skip(1).Select(x => x.Split(',')).Where(p => p.Length > at && U.TryD(p[at], out _)).Select(p => U.D(p[at])).OrderBy(v => v).ToList();
                    return held.Count > 0 ? held[held.Count / 2] : -1;
                }
                catch { return -1; }
            }

            // ---- what the run leaves behind ----
            public void Keep(string file, IEnumerable<string> lines)
            {
                try { if (file.EndsWith(".txt")) U.Write(In(file), string.Join("\r\n", lines) + "\r\n"); else File.WriteAllLines(In(file), lines); } catch (Exception ex) { Err($"{label}: could not save {file}: {ex.Message}"); }
            }
            public void Crashed(GameSample last, double memoryPct, bool ended)
            {
                int? code = ended ? Os.Processes.ExitCode(pid) : null; var logs = new[] { In("ztrx.err"), In("ztrx.log") };
                // (its own words say it refused an option or a setting: the test's second try, which comes anyway, goes without it)
                var refused = RefusedAtStart.In(code, Secs, Volatile.Read(ref timed), logs.SelectMany(f => Crash.Tail(f, 12)), r.Given.Args, r.Given.Settings);
                bool again = RefusedAtStart.Remember(exe, refused) && !r.Has("RETRY=1"); if (refused != null) Event($"{label}: {RefusedAtStart.Said(refused, again)}");
                Crash.Collect(In("crash.txt"), label, exe, r.Tree, started, logs, last, memoryPct, code, refused == null ? null : new[] { RefusedAtStart.Line + refused });
            }
            public bool HasCrashRecord => File.Exists(In("crash.txt"));
            public bool CardLost() => Crash.CardLost(label, started);
            public void Problem(string step, string what) { if (!Trial.Is(r.Lines)) Ltl.Stats.Problem(step, what, U.BuildName(r.Tree) ?? Report.BuildName(label)); }
            public void Again(RunAgain again) => Data.Enqueue(again.File, again.Lines, QueuePause.FolderFor(label));
            public void SetAside(string why) { if (!Trial.Is(r.Lines)) Runner.SetAside(r, exe, why); }
            public void PauseQueue() => PauseForNoFrames(label);
            public void WatchingOver(GameWatch watch, IEnumerable<string> rows)
            {
                LabScreen.Now.BenchOverlayOff(); EndReadings(); Volatile.Write(ref closed, true);
                try { parts?.Done(U.Lines(session.RouteLog)); } catch (Exception e) { Diagnostics.Log("part pictures", e, label); }
                try { Keep("state.csv", rows); if (caches.Grown() is { Count: > 1 } made) Keep("shader-files.csv", made); }
                finally { try { watch.Close(); } finally { caches.Dispose(); } }
            }
            bool rgpOn;
            public void AfterTiming(int timedFrom) { rgpOn = Runner.AfterTiming(r, exe, pid, timedFrom, session.Rgp); StopSmi(); }
            public void Cancel()
            {
                if (session.Rgp != null) Rgp.Stop(session.Rgp); StopSmi();
                U.Write(In("captures-interrupted.txt"), "Capture was interrupted. Any raw capture files may be incomplete.");
                var cancelled = Os.Helper.Request("cancel_capture", new[] { label }, 65000);
                Event($"{label}: cancelled captures ({cancelled})");
            }
            public void Finish()
            {
                film?.Stop(); FinishCaptures(r, session.Wpr, session.RouteLog != null);
                if (film != null) { r.Progress("Saving the video", 99); film.Keep(U.Lines(In("timed.txt")).ToArray()); }
            }
            public void ToolsUsed()
            {
                // (what the run really had: a capture that did not start cost nothing, so it is not in the run's set of tools)
                WriteTools(r, session.Plan, deep, session.Wpr, rgpOn); lifetime.Advance(RunLifetime.Phase.Validate);
            }
            public string DriverHurt() => Os.Crashes.DriverHurt(started);
            public string[] ToolLines() => U.Lines(In("tools.txt")).ToArray();
            public Dictionary<string, object> Stats() { var csv = In("presentmon.csv"); return FlightPlaces.Overall(Ltl.Frames.Stats(csv), session.RouteLog == null ? null : FlightPlaces.Of(PmTable.Load(csv), U.Lines(session.RouteLog), Stopwatch.Frequency)); }
            public string NotTheSame() => LockedTest.Missed(U.Lines(session.RouteLog));
            public string Unproven() => LockedTest.Unproven(U.Lines(session.RouteLog));
            public IEnumerable<string> NotHeld() => LockedTest.NotHeld(U.Lines(session.RouteLog));
            public string MotionBlur() => TestBlur.Seen(HeldSettings.Of(label), Log());
            public string GeneratedFrames() => FrameGen.Check(label);
            public string ToolSet() => RunTools.Of(label);
            public string TimeOfDay => DateTime.Now.ToString("HH:mm");
            public string Took => Minutes(r.Took);
            public string CacheWords()
            {
                string words = null;
                try { string cd = session.Environment.TryGetValue("VICTORY_CACHE_DIR", out var cdx) && Directory.Exists(cdx) ? cdx : cacheDir; if (Directory.Exists(cd)) { var fi = new DirectoryInfo(cd).GetFiles("*", SearchOption.AllDirectories); long c1 = fi.Sum(x => x.Length); words = $"{c1 / 1048576.0:0} MB in {fi.Length} files at the end" + (cd == cacheDir ? $"; this run added {(c1 - cache0) / 1048576.0:0.#} MB and {fi.Length - cacheFiles0} files" : "") + $" ({cd})"; } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                try { var dcd = Os.Cards.DriverCacheDirs(card0); if (dcd.Length > 0) { long dc1 = Os.Cards.DriverCacheBytes(card0); words = (words ?? "") + (string.IsNullOrEmpty(words) ? "" : "; ") + $"{CardFacts.MakerName(card0)} driver's own shader cache: {dc1 / 1048576.0:0} MB, this run added {(dc1 - driver0) / 1048576.0:0.#} MB ({string.Join(", ", dcd)})"; } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                return words;
            }
        }
    }
}
