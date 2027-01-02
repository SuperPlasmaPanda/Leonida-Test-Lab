// Automatic bug reports (opt-in: Settings > Send bug reports, off by default).
//   What triggers one: the settings check says a setting didn't apply, the game crashed or froze, the Lab itself erred,
//                        a test ended without a result for a reason that is not the person's doing (FromRun).
//   Make     builds the report (scrubbed: no user name, PC name, folders, network addresses or emails)
//   Queue    puts it in Results\Internal\reports\outbox (one per fingerprint; it waits there while offline)
//   SendPending  posts the outbox to the relay (DefaultRelay, or ReportRelay= in Settings.txt; empty: they stay), automatic
//            ones at most MaxPerDay a day (the person's own have no cap here); a sent report moves to reports\sent
//   Issues   the public GitHub issues labelled auto-report (read without a token, cached, never on the window's thread):
//            which of this PC's reports were fixed, and which builds have a confirmed build bug (label build-bug)
//   CrashLogs  what a crash report carries besides: the whole crash record, the settings the game was started with and the end of its log
//            (Full: only when the person said yes to that; a yes from before 3.1.0 was to a few log lines, and is asked again)
//   MakeUser / QueueUser / SendNow  a bug or a request the person writes (the bug button in the title bar): sent even
//            with automatic reports off (pressing Send is the consent), never merged with another, recent logs attached
// The relay (tools\report-relay) files or merges the GitHub issue. Nothing here throws.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class BugReport
    {
        public const int MaxPerDay = 5;   // automatic reports only: a build crashing in a loop must not flood the issues
        public const string Repo = "SuperPlasmaPanda/Leonida-Test-Lab";
        public static bool On => Lab.Get("SendBugReports", "0") == "1";
        // Did the person who turned reports on also say yes to the log's end, the settings, the processor and the memory?
        public static bool Full => On && Lab.Get("ReportsFull", "0") == "1";
        // And to what led up to the crash (ReportExtras, since 4.0)? A yes from before was shown a shorter list: asked again, the old content goes until then.
        public static bool More => Full && Lab.Get("ReportsMore", "0") == "1";
        public const string DefaultRelay = "https://ltl-report-relay.leonida-test-lab.workers.dev/";
        public static string Relay => Lab.Get("ReportRelay", DefaultRelay);   // (ReportRelay= in Settings.txt: another relay; empty: none)
        static string Dir => Lab.R("reports");
        public static string Outbox => Path.Combine(Dir, "outbox");
        public static string Sent => Path.Combine(Dir, "sent");
        internal static string Refused => Path.Combine(Dir, "refused");   // (the relay will never take these: kept, not sent again)
        static readonly object gate = new object();

        // ---------------- the scrubber (pure; the self test and the regression tests check it) ----------------
        // A file name with spaces at the end of a path ("/a/my plan.txt"): the words up to its extension belong to it, unless the path had one already.
        const string NameTail = @"(?:(?<!\.[A-Za-z0-9]{0,8})(?:[ ](?:[^\s""'<>|,;:=\\/]|'(?=\w))+){0,5}?[ ](?:[^\s""'<>|,;:=\\/]|'(?=\w))*\.[A-Za-z][A-Za-z0-9]{0,7}(?!\w))?";
        // What a folder's name may hold, on both systems: an apostrophe or a comma inside a word, and a pair of brackets ("Games (old)", "[mods]")
        // when more of the path follows it: without a \ or / after it, "(x)" is the sentence's own.
        const string Brackets = @"[(\[][^\s""'<>|,;:()\[\]\\/]*(?:[ ][^\s""'<>|,;:()\[\]\\/]+)*[)\]]";
        // A comma and a space inside a folder's name ("Smith, John\save"): only before one or two words with a capital and more of the path, and never
        // after a file's name. A file's name may end in brackets too ("plan(Some Name).txt").
        const string Comma = @"(?<!\.[A-Za-z0-9]{1,8}),[ ](?=[A-ZÀ-Þ][^\s""'<>|,;:=()\[\]\\/]*(?:[ ][A-ZÀ-Þ][^\s""'<>|,;:=()\[\]\\/]*)?[\\/])", NameEnd = @"\.[A-Za-z][A-Za-z0-9]{0,7}(?!\w)";
        const string InPath = @"(?:[^\s""'<>|,;:()\[\]]|'(?=\w)|,(?=\w[^\s""'<>|,;:]*[\\/])|" + Brackets + @"(?=[^""'<>|,;:\r\n]*[\\/]|" + NameEnd + ")|" + Comma + ")", InPathWord = @"(?:[^\s""'<>|,;()\[\]\\/:=]|'(?=\w)|" + Brackets + "|" + Comma + ")";
        // After a path that ended with no file extension, the words with a capital that go on with its last folder's name ("D:\Games\Jane Doe").
        const string Rest = @"(?:(?<!\.[A-Za-z0-9]{0,8})(?:[ ][A-ZÀ-Þ][^\s""'<>|,;:=()\[\]\\/]*(?=[\s""',;)]|$))+)?";
        // A path that is all there is between two quotes, or after KEY= to the end of its line: every word of it, with a capital or without.
        static Regex[] Whole(string start) => new[] {
            new Regex(@"(?<="")" + start + @"(?![^""\r\n]*[ ]-)[^""\r\n:;|<>=*?]*?(?=\\?"")|(?<=(?<!\w)')" + start + @"(?![^""\r\n]*[ ]-)[^""\r\n:;|<>=*?]*?(?='(?!\w))", RegexOptions.Compiled),
            new Regex(@"(?<=^[ \t]*[\w.-]+[ \t]*=[ \t]*)" + start + @"[^""\r\n:;|<>=*?]*?(?=[ \t]*(?:[\r\n;|]|$)|[ \t]{2})", RegexOptions.Compiled | RegexOptions.Multiline) };
        static readonly Regex[] winWhole = Whole(@"(?:[A-Za-z]:|\\[^\\\s""']+)[\\/]"), linuxWhole = Whole("(?:/(?!/)" + InPathWord + @"+|~|\$\{?HOME\}?)/");
        // (a drive's letter may follow a line break written as \n, as in a .json file)
        static readonly Regex winPath = new Regex(@"(?:(?:(?<![A-Za-z0-9])|(?<=\\[nrt]))[A-Za-z]:|\\\\[^\\\s""']+)[\\/]" + InPath + "*(?:(?:[ ]" + InPathWord + @"+)+[\\/]" + InPath + "*)*" + NameTail + Rest, RegexOptions.Compiled);
        static readonly Regex longPath = new Regex(@"\\{2,4}[?.]\\{1,2}(?=[A-Za-z]:)", RegexOptions.Compiled);
        // Linux: every path is taken out as a Windows one is, whatever disk or folder it starts at (/mnt/Games/My games/a.log).
        // It may follow a colon (LD_LIBRARY_PATH=/a/b:/c/d) or file://, and start at ~ or $HOME; a web address and "60/120" are no paths.
        static readonly Regex linuxPath = new Regex(@"(?:(?<![\w/.<>~}-])|(?<=file://)|(?<![\w/])(?:~|\$\{?HOME\}?))/(?!/)" + InPathWord + "+/" + InPath + "*(?:(?:[ ]" + InPathWord + "+)+/" + InPath + "*)*" + NameTail + Rest, RegexOptions.Compiled);
        static readonly Regex linuxDump = new Regex(@"\bcore\._[^\s""'/]+", RegexOptions.Compiled);   // (a dump kept by apport is named after its program's whole path)
        static readonly Regex unixHome = new Regex(@"/(?:Users|home)/[^\s""'/]+[^\s""']*", RegexOptions.Compiled);
        // Names, ids and secrets: a gamertag or user name by the word before it, Steam's and Xbox's account numbers, passwords, tokens and signed links.
        static readonly Regex named = new Regex(@"((?:gamertag|player[ _]?name|user[ _]?name|xuid)\\?[""']?\s*[:=]\s*\\?[""']?)[^\s\\""',;}\]][^\r\n\\""',;}\]]*?(?=\s+\w+=|\s*(?:[\r\n\\""',;}\]]|$))", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        // (as a game's log says it in words: signed in as MaxPower99, Xbox profile: MaxPower99, gamertag "MaxPower99")
        static readonly Regex signedInAs = new Regex(@"\b((?:(?:signed in|logged in) (?:as|user)|(?<!not )signed in(?=[ \t]*[:=])|(?:xbox profile|gamertag)(?=[ \t]*[:=]|[ \t]+[""']))[ \t]*[:=]?[ \t]*[""']?)(?!is\b|not\b|was\b|set\b|from\b|error\b|failed\b|offline\b|(?:yes|no|true|false|\d)(?=\s*(?:[\r\n,;)\]]|$))|<)[^\s\\""',;:=}\]][^\r\n\\""',;}\]]*?(?=\s+\w+=|\s*(?:[\r\n\\""',;}\]]|$))", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex signedIn = new Regex(@"\b((?:signed in (?:as|user)|logged in as|xbox profile|gamertag)[ \t]*[:=]?[ \t]+[""']?)(?!is\b|not\b|was\b|set\b|from\b|error\b|failed\b|offline\b|loaded\b|loading\b|found\b|changed\b|<)[^\s""',;:=][^\s""',;]*", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex account = new Regex(@"\b7656119\d{10}\b|\bSTEAM_[0-5]:[01]:\d+\b|\[U:1:\d+\]|\b253[35]\d{12}\b", RegexOptions.Compiled);
        static readonly Regex secret = new Regex(@"((?:authorization|cookie)\\?[""']?\s*[:=]\s*\\?[""']?)[^\r\n""\\]+|((?:password|passwd|passphrase|token|secret|api[_-]?key)\\?[""']?\s*[:=]\s*\\?[""']?|\bbearer\s+(?=\S{12})|[?&](?:[\w-]*(?:sig|signature|credential|auth|key)|hm)=)[^\s""'\\,;&]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex bareToken = new Regex(@"\b(?:gh[pousr]_\w{20,}|github_pat_\w{20,}|eyJ[\w-]{10,}\.[\w-]+(?:\.[\w-]+)?)", RegexOptions.Compiled);
        static readonly Regex linkUser = new Regex(@"(?<=://)[^\s/@""'<>]+@", RegexOptions.Compiled);   // (https://name:password@site)
        static readonly Regex email = new Regex(@"\b[\w.+-]+@[\w-]+(\.[\w-]+)+\b", RegexOptions.Compiled);
        static readonly Regex ipv4 = new Regex(@"(?<!driver(?:[ _]version)?[\s:=""]{1,4})(?<![\w.])(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)(?![\w.])", RegexOptions.Compiled);
        // IPv6, the relay's rules in the relay's order (tools/report-relay/worker.js scrub): one with an IPv4 tail (::ffff:192.168.1.20),
        // a whole one, one with :: inside, one starting with :: (::1), one ending in ::. A time, a ratio and a C++ name are none.
        static readonly Regex[] ipv6 = new[] {
            @"(?<![\w:])(?:(?:[0-9a-fA-F]{1,4}:){1,6}:|::)(?:[0-9a-fA-F]{1,4}:){0,5}(?:\d{1,3}\.){3}\d{1,3}(?![\w.])",
            @"(?<![\w:])(?:[0-9a-fA-F]{1,4}:){3,7}[0-9a-fA-F]{1,4}(?![\w:])",
            @"(?<![\w:])(?:[0-9a-fA-F]{1,4}:){1,6}(?::[0-9a-fA-F]{1,4}){1,6}(?![\w:])",
            @"(?<![\w:])::(?:[0-9a-fA-F]{1,4}:){0,6}[0-9a-fA-F]{1,4}(?![\w:])",
            @"(?<![\w:])(?:[0-9a-fA-F]{1,4}:){1,7}:(?![\w:])" }.Select(p => new Regex(p, RegexOptions.Compiled)).ToArray();
        static readonly Regex mac = new Regex(@"\b(?:[0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}\b", RegexOptions.Compiled);
        static readonly Regex sid = new Regex(@"\bS-1-\d+(-\d+){2,}\b", RegexOptions.Compiled);
        static readonly Regex keepName = new Regex(@"^[\w.+-]{1,60}\.(dll|exe|ini|log|txt|json|cmd|bat|ps1|pdb|sys|toml|cfg|csv|so(?:\.\d+)*)$", RegexOptions.IgnoreCase);
        // A path keeps only its file name when that is a plain file name (_nvngx.dll); a folder, a save or a picture is <path>.
        static string PathOut(string p) { var n = Regex.Split(p.TrimEnd('\\', '/', '.'), @"[\\/]").Last(); return keepName.IsMatch(n) && !Regex.IsMatch(n, @"\.(sav|jpg|png)$", RegexOptions.IgnoreCase) ? "<path>\\" + n : "<path>"; }
        // The Lab's own folders and the person's home are known: written without the spaces in their names, no word of those can be left behind.
        static string KnownFolders(string s)
        {
            foreach (var f in new[] { Lab.BenchSave, Lab.MySave, Lab.Cache, Lab.Results, Lab.Builds, Lab.Tools, Lab.GameDir, Lab.Ps5Dir, Lab.Root, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) })
            {
                var names = (f ?? "").TrimEnd('\\', '/').Split('\\', '/'); if (names.Length < 2 || !f.Contains(' ')) continue;
                s = Regex.Replace(s, string.Join(@"[\\/]{1,2}", names.Select(Regex.Escape)) + @"(?!\w)", m => m.Value.Replace(' ', '_'), RegexOptions.IgnoreCase);
            }
            return s;
        }
        // One setting's value: a path in it goes to its end, whatever words its last folder's name has.
        public static string ScrubValue(string value) => Scrub("v=" + value, "", "").Substring(2);
        // A build's version ("0.7.1.3", "0.7.1.3 · native"): four numbers there are no network address. (the relay goes by the same rule)
        public static string ScrubVersion(string version) { var number = Regex.Match(version ?? "", @"^v?\d+(\.\d+)+(?=$| · )", RegexOptions.IgnoreCase).Value; return number + Scrub((version ?? "").Substring(number.Length)); }
        public static string Scrub(string s, string user = null, string pc = null)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            // (the folder of a person's own files can have another name than the account: "maxpo" for "Max Power")
            string home = user == null ? U.Leaf(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) : null; user = user ?? Environment.UserName; pc = pc ?? Environment.MachineName;
            s = linkUser.Replace(s, "<user>@"); s = secret.Replace(s, "$1$2<secret>"); s = bareToken.Replace(s, "<secret>"); s = account.Replace(s, "<id>");
            s = longPath.Replace(s, "");   // (\\?\C:\a is C:\a: its start was taken for a network path, and the rest stayed)
            s = KnownFolders(s); foreach (var r in winWhole) s = r.Replace(s, m => PathOut(m.Value)); if (Os.Name == "Linux") foreach (var r in linuxWhole) s = r.Replace(s, m => PathOut(m.Value).Replace('\\', '/'));
            s = winPath.Replace(s, m => PathOut(m.Value)); if (Os.Name == "Linux") s = linuxPath.Replace(s, m => PathOut(m.Value).Replace('\\', '/')); s = linuxDump.Replace(s, "<path>"); s = unixHome.Replace(s, "<path>");
            s = named.Replace(s, "$1<name>"); s = signedInAs.Replace(s, "$1<name>"); s = signedIn.Replace(s, "$1<name>");   // (after the paths: a name goes to the line's end, and took the C: of a path with it, whose rest then stayed)
            s = email.Replace(s, "<email>"); s = mac.Replace(s, "<mac>"); foreach (var r in ipv6) s = r.Replace(s, "<ip>"); s = ipv4.Replace(s, "<ip>"); s = sid.Replace(s, "<sid>");
            // (a whole word: with an account called Victor, every VICTORY_ setting lost its name)
            return Unnamed(s, user, home, pc);
        }
        const string After = @"(?:(?<!\p{L})|(?<=\\[nrt]))";   // (no letter before it, but for a line break written as \n, as in a .json file)
        static string Unnamed(string s, string user, string home, string pc)
        {
            foreach (var w in new[] { user, home, pc }.Distinct().Where(w => !string.IsNullOrEmpty(w) && w.Length >= 3).OrderByDescending(w => w.Length))
                s = Regex.Replace(s, After + Regex.Escape(w) + @"(?!\p{L})", w == pc && w != user ? "<pc>" : "<user>", RegexOptions.IgnoreCase);
            return s;
        }
        // Only the account's and the PC's name out, all else as it is (crash_info: its paths are of use).
        public static string NoNames(string s) => string.IsNullOrEmpty(s) ? s : Unnamed(s, Environment.UserName, U.Leaf(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), Environment.MachineName);
        // Scrubbed first and cut to what the relay takes after it (tools/report-relay/worker.js validate): half an address at a cut is not
        // recognised, and "<user>" can be longer than the name it stands for. (cut before too: a log's line can be megabytes)
        // A text a person copies or a file made to be shared (Compare, a run's zip, Copy report): its folders and numbers stay, but not whose they are. Passwords,
        // accounts, e-mails, this PC's addresses, private settings' values and the names of the account and the PC go. (An account called "max" stays a word of the
        // results: there only its folder goes.)
        public static string ForSharing(string s, IEnumerable<string> asked = null)
        {
            if (string.IsNullOrEmpty(s)) return s; s = Without(asked ?? new string[0], new[] { s }).First();
            s = linkUser.Replace(s, "<user>@"); s = secret.Replace(s, "$1$2<secret>"); s = bareToken.Replace(s, "<secret>"); s = account.Replace(s, "<id>"); s = email.Replace(s, "<email>"); s = homeOf.Replace(s, "$1<user>"); s = ownAddress.Replace(s, "<ip>");
            s = named.Replace(s, m => m.Value.EndsWith("(private)") ? m.Value : m.Groups[1].Value + "<name>"); s = U.NoUserFolder(s); string word(string w) => w == null || labWord.IsMatch(w) ? "" : w;
            return Unnamed(s, word(Environment.UserName), word(U.Leaf(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))), word(Environment.MachineName));
        }
        static readonly Regex homeOf = new Regex(@"((?<![\w.])(?:[A-Za-z]:)?(?:\\{1,4}|/)Users(?:\\{1,4}|/)|(?<![\w.])/home/)(?!(?:Public|Default|All Users)(?!\w)|<)(?:[^\\/""'<>|:*?\r\n]{1,60}(?=[\\/])|[^\\/\s""'<>|:*?,;)\]]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex ownAddress = new Regex(@"(?<![\w.])(?:192\.168|10\.\d{1,3}|172\.(?:1[6-9]|2\d|3[01]))\.\d{1,3}\.\d{1,3}(?![\w.])", RegexOptions.Compiled);
        static readonly Regex labWord = new Regex("^(max|min|median|average|test|tester|users?|admin|administrator|root|owner|guest|default|game|gamer|player|lab|pc|desktop|windows|linux|build|run|deck|road|coast|night|city|frames?|time|name|series|driver|memory|shader|card|quality|performance|balanced|ultra|high|low|medium|auto|off|on|none|true|false)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static string Say(string s, int max) { if (s == null) return null; if (s.Length > 3 * max) s = s.Substring(0, 3 * max); s = Scrub(s); return s.Length > max ? s.Substring(0, max - 1) + "…" : s; }

        // ---------------- making a report ----------------
        static string Hash(string s) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-", "").Substring(0, 16).ToLowerInvariant(); }
        // The same bug on another PC gets the same fingerprint: Lab version + check + build name and version.
        public static string Fingerprint(string labVersion, string check, string build) => Hash(labVersion + "|" + check + "|" + (build ?? ""));
        // A random id of this Lab (not of the person or the PC), so the relay can count how many PCs saw a bug.
        internal static string LabId() { var id = Lab.Get("ReportLabId", ""); if (id == "") { id = Guid.NewGuid().ToString("N").Substring(0, 16); try { Lab.Set("ReportLabId", id); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } } return id; }

        public static Dictionary<string, object> Make(string kind, string check, string build, string exe, string asked, string logSays, IEnumerable<string> proof, string note = null)
        {
            var h = new Dictionary<string, object>(); try { h = Os.Pc.Hardware(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            string hw(string k) => h.TryGetValue(k, out var v) ? Convert.ToString(v) : null;
            var p = U.Pretty(build ?? ""); check = Say((Report.Preview && !kind.StartsWith("user-") ? Updates.Mine + ": " : "") + check, 200);   // (the relay takes plain numbers alone as the version: a preview says so in the title)
            var r = new Dictionary<string, object>
            {
                // (the Lab's own words and numbers go as they are: with an account called "user", kind "user-bug" became "<user>-bug", which the relay refuses)
                ["schema"] = 1, ["kind"] = kind, ["created"] = DateTime.UtcNow.ToString("s") + "Z", ["lab_version"] = Report.Version, ["lab_id"] = LabId(),
                ["build"] = Say(build, 120), ["build_name"] = Say(p[0], 120), ["build_version"] = p[1].Length > 60 ? Say(p[1], 60) : ScrubVersion(p[1]), ["build_fingerprint"] = BuildPrint.Of(exe),
                ["check"] = check, ["asked"] = Say(asked, 1000), ["log_says"] = Say(logSays, 1000), ["proof"] = (proof ?? new string[0]).Take(5).Select(x => (object)Say(x, 300)).ToList(),
                ["gpu"] = Say(hw("gpu"), 200), ["driver"] = hw("gpu_driver") is { Length: > 0 } driver ? ScrubVersion(driver.Length > 60 ? driver.Substring(0, 60) : driver) : null, ["windows"] = Say(Words.SystemOf(h), 200), ["self_test"] = Say(StartupCheck.Last(), 500), ["note"] = Say(note ?? "", 1000),
            };
            if (Full || kind.StartsWith("user-")) { r["cpu"] = Say(hw("cpu"), 200); r["ram"] = string.IsNullOrEmpty(hw("ram_gb")) ? null : hw("ram_gb") + " GB"; }
            r["fingerprint"] = Fingerprint(Report.Version, check, build);
            return r;
        }

        // ---------------- the outbox ----------------
        // Writes the report into the outbox unless reports are off or this fingerprint was queued or sent before. Returns the file, or null.
        public static string Queue(Dictionary<string, object> r)
        {
            try
            {
                if (!On || r == null) return null; var fp = Json.S(r, "fingerprint");
                lock (gate)
                {
                    if (new[] { Outbox, Sent, Refused }.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, fp + "-*.json")).Any()) return null;
                    var f = Path.Combine(Outbox, $"{fp}-{DateTime.Now:yyyyMMdd-HHmmss}.json"); U.Write(f, Json.Write(r));
                    U.Log(Path.Combine(Dir, "reports-log.txt"), $"{DateTime.Now:s} queued {Path.GetFileName(f)}: {Json.S(r, "kind")} {Json.S(r, "check")} ({Json.S(r, "build")})");
                    System.Threading.Tasks.Task.Run(() => SendPending());
                    return f;
                }
            }
            catch (Exception e) { Diagnostics.Log("bug report", e); return null; }
        }
        // Triggers. Each is a no-op while reports are off.
        // play: the Lab changes NVIDIA's driver for a test, never for Play, so there a heap that isn't set is no fault to report: the Play page
        // says so beforehand, with where to set it.
        public static void FromCheck(SettingsCheck.Result c, string build, string exe, bool play = false)
        {
            if (!On || c == null || c.Ok != false) return;
            foreach (var i in c.Items.Where(x => x.Ok == false && !(play && x.Name == "NVIDIA profile")))
                Queue(Make("settings", i.Name, build, exe, string.Join(", ", i.Asked), i.Said, i.Proof));
        }
        // Is a crash record worth a report? Not when the game ended with a normal exit code (0, 1 or -1, as for Play):
        // a person closing the game's window ends it so, and so does a build that quits on its own, with no crash. Nor when the
        // build called off its own start (the person didn't give it a file it asked for, say) or lacks its own DirectX file.
        public static bool Worth(string[] lines)
        {
            var m = lines.Select(l => Regex.Match(l, @"^exit code: 0x[0-9a-f]{8} \((-?\d+)\)")).FirstOrDefault(x => x.Success);
            return m == null || !PlayRecord.NormalEnd(int.Parse(m.Groups[1].Value)) && !NoFault(lines);
        }
        // Known for what it is, and no fault of the build's or the Lab's.
        static bool NoFault(string[] lines) => CrashCause(lines) is var c && (c.StartsWith(Crash.CalledOff) || c.StartsWith(Crash.NoDirectX));
        // A crash record's likely cause; a record with none (or a blank one, from before 2.0.9) says it is not known.
        public static string CrashCause(string[] lines) { var c = lines.FirstOrDefault(l => l.StartsWith("likely cause: "))?.Substring(14); return string.IsNullOrWhiteSpace(c) ? Crash.NoSign : c.Trim(); }
        // The lines of a crash record that say most, first: how the game ended, and what the system or the game itself wrote about it.
        internal static IEnumerable<string> Signs(string[] record) => record.Skip(2).TakeWhile(l => !l.StartsWith(Crash.LastLines)).OrderByDescending(l => Regex.IsMatch(l, @"exception: |^exit code: |^graphics card lost: |^the game's own crash report: |^hang:|out of resources|display driver"));
        // asked: the settings the game was started with; log: its own output (what it printed, then its error stream).
        internal static List<KeyValuePair<string, string>> CrashLogs(string[] record, IEnumerable<string> asked, params string[] log)
        {
            asked = asked.ToList(); var o = new List<KeyValuePair<string, string>>(); var end = Without(asked, log.Where(File.Exists).SelectMany(f => U.Tail(f, 60 / log.Length))).ToList(); record = Without(asked, record).ToArray();
            // (the record ends with the log's last lines too: they are not sent twice)
            Add(o, "Crash record", end.Count == 0 ? record : record.TakeWhile(l => !l.StartsWith(Crash.LastLines)));
            Add(o, "Settings the game was started with", asked.Select(Setting));
            Add(o, "End of the game's log (60 lines)", end);
            return o;
        }
        // The values of the settings that hold a person's name (Community.IsPrivate) taken out of the text, wherever the game wrote them.
        internal static IEnumerable<string> Without(IEnumerable<string> asked, IEnumerable<string> text)
        {
            var names = asked.Select(l => l.Split(new[] { '=' }, 2)).Where(p => p.Length == 2 && Community.IsPrivate(p[0].Trim()) && p[1].Trim().Length >= 3).Select(p => Regex.Replace(p[1], @"\s+\((from its launcher|the Lab's own)\)\s*$", "").Trim()).Where(n => n.Length >= 3).Distinct().OrderByDescending(n => n.Length).ToList();
            return names.Count == 0 ? text : text.Select(l => names.Aggregate(l, (s, n) => Regex.Replace(s, @"(?:(?<![\p{L}\d])|(?<=\\[nrt]))" + Regex.Escape(n) + @"(?![\p{L}\d])", "<name>", RegexOptions.IgnoreCase)));
        }
        // One log of a report: scrubbed, and its newest part when it is long.
        // What led up to it, as one part. Fit leaves it whole: the first error and the last seconds are what an ending log doesn't show.
        internal const string LedUpName = "What led up to it"; const int LedUpMax = 14000;
        internal static List<KeyValuePair<string, string>> LedUp(string name, string dir, string build, string exe, IEnumerable<string> asked, IEnumerable<string> also, params string[] log)
        {
            var given = asked.ToList(); var lines = Without(given, ReportExtras.Of(dir, build, exe, given, log)).ToList(); if (also != null) lines.AddRange(new[] { "", "The PC:" }.Concat(also.Select(l => "  " + l)));
            var o = new List<KeyValuePair<string, string>>(); Add(o, name, lines); return o.Select(l => l.Value.Length <= LedUpMax ? l : new KeyValuePair<string, string>(l.Key, l.Value.Substring(0, LedUpMax) + "…")).ToList();
        }
        static void Add(List<KeyValuePair<string, string>> o, string name, IEnumerable<string> lines)
        {
            var t = string.Join("\n", (lines ?? new string[0]).Where(l => l != null)).Trim(); if (t == "") return;
            t = Scrub(t); if (t.Length > LogMax) t = "…" + t.Substring(t.Length - LogMax + 1);
            o.Add(new KeyValuePair<string, string>(name, t));
        }
        // (a setting whose name says it holds a person's name or account goes without its value, as on the results board)
        internal static string Setting(string line) { int i = line.IndexOf('='); return i > 0 && Community.IsPrivate(line.Substring(0, i).Trim()) ? line.Substring(0, i + 1) + "(private)" : line; }
        static List<object> AsSent(IEnumerable<KeyValuePair<string, string>> logs) => logs.Select(l => (object)new Dictionary<string, object> { ["name"] = l.Key, ["text"] = l.Value }).ToList();
        // The settings a benchmark's game was started with, from the files its test left.
        internal static List<string> AskedOf(string label) => SettingsCheck.AsGiven(U.Lines(Lab.R(label + "-switches.txt")), U.Lines(Lab.R(label + "-uncapped.txt")), U.Lines(Lab.R(label + "-pack-settings.txt")));

        public static void FromCrash(string crashFile, string build, string exe, IEnumerable<string> asked, params string[] log)
        {
            if (!On || !File.Exists(crashFile)) return;
            asked = asked.ToList(); var lines = Without(asked, U.Lines(crashFile)).ToArray(); var cause = CrashCause(lines);
            if (!Worth(lines)) return;
            var r = Make("crash", "crash: " + Regex.Replace(cause, @"\(.*", "").Trim() + Named(FailCode.Of(string.Join("\n", lines), "", "")), build, exe, "", cause, Signs(lines));
            if (Full) r["logs"] = AsSent((More ? LedUp(LedUpName, Path.GetDirectoryName(crashFile), build, exe, asked, ReportExtras.Pc(), log) : new List<KeyValuePair<string, string>>()).Concat(CrashLogs(lines, asked, log)));
            Queue(Fit(r));
        }
        // The failure's code, at the end of a report's title: the same failure is found by it on GitHub, whatever its words are.
        static string Named(FailCode code) => code == null ? "" : $" [{code.Code}]";
        public static void FromLabError(string what)
        {
            if (!On || string.IsNullOrEmpty(what)) return;
            var first = what.Split('\n')[0].Trim(); var at = Regex.Matches(what, @"at Ltl\.[\w.<>`]+").Cast<Match>().Select(m => m.Value).FirstOrDefault() ?? "";
            Queue(Make("lab-error", "lab error: " + Regex.Replace(first, @"\d+", "#") + (at != "" ? " " + at : ""), null, null, "", first, what.Split('\n').Take(6).Select(l => l.Trim())));
        }

        // A test that ended without a result, and is not run again: why, or null when that is no bug (the person skipped it,
        // used the PC or had another window over the game) or is reported already (a crash or a freeze: FromCrash).
        internal static string NoResult(RunFacts x)
        {
            if (x.Rejection == null || Regex.IsMatch(x.Result ?? "", "run again|run once more")) return null;
            var m = Regex.Match(x.Rejection, "recorded no frames|could not be cut to the flight|capture timed out|invalid route summary|stuck on a menu|never opened a window|shaders were compiled|the deck was not recognised");
            return m.Success ? m.Value : null;
        }
        public static void FromRun(RunFacts x)
        {
            if (!On) return; var why = NoResult(x); if (why == null) return;
            // (the game or the card crashed: that is the report, by FromCrash, and the missing result only what came of it)
            var crash = Lab.R(x.Label + "-crash.txt"); if (File.Exists(crash) && U.Lines(crash) is var record && (Worth(record) || NoFault(record))) return;
            // (what the Lab wrote about this test: each try and why it was run again)
            var said = U.Tail(Lab.R("runner-events.txt"), 200).Where(l => l.Contains(x.Label + ":")).Reverse().Take(5).Reverse();
            Queue(Make("lab-error", "no result: " + why + Named(FailCode.Of(null, x.Result, x.Rejection)), U.BuildName(x.Tree) ?? Report.BuildName(x.Label), x.Exe, "", x.Rejection, said));
        }

        // (a file missing from the person's copy is no bug to send: the test itself says it)
        internal static bool PrepWorth(string why) => !why.StartsWith(Crash.NoDirectX);
        // A test that did not run because the build's shader preparation failed or refused how it was called: with what its program said.
        internal static void FromPrep(string label, string build, string exe, string args, string why)
        {
            if (!On || !PrepWorth(why)) return;
            var r = Make("lab-error", "no result: shader preparation failed" + Named(FailCode.Of(null, "not run: shader preparation", "")), build, exe, args, why, ToolSaid(PrepAt(label)).TakeLast(5));
            if (Full) { var o = new List<KeyValuePair<string, string>>(); Add(o, "The shader preparation, the end of what it said", PrepLog()); r["logs"] = AsSent(o); }
            Queue(Fit(r));
        }
        const string StoppedName = "Shader preparation, warm-up, setup: how each went; a build's own crash log";
        // What one of a build's own tools was started with, and how it ended: kept beside its log (at: that log's path without its ending).
        internal static void ToolStarted(string at, string exe, string args) { try { U.Write(at + "-asked.txt", $"{Path.GetFileName(exe)} {args}\r\n"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
        internal static void ToolEnded(string at, string how) => U.Log(at + "-asked.txt", how);
        internal static string PrepAt(string label) => Lab.R(label + "-prep");
        static List<string> ToolSaid(string at) => new[] { ".log", ".err", ".log.err" }.SelectMany(f => U.Tail(at + f, 15)).Select(l => Regex.Replace(l, @"\x1b\[[0-9;]*m", "").Trim()).Where(l => l != "").Select(l => Crash.One(l, 400)).ToList();
        // The newest of these logs, whatever became of it: when, what the tool was asked, how it ended, the end of what it said.
        static List<string> ToolLog(string what, string dir, string ending)
        {
            try
            {
                var last = !Directory.Exists(dir) ? null : new DirectoryInfo(dir).EnumerateFiles("*" + ending + ".*").Where(f => f.Extension is ".log" or ".err").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault(); if (last == null) return new List<string>();
                var name = last.Name.Substring(0, last.Name.LastIndexOf(ending + ".", StringComparison.Ordinal) + ending.Length);
                return new[] { $"{what} ({name}, {last.LastWriteTime:s}): what the tool was asked, how it ended, the end of what it said:" }.Concat(U.Lines(Path.Combine(dir, name + "-asked.txt")).Select(l => Crash.One(l, 1500))).Concat(ToolSaid(Path.Combine(dir, name))).Append("").ToList();
            }
            catch (Exception e) { Diagnostics.Log("bug report: " + what, e); return new List<string>(); }
        }
        static List<string> PrepLog() => ToolLog("The last shader preparation before a test", Lab.Results, "-prep");
        static IEnumerable<string> ToolLogs() => PrepLog().Concat(ToolLog("The last shader warm-up from the Play page", Lab.R("play"), "-preload")).Concat(ToolLog("The last build got ready with its own tool", Lab.Results, "build-setup"));

        // ---------------- sending ----------------
        // (automatic reports sent today: the person's own, from the bug button, are not counted)
        public static int SentToday() { try { return Directory.Exists(Sent) ? Directory.GetFiles(Sent, "*.json").Count(f => !IsUser(f) && File.GetLastWriteTime(f).Date == DateTime.Today) : 0; } catch { return 0; } }
        // Must this outbox file wait for tomorrow? Only an automatic one, once MaxPerDay went out today.
        public static bool Capped(string file) => !IsUser(file) && SentToday() >= MaxPerDay;
        // Posts what waits in the outbox. Returns how many were sent.
        // (https only; plain http only to this PC itself, for a relay tested locally)
        // (a test copy sends nothing: reports, runs and stats all ask here first)
        public static bool RelayOk(string url) => url.StartsWith("https://") && (!Report.TestCopy || Report.Preview) || Regex.IsMatch(url, @"^http://(127\.0\.0\.1|localhost)(:\d+)?/");
        static readonly object sendGate = new object();
        public static int SendPending()
        {
            int n = 0;
            lock (sendGate)
            try
            {
                var url = Relay; if (!RelayOk(url) || !Directory.Exists(Outbox)) return 0;
                foreach (var f in Directory.GetFiles(Outbox, "*.json").OrderBy(x => x))
                {
                    if (!File.Exists(f) || !On && !IsUser(f)) continue;   // (automatic ones only while reports are on; the person's own always)
                    if (Capped(f)) continue;
                    // (a report the relay answers but does not take, refused or over its day's limit, never holds up those behind it)
                    try { Post(url, f); n++; }
                    catch (WebException e) when (e.Response is HttpWebResponse) { U.Log(Path.Combine(Dir, "reports-log.txt"), $"{DateTime.Now:s} not sent (kept in the outbox) {Path.GetFileName(f)}: {e.Message}"); }
                    catch (InvalidDataException) { }   // (refused for good: Post logged it)
                }
            }
            catch (Exception e) { U.Log(Path.Combine(Dir, "reports-log.txt"), $"{DateTime.Now:s} not sent (kept in the outbox): {e.Message}"); }
            return n;
        }
        // Sends one outbox file now. The issue's number (-1: sent, no number in the answer), or 0 when it waits: why says why.
        public static int SendNow(string file, out string why)
        {
            why = "";
            lock (sendGate)
            try
            {
                if (!RelayOk(Relay)) { why = "no relay is set"; return 0; }
                if (Capped(file)) { why = $"{MaxPerDay} automatic reports went out today already"; return 0; }
                var m = Regex.Match(Post(Relay, file), "\"issue\"\\s*:\\s*(\\d+)");
                return m.Success ? int.Parse(m.Groups[1].Value) : -1;
            }
            catch (Exception e) { why = e.Message; U.Log(Path.Combine(Dir, "reports-log.txt"), $"{DateTime.Now:s} not sent (kept in the outbox): {e.Message}"); return 0; }
        }
        // Posts one outbox file and moves it to sent. The relay's answer; throws when it could not be sent (InvalidDataException: the
        // relay refuses it as it is, and would every time: it is moved to refused).
        static string Post(string url, string f)
        {
            var body = Encoding.UTF8.GetBytes(U.Read(f));
            var req = (HttpWebRequest)WebRequest.Create(url); req.Method = "POST"; req.ContentType = "application/json"; req.UserAgent = "Leonida-Test-Lab/" + Report.Version; req.Timeout = 15000;
            if (req.RequestUri.IsLoopback) req.Proxy = null;
            using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
            string answer;
            try { using (var resp = (HttpWebResponse)req.GetResponse()) using (var rd = new StreamReader(resp.GetResponseStream())) answer = rd.ReadToEnd(); }
            catch (WebException e) when (e.Response is HttpWebResponse no && ((int)no.StatusCode == 400 || (int)no.StatusCode == 413))
            {
                string why; using (var rd = new StreamReader(((HttpWebResponse)e.Response).GetResponseStream())) why = Crash.One(rd.ReadToEnd(), 200);
                Directory.CreateDirectory(Refused); File.Move(f, Path.Combine(Refused, Path.GetFileName(f)), true);
                U.Log(Path.Combine(Dir, "reports-log.txt"), $"{DateTime.Now:s} refused {Path.GetFileName(f)}: {why}"); throw new InvalidDataException("the relay refused it: " + why);
            }
            Directory.CreateDirectory(Sent); var to = Path.Combine(Sent, Path.GetFileName(f)); if (File.Exists(to)) File.Delete(to); File.Move(f, to); File.SetLastWriteTime(to, DateTime.Now);
            U.Log(Path.Combine(Dir, "reports-log.txt"), $"{DateTime.Now:s} sent {Path.GetFileName(f)}: {(answer.Length > 200 ? answer.Substring(0, 200) : answer)}");
            return answer;
        }

        // ---------------- a bug or request the person writes ----------------
        public const int TitleMax = 120, MessageMax = 4000, LogMax = 20000, BytesMax = 60 * 1024, LogsMax = 12;   // (the relay takes 64 KB in all)
        static bool IsUser(string file) => Path.GetFileName(file).StartsWith("user-");
        // Recent logs, scrubbed, the newest part of each: all about the graphics card (CardReport), the Lab's events and window errors, the build's last Play session
        // (its settings check and the end of the game's log), the end of the last benchmark's game log, the start-up self-test, the PC's state, the last buttons pressed.
        public static List<KeyValuePair<string, string>> RecentLogs(string build, string clicks, string about = null)
        {
            // (about: the one test the report is of. Its own files go in, instead of the last test's and the last Play's)
            var o = new List<KeyValuePair<string, string>>();
            void add(string name, IEnumerable<string> lines) => Add(o, name, lines);
            add(CardReport.Name, CardReport.Lines()); add(ReportState.Name, ReportState.Lines());
            try
            {
                if (about != null) add("The test this is about", ReportState.OfTest(about));
                add("Lab events (last 40 lines)", U.Tail(Lab.R("runner-events.txt"), 40));
                add("Lab errors and tests not counted", U.Tail(Lab.R("runner-errors.txt"), 30).Concat(new[] { "", "Tests not counted:" }).Concat(U.Tail(Lab.R("rejected-runs.txt"), 15)).Concat(new[] { "", "Errors the Lab went on after:" }).Concat(U.Tail(Lab.R("skipped-errors.txt"), 20)).Concat(new[] { "", "Window errors and freezes:" }).Concat(U.Tail(Lab.R("window-errors.txt"), 20)).Concat(U.Tail(Lab.R("window-freezes.txt"), 12)));   // (in one part: the relay takes twelve)
                add(StoppedName, ToolLogs().Concat(ReportState.OwnCrashLog()));
                var play = Lab.R("play");
                var last = about != null || string.IsNullOrEmpty(build) || !Directory.Exists(play) ? null : Directory.GetDirectories(play, build + "-*").Where(d => Regex.IsMatch(Path.GetFileName(d).Substring(build.Length), @"^-\d{8}-\d{6}$")).OrderByDescending(Directory.GetLastWriteTime).FirstOrDefault();   // (its own sessions: "vodka-*" is vodka-0.9.0's folder too)
                if (last != null)
                {
                    var with = U.Lines(Path.Combine(last, "settings.txt"));
                    add("Last Play: crash record", Without(with, U.Lines(Path.Combine(last, "crash.txt"))));
                    o.AddRange(LedUp("Last Play: " + LedUpName.ToLowerInvariant(), last, build, null, with, null, last + ".log"));
                    add("Last Play: settings the game was started with, and the settings check", with.Select(Setting).Append("").Concat(Without(with, U.Lines(Path.Combine(last, "settings-check.json")))));
                    add("Last Play: end of the game's log (60 lines)", Without(with, U.Tail(last + ".log", 60)));
                }
                // (the game's own log of the last benchmark, whatever became of it: what it printed, then its error stream)
                var test = new DirectoryInfo(Lab.Results).EnumerateFiles("*-ztrx.*").Where(f => (f.Extension == ".log" || f.Extension == ".err") && (about == null || Path.GetFileNameWithoutExtension(f.Name) == about + "-ztrx")).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
                if (test != null)
                {
                    var label = Path.GetFileNameWithoutExtension(test.Name); label = label.Substring(0, label.Length - "-ztrx".Length);
                    var with = AskedOf(label); var kept = Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label)); var record = Without(with, U.Lines(Lab.R(label + "-crash.txt"))).ToList();
                    // (its crash record in one part with it: the relay takes twelve)
                    o.AddRange(LedUp("Last benchmark: " + LedUpName.ToLowerInvariant() + (record.Count > 0 ? ", and the crash record" : ""), kept, Report.BuildName(label), null, with, null, Lab.R(label + "-ztrx.log"), Lab.R(label + "-ztrx.err")).Select(l => new KeyValuePair<string, string>(l.Key, (l.Value + "\n\n" + Scrub(string.Join("\n", record))).Trim())));
                    add("Last benchmark: settings the game was started with, and the settings check", with.Select(Setting).Append("").Concat(Without(with, U.Lines(Path.Combine(kept, "settings-check.json")))));
                    add("Last benchmark: end of the game's log (60 lines)", new[] { "Test: " + label }.Concat(Without(with, U.Tail(Lab.R(label + "-ztrx.log"), 30).Concat(U.Tail(Lab.R(label + "-ztrx.err"), 30)))));
                }
                add("Start-up self-test, PC state and last buttons pressed", U.Lines(Lab.R("startup-check.txt")).Concat(U.Tail(Lab.R("pc-state.txt"), 1)).Concat(ReportExtras.Pc()).Append("").Append(clicks));
            }
            catch (Exception e) { Diagnostics.Log("bug report logs", e); }
            return o;
        }
        // The build that was really used last, played or tested, and its program: what the person's own report is about. Not the
        // one picked in the window, which may never have run. Null when there is none.
        public static (string Build, string Exe, bool Played) LastUsed()
        {
            try
            {
                FileInfo newest(string dir, string what, SearchOption deep) => !Directory.Exists(dir) ? null : new DirectoryInfo(dir).EnumerateFiles(what, deep).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault(f => what != "*.log" || Regex.IsMatch(f.Name, @"-\d{8}-\d{6}\.log$"));
                var play = newest(Lab.R("play"), "*.log", SearchOption.TopDirectoryOnly); var run = newest(Lab.Export, "run.json", SearchOption.AllDirectories);
                if (play != null && (run == null || play.LastWriteTimeUtc >= run.LastWriteTimeUtc))
                {
                    string exe = null; using (var fs = new FileStream(play.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var rd = new StreamReader(fs)) { rd.ReadLine(); var l = rd.ReadLine() ?? ""; if (l.StartsWith("Program: ")) exe = l.Substring(9).Trim(); }
                    // (the program and its arguments on one line: the longest start of it that is a file)
                    while (!string.IsNullOrEmpty(exe) && !File.Exists(exe)) { int i = exe.LastIndexOf(' '); exe = i < 0 ? null : exe.Substring(0, i); }
                    return (Regex.Replace(play.Name, @"-\d{8}-\d{6}\.log$", ""), exe, true);
                }
                // (a run's "build" is its results folder, the test's name; the build it ran is "benchmark_build")
                if (run != null) { var r = Json.Parse(U.Read(run.FullName)); return (UsedBuild(r), Json.S(r, "exe"), false); }
            }
            catch (Exception e) { Diagnostics.Log("bug report build", e); }
            return (null, null, false);
        }
        internal static string UsedBuild(object run) => BuildProgram.NameOf(run);
        // Letters outside English take 2 to 4 bytes and quotes two: the longest log gives up its oldest part, bit by bit, until the relay takes the report.
        static Dictionary<string, object> Fit(Dictionary<string, object> r)
        {
            bool Over() => Encoding.UTF8.GetByteCount(Json.Write(r)) > BytesMax; string Of(object l) => Json.S(l, "text") ?? ""; bool Whole(string name) => name == CardReport.Name || name == ReportState.Name || name == StoppedName || name.Contains(LedUpName, StringComparison.OrdinalIgnoreCase);
            var logs = Json.L(r, "logs").Cast<Dictionary<string, object>>().ToList();
            // (the settings, asked for one by one in what led up to it too, count double: they go first)
            while (Over() && logs.Where(x => !Whole(Json.S(x, "name") ?? "") && Of(x).Length > 200).OrderByDescending(x => Of(x).Length * ((Json.S(x, "name") ?? "").Contains(": settings") ? 2 : 1)).FirstOrDefault() is { } l)
                l["text"] = "…" + Of(l).Substring(Math.Max(100, Of(l).Length / 10));
            // (still too big: the others give up their end, the longest first; what they begin with says most)
            while (Over() && logs.OrderByDescending(x => Of(x).Length).FirstOrDefault() is { } big && Of(big).Length > 200) big["text"] = Of(big).Substring(0, Of(big).Length - Math.Max(100, Of(big).Length / 10)).TrimEnd('…') + "…";
            return r;
        }
        public static Dictionary<string, object> MakeUser(bool bug, string title, string message, string build, string exe, List<KeyValuePair<string, string>> logs)
        {
            var r = Make(bug ? "user-bug" : "user-request", Cut(title, TitleMax), build, exe, "", "", null); if (Report.Preview) title = Updates.Mine + ": " + title;
            r["title"] = Say(Cut(title, TitleMax), TitleMax); r["message"] = Say(Cut(message, MessageMax), MessageMax);
            var kept = (logs ?? new List<KeyValuePair<string, string>>()).Take(LogsMax).Select(l => (object)new Dictionary<string, object> { ["name"] = l.Key, ["text"] = Scrub(l.Value) }).ToList(); r["logs"] = kept;
            r["fingerprint"] = Hash(Guid.NewGuid().ToString());   // (each its own issue: never merged with another)
            return Fit(r);
        }
        static string Cut(string s, int max) { s = (s ?? "").Trim(); return s.Length > max ? s.Substring(0, max) : s; }
        // The outbox file (user-*.json), or null. Whatever automatic reports are set to: pressing Send is the consent.
        public static string QueueUser(Dictionary<string, object> r)
        {
            try
            {
                var f = Path.Combine(Outbox, $"user-{Json.S(r, "fingerprint")}-{DateTime.Now:yyyyMMdd-HHmmss}.json"); U.Write(f, Json.Write(r));
                U.Log(Path.Combine(Dir, "reports-log.txt"), $"{DateTime.Now:s} queued {Path.GetFileName(f)}: {Json.S(r, "kind")} {Json.S(r, "title")}");
                return f;
            }
            catch (Exception e) { Diagnostics.Log("bug report", e); return null; }
        }

        // Whether a report of this build went by itself (or waits to go) since then.
        internal static bool WentByItself(string build, DateTime since)
        {
            try { return new[] { Outbox, Sent }.Where(Directory.Exists).SelectMany(d => new DirectoryInfo(d).EnumerateFiles("*.json")).Any(f => !IsUser(f.Name) && f.LastWriteTime >= since && Json.S(Json.Parse(U.Read(f.FullName)), "build") is { } b && string.Equals(b, Say(build, 120), StringComparison.OrdinalIgnoreCase)); }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); return false; }
        }

        // A copy of a preview's report that could not be sent, as text to hand over: the file, or null.
        public static string SaveForHand(Dictionary<string, object> r)
        {
            try
            {
                var o = new StringBuilder(); void Line(string s) => o.Append(s).Append("\r\n");
                Line(Json.S(r, "title")); Line(""); Line(Json.S(r, "message")); Line("");
                foreach (var kv in r) if (kv.Value is string s && s != "" && !new[] { "title", "message", "check", "fingerprint", "lab_id", "build" }.Contains(kv.Key)) Line(kv.Key.Replace('_', ' ') + ": " + s);
                foreach (var l in Json.L(r, "logs")) { Line(""); Line("=== " + Json.S(l, "name") + " ==="); Line((Json.S(l, "text") ?? "").Replace("\r", "").Replace("\n", "\r\n")); }
                var f = Path.Combine(Lab.Root, "Bug reports not sent", $"bug report {DateTime.Now:yyyy-MM-dd HH.mm.ss}.txt"); U.Write(f, o.ToString()); return f;
            }
            catch (Exception e) { Diagnostics.Log("bug report", e); return null; }
        }

        // ---------------- what GitHub knows ----------------
        public class Issue { public int Number; public string Title, State, Body, FixedIn; public bool NotFixed; public List<string> Labels = new List<string>(); }
        static string IssuesFile => Path.Combine(Dir, "issues.json");
        // The cached list (read from GitHub at most every 6 hours, by Refresh). Never touches the network.
        static List<Issue> issues; static DateTime issuesAt;
        public static List<Issue> Issues()
        {
            try { var t = File.Exists(IssuesFile) ? File.GetLastWriteTimeUtc(IssuesFile) : DateTime.MinValue; if (issues == null || t != issuesAt) { issues = Parse(U.Read(IssuesFile)); issuesAt = t; } return issues; } catch { return new List<Issue>(); }
        }
        public static List<Issue> Parse(string json)
        {
            var o = new List<Issue>(); if (string.IsNullOrWhiteSpace(json)) return o;
            foreach (var i in Json.Parse(json) as List<object> ?? new List<object>())
            {
                if (Json.At(i, "pull_request") != null) continue;
                var it = new Issue { Number = (int)(Json.N(i, "number") ?? 0), Title = Json.S(i, "title") ?? "", State = Json.S(i, "state") ?? "", NotFixed = Json.S(i, "state_reason") is "not_planned" or "duplicate", Body = Json.S(i, "body") ?? "" };
                foreach (var l in Json.L(i, "labels")) { var n = Json.S(l, "name"); if (n != null) it.Labels.Add(n); }
                it.FixedIn = it.Labels.Select(l => Regex.Match(l, @"^fixed-in-(.+)$")).FirstOrDefault(m => m.Success)?.Groups[1].Value ?? Json.S(Json.At(i, "milestone"), "title");
                o.Add(it);
            }
            return o;
        }
        // Reads the issues from GitHub's public API (no token) when the cache is older than 6 hours. Off the window's thread only.
        public static void Refresh()
        {
            try
            {
                if (!On && !Directory.Exists(Sent)) return;   // (reports are off and none was ever sent: nothing to look up)
                if (File.Exists(IssuesFile) && Lab.Get("IssuesReadBy", "") == Report.Version && (DateTime.Now - File.GetLastWriteTime(IssuesFile)).TotalHours < 6) return;
                // (100 a page: this PC's own can be on a later one)
                var pages = new List<string>(); for (int page = 1; page <= 10; page++) { var one = Net.Get($"https://api.github.com/repos/{Repo}/issues?labels=auto-report&state=all&per_page=100&page={page}").Trim(); if (Parse(one).Count == 0) break; pages.Add(one.Substring(1, one.Length - 2)); }
                var json = "[" + string.Join(",", pages) + "]";
                Parse(json); U.Write(IssuesFile, json); if (Lab.Get("IssuesReadBy", "") != Report.Version) Lab.Set("IssuesReadBy", Report.Version);   // (read anew right after an update: what it fixed is told then)
            }
            catch { try { if (File.Exists(IssuesFile)) File.SetLastWriteTime(IssuesFile, DateTime.Now.AddHours(-5)); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }   // (offline: try again in an hour)
        }
        // The version whose patch notes name this issue, as "(#75)"; null: none does.
        internal static string FixedByNotes(string notes, int number)
        {
            string version = null;
            foreach (var l in (notes ?? "").Split('\n')) { var head = Regex.Match(l, @"^## v?(\d+(\.\d+)+)"); if (head.Success) version = head.Groups[1].Value; else if (version != null && Regex.IsMatch(l, $@"#{number}(?!\d)")) return version; }
            return null;
        }
        static string Notes() => U.Read(Path.Combine(AppContext.BaseDirectory, "CHANGELOG.md"));
        // What to say of a reported problem that is fixed (FixedNews).
        internal static (string Head, string Text) FixedWords(Issue i) => i.FixedIn == null ? ("A problem you reported is fixed", i.Title)
            : Later(i.FixedIn) ? ($"A problem you reported is fixed in {i.FixedIn}", i.Title + ". Update the Lab to get it") : ($"{i.FixedIn} should fix a problem you reported", i.Title + ". Try it again");
        static bool Later(string version) => Version.TryParse(version, out var v) && Version.TryParse(Report.Version, out var mine) && v > mine;
        // This PC's sent reports whose issue is closed as fixed, with the version that fixes it (its label, or the patch notes; null: not known). Each is told
        // once (FixedTold in Settings.txt), and one fixed in a version this Lab isn't yet, once more after that update ("75>": told of only so far).
        public static List<Issue> FixedNews() => FixedNews(Notes());
        internal static List<Issue> FixedNews(string notes)
        {
            var o = new List<Issue>();
            try
            {
                var mine = Directory.Exists(Sent) ? Directory.GetFiles(Sent, "*.json").Select(f => Path.GetFileName(f).Split('-')[IsUser(f) ? 1 : 0]).Distinct().ToList() : new List<string>();
                var told = Lab.Get("FixedTold", "").Split(',').ToList();
                foreach (var i in Issues().Where(x => x.State == "closed" && !x.NotFixed && !told.Contains(x.Number.ToString())))
                {
                    if (!mine.Any(fp => i.Body.Contains(fp))) continue; i.FixedIn = i.FixedIn ?? FixedByNotes(notes, i.Number);
                    var mark = i.Number + (i.FixedIn != null && Later(i.FixedIn) ? ">" : ""); if (told.Contains(mark)) continue; told.Remove(i.Number + ">"); told.Add(mark); o.Add(i);
                }
                if (o.Count > 0) Lab.Set("FixedTold", string.Join(",", told.Where(x => x != "").Distinct()));
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return o;
        }
        // An open issue labelled build-bug about this build (its name in the title), or null.
        public static Issue BuildBug(string build, List<Issue> issues) => string.IsNullOrEmpty(build) ? null : issues.FirstOrDefault(i => i.State == "open" && i.Labels.Contains("build-bug") && Regex.IsMatch(i.Title, @"(^|[\s\[(])" + Regex.Escape(build) + @"($|[\s\]):,])", RegexOptions.IgnoreCase));
        // A sample, for the first time reports are turned on (what a report holds).
        public static string Sample()
        {
            var r = Make("crash", "crash: the graphics card dropped the game", "example-1.0.0", null, "", "the graphics card dropped the game (device removed): the build sent the card something it refused, or the driver was reset", new[] { "exit code: 0x887a0005 (-2005270523)" }, "(your note, if you add one)");
            string hw(string k) { try { return Os.Pc.Hardware().TryGetValue(k, out var v) ? Convert.ToString(v) : null; } catch (NotOnThisSystem) { return null; } }
            r["cpu"] = Say(hw("cpu"), 200); r["ram"] = hw("ram_gb") + " GB";
            var o = new List<KeyValuePair<string, string>>();
            Add(o, LedUpName, new[] { "How far it got:", "  reached: in the world", "  last seen 95 s after its start: in game", "", "Asked for, and what the game's log says:", "  Upscaler: VICTORY_UPSCALER_MODE=quality: applied", "", "First errors in the whole log:", "  line 812: ERROR gpu: a texture could not be made", "", "The last 30 seconds (each reading counted back from its own end):", "      before   fps   game RAM   free RAM  video memory    card   busy    MHz", "         3 s    52    9.8 GB    6.1 GB       11.0 GB   71 °C    98%   2610", "         0 s     4    9.8 GB    6.0 GB       11.2 GB   72 °C    98%   2595", "", "The last time this build worked here:", "  Play, started 2026-12-20T20:15:00", "  graphics driver: 32.0.16.1690, now 32.0.16.1714", "", "The PC:", "  free on the drive of the game: 84.2 GB", "  the game's drive: SSD, NVMe", "  overlays and recorders open now: Discord" });
            Add(o, "Crash record", new[] { "crash record of example-1.0.0", "likely cause: the graphics card dropped the game (device removed)", "exit code: 0x887a0005 (-2005270523)", "card at the end: 98% busy, the game held 11200 MB of video memory" });
            Add(o, "Settings the game was started with", new[] { "VICTORY_UPSCALER_MODE=quality", "VICTORY_FRAME_GENERATION=off" });
            Add(o, "End of the game's log (60 lines)", new[] { "INFO dlss: made render=1485x835 output=2560x1440", "ERROR gpu: DXGI_ERROR_DEVICE_REMOVED" });
            r["logs"] = AsSent(o); return Json.Write(r);
        }
    }
}
