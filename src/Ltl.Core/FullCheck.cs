// A new version of the Lab checked from front to back, in one command (full_check): its own copy in Data\Versions\<name>, as try_version
// makes it, with a copy of the benchmark save; every step's outcome in one list, passed, failed or not checked, and what no program can
// check said as such. The person's own Lab, results, settings and saves are not touched, and nothing of the copy comes to the front but the
// games it starts.
// It takes longer than an agent's call may last, so a program of its own does the work (Work) and full-check.json tells how far it is.
// Broken off (the PC restarted, somebody came back to it), it goes on at the step it was at.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace Ltl
{
    sealed class FullCheck
    {
        internal const string Worker = "LTL_FULL_CHECK";   // (set, to its name, for the program that does the work)
        const string Passed = "passed", Failed = "failed", Open = "not checked"; const int TestMinutes = 25, ShaderMinutes = 75;
        sealed class GiveWay : Exception { public GiveWay(string why) : base(why) { } }   // (the PC is needed for something else: its step begins again later)

        static string FileIn(string dir) => Path.Combine(dir, "full-check.json");
        internal static bool Going(string dir) => File.Exists(FileIn(dir)) && Read(dir) is var s && Json.S(s, "verdict") == null && TryVersion.Open(s) != null;
        static D Read(string dir) { for (int i = 0; ; i++) try { return (D)Json.Parse(U.Read(FileIn(dir))); } catch (Exception) when (i < 20) { Thread.Sleep(50); } }

        // ---- what the tool does: begin it, or look how far it is ----
        public static object Run(string from, string name, string build, string hustler, int seconds, Func<int, bool> stopped)
        {
            if (Environment.GetEnvironmentVariable(Worker) is { Length: > 0 } mine) return new FullCheck(Path.Combine(TryVersion.Folder, mine)).Work();
            var dir = name == null ? null : Path.Combine(TryVersion.Folder, name);
            if (from != null)
            {
                foreach (var b in new[] { build, hustler }.Where(b => b != null)) if (!Directory.Exists(Path.Combine(Lab.Builds, b))) return $"No build '{b}' in {Lab.Builds} (see list_builds).";
                var no = TryVersion.Place(from, ref name, out dir); if (no != null) return no;
                Directory.CreateDirectory(dir); U.Write(FileIn(dir), Json.Write(new D { ["name"] = name, ["from"] = Path.GetFullPath(from), ["build"] = build, ["hustler"] = hustler, ["asked"] = DateTime.Now.ToString("s"), ["steps"] = new List<object>() }));
            }
            else if (dir == null || !File.Exists(FileIn(dir))) return name == null ? "Give from (a new version), or the name of a check going on." : $"No full check named '{name}'.";
            var until = DateTime.Now.AddSeconds(seconds); if (Json.S(Read(dir), "verdict") == null && !Going(dir)) Begin(name);
            while (Json.S(Read(dir), "verdict") == null && DateTime.Now < until && !stopped(1000)) { }
            return Told(Read(dir));
        }
        // (through the system's shell: a program started straight from here would hold on to the pipe the agent reads our answer from)
        static void Begin(string name)
        {
            var exe = Environment.ProcessPath; Environment.SetEnvironmentVariable(Worker, name);
            try
            {
                var words = TryVersion.Linux ? new[] { "-c", "\"$0\" --lab \"$1\" $2 full_check '{}' >/dev/null 2>&1 </dev/null &", exe, Lab.Root, TryVersion.Ltl(exe) ? "" : "agent" } : new[] { "agent", "full_check", "{}" };
                var psi = new ProcessStartInfo(TryVersion.Linux ? "/bin/sh" : exe) { UseShellExecute = !TryVersion.Linux, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Lab.Root }; foreach (var w in words) psi.ArgumentList.Add(w); using (Process.Start(psi)) { }
            }
            finally { Environment.SetEnvironmentVariable(Worker, null); }
            var dir = Path.Combine(TryVersion.Folder, name); for (int i = 0; i < 100 && !Going(dir) && Json.S(Read(dir), "verdict") == null; i++) Thread.Sleep(200);
        }
        internal static object Told(D state)
        {
            var steps = Json.L(state, "steps").OfType<D>().ToList(); int N(string r) => steps.Count(s => Json.S(s, "result") == r); var verdict = Json.S(state, "verdict");
            var o = new D { ["name"] = Json.S(state, "name"), ["verdict"] = verdict, ["going_on"] = verdict == null ? Json.S(state, "now") ?? "starting" : null, ["passed"] = N(Passed), ["failed"] = N(Failed), ["not_checked"] = N(Open), ["steps"] = steps, ["pictures"] = Json.S(state, "pictures"), ["folder"] = Json.S(state, "folder") };
            if (verdict == null) o["note"] = "Call full_check with only the name to go on waiting."; return o.Where(k => k.Value != null).ToDictionary(k => k.Key, k => k.Value);
        }
        internal static string Verdict(IEnumerable<object> steps)
        {
            var l = steps.OfType<D>().ToList(); int bad = l.Count(s => Json.S(s, "result") == Failed), ok = l.Count(s => Json.S(s, "result") == Passed), open = l.Count(s => Json.S(s, "result") == Open);
            return (bad == 0 ? $"GOOD: all {ok} checks passed" : $"NOT GOOD: {bad} of {ok + bad} checks failed ({string.Join("; ", l.Where(s => Json.S(s, "result") == Failed).Select(s => Json.S(s, "what")))})") + $". {open} things could not be checked: they are in the list.";
        }

        // What a program can't tell, or must not try on somebody's PC: always in the list, so that nobody takes it for checked.
        internal static readonly (string What, string Why)[] Never =
        {
            ("How the pages look", "somebody has to look at the pictures"), ("Windows' permission prompt for the frame timer", "only a person can answer it"),
            ("A build put in or taken out while the Lab is open", "the Builds folder is the person's own"), ("Taking back the choice of graphics card at closing", "it is the person's own Lab's: a copy leaves it alone"),
            ("Downloading a build, and its kept download", "it needs a link that works that day"), ("A first compile from nothing", "it takes up to an hour"), ("A real crash of a game", "none is made on purpose"), ("The update button", "it needs a newer release"),
            ("Sharing a result", "nothing of a try is ever sent"), ("Overlay in the game", "somebody has to see it over the game"),
        };

        // ---- the work itself, in a program of its own ----
        readonly string dir; readonly D state; readonly List<object> steps; string root, exe, turn; Process lab; uint touched; long looked; int fronts; bool playing;
        FullCheck(string dir) { this.dir = dir; state = Read(dir); steps = Json.L(state, "steps").ToList(); state["steps"] = steps; root = Json.S(state, "folder"); exe = Json.S(state, "program"); fronts = (int)(Json.N(state, "fronts") ?? 0); }
        void Keep() { state["fronts"] = fronts; U.Write(FileIn(dir), Json.Write(state)); }
        void Now(string what) { state["now"] = what; Keep(); }
        string In(string file) => Path.Combine(root, "Data", "Results", "Internal", file);

        object Work()
        {
            FileStream one; try { one = new FileStream(Path.Combine(dir, "full-check.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose); } catch (IOException) { return "This check is going on already."; }
            using (one) using (var me = Process.GetCurrentProcess())
            {
                state["pid"] = me.Id; state["pid_started"] = me.StartTime.ToUniversalTime().ToString("o"); CloseLeft(dir); Keep(); string build = Json.S(state, "build"), hustler = Json.S(state, "hustler");
                var todo = Steps(build, hustler).ToList(); var giveUp = DateTime.Now.AddHours(12);
                while (true)
                    try
                    {
                        Turn(giveUp);
                        foreach (var (what, how) in todo)
                        {
                            if (steps.OfType<D>().Any(s => Json.S(s, "what") == what)) continue;
                            Now(what); var took = Stopwatch.StartNew(); string result, said;
                            try { (result, said) = how(); }
                            catch (GiveWay) { throw; }
                            catch (Exception e) { (result, said) = (Failed, "the check itself went wrong: " + e.Message); Diagnostics.Log("full check: " + what, e); }
                            steps.Add(new D { ["what"] = what, ["result"] = result, ["said"] = said, ["minutes"] = Math.Round(took.Elapsed.TotalMinutes, 1) }); Keep();
                            if (result == Failed && root == null) break;   // (nothing to go on with)
                        }
                        foreach (var (what, why) in Never) steps.Add(new D { ["what"] = what, ["result"] = Open, ["said"] = why });
                        state["verdict"] = Verdict(steps); break;
                    }
                    catch (GiveWay w)
                    {
                        CloseLab(); Back(); if (DateTime.Now > giveUp) { state["verdict"] = "NOT FINISHED: it waited 12 hours for the PC (" + w.Message + "). Begin a new one with from."; break; }
                        Now("waiting: " + w.Message); Thread.Sleep(20000);
                    }
                    finally { CloseLab(); Back(); }   // (also when something here went wrong: the PC and the copy are not kept by a check that ended)
                Keep(); return Told(state);
            }
        }
        // The copy's window, still open from a check whose program was ended: closed, or a new one could not open beside it.
        internal static void CloseLeft(string dir)
        {
            if (!File.Exists(FileIn(dir)) || Read(dir) is not D s || Json.N(s, "window_pid") is not double pid || Json.S(s, "folder") is not string root) return;
            try { using (var p = Process.GetProcessById((int)pid)) if (Paths.Folder(p.MainModule.FileName).StartsWith(Paths.Folder(root), StringComparison.OrdinalIgnoreCase)) { p.Kill(true); p.WaitForExit(10000); } } catch (Exception e) when (e is ArgumentException || e is InvalidOperationException || e is System.ComponentModel.Win32Exception) { Diagnostics.Skipped(e); }
        }
        // The PC to itself (PcTurns), as any agent that times something. While it waits, it stands in the line.
        void Turn(DateTime giveUp)
        {
            var id = Guid.NewGuid().ToString("N").Substring(0, 8); int left = Json.S(state, "build") == null ? 15 : Json.S(state, "hustler") == null ? 75 : PcTurns.Longest;
            PcTurns.Change((l, now) => { l.Ask(new PcTurns.Turn { Id = id, Who = "Test Lab", What = "checking a new version from front to back", Minutes = left, Holds = true }, now); return 0; }); turn = id;
            for (string no; (no = Busy() ?? PcTurns.Change((l, now) => l.Start(id, now))) != null; Thread.Sleep(5000))
            {
                Now("waiting: " + no); if (DateTime.Now > giveUp) throw new GiveWay(no);
                if (!PcTurns.Look().Turns.Any(t => t.Id == id)) PcTurns.Change((l, now) => { l.Ask(new PcTurns.Turn { Id = id, Who = "Test Lab", What = "checking a new version from front to back", Minutes = left, Holds = true }, now); return 0; });
            }
            touched = Away.LastTouch();
        }
        void Back() { if (turn != null) PcTurns.Change((l, now) => { l.Done(turn, now); return 0; }); turn = null; }
        // The person's own Lab: testing, or a game started in it.
        static string Busy() => Agent.CurrentRun() is string run ? "the Lab is testing " + run : File.Exists(Lab.R("play-open.txt")) && int.TryParse(U.Lines(Lab.R("play-open.txt")).ElementAtOrDefault(1), out var pid) && Os.Processes.Alive(pid) ? "a build is being played" : null;

        // Every wait goes through here: does the person want the PC, and has the copy's window come to the front by itself?
        void Wait(int ms)
        {
            for (var end = Environment.TickCount64 + ms; ;)
            {
                if (Away.On && Away.LastTouch() != touched) throw new GiveWay("somebody came back to the PC");
                if (Environment.TickCount64 - looked > 5000)
                {
                    looked = Environment.TickCount64; if (Busy() is string busy) throw new GiveWay(busy);
                    PcTurns.Change((l, now) => { if (l.Now.FirstOrDefault(t => t.Id == turn) is { } t && t.Until < now.AddMinutes(10)) { l.Longer(turn, 30, now); } return 0; });
                    // (longer than one turn may be: given back and asked again, and the step begins anew)
                    if (!PcTurns.Look().Now.Any(t => t.Id == turn)) throw new GiveWay("its turn on the PC was over");
                }
                if (lab != null && !playing && !TryVersion.Linux && Os.Windows.FrontProcess() == lab.Id) fronts++;
                long left = end - Environment.TickCount64; if (left <= 0) return; Thread.Sleep((int)Math.Min(left, 400));
            }
        }
        // Waits for something; false: it did not come in that time.
        bool Until(Func<bool> there, double minutes, int every = 1000) { for (var end = DateTime.Now.AddMinutes(minutes); !there();) { if (DateTime.Now > end) return false; Wait(every); } return true; }

        // ---- the copy and its window ----
        string WindowProgram => TryVersion.Linux ? Path.Combine(root, "leonida-test-lab") : exe;
        string Name => Json.S(state, "name");
        object Ask(string tool, D args = null) => Json.Parse(AskText(tool, args));
        string AskText(string tool, D args = null) => TryVersion.Ask(exe, root, Name, tool, args);
        string Window(string action, D more = null)
        {
            OpenLab(); var a = more ?? new D(); a["action"] = action; var said = AskText("lab_window", a); return said;
        }
        void OpenLab()
        {
            if (lab != null && !lab.HasExited) return; CloseLab(); var beat = In("window-heartbeat.txt"); if (File.Exists(beat)) File.Delete(beat);
            // (nothing left of a step that was broken off)
            foreach (var d in new[] { "queue", "queue-paused" }) if (Directory.Exists(In(d))) foreach (var f in Directory.GetFiles(In(d), "*.txt")) File.Delete(f); if (File.Exists(In("current-run.txt"))) File.Delete(In("current-run.txt"));
            lab = TryVersion.Start(WindowProgram, root, Name, new string[0], false); state["window_pid"] = lab.Id; Keep();
            if (!Until(() => File.Exists(beat) || lab.HasExited, 2) || lab.HasExited) throw new Exception(lab.HasExited ? $"its window closed by itself (exit code {lab.ExitCode})" : "its window did not come in 2 minutes");
            Wait(4000);
        }
        // true: it closed by itself when asked.
        bool CloseLab()
        {
            bool well = true; if (lab == null) return true;
            try
            {
                if (!lab.HasExited)
                {
                    // (a test going on: ended by the copy itself, which then takes its files out of the build; asked to close, it would ask back)
                    if (File.Exists(In("current-run.txt"))) { try { AskText("skip_run"); } catch (Exception e) { Diagnostics.Skipped(e); } for (int i = 0; i < 60 && File.Exists(In("current-run.txt")); i++) Thread.Sleep(1000); }
                    if (File.Exists(In("shader-line-now.txt"))) { try { AskText("shader_jobs", new D { ["action"] = "remove", ["builds"] = new List<object> { Json.S(state, "hustler") } }); } catch (Exception e) { Diagnostics.Skipped(e); } for (int i = 0; i < 20 && File.Exists(In("shader-line-now.txt")); i++) Thread.Sleep(1000); }
                    if (!TryVersion.Linux) lab.CloseMainWindow(); else Process.Start("kill", lab.Id.ToString())?.Dispose();
                    if (!lab.WaitForExit(20000)) { well = false; lab.Kill(true); lab.WaitForExit(5000); }
                }
            }
            catch (Exception e) { well = false; Diagnostics.Skipped(e); }
            lab.Dispose(); lab = null; TryVersion.TakeOut(In("")); return well;
        }
        // What went wrong in the window or the runner since the count given.
        int Errors() => U.Lines(In("window-errors.txt")).Length + U.Lines(In("runner-errors.txt")).Length;
        string NewErrors(int before) { var l = U.Lines(In("window-errors.txt")).Concat(U.Lines(In("runner-errors.txt"))).ToList(); return l.Count <= before ? null : string.Join(" / ", l.Skip(before).Where(x => x.Trim() != "").Take(3)); }
        static (string, string) Say(bool ok, string said) => (ok ? Passed : Failed, said);

        // ---- the steps ----
        IEnumerable<(string, Func<(string, string)>)> Steps(string build, string hustler)
        {
            yield return ("It unpacks, and its own checks pass", SelfChecks);
            yield return ("Its window opens without an error", WindowOpens);
            yield return ("It answers agents' questions", Answers);
            foreach (var (what, page) in new[] { ("Add a build", "add"), ("Benchmark", "benchmark"), ("Settings", "settings"), ("Free up space", "cleanup"), ("Tools", "tools"), ("Events", "events"), ("This PC", "thispc"), ("Bug report", "bug-form"), ("Every report", "reports") }) yield return ("The page opens: " + what, () => Page(page));
            yield return ("A tick in Settings is saved at once", ClickToSave);
            foreach (var (b, kind) in new[] { (build, ""), (hustler, " (Hustler)") }.Where(x => x.Item1 != null))
            {
                bool h = kind != "";
                if (h) yield return ("Its shaders are made by the line of shader jobs" + kind, () => Shaders(b));
                yield return ("The benchmark counts" + kind, () => Test(b, "benchmark", "queue_benchmark", new D { ["build"] = b, ["runs"] = 1, ["warmup"] = false, ["settings_tools"] = false, ["why"] = "Full check" }));
                if (!h) yield return ("The window goes on after the first result", Standstill);
                yield return ("The camera flight counts" + kind, () => Test(b, "flight", "queue_test", null));
                if (!h) yield return ("A flight on trial, with only a name, a build and a route", () => Test(b, "trial", "trial_test", new D { ["build"] = b, ["route"] = LockedTest.Flight }));
                yield return ("Play: a minute in the game, closed, and its record is whole" + kind, () => Play(b));
            }
            if (build == null && hustler == null) yield return ("The tests and Play", () => (Open, "no build was given to try them with"));
            if (hustler != null) yield return ("Play and Warm up of a Hustler build without its render.pipelines", () => (Open, "a file would have to be taken out of the person's build"));
            if (build != null || hustler != null) yield return ("The page opens: Share a result", () => Page("share"));
            yield return ("It never came to the front by itself", () => TryVersion.Linux ? (Open, "only told on Windows") : Say(fronts == 0, fronts == 0 ? "watched all the time" : $"it was the window in front {fronts} times it was looked at"));
            yield return ("It closes, and leaves nothing of its own in the builds", Closes);
        }

        (string, string) SelfChecks()
        {
            string from = Json.S(state, "from"); if (exe == null || !File.Exists(exe)) { var no = TryVersion.Unpack(from, dir, out exe); if (no != null) return (Failed, no); state["program"] = exe; Keep(); }   // (kept at once: broken off in its checks, it is not unpacked over itself)
            var at = Path.GetDirectoryName(exe);
            var (ok, said, failed, version) = TryVersion.SelfChecks(exe, at, Name); if (failed.Count > 0) said += ": " + string.Join(" / ", failed.Take(5));
            state["program"] = exe; state["version"] = version; TryVersion.Settle(at); root = at; state["folder"] = at; state["pictures"] = In("ui-shots"); Keep(); return Say(ok, said);
        }
        (string, string) WindowOpens()
        {
            if (!File.Exists(WindowProgram)) return (Open, "there is no window program in it"); int before = Errors(); var took = Stopwatch.StartNew(); OpenLab(); Window("picture", new D { ["name"] = "start" }); Wait(3000);
            var wrong = NewErrors(before); return Say(wrong == null, wrong ?? "its picture is start-main.png");
        }
        (string, string) Answers()
        {
            var wrong = new List<string>(); var tools = new[] { "lab_status", "list_builds", "leaderboard", "list_tools", "crash_info", "get_events" }; foreach (var t in tools) { Wait(0); try { AskText(t, new D()); } catch (Exception e) { wrong.Add(t + ": " + e.Message); } }
            return Say(wrong.Count == 0, wrong.Count == 0 ? string.Join(", ", tools) : string.Join(" / ", wrong));
        }
        static readonly Regex TitleRx = new Regex("\"window\": *\"((?:[^\"\\\\]|\\\\.)*)\"");
        List<string> Windows() => TitleRx.Matches(Window("list")).Select(m => m.Groups[1].Value).Distinct().ToList();
        (string, string) Page(string page)
        {
            if (!File.Exists(WindowProgram)) return (Open, "there is no window program in it"); OpenLab(); int before = Errors(); Window("close"); Wait(500); var was = Windows();
            Window("open", new D { ["what"] = page }); Wait(2500); var now = Windows().Except(was).ToList(); Window("picture", new D { ["name"] = "page-" + page }); Window("close"); Wait(500);
            var wrong = NewErrors(before); return Say(wrong == null && now.Count > 0, wrong ?? (now.Count == 0 ? "nothing opened" : $"'{now[0]}'; its picture is page-{page}-1.png"));
        }
        (string, string) ClickToSave()
        {
            if (!File.Exists(WindowProgram)) return (Open, "there is no window program in it"); string Now() => U.Key(U.Lines(Path.Combine(root, "Settings.txt")), "DoneSound") ?? "0"; Window("close"); Window("open", new D { ["what"] = "settings" }); Wait(2500); var was = Now();
            Window("press", new D { ["words"] = "Sound" }); Wait(1500); var one = Now(); Window("press", new D { ["words"] = "Sound" }); Wait(1500); var two = Now(); Window("close"); return Say(one != was && two == was, $"'Play a sound': {was}, then {one}, then {two}");
        }
        (string, string) Shaders(string build)
        {
            OpenLab(); var asked = AskText("shader_jobs", new D { ["action"] = "add", ["builds"] = new List<object> { build } }); if (!asked.Contains("\"added\"")) return (Failed, asked.Trim()); object over = null;
            bool there = Until(() => (over = Json.L(Ask("shader_jobs"), "over").LastOrDefault(o => Json.S(o, "build") == build)) != null, ShaderMinutes, 10000); var said = Json.S(over, "result");
            return Say(there && said == "made", there ? $"{said}, {Json.S(over, "minutes")} min" : $"not over in {ShaderMinutes} minutes");
        }
        (string, string) Test(string build, string kind, string tool, D args)
        {
            OpenLab(); int tries = (int)(Json.N(state, "tries") ?? 0) + 1; state["tries"] = tries; Keep(); var name = $"fc{tries}-{kind}"; string run = name + "-r1";
            if (kind == "flight")
            {
                // (as the Benchmark window queues a camera flight: the deck spin's lines, and the route)
                args = new D { ["label"] = run, ["lines"] = new List<object> { "REPO=" + Path.Combine(Lab.Builds, build), "AUTO=1", "LAUNCHER=capture", "ARGS=--console series-x", "MAXSECONDS=600", "ROUTE=" + LockedTest.Flight, "TOOLS=0" }, ["why"] = "Full check" };
            }
            else args["name"] = name;
            var said = AskText(tool, args); if (!said.Contains("\"queued\"") && !said.Contains("\"runs\"")) return (Failed, "not queued: " + Regex.Replace(said, @"\s+", " ").Trim()); if (!TryVersion.Linux) AskText("start_tests"); string status = "";
            bool over = Until(() => Data.Over(status = File.Exists(In(run + "-status.txt")) ? U.Read(In(run + "-status.txt")).Trim() : ""), TestMinutes, 2000); if (!over) return (Failed, $"not over in {TestMinutes} minutes: {(status == "" ? "it never started" : status)}");
            var file = Path.Combine(root, "Data", "Results", Report.BuildName(run), Report.RunName(run), "run.json"); Until(() => File.Exists(file), 0.5); return Judge(File.Exists(file) ? Json.Parse(U.Read(file)) : null, status, kind == "trial");
        }
        // Is a run's report what a test of this version should leave? (trial: on no leaderboard, so never counted)
        internal static (string, string) Judge(object report, string status, bool trial)
        {
            if (report == null) return (Failed, "no result: " + status); var wrong = new List<string>(); double? fps = Json.N(Json.At(report, "frames"), "fps_median"), low = Json.N(Json.At(report, "frames"), "fps_1pct_low");
            if (!trial && !Json.B(report, "counted")) wrong.Add("not counted: " + (Json.S(report, "integrity_issue") ?? status)); if (trial && Json.B(report, "counted")) wrong.Add("a trial was counted");
            if (fps == null) wrong.Add("no frame times" + (trial ? ": " + status : "")); if (!trial && !Json.B(report, "locked")) wrong.Add("not the test that is the same every time" + (Json.B(report, "locked_try") ? "" : " (this build may have a script host of its own)"));
            if (Json.S(report, "motion_blur") != "off") wrong.Add("motion blur: " + (Json.S(report, "motion_blur") ?? "not known"));
            var said = fps == null ? "" : $"{U.F(fps.Value, "0.0")} fps, 1% low {(low == null ? "?" : U.F(low.Value, "0.0"))}" + (Json.B(report, "motion_blur_confirmed") ? "" : "; the game did not say itself that motion blur was off") + (Json.S(report, "method") is string m ? "; timed by " + m : "");
            return Say(wrong.Count == 0, string.Join("; ", wrong.Append(said).Where(s => s != "")));
        }
        (string, string) Standstill()
        {
            Wait(60000); var l = U.Lines(In("window-freezes.txt")).Where(x => x.Trim() != "").ToList(); return Say(l.Count == 0, l.Count == 0 ? "it never stood still, up to a minute after the result" : string.Join(" / ", l.TakeLast(3)));
        }
        (string, string) Play(string build)
        {
            OpenLab(); var tree = Path.Combine(Lab.Builds, build); Dictionary<string, string> Own() => Directory.EnumerateFiles(tree, "*.*", SearchOption.AllDirectories).Where(f => Regex.IsMatch(f, @"(\.(ini|cmd|bat|ps1)|play-set\.txt)$", RegexOptions.IgnoreCase) && new FileInfo(f).Length < 1 << 20).ToDictionary(f => f, StagedFile.Hash);
            var before = Own(); var open = In("play-open.txt"); if (File.Exists(open)) File.Delete(open); int errors = Errors(); int pid = 0; string crash = null, record = null; playing = true;
            try
            {
                AskText("play", new D { ["build"] = build }); if (!Until(() => File.Exists(open) && int.TryParse(U.Lines(open).ElementAtOrDefault(1), out pid), 6)) return (Failed, "the game did not start in 6 minutes" + (NewErrors(errors) is string e ? ": " + e : ""));
                var up = Stopwatch.StartNew(); while (up.Elapsed.TotalSeconds < 100 && Os.Processes.Alive(pid)) Wait(1000); if (!Os.Processes.Alive(pid)) crash = $"it closed by itself after {up.Elapsed.TotalSeconds:0} s";
                if (crash == null) using (var p = Process.GetProcessById(pid)) { if (!TryVersion.Linux) p.CloseMainWindow(); else Process.Start("kill", pid.ToString())?.Dispose(); if (!p.WaitForExit(20000)) { p.Kill(true); p.WaitForExit(10000); } }
            }
            finally
            {
                playing = false; if (pid != 0 && Os.Processes.Alive(pid)) try { using (var p = Process.GetProcessById(pid)) p.Kill(true); } catch (Exception e) { Diagnostics.Skipped(e); }
            }
            var kept = In("play"); Until(() => (record = Directory.Exists(kept) ? Directory.GetDirectories(kept, build + "-*").Where(d => File.Exists(Path.Combine(d, "session.json"))).OrderBy(d => d, StringComparer.Ordinal).LastOrDefault() : null) != null && !File.Exists(open), 1.5);
            var wrong = new List<string>(); if (crash != null) wrong.Add(crash); if (record == null) wrong.Add("no record of it"); else if (PlayGaps(U.Csv(Path.Combine(record, "timeline.csv"))) is string gap) wrong.Add(gap);
            var after = Own(); var changed = before.Keys.Where(f => !after.TryGetValue(f, out var h) || h != before[f]).Select(Path.GetFileName).ToList(); if (changed.Count > 0) wrong.Add("changed in the build's folder: " + string.Join(", ", changed.Take(5))); if (NewErrors(errors) is string bad) wrong.Add(bad);
            return Say(wrong.Count == 0, wrong.Count == 0 ? $"{Json.S(Json.Parse(U.Read(Path.Combine(record, "session.json"))), "played")}; its settings files are as they were" : string.Join("; ", wrong));
        }
        // One line a second while it was played: null, or what is missing.
        internal static string PlayGaps(IList<Dictionary<string, string>> rows)
        {
            if (rows.Count == 0) return "nothing was written down while it was played"; var at = rows.Select(r => double.TryParse(r.TryGetValue("second", out var n) ? n : "", System.Globalization.NumberStyles.Float, U.Inv, out var s) ? s : double.NaN).Where(s => !double.IsNaN(s)).ToList();
            if (at.Count < 30) return $"only {at.Count} seconds of it were written down"; double most = at.Zip(at.Skip(1), (a, b) => b - a).Max(); return most > 4 ? $"{most:0} seconds in a row are missing in its record" : null;
        }
        (string, string) Closes()
        {
            bool open = lab != null; bool well = CloseLab(); var left = new[] { In("input-stubs-placed.txt") }.Concat(Directory.Exists(In("run-lifetime")) ? Directory.GetFiles(In("run-lifetime"), "files.txt", SearchOption.AllDirectories) : new string[0]).Where(f => File.Exists(f) && U.Lines(f).Any(l => l.Trim() != "")).ToList();
            return !open ? (Open, "its window was not open at the end") : Say(well && left.Count == 0, !well ? "it did not close in 20 seconds" : left.Count == 0 ? "closed when asked; nothing left" : "files left in a build: " + string.Join(", ", left.SelectMany(U.Lines).Take(3)));
        }
    }
}
