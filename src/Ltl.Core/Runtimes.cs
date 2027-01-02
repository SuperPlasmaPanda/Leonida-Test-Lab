// Runtime downloader for builds that ship scripts\get-runtimes.ps1 (VODKA and similar forks that do not bundle
// Microsoft's D3D12 Agility SDK, AMD FSR, NVIDIA DLSS/Streamline, Intel XeSS, or SDL3 due to third-party licensing).
// Runs the build's own SHA-256-verified script with the components matching this PC's graphics card, so the player
// never has to open the build's own launcher.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class Runtimes
    {
        // Finds scripts\get-runtimes.ps1 beside the build's exe or one folder up; null when the build has none.
        public static string ScriptOf(string exe)
        {
            if (string.IsNullOrEmpty(exe) || Os.Name == "Linux") return null;   // (the script fetches Windows files for a Windows build; builds for Linux come with what they need)
            try
            {
                var d = Path.GetDirectoryName(exe);
                for (int i = 0; i < 2 && !string.IsNullOrEmpty(d); i++)
                {
                    var s = Path.Combine(d, "scripts", "get-runtimes.ps1");
                    if (File.Exists(s)) return s;
                    d = Path.GetDirectoryName(d);
                }
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return null;
        }

        // True when the build ships get-runtimes.ps1 and D3D12Core.dll is missing beside its exe, or the upscaler of this
        // PC's card is: a download that stopped half way (DirectX comes first), or a card of another maker since. The game
        // starts without its upscaler, so that part is asked for once while the Lab is open, not before every start.
        public static bool Missing(string exe)
        {
            if (ScriptOf(exe) == null) return false;
            lock (running) if (running.ContainsKey(exe)) return true;   // (still being downloaded: Ensure waits for it)
            return Lacks(exe);
        }
        static bool Lacks(string exe)
        {
            try
            {
                var d = Path.GetDirectoryName(exe);
                if (!File.Exists(Path.Combine(d, "D3D12", "D3D12Core.dll"))) return true;
                lock (asked) if (asked.TryGetValue(exe, out var until) && DateTime.UtcNow < until) return false;
                return LacksUpscaler(File.ReadAllText(ScriptOf(exe)), Roots(exe, ScriptOf(exe)), Os.Cards.Main()?.Vendor);
            }
            catch { return false; }
        }

        // A build that brings its own DirectX 12 names its folder in its program (D3D12SDKPath). Without the file there some run on Windows' own,
        // others get no graphics card and close (0x887E0003, issue #70: LMB 0.8.1 on Windows 10). wait: read the program now, if it must be.
        public const string DirectXFile = @"D3D12\D3D12Core.dll";
        public static bool LacksDirectX(string exe, bool wait = false)
        {
            try { return Os.Name == "Windows" && NoDirectXBeside(exe) && ExeWords.Has(exe, "D3D12SDKPath", wait) && ExeWords.Has(exe, @".\D3D12", wait); }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); return false; }
        }
        internal static bool NoDirectXBeside(string exe) => File.Exists(exe) && !File.Exists(Path.Combine(Path.GetDirectoryName(exe), "D3D12", "D3D12Core.dll"));

        static readonly Dictionary<string, DateTime> asked = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);   // (the builds whose download was run since the Lab opened, and until when it isn't run again by itself: one that failed is tried again later)

        static readonly Dictionary<string, System.Threading.Tasks.TaskCompletionSource<string>> running = new Dictionary<string, System.Threading.Tasks.TaskCompletionSource<string>>(StringComparer.OrdinalIgnoreCase);
        // One download of a build at a time: whoever asks while it runs waits for it and gets its answer.
        internal static string Once(string exe, Func<string> download)
        {
            System.Threading.Tasks.TaskCompletionSource<string> other, mine = new System.Threading.Tasks.TaskCompletionSource<string>();
            lock (running) if (!running.TryGetValue(exe, out other)) running[exe] = mine;
            if (other != null) return other.Task.Result;
            string said = "the runtime download did not end"; try { return said = download(); } finally { lock (running) running.Remove(exe); mine.SetResult(said); }
        }

        // The folder and the file of each part, and the name the script knows it by.
        static readonly (string Name, string Folder, string File, string Part, string Vendor)[] parts =
        {
            ("DLSS_PATH", "dlss", "nvngx_dlss.dll", "DLSS", "nvidia"), ("FSR_PATH", "fsr", "amd_fidelityfx_loader_dx12.dll", "FSR", "amd"),
            ("XESS_PATH", "xess", "libxess.dll", "XeSS", "intel"), ("STREAMLINE_DIR", "streamline", "sl.interposer.dll", "Streamline", null),
        };

        static List<string> Roots(string exe, string script) => new[] { Path.GetDirectoryName(exe), Path.GetDirectoryName(Path.GetDirectoryName(script)) }.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        // Whether the upscaler of this maker's cards is in none of the folders, though the build's script (its text) can fetch it.
        internal static bool LacksUpscaler(string script, IEnumerable<string> roots, string vendor)
        {
            var p = parts.FirstOrDefault(x => x.Vendor != null && x.Vendor == vendor);
            return p.Part != null && Regex.IsMatch(script ?? "", $@"\b{p.Part}\b", RegexOptions.IgnoreCase) && !roots.Any(r => File.Exists(Path.Combine(r, p.Folder, p.File)));
        }

        // Where those files are, as the build's own launcher tells the game on every start (VODKA's: LARP_DLSS_PATH,
        // LARP_FSR_PATH, LARP_XESS_PATH and LARP_STREAMLINE_DIR, each the folder of that name beside its program). The game
        // looks nowhere else for DLSS, FSR or Streamline, so one the Test Lab starts itself is told the same: without it
        // the files were downloaded and the game still said "DLSS not there". Only the folders that hold their file.
        public static List<KeyValuePair<string, string>> Folders(string exe, string prefix)
        {
            var o = new List<KeyValuePair<string, string>>(); var script = ScriptOf(exe);
            if (string.IsNullOrEmpty(prefix)) return o;
            void dlss() { if (!o.Any(kv => kv.Key == prefix + DlssFile.Setting) && DlssFile.ToTell(exe, prefix) is string d) o.Add(new KeyValuePair<string, string>(prefix + DlssFile.Setting, d)); }
            if (script == null) { dlss(); return o; }
            try
            {
                var roots = Roots(exe, script);
                foreach (var (name, folder, file, _, _) in parts)
                {
                    var d = roots.Select(r => Path.Combine(r, folder)).FirstOrDefault(p => File.Exists(Path.Combine(p, file)));
                    if (d != null) o.Add(new KeyValuePair<string, string>(prefix + name, d));
                }
                dlss();   // (its download failed: another build's)
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return o;
        }

        // The runtime components to download for this PC's graphics card.
        public static string ComponentsFor(Card c)
        {
            var v = c?.Vendor;
            if (v == "nvidia") return "D3D12,DLSS,Streamline,SDL3";
            if (v == "amd") return "D3D12,FSR,SDL3";
            if (v == "intel") return "D3D12,XeSS,SDL3";   // (Intel XeSS: the upscaler Intel cards use)
            return "D3D12,SDL3";
        }

        // Downloads missing runtimes (or all GPU-matched runtimes when force=true) using the build's own script.
        // Returns null on success or when nothing was needed; otherwise a short plain-English reason it failed.
        public static string Ensure(string exe, string logPath = null, Action<string> onStatus = null, bool force = false)
        {
            var script = ScriptOf(exe);
            return script == null ? null : Once(exe, () =>
            {
                if (!force && !Lacks(exe)) return null; var failed = Download(exe, script, logPath, onStatus);
                lock (asked) asked[exe] = failed == null ? DateTime.MaxValue : DateTime.UtcNow.AddMinutes(10); return failed;
            });
        }
        // What PowerShell is told to do. As a command, not with -File: that hands "D3D12,DLSS" over as one word, which a script with a list of the
        // names it knows refuses (Tequila 1.0.0). A script that takes one text gets one. The exit code is 1 when the script fails or refuses.
        // text: the script's own, to see what it takes.
        internal static string Command(string text, string script, string comps)
        {
            var names = comps.Split(','); var takes = Regex.Match(text ?? "", @"((?:\[[^\r\n]*\]\s*)*)\$Components\b", RegexOptions.IgnoreCase).Groups[1].Value;
            // (a part its list doesn't have would be refused with all the others)
            if (Regex.Match(takes, @"\[ValidateSet\(([^)]*)\)", RegexOptions.IgnoreCase) is { Success: true } set) names = names.Where(n => Regex.IsMatch(set.Groups[1].Value, $@"['""]{n}['""]", RegexOptions.IgnoreCase)).ToArray();
            string all = Regex.IsMatch(takes, @"\[string\]", RegexOptions.IgnoreCase) ? $"'{string.Join(",", names)}'" : string.Join(",", names.Select(n => $"'{n}'"));
            return $"& '{script.Replace("'", "''")}' -Components {all}; if (-not $?) {{ exit 1 }}";
        }
        static string Download(string exe, string script, string logPath, Action<string> onStatus)
        {
            var root = Path.GetDirectoryName(Path.GetDirectoryName(script));
            var comps = ComponentsFor(Os.Cards.Main());
            onStatus?.Invoke($"Downloading runtimes ({comps})");
            try
            {
                var psi = new ProcessStartInfo("powershell.exe")
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    WorkingDirectory = root
                };
                foreach (var a in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", Command(File.ReadAllText(script), script, comps) }) psi.ArgumentList.Add(a);
                var sb = new StringBuilder();
                using (var p = Process.Start(psi))
                {
                    var tOut = p.StandardOutput.ReadToEndAsync();
                    var tErr = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(300000)) { try { p.Kill(true); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } return "runtime download timed out after 5 min"; }
                    var o = tOut.Wait(5000) ? tOut.Result : "";
                    var e = tErr.Wait(5000) ? tErr.Result : "";
                    sb.AppendLine(o); if (e != "") { sb.AppendLine("--- stderr ---"); sb.AppendLine(e); }
                    if (!string.IsNullOrEmpty(logPath)) try { Directory.CreateDirectory(Path.GetDirectoryName(logPath)); File.WriteAllText(logPath, sb.ToString()); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                    if (p.ExitCode != 0)
                    {
                        var last = (e + "\n" + o).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                        return last.Length > 0 ? last[last.Length - 1] : $"get-runtimes.ps1 exited with {p.ExitCode}";
                    }
                }
                // (said to be done, and DirectX's file is still not there: told, or Play would ask for the download again and again)
                return File.Exists(Path.Combine(Path.GetDirectoryName(exe), "D3D12", "D3D12Core.dll")) ? null : "the download ended without D3D12Core.dll in the build's D3D12 folder";
            }
            catch (Exception ex) { return "could not run get-runtimes.ps1: " + ex.Message; }
        }
    }
}
