// A test's key script in the words of a build that does not read the VIctory family's script files.
//
// The Lab writes one kind of script, a file of lines like "8s press a" and "5s stick r 0.6 0" (a stick stays held until its
// next line). A pack with keys=masks names a build whose setting <PREFIX>INPUT_SCRIPT is the presses themselves,
// "<button mask, hex>@<second>[+<seconds held>]" with commas between, and whose <PREFIX>INPUT_STICKS is the sticks,
// "<L|R><x>:<y>@<second>+<seconds held>".
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class KeyScripts
    {
        // The Xbox controller's buttons as GameInput numbers them.
        static readonly Dictionary<string, int> Buttons = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["menu"] = 0x1, ["start"] = 0x1, ["view"] = 0x2, ["back"] = 0x2, ["a"] = 0x4, ["b"] = 0x8, ["x"] = 0x10, ["y"] = 0x20,
            ["up"] = 0x40, ["down"] = 0x80, ["left"] = 0x100, ["right"] = 0x200, ["lb"] = 0x400, ["rb"] = 0x800, ["ls"] = 0x1000, ["rs"] = 0x2000
        };
        const double HeldToTheEnd = 36000;   // (a stick no later line lets go: ten hours, longer than any test)

        // Some builds take keys only while their window is in front, so the Lab's Enter is lost as soon as a person works in another one (Engine Hook
        // Enhanced 3.3 stood at its account page for it). One that names <PREFIX>KEYS_FILE reads presses from a file as it grows, in front or not:
        // it gets one, and the Lab writes each press there too. A line: the key, seconds held, seconds from now.
        internal const string KeysFile = "KEYS_FILE";
        internal static bool GiveFile(string exe, string prefix, string file, Dictionary<string, string> env)
        {
            if (string.IsNullOrEmpty(prefix) || env.ContainsKey(prefix + KeysFile) || !ExeWords.Names(exe, prefix + KeysFile, true)) return false;
            File.WriteAllText(file, ""); env[prefix + KeysFile] = file; return true;
        }
        internal static void Press(string file) => File.AppendAllText(file, "Enter 0.12 0\n");

        // The script's file named in env, turned into what this kind of build reads. Nothing for a build that reads the file.
        internal static void ForBuild(Engine eng, Dictionary<string, string> env)
        {
            var key = eng?.Env + "INPUT_SCRIPT";
            if (eng == null || !eng.KeyMasks || !env.TryGetValue(key, out var file) || string.IsNullOrEmpty(file)) return;
            if (!File.Exists(file)) return;   // (a test's own line, already in the build's words)
            var said = Masks(File.ReadAllLines(file));
            env[key] = said.Presses;
            if (said.Sticks != "" && !env.ContainsKey(eng.Env + "INPUT_STICKS")) env[eng.Env + "INPUT_STICKS"] = said.Sticks;
        }

        internal static (string Presses, string Sticks) Masks(IEnumerable<string> script)
        {
            var presses = new List<string>(); var sticks = new List<(string Side, double At, double X, double Y)>();
            foreach (var raw in script)
            {
                var line = raw.Split('#')[0].Trim(); if (line == "") continue;
                var w = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (w.Length == 3 && Second(w[0], out var at) && w[1] == "press" && Buttons.TryGetValue(w[2], out var mask))
                    presses.Add($"{mask:x}@{Said(at)}");
                else if (w.Length == 5 && Second(w[0], out at) && w[1] == "stick" && (w[2] == "l" || w[2] == "r") && U.TryD(w[3], out var x) && U.TryD(w[4], out var y))
                    sticks.Add((w[2].ToUpperInvariant(), at, x, y));
                else throw new InvalidDataException($"the key script's line \"{line}\" cannot be said to this kind of build");
            }
            var held = sticks.Where(s => s.X != 0 || s.Y != 0).Select(s =>
            {
                var next = sticks.Where(o => o.Side == s.Side && o.At > s.At).Select(o => o.At).DefaultIfEmpty(s.At + HeldToTheEnd).Min();
                return $"{s.Side}{Said(s.X)}:{Said(s.Y)}@{Said(s.At)}+{Said(next - s.At)}";
            });
            return (string.Join(",", presses), string.Join(",", held));
        }

        static bool Second(string word, out double at) { at = 0; return word.EndsWith("s", StringComparison.Ordinal) && U.TryD(word.Substring(0, word.Length - 1), out at); }
        static string Said(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
