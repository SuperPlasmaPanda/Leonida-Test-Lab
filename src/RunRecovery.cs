using System;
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
    }

    internal static class RunRecovery
    {
        static string Pending(string label) => Lab.R(label + "-pending-export.json");

        static readonly JsonSerializerOptions WithFields = new JsonSerializerOptions { IncludeFields = true };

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
            File.Delete(Pending(facts.Label));
            try { BaselineWatch.OnFinished(facts); }
            catch (Exception ex) { Diagnostics.Log("baseline watch", ex, facts.Label); }
        }

        internal static bool Completed(string label, string sum)
        {
            if (string.IsNullOrWhiteSpace(label) || label != Path.GetFileName(label)) return false;
            return File.Exists(Pending(label)) || File.ReadLines(sum).Any(l => l.StartsWith(label + ",", StringComparison.OrdinalIgnoreCase));
        }

        internal static void Retry()
        {
            foreach (var path in Directory.GetFiles(Lab.Results, "*-pending-export.json"))
            {
                try
                {
                    var facts = Read(path);
                    Publish(facts);
                    Runner.Event("Recovered report for " + facts.Label);
                }
                catch (Exception ex) { Diagnostics.Log("recover " + Path.GetFileName(path), ex); }
            }
        }
    }
}
