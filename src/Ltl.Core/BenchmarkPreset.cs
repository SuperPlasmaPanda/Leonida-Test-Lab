using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    internal sealed class BenchmarkPreset
    {
        internal string Name { get; }
        internal string Mode { get; }
        internal string[] Settings { get; }
        static string Root => Path.Combine(Lab.Data, "Benchmark presets");
        // Settings of tools taken out (PIX, in 3.0): presets saved before keep loading, without them.
        static readonly HashSet<string> Retired = new HashSet<string>(new[] { "PIX", "PIXGPU" }, StringComparer.Ordinal);

        BenchmarkPreset(string name, string mode, string[] settings)
        {
            Name = name;
            Mode = mode;
            Settings = settings;
        }

        internal static List<string> Parse(string input)
        {
            var lines = (input ?? "").Split('\n');
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var values = new List<string>();
            foreach (var raw in lines)
            {
                var line = raw.Trim().TrimStart('\uFEFF');
                if (line.Length == 0 || line.StartsWith("#")) continue;
                var key = QueueCheck.Key(line);
                if (key != null && Retired.Contains(key)) continue;
                if (key == null || !(QueueCheck.TestOptions.Contains(key) || QueueCheck.GameSetting(key) || QueueCheck.PassedAsIs(key)))
                    throw new InvalidDataException("Unsupported benchmark setting " + line);
                if (!seen.Add(key)) throw new InvalidDataException("Duplicate benchmark setting " + key);
                values.Add(line);
            }
            return values;
        }

        internal static List<string> WithDefaults(IEnumerable<string> settings, bool freezeTools)
        {
            var result = settings.ToList();
            // (a preset keeps the Lab's own script of its test: the menu's for a flight, the camera's for the deck. Another test picked over it, the runner takes that test's own)
            if (U.Key(result, "INPUT_SCRIPT") is string kept && Paths.In(kept, Path.Combine(Root, "files")) &&
                U.Leaf(kept) == (Runner.UsesMenuInput(U.Key(result, "EXTERNAL") ?? Runner.TurningStart, !string.IsNullOrWhiteSpace(U.Key(result, "ROUTE"))) ? "world-spin.txt" : "menu-input.txt"))
                result.RemoveAll(l => QueueCheck.Key(l) == "INPUT_SCRIPT");
            void AddDefault(string key, string value)
            {
                if (U.Key(result, key) == null) result.Add(key + "=" + value);
            }
            AddDefault("TIMED", Lab.GetInt("TimedSeconds", 20, 10, 180).ToString(U.Inv));
            AddDefault("EXTERNAL", Runner.TurningStart);
            if (freezeTools)
            {
                AddDefault("WPR", RunTools.On("wpr") ? RunTools.WprProfiles : "0");
                AddDefault("WPR_CSV", "0");
                AddDefault("RGP", RunTools.On("rgp") ? "1" : "0");
                AddDefault("NVSMI", RunTools.On("nvidia-smi") ? "1" : "0");
            }
            return result;
        }

        internal static string[] Names() => !Directory.Exists(Root) ? new string[0] :
            Directory.GetFiles(Root, "*.json").Select(Path.GetFileNameWithoutExtension).OrderBy(s => s).ToArray();

        static string PathFor(string name)
        {
            if (!Regex.IsMatch(name ?? "", @"^[\p{L}\p{N}][\p{L}\p{N} _-]{0,49}$") || name != name.Trim() || name.Equals("Current settings", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Use up to 50 letters, numbers, spaces, dashes or underscores.");
            return Path.Combine(Root, name + ".json");
        }

        internal static BenchmarkPreset Load(string name)
        {
            var data = Json.Parse(File.ReadAllText(PathFor(name)));
            string mode = Json.S(data, "console");
            if (Json.S(data, "version") != "1" || (mode != "series-x" && mode != "series-s"))
                throw new InvalidDataException("Unknown benchmark preset format.");
            var settings = Parse(string.Join("\n", Json.L(data, "settings"))).ToArray();
            string basePath = Path.Combine(Root, "files") + Path.DirectorySeparatorChar;
            for (int i = 0; i < settings.Length; i++)
            {
                var line = settings[i];
                var key = QueueCheck.Key(line);
                if (key != "ROUTE" && !key.EndsWith("INPUT_SCRIPT", StringComparison.Ordinal)) continue;
                var file = QueueCheck.Value(line);
                if (file == "") continue;
                var full = Path.GetFullPath(file);
                if (!full.StartsWith(basePath, StringComparison.OrdinalIgnoreCase))
                {
                    // (the Lab was moved or renamed since: its copy came along, under the same checksum and name)
                    var parts = file.Split('\\', '/'); var here = parts.Length < 2 ? "" : Path.Combine(basePath, parts[parts.Length - 2], parts[parts.Length - 1]);
                    if (File.Exists(here)) { full = here; settings[i] = key + "=" + here; }
                }
                if (!full.StartsWith(basePath, StringComparison.OrdinalIgnoreCase) || !File.Exists(full) ||
                    !string.Equals(Path.GetFileName(Path.GetDirectoryName(full)), StagedFile.Hash(full), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("The route or input script in this preset is missing or changed.");
            }
            return new BenchmarkPreset(name, mode, settings);
        }

        internal static BenchmarkPreset Save(string name, string mode, IEnumerable<string> input, string tree)
        {
            var path = PathFor(name);
            if (mode != "series-x" && mode != "series-s") throw new InvalidDataException("Choose a console mode.");
            var settings = WithDefaults(Parse(string.Join("\n", input)), true);
            var errors = QueueCheck.Problems(new[] { "preset-validation-r1", "REPO=" + tree, "ARGS=--console " + mode }.Concat(settings).ToList());
            if (errors.Count != 0) throw new InvalidDataException(string.Join("\n", errors));
            if (!int.TryParse(U.Key(settings, "TIMED"), out int seconds) || seconds < 10 || seconds > 180)
                throw new InvalidDataException("TIMED must be between 10 and 180 seconds.");
            var route = U.Key(settings, "ROUTE");
            if (!settings.Any(line => QueueCheck.Key(line).EndsWith("INPUT_SCRIPT", StringComparison.Ordinal)) &&
                U.Key(settings, "PRESS") != "0")
            {
                if (Runner.UsesMenuInput(U.Key(settings, "EXTERNAL"), !string.IsNullOrWhiteSpace(route)))
                    settings.Add("INPUT_SCRIPT=" + Store("menu-input.txt", System.Text.Encoding.UTF8.GetBytes(Runner.MenuInputScript())));
                else
                {
                    var spin = Path.Combine(Lab.Data, "Presets", "world-spin.txt");
                    if (!File.Exists(spin)) spin = Path.Combine(Lab.AppDir, "world-spin.txt");
                    if (File.Exists(spin)) settings.Add("INPUT_SCRIPT=" + spin);
                    else settings.Add("INPUT_SCRIPT="); // Keep the current no-script choice.
                }
            }
            for (int i = 0; i < settings.Count; i++)
            {
                var key = QueueCheck.Key(settings[i]);
                if (key != "ROUTE" && !key.EndsWith("INPUT_SCRIPT", StringComparison.Ordinal)) continue;
                var value = QueueCheck.Value(settings[i]).Trim('"');
                if (value.Length == 0) continue;
                var source = Path.IsPathRooted(value) ? value : Path.Combine(tree, value);
                if (key == "ROUTE" && !File.Exists(source)) source = Runner.RouteFile(value);
                var file = new FileInfo(source);
                if (!file.Exists || file.Length > 1024 * 1024)
                    throw new IOException("Preset route and input files must exist and be at most 1 MB. Check " + value);
                settings[i] = key + "=" + Store(file.Name, File.ReadAllBytes(file.FullName));
            }
            RunExport.WriteIndex(path, Json.Write(new Dictionary<string, object>
            {
                ["version"] = 1, ["console"] = mode, ["settings"] = settings.ToArray()
            }));
            return new BenchmarkPreset(name, mode, settings.ToArray());
        }

        static string Store(string name, byte[] contents)
        {
            string hash;
            using (var sha = System.Security.Cryptography.SHA256.Create())
                hash = BitConverter.ToString(sha.ComputeHash(contents)).Replace("-", "");
            var dir = Path.Combine(Root, "files", hash);
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, name);
            if (File.Exists(path))
            {
                if (StagedFile.Hash(path) != hash) throw new IOException("A stored preset file was changed. " + path);
            }
            else
            {
                try { using (var f = File.Open(path, FileMode.CreateNew)) f.Write(contents, 0, contents.Length); }
                catch (IOException) when (File.Exists(path) && StagedFile.Hash(path) == hash) { }
            }
            return path;
        }
    }
}
