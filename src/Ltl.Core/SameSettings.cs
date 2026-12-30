// The settings a person compares builds by (resolution, upscaler, frame cap...), found in any build and written in that
// build's own names and words: shown for every build side by side, and set the same for all of them (Ui/AllSettings.cs).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class SameSettings
    {
        public class Setting
        {
            public string Id, Label; public string[] Names;   // (Names: what builds call it after their prefix, the first one found is taken)
            public bool Tests;                                // (a test may have it too: tests stay uncapped, with no made-up frames)
            public (string Value, string Shown)[] Choices;
        }
        static readonly (string, string)[] OnOff = { ("on", "On"), ("off", "Off") };
        public static readonly Setting[] All =
        {
            new Setting { Id = "resolution", Label = "Resolution", Names = new[] { "RESOLUTION" }, Tests = true, Choices = new[] { ("1280x720", "1280 × 720"), ("1920x1080", "1920 × 1080"), ("2560x1440", "2560 × 1440"), ("3840x2160", "3840 × 2160") } },
            new Setting { Id = "upscaler", Label = "Upscaler", Names = new[] { "UPSCALER" }, Tests = true, Choices = new[] { ("dlss", "DLSS"), ("fsr", "AMD FSR"), ("xess", "Intel XeSS"), ("off", "Off (native)") } },
            new Setting { Id = "scale", Label = "Render scale", Names = SettingName.Scales, Tests = true, Choices = new[] { ("0.6667", "Quality"), ("0.58", "Balanced"), ("0.5", "Performance") } },
            new Setting { Id = "rr", Label = "Ray Reconstruction", Names = new[] { "RAY_RECONSTRUCTION", "DLSS_RR", "RR" }, Tests = true, Choices = OnOff },
            new Setting { Id = "hdr", Label = "HDR", Names = new[] { "HDR" }, Tests = true, Choices = OnOff },
            new Setting { Id = "framegen", Label = "Frame generation", Names = new[] { "FRAME_GENERATION", "FRAME_GEN" }, Choices = new[] { ("2x", "2x"), ("off", "Off") } },
            new Setting { Id = "cap", Label = "Frame cap", Names = SettingName.Caps, Choices = new[] { ("30", "30"), ("40", "40"), ("60", "60"), ("120", "120"), ("off", "No cap") } },
            new Setting { Id = "vsync", Label = "V-sync", Names = new[] { "VSYNC" }, Choices = OnOff },
            new Setting { Id = "blur", Label = "Motion blur", Names = new[] { "MOTION_BLUR" }, Choices = OnOff },
        };
        public static Setting Of(string id) => All.First(s => s.Id == id);

        // One build, as far as this needs it. Has: a word in its program; Names: a setting's exact name there; Now: the value the
        // game would get for a setting ("" = the build tells none).
        public class Build { public string Prefix; public Func<string, bool> Has, Names; public Func<string, string> Now = _ => ""; }

        // The build's own setting for it, or null. The game itself has a motion blur switch, in every build (INI:, written into its settings file).
        public static string Key(Setting s, Build b) => s.Names.Select(n => b.Prefix + n).FirstOrDefault(k => b.Names(k) || b.Now(k) != "") ?? (s.Id == "blur" ? GameBlur : null);
        public const string GameBlur = "INI:MOTION_BLUR";
        const string DlssRr = "dlss-rr";
        // (Ray Reconstruction is a value of the upscaler in many builds)
        static string RrIn(Build b) => b.Prefix + "UPSCALER" is var k && b.Names(k) && b.Has(DlssRr) ? k : null;
        static bool Yes(string v) => Regex.IsMatch(v ?? "", "^(1|on|true|yes)$", RegexOptions.IgnoreCase);
        static bool No(string v) => Regex.IsMatch(v ?? "", "^(0|off|false|no|none|disabled)$", RegexOptions.IgnoreCase);

        // What the build has for it now, as a person reads it. null: the build has no such setting; "": it has, and says no value.
        public static string Shown(Setting s, Build b)
        {
            var key = Key(s, b); if (s.Id == "rr" && key == null) { key = RrIn(b); if (key == null) return null; var u = b.Now(key); return u == "" ? "" : u.Equals(DlssRr, StringComparison.OrdinalIgnoreCase) ? "On" : "Off"; }
            if (key == null) return null; var v = b.Now(key).Trim(); if (v == "") return "";
            if (s.Id == "cap") return Community.NoCap(v) ? "No cap" : v;
            if (s.Id == "upscaler" && v.Equals(DlssRr, StringComparison.OrdinalIgnoreCase)) return "DLSS";
            if (s.Id == "resolution") return Regex.Replace(v, @"^(\d+)\s*[xX×]\s*(\d+)$", "$1 × $2");
            if (s.Choices == OnOff || s.Id == "framegen") { if (Yes(v)) return "On"; if (No(v)) return "Off"; }
            if (s.Id == "scale" && U.TryD(v, out var n)) return s.Choices.FirstOrDefault(c => U.TryD(c.Value, out var x) && Math.Abs(x - n) < 0.006).Shown ?? (n is > 0 and <= 1 ? Math.Round(n * 100) + "%" : v);
            var known = s.Choices.FirstOrDefault(c => c.Value.Equals(v, StringComparison.OrdinalIgnoreCase)).Shown; return known ?? (Regex.IsMatch(v, "^[a-z][a-z ]+$") ? char.ToUpperInvariant(v[0]) + v.Substring(1) : v);
        }

        // The picks (id, value) in this build's names and words: KEY, value. missing: what it does not have, by label.
        public static List<KeyValuePair<string, string>> Lines(IDictionary<string, string> picks, Build b, bool forTest, List<string> missing = null)
        {
            var l = new List<KeyValuePair<string, string>>(); void put(string k, string v) { l.RemoveAll(x => x.Key == k); l.Add(new KeyValuePair<string, string>(k, v)); }
            foreach (var s in All)
            {
                if (!picks.TryGetValue(s.Id, out var want) || string.IsNullOrEmpty(want) || (forTest && !s.Tests)) continue;
                var key = Key(s, b); string v = null;
                if (s.Id == "rr" && key == null) { if (RrIn(b) is string up) Rr(up, want); else missing?.Add(s.Label); continue; }
                if (key != null) v = Word(s, key, want, b);
                if (v == null) missing?.Add(s.Label); else put(key, v);
            }
            return l;

            // On picks the upscaler that has it, unless another maker's was picked; off leaves plain DLSS, and only where it was on.
            void Rr(string up, string want)
            {
                int at = l.FindIndex(x => x.Key == up); var now = at >= 0 ? l[at].Value : b.Now(up);
                if (want == "on") { if (at < 0 || now == "dlss") put(up, DlssRr); else missing?.Add(Of("rr").Label); }
                else if (now.Equals(DlssRr, StringComparison.OrdinalIgnoreCase)) put(up, "dlss");
            }
        }
        // A value in the build's own words, or null where it has none for it. (1 and 0 are what every on/off takes; Ray
        // Reconstruction's short names are read as a word)
        static string Word(Setting s, string key, string want, Build b)
        {
            if (s.Id == "upscaler") return want == "off" || b.Has(want) ? want : null;
            if (s.Id == "cap") return want != "off" ? want : b.Has(Community.ByNumber) ? "1000" : b.Has("unlimited") ? "unlimited" : "0";
            if (s.Choices != OnOff || key.EndsWith("RR")) return want;
            return want == "on" ? "1" : "0";
        }
        // Every name the picks can go by in this build: what "each build's own" takes back.
        public static List<string> Keys(Setting s, Build b) => new[] { Key(s, b), s.Id == "rr" ? RrIn(b) : null }.Where(k => k != null).ToList();

        // What a test takes of a build's own Play settings: its picture (size, upscaler, scale, Ray Reconstruction, HDR), as far as had
        // doesn't say it already. An empty value means Play passes none.
        public static List<KeyValuePair<string, string>> FromPlay(IDictionary<string, string> play, Build b, IEnumerable<string> had)
        {
            var taken = new HashSet<string>(had, StringComparer.OrdinalIgnoreCase);
            return All.Where(s => s.Tests).SelectMany(s => Keys(s, b)).Where(k => !taken.Contains(k) && play.TryGetValue(k, out var v) && v.Trim() != "").Distinct().Select(k => new KeyValuePair<string, string>(k, play[k].Trim())).ToList();
        }

        // What tests start from (Settings.txt, SameForTests=resolution=2560x1440;hdr=off). Empty: each test as its build has it.
        public static Dictionary<string, string> Read(string kept) => (kept ?? "").Split(';').Select(x => x.Split(new[] { '=' }, 2)).Where(p => p.Length == 2 && p[1].Trim() != "" && All.Any(s => s.Id == p[0].Trim()))
            .GroupBy(p => p[0].Trim()).ToDictionary(g => g.Key, g => g.Last()[1].Trim());
        public static string Write(IDictionary<string, string> picks) => string.Join(";", All.Where(s => picks.TryGetValue(s.Id, out var v) && !string.IsNullOrEmpty(v)).Select(s => s.Id + "=" + picks[s.Id]));
    }
}
