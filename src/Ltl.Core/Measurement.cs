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
        public string RouteHash, ScriptHash;
        public bool Press;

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
                .Select(kv => Hash(kv.Value, workDir)).Where(h => h != "").Distinct().OrderBy(h => h, StringComparer.Ordinal);
            return new Measurement
            {
                Trigger = route == null ? "untimed" : "route",
                RouteHash = Hash(route, workDir), ScriptHash = string.Join("+", scripts), Press = press
            };
        }

        // A camera flight's kind since its timing waits for the game's picture (Lab 3.0.1). Flights before it (v1) were timed
        // through a black screen and read too high: never compared with these.
        internal const string Flight = "v2";

        internal string Key => Trigger == "untimed" || RouteHash == "unknown" || ScriptHash.Contains("unknown")
            ? null : $"{(string.IsNullOrEmpty(RouteHash) ? "v1" : Flight)}/{Trigger}/{Seconds}/{RouteHash}/{ScriptHash}/{(Press ? 1 : 0)}";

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
                    var measurement = Json.At(Json.Parse(File.ReadAllText(path)), "measurement");
                    if (measurement != null) return Json.S(measurement, "key");
                }
                catch (Exception) { return null; }
            }
            return Legacy(U.Lines(Lab.R(label + "-switches.txt")));
        }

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
                return "Route / " + name + " / " + (key.StartsWith(Flight + "/") ? "" : "legacy ") + id + (tools == "" ? "" : " / " + tools);
            }
        }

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
