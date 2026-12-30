// Reading files in the background for a window: the one way the window's lists and numbers are read (the results, the
// builds, a test's frames so far, the events). Its own thread only draws.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Ltl
{
    // Asked on the window's thread, read on another one, the finished answer handed over on the window's thread again. Of each
    // kind one read goes on at a time: asked again meanwhile, it is read once more after that (what was asked last), so an older
    // answer never comes after a newer one. toWindow puts a piece of work on the window's thread, or drops it when the window is gone.
    internal sealed class BackgroundReads
    {
        sealed class Kind { public bool Going; public Action Next; public string Said; }
        readonly Dictionary<string, Kind> kinds = new Dictionary<string, Kind>();   // (the window's thread only)
        readonly Action<Action> toWindow;
        public BackgroundReads(Action<Action> toWindow) { this.toWindow = toWindow; }
        // Something is being read, or was read and is not handed over yet.
        public bool Busy => kinds.Values.Any(k => k.Going);
        // take: the answer. failed: the read went wrong (it is in the error log, once until it goes well again); nothing is handed over then.
        public void Ask<T>(string kind, Func<T> read, Action<T> take, Action<Exception> failed = null)
        {
            if (!kinds.TryGetValue(kind, out var k)) kinds[kind] = k = new Kind();
            void Go()
            {
                k.Going = true;
                Task.Run(() =>
                {
                    T answer = default; Exception wrong = null;
                    try { answer = read(); } catch (Exception e) { wrong = e; }
                    if (wrong != null && k.Said != wrong.Message) { k.Said = wrong.Message; Diagnostics.Log("reading in the background: " + kind, wrong); } else if (wrong == null) k.Said = null;
                    toWindow(() =>
                    {
                        var next = k.Next; k.Next = null; k.Going = false;
                        try { if (wrong == null) take(answer); else failed?.Invoke(wrong); }
                        finally { if (next != null && !k.Going) next(); }   // (asked for again by what took the answer: that one is newer)
                    });
                });
            }
            if (k.Going) k.Next = Go; else Go();
        }
    }

    // A text file that others add lines to (a log, a capture going on), read on from where the last read stopped.
    internal sealed class GrowingFile
    {
        readonly string path; long at; bool wide; byte[] before = new byte[0];   // (before: the last bytes read, still there when it is the same file)
        public GrowingFile(string path) { this.path = path; }
        // The whole lines added since the last read; one still being written comes with the next. fresh: the file is not the one read
        // before (written anew, cut to its newest part, gone): what came from it no longer counts, and these lines are from its start.
        public List<string> Read(out bool fresh)
        {
            var lines = new List<string>(); var file = new FileInfo(path);
            if (!file.Exists) { fresh = at > 0; at = 0; before = new byte[0]; return lines; }
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                fresh = at > 0 && (f.Length < at || !Same(f)); if (fresh) { at = 0; before = new byte[0]; }
                f.Position = at; var more = new byte[f.Length - at]; int n = 0; for (int got; n < more.Length && (got = f.Read(more, n, more.Length - n)) > 0;) n += got;
                // (PresentMon on Windows writes its frames as UTF-16, two bytes a letter, and marks the file's start so)
                if (at == 0) { if (n < 2) return lines; wide = more[0] == 0xFF && more[1] == 0xFE; }
                int one = wide ? 2 : 1, end = n / one * one; while (end > 0 && !(more[end - one] == (byte)'\n' && (!wide || more[end - 1] == 0))) end -= one; if (end == 0) return lines;
                foreach (var l in (wide ? Encoding.Unicode : Encoding.UTF8).GetString(more, 0, end - one).Split('\n')) lines.Add(l.TrimEnd('\r'));
                if (at == 0) lines[0] = lines[0].TrimStart('\uFEFF');
                at += end; before = before.Concat(more.Take(end)).TakeLast(64).ToArray();
            }
            return lines;
        }
        bool Same(FileStream f)
        {
            f.Position = at - before.Length; var now = new byte[before.Length]; int n = 0; for (int got; n < now.Length && (got = f.Read(now, n, now.Length - n)) > 0;) n += got;
            return now.AsSpan().SequenceEqual(before);
        }
    }

    // A test being timed: when its timed seconds began, how many there are, and its fps second by second so far, from the frames the
    // frame timer writes as it goes (only the new ones are read each time).
    internal sealed class TimedSoFar
    {
        public readonly string Label; readonly GrowingFile frames;
        int column = -1; bool head; int skip; DateTime from; double ms; int n; List<double> fps = new List<double>();
        public TimedSoFar(string label) { Label = label; frames = new GrowingFile(Lab.R(label + "-presentmon.csv")); }
        // Null: not timed yet. The list is a new one each time (the one handed out before may be being drawn).
        public (DateTime Start, double Seconds, List<double> Fps)? Read()
        {
            DateTime start = DateTime.MinValue; double seconds = 30;
            // (a flight, or a spin flown by the add-on, is recorded from well before its timed part, up to a limit: its own part is in a file of its own while it lasts)
            string own = Lab.R(Label + "-route-now.txt"); if (!File.Exists(own) && File.Exists(Lab.R(Label + "-route.txt"))) return null;
            foreach (var l in U.Lines(File.Exists(own) ? own : Lab.R(Label + "-timed.txt"))) { if (l.StartsWith("start_utc=")) DateTime.TryParse(l.Substring(10), null, System.Globalization.DateTimeStyles.RoundtripKind, out start); if (l.StartsWith("seconds=")) U.TryD(l.Substring(8), out seconds); }
            if (start == DateTime.MinValue) return null;
            var lines = frames.Read(out var fresh); if (fresh) { head = false; column = -1; ms = 0; n = 0; skip = 0; fps = new List<double>(); }
            foreach (var l in lines)
            {
                var c = l.Split(','); if (!head) { head = true; column = Array.IndexOf(c, "MsBetweenPresents"); continue; }
                if (column < 0 || c.Length <= column || !U.TryD(c[column], out var one) || one <= 0) continue;
                ms += one; n++; if (ms >= 1000) { fps.Add(n * 1000 / ms); ms = 0; n = 0; }
            }
            if (File.Exists(own) && start != from) { from = start; double since = (DateTime.UtcNow - start.ToUniversalTime()).TotalSeconds; skip = Math.Max(0, fps.Count - (since > 0 && since <= seconds ? (int)since : 0)); }   // (what was recorded before this part is none of it, what came since it began is)
            return (start, seconds, fps.Skip(skip).ToList());
        }
    }
}
