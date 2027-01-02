// A build's own shader preparation, run before any benchmark of it (the owner, 20 Dec 2026: "any build that has a
// precompile setting has it run before we do any benchmark on it").
//
// Found in the build's own program, the same way for every build (nothing is written per build):
//   1. a `precompile` or `prepare-shaders` command (CNF, LMB, LarpSandwich: precompile; VODKA, Tequila, Beer:
//      prepare-shaders; Sauce: prewarm; KittyGasm: prepare). How to call it is read from its own --help: its PATHS get the game's own files (shaders.rpf,
//      the game's exe and DLLs: never the game's folder, which on this PC also holds the Test Lab and its results, so a
//      scan of the folder ran through the whole Lab and stopped partway); --pipelines / --prepare-mode full when it has
//      them; --cache-dir the run's own cache (the folder holding pipelines\ and shaders\).
//      (prewarm and prepare are extras of those builds' launchers, which start the game also when one fails: so does a run.)
//   2. else <PREFIX>PRELOAD=1 (Bandaid, Fidelity): the game itself builds every pipeline it listed and leaves
//      ("pipelines: preload done, leaving").
//   3. the game's own program made for Windows (Hustler.cs): started with <PREFIX>PC_RENDER_COMPILE, it makes every shader and ends.
//   4. a build pack's `prepare` line (nativ64: `nativ64-run --prepare`): the arguments with which that program does it.
// Run with the run's own environment (its switches, its cache, its save), so it fills the caches the run loads.
// Done once per program and cache: a note in Results\Internal\prep\ (the program's size and time and the cache), so the
// next run of the same build goes straight on. Checked: the command must end by itself with exit code 0 (a preload:
// its "preload done" line); otherwise the run is not run, with the reason (a benchmark on a half-made cache is not one).
// PREP=0 in a queue file: not run for that test.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static partial class Runner
    {
        static readonly Dictionary<string, string> prepKind = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // What preparation a program offers: "cmd:<name>", "preload:<PREFIX>", "own:<setting>", "pack:<arguments>", or "" (none).
        internal static string PrepKind(string exe, string prefix)
        {
            if (Hustler.CanWarmUp(exe)) return "own:" + Hustler.WarmUp(Engine.OfExe(exe));
            if (Engine.OfExe(exe) is Engine pack && pack.Prepare != "") return "pack:" + pack.Prepare;
            if (Engine.OfExe(exe) is { Home: not "" }) return "";   // (it takes no commands: asked about one it starts as the game, in the person's own folder, and crashes)
            var fi = new FileInfo(exe); var key = exe + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks + "|" + prefix;
            lock (prepKind) if (prepKind.TryGetValue(key, out var k0)) return k0;
            string kind = "";
            try
            {
                var commands = new[] { "precompile", "prepare-shaders", "prewarm", "prepare" }; const string done = "preload done"; var text = new ProgramText(exe).Which(commands.Append(prefix + "PRELOAD").Append(done).ToArray());
                foreach (var c in commands)
                {
                    if (!text.Contains(c)) continue;
                    var help = U.Run(exe, c + " --help", Path.GetDirectoryName(exe), 30000) ?? "";
                    if (Regex.IsMatch(help, @"Usage:\s+\S+\s+" + Regex.Escape(c) + @"(?![\w-])")) { kind = "cmd:" + c; break; }
                }
                if (kind == "" && !string.IsNullOrEmpty(prefix) && text.Contains(prefix + "PRELOAD") && text.Contains(done)) kind = "preload:" + prefix;
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            lock (prepKind) prepKind[key] = kind;
            return kind;
        }

        // The game's own files for a command's PATHS: its shaders, its exe and its DLLs (top of the game folder only).
        static IEnumerable<string> GameFilesForPrep()
        {
            var g = Lab.GameDir; if (string.IsNullOrEmpty(g) || !Directory.Exists(g)) yield break;
            var rpf = Path.Combine(g, "shaders.rpf"); if (File.Exists(rpf)) yield return rpf;
            // (only the files the game's own package lists, when its layout file is there: the game folder also holds others'
            // files, such as the Lab's route DLL)
            HashSet<string> listed = null;
            foreach (var lay in Directory.GetFiles(g, "layout_*.xml"))
                try { listed = listed ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase); foreach (Match mm in Regex.Matches(File.ReadAllText(lay), @"Include=""([^""]+)""")) listed.Add(mm.Groups[1].Value); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            foreach (var f in Directory.GetFiles(g, "*.exe").Concat(Directory.GetFiles(g, "*.dll")).OrderBy(x => x))
                if (listed == null || listed.Count == 0 || listed.Contains(Path.GetFileName(f))) yield return f;
        }

        // Where a run keeps its shaders: the cache folders its environment names (made here when it is the build's first time, so they are watched from
        // the start), its own home inside the Lab's cache, and the one holding pipelines\ and shaders\. (never the person's whole AppData)
        internal static List<string> ShaderFolders(Dictionary<string, string> env)
        {
            var o = new List<string>();
            foreach (var kv in env.Where(kv => !string.IsNullOrEmpty(kv.Value)))
            {
                bool cache = kv.Key.EndsWith("CACHE_DIR", StringComparison.OrdinalIgnoreCase), ours = BuildSettings.Inside(kv.Value, Lab.Cache);
                if (!cache && !(ours && kv.Key.Equals("LOCALAPPDATA", StringComparison.OrdinalIgnoreCase))) continue;
                if (ours) try { Directory.CreateDirectory(kv.Value); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                o.Add(kv.Value);
            }
            if (PrepCacheDir(env) is string prep) o.Add(prep);
            // (one inside another is watched with it)
            o = o.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); return o.Where(f => !o.Any(x => !ReferenceEquals(x, f) && BuildSettings.Inside(f, x))).ToList();
        }

        // The run's cache: the folder holding pipelines\ and shaders\ under the run's cache or LOCALAPPDATA.
        // listed: only one whose pipelines\ holds the build's list already. A first start makes that folder and may end before it writes the
        // list (LMB starts itself anew at its first start screens), and the build's command then stops at the missing list.
        static string PrepCacheDir(Dictionary<string, string> env, bool listed = false)
        {
            bool Is(string d) => Directory.Exists(Path.Combine(d, "pipelines")) && Directory.Exists(Path.Combine(d, "shaders"))
                && (!listed || Directory.EnumerateFiles(Path.Combine(d, "pipelines"), "*", SearchOption.AllDirectories).Any());
            var roots = env.Where(kv => kv.Key.EndsWith("CACHE_DIR", StringComparison.OrdinalIgnoreCase) || kv.Key.Equals("LOCALAPPDATA", StringComparison.OrdinalIgnoreCase))
                .Select(kv => kv.Value).Where(v => !string.IsNullOrEmpty(v) && Directory.Exists(v)).ToList();
            foreach (var root in roots)
            {
                if (Is(root)) return root;
                try
                {
                    var hit = Directory.EnumerateDirectories(root, "pipelines", SearchOption.AllDirectories).Select(Path.GetDirectoryName)
                        .Where(Is).OrderByDescending(d => Directory.GetLastWriteTimeUtc(d)).FirstOrDefault();
                    if (hit != null) return hit;
                }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            }
            return null;
        }

        // The arguments a build's preparation command is run with, read from that command's own --help: by a benchmark and by
        // Play's Warm up alike (Play wrote its own, the game's files for every precompile: LMB and Nerr take a cache folder and no
        // files, and stopped at "unexpected argument"; issue #47). null: it needs its cache folder and the build has none yet.
        internal static string PrepArgs(string command, string help, Func<string> cacheDir, Func<IEnumerable<string>> gameFiles, int jobs = 0)
        {
            var a = new List<string> { command };
            // What the benchmarks draw, not every pipeline the game lists (CNF's full list: 83,707 pipelines, near 3 hours):
            // the build's own "used only" choice when it has one, else its fullest. Runs that draw more add to it (PrepareBuild).
            if (Regex.IsMatch(help, @"--used-only\b")) a.Add("--used-only");
            else if (Regex.IsMatch(help, @"--tier\s*<") && Regex.IsMatch(help, @"\bessential\b")) a.Add("--tier essential");
            else if (Regex.IsMatch(help, @"--prepare-mode\b") && Regex.IsMatch(help, @"\bbalanced\b")) a.Add("--prepare-mode balanced");
            else if (Regex.IsMatch(help, @"--prepare-mode\b")) a.Add("--prepare-mode full"); else if (Regex.IsMatch(help, @"--pipelines\b")) a.Add("--pipelines");
            if (jobs > 0 && Regex.IsMatch(help, @"--jobs\s*<")) a.Add("--jobs " + jobs);
            if (Regex.IsMatch(help, @"--cache-dir\s*<")) { var cd = cacheDir(); if (cd == null) return null; a.Add($"--cache-dir \"{cd}\""); }
            if (Regex.IsMatch(help, @"--scan\s*<") && gameFiles().FirstOrDefault(p => p.EndsWith(".rpf", StringComparison.OrdinalIgnoreCase)) is string rpf) a.Add($"--scan \"{rpf}\"");
            // (EngineHook: "precompile <EXE>", the game's own program, without which it refuses to begin)
            if (Regex.IsMatch(help, @"Usage:[^\n]*(?<!--[\w-]+[ =])<(EXE|GAME_EXE|GAME|TITLE)>") && gameFiles().Where(p => p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)).OrderByDescending(p => Path.GetFileName(p).ToLowerInvariant() is "game_scarlett_master.exe" or "game.exe").FirstOrDefault() is string game) a.Add($"\"{game}\"");
            if (Regex.IsMatch(help, @"\[PATHS\]")) a.AddRange(gameFiles().Select(p => "\"" + p + "\""));
            return string.Join(" ", a);
        }
        // The same for Play's Warm up, asked of the program itself with the settings it will run with (on a worker: it can take seconds).
        internal static string PrepArgs(string exe, string command, Dictionary<string, string> env) =>
            PrepArgs(command, U.Run(exe, command + " --help", Path.GetDirectoryName(exe), 30000) ?? "", () => PrepCacheDir(env, listed: true), GameFilesForPrep, ShaderThreads.Jobs());

        // Why a preparation ended by itself with an error: in plain words where its last line says that Windows refused its DirectX (issue #92).
        internal static string Stopped(int code, string last, Func<bool> lacksDirectX) =>
            unchecked((uint)code) == 0x887e0003 || last.Contains("0x887E0003", StringComparison.OrdinalIgnoreCase) ? Crash.DirectXRefused(lacksDirectX()) : $"it ended with code {code}";

        // A command that refused its arguments, before it did anything (the words every build's command line has for it).
        internal static bool Refused(int code, string said) => code == 2 && Regex.IsMatch(said, @"^\s*error: ", RegexOptions.Multiline) && said.Contains("try '--help'");

        // Were this program's shaders prepared for a test before, as it is now (not replaced since)? From the notes PrepareBuild leaves.
        public static bool Prepared(string exe)
        {
            try
            {
                var dir = Lab.R("prep"); if (!Directory.Exists(dir) || !File.Exists(exe)) return false;
                var written = File.GetLastWriteTimeUtc(exe);
                return Directory.GetFiles(dir, "*.txt").Any(f => U.Lines(f).Contains("exe=" + exe, StringComparer.OrdinalIgnoreCase) && File.GetLastWriteTimeUtc(f) > written);
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); return false; }
        }

        // Runs the build's preparation when it has one and it has not been done for this program and cache. null: go on;
        // else the reason the run is not run.
        static string PrepareBuild(Run r, string exe, string gameArgs, string workDir, Dictionary<string, string> env, string prefix)
        {
            if (r.Has("PREP=0") || !File.Exists(exe)) return null;
            var kind = PrepKind(exe, prefix); if (kind == "") return null;
            var fi = new FileInfo(exe);
            string cacheKey = string.Join("|", env.Where(kv => kv.Key.EndsWith("CACHE_DIR", StringComparison.OrdinalIgnoreCase) || kv.Key.Equals("LOCALAPPDATA", StringComparison.OrdinalIgnoreCase)).OrderBy(kv => kv.Key).Select(kv => kv.Key + "=" + kv.Value));
            // (and the build's list of pipelines its runs drew: a run that drew new ones, such as a warm-up's route, has the
            // preparation run again before the next run, for just those)
            string NoteNow()
            {
            string listed = ""; if (kind.StartsWith("cmd:")) try { var pc = PrepCacheDir(env); if (pc != null) { var pf = Directory.GetFiles(Path.Combine(pc, "pipelines"), "*", SearchOption.AllDirectories); listed = pf.Length + ":" + pf.Select(f => File.GetLastWriteTimeUtc(f).Ticks).DefaultIfEmpty(0).Max(); } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            string id = exe + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks + "|" + cacheKey + "|" + listed;
            string hash; using (var sha = System.Security.Cryptography.SHA1.Create()) hash = string.Concat(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(id.ToLowerInvariant())).Take(8).Select(b => b.ToString("x2")));
            return Lab.R(Path.Combine("prep", hash + ".txt"));
            }
            var note = NoteNow();
            if (File.Exists(note)) return null;

            string args, what;
            if (kind.StartsWith("cmd:"))
            {
                var c = kind.Substring(4); var help = U.Run(exe, c + " --help", Path.GetDirectoryName(exe), 30000) ?? "";
                args = PrepArgs(c, help, () => PrepCacheDir(env, listed: true), GameFilesForPrep, ShaderThreads.Jobs());
                if (args == null) { Event($"{r.Label}: the build's {c} needs its cache folder, and this build has none yet (it is made by the first run): run without it this time"); return null; }
                what = $"the build's own `{c}`";
            }
            else if (kind.StartsWith("pack:")) { args = Engine.OfExe(exe).Args(kind.Substring(5), null); what = "the build's own shader preparation"; workDir = Lab.GameDir; }   // (it reads the game's list of shaders from the folder it is started in)
            else if (kind.StartsWith("own:") && Hustler.Lacks(exe, warmUp: true, cache: env.TryGetValue(Engine.OfExe(exe).Env + "CACHE_DIR", out var kept) ? kept : null) is string parts) { Event($"{r.Label}: run without its shader warm-up, so it may make shaders while it is timed: {parts}"); return null; }
            else if (kind.StartsWith("own:")) { args = ""; what = "the build's own shader warm-up"; }
            else { args = gameArgs; what = $"the build's own preload ({kind.Substring(8)}PRELOAD=1)"; }

            var e = new Dictionary<string, string>(env, StringComparer.OrdinalIgnoreCase);
            if (kind.StartsWith("preload:")) e[kind.Substring(8) + "PRELOAD"] = "1";
            if (kind.StartsWith("own:")) foreach (var (name, value) in Hustler.WarmUpWith(Engine.OfExe(exe))) e[name] = value;
            else if (!kind.StartsWith("pack:") && ShaderThreads.Give(exe, string.IsNullOrEmpty(prefix) ? "VICTORY_" : prefix, e, withGame: kind.StartsWith("preload:")) is { Length: > 0 } given) Event($"{r.Label}: shader preparation: {given}, as this PC's memory allows");
            int limit = int.TryParse(r.Key("PRELOAD_MINUTES"), out var m) && m > 0 ? m : 180;
            string log = Lab.R(r.Label + "-prep.log"), err = Lab.R(r.Label + "-prep.err");
            var room = env.Where(kv => kv.Key.EndsWith("CACHE_DIR", StringComparison.OrdinalIgnoreCase) || kv.Key.Equals("LOCALAPPDATA", StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Value).Concat(new[] { Lab.Results }).ToList();
            if (DiskRoom.Short(room, DiskRoom.StartGb) is string noRoom) return "not run: no shader preparation: " + noRoom;
            WaitForThePlayer(r, 7); r.Progress("Preparing shaders: " + what, 7);
            Event($"{r.Label}: preparing shaders with {what} before the benchmark (at most {limit} min): {Path.GetFileName(exe)} {(args.Length > 160 ? args.Substring(0, 160) + "..." : args)}");
            BugReport.ToolStarted(BugReport.PrepAt(r.Label), exe, args);
            double t0 = Clock; double Mins() => (Clock - t0) / 60; IChild child = null; int code = -1; bool timedOut = false;
            try
            {
                using var progress = new CompileProgress(U.BuildName(r.Tree ?? Path.GetDirectoryName(exe)), log, err, ShaderFolders(env));
                Hustler.Give(exe, e, test: true); child = Os.Processes.StartTracked(exe, args, workDir, log, err, EnvBlock.With(e), own: true);
                while (!child.HasExited && Mins() < limit)
                {
                    Sleep(2000); r.Progress($"Preparing shaders: {CompileProgress.Line(r.Shaders = progress.Follow(child.Id))}", 7);
                    if (DiskRoom.Short(room, DiskRoom.StopGb) is string full) { Os.Processes.EndTree(child.Id); return "not run: shader preparation stopped: " + full; }
                }
                if (!child.HasExited) { timedOut = true; Os.Processes.EndTree(child.Id); }
                else { code = child.ExitCode; progress.Failed = code != 0; }
            }
            catch (StopRunner) { if (child != null && !child.HasExited) Os.Processes.EndTree(child.Id); throw; }
            catch (Exception ex)
            {
                try { if (child != null && !child.HasExited) Os.Processes.EndTree(child.Id); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                return $"not run: the build's shader preparation could not {(child == null ? "start" : "be followed")} ({ex.Message})";
            }
            finally { child?.Dispose(); }

            string outText = (File.Exists(log) ? U.Read(log) : "") + "\n" + (File.Exists(err) ? U.Read(err) : "");
            string last = outText.Split('\n').Select(l => Regex.Replace(l, @"\x1b\[[0-9;]*m", "").Trim()).Where(l => l != "").LastOrDefault() ?? "";
            string mins = $"{Mins():0.0} min"; BugReport.ToolEnded(BugReport.PrepAt(r.Label), timedOut ? $"stopped after {mins}, still going" : $"ended by itself with exit code {code} after {mins}");
            string missing = Runner.NotAllMade(outText); bool ok = !timedOut && code == 0 && missing == null && (!kind.StartsWith("preload:") || outText.Contains("preload done"));
            if (!ok)
            {
                var why = timedOut ? $"still going after {limit} min" : code != 0 ? Stopped(code, last, () => Runtimes.LacksDirectX(exe, wait: true)) : missing ?? "it ended without saying its preload was done";
                if (kind == "cmd:prewarm" || kind == "cmd:prepare") { Event($"{r.Label}: {what} did not finish ({why}; see {r.Label}-prep.log): the game is started all the same, as its own launcher does, and may make shaders while it is timed"); return null; }
                // (it didn't take how it was called and made nothing: that is no half-made cache. A run that makes shaders while it is timed isn't counted, as ever)
                if (!timedOut && kind.StartsWith("cmd:") && Refused(code, outText)) { Event($"{r.Label}: {what} doesn't take what the Test Lab asks of it ({U.Lines(err).Concat(U.Lines(log)).FirstOrDefault(l => l.StartsWith("error:")) ?? last}; see {r.Label}-prep.log): run without it, so the game may make shaders while it is timed"); BugReport.FromPrep(r.Label, U.BuildName(r.Tree), exe, args, "it refused how the Test Lab called it"); return null; }
                BugReport.FromPrep(r.Label, U.BuildName(r.Tree), exe, args, why);
                return $"not run: the build's shader preparation did not finish ({why}; its last line: {(last.Length > 200 ? last.Substring(0, 200) : last)}; see {r.Label}-prep.log)";
            }
            Directory.CreateDirectory(Path.GetDirectoryName(note));
            // (the preparation writes to that list itself: noted under the list as it is now too, or the next run would prepare once more)
            foreach (var n in new[] { note, NoteNow() }.Distinct()) U.Write(n, $"exe={exe}\r\nkind={kind}\r\nargs={args}\r\ndone_utc={DateTime.UtcNow:o}\r\nminutes={Mins():0.0}\r\nlast={last}\r\nrun={r.Label}\r\n");
            Event($"{r.Label}: shaders prepared in {mins}: {last}");
            return null;
        }
    }
}
