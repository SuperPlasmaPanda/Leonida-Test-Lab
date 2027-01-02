// Tool planning, launcher setup, screenshots, and post-run helpers (see RunnerSteps.cs).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Ltl
{
    public static partial class Runner
    {
        // ---------------- the tools of a run ----------------
        internal class ToolPlan { public bool Smi, Rgp; public string Wpr = ""; public Dictionary<string, string> Why = new Dictionary<string, string>(); }
        // A Radeon GPU Profiler capture of one frame: room kept for it (instruction tracing off; AMD's default trace buffers).
        const long RgpMb = 1024;
        // Each usable tool on or off for this run, and why: the queue file's own key wins; without one, Settings (ToolOn.<id>),
        // unless the file has TOOLS=0 (then the defaults: nvidia-smi on, every capture off).
        // (PIX captures were taken out on 21 Dec 2026. A PIX= line in an old queue file is refused by QueueCheck.)
        // (NVIDIA Nsight Systems was tried for 1.2 and left out: on the test PC its report never finished saving.)
        // What a queue file's lines choose, read as a run reads them (for the checks).
        internal static ToolPlan PlanOf(IEnumerable<string> lines) { var l = lines.ToList(); return PlanTools(new Run { Label = l[0], Lines = l }, report: false); }
        static ToolPlan PlanTools(Run r, bool report = true)
        {
            var p = new ToolPlan(); bool settings = !r.Has("TOOLS=0");
            string from(string id) => settings ? $"Settings (ToolOn.{id}={(RunTools.On(id) ? 1 : 0)})" : "the default (TOOLS=0: Settings not used)";
            bool global(string id) => settings ? RunTools.On(id) : RunTools.Default(id);
            Func<string, string> val = k => r.Key(k)?.Trim();

            // WPR
            if (val("WPR") != null) { p.Wpr = val("WPR") == "0" ? "" : val("WPR"); p.Why["wpr"] = (p.Wpr != "" ? "on" : "off") + " (queue file)"; }
            else { p.Wpr = global("wpr") ? RunTools.WprProfiles : ""; p.Why["wpr"] = (p.Wpr != "" ? "on" : "off") + " (" + from("wpr") + ")"; }
            // nvidia-smi, RGP
            Action<string, string, Action<bool>> one = (key, id, set) =>
            {
                bool on; string why;
                if (val(key) != null) { on = val(key) != "0" && val(key) != ""; why = "queue file"; } else { on = global(id); why = from(id); }
                set(on); p.Why[id] = (on ? "on" : "off") + " (" + why + ")";
            };
            one("NVSMI", "nvidia-smi", v => p.Smi = v); one("RGP", "rgp", v => p.Rgp = v);
            if (r.Has("DEEP=1") && !p.Smi) { p.Smi = true; p.Why["nvidia-smi"] = "on (DEEP=1: every field, 10 times a second)"; }
            // A capture that is not on this PC is left out here, before the game's exe is chosen: such a run is then what it
            // would be without it.
            if (p.Rgp && Rgp.Cli() == null) { p.Rgp = false; p.Why["rgp"] = "off (Radeon GPU Profiler is not on this PC)"; if (report) Event($"{r.Label}: an AMD Radeon GPU Profiler capture was asked for, but AMD's tools are not on this PC (Settings > All tools > Get it): run without it"); }
            if (p.Rgp && !Rgp.CardIsAmd()) { p.Rgp = false; p.Why["rgp"] = "off (the game's card is not AMD's)"; if (report) Event($"{r.Label}: an AMD Radeon GPU Profiler capture was asked for, but the card games draw on here is not AMD's: run without it"); }
            return p;
        }
        // Results\Internal\<run>-tools.txt: the run's set of capture tools (its leaderboard), each tool on or off and why.
        static void WriteTools(Run r, ToolPlan p, bool deep, bool wpr, bool rgp)
        {
            var set = RunTools.SetName(new[] { deep ? "Deep" : null, wpr ? RunTools.Recorder : null, rgp ? "RGP" : null });
            Func<string, bool, string> line = (id, on) => { var w = p.Why.TryGetValue(id, out var x) ? x : ""; var why = Regex.Match(w, @"\((.*)\)$").Groups[1].Value; if (w.StartsWith("on") && !on) why += "; asked for, but it did not run: see the events"; return $"{id}={(on ? "on" : "off")}" + (why != "" ? $" ({why})" : ""); };
            var lines = new List<string> { "set=" + set, "os=" + Os.Name, (Os.Name == "Linux" ? "frametimer" : "presentmon") + "=on (always)", line("nvidia-smi", p.Smi) };
            lines.Add(line("wpr", wpr)); if (Os.Name == "Windows") lines.Add(line("rgp", rgp));
            if (wpr) lines.Add("wpr_profiles=" + p.Wpr);
            try { var ov = Lab.R(r.Label + "-overlay.txt"); if (File.Exists(ov)) lines.Add(File.ReadAllText(ov).Trim()); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            try { var ct = Lab.R(r.Label + "-cardtimes.txt"); if (File.Exists(ct)) lines.Add(File.ReadAllText(ct).Trim()); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }   // (CARDTIMES=1 asked of a build without the timer)
            try { var tm = Lab.R(r.Label + "-timer.txt"); if (File.Exists(tm)) lines.Add(File.ReadAllText(tm).Trim()); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }   // (the Lab's card timer in the game: on unless TIMER=0)   // (the overlay over the run: MainUi.BenchOverlayOn)
            try { U.Write(Lab.R(r.Label + "-tools.txt"), string.Join("\r\n", lines) + "\r\n"); } catch (Exception ex) { Err($"{r.Label}: could not save tools.txt: {ex.Message}"); }
        }

        // (an underscore of the folder's own is doubled: "North Bay" and "North_Bay" are two builds)
        // ("fork 2" and "fork\2" are written alike: the one that is there already keeps the file, the other gets one with a mark of its own path)
        internal static string LaunchFile(string tree) => LaunchFileIn(Lab.R("launchers"), tree);
        static string LaunchFileIn(string folder, string tree)
        {
            var f = Path.Combine(folder, Regex.Replace(tree.Replace("_", "__"), @"[:\\/ ]+", "_") + ".txt"); var c = U.Lines(f);
            bool another = c.Length >= 4 && Path.GetDirectoryName(Paths.Local(c[1])) is { Length: > 0 } its && !Paths.In(its, tree) && !Paths.In(tree, its);
            return !another ? f : f.Substring(0, f.Length - 4) + "~" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Paths.Bare(tree).ToLowerInvariant()))).Substring(0, 8) + ".txt";
        }
        // A build's record; one from before "_" was written as "__" too.
        internal static string LaunchFileOf(string tree) { var f = LaunchFile(tree); return File.Exists(f) ? f : Path.Combine(Lab.R("launchers"), Regex.Replace(tree, @"[:\\/ ]+", "_") + ".txt"); }
        // Files in `from` that `to` does not have yet, copied (nothing overwritten). Returns how many.
        internal static int SeedCache(string from, string to)
        {
            if (!Directory.Exists(from)) return 0; int n = 0;
            foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var d = Path.Combine(to, f.Substring(Paths.Bare(from).Length + 1));
                if (File.Exists(d)) continue;
                try { Directory.CreateDirectory(Path.GetDirectoryName(d)); File.Copy(f, d); n++; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            }
            return n;
        }
        static void SaveLaunch(string tree, Launch l, string console = "series-x")
        {
            var to = LaunchFile(tree, console); Directory.CreateDirectory(Path.GetDirectoryName(to));
            U.Write(to, string.Join("\r\n", new[] { l.From, l.Exe, l.Args, l.Dir }.Concat(l.Lines)) + "\r\n");
            // (what was found for the build: the program picked, its kind, the launcher read, how many settings it sets)
            U.Log(Lab.R("builds-found.txt"), $"{DateTime.Now:s} {Path.GetFileName(tree)}: program {l.Exe}, {(Engine.OfExe(l.Exe) ?? Engine.Victory).Shown}, launcher {(string.IsNullOrEmpty(l.From) ? "none" : l.From)}, {l.Lines.Count()} settings");
        }
        // The file that starts the game, among what the README names, the top folder and scripts\. Files that fetch, build
        // or warm things (Get-NVIDIA-DLSS.cmd, setup, install, build, warm, update...) are never it. A "play" file wins over
        // "launch / start / run", a plain one over a frame-generation or debug variant, then the README's order.
        // The settings names a launcher may set: VICTORY_ and every known fork's or pack's own (LARP_, VCRR_, XCL_...).
        static string Pfx => "(?:" + string.Join("|", Engine.Prefixes.Concat(new[] { "VICTORY_", "XCL_", "KYTY_", "ANYPS5_" }).Distinct().Select(Regex.Escape)) + ")";
        // A start file named for playing: "play" as a word of its own (Play.cmd, play-x.ps1, "Play Series S.cmd"), not inside
        // another word (display.ps1, a screen helper, was taken for LMB 0.6.3's launcher and its runs got no settings).
        internal static bool IsPlayName(string name) => Regex.IsMatch(name ?? "", "(?i)(^|[^a-z])play");
        // The start files a build ships for this system: .cmd, .bat and .ps1 on Windows, .sh on Linux.
        static string Scripts => Os.Name == "Linux" ? "sh\\b" : "cmd|bat|ps1";   // (not .sha256)
        internal static string PickLauncher(string tree, string console)
        {
            if (!Directory.Exists(tree)) return null;
            // (a release unpacked into a folder of its own, Builds\x\X-1.0\...: nothing at the top but that one folder, the launcher is in it)
            try { if (Directory.GetFiles(tree).Length == 0) { var subs = Directory.GetDirectories(tree); if (subs.Length == 1) return PickLauncher(subs[0], console); } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            var c = new List<string>();
            var readme = Directory.GetFiles(tree, "README*").FirstOrDefault();
            if (readme != null)
                foreach (Match m in Regex.Matches(U.Read(readme), @"(?i)[\w./\\-]*?([\w-]+\.(?:" + Scripts + "))"))
                {
                    var rel = Paths.Local(m.Value.TrimStart('.', '\\', '/'));
                    foreach (var p in new[] { Path.Combine(tree, rel), Path.Combine(tree, m.Groups[1].Value), Path.Combine(tree, "scripts", m.Groups[1].Value) }) if (File.Exists(p)) c.Add(p);
                }
            c.AddRange(Directory.GetFiles(tree).Where(f => Regex.IsMatch(f, "(?i)\\.(" + Scripts + ")$")).OrderBy(f => f));
            var sc = Path.Combine(tree, "scripts"); if (Directory.Exists(sc)) c.AddRange(Directory.GetFiles(sc).Where(f => Regex.IsMatch(f, "(?i)\\.(" + Scripts + ")$")).OrderBy(f => Path.GetFileName(f).Length));
            c = c.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase)
                 .Where(p => !Regex.IsMatch(Path.GetFileNameWithoutExtension(p), @"(?i)^get[-_]|build|install|setup|bench|test|download|update|warm|precompile|shader|clean|uninstall|monitor|hud|status|package|release")).ToList();
            Func<string, int> rank = p =>
            {
                var n = Path.GetFileNameWithoutExtension(p).ToLowerInvariant();
                int r = IsPlayName(n) ? 0 : Regex.IsMatch(n, "(^|[^a-z])(launch|start|run)") ? 10 : 100;
                if (Special(p)) r += 5; if (OtherConsole(p, console)) r += 1;
                var txt = U.Read(p);   // a file that only opens another program (a launcher window) sets nothing itself: the one that sets the game's settings or starts it wins
                if (txt.IndexOf("--execute", StringComparison.OrdinalIgnoreCase) < 0 && Regex.Matches(txt, "(?i)" + Pfx + "[A-Z0-9_]+\\s*=").Count < 2) r += 4;
                if (!string.Equals(Paths.Bare(Path.GetDirectoryName(p)), Paths.Bare(Path.GetFullPath(tree)), StringComparison.OrdinalIgnoreCase)) r += 2;   // the file in the top folder is the one people click
                return r;
            };
            // A .cmd that only hands over to a script of the build (powershell -File scripts\play-x.ps1) stands for that
            // script: the script is what sets the game's settings. Among equals, the file with more settings wins (a
            // fork's own start file sets more than the one it inherited).
            Func<string, string> behind = p =>
            {
                if (!Regex.IsMatch(p, @"(?i)\.(cmd|bat)$")) return p; var t = U.Read(p); if (Regex.Matches(t, "(?i)" + Pfx + "[A-Z0-9_]+\\s*=").Count >= 2) return p;
                var m = Regex.Match(t, @"(?i)-File\s+""?(?:%~dp0)?([\w\\./-]+\.ps1)"); if (!m.Success) return p; var q = Path.Combine(Path.GetDirectoryName(p), Paths.Local(m.Groups[1].Value)); return File.Exists(q) ? q : p;
            };
            Func<string, int> settings = p => Regex.Matches(U.Read(p), "(?i)" + Pfx + "[A-Z0-9_]+\\s*=").Count;
            var ranked = c.Select((p, k) => new { p, k, r = rank(p) }).Where(x => x.r < 100).Select(x => { var q = behind(x.p); return new { p = q, x.k, r = q == x.p ? x.r : x.r - (x.r % 10 >= 4 ? 4 : 0) }; }).ToList();
            return ranked.OrderBy(x => x.r).ThenByDescending(x => settings(x.p)).ThenBy(x => x.k).Select(x => x.p).FirstOrDefault();
        }
        // The game settings one line of a shell script sets: export NAME=value, NAME="value" in front of the game, and a value that
        // may be given from outside (${NAME:-value}, : "${NAME:=value}"): what a plain start gives.
        internal static IEnumerable<(string, string)> ShellSettings(string line, string prefixes = null)
        {
            prefixes ??= Pfx;
            foreach (Match m in Regex.Matches(line, @"(?:^|[\s;:""])(?:\$\{(" + prefixes + @"[A-Z0-9_]+):?=([^}]*)\}|(" + prefixes + @"[A-Z0-9_]+)=(?:""([^""]*)""|'([^']*)'|(\$\{[^}]*\}|[^\s;""'|&]*)))"))
            {
                var g = m.Groups; var value = g[2].Success ? g[2].Value : g[4].Success ? g[4].Value : g[5].Success ? g[5].Value : g[6].Value;
                yield return (g[1].Success ? g[1].Value : g[3].Value, Regex.Replace(value, @"\$\{\w+:?-([^}]*)\}", "$1").Trim('"', '\''));
            }
        }
        // The .cmd (or .bat) a player clicks that hands a PowerShell launcher over to (powershell -File "%~dp0bin\launch.ps1"):
        // in the script's folder, the one above it and the build's top folder. The one for the test's console first (series-x.cmd,
        // not series-s.cmd), then a "play" file, then the plainest (shortest) name. Null when there is none.
        internal static string CmdFor(string ps1, string tree, string console)
        {
            var dirs = new[] { Path.GetDirectoryName(ps1), Path.GetDirectoryName(Path.GetDirectoryName(ps1)), tree }.Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase);
            var name = Regex.Escape(Path.GetFileName(ps1));
            return dirs.SelectMany(d => Directory.GetFiles(d).Where(x => Regex.IsMatch(x, @"(?i)\.(cmd|bat)$")))
                .Where(x => Regex.IsMatch(U.Read(x), @"(?i)-File\s+""?[^""\r\n]*\b" + name))
                .Where(x => File.Exists(ResolvedScript(x)) && string.Equals(Path.GetFullPath(ResolvedScript(x)), Path.GetFullPath(ps1), StringComparison.OrdinalIgnoreCase))
                .Where(x => !Special(x) && PlainStart(U.Read(x))).OrderBy(x => OtherConsole(x, console) ? 1 : 0).ThenBy(x => IsPlayName(Path.GetFileNameWithoutExtension(x)) ? 0 : 1).ThenBy(x => Path.GetFileName(x).Length).FirstOrDefault();
        }
        // A start file for finding a fault or for one special case, by its name.
        internal static bool Special(string file) => Regex.IsMatch(Path.GetFileNameWithoutExtension(file), "(?i)framegen|frame-gen|fg|debug|diag|trace|profile|safe");
        // Does a start file only start the game: it hands its script no switch but the console? One with another does something
        // else as well, or instead (-Safe: every option of the build off; -ChooseCache: asks where the shader cache goes).
        internal static bool PlainStart(string text) => Regex.Match(text, @"(?im)^(?!\s*(?:rem\b|::)).*?-File\s+(?:""[^""\r\n]+""|\S+)(.*)$") is { Success: true } m
            && Regex.Matches(m.Groups[1].Value, @"(?<!\S)-([A-Za-z]\w*)").All(x => Regex.IsMatch(x.Groups[1].Value, "(?i)^(series[-_]?[sx]|console)$"));
        // Is this start file for the other console than the test's: by its name ("Play Series S.cmd"), or what it hands on (-SeriesS)?
        internal static bool OtherConsole(string file, string console)
        {
            char want = (console ?? "").EndsWith("-s", StringComparison.OrdinalIgnoreCase) ? 's' : 'x';
            var m = Regex.Match(Path.GetFileNameWithoutExtension(file), @"(?i)series[-_ ]?([sx])(?![a-z])");
            // (and what the start file it calls hands on: call "%~dp0run-b580.bat")
            var called = Regex.Match(U.Read(file), @"(?im)^\s*call\s+""?%~dp0([^""%\r\n]+\.(?:cmd|bat))"); var says = U.Lines(file).AsEnumerable();
            if (called.Success && Path.Combine(Path.GetDirectoryName(file), Paths.Local(called.Groups[1].Value)) is string to && File.Exists(to)) says = says.Concat(U.Lines(to));
            if (!m.Success && Regex.IsMatch(file, @"(?i)\.(cmd|bat)$")) m = Regex.Match(string.Join("\n", says.Where(l => !Regex.IsMatch(l, @"(?i)^\s*(rem\b|::|@?echo\b)"))), @"(?i)(?:-|--console[ =]""?)series[-_]?([sx])\b");
            return m.Success && char.ToLowerInvariant(m.Groups[1].Value[0]) != want;
        }
        // Is this launcher script a window of its own, with buttons (WPF or Windows Forms)? It starts the game only when a person
        // presses its button, so it cannot tell the Test Lab anything by being run. A folder picker or a message box alone is not one.
        internal static bool DrawsWindow(string script) => Regex.IsMatch(script ?? "", @"(?im)^(?!\s*#).*(Markup\.XamlReader\]|New-Object\s+(-TypeName\s+)?['""]?(System\.)?Windows\.(Window|Forms\.Form)\b(?!\.)|\[(System\.)?Windows\.(Window|Forms\.Form)\]::new|\.Application\]::Run\s*\()");
        // Launchers found, in this session, to wait for a person's click (known by their window): not opened again for each test.
        static readonly HashSet<string> clickLaunchers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // A window that stays open this long with no game started is waiting for a click.
        internal const double ClickWaitSeconds = 5;
        // Told every half second whether a window is open: true once one has been open for ClickWaitSeconds in a row.
        internal static bool WaitsForClick(bool window, DateTime now, ref DateTime? since)
        {
            if (!window) { since = null; return false; }
            since = since ?? now; return (now - since.Value).TotalSeconds >= ClickWaitSeconds;
        }
        static bool OwnWindowOpen() => Os.OwnGames.Pids().Any(id => Os.Windows.Largest((uint)id) != IntPtr.Zero);
        static string ResolvedScript(string cmd)
        {
            var m = Regex.Match(U.Read(cmd), @"(?i)-File\s+""?(?:%~dp0)?([^""\r\n]+?\.ps1)"); if (!m.Success) return "";
            try { return Path.Combine(Path.GetDirectoryName(cmd), Paths.Local(m.Groups[1].Value)); } catch { return ""; }
        }
        // The console a test runs as: its own --console, else Series X, as the Lab's tests are.
        static string ConsoleOf(Run r) => ConsoleArg((r.Key("ARGS") ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) is string c && c != "" ? c : "series-x";
        // The build's own folder: its folder in Builds, else the one that was added when the game's program lies in it, else the program's.
        static string TopOf(Run r)
        {
            var added = (r.Key("REPO") ?? "").Trim().Trim('"');
            return SettingsInfo.TopDir(r.Tree) ?? (added != "" && Directory.Exists(added) && Paths.In(r.Tree, added) && !SettingsStudy.IsEveryones(added) ? added : r.Tree);
        }
        // (one kept file for each console: a build can have a start file for each, with other settings)
        static string LaunchFile(string tree, string console) => LaunchFileIn(console == "series-x" ? Lab.R("launchers") : Path.Combine(Lab.R("launchers"), console), tree);

        // How the build's own launcher starts the game: settings, program, extra arguments and folder. Kept in
        // Results\Internal\launchers until a script or settings file of the build changes. In this order:
        //   1. a launcher that tells its settings when asked is asked (its pack's `settings`; --playtest-plan);
        //   2. a start file (.cmd, .bat, .sh) is run in a copy of the build with a stand-in for the game (LauncherCopy.cs);
        //   3. one that can't be run so is read as text (LauncherText.cs).
        // Null: the build has no launcher the Test Lab can read; `why` says so when it has one all the same.
        static Launch LauncherSetup(Run r, bool fresh, string cacheDir, out string why)
        {
            why = null; string console = ConsoleOf(r), top = TopOf(r);
            // A build whose launcher says itself which settings it would start the game with (its pack's `settings`): asked, not started.
            var kind = Engine.OfTree(r.Tree);
            if (kind.Settings != "")
                try
                {
                    r.Progress("Asking its launcher for the settings it starts the game with", 6);
                    var lines = kind.AskSettings(r.Tree, (file, args) => U.Run(file, args, Path.GetDirectoryName(file), 60000));
                    if (lines.Length == 0) throw new Exception("it named none");
                    var asked = new Launch { From = kind.Shown + "'s launcher (the settings it names)", Exe = Engine.FindExe(r.Tree, kind) ?? "", Dir = r.Tree, Lines = lines }; SaveLaunch(r.Tree, asked, console); return asked;
                }
                catch (Exception e) when (!(e is StopRunner)) { Event($"{r.Label}: its launcher did not tell its settings: {e.Message}"); }
            var windows = LauncherAsk.LaunchersIn(top);
            foreach (var w in windows.Where(LauncherAsk.TellsPlan))
                try
                {
                    r.Progress($"Asking its launcher ({Path.GetFileName(w)}) how it starts the game", 6);
                    var c = LauncherAsk.Plan(w, top); var asked = Started(c, Path.GetFileName(w) + " (the settings it names)");
                    if (NoGame(asked.Exe)) throw new Exception($"it starts {Path.GetFileName(asked.Exe)}, which is not the game's program");
                    SaveLaunch(r.Tree, asked, console); return asked;
                }
                catch (Exception e) when (!(e is StopRunner)) { why = $"its launcher ({Path.GetFileName(w)}) did not tell its settings: {e.Message}"; }

            string cache = LaunchFile(r.Tree, console), stampFile = cache + ".stamp", stamp = LauncherCopy.Stamp(top);
            if (!fresh && stamp != "" && File.Exists(cache) && U.First(stampFile) == stamp) { var c = U.Lines(cache); if (c.Length >= 4) return new Launch { From = c[0], Exe = c[1], Args = c[2], Dir = c[3], Lines = c.Skip(4).ToArray() }; }
            Launch keep(Launch l) { SaveLaunch(r.Tree, l, console); U.Write(stampFile, stamp); return l; }

            // A fork whose launcher is built into victory.exe (`victory play`, VIctory-NVIDIA and its launchers): that is what
            // its players start, so it is started the same way once, and the settings it puts into its own environment are read.
            if (PlayExe(r.Tree) != null) { var p = CapturePlay(r, cacheDir); if (p != null) return keep(p); }
            var f = PickLauncher(r.Tree, console);
            // (none beside the exe: the folders above it, up to the build's own; a release keeps play-x.cmd at its top, larp.exe in bin\)
            for (var up = Path.GetDirectoryName(Paths.Bare(r.Tree)); f == null && up != null && Paths.In(up, top); up = Path.GetDirectoryName(up)) f = PickLauncher(up, console);
            if (f == null)
            {
                if (why == null && windows.Count > 0) why = $"its launcher ({Path.GetFileName(windows[0])}) is a program with a window, which can't tell the Test Lab its settings";
                return null;
            }
            var res = InCopy(r, f, top, console, cacheDir, out bool passing);
            if (r.Skipped) throw new SkipTest();   // (its game was closed for that, so the launcher seemed not to start one)
            if (res == null)
            {
                var t = LauncherText.Read(f, Pfx); res = new Launch { From = Path.GetFileName(f) + " (its text)", Lines = t.Lines };
                if (t.Unsure.Length > 0) Event($"{r.Label}: {Path.GetFileName(f)} sets {t.Unsure.Length} more setting{(t.Unsure.Length == 1 ? "" : "s")} only in some cases, which its text does not tell: left out ({string.Join(", ", t.Unsure.Take(12))}{(t.Unsure.Length > 12 ? "..." : "")})");
            }
            why = null; if (!passing) return keep(res);
            SaveLaunch(r.Tree, res, console); File.Delete(stampFile); return res;   // (no stamp: run again for the next test)
        }
        // A launcher may start a helper that gets the game ready and starts it in its turn (Vodka Continued's vodka-native.exe): what that one is
        // told is not for the game, and started as a game it prints its help and ends.
        internal static bool NoGame(string exe) => File.Exists(exe) && !Engine.IsGameExe(exe);
        // A start of the game's program by a launcher, as the Test Lab keeps it. The game's folder, the save and the shader
        // cache are the Test Lab's own, as in every run: a launcher's choice of them is left out.
        internal static Launch Started(LauncherCopy.Call c, string from)
        {
            var a = c.Args.ToList(); if (a.Count > 0 && a[0] == "run") a.RemoveAt(0);
            a.RemoveAll(x => x == "--execute" || Path.GetFileName(x.Trim('"').Replace('\\', '/')).ToLowerInvariant() is "game_scarlett_master.exe" or "game.exe");
            // (arguments are kept as words with spaces between: a file with a space in its path would fall apart, and none of them is a setting)
            for (int i = a.Count - 1; i >= 0; i--) if (a[i].Contains(' ')) { a.RemoveAt(i); if (i > 0 && a[i - 1].StartsWith("--")) a.RemoveAt(--i); }
            return new Launch { From = from, Exe = c.Exe, Args = string.Join(" ", a), Dir = c.Dir,
                Lines = c.Env.Where(x => Regex.IsMatch(x, "^" + Pfx + "[A-Za-z0-9_]+=") && !Regex.IsMatch(x, "^" + Pfx + "(GAME_DIR|DATA_DIR|CACHE_DIR)=")).ToArray() };
        }
        static readonly HashSet<string> slowLaunchers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Runs a build's start file in a copy of the build, and answers how it starts the game; null: it can't, or did not.
        // passing: only this time, as far as is known (a full disk, a file in use), so it is worth another try.
        static Launch InCopy(Run r, string f, string top, string console, string cacheDir, out bool passing)
        {
            passing = false;
            var name = Path.GetFileName(f); int lid = 0; Launch res = null;
            // (a launcher that waits for a click is not opened: it stood there before every test of a set until somebody
            //  pressed its button: issue #36. Its text is read instead)
            if (clickLaunchers.Contains(f) || DrawsWindow(U.Read(f)) || (Regex.IsMatch(f, @"(?i)\.(cmd|bat)$") && DrawsWindow(U.Read(ResolvedScript(f)))))
            { Event($"{r.Label}: its launcher ({name}) is a window that waits for a click: its settings are read from its file, and it is not opened"); return null; }
            // (A PowerShell script is not started by the Test Lab itself. When the build ships a .cmd that players click and
            // that hands over to it (Play.cmd -> bin\launch.ps1), that .cmd is run, as a player would: the script then works
            // out every setting from its own files (play-set.txt, options.ini, env.ini...). A script with no such .cmd is read.)
            var run = f.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase) ? CmdFor(f, r.Tree, console) ?? CmdFor(f, top, console) : f; if (run == null || !Paths.In(run, top)) return null;
            if (LauncherCopy.Missing() is string missing) { Event($"{r.Label}: {name} is read, not run: {missing}"); passing = true; return null; }
            if (slowLaunchers.Contains(f)) { passing = true; return null; }   // (three minutes for nothing are enough until the Test Lab is started again)
            LauncherCopy copy = null;
            try
            {
                WaitForThePlayer(r, 6); U.KillGame();   // (some launchers stop when they see a game running)
                r.Progress($"Reading how its launcher ({Path.GetFileName(run)}) starts the game", 6);
                copy = new LauncherCopy(top); copy.NameGame(Lab.GameDir);
                var eng = Engine.OfTree(r.Tree); bool fork = eng == Engine.Victory || eng.VictoryKin;
                var env = new Dictionary<string, string> { ["LOCALAPPDATA"] = copy.Home };
                foreach (var p in Engine.Prefixes) env[p + "GAME_DIR"] = Lab.GameDir;
                var at = copy.InCopy(run); lid = Os.Processes.StartScript(at, Path.GetDirectoryName(at), Lab.R("launcher-run.log"), Lab.R("launcher-run.err"), EnvBlock.With(env));
                LauncherCopy.Call game = null; var t0 = Clock; double quiet = 0; DateTime? windowSince = null; int other = 0;
                while (Clock - t0 < 180 && game == null)
                {
                    Sleep(200);
                    // (read before the calls: one made just before the launcher ended is still seen)
                    bool over = !Os.Processes.Alive(lid) && Os.OwnGames.Pids().Count == 0;
                    foreach (var c in copy.NewCalls()) if (game == null && LauncherCopy.StartsGame(c.Args, fork)) game = c; else other++;
                    quiet = over ? quiet + 0.2 : 0; if (game == null && quiet > 1) break;
                    // (a window its text did not give away, such as a program of its own)
                    if (game == null && WaitsForClick(OwnWindowOpen(), DateTime.MinValue.AddSeconds(Clock), ref windowSince))
                    { clickLaunchers.Add(f); Event($"{r.Label}: its launcher ({name}) opened a window and waits for a click: it is closed, and its settings are read from its file"); break; }
                }
                if (game != null) { game.Env = game.Env.Select(e => LauncherCopy.Swap(e, copy.Home, cacheDir)).ToArray(); res = Started(game, Path.GetFileName(run) + " (as it ran)"); }
                else if (windowSince == null)
                {
                    var said = (U.Read(Lab.R("launcher-run.err")) + "\n" + U.Read(Lab.R("launcher-run.log"))).Split('\n').Select(l => copy.Real(l.Trim())).FirstOrDefault(l => l != "") ?? "";
                    if (Clock - t0 >= 180) { passing = true; slowLaunchers.Add(f); }
                    Event($"{r.Label}: {Path.GetFileName(run)} did not come to starting the game{(other > 0 ? $" (it called the program {other} time{(other == 1 ? "" : "s")} for other work)" : "")}, so its text is read{(said == "" ? "" : ". It said: " + (said.Length > 200 ? said.Substring(0, 200) : said))}");
                }
            }
            catch (StopRunner) { throw; }
            catch (Exception e) when (!(e is SkipTest)) { passing = true; Event($"{r.Label}: its launcher could not be run in a copy, so its text is read: {e.Message}"); }
            finally
            {
                if (lid != 0 && Os.Processes.Alive(lid)) Os.Processes.EndTree(lid);
                U.KillGame(); copy?.Dispose();
            }
            return res;
        }

        // `victory preload <game folder>` with no window, up to PRELOAD_MINUTES (default 120); its output in
        // Results\Internal\<run>-preload.log/.err. A build without the command ends at once and says so there.
        static void Preload(Run r, string exe, string cacheDir, bool userHome)
        {
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) { Event($"{r.Label}: no preload: no victory.exe to run it with"); return; }
            r.Progress("Preloading shaders and pipelines (victory preload)", 7);
            WaitForThePlayer(r, 7); U.KillGame();
            var e0 = new Dictionary<string, string> { ["VICTORY_GAME_DIR"] = Lab.GameDir };
            if (!userHome) e0["LOCALAPPDATA"] = cacheDir; OwnSave(e0);
            // PRELOAD_SETTINGS=1: the run's own VICTORY_* lines go to the preload too (a switch that changes what the
            // preload writes, such as VICTORY_PRECOMPILED's index, then takes effect in the same run). Off: as before.
            if (r.Has("PRELOAD_SETTINGS=1"))
                foreach (var l in r.Lines)
                {
                    var t = l.Trim();
                    var mm = Regex.Match(t, "^(VICTORY_[A-Za-z0-9_]+)=(.*)$");
                    if (mm.Success && !Regex.IsMatch(mm.Groups[1].Value, "^VICTORY_(GAME_DIR|HOME|CACHE_DIR|DATA_DIR|LOG_FILE)$", RegexOptions.IgnoreCase))
                        e0[mm.Groups[1].Value] = mm.Groups[2].Value;
                }
            var room = new[] { userHome ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) : cacheDir, Lab.Results };
            if (DiskRoom.Short(room, DiskRoom.StartGb) is string noRoom) { Event($"{r.Label}: no preload: {noRoom}"); return; }
            int limit = int.TryParse(r.Key("PRELOAD_MINUTES"), out var m) && m > 0 ? m : 120;
            var t0 = Clock; int lid = 0;
            try
            {
                Event($"{r.Label}: preloading shaders and pipelines with {exe} (at most {limit} min)");
                lid = Os.Processes.Start(exe, "preload " + U.Quote(Lab.GameDir), Path.GetDirectoryName(exe), Lab.R(r.Label + "-preload.log"), Lab.R(r.Label + "-preload.err"), EnvBlock.With(e0), own: true);
                string full = null;
                while (Os.Processes.Alive(lid) && (Clock - t0) / 60 < limit && (full = DiskRoom.Short(room, DiskRoom.StopGb)) == null) Sleep(2000);
                if (full != null && Os.Processes.Alive(lid)) { Os.Processes.EndTree(lid); Event($"{r.Label}: preload stopped: {full}"); return; }
                if (Os.Processes.Alive(lid)) { Os.Processes.EndTree(lid); Event($"{r.Label}: preload stopped at {limit} min (it goes on where it was next time)"); }
                else Event($"{r.Label}: preload done in {(Clock - t0) / 60:0.0} min");
            }
            catch (StopRunner) { if (lid != 0 && Os.Processes.Alive(lid)) Os.Processes.EndTree(lid); throw; }
            catch (Exception e) { Event($"{r.Label}: preload failed: {e.Message}"); }
        }

        // `victory play` (apps\victory\src\play.rs with its own SETTINGS): the program is its own launcher.
        static bool PlayLauncher(string tree)
        {
            try { var p = Path.Combine(tree, "apps", "victory", "src", "play.rs"); if (!File.Exists(p)) return false; var t = U.Read(p); return t.Contains("fn prepare(") && t.Contains("const SETTINGS"); }
            catch { return false; }
        }
        // Starts `victory.exe play <game> --dlss off` (the Test Lab's picture: no DLSS) as its players would, waits until it
        // has put its settings into its own environment (the log file it names is the last one set), reads them and ends it.
        // Its own bookkeeping (menu file, log file, restart, warm-up mark) is left out: the Test Lab runs the game itself.
        // The victory.exe that is its own launcher: one built from source with `victory play`, or the one shipped beside
        // VIctoryLauncher.exe (a launcher release: VIctoryLauncher runs that victory.exe as `victory play`).
        static string PlayExe(string tree)
        {
            if (PlayLauncher(tree)) { var b = Engine.Victory.Built(tree); return File.Exists(b) ? b : null; }
            var v = Path.Combine(tree, "victory.exe");
            return File.Exists(v) && File.Exists(Path.Combine(tree, "VIctoryLauncher.exe")) ? v : null;
        }
        // HOME=user: the player's own %LOCALAPPDATA%\victory (its warmed shaders, its F1 settings); HOME=lab: the Test Lab's
        // own cache for the build. A launcher release (VIctoryLauncher.exe in the folder) uses the player's by default.
        static bool UserHome(Run r) => r.Has("HOME=user") || (!r.Has("HOME=lab") && File.Exists(Path.Combine(r.Tree, "VIctoryLauncher.exe")));
        // A game started only to read its launcher or to preload gets a throwaway copy of the benchmark save as its save
        // folder, under every settings prefix: never the player's own saves (HOME=user leaves LOCALAPPDATA as the player's).
        static Dictionary<string, string> OwnSave(Dictionary<string, string> e)
        {
            var d = Path.Combine(Lab.Scratch, "Save copy", "start-" + DateTime.Now.ToString("HHmmssfff"));
            try { if (Directory.Exists(Lab.BenchSave)) U.CopyDir(Lab.BenchSave, d); else Directory.CreateDirectory(d); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            foreach (var p in Engine.Prefixes.Concat(new[] { "VICTORY_" }).Distinct()) e[p + "DATA_DIR"] = d;
            return e;
        }
        static Launch CapturePlay(Run r, string cacheDir)
        {
            var exe = PlayExe(r.Tree); if (exe == null) return null;
            bool userHome = UserHome(r);
            int lid = 0; Launch res = null;
            try
            {
                r.Progress("Reading how `victory play` starts the game", 6);
                WaitForThePlayer(r, 6); U.KillGame();
                var e0 = new Dictionary<string, string> { ["VICTORY_GAME_DIR"] = Lab.GameDir };
                if (!userHome) e0["LOCALAPPDATA"] = cacheDir; OwnSave(e0);
                var env = EnvBlock.With(e0);
                // (In the player's own home its F1 settings decide, DLSS included, as its launcher starts it.)
                var args = $"play \"{Path.Combine(Lab.GameDir ?? "", "game_scarlett_master.exe")}\"" + (userHome ? "" : " --dlss off");
                lid = Os.Processes.Start(exe, args, Path.GetDirectoryName(exe), Lab.R("launcher-run.log"), Lab.R("launcher-run.err"), env, own: true);
                var t0 = Clock; string[] envs = null;
                while (Clock - t0 < 60 && Os.Processes.Alive(lid))
                {
                    Sleep(500);
                    var e = Os.Processes.EnvironmentOf(lid); if (e != null && e.Any(x => x.StartsWith("VICTORY_LOG_FILE=", StringComparison.OrdinalIgnoreCase))) { envs = e; break; }
                }
                if (envs != null)
                    res = new Launch { From = userHome ? "victory play (as it ran, with the player's own shaders and settings)" : "victory play (as it ran)", Exe = PlayLauncher(r.Tree) ? "" : exe,
                        // (the console its settings picked, Series X or S, as `victory play` passes it on)
                        Args = envs.Where(x => x.StartsWith("VICTORY_MENU_CONSOLE=", StringComparison.OrdinalIgnoreCase)).Select(x => "--console " + x.Substring(21)).FirstOrDefault() ?? "", Dir = "",
                        Lines = envs.Skip(1).Where(x => Regex.IsMatch(x, "^VICTORY_[A-Za-z0-9_]+=") && !Regex.IsMatch(x, "^VICTORY_(GAME_DIR|DATA_DIR|MENU_[A-Z_]+|LOG_FILE|WARMUP_[A-Z_]+|HOME|CACHE_DIR)=", RegexOptions.IgnoreCase)).ToArray() };
                else Event($"{r.Label}: `victory play` did not get as far as its settings ({(Os.Processes.Alive(lid) ? "60 s" : "it ended")}); its launcher scripts are read instead");
            }
            catch (StopRunner) { throw; }
            catch (Exception e) { Event($"{r.Label}: reading `victory play` failed: {e.Message}"); }
            finally
            {
                if (lid != 0 && Os.Processes.Alive(lid)) Os.Processes.EndTree(lid);
                U.KillGame(); Thread.Sleep(1500);
            }
            return res;
        }

        // ---------------- during the run ----------------
        // A program that may only start another of its own name, in a folder inside its own (Tequila: tequila.exe, native\tequila.exe): the one that
        // plays loads what lies beside itself, so what is put beside the first goes beside those too. (one with a file of its own there keeps it)
        internal static List<string> InnerFolders(string exe)
        {
            try { var dir = Path.GetDirectoryName(exe); return Directory.EnumerateDirectories(dir).Where(d => File.Exists(Path.Combine(d, Path.GetFileName(exe)))).ToList(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { Diagnostics.Skipped(e); return new List<string>(); }
        }
        static void BesideInner(string exe, string addOn)
        {
            foreach (var d in InnerFolders(exe)) { var dst = Path.Combine(d, "xinput1_4.dll"); if (!File.Exists(dst)) StagedFile.Copy(addOn, dst, StubList); }
        }
        // No gamepad reaches the game: a stand-in xinput1_4.dll (every pad reads as unplugged) beside the
        // game's exe for the run only. It is the camera flight's add-on, told to be only that (xinput_proxy.cpp: LTL_INPUT_GUARD=2).
        static void PlaceInputStub(string exe, IDictionary<string, string> env)
        {
            if (!OperatingSystem.IsWindows()) return;   // (no XInput there)
            var src = RouteBench.Host(); var dst = Path.Combine(Path.GetDirectoryName(exe), "xinput1_4.dll");
            if (src == null) { Event("the stand-in that keeps a controller out of the test is missing (ltl-route-bench.dll): don't touch a controller"); return; }
            try { if (!File.Exists(dst)) { StagedFile.Copy(src, dst, StubList); env["LTL_INPUT_GUARD"] = "2"; BesideInner(exe, src); } }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Event("no controller is kept out of this test, the build's folder takes no file: " + e.Message); }
        }
        // A picture of the game: its window's own content (App\Capture\capture-window.exe, right even when
        // other windows cover it); if that can't be had, PrintWindow, and last the screen where it is.
        // How much detail a picture has: the mean colour difference between pixels 2 apart, over the middle of the
        // picture (the HUD's corners left out). -1 when it cannot be read.
        static double PictureDetail(string path)
        {
            try
            {
                using (var b = Os.Pictures.Open(path))
                {
                    double sum = 0; int n = 0;
                    for (int y = (int)(b.Height * 0.15); y < (int)(b.Height * 0.8); y += 8)
                        for (int x = (int)(b.Width * 0.2); x < (int)(b.Width * 0.75); x += 8)
                        { var a = b.Pixel(x, y); var c = b.Pixel(x + 2, y); sum += (Math.Abs(a.R - c.R) + Math.Abs(a.G - c.G) + Math.Abs(a.B - c.B)) / 3.0; n++; }
                    return n == 0 ? -1 : sum / n;
                }
            }
            catch { return -1; }
        }

        internal static void SaveShot(int pid, string path) => Os.Windows.SaveShot(pid, path, LabScreen.Now.WithoutOverlay, Event, Err);
        // A build that failed twice the same way before it was timed: its other queued tests would fail too. They go to
        // queue-held\set-aside (kept, not deleted), so the queue carries on with the next build.
        // The recording made after the timed seconds (Windows' own, or the Lab's recorder's on Linux), as a plain list: which program and which of its parts
        // (modules) used the CPU (<run>-after-cpu.txt, read by the analysis). Then the raw recordings of older runs are
        // removed: each is 1 to 2 GB, and the four newest are kept.
        internal static void AfterReadout(string label, string exe, string tree)
        {
            try
            {
                var etl = Captures.Trace(label + "-after"); var xp = Os.Name == "Windows" ? Tools.Xperf() : null;
                if (etl != null && etl.EndsWith(".perf"))
                {
                    var read = PerfData.Read(etl, Path.GetFileName(exe)); File.WriteAllLines(Lab.R(label + "-after-cpu.txt"), read.Cpu); File.WriteAllLines(Lab.R(label + "-after-threads.txt"), read.Threads);
                }
                else if (etl != null && xp != null)
                {
                    // (function names, where the build ships its symbol file beside its program or in its folder: no build is asked for one)
                    string pdbDir = null; try { string pn = Path.GetFileNameWithoutExtension(exe) + ".pdb"; // (also the build's whole folder under Builds: a build made from source keeps its symbol file beside the source, not beside the copy that runs)
                        string top = string.IsNullOrEmpty(tree) ? null : Path.GetDirectoryName(Paths.Bare(tree)); if (top != null && (Path.GetPathRoot(top) == top || string.Equals(Paths.Bare(top), Paths.Bare(Lab.Builds), StringComparison.OrdinalIgnoreCase) || Path.GetFileName(top) == "Builds")) top = null;
                        pdbDir = new[] { Path.GetDirectoryName(exe), tree, top }.Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d)).SelectMany(d => Directory.EnumerateFiles(d, pn, SearchOption.AllDirectories)).Where(f => !Paths.Has(f, @"\deps\")).OrderByDescending(f => File.GetLastWriteTime(f)).Select(Path.GetDirectoryName).FirstOrDefault(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    var psi = new ProcessStartInfo(xp, $"-i \"{etl}\" -o \"{Lab.R(label + "-after-cpu.txt")}\" {(pdbDir != null ? "-symbols " : "")}-a profile -detail") { UseShellExecute = false, CreateNoWindow = true };
                    if (pdbDir != null) { psi.EnvironmentVariables["_NT_SYMBOL_PATH"] = pdbDir; psi.EnvironmentVariables["_NT_SYMCACHE_PATH"] = Path.Combine(Lab.Data, "Cache", "symcache"); }
                    using (var p = Process.Start(psi)) if (!p.WaitForExit(180000)) { try { p.Kill(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
                    EtlRead.Write(xp, etl, Path.GetFileName(exe), Lab.R(label + "-after-threads.txt"));
                }
                var old = Directory.GetFiles(Lab.Results, "*-after-wpr.etl").Concat(Directory.GetFiles(Lab.Results, "*-after-recording.perf")).Select(f => new FileInfo(f)).OrderByDescending(f => f.LastWriteTime).Skip(4).ToList();
                foreach (var f in old)
                {
                    string stem = f.FullName.Substring(0, f.FullName.LastIndexOf('-'));
                    foreach (var x in new[] { f.FullName, f.FullName + ".NGENPDB", stem + ".wpix" }) { try { if (File.Exists(x)) File.Delete(x); else if (Directory.Exists(x)) Directory.Delete(x, true); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
                }
                if (old.Count > 0) Event($"{label}: the raw recordings of {old.Count} older run(s) were removed (the four newest are kept; their readouts stay)");
            }
            catch (Exception e) { Event($"{label}: the readout of the recording failed ({e.Message})"); }
        }
        static void SetAside(Run r, string exe, string why)
        {
            try
            {
                var dir = Path.Combine(Lab.Results, "queue-held", "set-aside"); int n = 0;
                foreach (var f in Lab.QueueFiles(Lab.Queue))
                {
                    var lines = U.Lines(f); bool same = lines.Any(l => string.Equals(l.Trim(), "EXE=" + exe, StringComparison.OrdinalIgnoreCase)) || (!lines.Any(l => l.StartsWith("EXE=")) && lines.Any(l => string.Equals(l.Trim(), "REPO=" + r.Tree, StringComparison.OrdinalIgnoreCase) || string.Equals(l.Trim(), "REPO=" + r.Key("REPO"), StringComparison.OrdinalIgnoreCase)));   // (r.Tree: with AUTO=1 the folder the program was found in)
                    if (!same) continue;
                    Directory.CreateDirectory(dir); File.Move(f, Data.FreePath(dir, Path.GetFileName(f))); n++;
                }
                Event($"{r.Label}: this build failed twice before it was timed ({why}). " + (n > 0 ? $"Its {n} other queued test{(n == 1 ? " is" : "s are")} set aside (in {Words.Folder("queue-held\\set-aside")}), and the queue goes on" : "It has no other queued tests"));
            }
            catch (Exception e) { Err($"{r.Label}: the build's other queued tests could not be set aside: {e.Message}"); }
        }
        internal static Dictionary<int, double> CpuTimes()
        {
            var d = new Dictionary<int, double>();
            foreach (var p in Process.GetProcesses()) using (p) { try { d[p.Id] = p.TotalProcessorTime.TotalSeconds; } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
            return d;
        }
        // Other programs that used the CPU during the timing (they lower the numbers): never the game itself, whatever its program is
        // called, nor what the Lab times it with.
        internal static string Background(Dictionary<int, double> a, int secs)
        {
            if (a == null) return "";
            try
            {
                var used = new Dictionary<string, double>(); int me = Environment.ProcessId; var game = new HashSet<int>(Os.OwnGames.Pids());
                foreach (var p in Process.GetProcesses())
                    using (p)
                    {
                        try
                        {
                            if (!a.TryGetValue(p.Id, out var before) || p.Id == me || game.Contains(p.Id) || Regex.IsMatch(p.ProcessName, "^(PresentMon.*|nvidia-smi|Idle|System)$")) continue;
                            // (less than before: another program has the number now, all of its time is new)
                                double all = p.TotalProcessorTime.TotalSeconds; used.TryGetValue(p.ProcessName, out var s); used[p.ProcessName] = s + (all < before ? all : all - before);
                        }
                        catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    }
                return string.Join("\r\n", used.OrderByDescending(k => k.Value).Take(5).Where(k => k.Value >= 0.6).Select(k => $"- {k.Key}: {Math.Round(100 * k.Value / secs / Environment.ProcessorCount, 1).ToString(U.Inv)}% of the CPU"));
            }
            catch { return ""; }
        }
    }
}
