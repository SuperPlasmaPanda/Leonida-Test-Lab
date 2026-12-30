// The Lab's side of its Linux recorder (timer/linux/ltl-recorder.c), the counterpart of Windows' own recorder: started once a
// session through the system's own question for administrator rights (pkexec), then told what to record line by line.
// The recorder ends when the Lab does. Nothing else of the Lab on Linux ever has administrator rights.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Ltl
{
    static class LinuxRecorder
    {
        const string Name = "ltl-recorder", Asked = "the system gave no administrator rights for the recorder (the question was closed, or this user may not)";
        static readonly object one = new object(); static Process now; static string recording; static string file;

        // The program's file, in the system's folder in memory for this person, empty again at the next start of the PC: an administrator
        // may not reach every drive a Lab can stand on.
        static string Unpacked()
        {
            var run = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"); var dir = string.IsNullOrEmpty(run) || !Directory.Exists(run) ? Path.Combine(Lab.AppDir, "Recorder") : Path.Combine(run, "leonida-test-lab"); Directory.CreateDirectory(dir); var f = Path.Combine(dir, Name);
            Sys.Unpack(Name, f, true); return f;
        }

        static string Answer(int ms) { var t = now.StandardOutput.ReadLineAsync(); if (!t.Wait(ms)) { End(); return "error: the recorder does not answer"; } return t.Result == null ? null : t.Result.StartsWith("error ") ? "error: " + t.Result.Substring(6) : t.Result; }
        static string Tell(string line, int ms) { try { now.StandardInput.WriteLine(line); now.StandardInput.Flush(); } catch (IOException) { End(); return "error: the recorder ended"; } return Answer(ms) ?? "error: the recorder ended"; }
        static void End() { try { now?.StandardInput.Close(); } catch (IOException) { } now = null; recording = null; }

        // Started and allowed, now or before in this session: null; otherwise why not.
        public static string Ready()
        {
            lock (one)
            {
                if (now != null && !now.HasExited) return null; now = null; recording = null;
                try
                {
                    var psi = new ProcessStartInfo("pkexec") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true }; psi.ArgumentList.Add(Unpacked());
                    now = Process.Start(psi); var said = now.StandardError.ReadToEndAsync(); var a = Answer(120000); if (a == "ok ready") return null;
                    string why = a ?? (said.Wait(1000) && said.Result.Contains("Not authorized") ? Asked : Asked + (said.IsCompleted && said.Result.Trim() != "" ? ": " + said.Result.Trim().Split('\n')[0] : "")); End(); return why;
                }
                catch (System.ComponentModel.Win32Exception) { now = null; return "pkexec, the system's way to ask for administrator rights, is not on this PC"; }
            }
        }

        // What is being recorded, if anything, thrown away: its run was skipped, or never began.
        public static string Cancel() { lock (one) return recording == null ? "ok" : Do(new[] { "cancel", recording }); }
        // The jobs, as the Windows helper's "wpr": start|game|stop|cancel, the recording's name, and for "game" its process.
        public static string Do(string[] l)
        {
            lock (one)
            {
                if (l.Length < 2) return "error: bad request";
                if (l[0] == "start")
                {
                    var no = Ready(); if (no != null) return "error: " + no; int pid = l.Length > 3 ? int.Parse(l[3]) : 0; file = Captures.NewTrace(l[1]);
                    var a = Tell($"start {pid} {file}", 30000); if (!a.StartsWith("ok")) return a; recording = l[1]; return "ok " + RunTools.LinuxRecording;
                }
                if (recording != l[1] || now == null) return "error: that recording is not going on";
                if (l[0] == "game") return Tell("game " + int.Parse(l[2]), 10000);
                if (l[0] != "stop" && l[0] != "cancel") return "error: bad request";
                // (one that did not stop is still going on: it stays the recording, so that it can be asked again)
                var end = Tell("stop", 60000); if (!end.StartsWith("ok") && now != null && !now.HasExited) return end;
                recording = null; if (l[0] == "cancel") { File.Delete(file); return "ok"; }
                if (!end.StartsWith("ok")) return end; var said = end.Split(' ');
                if (said.Length > 2 && said[2] != "0") Runner.Event($"{l[1]}: the recorder had to leave out {said[2]} events (the PC was too busy to write them)");
                if (l.Length > 2 && l[2] == "csv") PerfData.Csv(file, Path.ChangeExtension(file, ".csv"));
                return "ok " + new FileInfo(file).Length;
            }
        }
    }
}
