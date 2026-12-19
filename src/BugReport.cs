// Automatic bug reports (opt-in: Settings > Send bug reports, off by default).
//   What triggers one: the settings check says a setting didn't apply, the game crashed or froze, the Lab itself erred.
//   Make     builds the report (scrubbed: no user name, PC name, folders, network addresses or emails)
//   Queue    puts it in Results\Internal\reports\outbox (one per fingerprint; it waits there while offline)
//   SendPending  posts the outbox to the relay (ReportRelay in Settings.txt; empty: reports stay in the outbox), at most
//            MaxPerDay a day; a sent report moves to reports\sent
//   Issues   the public GitHub issues labelled auto-report (read without a token, cached, never on the window's thread):
//            which of this PC's reports were fixed, and which builds have a confirmed build bug (label build-bug)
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
        public const int MaxPerDay = 5;
        public const string Repo = "SuperPlasmaPanda/Leonida-Test-Lab";
        public static bool On => Lab.Get("SendBugReports", "0") == "1";
        public static string Relay => Lab.Get("ReportRelay", "");
        static string Dir => Lab.R("reports");
        public static string Outbox => Path.Combine(Dir, "outbox");
        public static string Sent => Path.Combine(Dir, "sent");
        static readonly object gate = new object();

        // ---------------- the scrubber (pure; the self test and the regression tests check it) ----------------
        static readonly Regex winPath = new Regex(@"(?:\b[A-Za-z]:|\\\\[^\\\s""']+)[\\/][^\s""'<>|,;:()\[\]]*(?:(?:[ ][^\s""'<>|,;()\[\]\\/:=]+)+[\\/][^\s""'<>|,;:()\[\]]*)*", RegexOptions.Compiled);
        static readonly Regex unixHome = new Regex(@"/(?:Users|home)/[^\s""'/]+[^\s""']*", RegexOptions.Compiled);
        static readonly Regex email = new Regex(@"\b[\w.+-]+@[\w-]+(\.[\w-]+)+\b", RegexOptions.Compiled);
        static readonly Regex ipv4 = new Regex(@"(?<![\w.])(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)(?![\w.])", RegexOptions.Compiled);
        static readonly Regex ipv6 = new Regex(@"(?<![\w:])(?:[0-9a-fA-F]{1,4}:){3,7}[0-9a-fA-F]{1,4}(?![\w:])|(?<![\w:])(?:[0-9a-fA-F]{1,4}:){1,6}:(?:[0-9a-fA-F]{1,4})?(?![\w:])", RegexOptions.Compiled);
        static readonly Regex mac = new Regex(@"\b(?:[0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}\b", RegexOptions.Compiled);
        static readonly Regex sid = new Regex(@"\bS-1-\d+(-\d+){2,}\b", RegexOptions.Compiled);
        static readonly Regex keepName = new Regex(@"^[\w.+-]{1,60}\.(dll|exe|ini|log|txt|json|cmd|bat|ps1|pdb|sys|toml|cfg|csv)$", RegexOptions.IgnoreCase);
        // A path keeps only its file name when that is a plain file name (_nvngx.dll); a folder, a save or a picture is <path>.
        static string PathOut(string p) { var n = Regex.Split(p.TrimEnd('\\', '/', '.'), @"[\\/]").Last(); return keepName.IsMatch(n) && !Regex.IsMatch(n, @"\.(sav|jpg|png)$", RegexOptions.IgnoreCase) ? "<path>\\" + n : "<path>"; }
        public static string Scrub(string s, string user = null, string pc = null)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            user = user ?? Environment.UserName; pc = pc ?? Environment.MachineName;
            s = winPath.Replace(s, m => PathOut(m.Value)); s = unixHome.Replace(s, "<path>");
            s = email.Replace(s, "<email>"); s = mac.Replace(s, "<mac>"); s = ipv6.Replace(s, "<ip>"); s = ipv4.Replace(s, "<ip>"); s = sid.Replace(s, "<sid>");
            foreach (var w in new[] { user, pc }.Where(w => !string.IsNullOrEmpty(w) && w.Length >= 3).OrderByDescending(w => w.Length))
                s = Regex.Replace(s, Regex.Escape(w), w == user ? "<user>" : "<pc>", RegexOptions.IgnoreCase);
            return s;
        }
        static object ScrubAll(object o) => o is string s ? Scrub(s) : o is Dictionary<string, object> d ? d.ToDictionary(k => k.Key, k => ScrubAll(k.Value)) : o is IEnumerable<object> l ? (object)l.Select(ScrubAll).ToList() : o;

        // ---------------- making a report ----------------
        static string Hash(string s) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-", "").Substring(0, 16).ToLowerInvariant(); }
        // The same bug on another PC gets the same fingerprint: Lab version + check + build name and version.
        public static string Fingerprint(string labVersion, string check, string build) => Hash(labVersion + "|" + check + "|" + (build ?? ""));
        // A random id of this Lab (not of the person or the PC), so the relay can count how many PCs saw a bug.
        static string LabId() { var id = Lab.Get("ReportLabId", ""); if (id == "") { id = Guid.NewGuid().ToString("N").Substring(0, 16); try { Lab.Set("ReportLabId", id); } catch { } } return id; }

        public static Dictionary<string, object> Make(string kind, string check, string build, string exe, string asked, string logSays, IEnumerable<string> proof, string note = null)
        {
            var h = new Dictionary<string, object>(); try { h = Report.Hardware(); } catch { }
            object hw(string k) => h.TryGetValue(k, out var v) ? Convert.ToString(v) : null;
            var p = U.Pretty(build ?? "");
            var r = new Dictionary<string, object>
            {
                ["schema"] = 1, ["kind"] = kind, ["created"] = DateTime.UtcNow.ToString("s") + "Z", ["lab_version"] = Report.Version, ["lab_id"] = LabId(),
                ["build"] = build, ["build_name"] = p[0], ["build_version"] = p[1], ["build_fingerprint"] = BuildPrint.Of(exe),
                ["check"] = check, ["asked"] = asked, ["log_says"] = logSays, ["proof"] = (proof ?? new string[0]).Take(5).Select(x => (object)(x.Length > 300 ? x.Substring(0, 300) + "…" : x)).ToList(),
                ["gpu"] = hw("gpu"), ["driver"] = hw("gpu_driver"), ["windows"] = hw("windows"), ["self_test"] = StartupCheck.Last(), ["note"] = note ?? "",
            };
            r["fingerprint"] = Fingerprint(Report.Version, check, build);
            return (Dictionary<string, object>)ScrubAll(r);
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
                    if (new[] { Outbox, Sent }.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, fp + "-*.json")).Any()) return null;
                    var f = Path.Combine(Outbox, $"{fp}-{DateTime.Now:yyyyMMdd-HHmmss}.json"); U.Write(f, Json.Write(r));
                    U.Log(Path.Combine(Dir, "reports-log.txt"), $"{DateTime.Now:s} queued {Path.GetFileName(f)}: {Json.S(r, "kind")} {Json.S(r, "check")} ({Json.S(r, "build")})");
                    System.Threading.Tasks.Task.Run(() => SendPending());
                    return f;
                }
            }
            catch (Exception e) { Diagnostics.Log("bug report", e); return null; }
        }
        // Triggers. Each is a no-op while reports are off.
        public static void FromCheck(SettingsCheck.Result c, string build, string exe)
        {
            if (!On || c == null || c.Ok != false) return;
            foreach (var i in c.Items.Where(x => x.Ok == false))
                Queue(Make("settings", i.Name, build, exe, string.Join(", ", i.Asked), i.Said, i.Proof));
        }
        public static void FromCrash(string crashFile, string build, string exe)
        {
            if (!On || !File.Exists(crashFile)) return;
            var lines = U.Lines(crashFile); var cause = lines.FirstOrDefault(l => l.StartsWith("likely cause: "))?.Substring(14) ?? "unknown";
            Queue(Make("crash", "crash: " + Regex.Replace(cause, @"\(.*", "").Trim(), build, exe, "", cause, lines.Skip(2).Take(5)));
        }
        public static void FromLabError(string what)
        {
            if (!On || string.IsNullOrEmpty(what)) return;
            var first = what.Split('\n')[0].Trim(); var at = Regex.Matches(what, @"at Ltl\.[\w.<>`]+").Cast<Match>().Select(m => m.Value).FirstOrDefault() ?? "";
            Queue(Make("lab-error", "lab error: " + Regex.Replace(first, @"\d+", "#") + (at != "" ? " " + at : ""), null, null, "", first, what.Split('\n').Take(6).Select(l => l.Trim())));
        }

        // ---------------- sending ----------------
        public static int SentToday() { try { return Directory.Exists(Sent) ? Directory.GetFiles(Sent, "*.json").Count(f => File.GetLastWriteTime(f).Date == DateTime.Today) : 0; } catch { return 0; } }
        // Posts what waits in the outbox. Returns how many were sent.
        // (https only; plain http only to this PC itself, for a relay tested locally)
        public static bool RelayOk(string url) => url.StartsWith("https://") || Regex.IsMatch(url, @"^http://(127\.0\.0\.1|localhost)(:\d+)?/");
        static readonly object sendGate = new object();
        public static int SendPending()
        {
            int n = 0;
            lock (sendGate)
            try
            {
                var url = Relay; if (!On || !RelayOk(url) || !Directory.Exists(Outbox)) return 0;
                foreach (var f in Directory.GetFiles(Outbox, "*.json").OrderBy(x => x))
                {
                    if (SentToday() >= MaxPerDay) break;
                    if (!File.Exists(f)) continue;
                    var body = Encoding.UTF8.GetBytes(U.Read(f));
                    var req = (HttpWebRequest)WebRequest.Create(url); req.Method = "POST"; req.ContentType = "application/json"; req.UserAgent = "Leonida-Test-Lab/" + Report.Version; req.Timeout = 15000;
                    using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
                    string answer; using (var resp = (HttpWebResponse)req.GetResponse()) using (var rd = new StreamReader(resp.GetResponseStream())) answer = rd.ReadToEnd();
                    Directory.CreateDirectory(Sent); var to = Path.Combine(Sent, Path.GetFileName(f)); if (File.Exists(to)) File.Delete(to); File.Move(f, to); File.SetLastWriteTime(to, DateTime.Now); n++;
                    U.Log(Path.Combine(Dir, "reports-log.txt"), $"{DateTime.Now:s} sent {Path.GetFileName(f)}: {(answer.Length > 200 ? answer.Substring(0, 200) : answer)}");
                }
            }
            catch (Exception e) { U.Log(Path.Combine(Dir, "reports-log.txt"), $"{DateTime.Now:s} not sent (kept in the outbox): {e.Message}"); }
            return n;
        }

        // ---------------- what GitHub knows ----------------
        public class Issue { public int Number; public string Title, State, Body, FixedIn; public List<string> Labels = new List<string>(); }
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
                var it = new Issue { Number = (int)(Json.N(i, "number") ?? 0), Title = Json.S(i, "title") ?? "", State = Json.S(i, "state") ?? "", Body = Json.S(i, "body") ?? "" };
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
                if (File.Exists(IssuesFile) && (DateTime.Now - File.GetLastWriteTime(IssuesFile)).TotalHours < 6) return;
                var json = Net.Get($"https://api.github.com/repos/{Repo}/issues?labels=auto-report&state=all&per_page=100");
                Parse(json); U.Write(IssuesFile, json);
            }
            catch { try { if (File.Exists(IssuesFile)) File.SetLastWriteTime(IssuesFile, DateTime.Now.AddHours(-5)); } catch { } }   // (offline: try again in an hour)
        }
        // This PC's sent reports whose issue is closed: (issue, fixed-in or null). Each is told once (FixedTold in Settings.txt).
        public static List<Issue> FixedNews()
        {
            var o = new List<Issue>();
            try
            {
                var mine = Directory.Exists(Sent) ? Directory.GetFiles(Sent, "*.json").Select(f => Path.GetFileName(f).Split('-')[0]).Distinct().ToList() : new List<string>();
                var told = Lab.Get("FixedTold", "").Split(',').ToList();
                foreach (var i in Issues().Where(x => x.State == "closed" && !told.Contains(x.Number.ToString())))
                    if (mine.Any(fp => i.Body.Contains(fp))) o.Add(i);
                if (o.Count > 0) Lab.Set("FixedTold", string.Join(",", told.Concat(o.Select(x => x.Number.ToString())).Where(x => x != "").Distinct()));
            }
            catch { }
            return o;
        }
        // An open issue labelled build-bug about this build (its name in the title), or null.
        public static Issue BuildBug(string build, List<Issue> issues) => string.IsNullOrEmpty(build) ? null : issues.FirstOrDefault(i => i.State == "open" && i.Labels.Contains("build-bug") && Regex.IsMatch(i.Title, @"(^|[\s\[(])" + Regex.Escape(build) + @"($|[\s\]):,])", RegexOptions.IgnoreCase));
        // A sample, for the first time reports are turned on (what a report holds).
        public static string Sample() => Json.Write(Make("settings", "DLSS mode", "example-1.0.0", null, "VICTORY_UPSCALER_MODE=quality", "draws at ×0.580 of the shown size: mode balanced", new[] { "INFO dlss: made render=1485x835 output=2560x1440" }, "(your note, if you add one)"));
    }
}
