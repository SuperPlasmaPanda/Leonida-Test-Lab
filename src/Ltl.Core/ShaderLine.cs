// Shaders of several builds made one after another (shader_jobs), for jobs the person asked an AI agent to do: a line in
// Results\Internal\shader-line.json that the window works through (Ui/ShaderJobs.cs) with the same warm-up as Play's button. A build
// stays in the line until its warm-up has ended by itself: one that had to give way (Play, a game, a timed job) goes on later from what it
// made. Nothing is ever put in the line by the Lab itself.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace Ltl
{
    static class ShaderLine
    {
        static string FileName => Lab.R("shader-line.json"); internal static string NowFile => Lab.R("shader-line-now.txt");   // (how far the one being made is)
        const int Kept = 20;
        public sealed class Line { public List<string> Waiting = new List<string>(); public List<D> Done = new List<D>(); }

        static Line Load()
        {
            var l = new Line(); if (!File.Exists(FileName)) return l; var j = Json.Parse(U.Read(FileName));
            l.Waiting = Json.L(j, "waiting").Select(Convert.ToString).ToList(); l.Done = Json.L(j, "done").OfType<D>().ToList(); return l;
        }
        // Read, changed and written by one program at a time (the window, and each agent is a program of its own).
        public static T Change<T>(Func<Line, T> what)
        {
            for (int i = 0; ; i++)
                try
                {
                    using (new FileStream(FileName + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                    { var l = Load(); var o = what(l); U.Write(FileName, Json.Write(new D { ["waiting"] = l.Waiting, ["done"] = l.Done.Skip(Math.Max(0, l.Done.Count - Kept)).ToList() })); return o; }
                }
                catch (IOException) when (i < 50) { System.Threading.Thread.Sleep(50); }
        }
        public static Line Look() { try { return Load(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); return new Line(); } }
        // (a build once in the line; answers those that were put in)
        public static List<string> Add(IEnumerable<string> builds) => Change(l => { var add = builds.Distinct(StringComparer.OrdinalIgnoreCase).Where(b => !l.Waiting.Contains(b, StringComparer.OrdinalIgnoreCase)).ToList(); l.Waiting.AddRange(add); return add; });
        public static bool Remove(string build) => Change(l => l.Waiting.RemoveAll(b => b.Equals(build, StringComparison.OrdinalIgnoreCase)) > 0);
        // One is over: out of the line, with what came of it.
        public static void Ended(string build, string result, double minutes) => Change(l =>
        {
            l.Waiting.RemoveAll(b => b.Equals(build, StringComparison.OrdinalIgnoreCase));
            l.Done.Add(new D { ["build"] = build, ["result"] = result, ["minutes"] = Math.Round(minutes, 1), ["when"] = DateTime.Now.ToString("s") }); return 0;
        });

        // Why no shaders are made now, or why the ones being made have to give way; null: go on. (testing: a test is going on; own: the
        // build being made now, if any)
        public static string Hold(string testing, string game, IEnumerable<IEnumerable<string>> queued, PcTurns.Line turns)
        {
            if (testing != null) return "the Lab is testing " + testing; if (game != null) return game;
            // (what the person queued goes first; an agent's tests wait: it may have asked for the shaders its tests need)
            if (queued.Any(l => !l.Contains("FROM=agent"))) return "a test of the person's is in the queue";
            return turns.Now.FirstOrDefault(t => t.Kind != "share") is { } t ? $"{t.Who} has the PC: {t.What}" : null;
        }
        // For the window; null: nothing in the line.
        public static string Said(Line l, string making, double percent, string hold)
        {
            if (l.Waiting.Count == 0) return null; string Name(string b) => U.Pretty(b)[0]; var rest = l.Waiting.Where(b => b != making).ToList(); var next = string.Join(", ", rest.Take(3).Select(Name)) + (rest.Count > 3 ? $" and {rest.Count - 3} more" : "");
            return making != null ? $"Making {Name(making)}'s shaders{(percent >= 0 ? $": {percent:0}%" : "")}. Press Play whenever you like: it pauses." + (next != "" ? " Next: " + next + "." : "") : $"Shaders waiting to be made: {next}" + (hold != null ? $" ({hold})." : ".");
        }
    }
}
