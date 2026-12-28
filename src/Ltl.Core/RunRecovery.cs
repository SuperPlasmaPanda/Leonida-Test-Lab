using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Ltl
{
    internal static class Diagnostics
    {
        internal static void Log(string operation, Exception error, string label = null)
        {
            var text = $"{label ?? Runner.Current ?? "Lab"} / {operation}: {error.Message}";
            U.Log(Lab.R("runner-errors.txt"), $"{DateTime.Now:s} {text}\r\n{error.StackTrace}");
            Runner.Event(text);
        }
        // An error the Lab goes on after without a word (a file that is just being written, a program that has ended): the first at each place in
        // the code since the start, in skipped-errors.txt, so one that hides a real fault can be found.
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> skippedAt = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>();
        [ThreadStatic] static bool noting;
        internal static void Skipped(Exception error, [System.Runtime.CompilerServices.CallerFilePath] string file = "", [System.Runtime.CompilerServices.CallerLineNumber] int line = 0, [System.Runtime.CompilerServices.CallerMemberName] string member = "")
        {
            if (noting || Lab.Results == null || !skippedAt.TryAdd(file + line, true)) return;
            noting = true;
            try { U.Log(Lab.R("skipped-errors.txt"), $"{DateTime.Now:s} {file.Substring(file.LastIndexOfAny(new[] { '/', '\\' }) + 1)}:{line} {member}: {error.GetType().Name}: {error.Message.Split('\n')[0].Trim()}"); }
            catch (Exception) { }   // (an error log that can't be written must not stop what the Lab was doing)
            finally { noting = false; }
        }
        // A job this system does not have yet (NotOnThisSystem): in the error log, once each.
        internal static void Missing(string text) { if (Lab.Results != null) U.Log(Lab.R("runner-errors.txt"), $"{DateTime.Now:s} {text}"); }
    }

    internal static class RunRecovery
    {
        // A shader warm-up the Lab was closed in the middle of: it waits in the paused queue until the person presses Resume,
        // with the tests behind it (they need its shaders). It used to start by itself at the next start of the Lab, days later
        // too. cur: the runner's claim. The number of tests that wait now; 0 when it was no warm-up.
        internal static int HoldWarmUp(string cur, string queue, string paused)
        {
            if (!File.Exists(cur) || !Runner.IsWarmUp(U.First(cur))) return 0;
            Directory.CreateDirectory(paused); int moved = 0;
            // (a file another program holds stays where it is: until 3.0.1 it stopped the runner here, at every start)
            foreach (var f in Lab.QueueFiles(queue))
                try { File.Move(f, Data.FreePath(paused, Path.GetFileName(f))); moved++; }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Diagnostics.Log("hold a queued test", e, Path.GetFileName(f)); }
            // (its next try was queued already, and waits now too: that one stands for it)
            if (QueuedAgain(U.First(cur), paused, queue)) { File.Delete(cur); return moved; }
            File.Move(cur, Data.FreePath(paused, $"0-again-{DateTime.Now:HHmmss}.txt"));
            return moved + 1;
        }
        // A test cut off after its next try was queued (a person touched it, it closed early): that try stands for it. Run from the
        // start as well, it ran twice, and the second one was written over the first one's result.
        internal static bool QueuedAgain(string label, params string[] queues) => !string.IsNullOrEmpty(label) &&
            queues.SelectMany(Lab.QueueFiles).Any(f => (Path.GetFileName(f).StartsWith("a-redo-") || Path.GetFileName(f).StartsWith("a-retry-")) && U.First(f) == label);

        // How often in a row this test was cut off with the Lab not closed by a person: the PC froze or went off, or the Lab was
        // ended. A test that takes the PC down did it again at every start of the Lab. Kept in cut-off.txt: name, times, and
        // "closed" once the person closes the Lab in the middle of the test (that never counts).
        internal static int CutOff(string note, string label)
        {
            var was = U.Lines(note); int n = was.Length > 1 && was[0] == label && int.TryParse(was[1], out var v) ? v : 0;
            if (!(was.Length > 2 && was[0] == label && was[2] == "closed")) n++;
            Note(note, $"{label}\r\n{n}\r\n"); return n;
        }
        // The status of a test that waits for the person after that.
        internal const string CutTwice = "waiting: cut off twice, it does not start by itself";
        static void Note(string note, string text) { try { U.Write(note, text); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Diagnostics.Log("note a test cut off", e); } }
        internal static void Closed(string note, string label)
        {
            var was = U.Lines(note);
            Note(note, $"{label}\r\n{(was.Length > 1 && was[0] == label ? was[1] : "0")}\r\nclosed\r\n");
        }

        // How the person starts what waits in the paused queue (`ltl run` has no button).
        internal static string Resume => "Resume starts it" + (Os.Name == "Linux" ? " (without the window: ltl pause_queue '{\"resume\":true}')" : "");

        static string Pending(string label) => Lab.R(label + "-pending-export.json");

        static readonly JsonSerializerOptions WithFields = new JsonSerializerOptions
        {
            IncludeFields = true, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
            Converters = { new PlainValues() }
        };

        // FrameStats' values come back as the numbers, words and lists they were (System.Text.Json alone gives JsonElement, which Json.Write does not know).
        sealed class PlainValues : System.Text.Json.Serialization.JsonConverter<object>
        {
            public override object Read(ref Utf8JsonReader r, Type type, JsonSerializerOptions o)
            {
                switch (r.TokenType)
                {
                    case JsonTokenType.Null: return null;
                    case JsonTokenType.True: return true;
                    case JsonTokenType.False: return false;
                    case JsonTokenType.String: return r.GetString();
                    case JsonTokenType.Number: return r.TryGetInt32(out var i) ? i : (object)r.GetDouble();
                    case JsonTokenType.StartArray: return JsonSerializer.Deserialize<System.Collections.Generic.List<object>>(ref r, o);
                    default: return JsonSerializer.Deserialize<System.Collections.Generic.Dictionary<string, object>>(ref r, o);
                }
            }
            public override void Write(Utf8JsonWriter w, object v, JsonSerializerOptions o)
            {
                if (v is double d && (double.IsNaN(d) || double.IsInfinity(d))) w.WriteNullValue();   // (as Json.Write)
                else if (v.GetType() == typeof(object)) { w.WriteStartObject(); w.WriteEndObject(); }
                else JsonSerializer.Serialize(w, v, v.GetType(), o);
            }
        }

        internal static void Save(RunFacts facts)
        {
            RunExport.WriteIndex(Pending(facts.Label), JsonSerializer.Serialize(facts, WithFields));
        }

        internal static RunFacts Read(string path)
        {
            var facts = JsonSerializer.Deserialize<RunFacts>(File.ReadAllText(path), WithFields);
            if (facts == null || string.IsNullOrWhiteSpace(facts.Label) || facts.Label != Path.GetFileName(facts.Label) ||
                facts.Label == "." || facts.Label == ".." || string.IsNullOrWhiteSpace(Report.BuildName(facts.Label).Trim('.')) || Path.GetFileName(path) != facts.Label + "-pending-export.json" ||
                facts.Lines == null || facts.Lines.FirstOrDefault() != facts.Label)
                throw new InvalidDataException("Invalid pending report " + path);
            return facts;
        }

        internal static void Publish(RunFacts facts)
        {
            var sum = Lab.R("summary.csv");
            // Versioned reports carry eligibility, so publish them before updating the legacy index.
            if (facts.Method != null) Report.ExportRun(facts);
            if (!string.IsNullOrEmpty(facts.SummaryRow))
            {
                if (!facts.SummaryRow.StartsWith(facts.Label + ",", StringComparison.Ordinal) ||
                    facts.SummaryRow.IndexOfAny(new[] { '\r', '\n' }) >= 0) throw new InvalidDataException("Invalid summary row");
                if (!File.ReadLines(sum).Any(l => l.StartsWith(facts.Label + ",", StringComparison.OrdinalIgnoreCase)))
                    RunExport.WriteIndex(sum, File.ReadAllText(sum).TrimEnd('\r', '\n') + Environment.NewLine + facts.SummaryRow + Environment.NewLine);
            }
            if (facts.Method == null) Report.ExportRun(facts);
            U.Write(Lab.R(facts.Label + "-status.txt"), facts.Result);
            Data.Forget(facts.Label);   // (read from now on as it ended)
            File.Delete(Pending(facts.Label));
            try { BaselineWatch.OnFinished(facts); }
            catch (Exception ex) { Diagnostics.Log("baseline watch", ex, facts.Label); }
        }

        // claim: the lines of the test as it was taken. A second go is not over because the report of the first still waits to be written.
        internal static bool Completed(string label, string sum, string[] claim = null)
        {
            if (string.IsNullOrWhiteSpace(label) || label != Path.GetFileName(label)) return false;
            if (claim != null && claim.Any(l => l.StartsWith("REDO=") || l.StartsWith("RETRY=")) && File.Exists(Pending(label)))
                try { static IEnumerable<string> own(IEnumerable<string> l) => l.Select(x => x.Trim()).Where(x => x != ""); if (!own(Read(Pending(label)).Lines).SequenceEqual(own(claim))) return false; } catch (Exception e) { Diagnostics.Log("read a waiting report", e, label); }
            return File.Exists(Pending(label)) || File.ReadLines(sum).Any(l => l.StartsWith(label + ",", StringComparison.OrdinalIgnoreCase));
        }

        static readonly System.Collections.Generic.HashSet<string> told = new System.Collections.Generic.HashSet<string>();   // (each one's error is said once)
        internal static void Retry()
        {
            foreach (var path in Directory.GetFiles(Lab.Results, "*-pending-export.json"))
            {
                try
                {
                    var facts = Read(path);
                    Publish(facts); told.Remove(path);
                    Runner.Event("Recovered report for " + facts.Label);
                }
                catch (Exception ex) { if (told.Add(path)) Diagnostics.Log("recover " + Path.GetFileName(path), ex); }
            }
        }
    }
}
