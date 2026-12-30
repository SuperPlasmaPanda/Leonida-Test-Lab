// AMD Radeon GPU Profiler (RGP=1): one frame of the game's work on an AMD card, every draw and dispatch with the card's
// time for it, its waits and its shaders' wave occupancy. AMD's own Radeon Developer Panel CLI takes it
// (https://gpuopen.com/manuals/rdp_manual/radeon_developer_panel_cli/, source: github.com/GPUOpen-Tools/radeon_developer_panel,
// source/cli/capture_cli.cpp). As AMD's setup page says, the panel must be ready before the game starts ("The application
// you want to profile ... must NOT already be running"): the CLI starts first and waits for the game, the frame is
// taken after the timed seconds (its own key, "c", on the CLI's input: the timed numbers never pay for the capture
// itself), then "q" ends it. Only RDNA cards (RX 5000 and newer, Ryzen with Radeon graphics) can be profiled.
// Shaders: the CLI sets no driver experiment (the only switches that change the driver's shader cache), and AMD's
// manuals name no shader rebuild for a profile; each run still records the driver's shader cache before and after,
// so a capture that did rebuild would show there.
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace Ltl
{
    public static class Rgp
    {
        // RadeonDeveloperPanelCLI.exe (Data\Tools\RadeonDeveloperToolSuite\...), or null.
        public static string Cli() => Tools.Get("rgp")?.Path;
        // RadeonGPUProfiler.exe beside it: the viewer.
        public static string Viewer()
        {
            var c = Cli(); if (c == null) return null;
            var v = Path.Combine(Path.GetDirectoryName(c), "RadeonGPUProfiler.exe"); return File.Exists(v) ? v : null;
        }
        // AMD's tools profile AMD cards only: the card the game draws on (Gpu.Main: the last game's card) must be AMD.
        public static bool CardIsAmd() { try { return Os.Cards.Main()?.Vendor == "amd"; } catch { return false; } }

        // The CLI's arguments: profiling, only the game's process, the file it writes, one whole frame.
        public static string Args(string exe, string output) =>
            "--mode profiling --process " + U.Quote(Path.GetFileNameWithoutExtension(U.Leaf(exe))) + " --output " + U.Quote(output) + " --rgp-capture-mode frame";

        public class Session
        {
            public Process P; public string Output, Log; readonly StringBuilder text = new StringBuilder();
            public void Add(string line) { lock (text) { text.AppendLine(line); try { File.AppendAllText(Log, line + "\r\n"); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } } }
            public string Text { get { lock (text) return text.ToString(); } }
        }

        // Starts the CLI before the game; null and why when it cannot.
        public static Session Start(string label, string exe, out string why)
        {
            Os.OnlyWindows("AMD's Radeon GPU Profiler");
            why = null; var cli = Cli();
            if (cli == null) { why = "AMD's Radeon Developer Tool Suite is not on this PC (Settings > Advanced > All tools > Get it)"; return null; }
            if (!Tools.Signed(cli, "Advanced Micro Devices")) { why = "RadeonDeveloperPanelCLI.exe is not signed by AMD: not run"; return null; }
            var s = new Session { Output = Lab.R(label + ".rgp"), Log = Lab.R(label + "-rgp.log") };
            try { File.Delete(s.Output); File.Delete(s.Log); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            var psi = new ProcessStartInfo(cli, Args(exe, s.Output)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(cli) };
            try { s.P = Process.Start(psi); } catch (Exception e) { why = "AMD's panel did not start: " + e.Message; return null; }
            s.P.OutputDataReceived += (o, e) => { if (e.Data != null) s.Add(e.Data); };
            s.P.ErrorDataReceived += (o, e) => { if (e.Data != null) s.Add("error: " + e.Data); };
            s.P.BeginOutputReadLine(); s.P.BeginErrorReadLine();
            // (ready once it waits for the game: "Waiting for GPU application to connect...")
            for (int i = 0; i < 300 && !s.P.HasExited && s.Text.IndexOf("Waiting for GPU application", StringComparison.Ordinal) < 0; i++) Thread.Sleep(100);
            if (s.P.HasExited || s.Text.IndexOf("Waiting for GPU application", StringComparison.Ordinal) < 0)
            {
                why = "AMD's panel did not get ready: " + LastLine(s.Text); Stop(s); return null;
            }
            return s;
        }

        // Takes the frame: "saved" (the file is there) or why not. A few tries: the game may still be connecting.
        public static string Capture(Session s, Func<bool> gameAlive)
        {
            for (int attempt = 0; attempt < 3 && gameAlive() && !s.P.HasExited; attempt++)
            {
                int from = s.Text.Length;
                try { s.P.StandardInput.WriteLine("c"); s.P.StandardInput.Flush(); } catch (Exception e) { return "the panel did not take the request (" + e.Message + ")"; }
                // (a frame's profile can take a while to come back from the driver: up to 2 minutes)
                for (int i = 0; i < 1200 && !s.P.HasExited; i++)
                {
                    var t = s.Text.Substring(Math.Min(from, s.Text.Length));
                    if (t.Contains("Trace saved to:")) return File.Exists(s.Output) ? "saved" : "the panel said saved, but the file is not there";
                    if (t.Contains("Capture failed") || t.Contains("Failed to write")) return "the capture failed: " + LastLine(t);
                    if (t.Contains("not ready for capture")) break;
                    Thread.Sleep(100);
                }
                Thread.Sleep(3000);
            }
            return s.P.HasExited ? "the panel ended: " + LastLine(s.Text) : "the game never became ready for a capture (an RDNA card, RX 5000 or newer, is needed): " + LastLine(s.Text);
        }

        // Ends the CLI ("q"), or stops it if it does not end by itself.
        public static void Stop(Session s)
        {
            if (s?.P == null) return;
            try
            {
                try { if (!s.P.HasExited) { s.P.StandardInput.WriteLine("q"); s.P.StandardInput.Flush(); } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                try { if (!s.P.WaitForExit(10000)) s.P.Kill(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            }
            finally { try { s.P.Dispose(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
        }

        static string LastLine(string t)
        {
            var l = (t ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = l.Length - 1; i >= 0; i--) { var x = l[i].Trim().TrimStart('>').Trim(); if (x != "") return x; }
            return "no output";
        }
    }
}
