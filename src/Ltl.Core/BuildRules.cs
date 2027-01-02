// Rules for single builds: what the Lab must do differently for one of them, in a text file outside the program (rules\builds.txt), so a
// fix for one build reaches everyone without a new Lab. The Lab reads it from its own GitHub page once each time it opens. The lines and
// how a change goes online: rules\README.md.
//   RuleBook     a whole file, read strictly: one line that is unknown or wrong, and nothing of it is used
//   BuildRules   which file is in use (GitHub's, the last good one, or the one that came with the Lab), and when it may change
//   RulesHere    the rules of one start of one build. Taken once, so nothing changes in the middle
// The file is not trusted, even from our own page: somebody else could get into it. It can only name settings of the build itself, with a
// word or a number as the value. A path, a program, a download or an address can't be written in it, nor what the benchmark must keep the
// same (upscaler, picture size, generated frames), nor anything that holds the person's saves.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    sealed class BuildRule
    {
        public string Build = "", Prefix = "", Exe, Shaders, DataHome, NoCapFile;
        public readonly List<string> Holds = new List<string>(), Lacks = new List<string>(), LeaveOut = new List<string>(), Test = new List<string>(), Play = new List<string>();
        public List<string> NoCap;   // (null: no rule for the cap; empty: no cap setting at all)

        internal bool Fits(string prefix, string exe, Func<string, bool> has) => prefix == Prefix && (Exe == null || Exe.Equals(Path.GetFileName(exe), StringComparison.OrdinalIgnoreCase)) && Holds.All(has) && !Lacks.Any(has);
    }

    sealed class RuleBook
    {
        internal const int MaxBytes = 64 * 1024; const int MaxLine = 200, MaxBlocks = 200;
        public int Number; public readonly List<BuildRule> Rules = new List<BuildRule>();

        const string Name = "[A-Z][A-Z0-9]*(_[A-Z0-9]+)*";
        // Settings a rule may never touch, by any part of their name: they hold folders, files, programs or addresses, the person's saves and
        // keys, or what a benchmark keeps the same in every build.
        static readonly string[] Never = { "DIR", "PATH", "FILE", "FOLDER", "HOME", "ROOT", "EXE", "DLL", "LIB", "MODULE", "PLUGIN", "ADDON", "LAYER", "PRELOAD", "INJECT", "HOOK", "SCRIPT", "CMD", "COMMAND", "RUN", "LAUNCH", "SHELL",
            "URL", "HOST", "SERVER", "PROXY", "SOCKET", "PORT", "UPDATE", "DOWNLOAD", "FETCH", "UPLOAD", "TELEMETRY", "TOKEN", "USER", "GAMERTAG", "SAVE", "DATA", "CONFIG", "DELETE", "RESET", "CLEAR", "PATCH", "REPLACE", "INPUT", "KEYS",
            "SCALE", "RESOLUTION", "UPSCAL", "DLSS", "FSR", "XESS", "FRAME_GEN", "FRAMEGEN", "MFG", "BLUR" };
        static readonly string[] NeverArgument = { "execute", "config", "data", "save", "home", "dir", "path", "cache" };

        // Throws, with the line, when anything in it is not as it must be. lab: this Lab's version, for the blocks made for a newer one.
        internal static RuleBook Read(string text, string lab)
        {
            if (text == null || text.Length > MaxBytes) throw new FormatException("the file is empty or too large");
            var book = new RuleBook(); BuildRule rule = null; var once = new HashSet<string>(); bool head = true, newer = false; int at = 0;
            void Close() { if (rule == null) { if (!head) throw new FormatException("a block without a build"); return; } if (!newer) { Whole(rule); book.Rules.Add(rule); } rule = null; }
            foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
            {
                at++;
                try
                {
                    if (raw.Length > MaxLine || raw.Any(c => c < ' ' || c > '~')) throw new FormatException("too long, or not plain text");
                    var l = raw.Trim(); if (l == "" || l[0] == '#') continue;
                    if (l == "---")
                    {
                        if (head) { if (!once.Contains("format") || !once.Contains("number")) throw new FormatException("format= and number= come first"); } else Close();
                        head = newer = false; once.Clear(); if (book.Rules.Count >= MaxBlocks) throw new FormatException("too many blocks"); continue;
                    }
                    var kv = l.Split(new[] { '=' }, 2); if (kv.Length != 2 || kv[1] == "") throw new FormatException("not key=value"); string key = kv[0], v = kv[1];
                    void Once() { if (!once.Add(key)) throw new FormatException(key + " is there twice"); }
                    if (head)
                    {
                        Once();
                        if (key == "format") { if (v != "1") throw new FormatException("a format this Lab does not know"); }
                        else if (key == "number") { if (!Regex.IsMatch(v, "^[1-9][0-9]{0,5}$")) throw new FormatException("not a number from 1 to 999999"); book.Number = int.Parse(v, U.Inv); }
                        else throw new FormatException("unknown line"); continue;
                    }
                    if (rule == null)
                    {
                        // (a block made for a newer Lab is passed over: it may have lines that this one does not know)
                        if (key == "lab") { Once(); if (!Regex.IsMatch(v, @"^\d{1,3}(\.\d{1,3}){1,2}$")) throw new FormatException("not a version"); newer = Of(v) > Of(lab); continue; }
                        if (key != "build" || !Regex.IsMatch(v, "^[a-z0-9][a-z0-9-]{1,39}$")) throw new FormatException("a block starts with build=");
                        rule = new BuildRule { Build = v }; continue;
                    }
                    if (newer) continue;
                    switch (key)
                    {
                        case "prefix": Once(); if (!Regex.IsMatch(v, "^[A-Z][A-Z0-9_]{1,30}_$")) throw new FormatException("not a prefix"); rule.Prefix = v; break;
                        case "exe": Once(); if (!Regex.IsMatch(v, "^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$")) throw new FormatException("not a file name"); rule.Exe = v; break;
                        case "holds": Words(v); rule.Holds.Add(v); break;
                        case "lacks": Words(v); rule.Lacks.Add(v); break;
                        case "uncapped":
                            if (v == "none") { Once(); if (rule.NoCap != null) throw new FormatException("none stands alone"); rule.NoCap = new List<string>(); break; }
                            if (once.Contains("uncapped")) throw new FormatException("none stands alone");
                            Setting(rule, v, true); (rule.NoCap ??= new List<string>()).Add(v); break;
                        case "uncapped_file": Once(); if (!Regex.IsMatch(v, @"^[a-z0-9][a-z0-9-]{0,39}\.ini (fps|frame|cap|vsync)[a-z0-9_]{0,30}=[A-Za-z0-9]{1,20}$")) throw new FormatException("not <name>.ini <cap setting>=<value>"); rule.NoCapFile = v; break;
                        case "leave_out": if (!Regex.IsMatch(v, "^--[a-z][a-z0-9-]{1,39}$") || NeverArgument.Any(v.Contains)) SettingName(rule, v, false); rule.LeaveOut.Add(v); break;
                        case "shaders": Once(); Folder(rule, v, "CACHE|SHADER"); rule.Shaders = v; break;
                        case "data_home": Once(); Folder(rule, v, "HOME|DATA"); rule.DataHome = v; break;
                        case "test": Setting(rule, v, false); rule.Test.Add(v); break;
                        case "play": Setting(rule, v, false); rule.Play.Add(v); break;
                        default: throw new FormatException("unknown line");
                    }
                }
                catch (FormatException e) { throw new FormatException($"line {at}: {e.Message}"); }
            }
            if (head && (!once.Contains("format") || !once.Contains("number"))) throw new FormatException("format= and number= are missing"); if (!head) Close();
            return book;
        }
        static Version Of(string v) => Version.TryParse(Regex.Match(v ?? "", @"^\d+(\.\d+){1,2}").Value, out var x) ? new Version(x.Major, x.Minor, Math.Max(0, x.Build)) : new Version(0, 0, 0);
        static void Whole(BuildRule r)
        {
            if (r.Prefix == "" || r.Exe == null && r.Holds.Count == 0) throw new FormatException($"{r.Build}: a block needs prefix=, and exe= or holds=");
            if (r.NoCapFile != null && r.DataHome == null) throw new FormatException($"{r.Build}: uncapped_file= needs data_home=, the folder it lies in");
            if (r.NoCap == null && r.NoCapFile == null && r.Shaders == null && r.DataHome == null && r.LeaveOut.Count + r.Test.Count + r.Play.Count == 0) throw new FormatException($"{r.Build}: a block that does nothing");
        }
        static void Words(string v) { if (v.Length < 4 || v.Length > 100) throw new FormatException("4 to 100 letters"); }
        static bool Own(BuildRule r, string name) { if (r.Prefix == "") throw new FormatException("prefix= comes before the settings"); return Regex.IsMatch(name, "^" + Name + "$") && name.Length <= 64 && (name.StartsWith(r.Prefix, StringComparison.Ordinal) || name.StartsWith("VICTORY_", StringComparison.Ordinal)); }
        static string Bare(BuildRule r, string name) => name.Substring(name.StartsWith(r.Prefix, StringComparison.Ordinal) ? r.Prefix.Length : "VICTORY_".Length);
        static void SettingName(BuildRule r, string name, bool cap)
        {
            if (!Own(r, name)) throw new FormatException("not a setting of this build");
            if (Never.FirstOrDefault(Bare(r, name).Contains) is string no) throw new FormatException($"a rule may not change a setting with {no} in its name");
            if (Regex.IsMatch(name, "FPS|FRAME_?(RATE|CAP|LIMIT)|VSYNC|PACING") != cap) throw new FormatException(cap ? "not a cap setting" : "a cap setting goes under uncapped=");
        }
        static void Setting(BuildRule r, string line, bool cap)
        {
            var kv = line.Split(new[] { '=' }, 2); SettingName(r, kv[0], cap);
            if (kv.Length != 2 || !Regex.IsMatch(kv[1], @"^(-?\d{1,9}(\.\d{1,6})?|[A-Za-z0-9][A-Za-z0-9_-]{0,39})$")) throw new FormatException("the value must be one plain word or number");
        }
        // (the Lab fills these in with folders of its own)
        static void Folder(BuildRule r, string name, string like) { if (!Own(r, name) || !Regex.IsMatch(Bare(r, name), $"(^|_)({like})(_|S?$)")) throw new FormatException("not this build's setting for that folder"); }
    }

    static class BuildRules
    {
        internal const string Setting = "BuildRules";
        internal static bool On => Lab.Get(Setting, "1") != "0";
        static string Address => "https://raw.githubusercontent.com/" + Report.Repo + "/main/rules/builds.txt";
        internal static string Kept => Path.Combine(Lab.AppDir, "build-rules.txt");
        static readonly object choosing = new object();
        static RuleBook inUse; static bool fromGitHub, asked; static volatile bool waiting; static string problem;

        internal static string ShippedText() { using (var s = typeof(BuildRules).Assembly.GetManifestResourceStream("Ltl.rules.builds.txt")) using (var r = new StreamReader(s)) return r.ReadToEnd(); }
        // GitHub's last good file, unless the Lab came with a newer one, it is turned off, or this is a preview (ahead of what is on GitHub).
        static RuleBook Choose(out bool github)
        {
            github = false; var shipped = RuleBook.Read(ShippedText(), Report.Version); if (!On || Report.Preview) return shipped;
            try { if (File.Exists(Kept) && RuleBook.Read(File.ReadAllText(Kept), Report.Version) is var kept && kept.Number >= shipped.Number) { github = true; return kept; } }
            catch (Exception e) { problem = e.Message; Diagnostics.Log("build rules kept on this PC", e); }
            return shipped;
        }
        static RuleBook InUse { get { lock (choosing) return inUse ??= Choose(out fromGitHub); } }

        // Asked for once each time the Lab opens, on a thread of its own. What comes is only kept here: Settle takes it into use.
        internal static void Refresh(Action<string> say)
        {
            lock (choosing) { if (asked || !On || Report.Preview) return; asked = true; }
            new System.Threading.Thread(() => Take(Get, say)) { IsBackground = true, Name = "build rules" }.Start();
        }
        static string Get()
        {
            // (only this address and no other it may point to; no more than the file may be; nothing about the person is sent)
            using (var web = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = RuleBook.MaxBytes })
            { web.DefaultRequestHeaders.UserAgent.ParseAdd("Leonida-Test-Lab"); return web.GetStringAsync(Address).GetAwaiter().GetResult(); }
        }
        internal static void Take(Func<string> get, Action<string> say)
        {
            string text; try { text = get(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); return; }   // (no internet: the last good one stays)
            try
            {
                RuleBook.Read(text, Report.Version); problem = null;
                if (File.Exists(Kept) && File.ReadAllText(Kept) == text) return;
                Directory.CreateDirectory(Lab.AppDir); File.WriteAllText(Kept + ".new", text); File.Move(Kept + ".new", Kept, true); waiting = true;
            }
            catch (Exception e) { problem = e.Message; say($"build rules: GitHub's file was refused and the last good one stays ({e.Message})"); }
        }
        internal static void Turn(bool on) { Lab.Set(Setting, on ? "1" : "0"); waiting = true; if (on) Refresh(Runner.Event); }

        // Only while nothing runs or waits to run, so the runs of one test have the same rules.
        internal static void Settle(Func<bool> idle, Action<string> say)
        {
            if (!waiting || !idle()) return;
            lock (choosing) { var was = inUse; waiting = false; inUse = Choose(out fromGitHub); if (was == null || was.Number != inUse.Number) say("build rules: " + State()); }
        }
        internal static string State()
        {
            var book = InUse; return $"number {book.Number}, " + (fromGitHub ? "from GitHub" : "the ones that came with the Lab") + (On ? "" : ", turned off") + (book.Rules.Count == 0 ? ", none for any build" : ", for " + string.Join(", ", book.Rules.Select(r => r.Build).Distinct())) + (problem == null ? "" : "; refused: " + problem);
        }

        internal static RulesHere For(Engine kind, string exe) => new RulesHere(InUse, kind ?? Engine.Victory, exe);
    }

    sealed class RulesHere
    {
        public readonly int Number; public readonly List<BuildRule> Rules; readonly Engine kind;
        // What the rules changed in this test that can change its fps, as lines. (Not where its shaders and data lie, or what Play gets.)
        public readonly List<string> Used = new List<string>();

        internal RulesHere(RuleBook book, Engine kind, string exe)
        {
            Number = book.Number; this.kind = kind; bool here = !string.IsNullOrEmpty(exe) && File.Exists(exe);
            Rules = !here ? new List<BuildRule>() : book.Rules.Where(r => r.Fits(kind.Env, exe, w => ExeWords.Has(exe, w, true))).ToList();
        }
        void Did(string line) { if (!Used.Contains(line)) Used.Add(line); }
        // (of two blocks that fit, the later one counts)
        internal List<string> NoCap => Rules.LastOrDefault(r => r.NoCap != null)?.NoCap;
        string DataHome => Rules.LastOrDefault(r => r.DataHome != null)?.DataHome;
        internal IEnumerable<string> LeaveOut => Rules.SelectMany(r => r.LeaveOut).Distinct();
        internal IEnumerable<string> Play => Rules.SelectMany(r => r.Play);

        // before, after: the test's settings as they are without the rule for the cap, and with it.
        internal void Capped(IDictionary<string, string> before, IDictionary<string, string> after)
        {
            if (NoCap == null) return;
            foreach (var k in before.Keys.Union(after.Keys).OrderBy(k => k, StringComparer.Ordinal)) { after.TryGetValue(k, out var now); if (!before.TryGetValue(k, out var was) || was != now) Did($"uncapped={k}={now}"); }
        }
        // own: the test's own lines, which stay. set: the names the benchmark itself holds (its no-cap lines, frame generation off).
        internal void PutTest(IDictionary<string, string> env, IEnumerable<string> own, IEnumerable<string> set)
        {
            var kept = new HashSet<string>(own.Concat(set).Select(l => l.Split('=')[0].Trim()), StringComparer.OrdinalIgnoreCase);
            foreach (var l in Rules.SelectMany(r => r.Test))
            {
                var kv = l.Split('='); var twin = kv[0].StartsWith("VICTORY_", StringComparison.Ordinal) ? kind.Env + kv[0].Substring(8) : kv[0].StartsWith(kind.Env, StringComparison.Ordinal) ? "VICTORY_" + kv[0].Substring(kind.Env.Length) : kv[0];
                if (kept.Contains(kv[0]) || kept.Contains(twin) || env.TryGetValue(kv[0], out var was) && was == kv[1]) continue;
                env[kv[0]] = kv[1]; Did("test=" + l);
            }
        }
        // The build's folders, by its own names for them. save: a test's, whose copy of the save goes into the build's whole data folder there; null: Play.
        internal void Folders(IDictionary<string, string> env, string cache, string save = null)
        {
            if (cache != null && Rules.LastOrDefault(r => r.Shaders != null)?.Shaders is string shaders) env[shaders] = Path.Combine(cache, kind.Name);
            if (DataHome == null) return;
            env.Remove(kind.Env + "DATA_DIR"); if (save == null) return;   // (Play: its own saves stay where they are)
            var home = env[DataHome] = ForkTakes.HomeOf(save);
            if (Rules.LastOrDefault(r => r.NoCapFile != null)?.NoCapFile is string file) { var part = file.Split(' '); Ini.Set(Path.Combine(home, part[0]), part[1], null); Did("uncapped_file=" + file); }
        }
        internal void Without(IDictionary<string, string> env) { foreach (var name in LeaveOut) if (env.Remove(name)) Did("leave_out=" + name); }
        // (an option goes with its value)
        internal List<string> Without(IEnumerable<string> args)
        {
            var left = new List<string>(); bool value = false;
            foreach (var a in args)
            {
                if (value && !a.StartsWith("-")) { value = false; continue; }
                value = LeaveOut.Contains(a.Split('=')[0]); if (value) { Did("leave_out=" + a.Split('=')[0]); value = !a.Contains('='); } else left.Add(a);
            }
            return left;
        }
        // For run.json; null: no rule changed anything in this run. print: runs of one build with another one are not averaged with these (SpinKind).
        internal Dictionary<string, object> Told()
        {
            if (Used.Count == 0) return null; var lines = Used.OrderBy(l => l, StringComparer.Ordinal).ToArray();
            var sum = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lines)));
            return new Dictionary<string, object> { ["number"] = Number, ["used"] = lines, ["print"] = Convert.ToHexString(sum, 0, 4).ToLowerInvariant() };
        }
        internal static string PrintOf(object report) => Json.S(Json.At(report, "build_rules"), "print") ?? "";
    }
}
