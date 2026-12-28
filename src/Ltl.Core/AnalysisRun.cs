// One run's analysis being written: what every part of it shares, and the parts in their order. Each part is a method that reads
// what it needs, adds its text, table and chart (Add) and its numbers (json); a part whose file is not there adds nothing.
//   AnalysisFrames.cs, AnalysisStutters.cs   frametimes.csv
//   AnalysisMemory.cs                        memory, loading, paging
//   AnalysisPc.cs                            CPU, card, disk and the game's threads while timed
//   AnalysisRecording.cs                     the recording after the timed seconds
//   AnalysisLog.cs                           the build's own log
//   AnalysisCard.cs                          the card's time by pass
//   AnalysisSummary.cs                       how it was started, Tracy, the summary
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using static Ltl.Analysis;

namespace Ltl
{
    sealed partial class AnalysisRun
    {
        readonly string dir, result; readonly SystemWords sys;
        List<Part> parts = new List<Part>(); readonly Dictionary<string, object> json = new Dictionary<string, object>();
        readonly Dictionary<string, object> run, fr;   // (run.json, and its frames; frames null: not timed)
        readonly string[] log, info;   // (the build's log, and its INFO lines)
        readonly Dictionary<string, double> logTimes = new Dictionary<string, double>(); readonly List<string> logTable;
        readonly List<Dictionary<string, string>> activity;   // (pc-activity.csv: one row a timed second)

        public AnalysisRun(string dir)
        {
            this.dir = dir; specs = new Dictionary<string, ChartSpec>();
            foreach (var old in Directory.GetFiles(dir, "analysis-*.png")) { try { File.Delete(old); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
            run = new Dictionary<string, object>(); try { run = Json.Parse(U.Read(F("run.json"))) as Dictionary<string, object> ?? run; } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            RouteResult.OneLow(run); fr = Json.At(run, "frames") as Dictionary<string, object>; result = Json.S(run, "result") ?? "";
            sys = SystemWords.Of(Json.S(run, "label")); pageFile = sys.PageFile;
            log = Lines("game-log.txt"); info = log.Where(l => l.Contains(" INFO ")).ToArray(); logTable = ReadLogMetrics(info, F("log-metrics.csv"), logTimes);
            activity = Csv("pc-activity.csv");
        }

        // A file of the run's folder: its path, whether it is there, and what is in it. Read once, however many parts ask
        // (so no part may change the rows). Not for the files the analysis writes itself.
        readonly Dictionary<string, List<Dictionary<string, string>>> tables = new Dictionary<string, List<Dictionary<string, string>>>();
        string F(string name) => Path.Combine(dir, name);
        bool Has(string name) => File.Exists(F(name));
        string[] Lines(string name) => Has(name) ? File.ReadAllLines(F(name)) : new string[0];
        List<Dictionary<string, string>> Csv(string name) => tables.TryGetValue(name, out var t) ? t : tables[name] = U.Csv(F(name));

        void Add(string title, string text, string chart, List<string> table)
        {
            var p = new Part { Title = title, Text = text ?? "", Chart = chart != null && Has(chart) ? chart : null };
            if (table != null) p.Table = table.Where(l => !Regex.IsMatch(l, @"^\|[^|]+\|\s*\|\s*$") || l.Trim() == "| | |").ToList();   // (a row with nothing in it is left out)
            parts.Add(p);
        }

        // The order is the page's order inside each category, and the order of the numbers in analysis.json.
        public List<Part> Write()
        {
            FramesTable(); TimedFrames();
            json["reached"] = Json.S(run, "reached"); json["result"] = result;
            Memory(); VideoMemory(); HowItGotThere();
            AfterThreads(); AfterCpu();
            PcDuringTiming(); Threads(); ThreadGroups(); ThreadWaits(); MemoryPressure();
            FrameParts(); DataPerFrame(); AgainstFastest();
            CardPasses(); LabHook(); CardCrash();
            LogTable(); ShadersBeingBuilt(); Picture(); WhyItClosed(); Shortcuts(); SlowestShaders(); Warnings();
            HowItWasStarted(); LoadingPcAndPictures(); Tracy();
            Summary(); TopFindings();
            Save(); return parts;
        }

        // The parts by category, and the two files: analysis.md to read, analysis.json for agents.
        void Save()
        {
            foreach (var p in parts) { p.Category = CategoryOf(p.Title); ChartSpec cs; if (p.Chart != null && specs.TryGetValue(p.Chart, out cs)) p.Spec = cs; }
            parts = Categories.SelectMany(c => parts.Where(p => p.Category == c)).ToList();
            json["categories"] = Categories.Where(c => parts.Any(p => p.Category == c)).Select(c => (object)new Dictionary<string, object>
            {
                ["category"] = c,
                ["parts"] = parts.Where(p => p.Category == c).Select(p =>
                {
                    var rows = p.Table.Where(l => l.StartsWith("|") && !l.StartsWith("|---")).Select(l => (object)l.Trim('|').Split('|').Select(x => (object)x.Trim()).ToList()).ToList();
                    return (object)new Dictionary<string, object> { ["title"] = p.Title, ["text"] = p.Text, ["chart"] = p.Chart ?? "", ["columns"] = rows.Count > 0 ? rows[0] : new List<object>(), ["rows"] = rows.Skip(1).ToList(), ["lines"] = p.Table.Where(l => !l.StartsWith("|") && l != "```").Select(x => (object)x).ToList() };
                }).ToList()
            }).ToList();
            var md = new List<string> { "# Analysis: " + Json.S(run, "build") + ", " + Json.S(run, "run"), "", "- Result: " + result, "" };
            if (!string.IsNullOrEmpty(Json.S(run, "reached"))) md.Insert(3, "- Got as far as: " + Json.S(run, "reached"));
            string lastCat = null;
            foreach (var p in parts) { if (p.Category != lastCat) { lastCat = p.Category; md.Add("# " + p.Category); md.Add(""); } md.Add("## " + p.Title); md.Add(""); if (p.Text != "") { md.Add(p.Text); md.Add(""); } if (p.Chart != null) { md.Add("Chart: " + p.Chart); md.Add(""); } if (p.Table.Count > 0) { md.AddRange(p.Table); md.Add(""); } }
            U.Write(F("analysis.md"), string.Join("\r\n", md) + "\r\n");
            RunExport.WriteIndex(F("analysis.json"), Json.Write(json));
        }
    }
}
