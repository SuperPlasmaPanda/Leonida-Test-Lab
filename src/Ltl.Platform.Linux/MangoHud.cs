// Frame times on Linux. MangoHud sits in the game as a Vulkan layer and writes down when each frame was handed over; the
// Lab tells it when to start and stop over its control socket, shows none of its own display, and turns its file into the
// one PresentMon writes on Windows (<run>-presentmon.csv), so every number and chart is worked out by the same code.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Ltl
{
    static class MangoHud
    {
        static string Folder(string mark) => Path.Combine(Lab.Results, "mangohud", mark);
        static string Socket(string mark) => "ltl-" + mark;
        public static bool Here => Sys.Program("mangohud") != null;
        public static void Add(IDictionary<string, string> env, string mark)
        {
            if (!Here) return; Directory.CreateDirectory(Folder(mark));
            env["MANGOHUD"] = "1"; env["MANGOHUD_CONFIG"] = $"no_display,log_interval=0,output_folder={Folder(mark)},control={Socket(mark)},fps_limit=0";
        }

        static readonly object one = new object(); static Recording now;
        sealed class Recording { public int Pid; public string Label, Mark; public Thread Watch; public volatile bool Stop; }

        public static string Start(int pid, int seconds, string label)
        {
            var mark = LinuxStart.Of(pid)?.Id16; if (mark == null) return "error: this game was not started by this Test Lab, so MangoHud is not in it";
            string csv = Lab.R(label + "-presentmon.csv"), done = Lab.R(label + "-presentmon.done");
            lock (one)
            {
                if (now != null && now.Watch.IsAlive) return $"error: {now.Label} is still being timed";
                File.Delete(done); File.Delete(csv); var before = Logs(mark); var said = Send(mark, ":logging=1;"); if (said != null) return "error: MangoHud did not answer: " + said;
                var r = new Recording { Pid = pid, Label = label, Mark = mark }; r.Watch = new Thread(() => Finish(r, seconds, before, csv, done)) { IsBackground = true }; now = r; r.Watch.Start(); return "ok";
            }
        }
        // Ended before its time (a camera flight that is over, a run skipped).
        public static string End() { Recording r; lock (one) r = now; if (r == null || !r.Watch.IsAlive) return "error: nothing is being timed"; r.Stop = true; return r.Watch.Join(15000) ? "ok" : "error: MangoHud's file did not come"; }

        static string[] Logs(string mark) => Directory.GetFiles(Folder(mark), "*.csv").Where(f => !f.EndsWith("_summary.csv")).ToArray();
        static void Finish(Recording r, int seconds, string[] before, string csv, string done)
        {
            string outcome;
            try
            {
                var end = DateTime.Now.AddSeconds(seconds); while (DateTime.Now < end && !r.Stop && Os.Processes.Alive(r.Pid)) Thread.Sleep(20);
                Send(r.Mark, ":logging=0;"); string log = null; for (int i = 0; i < 100 && log == null; i++) { Thread.Sleep(100); log = Logs(r.Mark).Except(before).FirstOrDefault(f => new FileInfo(f).Length > 0); }
                if (log == null) outcome = "MangoHud wrote no frame times";
                else { long size = -1; for (int i = 0; i < 50 && new FileInfo(log).Length != size; i++) { size = new FileInfo(log).Length; Thread.Sleep(200); } int n = Convert(File.ReadAllLines(log), Os.Processes.Alive(r.Pid) ? LinuxProcesses.NameOf(r.Pid) : "game", r.Pid, csv); outcome = n > 0 ? "done" : "MangoHud's file has no frames"; }
            }
            catch (Exception e) { outcome = "MangoHud's file could not be read: " + e.Message; }
            U.Write(done, outcome);
        }

        // MangoHud's log: two lines about the PC, then a header (fps,frametime,cpu_load,...,elapsed) and a line for each frame:
        // frametime in ms since the frame before, elapsed in ns since the log began. What it does not tell (the time the CPU
        // and the card were busy with a frame) is not written, so the Lab says "not known" instead of taking a guess for it.
        internal static int Convert(string[] log, string program, int pid, string csv)
        {
            int head = Array.FindIndex(log, l => l.StartsWith("fps,frametime")); if (head < 0) return 0;
            var names = log[head].Split(','); int ft = Array.IndexOf(names, "frametime"), at = Array.IndexOf(names, "elapsed"); if (at < 0) throw new InvalidDataException("no \"elapsed\" column");
            var rows = new List<string> { "Application,ProcessID,TimeInMs,MsBetweenPresents" };
            foreach (var l in log.Skip(head + 1))
            {
                var c = l.Split(','); if (c.Length < names.Length) continue;
                if (!double.TryParse(c[ft], NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) || !double.TryParse(c[at], NumberStyles.Float, CultureInfo.InvariantCulture, out var ns) || ms <= 0) continue;
                rows.Add(FormattableString.Invariant($"{program},{pid},{ns / 1e6:0.0000},{ms:0.0000}"));
            }
            File.WriteAllLines(csv, rows); return rows.Count - 1;
        }

        // One command to its control socket (an "abstract" one: a name, no file). null: sent.
        static string Send(string mark, string command)
        {
            try { using (var s = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified)) { s.Connect(new UnixDomainSocketEndPoint("\0" + Socket(mark))); s.Send(Encoding.ASCII.GetBytes(command)); Thread.Sleep(50); return null; } }
            catch (SocketException e) { return e.Message; }
        }
    }

    // What the Windows helper does with administrator rights, as far as Linux needs it (no such rights): frame times.
    sealed class LinuxHelper : IAdminHelper
    {
        public bool Running() => true;
        public bool Ensure() => true;
        public string PresentMon() => Sys.Program("mangohud");   // (the frame timer of this system)
        public string Request(string kind, IEnumerable<string> lines, int timeoutMs)
        {
            var l = lines.ToArray();
            switch (kind)
            {
                case "time": return MangoHud.Here ? MangoHud.Start(int.Parse(l[0]), int.Parse(l[1]), l[2]) : "error: MangoHud is not installed (sudo apt install mangohud)";
                case "time_end": return MangoHud.End();
                case "cancel_capture": MangoHud.End(); return "ok";
                case "nvprofile": return "skip: a setting of NVIDIA's Windows driver";
                default: throw LinuxPlatform.Not("the helper's job \"" + kind + "\"");
            }
        }
    }
}
