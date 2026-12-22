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
            catch { }
            return null;
        }

        // True when the build ships get-runtimes.ps1 and D3D12Core.dll is missing beside its exe.
        public static bool Missing(string exe)
        {
            if (ScriptOf(exe) == null) return false;
            try
            {
                var d = Path.GetDirectoryName(exe);
                return !File.Exists(Path.Combine(d, "D3D12", "D3D12Core.dll"));
            }
            catch { return false; }
        }

        // Where those files are, as the build's own launcher tells the game on every start (VODKA's: LARP_DLSS_PATH,
        // LARP_FSR_PATH, LARP_XESS_PATH and LARP_STREAMLINE_DIR, each the folder of that name beside its program). The game
        // looks nowhere else for DLSS, FSR or Streamline, so one the Test Lab starts itself is told the same: without it
        // the files were downloaded and the game still said "DLSS not there". Only the folders that hold their file.
        public static List<KeyValuePair<string, string>> Folders(string exe, string prefix)
        {
            var o = new List<KeyValuePair<string, string>>(); var script = ScriptOf(exe);
            if (script == null || string.IsNullOrEmpty(prefix)) return o;
            try
            {
                var roots = new[] { Path.GetDirectoryName(exe), Path.GetDirectoryName(Path.GetDirectoryName(script)) }.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                foreach (var (name, folder, file) in new[] { ("DLSS_PATH", "dlss", "nvngx_dlss.dll"), ("FSR_PATH", "fsr", "amd_fidelityfx_loader_dx12.dll"), ("XESS_PATH", "xess", "libxess.dll"), ("STREAMLINE_DIR", "streamline", "sl.interposer.dll") })
                {
                    var d = roots.Select(r => Path.Combine(r, folder)).FirstOrDefault(p => File.Exists(Path.Combine(p, file)));
                    if (d != null) o.Add(new KeyValuePair<string, string>(prefix + name, d));
                }
            }
            catch { }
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
            if (script == null) return null;
            if (!force && !Missing(exe)) return null;
            var root = Path.GetDirectoryName(Path.GetDirectoryName(script));
            var comps = ComponentsFor(Os.Cards.Main());
            onStatus?.Invoke($"Downloading runtimes ({comps})");
            try
            {
                var psi = new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -File {U.Quote(script)} -Components {comps}")
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    WorkingDirectory = root
                };
                var sb = new StringBuilder();
                using (var p = Process.Start(psi))
                {
                    var tOut = p.StandardOutput.ReadToEndAsync();
                    var tErr = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(300000)) { try { p.Kill(); } catch { } return "runtime download timed out after 5 min"; }
                    var o = tOut.Wait(5000) ? tOut.Result : "";
                    var e = tErr.Wait(5000) ? tErr.Result : "";
                    sb.AppendLine(o); if (e != "") { sb.AppendLine("--- stderr ---"); sb.AppendLine(e); }
                    if (!string.IsNullOrEmpty(logPath)) try { Directory.CreateDirectory(Path.GetDirectoryName(logPath)); File.WriteAllText(logPath, sb.ToString()); } catch { }
                    if (p.ExitCode != 0)
                    {
                        var last = (e + "\n" + o).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                        return last.Length > 0 ? last[last.Length - 1] : $"get-runtimes.ps1 exited with {p.ExitCode}";
                    }
                }
                return null;
            }
            catch (Exception ex) { return "could not run get-runtimes.ps1: " + ex.Message; }
        }
    }
}
