// Tool planning, launcher setup, screenshots, and post-run helpers (see RunnerSteps.cs).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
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
        class ToolPlan { public bool Pix, Smi, Rgp; public string Wpr = ""; public Dictionary<string, string> Why = new Dictionary<string, string>(); }
        // A Radeon GPU Profiler capture of one frame: room kept for it (instruction tracing off; AMD's default trace buffers).
        const long RgpMb = 1024;
        // PIX's capture runs this much longer than the timed seconds (pixtool attaches first, which takes a moment).
        const int PixMarginMs = 5000;
        // Each usable tool on or off for this run, and why: the queue file's own key wins; without one, Settings (ToolOn.<id>),
        // unless the file has TOOLS=0 (then the defaults: nvidia-smi on, every capture off). PIX is checked for being on
        // this PC before the game starts.
        // (NVIDIA Nsight Systems was tried for 1.2 and left out: on the test PC its report never finished saving.)
        static ToolPlan PlanTools(Run r, bool report = true)
        {
            var p = new ToolPlan(); bool settings = !r.Has("TOOLS=0");
            string from(string id) => settings ? $"Settings (ToolOn.{id}={(RunTools.On(id) ? 1 : 0)})" : "the default (TOOLS=0: Settings not used)";
            bool global(string id) => settings ? RunTools.On(id) : RunTools.Default(id);
            Func<string, string> val = k => r.Key(k)?.Trim();

            // WPR
            if (val("WPR") != null) { p.Wpr = val("WPR") == "0" ? "" : val("WPR"); p.Why["wpr"] = (p.Wpr != "" ? "on" : "off") + " (queue file)"; }
            else { p.Wpr = global("wpr") ? RunTools.WprProfiles : ""; p.Why["wpr"] = (p.Wpr != "" ? "on" : "off") + " (" + from("wpr") + ")"; }
            // PIX, nvidia-smi
            Action<string, string, Action<bool>> one = (key, id, set) =>
            {
                bool on; string why;
                if (val(key) != null) { on = val(key) != "0" && val(key) != ""; why = "queue file"; } else { on = global(id); why = from(id); }
                set(on); p.Why[id] = (on ? "on" : "off") + " (" + why + ")";
            };
            one("PIX", "pix", v => p.Pix = v); one("NVSMI", "nvidia-smi", v => p.Smi = v); one("RGP", "rgp", v => p.Rgp = v);
            if (r.Has("DEEP=1") && !p.Smi) { p.Smi = true; p.Why["nvidia-smi"] = "on (DEEP=1: every field, 10 times a second)"; }
            // A capture that is not on this PC is left out here, before the game's exe is chosen: such a run is then what it
            // would be without it.
            if (p.Rgp && Rgp.Cli() == null) { p.Rgp = false; p.Why["rgp"] = "off (Radeon GPU Profiler is not on this PC)"; if (report) Event($"{r.Label}: an AMD Radeon GPU Profiler capture was asked for, but AMD's tools are not on this PC (Settings > All tools > Get it): run without it"); }
            if (p.Rgp && !Rgp.CardIsAmd()) { p.Rgp = false; p.Why["rgp"] = "off (the game's card is not AMD's)"; if (report) Event($"{r.Label}: an AMD Radeon GPU Profiler capture was asked for, but the card games draw on here is not AMD's: run without it"); }
            if (p.Pix && Tools.PixTool() == null) { p.Pix = false; p.Why["pix"] = "off (PIX is not on this PC)"; if (report) Event($"{r.Label}: a PIX capture was asked for, but PIX is not on this PC (Settings > All tools > Get it): run without it"); }
            return p;
        }
        // Results\Internal\<run>-tools.txt: the run's set of capture tools (its leaderboard), each tool on or off and why.
        static void WriteTools(Run r, ToolPlan p, bool deep, bool wpr, bool pix, bool rgp)
        {
            var set = RunTools.SetName(new[] { deep ? "Deep" : null, wpr ? "WPR" : null, pix ? "PIX" : null, rgp ? "RGP" : null });
            Func<string, bool, string> line = (id, on) => { var w = p.Why.TryGetValue(id, out var x) ? x : ""; var why = Regex.Match(w, @"\((.*)\)$").Groups[1].Value; if (w.StartsWith("on") && !on) why += "; asked for, but it did not run: see the events"; return $"{id}={(on ? "on" : "off")}" + (why != "" ? $" ({why})" : ""); };
            var lines = new List<string> { "set=" + set, "presentmon=on (always)", line("nvidia-smi", p.Smi), line("wpr", wpr), line("pix", pix), line("rgp", rgp) };
            if (wpr) lines.Add("wpr_profiles=" + p.Wpr);
            try { var ov = Lab.R(r.Label + "-overlay.txt"); if (File.Exists(ov)) lines.Add(File.ReadAllText(ov).Trim()); } catch { }
            try { var tm = Lab.R(r.Label + "-timer.txt"); if (File.Exists(tm)) lines.Add(File.ReadAllText(tm).Trim()); } catch { }   // (the Lab's card timer in the game: on unless TIMER=0)   // (the overlay over the run: MainUi.BenchOverlayOn)
            try { U.Write(Lab.R(r.Label + "-tools.txt"), string.Join("\r\n", lines) + "\r\n"); } catch (Exception ex) { Err($"{r.Label}: could not save tools.txt: {ex.Message}"); }
        }

        static string LaunchFile(string tree) => Path.Combine(Lab.R("launchers"), Regex.Replace(tree, @"[:\\/ ]+", "_") + ".txt");
        // Files in `from` that `to` does not have yet, copied (nothing overwritten). Returns how many.
        internal static int SeedCache(string from, string to)
        {
            if (!Directory.Exists(from)) return 0; int n = 0;
            foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var d = Path.Combine(to, f.Substring(from.TrimEnd('\\').Length + 1));
                if (File.Exists(d)) continue;
                try { Directory.CreateDirectory(Path.GetDirectoryName(d)); File.Copy(f, d); n++; } catch { }
            }
            return n;
        }
        static void SaveLaunch(string tree, Launch l)
        {
            Directory.CreateDirectory(Lab.R("launchers"));
            U.Write(LaunchFile(tree), string.Join("\r\n", new[] { l.From, l.Exe, l.Args, l.Dir }.Concat(l.Lines)) + "\r\n");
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
        static string PickLauncher(string tree)
        {
            if (!Directory.Exists(tree)) return null;
            // (a release unpacked into a folder of its own, Builds\x\X-1.0\...: nothing at the top but that one folder, the launcher is in it)
            try { if (Directory.GetFiles(tree).Length == 0) { var subs = Directory.GetDirectories(tree); if (subs.Length == 1) return PickLauncher(subs[0]); } } catch { }
            var c = new List<string>();
            var readme = Directory.GetFiles(tree, "README*").FirstOrDefault();
            if (readme != null)
                foreach (Match m in Regex.Matches(U.Read(readme), @"(?i)[\w./\\-]*?([\w-]+\.(?:cmd|bat|ps1))"))
                {
                    var rel = m.Value.TrimStart('.', '\\', '/').Replace('/', '\\');
                    foreach (var p in new[] { Path.Combine(tree, rel), Path.Combine(tree, m.Groups[1].Value), Path.Combine(tree, "scripts", m.Groups[1].Value) }) if (File.Exists(p)) c.Add(p);
                }
            c.AddRange(Directory.GetFiles(tree).Where(f => Regex.IsMatch(f, @"(?i)\.(cmd|bat|ps1)$")).OrderBy(f => f));
            var sc = Path.Combine(tree, "scripts"); if (Directory.Exists(sc)) c.AddRange(Directory.GetFiles(sc).Where(f => Regex.IsMatch(f, @"(?i)\.(cmd|bat|ps1)$")).OrderBy(f => Path.GetFileName(f).Length));
            c = c.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase)
                 .Where(p => !Regex.IsMatch(Path.GetFileNameWithoutExtension(p), @"(?i)^get[-_]|build|install|setup|bench|test|download|update|warm|precompile|shader|clean|uninstall|monitor|hud|status|package|release")).ToList();
            Func<string, int> rank = p =>
            {
                var n = Path.GetFileNameWithoutExtension(p).ToLowerInvariant();
                int r = IsPlayName(n) ? 0 : Regex.IsMatch(n, "(^|[^a-z])(launch|start|run)") ? 10 : 100;
                if (Regex.IsMatch(n, "framegen|frame-gen|fg|debug|diag|trace|profile|safe")) r += 5;
                var txt = U.Read(p);   // a file that only opens another program (a launcher window) sets nothing itself: the one that sets the game's settings or starts it wins
                if (txt.IndexOf("--execute", StringComparison.OrdinalIgnoreCase) < 0 && Regex.Matches(txt, "(?i)" + Pfx + "[A-Z0-9_]+\\s*=").Count < 2) r += 4;
                if (!string.Equals(Path.GetDirectoryName(p).TrimEnd('\\'), Path.GetFullPath(tree).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) r += 2;   // the file in the top folder is the one people click
                return r;
            };
            // A .cmd that only hands over to a script of the build (powershell -File scripts\play-x.ps1) stands for that
            // script: the script is what sets the game's settings. Among equals, the file with more settings wins (a
            // fork's own start file sets more than the one it inherited).
            Func<string, string> behind = p =>
            {
                if (!Regex.IsMatch(p, @"(?i)\.(cmd|bat)$")) return p; var t = U.Read(p); if (Regex.Matches(t, "(?i)" + Pfx + "[A-Z0-9_]+\\s*=").Count >= 2) return p;
                var m = Regex.Match(t, @"(?i)-File\s+""?(?:%~dp0)?([\w\\./-]+\.ps1)"); if (!m.Success) return p; var q = Path.Combine(Path.GetDirectoryName(p), m.Groups[1].Value.Replace('/', '\\')); return File.Exists(q) ? q : p;
            };
            Func<string, int> settings = p => Regex.Matches(U.Read(p), "(?i)" + Pfx + "[A-Z0-9_]+\\s*=").Count;
            var ranked = c.Select((p, k) => new { p, k, r = rank(p) }).Where(x => x.r < 100).Select(x => { var q = behind(x.p); return new { p = q, x.k, r = q == x.p ? x.r : x.r - (x.r % 10 >= 4 ? 4 : 0) }; }).ToList();
            return ranked.OrderBy(x => x.r).ThenByDescending(x => settings(x.p)).ThenBy(x => x.k).Select(x => x.p).FirstOrDefault();
        }
        static string[] LauncherFromText(string f)
        {
            var set = new Dictionary<string, string>(); var order = new List<string>();
            Action<string, string> put = (k, v) => { k = k.ToUpperInvariant(); if (!set.ContainsKey(k)) order.Add(k); set[k] = v; };
            // A PowerShell launcher's options that are off unless asked for ([switch]$RayTracing, [switch]$Hooks...): what
            // sits in "if ($RayTracing) { ... }" is NOT what a plain start sets, so it is left out. "if (-not $NoX)" is the
            // default and stays. Only a condition made of switches is judged; anything else is read as before.
            var whole = U.Read(f); var switches = new HashSet<string>(Regex.Matches(whole, @"(?i)\[switch\]\s*\$(\w+)").Cast<Match>().Select(x => x.Groups[1].Value), StringComparer.OrdinalIgnoreCase);
            Func<string, bool?> offByDefault = cond =>
            {
                // true: the block does not run on a plain start; false: it does; null: cannot tell
                bool all = true;
                foreach (var part in Regex.Split(cond, @"(?i)\s+-and\s+"))
                {
                    var m1 = Regex.Match(part.Trim(), @"^(?i)(-not\s+|!)?\$(\w+)$"); if (!m1.Success || !switches.Contains(m1.Groups[2].Value)) return null;
                    bool neg = m1.Groups[1].Success && m1.Groups[1].Value != ""; if (!neg) return true;   // a plain switch is false: the whole "and" is false
                    all = all && neg;
                }
                return !all ? (bool?)null : false;
            };
            int skipDepth = 0;
            foreach (var l in U.Lines(f))
            {
                if (Regex.IsMatch(l, @"^\s*(rem|::|#)")) continue;
                if (skipDepth > 0) { skipDepth += l.Count(ch => ch == '{') - l.Count(ch => ch == '}'); if (skipDepth < 0) skipDepth = 0; continue; }
                if (switches.Count > 0)
                {
                    var mi = Regex.Match(l, @"^\s*if\s*\((.+?)\)\s*\{(.*)$");
                    if (mi.Success && offByDefault(mi.Groups[1].Value) == true) { int d = 1 + mi.Groups[2].Value.Count(ch => ch == '{') - mi.Groups[2].Value.Count(ch => ch == '}'); skipDepth = Math.Max(0, d); continue; }
                }
                if (Regex.IsMatch(l, @"(?i)\bfindstr\b|/c:""VICTORY_")) continue;   // a line that searches a settings file for names sets nothing
                var m = Regex.Match(l, "(?i)\\bset\\s+\"?(" + Pfx + "[A-Z0-9_]+)=([^\"\\r\\n]*)\"?");
                if (m.Success) { put(m.Groups[1].Value, m.Groups[2].Value.Trim()); continue; }
                m = Regex.Match(l, "(?i)\\$env:(" + Pfx + "[A-Z0-9_]+)\\s*=\\s*[\"']?([^\"'\\r\\n]*)");
                if (m.Success) { put(m.Groups[1].Value, m.Groups[2].Value.Trim()); continue; }
                foreach (Match x in Regex.Matches(l, "(?i)\\b(" + Pfx + "[A-Z0-9_]+)\\s*=\\s*['\"]([^'\"]*)['\"]")) put(x.Groups[1].Value, x.Groups[2].Value);
                foreach (Match x in Regex.Matches(l, @"(?i)\b(" + Pfx + @"[A-Z0-9_]+)\s*=\s*(?:\[\w+\])?\$(\w+)\b(?!\s*[\.\[])")) put(x.Groups[1].Value, "$" + x.Groups[2].Value);   // = [string]$BackMaxKB: the variable's own value, found below
            }
            var dir = Path.GetDirectoryName(f).TrimEnd('\\') + "\\";
            // A PowerShell launcher's own variables in a value ($CardBuffersMB): their plain number or text, when the script
            // gives one ($Name = 1024, or a default in its param block). A value that still holds a variable is left out:
            // the script works it out as it runs, and passing the name itself would be a wrong setting.
            var vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match v in Regex.Matches(U.Read(f), @"\$(\w+)\s*=\s*(?:(-?\d+(?:\.\d+)?)\b|'([^'$\r\n]*)'|""([^""$\r\n]*)"")"))
                if (!vars.ContainsKey(v.Groups[1].Value)) vars[v.Groups[1].Value] = v.Groups[2].Success ? v.Groups[2].Value : v.Groups[3].Success ? v.Groups[3].Value : v.Groups[4].Value;
            foreach (var k in order.ToList())
            {
                var val = Regex.Replace(set[k], @"\$\{?(\w+)\}?", m => vars.TryGetValue(m.Groups[1].Value, out var x) ? x : m.Value);
                if (val.Contains("$")) { order.Remove(k); continue; }
                set[k] = val;
            }
            return order.Where(k => k != "VICTORY_GAME_DIR").Select(k => k + "=" + Environment.ExpandEnvironmentVariables(set[k].Replace("%~dp0", dir))).ToArray();
        }
        // The .cmd (or .bat) a player clicks that hands a PowerShell launcher over to (powershell -File "%~dp0bin\launch.ps1"):
        // in the script's folder, the one above it and the build's top folder. A "play" file first, then the plainest
        // (shortest) name: Play.cmd before "Play Series S.cmd". Null when there is none.
        static string CmdFor(string ps1, string tree)
        {
            var dirs = new[] { Path.GetDirectoryName(ps1), Path.GetDirectoryName(Path.GetDirectoryName(ps1)), tree }.Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase);
            var name = Regex.Escape(Path.GetFileName(ps1));
            return dirs.SelectMany(d => Directory.GetFiles(d).Where(x => Regex.IsMatch(x, @"(?i)\.(cmd|bat)$")))
                .Where(x => Regex.IsMatch(U.Read(x), @"(?i)-File\s+""?[^""\r\n]*\b" + name))
                .Where(x => File.Exists(ResolvedScript(x)) && string.Equals(Path.GetFullPath(ResolvedScript(x)), Path.GetFullPath(ps1), StringComparison.OrdinalIgnoreCase))
                .OrderBy(x => IsPlayName(Path.GetFileNameWithoutExtension(x)) ? 0 : 1).ThenBy(x => Path.GetFileName(x).Length).FirstOrDefault();
        }
        static string ResolvedScript(string cmd)
        {
            var m = Regex.Match(U.Read(cmd), @"(?i)-File\s+""?(?:%~dp0)?([^""\r\n]+?\.ps1)"); if (!m.Success) return "";
            try { return Path.Combine(Path.GetDirectoryName(cmd), m.Groups[1].Value.Replace('/', '\\')); } catch { return ""; }
        }
        // A larp-family release reads the game's place from game-dir.txt beside its start file (or the folder above its
        // script) and stops when the file names no game. Before its launcher is read, a game-dir.txt whose first line is not
        // an existing file or folder gets this PC's game folder: what its player does once before the first start.
        static void GameDirFile(params string[] starts)
        {
            foreach (var d in starts.Where(s => !string.IsNullOrEmpty(s)).SelectMany(s => new[] { Path.GetDirectoryName(s), Path.GetDirectoryName(Path.GetDirectoryName(s)) }).Where(d => d != null).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var g = Path.Combine(d, "game-dir.txt"); if (!File.Exists(g) || string.IsNullOrEmpty(Lab.GameDir)) continue;
                var first = U.Lines(g).Select(l => l.Trim().Trim('\uFEFF')).FirstOrDefault(l => l != "" && !l.StartsWith("#"));
                if (first != null && (File.Exists(first) || Directory.Exists(first))) continue;
                try { var game = Path.Combine(Lab.GameDir, "game_scarlett_master.exe"); if (!File.Exists(game)) game = Lab.GameDir; File.WriteAllLines(g, U.Lines(g).Where(l => l.Trim().StartsWith("#")).Concat(new[] { game }), new UTF8Encoding(false)); Event($"{Path.GetFileName(d)}: game-dir.txt named no game; it now names {game}"); } catch (Exception e) { Err($"game-dir.txt in {d}: {e.Message}"); }
            }
        }
        // The build's own launcher is started once for real; when it has started victory.exe, that
        // process's settings, exe, extra arguments and folder are read and the game is closed. Kept in
        // Results\Internal\launchers for the build's next runs. If that fails, its text is read instead.
        // PIX graphics capture (PIXGPU=1). pixtool, https://learn.microsoft.com/windows/pix/gpu-captures/pixtool : "launch <exe>"
        // starts the game for capture and "programmatic-capture --until-exit save-all-captures <dir>" keeps pixtool with it
        // and saves what was captured when the game closes. One frame is about PixGpuMb on disk (the storage limit is asked).
        const long PixGpuMb = 3000;
        static int PixGpuStart(Run r, string exe, string gameArgs, string workDir, Dictionary<string, string> env, out int tool)
        {
            var dir = Lab.R(r.Label + "-gpu"); try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } Directory.CreateDirectory(dir);
            Func<string, string> q = s => "\"" + s.Replace("\"", "\\\"") + "\"";
            var a = new StringBuilder($"set-gpu-capture-parameters --frames=1 --capture-key=F11 launch {q(exe)} --command-line={q(gameArgs)} --working-directory={q(workDir)}");
            foreach (var kv in env) if (!string.IsNullOrEmpty(kv.Value)) a.Append(" --setenv=" + q(kv.Key + "=" + kv.Value));
            a.Append($" programmatic-capture --until-exit save-all-captures {q(dir)}");
            var t0 = DateTime.Now.AddSeconds(-2);
            tool = LabProc.Start(Tools.PixTool(), a.ToString(), workDir, Lab.R(r.Label + "-gpu-pix.log"), Lab.R(r.Label + "-gpu-pix.err"));
            for (int i = 0; i < 60; i++)
            {
                Sleep(500);
                foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
                    try { if (p.StartTime >= t0 && string.Equals(p.MainModule.FileName, exe, StringComparison.OrdinalIgnoreCase)) { OwnGames.Add(p.Id); return p.Id; } } catch { }
            }
            throw new Exception($"no {Path.GetFileName(exe)} after 30 s: see {r.Label}-gpu-pix.log");
        }
        // After the game is closed: pixtool saves its captures and ends; the largest becomes <run>-gpu.wpix.
        static string PixGpuSave(string label, int tool)
        {
            for (int i = 0; i < 600 && LabProc.Alive(tool); i++) Sleep(1000);
            var dir = Lab.R(label + "-gpu"); var got = Directory.Exists(dir) ? new DirectoryInfo(dir).GetFiles("*.wpix").OrderByDescending(f => f.Length).FirstOrDefault() : null;
            if (got == null) return $"not saved (see {label}-gpu-pix.log)";
            var to = Lab.R(label + "-gpu.wpix"); try { File.Delete(to); File.Move(got.FullName, to); Directory.Delete(dir, true); } catch (Exception e) { return "taken, but not moved: " + e.Message; }
            // (the table of every call with the card's time for it: the helper runs pixtool, since PIX times calls only with administrator rights)
            var list = Helper.Request("pixlist", new[] { label }, 1260000);
            return $"saved: {label}-gpu.wpix ({new FileInfo(to).Length / 1048576} MB); its event list: {(list.StartsWith("ok") ? label + "-gpu-events.csv" : list)}";
        }
        static Launch LauncherSetup(Run r, bool fresh, string cacheDir)
        {
            var cache = LaunchFile(r.Tree);
            // (What was read from a launcher's text is read again each time: it costs nothing and follows a better reader or an edited file.)
            if (!fresh && File.Exists(cache)) { var c = U.Lines(cache); if (c.Length >= 4 && c[0].IndexOf("(its text)", StringComparison.OrdinalIgnoreCase) < 0) return new Launch { From = c[0], Exe = c[1], Args = c[2], Dir = c[3], Lines = c.Skip(4).ToArray() }; }
            // A fork whose launcher is built into victory.exe (`victory play`, VIctory-NVIDIA and its launchers): that is what
            // its players start, so it is started the same way once, and the settings it puts into its own environment are read.
            if (PlayExe(r.Tree) != null) { var p = CapturePlay(r, cacheDir); if (p != null) { SaveLaunch(r.Tree, p); return p; } }
            var f = PickLauncher(r.Tree);
            // (none beside the exe: the folders above it, up to the one added; a release keeps play-x.cmd at its top, larp.exe in bin\)
            var top = (r.Key("REPO") ?? "").Trim('"').TrimEnd('\\');
            for (var up = Path.GetDirectoryName(r.Tree.TrimEnd('\\')); f == null && top != "" && up != null && up.StartsWith(top, StringComparison.OrdinalIgnoreCase); up = Path.GetDirectoryName(up)) f = PickLauncher(up);
            if (f == null) return null;
            Launch res = null; int lid = 0;
            try
            {
                r.Progress($"Reading how its launcher ({Path.GetFileName(f)}) starts the game", 6);
                WaitForThePlayer(r, 6); U.KillGame();
                var env = LabProc.EnvBlock(OwnSave(new Dictionary<string, string> { ["VICTORY_GAME_DIR"] = Lab.GameDir, ["LOCALAPPDATA"] = cacheDir }));
                var win = Environment.GetEnvironmentVariable("windir"); var dir = Path.GetDirectoryName(f);
                // (A PowerShell script is not started by the Test Lab itself. When the build ships a .cmd that players click and
                // that hands over to it (Play.cmd -> bin\launch.ps1), that .cmd is run, as a player would: the script then works
                // out every setting from its own files (play-set.txt, options.ini, env.ini...), and they are read from the game it
                // starts. A script with no such .cmd has its text read instead.)
                var run = f;
                if (f.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)) { run = CmdFor(f, r.Tree); if (run == null) throw new NotSupportedException("a .ps1 launcher with no .cmd is read, not run"); dir = Path.GetDirectoryName(run); }
                GameDirFile(run, f);
                lid = LabProc.Start(Path.Combine(win, @"System32\cmd.exe"), $"/c \"\"{run}\"\"", dir, Lab.R("launcher-run.log"), Lab.R("launcher-run.err"), env, own: true);
                Process g = null; var t0 = DateTime.Now;
                while ((DateTime.Now - t0).TotalSeconds < 180 && g == null)
                {
                    Sleep(500);
                    // (the game this launcher started: in the runner's job; never a game the person runs)
                    g = Engine.ProcNames.SelectMany(n => Process.GetProcessesByName(n)).FirstOrDefault(p => (p.ProcessName.Equals("victory", StringComparison.OrdinalIgnoreCase) || U.GameProc(p)) && OwnGames.Is(p.Id));
                    if (g == null && !LabProc.Alive(lid)) break;
                }
                if (g != null)
                {
                    Sleep(800);
                    var envs = LabProcEnv.Get(g.Id); var cl = LabProcEnv.CommandLine(g.Id).Split('\n');
                    var mm = Regex.Match(cl[0], "(?i)game_scarlett_master\\.exe\"?\\s*(.*)$");
                    var rest = mm.Success ? Regex.Replace(Regex.Replace(mm.Groups[1].Value, @"(?i)--console\s+\S+", ""), "(?i)--execute", "").Trim() : "";
                    if (envs != null)
                        res = new Launch { From = Path.GetFileName(f) + " (as it ran)", Exe = cl.Length > 1 ? cl[1].Trim() : "", Args = rest, Dir = envs[0],
                            // (the save and the shader cache are the Test Lab's own, as in every run: a launcher's choice of them is left out)
                            Lines = envs.Skip(1).Where(x => Regex.IsMatch(x, "^" + Pfx + "[A-Za-z0-9_]+=") && !Regex.IsMatch(x, "^" + Pfx + "(GAME_DIR|DATA_DIR|CACHE_DIR)=")).ToArray() };
                }
            }
            catch (StopRunner) { throw; }
            catch (NotSupportedException) { }
            catch (Exception e) { Event($"{r.Label}: reading the launcher failed: {e.Message}"); }
            finally
            {
                U.KillGame();
                if (lid != 0 && LabProc.Alive(lid)) U.Run("taskkill.exe", $"/T /F /PID {lid}", null, 10000);
                Thread.Sleep(1500);
            }
            if (res == null) res = new Launch { From = Path.GetFileName(f) + " (its text)", Lines = LauncherFromText(f) };
            SaveLaunch(r.Tree, res);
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
            int limit = int.TryParse(r.Key("PRELOAD_MINUTES"), out var m) && m > 0 ? m : 120;
            var t0 = DateTime.Now; int lid = 0;
            try
            {
                Event($"{r.Label}: preloading shaders and pipelines with {exe} (at most {limit} min)");
                lid = LabProc.Start(exe, $"preload \"{Lab.GameDir}\"", Path.GetDirectoryName(exe), Lab.R(r.Label + "-preload.log"), Lab.R(r.Label + "-preload.err"), LabProc.EnvBlock(e0), own: true);
                while (LabProc.Alive(lid) && (DateTime.Now - t0).TotalMinutes < limit) Sleep(2000);
                if (LabProc.Alive(lid)) { U.Run("taskkill.exe", $"/T /F /PID {lid}", null, 10000); Event($"{r.Label}: preload stopped at {limit} min (it goes on where it was next time)"); }
                else Event($"{r.Label}: preload done in {(DateTime.Now - t0).TotalMinutes:0.0} min");
            }
            catch (StopRunner) { if (lid != 0 && LabProc.Alive(lid)) U.Run("taskkill.exe", $"/T /F /PID {lid}", null, 10000); throw; }
            catch (Exception e) { Event($"{r.Label}: preload failed: {e.Message}"); }
        }

        // `victory play` (apps\victory\src\play.rs with its own SETTINGS): the program is its own launcher.
        static bool PlayLauncher(string tree)
        {
            try { var p = Path.Combine(tree, @"apps\victory\src\play.rs"); if (!File.Exists(p)) return false; var t = U.Read(p); return t.Contains("fn prepare(") && t.Contains("const SETTINGS"); }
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
            var d = Path.Combine(Lab.Cache, "Save copy", "start-" + DateTime.Now.ToString("HHmmssfff"));
            try { if (Directory.Exists(Lab.BenchSave)) MainUi.CopyDir(Lab.BenchSave, d); else Directory.CreateDirectory(d); } catch { }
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
                var env = LabProc.EnvBlock(e0);
                // (In the player's own home its F1 settings decide, DLSS included, as its launcher starts it.)
                var args = $"play \"{Path.Combine(Lab.GameDir ?? "", "game_scarlett_master.exe")}\"" + (userHome ? "" : " --dlss off");
                lid = LabProc.Start(exe, args, Path.GetDirectoryName(exe), Lab.R("launcher-run.log"), Lab.R("launcher-run.err"), env, own: true);
                var t0 = DateTime.Now; string[] envs = null;
                while ((DateTime.Now - t0).TotalSeconds < 60 && LabProc.Alive(lid))
                {
                    Sleep(500);
                    var e = LabProcEnv.Get(lid); if (e != null && e.Any(x => x.StartsWith("VICTORY_LOG_FILE=", StringComparison.OrdinalIgnoreCase))) { envs = e; break; }
                }
                if (envs != null)
                    res = new Launch { From = userHome ? "victory play (as it ran, with the player's own shaders and settings)" : "victory play (as it ran)", Exe = PlayLauncher(r.Tree) ? "" : exe,
                        // (the console its settings picked, Series X or S, as `victory play` passes it on)
                        Args = envs.Where(x => x.StartsWith("VICTORY_MENU_CONSOLE=", StringComparison.OrdinalIgnoreCase)).Select(x => "--console " + x.Substring(21)).FirstOrDefault() ?? "", Dir = "",
                        Lines = envs.Skip(1).Where(x => Regex.IsMatch(x, "^VICTORY_[A-Za-z0-9_]+=") && !Regex.IsMatch(x, "^VICTORY_(GAME_DIR|DATA_DIR|MENU_[A-Z_]+|LOG_FILE|WARMUP_[A-Z_]+|HOME|CACHE_DIR)=", RegexOptions.IgnoreCase)).ToArray() };
                else Event($"{r.Label}: `victory play` did not get as far as its settings ({(LabProc.Alive(lid) ? "60 s" : "it ended")}); its launcher scripts are read instead");
            }
            catch (StopRunner) { throw; }
            catch (Exception e) { Event($"{r.Label}: reading `victory play` failed: {e.Message}"); }
            finally
            {
                if (lid != 0 && LabProc.Alive(lid)) U.Run("taskkill.exe", $"/T /F /PID {lid}", null, 10000);
                U.KillGame(); Thread.Sleep(1500);
            }
            return res;
        }

        // ---------------- during the run ----------------
        // No gamepad reaches the game: a stand-in xinput1_4.dll (every pad reads as unplugged) beside the
        // game's exe for the run only.
        static void PlaceInputStub(string exe)
        {
            var src = Path.Combine(Lab.AppDir, "xinput1_4.dll"); var dst = Path.Combine(Path.GetDirectoryName(exe), "xinput1_4.dll");
            if (!File.Exists(src)) return;
            if (!File.Exists(dst)) StagedFile.Copy(src, dst, StubList);
        }
        // A picture of the game: its window's own content (App\Capture\capture-window.exe, right even when
        // other windows cover it); if that can't be had, PrintWindow, and last the screen where it is.
        // How much detail a picture has: the mean colour difference between pixels 2 apart, over the middle of the
        // picture (the HUD's corners left out). -1 when it cannot be read.
        static double PictureDetail(string path)
        {
            try
            {
                using (var b = new System.Drawing.Bitmap(path))
                {
                    double sum = 0; int n = 0;
                    for (int y = (int)(b.Height * 0.15); y < (int)(b.Height * 0.8); y += 8)
                        for (int x = (int)(b.Width * 0.2); x < (int)(b.Width * 0.75); x += 8)
                        { var a = b.GetPixel(x, y); var c = b.GetPixel(x + 2, y); sum += (Math.Abs(a.R - c.R) + Math.Abs(a.G - c.G) + Math.Abs(a.B - c.B)) / 3.0; n++; }
                    return n == 0 ? -1 : sum / n;
                }
            }
            catch { return -1; }
        }

        internal static void SaveShot(int pid, string path)
        {
            try
            {
                var h = ZWin.Largest((uint)pid);
                // First the window's own picture (Data\App\Capture\capture-window.exe, built from tools\ltl-capture: Windows'
                // window capture, right also when another window covers the game); else PrintWindow, else the screen.
                var tool = Path.Combine(Lab.AppDir, @"Capture\capture-window.exe"); string why = File.Exists(tool) ? null : "no capture tool in Data\\App\\Capture";
                if (h != IntPtr.Zero && File.Exists(tool))
                {
                    var bmpFile = path + ".capture.bmp";
                    using (var cp = Process.Start(new ProcessStartInfo(tool, $"{h.ToInt64()} \"{bmpFile}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true }))
                    {
                        var err = cp.StandardError.ReadToEndAsync();
                        if (cp.WaitForExit(6000) && cp.ExitCode == 0 && File.Exists(bmpFile))
                        {
                            using (var img = new Bitmap(bmpFile)) { var cut = ShotCrop.Cut(img, ZWin.ClientIn(h)); (cut ?? img).Save(path, ImageFormat.Jpeg); cut?.Dispose(); }
                            File.Delete(bmpFile); return;
                        }
                        try { if (!cp.HasExited) cp.Kill(); } catch { }
                        why = cp.HasExited && err.Wait(1000) && err.Result.Trim() != "" ? err.Result.Trim() : "the capture tool did not answer in 6 s";
                    }
                    try { File.Delete(bmpFile); } catch { }
                }
                var b = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                bool ofWindow = false; if (h != IntPtr.Zero && ZWin.GetWindowRect(h, out var rc) && rc.R - rc.L > 320) { b = new Rectangle(rc.L, rc.T, rc.R - rc.L, rc.B - rc.T); ofWindow = true; }
                using (var bmp = new Bitmap(b.Width, b.Height)) using (var g = Graphics.FromImage(bmp))
                {
                    bool printed = false;
                    if (h != IntPtr.Zero)
                    {
                        // (a window that is not answering, a game busy compiling for one, would hold PrintWindow, and with it the whole run, until it answers: the screen is copied instead)
                        if (!ZWin.IsHungAppWindow(h)) { var hdc = g.GetHdc(); try { printed = ZWin.PrintWindow(h, hdc, 2); } finally { g.ReleaseHdc(hdc); } }
                        if (printed)
                        {
                            // (a window that cannot be printed comes out all black or all white, XCL's for one: the screen is copied instead)
                            int dark = 0, white = 0, n = 0;
                            for (int y = (int)(b.Height * 0.2); y < b.Height; y += Math.Max(1, b.Height / 12)) for (int x = 0; x < b.Width; x += Math.Max(1, b.Width / 16)) { var c = bmp.GetPixel(x, y); n++; if (c.R + c.G + c.B < 15) dark++; else if (c.R + c.G + c.B > 750) white++; }
                            if (n > 0 && ((double)dark / n > 0.95 || (double)white / n > 0.98)) printed = false;
                        }
                    }
                    // (the screen is copied only while the game is the window in front: behind another window it would be a
                    //  picture of the person's own programs. Then there is no picture, and one line in the errors.)
                    if (!printed && why != null) Runner.Event($"screenshot {Path.GetFileName(path)}: the screen copied ({why}), the overlay hidden for it");   // (rare once the window capture waits past black frames; each one is a blink of the overlay)
                    if (!printed) { if (h != IntPtr.Zero && ZWin.GetForegroundWindow() == h) MainUi.WithoutOverlay(() => g.CopyFromScreen(b.Location, Point.Empty, b.Size)); else { Err($"screenshot {Path.GetFileName(path)}: the game's window could not be captured ({why ?? "no game window"}; then black, white or not answering) and it is not in front: no picture"); return; } }
                    // (the game's picture alone here too: the window's title bar, borders and black bars cut, as from capture-window)
                    var cut = ShotCrop.Cut(bmp, ofWindow ? ZWin.ClientIn(h) : Rectangle.Empty);
                    (cut ?? bmp).Save(path, ImageFormat.Jpeg); cut?.Dispose();
                }
            }
            catch (Exception e) { Err($"screenshot {Path.GetFileName(path)}: {e.Message}"); }
        }
        // A build that failed twice the same way before it was timed: its other queued tests would fail too. They go to
        // queue-held\set-aside (kept, not deleted), so the queue carries on with the next build.
        // The Windows recording made after the timed seconds, as a plain list: which program and which of its parts
        // (modules) used the CPU (<run>-after-cpu.txt, read by the analysis). Then the raw recordings of older runs are
        // removed: each is 1 to 2 GB, and the four newest are kept.
        internal static void AfterReadout(string label, string exe, string tree)
        {
            try
            {
                var etl = Lab.R(label + "-after-wpr.etl"); var xp = Tools.Xperf();
                if (File.Exists(etl) && xp != null)
                {
                    // (function names, where the build ships its symbol file beside its program or in its folder: no build is asked for one)
                    string pdbDir = null; try { string pn = Path.GetFileNameWithoutExtension(exe) + ".pdb"; // (also the build's whole folder under Builds: a build made from source keeps its symbol file beside the source, not beside the copy that runs)
                        string top = string.IsNullOrEmpty(tree) ? null : Path.GetDirectoryName(tree.TrimEnd('\\')); if (top != null && (Path.GetPathRoot(top) == top || string.Equals(top.TrimEnd('\\'), Lab.Builds.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) || Path.GetFileName(top) == "Builds")) top = null;
                        pdbDir = new[] { Path.GetDirectoryName(exe), tree, top }.Where(d => !string.IsNullOrEmpty(d) && Directory.Exists(d)).SelectMany(d => Directory.EnumerateFiles(d, pn, SearchOption.AllDirectories)).Where(f => f.IndexOf("\\deps\\", StringComparison.OrdinalIgnoreCase) < 0).OrderByDescending(f => File.GetLastWriteTime(f)).Select(Path.GetDirectoryName).FirstOrDefault(); } catch { }
                    var psi = new ProcessStartInfo(xp, $"-i \"{etl}\" -o \"{Lab.R(label + "-after-cpu.txt")}\" {(pdbDir != null ? "-symbols " : "")}-a profile -detail") { UseShellExecute = false, CreateNoWindow = true };
                    if (pdbDir != null) { psi.EnvironmentVariables["_NT_SYMBOL_PATH"] = pdbDir; psi.EnvironmentVariables["_NT_SYMCACHE_PATH"] = Path.Combine(Lab.Data, "Cache", "symcache"); }
                    using (var p = Process.Start(psi)) if (!p.WaitForExit(180000)) { try { p.Kill(); } catch { } }
                    EtlRead.Write(xp, etl, Path.GetFileName(exe), Lab.R(label + "-after-threads.txt"));
                }
                var old = Directory.GetFiles(Lab.Results, "*-after-wpr.etl").Select(f => new FileInfo(f)).OrderByDescending(f => f.LastWriteTime).Skip(4).ToList();
                foreach (var f in old)
                {
                    string stem = f.FullName.Substring(0, f.FullName.Length - "-wpr.etl".Length);
                    foreach (var x in new[] { f.FullName, f.FullName + ".NGENPDB", stem + ".wpix" }) { try { if (File.Exists(x)) File.Delete(x); else if (Directory.Exists(x)) Directory.Delete(x, true); } catch { } }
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
                    var lines = U.Lines(f); bool same = lines.Any(l => string.Equals(l.Trim(), "EXE=" + exe, StringComparison.OrdinalIgnoreCase)) || (!lines.Any(l => l.StartsWith("EXE=")) && lines.Any(l => string.Equals(l.Trim(), "REPO=" + r.Tree, StringComparison.OrdinalIgnoreCase)));
                    if (!same) continue;
                    Directory.CreateDirectory(dir); File.Move(f, Data.FreePath(dir, Path.GetFileName(f))); n++;
                }
                Event($"{r.Label}: this build failed twice before it was timed ({why}). " + (n > 0 ? $"Its {n} other queued test{(n == 1 ? "" : "s")} are set aside (in queue-held\\set-aside), and the queue goes on" : "It has no other queued tests"));
            }
            catch (Exception e) { Err($"{r.Label}: the build's other queued tests could not be set aside: {e.Message}"); }
        }
        static Dictionary<int, double> CpuTimes()
        {
            var d = new Dictionary<int, double>();
            foreach (var p in Process.GetProcesses()) { try { d[p.Id] = p.TotalProcessorTime.TotalSeconds; } catch { } }
            return d;
        }
        // Other programs that used the CPU during the timing (they lower the numbers).
        static string Background(Dictionary<int, double> a, int secs)
        {
            if (a == null) return "";
            try
            {
                var used = new Dictionary<string, double>(); int me = Process.GetCurrentProcess().Id;
                foreach (var p in Process.GetProcesses())
                {
                    try
                    {
                        if (!a.TryGetValue(p.Id, out var before) || p.Id == me || Regex.IsMatch(p.ProcessName, "^(victory|xcl|kyty|KytyPS5|PresentMon.*|nvidia-smi|Idle|System)$")) continue;
                        used.TryGetValue(p.ProcessName, out var s); used[p.ProcessName] = s + p.TotalProcessorTime.TotalSeconds - before;
                    }
                    catch { }
                }
                return string.Join("\r\n", used.OrderByDescending(k => k.Value).Take(5).Where(k => k.Value >= 0.6).Select(k => $"- {k.Key}: {Math.Round(100 * k.Value / secs / Environment.ProcessorCount, 1).ToString(U.Inv)}% of the CPU"));
            }
            catch { return ""; }
        }
    }
}
