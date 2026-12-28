// The overlay's key in a game that draws with Wayland, on COSMIC. A Wayland desktop gives every key to the window in front
// alone, and COSMIC has no service through which a program may take a key (the GlobalShortcuts portal). Its own keyboard
// shortcuts can run a command, and COSMIC reads them again as soon as their file changes. So while such a game has the
// keyboard, the Test Lab adds one shortcut there, for the overlay's key, whose command touches a file the Lab watches; once
// the game loses the keyboard, or the overlay closes, it takes the shortcut out again. On Windows the key is taken the same
// way (RegisterHotKey, while the game has the keyboard). One left behind by a Test Lab that ended without cleaning up is
// taken out at the next start.
// The person's own shortcuts in that file are kept as they are: only the line whose command names the Lab's file is
// written or taken out, and a key the person already uses is not taken (said in the events instead).
// The file is changed in place, never written as a new file and renamed: COSMIC watches the file it opened, and sees no
// change made by a rename (tried 21 Dec 2026, on a COSMIC of its own on the Lab's private screen).
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Ltl
{
    static class CosmicShortcut
    {
        public static bool Here => (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "").Split(':').Any(x => x.Equals("COSMIC", StringComparison.OrdinalIgnoreCase));
        static string ConfigHome => Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } c ? c : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        internal static string FileOf(string configHome) => Path.Combine(configHome, "cosmic", "com.system76.CosmicSettings.Shortcuts", "v1", "custom");
        // The file the shortcut's command touches: in the person's runtime folder, which only they can write to.
        public static string Signal => Path.Combine(Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } r ? r : Path.GetTempPath(), "leonida-test-lab-overlay-key");
        const string Mark = "leonida-test-lab-overlay-key";
        static readonly Regex Ours = new Regex(@"[ \t]*\(\s*modifiers:\s*\[[^\]]*\],\s*key:\s*""[^""]*"",?\s*\)\s*:\s*Spawn\(""[^""]*" + Mark + @"[^""]*""\),?[ \t]*\r?\n?");
        static readonly Regex Entry = new Regex(@"\(\s*modifiers:\s*\[([^\]]*)\],\s*(?:keycode:[^,)]*,\s*)?key:\s*""([^""]*)""(?:\s*,\s*(?:keycode:[^,)]*|description:\s*(?:None|Some\(""(?:[^""\\]|\\.)*""\))))*\s*,?\s*\)\s*:");   // (COSMIC's settings give a person's own ones a description)

        // COSMIC's names: modifiers Super, Ctrl, Alt, Shift; the key by its xkb name ("grave", "F8", "o").
        // mods, vk: Windows' numbers for them (OverlayKey): 1 Alt, 2 Ctrl, 4 Shift, 8 the Windows key.
        internal static string[] Mods(uint mods) => new[] { (8u, "Super"), (2u, "Ctrl"), (1u, "Alt"), (4u, "Shift") }.Where(m => (mods & m.Item1) != 0).Select(m => m.Item2).ToArray();
        [DllImport("libxkbcommon.so.0")] static extern int xkb_keysym_get_name(uint sym, byte[] buffer, UIntPtr size);
        internal static string KeyName(uint vk) { var b = new byte[64]; int n = xkb_keysym_get_name(X11Windows.Sym((int)vk), b, new UIntPtr((uint)b.Length)); var s = n > 0 ? System.Text.Encoding.ASCII.GetString(b, 0, Math.Min(n, b.Length - 1)) : ""; return s.Length == 1 ? s.ToLowerInvariant() : s; }

        // The file's text with the Lab's shortcut put in, or null and why not.
        internal static string With(string text, string[] mods, string key, string signal, out string whyNot)
        {
            whyNot = null; text = Without(string.IsNullOrWhiteSpace(text) ? "{\n}\n" : text);
            foreach (Match m in Entry.Matches(text))
            {
                var theirs = m.Groups[1].Value.Split(',').Select(x => x.Trim()).Where(x => x != "").OrderBy(x => x).ToArray();
                if (m.Groups[2].Value.Equals(key, StringComparison.OrdinalIgnoreCase) && theirs.SequenceEqual(mods.OrderBy(x => x))) { whyNot = $"COSMIC already has a shortcut of its person's on {string.Join("+", mods.Append(key))}"; return null; }
            }
            int end = text.LastIndexOf('}'); if (end < 0) { whyNot = "COSMIC's shortcuts file is not as expected (no closing brace)"; return null; }
            string nl = text.Contains("\r\n") ? "\r\n" : "\n";
            var entry = "    (" + nl + "        modifiers: [" + (mods.Length == 0 ? "" : nl + string.Concat(mods.Select(x => "            " + x + "," + nl)) + "        ") + "]," + nl
                + "        key: \"" + key + "\"," + nl + "    ): Spawn(\"touch " + signal + "\")," + nl;
            var before = text.Substring(0, end).TrimEnd(' ', '\t'); if (!before.EndsWith("\n")) before += nl;
            var last = before.TrimEnd(); if (last.EndsWith(")") || last.EndsWith("\"") || Regex.IsMatch(last, @"\w$")) before = last + "," + before.Substring(last.Length);   // (written by hand, without the last comma: COSMIC could not read the whole file)
            return before + entry + text.Substring(end);
        }
        internal static string Without(string text) => Ours.Replace(text, "");

        // Put in (on) or taken out (off). null when done, else why not.
        public static string Set(bool on, uint mods = 0, uint vk = 0)
        {
            var file = FileOf(ConfigHome);
            try
            {
                var text = File.Exists(file) ? File.ReadAllText(file) : "";
                string next;
                if (on) { var key = KeyName(vk); if (key == "") return "the key has no name COSMIC knows"; next = With(text, Mods(mods), key, Signal, out var whyNot); if (next == null) return whyNot; }
                else { if (!text.Contains(Mark)) return null; next = Without(text); }
                if (next == text) return null;
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                using (var f = new FileStream(file, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite)) { var utf = new System.Text.UTF8Encoding(false); var b = utf.GetBytes(next);
                    try { f.Write(b, 0, b.Length); f.SetLength(b.Length); f.Flush(true); }
                    catch { b = utf.GetBytes(text); f.Position = 0; f.Write(b, 0, b.Length); f.SetLength(b.Length); throw; }   // (a full disk: the person's own shortcuts as they were, in the room they had)
                }   // (in place: see the top)
                return null;
            }
            catch (Exception ex) { return "COSMIC's shortcuts file could not be changed: " + ex.Message; }
        }
        // At start: one left behind by a Test Lab that ended without taking it out.
        public static void LeftOver() { if (!Here) return; try { var file = FileOf(ConfigHome); if (File.Exists(file) && File.ReadAllText(file).Contains(Mark)) { var why = Set(false); Runner.Event(why == null ? "overlay: its key's COSMIC shortcut, left from the last time, taken out" : "overlay: its key's COSMIC shortcut, left from the last time, could not be taken out: " + why); } } catch (Exception skipped) { Diagnostics.Skipped(skipped); } }
    }
}
