// A build's own settings file (key = value lines, ; comments, [section] headers): sets keys in place, adds the ones missing.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class Ini
    {
        // The settings files this program reads in a save's folder: settings.ini, and settings-native.ini where it names that one (VOID's Native
        // engine reads nothing else, so motion blur stayed on in it, 31 Dec 2026).
        public const string Native = "settings-native.ini";
        public static List<string> InSave(string save, string exe) =>
            new[] { "settings.ini", !string.IsNullOrEmpty(exe) && File.Exists(exe) && ExeWords.Has(exe, Native, true) ? Native : null }.Where(f => f != null).Select(f => Path.Combine(save, "7952987A", f)).ToList();

        // spec: "key = value; key = value". An existing key keeps its place (and its section); a new one goes at the end.
        public static void Set(string file, string spec, Action<string> say)
        {
            var lines = File.Exists(file) ? File.ReadAllLines(file).ToList() : new List<string>();
            var done = new List<string>();
            foreach (var part in spec.Split(';').Select(p => p.Trim()).Where(p => p.Contains("=")))
            {
                var kv = part.Split(new[] { '=' }, 2); string k = kv[0].Trim(), v = kv[1].Trim();
                int at = lines.FindIndex(l => Regex.IsMatch(l, @"^\s*" + Regex.Escape(k) + @"\s*="));
                if (at >= 0) lines[at] = $"{k} = {v}"; else lines.Add($"{k} = {v}");
                done.Add($"{k} = {v}");
            }
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllLines(file, lines);
            say?.Invoke($"settings file of this run ({Path.GetFileName(file)}): " + string.Join(", ", done));
        }
    }
}
