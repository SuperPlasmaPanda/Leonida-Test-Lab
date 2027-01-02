// Downloading, building, and preparing builds (see RunnerSteps.cs).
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
        // ---------------- building ----------------
        // Why the compiler gave up, in its own words: its first error, not the "could not compile" that follows from it. Null: it named none.
        internal static string CompilerSays(IEnumerable<string> log)
        {
            var errors = log.Select(l => l.Trim()).Where(l => Regex.IsMatch(l, @"^error(\[E\d+\])?:|^cargo not found$|: fatal error ")).ToList();
            var said = errors.FirstOrDefault(l => !Regex.IsMatch(l, "could not compile|aborting due to")) ?? errors.FirstOrDefault(); if (said == null) return null;
            // (a build script that failed says why further down, below its "panicked at" line)
            var all = log.Select(l => l.Trim()).Where(l => l != "").ToList(); int at = all.FindIndex(l => l.Contains(" panicked at "));
            if (said.Contains("failed to run custom build command"))
            {
                var why = all.FirstOrDefault(l => l.Contains(": fatal error ")) ?? all.FirstOrDefault(l => l.Contains("program not found") || l.Contains("failed to find tool")) ?? (at >= 0 ? string.Join(" ", all.Skip(at + 1).Take(2)) : null);
                if (why != null) said = Regex.Replace(said, @"^.*for `(\S+).*$", "$1's build script failed: ") + why;
            }
            said = U.NoUserFolder(Regex.Replace(said, @"^error(\[E\d+\])?:\s*", "")); return said.Length > 200 ? said.Substring(0, 200) + "..." : said;
        }
        // A warm-up that had nothing to do yet, by its own words: the build lists its shaders while it is played for the first time.
        internal static bool PlayFirst(string said) => Regex.IsMatch(said ?? "", @"nothing to (make|do|compile|warm up) yet\b.*\b(play|run|start)\b", RegexOptions.IgnoreCase);
        // A warm-up that ended as if all was well and still says that shaders are missing (Bloody on a full disk: "what is compiled cannot
        // be written: is the disk full?", "not every pipeline is compiled: 74827 of 111476"); null: nothing of the kind. A handful that a
        // build can't make is no failure.
        internal static string NotAllMade(string said)
        {
            said ??= ""; bool full = Regex.IsMatch(said, @"\b(is the disk full|disk is full|no space left|not enough (disk )?space)\b", RegexOptions.IgnoreCase);
            var m = Regex.Matches(said, @"\bnot (?:every|all)\b[^\r\n]*?(\d[\d,]*) of (\d[\d,]*)", RegexOptions.IgnoreCase).LastOrDefault();
            long N(int g) => long.TryParse(m.Groups[g].Value.Replace(",", ""), out var n) ? n : 0;
            bool few = m != null && N(1) < N(2) * 0.99; if (!full && !few) return null;
            return (full ? "The disk is full" : "Not all were made") + (few ? $": {N(1):N0} of {N(2):N0} shaders are made" : ": not all shaders could be kept") + (full ? ". Free up space and warm up again" : ". Warm up again to go on");
        }
        static int Cargo(string args, string tree, string targetDir, string log, Run r)
        {
            if (!File.Exists(Toolchain.Cargo)) { U.Write(log, "cargo not found"); return 1; }
            var psi = new ProcessStartInfo(Toolchain.Cargo, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = tree };
            if (targetDir != null) psi.EnvironmentVariables["CARGO_TARGET_DIR"] = targetDir;
            var sb = new StringBuilder(); string last = "";
            using (var p = Process.Start(psi))
            {
                AddTool(p.Id);
                int partsDone = 0;
                DataReceivedEventHandler h = (s, e) => { if (e.Data == null) return; lock (sb) { sb.AppendLine(e.Data); last = e.Data.Trim(); if (last.StartsWith("Compiling ")) partsDone++; } };
                p.OutputDataReceived += h; p.ErrorDataReceived += h; p.BeginOutputReadLine(); p.BeginErrorReadLine();
                var t0 = Clock;
                try
                {
                    // How far it is: the parts compiled so far against the last full build of this folder
                    // (Results\Internal\build-times.txt: folder, seconds, parts).
                    var key = (targetDir ?? tree).ToLowerInvariant(); double lastSecs = 0; int lastParts = 0;
                    foreach (var bl in U.Lines(Lab.R("build-times.txt"))) { var bp = bl.Split('\t'); if (bp.Length == 3 && bp[0] == key) { double.TryParse(bp[1], System.Globalization.NumberStyles.Float, U.Inv, out lastSecs); int.TryParse(bp[2], out lastParts); } }
                    // (never built here: another build's last full build is the guide; they are close to the same size)
                    if (lastParts == 0) foreach (var bl in U.Lines(Lab.R("build-times.txt"))) { var bp = bl.Split('\t'); int op; double os; if (bp.Length == 3 && int.TryParse(bp[2], out op) && op > lastParts && double.TryParse(bp[1], System.Globalization.NumberStyles.Float, U.Inv, out os)) { lastParts = op; lastSecs = os; } }
                    bool first = !Engine.All.Any(en => en.Package != null && File.Exists(en.Built(tree, targetDir)));
                    while (!p.WaitForExit(1000))
                    {
                        string l; int parts; lock (sb) { l = last; parts = partsDone; }
                        double el = Clock - t0; string what = l != "" ? Regex.Replace(l, @"\s*\(.*$", "") : "";
                        string msg; double pct = 4;
                        if (parts > 20 && lastParts >= parts) { double f = (double)parts / lastParts, left = Math.Max(0, lastSecs * (1 - f)); msg = $"Building: part {parts} of about {lastParts}, {(left >= 90 ? "about " + Math.Round(left / 60) + " min left" : "under 2 min left")}"; pct = 4 + 5 * f; }
                        else if (first && (parts > 20 || el > 20)) msg = $"First build: {parts} parts done (a few minutes, once)";
                        else if (parts > 20) msg = $"Building: {parts} parts done";
                        else msg = "Building" + (what != "" ? ": " + what : "");
                        r.Progress(msg, pct);
                    }
                    int done; lock (sb) done = partsDone;
                    if (p.ExitCode == 0 && done > 20)
                    {
                        var keep = U.Lines(Lab.R("build-times.txt")).Where(x => !x.StartsWith(key + "\t")).ToList(); keep.Add($"{key}\t{(Clock - t0).ToString("0", U.Inv)}\t{done}");
                        try { U.Write(Lab.R("build-times.txt"), string.Join("\r\n", keep) + "\r\n"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    }
                }
                catch (StopRunner) { try { p.Kill(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } throw; }
                p.WaitForExit();
                lock (sb) U.Write(log, sb.ToString());
                return p.ExitCode;
            }
        }

        // What a game is compiled from: Rust, the C and C++ inside it, and its shaders.
        static readonly Regex Source = new Regex(@"\.(rs|toml|c|cc|cpp|cxx|h|hpp|inl|slang|hlsl|hlsli|glsl|wgsl|vert|frag|comp)$", RegexOptions.IgnoreCase);
        // The first source file (or Cargo.lock) newer than this built exe, or null.
        internal static string ChangedSince(string tree, string exe)
        {
            try
            {
                var built = File.GetLastWriteTimeUtc(exe);
                var files = new[] { "src", "crates", "apps", "xtask" }.Select(d => Path.Combine(tree, d)).Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Where(f => Source.IsMatch(f)))
                    .Concat(new[] { "Cargo.toml", "Cargo.lock", "build.rs", "rust-toolchain.toml" }.Select(f => Path.Combine(tree, f)).Where(File.Exists));
                return files.FirstOrDefault(f => File.GetLastWriteTimeUtc(f) > built);
            }
            catch { return null; }
        }

        // FETCH=<link>: a GitHub repo page, a branch (/tree/<branch>), a release page, the same on a Forgejo or Gitea site, or a direct link to
        // a .zip or a victory.exe, downloaded into the build's folder. Its target folder is kept.
        internal static void FetchForChecks(string url, string dest, string status) => Fetch(url, dest, new Run { Label = "selftest-fetch", Status = status, Tree = dest, Lines = new List<string> { "COMPILE=1" } });
        static void Fetch(string url, string dest, Run r)
        {
            r.Progress("Downloading the build", 1);
            string u = url.Trim().Trim('"'), get = u, commit = "";
            var kept = KeptDownloads.Of(u); string build = Path.GetFileName(Paths.Bare(Path.GetFullPath(dest))), keep = null, keepAs = null; bool keepMoves = true;   // (KeptDownloads.cs)
            var m = Regex.Match(u, @"^https?://github\.com/([^/]+)/([^/#?]+?)(?:\.git)?/releases(?:/tag/([^/#?]+)|/(latest))?/?$");   // (/releases alone: the newest release)
            var m2 = Regex.Match(u, @"^https?://github\.com/([^/]+)/([^/#?]+?)(?:\.git)?(?:/tree/(.+?))?/?$");
            var other = m.Success || m2.Success ? null : BuildLink.Of(u, Net.Get); if (other != null) u = other.Page;   // (a project on another site; u: where it is now, so its updates are found there)
            string PickReleaseAsset(object rel)
            {
                var assets = Json.L(rel, "assets").Select(a => new { N = Json.S(a, "name") ?? "", U = Json.S(a, "browser_download_url") }).ToList();
                string vendor = ""; try { vendor = Os.Cards.Main()?.Vendor ?? ""; } catch (Exception skipped) { Diagnostics.Skipped(skipped); } if (vendor != "nvidia" && vendor != "amd" && vendor != "intel") vendor = "";
                var name = BuildFile.Pick(assets.Select(a => a.N), vendor); var asset = assets.FirstOrDefault(a => a.N == name && name != null);
                if (asset != null) r.Progress("Downloading " + asset.N, 1);
                return asset != null ? asset.U : Json.S(rel, "zipball_url");
            }
            if (m.Success)
            {
                string o = m.Groups[1].Value, rp = m.Groups[2].Value;
                var rel = Json.Parse(Net.Get(!m.Groups[3].Success ? $"https://api.github.com/repos/{o}/{rp}/releases/latest" : $"https://api.github.com/repos/{o}/{rp}/releases/tags/{m.Groups[3].Value}"));
                get = PickReleaseAsset(rel);
            }
            else if (other != null && other.Release) get = PickReleaseAsset(Json.Parse(Net.Get(other.Api + (other.At == "" ? "/releases/latest" : "/releases/tags/" + other.At))));
            else if (m2.Success)
            {
                string o = m2.Groups[1].Value, rp = m2.Groups[2].Value, br = m2.Groups[3].Value;
                try
                {
                    var cm = Json.Parse(Net.Get($"https://api.github.com/repos/{o}/{rp}/commits/{(br != "" ? br : "HEAD")}"));
                    var sha = Json.S(cm, "sha"); var c2 = Json.At(cm, "commit");
                    if (!string.IsNullOrEmpty(sha)) { commit = $"{sha} ({Json.S(Json.At(c2, "committer"), "date")}) {(Json.S(c2, "message") ?? "").Split('\n')[0].Trim()}"; get = $"https://codeload.github.com/{o}/{rp}/zip/{sha}"; }
                }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                if (commit == "") get = br != "" ? $"https://codeload.github.com/{o}/{rp}/zip/refs/heads/{br}" : $"https://github.com/{o}/{rp}/archive/HEAD.zip";
            }
            // (beside the build, so also on its drive: a folder cannot be moved to another one, and Settings can have the builds and
            //  the tools on two. A name that starts with _ is no build)
            var beside = Path.GetDirectoryName(Paths.Bare(Path.GetFullPath(dest))); Directory.CreateDirectory(beside);
            PutBack(beside);
            var tmp = Path.Combine(beside, "_download-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(tmp);
            var old = Path.Combine(tmp, "before"); var going = new FileStream(Path.Combine(tmp, "going-on"), FileMode.Create, FileAccess.Write, FileShare.None);   // (held while it lasts: PutBack)
            try
            {
                // (made whole first, beside it: a cut-off or broken download fails here, while the build that was there is still whole)
                var root = Path.Combine(tmp, "x");
                if (other != null && !other.Release)
                {
                    // (with Git, as such a site offers its code to programs: LarpCity's gives its .zip of it to browsers only)
                    commit = GitCopy.Fetch(Packs.Git(s => r.Progress(s, 1)), other.Git, other.At == "" ? "HEAD" : "refs/heads/" + Uri.UnescapeDataString(other.At), root, s => Event($"{r.Label}: {s}"), Check);
                    GitCopy.Delete(Path.Combine(root, ".git")); keepAs = build + ".zip"; keep = KeptDownloads.Pack(root, Path.Combine(tmp, "keep.zip"), build, Event);
                }
                else
                {
                    var file = Path.Combine(tmp, "download.bin"); Net.DownloadBuild(get, file);
                    Check();
                    var kind = BuildFile.Of(file);
                    if (kind == BuildFile.Kind.CannotUnpack) throw new Exception($"the link gave a .7z or .rar file, and the Test Lab can only unpack {BuildFile.Opens}. Unpack it yourself, then add its folder");
                    // (Checked before the build's folder is touched: a link to a web page leaves nothing behind.)
                    if (kind == BuildFile.Kind.Other) throw new Exception($"the link gave a web page, not a build ({(Os.Name == "Linux" ? BuildFile.Opens + ", or a program" : ".zip or .exe")}). Use the project's own page for the release, or the link of its .zip");
                    if (kind == BuildFile.Kind.Program)
                    {
                        // (named as in the link, vodka.exe stays vodka.exe: the name and its contents say which fork it is)
                        string name = ""; try { name = kept != null ? Path.GetFileName(kept.File) : Path.GetFileName(new Uri(get).AbsolutePath); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                        if (Os.Name == "Linux") { if (name == "") name = "victory"; }
                        else if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = "victory.exe";
                        Directory.CreateDirectory(root); File.Move(file, Path.Combine(root, name)); BuildFile.Startable(Path.Combine(root, name));
                        keep = Path.Combine(dest, name); keepAs = name; keepMoves = false;   // (the build is that one file: copied once it is in place)
                    }
                    else
                    {
                        r.Progress("Unpacking the build", 2); BuildFile.Unpack(file, kind, root); keep = file; keepAs = KeptDownloads.NameOf(get, build, kind);
                        var dirs = Directory.GetDirectories(root); if (dirs.Length == 1 && Directory.GetFiles(root).Length == 0) root = dirs[0];
                    }
                }
                bool nested = m2.Success && File.Exists(Path.Combine(root, ".gitmodules"));
                if (m2.Success) { try { FetchNested(m2.Groups[1].Value, m2.Groups[2].Value, commit.Split(' ')[0], root, r); } catch (StopRunner) { throw; } catch (Exception e) { Event($"{r.Label}: a project nested in this one could not be downloaded ({e.Message})"); } }
                if (nested) { keepAs = build + ".zip"; keep = KeptDownloads.Pack(root, Path.Combine(tmp, "keep.zip"), build, Event); }   // (the download itself lacks the projects nested in it)
                if (kept != null) { u = kept.Link; commit = kept.Commit; }   // (put back: it came from where it came from then)
                U.Write(Path.Combine(root, "downloaded-from.txt"), $"link: {u}\r\ncommit: {commit}\r\ndownloaded: {DateTime.Now:s}\r\n{TimesTold}\r\n");
                U.Write(Path.Combine(tmp, "build.txt"), build);
                PutInPlace(root, dest, old);
                if (kept == null && keep != null) KeptDownloads.Keep(keep, keepMoves, keepAs, build, u, commit, r.Has("COMPILE=1"), Event);
            }
            finally { going.Dispose(); if (!Directory.Exists(old)) try { Directory.Delete(tmp, true); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }   // (old still there: the build that was there could not be put back, so it is kept)
        }

        // What a Test Lab closed in the middle of a download left in the builds' folder: the download goes, and a build that had stepped aside
        // for its new version is put back, unless the new one was whole already.
        internal static void PutBack(string builds)
        {
            if (!Directory.Exists(builds)) return;
            foreach (var left in Directory.GetDirectories(builds, "_download-*"))
                try
                {
                    var mark = Path.Combine(left, "going-on"); if (File.Exists(mark)) using (new FileStream(mark, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }   // (another Lab with the same builds is at it: refused)
                    if (!Regex.IsMatch(Path.GetFileName(left), "^_download-[0-9a-f]{8}$") && !File.Exists(mark) && !File.Exists(Path.Combine(left, "build.txt")) && Directory.EnumerateFileSystemEntries(left).Any()) continue;   // (a folder of the person's own that is only called so)
                    string old = Path.Combine(left, "before"), name = U.First(Path.Combine(left, "build.txt"));
                    if (Directory.Exists(old) && !File.Exists(Path.Combine(left, "placed.txt")))
                    {
                        if (string.IsNullOrEmpty(name)) continue;   // (from before the name was kept: left for the person)
                        var dest = Path.Combine(builds, Path.GetFileName(name)); if (Directory.Exists(dest)) Directory.Move(dest, Path.Combine(left, "half-" + Guid.NewGuid().ToString("N").Substring(0, 8)));
                        Directory.Move(old, dest); Event($"{name}: its new version was cut off while it was put in place, so the one before is back");
                    }
                    Directory.Delete(left, true);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Diagnostics.Skipped(e); }
        }

        // The build in `fresh` takes the place of the one in dest, which steps aside to `old` and goes when all is done: a build
        // whose folder is in use stays as it is, whole. What was compiled before (target\) is kept for the new source code.
        // TimesTold in downloaded-from.txt: the times of this build's files say what changed. Without it (put there by a Test Lab before 3.1.0)
        // new code may stand beside the game made from the code before, both with old times, so nothing is taken as unchanged: once.
        internal const string TimesTold = "file times: new where a file changed";
        internal static void PutInPlace(string fresh, string dest, string old)
        {
            bool was = Directory.Exists(dest); if (was) Directory.Move(dest, old);
            try
            {
                Directory.CreateDirectory(dest);
                foreach (var d in Directory.GetDirectories(fresh)) Directory.Move(d, Path.Combine(dest, Path.GetFileName(d)));
                foreach (var f in Directory.GetFiles(fresh)) File.Move(f, Path.Combine(dest, Path.GetFileName(f)));
                string kept = Path.Combine(old, "target"), target = Path.Combine(dest, "target");
                // Whether to compile is told by the files' times (ChangedSince here, and Cargo itself), and an unpacked file has the
                // time its zip gives it: a commit made before the last build, or a zip's time read in another time zone, looked
                // older than the game built from the code before it, and that old game was tested as the new one. So a file that
                // is not the same as before is as new as its download.
                var now = DateTime.UtcNow; bool told = U.Lines(Path.Combine(old, "downloaded-from.txt")).Contains(TimesTold);
                foreach (var f in Directory.EnumerateFiles(dest, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                {
                    var before = Path.Combine(old, Path.GetRelativePath(dest, f));
                    if (Directory.Exists(kept)) File.SetLastWriteTimeUtc(f, told && SameFile(before, f) ? File.GetLastWriteTimeUtc(before) : now);
                    else if (File.GetLastWriteTimeUtc(f) > now) File.SetLastWriteTimeUtc(f, now);
                }
                if (Directory.Exists(kept) && !Directory.Exists(target)) Directory.Move(kept, target);
            }
            catch { if (was) { if (Directory.Exists(dest)) Directory.Delete(dest, true); Directory.Move(old, dest); } throw; }
            if (was) U.Write(Path.Combine(Path.GetDirectoryName(old), "placed.txt"), "");   // (from here on `old` may go: PutBack)
            if (was) try { Directory.Delete(old, true); } catch { try { Directory.Move(old, old + "-replaced"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }   // (a file in it is open: the next download clears it away, once it is no longer "before")
        }
        static bool SameFile(string a, string b)
        {
            var fa = new FileInfo(a); return fa.Exists && fa.Length == new FileInfo(b).Length && StagedFile.Hash(a) == StagedFile.Hash(b);
        }

        // Projects nested inside the downloaded one (git submodules, listed in .gitmodules): a plain download leaves their
        // folders empty. Each is downloaded at the commit the outer project pins (GitHub only, one level).
        static void FetchNested(string owner, string repo, string sha, string dest, Run r)
        {
            var gm = Path.Combine(dest, ".gitmodules"); if (!File.Exists(gm)) return;
            string path = null;
            foreach (var raw in U.Lines(gm).Concat(new[] { "[end]" }))
            {
                var l = raw.Trim();
                var mp = Regex.Match(l, @"^path\s*=\s*(.+)$"); if (mp.Success) { path = mp.Groups[1].Value.Trim(); continue; }
                var mu = Regex.Match(l, @"^url\s*=\s*https?://github\.com/([^/]+)/([^/\s]+?)(?:\.git)?/?$");
                if (!mu.Success || path == null) continue;
                var into = Path.Combine(dest, Paths.Local(path)); var rel = path; path = null;
                if (!Path.GetFullPath(into).StartsWith(Path.GetFullPath(dest) + Paths.Sep, StringComparison.OrdinalIgnoreCase)) continue;
                if (Directory.Exists(into) && Directory.EnumerateFileSystemEntries(into).Any()) continue;
                string pin = "";
                try { if (sha != "") pin = Json.S(Json.Parse(Net.Get($"https://api.github.com/repos/{owner}/{repo}/contents/{rel}?ref={sha}")), "sha") ?? ""; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                r.Progress("Downloading a project nested in this one: " + rel, 2);
                var tmp = Path.Combine(Path.GetDirectoryName(Paths.Bare(dest)), "nested-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(tmp);   // (on the build's drive)
                var file = Path.Combine(tmp, "download.bin");
                Net.DownloadBuild(pin != "" ? $"https://codeload.github.com/{mu.Groups[1].Value}/{mu.Groups[2].Value}/zip/{pin}" : $"https://github.com/{mu.Groups[1].Value}/{mu.Groups[2].Value}/archive/HEAD.zip", file);
                Check();
                var x = Path.Combine(tmp, "x"); ZipFile.ExtractToDirectory(file, x);
                var root = x; var dirs = Directory.GetDirectories(root); if (dirs.Length == 1 && Directory.GetFiles(root).Length == 0) root = dirs[0];
                Directory.CreateDirectory(into);
                foreach (var d in Directory.GetDirectories(root)) Directory.Move(d, Path.Combine(into, Path.GetFileName(d)));
                foreach (var f in Directory.GetFiles(root)) File.Move(f, Path.Combine(into, Path.GetFileName(f)));
                try { Directory.Delete(tmp, true); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                Event($"{r.Label}: downloaded the nested project {rel}" + (pin != "" ? " at the commit this build pins" : " (latest: the pinned commit could not be read)"));
            }
        }

        // A build pack's extra steps: only the verbs listed in Packs.cs, only inside the build's folder and a scratch folder.
        static bool PackSteps(Engine eng, Run r, string buildLog)
        {
            var build = Paths.Bare(Path.GetFullPath(r.Tree)); var work = Path.Combine(Lab.Tools, "pw", eng.Name);
            var vars = new Dictionary<string, string> { ["build"] = build, ["work"] = work };
            Func<string, string> fill = s => Regex.Replace(s, @"\{(\w+)\}", m => vars.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);
            Func<string, string> inside = p =>
            {
                var full = Path.GetFullPath(Paths.Local(fill(p))); if (Os.Name == "Linux") full = Regex.Replace(full, @"\.exe$", "");   // (packs name files as Windows does)
                if (!Paths.In(full, build) && !Paths.In(full, work)) throw new Exception("a step's path leaves the build's folder: " + p);
                return full;
            };
            int n = 0;
            foreach (var step in eng.Steps)
            {
                Check(); n++;
                var a = Regex.Matches(step, "\"([^\"]*)\"|(\\S+)").Cast<Match>().Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).ToArray();
                if (a.Length == 0) continue;
                U.Append(buildLog, $"\r\n[build pack {eng.Name}, step {n}] {step}\r\n");
                r.Progress($"{eng.Shown}: build step {n} of {eng.Steps.Length} ({a[0].Replace('_', ' ')})", 4);
                switch (a[0])
                {
                    case "skip_if_exists": if (File.Exists(inside(a[1]))) { U.Append(buildLog, "already there: nothing to do\r\n"); return true; } break;
                    case "read":
                    {
                        var m = Regex.Match(File.ReadAllText(inside(a[1])), string.Join(" ", a.Skip(3)));
                        if (!m.Success || !Regex.IsMatch(m.Groups[1].Value, @"^[\w.\-/]{1,80}$")) throw new Exception("could not read " + a[2] + " from " + a[1]);
                        vars[a[2]] = m.Groups[1].Value; break;
                    }
                    case "github_zip":
                    {
                        var repo = fill(a[1]); var at = fill(a[2]); var dir = inside(a[3]);
                        if (!Regex.IsMatch(repo, @"^[\w.-]+/[\w.-]+$") || !Regex.IsMatch(at, @"^[\w.\-/]{1,80}$")) throw new Exception("not a GitHub project or version: " + repo + " " + at);
                        if (Directory.Exists(dir)) Directory.Delete(dir, true);
                        var tmp = Path.Combine(work, "dl"); if (Directory.Exists(tmp)) Directory.Delete(tmp, true); Directory.CreateDirectory(tmp);
                        Net.DownloadBuild($"https://codeload.github.com/{repo}/zip/{at}", Path.Combine(tmp, "d.zip")); Check();
                        ZipFile.ExtractToDirectory(Path.Combine(tmp, "d.zip"), Path.Combine(tmp, "x"));
                        var root = Path.Combine(tmp, "x"); var ds = Directory.GetDirectories(root); if (ds.Length == 1 && Directory.GetFiles(root).Length == 0) root = ds[0];
                        Directory.CreateDirectory(Path.GetDirectoryName(dir)); Directory.Move(root, dir); try { Directory.Delete(tmp, true); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                        break;
                    }
                    case "git_commit":
                    {
                        var from = fill(a[1]); if (!Regex.IsMatch(from, @"^https://[\w.-]+(/[\w.~-]+)+$")) throw new Exception("not the address of a project: " + from);
                        var at = fill(a[2]); if (!Regex.IsMatch(at, "^[0-9a-f]{40}$")) throw new Exception("not the whole name of a commit: " + at);
                        GitCopy.Fetch(Packs.Git(s => r.Progress(s, 4)), from, at, inside(a[3]), s => U.Append(buildLog, s + "\r\n"), Check);
                        break;
                    }
                    case "git_apply":
                    {
                        var dir = inside(a[1]); var patches = Directory.GetFiles(inside(a[2]), "*.patch").OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal).ToArray();
                        var git = Packs.Git(s => r.Progress(s, 4));
                        foreach (var p in patches)
                        {
                            Check();
                            string said = ""; bool ok = GitCopy.Run(git, dir, s => said = s + "\r\n", Check, "apply", "--whitespace=nowarn", p);
                            U.Append(buildLog, Path.GetFileName(p) + (ok ? ": applied\r\n" : ": FAILED\r\n" + said)); if (!ok) throw new Exception("the patch " + Path.GetFileName(p) + " does not apply");
                        }
                        break;
                    }
                    case "copy_dir": U.CopyDir(inside(a[1]), inside(a[2])); break;
                    case "copy_file": { var to = inside(a[2]); Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(inside(a[1]), to, true); break; }
                    case "cargo":
                    {
                        var dir = inside(a[1]);
                        if (!Toolchain.Ensure(s => r.Progress(s, 3), Event, false, false, false)) throw new Exception(Toolchain.Why);
                        Toolchain.RustFor(dir);
                        var log2 = buildLog + ".pack"; int code = Cargo(string.Join(" ", a.Skip(2).Select(fill)), dir, null, log2, r);
                        try { U.Append(buildLog, U.Read(log2)); File.Delete(log2); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                        if (code != 0) throw new Exception("compiling failed");
                        break;
                    }
                    default: throw new Exception("a step this Test Lab does not know: " + a[0] + " (a newer Test Lab may be needed)");
                }
            }
            return true;
        }

        // The source's workspace: the folder itself, or the first folder below (two levels) with one.
        static string FindSource(string tree)
        {
            if (File.Exists(Path.Combine(tree, "Cargo.toml"))) return tree;
            if (!Directory.Exists(tree)) return null;
            var c = new List<string>();
            foreach (var d1 in Directory.GetDirectories(tree)) { c.Add(d1); try { c.AddRange(Directory.GetDirectories(d1)); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
            return c.Where(d => !Paths.Has(d, @"\target") && File.Exists(Path.Combine(d, "Cargo.toml")) && U.Read(Path.Combine(d, "Cargo.toml")).Contains("[workspace]")).OrderBy(d => d.Length).FirstOrDefault();
        }

        // DEEP=1: nvidia-smi's extra fields (SM and video clocks, the PCIe link, why clocks are held back, encoder/decoder
        // use) that this driver gives, as ",a,b,...". Each is asked once on its own (a driver that does not know one refuses
        // the whole query): up to nine short nvidia-smi starts, so this is done before the game starts, never while it is timed.
        // Fields every timed run records next to the basic ones, when this driver's nvidia-smi gives them: why the card
        // slowed itself (power, heat) and its PCIe link. Checked once per driver version (a few short nvidia-smi starts,
        // before any game starts) and remembered; one value a second, so nothing is added inside the timed path.
        static string LightSmiFields()
        {
            try
            {
                var smi = Os.Cards.NvidiaSmi; if (smi == null) return "";
                var drv = (U.Run(smi, "--query-gpu=driver_version --format=csv,noheader", null, 8000) ?? "").Trim();
                if (drv == "") return "";
                var key = "SmiLight:" + drv; var known = Lab.Get(key, null); if (known != null) return known;
                var ok = new List<string>(); string reasons = null;
                foreach (var f in new[] { "clocks_event_reasons.active", "clocks_throttle_reasons.active" })
                { var o = U.Run(smi, $"--query-gpu={f} --format=csv,noheader", null, 8000) ?? ""; if (Regex.IsMatch(o.Trim(), "^0x[0-9a-fA-F]+")) { reasons = f; break; } }
                if (reasons != null) ok.Add(reasons);
                foreach (var f in new[] { "pcie.link.gen.current", "pcie.link.width.current", "pcie.link.gen.max", "pcie.link.width.max" })
                { var o = (U.Run(smi, $"--query-gpu={f} --format=csv,noheader", null, 8000) ?? "").Trim(); if (Regex.IsMatch(o, @"^\d+$")) ok.Add(f); }
                var s = string.Join(",", ok); Lab.Set(key, s); return s;
            }
            catch { return ""; }
        }
        static string DeepSmiFields(Run r)
        {
            const string more = "clocks.sm,clocks.video,pcie.link.gen.current,pcie.link.width.current,clocks_throttle_reasons.active,utilization.encoder,utilization.decoder,memory.reserved,temperature.memory";
            var smi = Os.Cards.NvidiaSmi; if (smi == null) return "";
            r.Progress("Checking which graphics card counters nvidia-smi gives", 9);
            var extra = ""; var refused = new List<string>();
            foreach (var fld in more.Split(','))
            {
                var o = U.Run(smi, $"--query-gpu={fld} --format=csv,noheader", null, 8000) ?? "";
                if (o.StartsWith("error:") || Regex.IsMatch(o, @"(?i)not a valid field|invalid|unknown|not supported")) refused.Add(fld); else extra += "," + fld;
            }
            if (refused.Count > 0) Event($"{r.Label}: this driver's nvidia-smi does not give {string.Join(", ", refused)}: the other fields are recorded");
            return extra;
        }
        static void GetPresentMon(Run r)
        {
            if (Os.Name == "Linux") throw new InvalidOperationException("the Test Lab's own frame timer could not be unpacked into " + Lab.AppDir);
            try
            {
                r.Progress("Getting PresentMon (Intel's frame timer, one time)", 8);
                var d = Path.Combine(Lab.Tools, "PresentMon"); Directory.CreateDirectory(d); var f = Path.Combine(d, "PresentMon-2.6.0-x64.exe");
                Net.DownloadRelease("https://github.com/GameTechDev/PresentMon/releases/download/v2.6.0/PresentMon-2.6.0-x64.exe", f);
                if (!Os.Signatures.By(f, "Intel")) { File.Delete(f); Event("PresentMon: the download was not signed by Intel: not kept"); }
            }
            catch (StopRunner) { throw; }
            catch (Exception e) { Event("PresentMon could not be downloaded: " + e.Message); }
        }

        // For a run that is to be filmed. Without it the run goes on, only without its video.
        static void GetFfmpeg(Run r)
        {
            var t = Tools.Get("ffmpeg"); if (Os.Name != "Windows") { Event($"{r.Label}: no video: the Lab can only film on Windows so far"); return; }
            if (t.Here) return;
            try { r.Progress("Getting FFmpeg (it films the game, one time, 115 MB)", 8); Event("FFmpeg: " + Tools.Install(t, _ => { }, out _)); }
            catch (StopRunner) { throw; }
            catch (Exception e) { Event($"{r.Label}: no video: FFmpeg could not be downloaded: {e.Message}"); }
        }

        // ---------------- the build's launcher ----------------
        // The value of the first --console in a list of arguments ("--console series-x" or "--console=series-x"), or null.
        internal static string ConsoleArg(IList<string> a)
        {
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i] == "--console") return i + 1 < a.Count ? a[i + 1] : "";
                if (a[i].StartsWith("--console=")) return a[i].Substring(10);
            }
            return null;
        }
        // The arguments without any --console (and its value).
        internal static List<string> DropConsole(IList<string> a)
        {
            var o = new List<string>();
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i] == "--console") { i++; continue; }
                if (a[i].StartsWith("--console=")) continue;
                o.Add(a[i]);
            }
            return o;
        }
    }
}
