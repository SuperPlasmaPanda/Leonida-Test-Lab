// Tracy profiler support (https://github.com/wolfpld/tracy, BSD-3-Clause): its tools, captures
// turned into tables and a readable summary, and Tracy timing markers added to a build's source.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    public class TracyTools { public string Capture, CsvExport, Profiler; }

    public static class Tracy
    {
        public const string Version = "0.14.1";
        const string Url = "https://github.com/wolfpld/tracy/releases/download/v0.14.1/windows-0.14.1.zip";
        const string Sha = "f7499d74914aa3ba94a2c1ce72f36477d7b61d9d0f7c9790e05274c258c97fb5";
        static readonly string[] Need = { "tracy-capture.exe", "tracy-csvexport.exe", "tracy-profiler.exe" };

        // Bundled in App\Tracy; Tools\Tracy is the fallback (downloaded and checked).
        public static string Dir()
        {
            var b = Path.Combine(Lab.AppDir, "Tracy");
            return File.Exists(Path.Combine(b, "tracy-capture.exe")) ? b : Path.Combine(Lab.Tools, "Tracy");
        }
        public static TracyTools Ensure()
        {
            var d = Dir();
            if (Need.All(n => File.Exists(Path.Combine(d, n))))
                return new TracyTools { Capture = Path.Combine(d, Need[0]), CsvExport = Path.Combine(d, Need[1]), Profiler = Path.Combine(d, Need[2]) };
            Directory.CreateDirectory(d);
            var zip = Path.Combine(d, $"tracy-windows-{Version}.zip");
            Net.Download(Url, zip);
            string sha; using (var s = File.OpenRead(zip)) using (var h = SHA256.Create()) sha = BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").ToLowerInvariant();
            if (sha != Sha) { File.Delete(zip); throw new Exception($"the Tracy download did not match its known checksum ({sha})"); }
            using (var z = ZipFile.OpenRead(zip)) foreach (var e in z.Entries) if (Need.Contains(e.Name)) e.ExtractToFile(Path.Combine(d, e.Name), true);
            File.Delete(zip);
            U.Write(Path.Combine(d, "ABOUT.txt"), $"Tracy Profiler {Version} (https://github.com/wolfpld/tracy), 3-clause BSD license.\r\nCopyright (c) 2017-2025, Bartosz Taudul. Downloaded from {Url}\r\nSHA-256 of the download: {Sha}\r\n");
            return Ensure();
        }

        public static string Viewer() => new[] { Path.Combine(Lab.AppDir, @"Tracy\tracy-profiler.exe"), Path.Combine(Lab.Tools, @"Tracy\tracy-profiler.exe") }.FirstOrDefault(File.Exists);

        class Z { public string Name; public double Total, Max; public long Count; public Dictionary<string, double> Threads = new Dictionary<string, double>(); }
        // Zone totals inside a time window, from csvexport's every-zone table (read as a stream).
        static List<Z> Sum(string path, double fromNs, double toNs)
        {
            var d = new Dictionary<string, Z>();
            using (var r = new StreamReader(path))
            {
                string line = r.ReadLine();
                while ((line = r.ReadLine()) != null)
                {
                    var f = line.Split(','); int n = f.Length; if (n < 7) continue;
                    if (!U.TryD(f[n - 4], out var start) || !U.TryD(f[n - 3], out var exec)) continue;
                    if (start < fromNs || start >= toNs) continue;
                    var name = n == 7 ? f[0] : string.Join(",", f, 0, n - 6);
                    if (!d.TryGetValue(name, out var z)) d[name] = z = new Z { Name = name };
                    z.Total += exec; z.Count++; if (exec > z.Max) z.Max = exec;
                    var t = f[n - 2]; z.Threads.TryGetValue(t, out var tv); z.Threads[t] = tv + exec;
                }
            }
            return d.Values.OrderByDescending(z => z.Total).ToList();
        }

        static void Tool(string exe, string args, string outFile, int timeoutSec = 900)
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = Process.Start(psi))
            using (var w = new StreamWriter(outFile, false, new UTF8Encoding(false)))
            {
                var err = new StringBuilder();
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (err) err.AppendLine(e.Data); };
                p.BeginErrorReadLine();
                var buf = new char[1 << 16]; int n; var sw = Stopwatch.StartNew();
                while ((n = p.StandardOutput.Read(buf, 0, buf.Length)) > 0) { w.Write(buf, 0, n); if (sw.Elapsed.TotalSeconds > timeoutSec) { try { p.Kill(); } catch { } break; } }
                p.WaitForExit(5000);
                if (err.Length > 0) File.WriteAllText(outFile + ".err", err.ToString());
            }
        }

        static string Ms(double ns) => (ns / 1e6).ToString("F2", U.Inv);

        // Tables from a capture (<base>-zones.csv, -self.csv, -gpu.csv, -plots.csv, -messages.csv,
        // -timed.csv) and the summary <base>.md.
        public static string WriteSummary(string capture, string bas, string csvexport, string title = "", double[] window = null)
        {
            var q = U.Quote(capture);
            Tool(csvexport, q, bas + "-zones.csv");
            Tool(csvexport, "-e " + q, bas + "-self.csv");
            Tool(csvexport, "-g " + q, bas + "-gpu.csv");
            Tool(csvexport, "-m " + q, bas + "-messages.csv");
            Tool(csvexport, "-u -p -f \"zzz-no-zone-zzz\" " + q, bas + "-plots.csv");
            Func<string, List<Dictionary<string, string>>> read = f => File.Exists(f) && new FileInfo(f).Length > 0 ? U.Csv(f) : new List<Dictionary<string, string>>();
            var zones = read(bas + "-zones.csv"); var self = read(bas + "-self.csv");
            var md = new List<string> { "# Tracy capture" + (title != "" ? ": " + title : ""), "",
                $"File: `{capture}` ({Math.Round(new FileInfo(capture).Length / 1048576.0, 1).ToString(U.Inv)} MB): the whole run, from the game's start (loading included) to its end. Open it in App\\Tracy\\tracy-profiler.exe for the timeline.",
                "Zones come from the build's Tracy markers (CPU work and waits on the translator's threads); the card's time per host submission is in the GPU part. Times while profiled are a little slower than a plain run.", "" };
            if (window != null)
            {
                double w0 = window[0], w1 = window[1]; var unw = bas + "-unwrapped.csv";
                Tool(csvexport, "-u " + q, unw, 1800);
                if (File.Exists(unw) && new FileInfo(unw).Length > 0)
                {
                    var zs = Sum(unw, w0 * 1e9, w1 * 1e9); double len = w1 - w0;
                    md.AddRange(new[] { $"## While the benchmark was timed ({(int)w0}-{(int)w1} s after the game started)", "",
                        $"Total time inside each zone in those {(int)len} s, all threads (100% = one thread busy the whole time). Busiest thread: the thread id that spent the most time in the zone.", "",
                        "| zone | total ms | ms per second | count | mean ms | max ms | busiest thread (ms) |", "|---|---:|---:|---:|---:|---:|---|" });
                    foreach (var z in zs.Take(40))
                    {
                        var top = z.Threads.OrderByDescending(kv => kv.Value).FirstOrDefault();
                        md.Add($"| {z.Name} | {Ms(z.Total)} | {(z.Total / 1e6 / Math.Max(1, len)).ToString("F1", U.Inv)} | {z.Count} | {Ms(z.Total / Math.Max(1, z.Count))} | {Ms(z.Max)} | {top.Key} ({Ms(top.Value)}) |");
                    }
                    md.Add("");
                    U.Write(bas + "-timed.csv", "zone,total_ms,count,mean_ms,max_ms\r\n" + string.Join("\r\n", zs.Select(z => $"{z.Name.Replace(',', ';')},{Ms(z.Total)},{z.Count},{Ms(z.Total / Math.Max(1, z.Count))},{Ms(z.Max)}")) + "\r\n");
                    try { File.Delete(unw); } catch { }
                }
            }
            md.Add("## The whole run"); md.Add("");
            if (zones.Count > 0)
            {
                double span = 0; foreach (var z in zones) { var tp = U.D(z.Get("total_perc")); if (tp > 0) span = Math.Max(span, U.D(z.Get("total_ns")) * 100 / tp); }
                if (span > 0) { md.Add($"Captured: {Math.Round(span / 1e9, 1).ToString(U.Inv)} s."); md.Add(""); }
                md.AddRange(new[] { "### Where the time went (total time inside each zone, all threads)", "", "| zone | total ms | % of capture | count | mean ms | max ms |", "|---|---:|---:|---:|---:|---:|" });
                foreach (var z in zones.OrderByDescending(z => U.D(z.Get("total_ns"))).Take(30))
                    md.Add($"| {z.Get("name")} | {Ms(U.D(z.Get("total_ns")))} | {U.D(z.Get("total_perc")).ToString("F1", U.Inv)} | {z.Get("counts")} | {Ms(U.D(z.Get("mean_ns")))} | {Ms(U.D(z.Get("max_ns")))} |");
                md.AddRange(new[] { "", "### Own time (without the zones inside each zone)", "", "| zone | own ms | count | mean ms |", "|---|---:|---:|---:|" });
                foreach (var z in self.OrderByDescending(z => U.D(z.Get("total_ns"))).Take(20)) md.Add($"| {z.Get("name")} | {Ms(U.D(z.Get("total_ns")))} | {z.Get("counts")} | {Ms(U.D(z.Get("mean_ns")))} |");
                var waits = zones.Where(z => z.Get("name").StartsWith("wait", StringComparison.OrdinalIgnoreCase)).OrderByDescending(z => U.D(z.Get("total_ns"))).ToList();
                if (waits.Count > 0)
                {
                    md.AddRange(new[] { "", "### Waits", "", "| wait | total ms | count | mean ms | max ms |", "|---|---:|---:|---:|---:|" });
                    foreach (var z in waits) md.Add($"| {z.Get("name")} | {Ms(U.D(z.Get("total_ns")))} | {z.Get("counts")} | {Ms(U.D(z.Get("mean_ns")))} | {Ms(U.D(z.Get("max_ns")))} |");
                }
            }
            else { md.Add("No timed zones: this build's code marks none yet (zones are added in its source with victory_core::zone!(\"name\"), see AGENTS.md). The capture still holds what Tracy records by itself: every thread's switches and call-stack samples, the frame marks and the log lines. Open it in the Tracy profiler (Statistics, then Sampling) to see where the time goes by function."); md.Add(""); }
            var gpu = read(bas + "-gpu.csv");
            if (gpu.Count > 0)
            {
                var col = gpu[0].Keys.FirstOrDefault(k => k.StartsWith("GPU", StringComparison.OrdinalIgnoreCase)); var startCol = gpu[0].Keys.FirstOrDefault(k => k.StartsWith("Time", StringComparison.OrdinalIgnoreCase));
                md.AddRange(new[] { "", "### The card (GPU time of each host submission)", "", "| kind | count | total ms | mean ms | max ms | card busy % of the span |", "|---|---:|---:|---:|---:|---:|" });
                foreach (var g in gpu.GroupBy(x => x.Get("name")))
                {
                    var d = g.Select(x => U.D(x.Get(col))).ToList(); var s = g.Select(x => U.D(x.Get(startCol))).OrderBy(x => x).ToList();
                    double sum = d.Sum(), wall = s.Count > 1 ? s[s.Count - 1] - s[0] : 0;
                    md.Add($"| {g.Key} | {d.Count} | {Ms(sum)} | {Ms(sum / Math.Max(1, d.Count))} | {Ms(d.Max())} | {(wall > 0 ? (100 * sum / wall).ToString("F0", U.Inv) : "")} |");
                }
            }
            var plots = read(bas + "-plots.csv");
            if (plots.Count > 0)
            {
                var names = plots[0].Keys.ToList();
                var nameCol = names.FirstOrDefault(k => Regex.IsMatch(k, "name", RegexOptions.IgnoreCase)); var valCol = names.FirstOrDefault(k => Regex.IsMatch(k, "value", RegexOptions.IgnoreCase));
                if (nameCol != null && valCol != null)
                {
                    var tCol = names.FirstOrDefault(k => Regex.IsMatch(k, "since_start", RegexOptions.IgnoreCase));
                    md.AddRange(new[] { "", "### Plots (once a second)", "", "| plot | mean | min | max | samples | mean while timed |", "|---|---:|---:|---:|---:|---:|" });
                    foreach (var g in plots.GroupBy(x => x.Get(nameCol)))
                    {
                        var v = g.Select(x => U.D(x.Get(valCol))).ToList(); string wm = "";
                        if (window != null && tCol != null) { var wv = g.Where(x => { var t = U.D(x.Get(tCol)) / 1e9; return t >= window[0] && t < window[1]; }).Select(x => U.D(x.Get(valCol))).ToList(); if (wv.Count > 0) wm = wv.Average().ToString("F2", U.Inv); }
                        md.Add($"| {g.Key} | {v.Average().ToString("F2", U.Inv)} | {v.Min().ToString("F2", U.Inv)} | {v.Max().ToString("F2", U.Inv)} | {v.Count} | {wm} |");
                    }
                }
            }
            var msgs = U.Lines(bas + "-messages.csv").Skip(1).Where(l => Regex.IsMatch(l, @",\d+$")).Select(l => l.Substring(0, l.LastIndexOf(','))).ToList();
            if (msgs.Count > 0)
            {
                md.AddRange(new[] { "", "### Log lines (each kind once, most frequent first)", "" });
                md.AddRange(msgs.Select(m => Regex.Replace(Regex.Replace(m, "0x[0-9a-fA-F]+", "0x.."), @"\b\d+(\.\d+)?\b", "#").Trim()).GroupBy(x => x).OrderByDescending(g => g.Count()).Take(25).Select(g => $"- {g.Count()}x {g.Key}"));
            }
            md.Add(""); md.Add($"Tables: {Path.GetFileName(bas)}-zones.csv (whole run, every zone: total/mean/min/max/std ns), -self.csv (own time), -timed.csv (the timed seconds), -gpu.csv (every GPU zone), -plots.csv, -messages.csv.");
            U.Write(bas + ".md", string.Join("\r\n", md) + "\r\n");
            return bas + ".md";
        }

        // Tracy timing markers added to a VIctory-family build's source: the edits in App\tracy-patch.json.
        // The files changed are copied to <tree>\.ltl-tracy-backup first; if a needed anchor is missing,
        // they are put back and the build stays as it was.
        // Puts back the files the Test Lab changed for its markers (the first copies kept in .ltl-tracy-backup) and
        // deletes the ones it made. Only for a tree it patched itself (tracy-added.txt).
        public static bool RemoveMarkers(string tree, List<string> log)
        {
            if (!File.Exists(Path.Combine(tree, "tracy-added.txt"))) { log.Add("no markers of the Test Lab's in it"); return false; }
            var backup = Path.Combine(tree, ".ltl-tracy-backup");
            var edits = Json.Parse(U.Read(Path.Combine(Lab.AppDir, "tracy-patch.json"))) as List<object> ?? new List<object>();
            var added = File.GetLastWriteTimeUtc(Path.Combine(tree, "tracy-added.txt"));
            var markerLines = new HashSet<string>(edits.Where(e => Json.B(e, "zone")).Select(e => (Json.S(e, "text") ?? "").Trim())) { "victory_core::frame_mark!();" };
            // Entries marked "marker": each of their lines is a marker line too, in that entry's file only (a `mod` line,
            // the global allocator the Test Lab adds to main.rs: `#[global_allocator]` elsewhere is the fork's own).
            var fileMarkers = edits.Where(e => Json.B(e, "marker") && !string.IsNullOrEmpty(Json.S(e, "file"))).GroupBy(e => Json.S(e, "file"))
                .ToDictionary(g => g.Key, g => new HashSet<string>(g.SelectMany(e => Regex.Split(Json.S(e, "text") ?? "", "\r?\n")).Select(x => x.Trim()).Where(x => x.Length > 3)));
            // regex_all edits are undone by their "undo_match" / "undo" pair.
            var undos = edits.Where(e => Json.S(e, "op") == "regex_all" && !string.IsNullOrEmpty(Json.S(e, "undo_match"))).Select(e => new { file = Json.S(e, "file"), m = Json.S(e, "undo_match"), u = Json.S(e, "undo") ?? "" }).ToList();
            foreach (var file in edits.Select(e => Json.S(e, "file")).Where(x => !string.IsNullOrEmpty(x)).Distinct())
            {
                var p = Path.Combine(tree, file.Replace('/', '\\')); var b = Path.Combine(backup, Regex.Replace(file, @"[\\/]", "_"));
                try
                {
                    if (File.Exists(b) && File.Exists(p) && File.GetLastWriteTimeUtc(p) > added.AddSeconds(5))
                    {
                        // Changed by someone after the markers went in: those changes stay; only the marker lines come out.
                        var text = File.ReadAllText(p);
                        foreach (var u in undos.Where(x => x.file == file)) text = Regex.Replace(text, u.m, u.u);
                        var lines = Regex.Split(text, "(?<=\n)");
                        HashSet<string> own; fileMarkers.TryGetValue(file, out own);
                        var kept = lines.Where(l => !markerLines.Contains(l.Trim()) && (own == null || !own.Contains(l.Trim()))).ToArray();
                        if (kept.Length != lines.Length || text != File.ReadAllText(p)) { File.WriteAllText(p, string.Concat(kept), new UTF8Encoding(false)); log.Add("took the marker lines out of " + file + " (it was changed after they went in; the rest is kept)"); }
                        else log.Add("left " + file + " as it is (changed after the markers went in)");
                    }
                    else if (File.Exists(b)) { File.Copy(b, p, true); log.Add("put back " + file); }

                }
                catch (Exception e) { log.Add($"could not put back {file}: {e.Message}"); }
            }
            // Other files the Test Lab made (no original kept) go when their crate's lib.rs no longer names them.
            foreach (var e in edits.Where(e => Json.S(e, "op") == "write" && !string.IsNullOrEmpty(Json.S(e, "file")) && !Json.S(e, "file").EndsWith("/prof.rs")))
            {
                try
                {
                    var file = Json.S(e, "file"); var p = Path.Combine(tree, file.Replace('/', '\\'));
                    if (!File.Exists(p) || File.Exists(Path.Combine(backup, Regex.Replace(file, @"[\\/]", "_")))) continue;
                    var lib = Path.Combine(Path.GetDirectoryName(p), "lib.rs"); var stem = Path.GetFileNameWithoutExtension(p);
                    if (!File.Exists(lib) || !Regex.IsMatch(U.Read(lib), @"(?m)^\s*(pub(\([a-z]+\))? )?mod " + Regex.Escape(stem) + ";")) { File.Delete(p); log.Add("deleted " + file); }
                }
                catch (Exception ex) { log.Add("could not delete a file of the Test Lab's: " + ex.Message); }
            }
            // prof.rs (made by the Test Lab) goes only when nothing points at it any more.
            try
            {
                var prof = Path.Combine(tree, @"crates\victory-core\src\prof.rs"); var lib = Path.Combine(tree, @"crates\victory-core\src\lib.rs");
                if (File.Exists(prof) && !File.Exists(Path.Combine(backup, "crates_victory-core_src_prof.rs")) && !Regex.IsMatch(U.Read(lib), @"(?m)^\s*pub mod prof;")) { File.Delete(prof); log.Add("deleted crates/victory-core/src/prof.rs"); }
            }
            catch (Exception e) { log.Add("could not delete prof.rs: " + e.Message); }
            try { File.Delete(Path.Combine(tree, "tracy-added.txt")); } catch { }
            return true;
        }

        public static bool AddMarkers(string tree, List<string> log) { bool c; return AddMarkers(tree, log, out c); }
        // The timing markers of app\tracy-patch.json: the Tracy client, its logging layer, a frame mark, and "zone" entries that
        // mark the main sections (submit, heap pass, translate, present, pipelines, waits...) where the fork has them. A tree
        // patched before gets the zones it does not have yet; a fork with its own Tracy markers is left alone.
        // changed: whether any file was changed. Originals are kept in .ltl-tracy-backup (the first copy only).
        public static bool AddMarkers(string tree, List<string> log, out bool changed)
        {
            changed = false;
            bool ours = File.Exists(Path.Combine(tree, "tracy-added.txt"));
            if (Data.TracyCapable(tree) && !ours) { log.Add("has its own Tracy markers: left as it is"); return true; }
            bool zonesOnly = Data.TracyCapable(tree);
            var edits = Json.Parse(U.Read(Path.Combine(Lab.AppDir, "tracy-patch.json"))) as List<object> ?? new List<object>();
            var backup = Path.Combine(tree, ".ltl-tracy-backup"); Directory.CreateDirectory(backup);
            var texts = new Dictionary<string, string>(); var before = new Dictionary<string, string>(); var utf8 = new UTF8Encoding(false);
            foreach (var e in edits)
            {
                string file = Json.S(e, "file"), op = Json.S(e, "op"), text = Json.S(e, "text") ?? "", match = Json.S(e, "match"), unless = Json.S(e, "unless"), fallback = Json.S(e, "fallback");
                bool required = Json.B(e, "required"), unlessExists = Json.B(e, "unless_exists"), zone = Json.B(e, "zone"), always = Json.B(e, "always");
                if (zonesOnly && !zone && !always) continue;   // (always: fixes for trees patched by an older Test Lab)
                // unless_file / unless_file_match: skipped when another file of the tree has that text (a fork's own allocator).
                var uf = Json.S(e, "unless_file"); var ufm = Json.S(e, "unless_file_match");
                if (!string.IsNullOrEmpty(uf) && !string.IsNullOrEmpty(ufm))
                {
                    var up = Path.Combine(tree, uf.Replace('/', '\\'));
                    if (File.Exists(up) && Regex.IsMatch(texts.ContainsKey(up) ? texts[up] : File.ReadAllText(up), ufm)) continue;
                }
                var p = Path.Combine(tree, file.Replace('/', '\\'));
                if (op == "write")
                {
                    if (File.Exists(p) && unlessExists) { log.Add("kept " + file); continue; }
                    if (!texts.ContainsKey(p)) { before[p] = File.Exists(p) ? File.ReadAllText(p) : null; }
                    texts[p] = Regex.Replace(text, "\r?\n", "\n"); continue;
                }
                if (!texts.ContainsKey(p))
                {
                    if (!File.Exists(p)) { if (required) { log.Add("missing " + file); return false; } continue; }
                    texts[p] = before[p] = File.ReadAllText(p);
                }
                var s = texts[p];
                if (!string.IsNullOrEmpty(unless) && Regex.IsMatch(s, unless)) { continue; }
                var nl = s.Contains("\r\n") ? "\r\n" : "\n";
                var t = Regex.Replace(text, "\r?\n", nl);
                if (op == "append") s += t;
                else if (op == "regex_all")
                {
                    // Every match replaced ($1... are its groups): the GPU zones around each host submission.
                    int n = Regex.Matches(s, match ?? "").Count;
                    if (n == 0) { if (required) { log.Add($"no anchor in {file}: {match}"); return false; } continue; }
                    s = Regex.Replace(s, match, Json.S(e, "replacement") ?? t);
                    log.Add($"{Json.S(e, "what") ?? "edits"} in {file}: {n}");
                }
                else if (op == "replace")
                {
                    int i = s.IndexOf(match ?? "\u0000", StringComparison.Ordinal);
                    if (i < 0) { if (required) { log.Add("no anchor in " + file); return false; } continue; }
                    s = s.Substring(0, i) + t + s.Substring(i + match.Length);
                }
                else
                {
                    var m = Regex.Match(s, match ?? "");
                    if (!m.Success)
                    {
                        if (!string.IsNullOrEmpty(fallback)) s += Regex.Replace(fallback, "\r?\n", nl);
                        else if (required) { log.Add($"no anchor in {file}: {match}"); return false; }
                        else { if (zone) log.Add("no place for " + Regex.Match(text, "\"([^\"]+)\"").Groups[1].Value + " in " + file); continue; }
                    }
                    else if (op == "after") s = s.Substring(0, m.Index + m.Length) + nl + t + s.Substring(m.Index + m.Length);
                    else s = s.Substring(0, m.Index) + t + s.Substring(m.Index);
                }
                if (zone) log.Add("zone " + Regex.Match(text, "\"([^\"]+)\"").Groups[1].Value + " in " + file);
                texts[p] = s;
            }
            // Nothing is written unless every required edit fitted.
            foreach (var kv in texts)
            {
                if (before.ContainsKey(kv.Key) && before[kv.Key] == kv.Value) continue;
                var b = Path.Combine(backup, Regex.Replace(kv.Key.Substring(tree.Length).TrimStart('\\'), @"[\\/]", "_"));
                if (before.ContainsKey(kv.Key) && before[kv.Key] != null && !File.Exists(b)) File.WriteAllText(b, before[kv.Key], utf8);
                Directory.CreateDirectory(Path.GetDirectoryName(kv.Key)); File.WriteAllText(kv.Key, kv.Value, utf8); log.Add("edited " + kv.Key.Substring(tree.Length).TrimStart('\\')); changed = true;
            }
            if (changed) U.Append(Path.Combine(tree, "tracy-added.txt"), $"Tracy timing markers added by the Leonida Test Lab ({DateTime.Now:s}). Originals of the changed files: .ltl-tracy-backup\\");
            return true;
        }
    }

    public static class Net
    {
        static Net() { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288; }
        // sha256: the checksum the maker publishes; a download that does not match it is deleted and refused.
        public static void Download(string url, string file, string sha256 = null)
        {
            using (var w = new WebClient()) { w.Headers[HttpRequestHeader.UserAgent] = "Leonida-Test-Lab"; w.DownloadFile(url, file); }
            if (string.IsNullOrEmpty(sha256)) return;
            string got; using (var s = File.OpenRead(file)) using (var h = SHA256.Create()) got = BitConverter.ToString(h.ComputeHash(s)).Replace("-", "");
            if (!string.Equals(got, sha256.Trim(), StringComparison.OrdinalIgnoreCase)) { try { File.Delete(file); } catch { } throw new Exception($"{Path.GetFileName(file)} did not match the checksum its maker publishes: not kept"); }
        }
        public static string Get(string url)
        {
            using (var w = new WebClient()) { w.Headers[HttpRequestHeader.UserAgent] = "Leonida-Test-Lab"; w.Encoding = Encoding.UTF8; return w.DownloadString(url); }
        }
    }
}
