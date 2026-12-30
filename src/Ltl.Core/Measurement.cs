using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;


namespace Ltl
{
    // Capture the files actually selected by the runner, including automatic presets.
    public sealed class Measurement
    {
        public string Trigger = "untimed";
        public int Seconds;
        public string RouteHash = "", ScriptHash = "";
        public string Blur;   // (motion blur "off" or "on" in it; null: not known, as before 3.2. TestBlur.cs)
        public bool Press, Locked;   // (Locked: everything in it was the same as in every other run, LockedTest.cs)

        static string Hash(string path, string workDir)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            try
            {
                return StagedFile.Hash(Path.Combine(workDir, path.Trim().Trim('"')));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException)
            {
                return "unknown";
            }
        }

        internal static Measurement Capture(string route, string workDir, Dictionary<string, string> env, bool press)
        {
            var scripts = env.Where(kv => kv.Key.EndsWith("_INPUT_SCRIPT", StringComparison.OrdinalIgnoreCase))
                .Select(kv => (kv.Key, Is: Hash(kv.Value, workDir))).Where(s => s.Is != "").ToList();
            // (more than one script: with the setting each belongs to, or two that changed places would be the same work)
            var named = scripts.Select(s => s.Is).Distinct().Count() > 1 ? scripts.Select(s => s.Key.ToUpperInvariant() + "=" + s.Is) : scripts.Select(s => s.Is).Distinct();
            return new Measurement
            {
                Trigger = route == null ? "untimed" : "route",
                RouteHash = Hash(route, workDir), ScriptHash = string.Join("+", named.OrderBy(h => h, StringComparer.Ordinal)), Press = press
            };
        }

        // A camera flight's kind since its timing waits for the game's picture (Lab 3.0.1). Flights before it (v1) were timed
        // through a black screen and read too high: never compared with these.
        internal const string Flight = "v2", LockedKind = "v3";
        internal static bool Sound(string key) => key != null && (key.StartsWith(Flight + "/") || key.StartsWith(LockedKind + "/"));

        internal string Key => Trigger == "untimed" || RouteHash == "unknown" || (ScriptHash ?? "").Contains("unknown")
            ? null : $"{(Locked ? LockedKind : string.IsNullOrEmpty(RouteHash) ? "v1" : Flight)}/{Trigger}/{Seconds}/{RouteHash}/{ScriptHash}/{(Press ? 1 : 0)}{(Blur == null ? "" : "/blur-" + Blur)}";

        internal Dictionary<string, object> Describe() => new Dictionary<string, object>
        {
            ["version"] = 1, ["trigger"] = Trigger, ["requested_seconds"] = Seconds > 0 ? (object)Seconds : null,
            ["route_sha256"] = RouteHash, ["input_sha256"] = ScriptHash, ["press"] = Press, ["key"] = Key
        };

        internal static string ForRun(string label)
        {
            var path = Path.Combine(Lab.Export, Report.BuildName(label), Report.RunName(label), "run.json");
            if (File.Exists(path))
            {
                try
                {
                    var text = U.Read(path); if (text == "") return null;   // (there, but it cannot be read)
                    var measurement = Json.At(Json.Parse(text), "measurement");
                    if (measurement != null) return Json.S(measurement, "key");
                }
                catch (Exception) { return null; }
            }
            return Legacy(U.Lines(Lab.R(label + "-switches.txt")));
        }

        // The same, from its report as already read.
        internal static string Of(object report, string label) => Json.At(report, "measurement") is { } m ? Json.S(m, "key") : Legacy(U.Lines(Lab.R(label + "-switches.txt")));

        internal static string RouteBoard(string label, string tools)
        {
            var key = ForRun(label);
            if (string.IsNullOrEmpty(key)) return null;
            var spec = U.Key(U.Lines(Lab.R(label + "-switches.txt")), "ROUTE");
            if (string.IsNullOrWhiteSpace(spec)) return null;
            var name = Path.GetFileNameWithoutExtension(spec.Trim());
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                var digest = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(key.ToUpperInvariant()));
                var id = BitConverter.ToString(digest, 0, 8).Replace("-", "");
                return "Route / " + name + " / " + (OlderVersion(key, name) ? "legacy " : "") + id + (tools == "" ? "" : " / " + tools);
            }
        }

        // (the camera flight as it was before it was locked, on a system where it now is, is of the older version as well)
        // (a benchmark whose cars differ every run is told apart on every system: MainUi.Differs)
        // (and any flight whose motion blur is not known: it most likely had it, and today's have none)
        static bool OlderVersion(string key, string route) => !Sound(key) || !key.Contains("/blur-") || (LockedTest.IsBenchmark(route) || Os.Name == "Windows" && route.Equals(LockedTest.Flight, StringComparison.OrdinalIgnoreCase)) && !key.StartsWith(LockedKind + "/");

        internal static string Legacy(string[] lines)
        {
            if (lines.Length == 0) return null;
            var route = (U.Key(lines, "ROUTE") ?? "").Trim();
            var start = (U.Key(lines, "EXTERNAL") ?? "deck").Trim();
            if (start == "world") start = "world:30";
            var input = lines.LastOrDefault(l => l.Contains("_INPUT_SCRIPT="));
            var script = input == null ? "" : input.Substring(input.IndexOf('=') + 1).Trim();
            var timing = route != "" ? "route " + route : start + " for " + Report.TimedSeconds(U.Key(lines, "TIMED")) + " s";
            return timing + "|" + script + "|" + (U.Key(lines, "PRESS") ?? "1");
        }
    }
}
