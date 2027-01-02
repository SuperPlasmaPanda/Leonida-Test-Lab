// The settings the game itself holds while it is timed, read from its memory (never written): what counts where a build's log
// says nothing. An extra only: a build that is not this version of the game, or lays it out its own way, gives nothing, and
// then nothing is said.
//   Watch   reads them when the timing starts and again when it ends, into <run>-game-settings.txt
//   Of      a run's, read back
//   Between what two setups' newest runs held differently: every comparison says it (Max, 24 Dec 2026: builds are not made alike,
//           what differs is noted, and the ranking stays as it is)
//   Confirms  what they confirm of an asked setting. They only confirm: a build can switch an effect off in its own code and
//           leave the game's setting as it was, so a different value proves nothing.
// Where they are depends on the version of the GAME, not on the build: one Version below for each. The way there is checked at
// every step (both objects must start with the address of their own class in this image), so another version reads as nothing.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Ltl
{
    static class HeldSettings
    {
        // Places from the start of the game's image (Holder, the class addresses, the sizes), and inside the manager (Block).
        sealed class Version { public string Name; public int Holder, ManagerClass, Block, BlockClass, OutputSize, RenderSize, ViewDistance; public (int At, char Kind, string Name)[] Fields; }
        // Kinds: q a quality step, b on or off, n a whole number, f a number, s the scaling mode.
        static readonly Version[] Versions =
        {
            new Version
            {
                Name = "1.0.2.1", Holder = 0xAAD3CE0, ManagerClass = 0x6194CC0, Block = 0x848, BlockClass = 0x655B9A0, OutputSize = 0xA9438CC, RenderSize = 0x99FECF8, ViewDistance = 0xA15E200,
                Fields = new[]
                {
                    (0x470, 'b', "HDR"), (0x494, 'q', "ambient lighting"), (0x498, 'n', "anisotropic filtering"), (0x49C, 'n', "wanted fps"), (0x4A0, 'q', "sun shadows"), (0x4A8, 'q', "global illumination"),
                    (0x4B0, 'q', "hair"), (0x4B4, 'q', "lighting"), (0x4B8, 'q', "local shadows"), (0x4BC, 'q', "mirrors"), (0x4C0, 'q', "particles"), (0x4C4, 'q', "reflections"), (0x4C8, 'q', "skin"),
                    (0x4CC, 'q', "anti-aliasing (TAA)"), (0x4D0, 'q', "tessellation"), (0x4D4, 'q', "textures"), (0x4D8, 'q', "volumetrics"), (0x4DC, 'q', "water"),
                    (0x4F0, 'b', "async compute"), (0x4F8, 'q', "ray tracing structure (BVH)"), (0x500, 'q', "decals"), (0x518, 'f', "grass distance"), (0x524, 'f', "level of detail"), (0x55C, 'f', "small object cut-off"),
                    (0x564, 'q', "texture streaming"), (0x56C, 'b', "motion blur"), (0x588, 'q', "ray-traced sun shadows"), (0x58C, 'q', "ray-traced local shadows"), (0x594, 's', "scaling"),
                    (0x5A8, 'b', "long shadows"), (0x5AC, 'q', "soft shadows"), (0x5B8, 'n', "reflection samples"), (0x5BC, 'q', "terrain"), (0x5C8, 'q', "trees"), (0x5E0, 'q', "volumetric lighting"),
                    (0x5E4, 'q', "volumetric ray marching"), (0x5FC, 'q', "water reflections"), (0x604, 'q', "water simulation"), (0x619, 'b', "variable rate shading"), (0x660, 'n', "frame limit"), (0x664, 'n', "vsync"),
                    // (the rest of the game's own list, 31 Dec 2026, so that builds without public code can be compared too)
                    (0x490, 'n', "gamma"), (0x4AC, 'f', "graphics preset"), (0x4F4, 'q', "light through thin surfaces"), (0x4FC, 'b', "damage models"), (0x504, 'n', "decoration texture shift"),
                    (0x508, 'q', "deep surfaces"), (0x50C, 'f', "contact shadows of the sun"), (0x514, 'q', "fur"), (0x51C, 'q', "hair memory"), (0x520, 'q', "hair simulation"),
                    (0x528, 'f', "texture distance"), (0x52C, 'f', "texture distance, fine materials"), (0x530, 'f', "texture distance, medium materials"), (0x534, 'f', "texture distance, coarse materials"),
                    (0x538, 'f', "texture distance, buildings"), (0x53C, 'f', "texture distance, objects"), (0x540, 'f', "texture distance, fine models"), (0x544, 'f', "texture distance, lone fine models"),
                    (0x548, 'f', "texture distance, distant models"), (0x54C, 'f', "texture distance, far models 1"), (0x550, 'f', "texture distance, far models 2"),
                    (0x554, 'f', "texture distance, far models 3"), (0x558, 'f', "texture distance, far models 4"), (0x560, 'n', "texture upgrades a frame"), (0x568, 'n', "lens flare size steps"),
                    (0x570, 'f', "motion blur limit"), (0x574, 'f', "motion blur strength"), (0x578, 'q', "light on particles"), (0x57C, 'q', "textures of people"), (0x580, 'q', "textures of people's things"),
                    (0x584, 'q', "depth in flat surfaces (POM)"), (0x590, 'b', "ray-traced shadows of far lights"), (0x591, 'b', "ray-traced shadows of what moves"), (0x598, 'q', "scattering volume"),
                    (0x59C, 'q', "shadows of see-through things"), (0x5A0, 'b', "tinted shadows"), (0x5A4, 'q', "grass shadows"), (0x5A9, 'b', "particle shadows"), (0x5B0, 'b', "the game's sharpening"),
                    (0x5B4, 'f', "the game's sharpening strength"), (0x5C0, 'q', "terrain shadows"), (0x5C4, 'b', "transfer queues"), (0x5CC, 'b', "tree tessellation"), (0x5D0, 'q', "far tree pictures"),
                    (0x5D4, 'f', "vehicle detail distance"), (0x5D8, 'q', "textures of vehicles"), (0x5DC, 'n', "fine vehicles at once"), (0x5E8, 'b', "fog at half the picture's size"),
                    (0x5EC, 'q', "light in water"), (0x5F0, 'n', "water reflection width"), (0x5F4, 'n', "water reflection height"), (0x5F8, 'b', "screen reflections on water"), (0x600, 'q', "water refraction"),
                    (0x608, 'q', "water waves"), (0x60C, 'q', "water tessellation"), (0x610, 'q', "textures of weapons"), (0x614, 'f', "far terrain shadows"), (0x618, 'b', "map smoothing (MSAA)"),
                    (0x61C, 'q', "time of day"), (0x620, 'f', "texture level bias"),
                },
            },
        };
        static readonly string[] Steps = { "low", "medium", "high", "ultra", "custom", "special" }, Scales = { "1/1", "1/2", "2/3", "3/4", "4/5", "5/6", "7/8", "9/10" };

        // The settings now, by name; null: not told (why: in words).
        public static Dictionary<string, string> Read(IGameMemory m, out string why)
        {
            why = "this build does not hold the game's settings where the game does";
            foreach (var v in Versions)
                foreach (long image in new[] { 0x140000000L }.Concat(m.Areas()))
                {
                    if (Manager(m, v, image) == 0) continue;
                    // (the game can be changing them on its own thread: two readings after another must be the same)
                    for (int tries = 0; tries < 5; tries++, Thread.Sleep(2))
                    {
                        var a = Once(m, v, image); var b = Once(m, v, image);
                        if (a != null && b != null && a.SequenceEqual(b)) { why = null; return a.ToDictionary(x => x.Key, x => x.Value); }
                    }
                    why = "the game's settings could not be read whole"; return null;
                }
            return null;
        }
        static long Address(IGameMemory m, long at) { var b = new byte[8]; return m.Read(at, b) ? BitConverter.ToInt64(b, 0) : 0; }
        // The settings manager of a game whose image starts here; 0: there is none.
        static long Manager(IGameMemory m, Version v, long image)
        {
            long holder = Address(m, image + v.Holder); if (holder <= 0xFFFF) return 0;
            long manager = Address(m, holder + 8); if (manager <= 0xFFFF) return 0;
            return Address(m, manager) == image + v.ManagerClass && Address(m, manager + v.Block) == image + v.BlockClass ? manager : 0;
        }
        static List<KeyValuePair<string, string>> Once(IGameMemory m, Version v, long image)
        {
            long manager = Manager(m, v, image); var b = new byte[v.Fields.Max(f => f.At) + 4]; var o = new byte[8]; var r = new byte[8]; var far = new byte[4];
            if (manager == 0 || !m.Read(manager + v.Block, b) || !m.Read(image + v.OutputSize, o) || !m.Read(image + v.RenderSize, r)) return null;
            var l = new List<KeyValuePair<string, string>>(); void Say(string name, string value) => l.Add(new KeyValuePair<string, string>(name, value));
            void Size(string name, byte[] s) { int w = BitConverter.ToInt32(s, 0), h = BitConverter.ToInt32(s, 4); if (w > 0 && h > 0 && w <= 16384 && h <= 16384) Say(name, w + "x" + h); }
            Say("game version", v.Name); Size("picture size", o); Size("drawn at", r);
            // (the number the game draws by, set from "level of detail": a build can change it and leave the setting as it was)
            if (m.Read(image + v.ViewDistance, far)) Say("view distance in use", U.F(BitConverter.ToSingle(far, 0), "0.###"));
            foreach (var (at, kind, name) in v.Fields)
            {
                int n = BitConverter.ToInt32(b, at);
                Say(name, kind == 'b' ? (b[at] == 0 ? "off" : b[at] == 1 ? "on" : "?" + b[at]) : kind == 'f' ? U.F(BitConverter.ToSingle(b, at), "0.###")
                    : kind == 'q' && n >= 0 && n < Steps.Length ? Steps[n] : kind == 's' && n >= 0 && n < Scales.Length ? Scales[n] : n.ToString(U.Inv));
            }
            return l;
        }

        // The size of the picture the game makes, from an image that StraightIn.Image found; empty: not told.
        internal static System.Drawing.Size Drawn(IGameMemory m, long image)
        {
            var o = new byte[8]; if (!m.Read(image + Versions[0].OutputSize, o)) return default; int w = BitConverter.ToInt32(o, 0), h = BitConverter.ToInt32(o, 4);
            return w >= 320 && h >= 180 && w <= 16384 && h <= 16384 ? new System.Drawing.Size(w, h) : default;
        }

        internal const string Own = "the game's own setting: ";
        static string FileOf(string label) => Lab.R(label + "-game-settings.txt");
        // Called when the timing starts; returns at once.
        public static void Watch(int pid, string label, int seconds, Func<bool> over, Action<string> told)
        {
            try { File.Delete(FileOf(label)); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            var t = new Thread(() =>
            {
                try
                {
                    using (var m = Os.GameMemory.Open(pid))
                    {
                        if (m == null) return; var start = Read(m, out var why); if (start == null) { told($"{label}: the game's own settings were not read: {why}"); return; }
                        Save(label, start); for (var t0 = System.Diagnostics.Stopwatch.StartNew(); t0.ElapsedMilliseconds < seconds * 1000L && !over();) Thread.Sleep(250);   // (a flight is over long before the most its recording may take)
                        var end = Read(m, out _); if (end == null) return;
                        var changed = end.Where(x => !start.TryGetValue(x.Key, out var was) || was != x.Value).Select(x => $"{x.Key}: {(start.TryGetValue(x.Key, out var was) ? was : "-")} to {x.Value}").ToList();
                        // (a build that scales as it goes draws at another size every moment: no setting was changed)
                        if (changed.Any(c => !c.StartsWith("drawn at"))) told($"{label}: the game's settings changed while it was timed: " + string.Join(", ", changed));
                    }
                }
                catch (Exception e) { Diagnostics.Log("game settings", e, label); }
            }) { IsBackground = true, Name = "game settings" };
            t.Start();
        }
        internal static void Save(string label, Dictionary<string, string> s) => File.WriteAllLines(FileOf(label), s.Select(x => x.Key + "=" + x.Value));
        public static Dictionary<string, string> Of(string label)
        {
            var d = new Dictionary<string, string>(); if (string.IsNullOrEmpty(label)) return d;
            foreach (var l in U.Lines(FileOf(label))) { int i = l.IndexOf('='); if (i > 0) d[l.Substring(0, i)] = l.Substring(i + 1); }
            return d;
        }
        // The newest run's that has them, of a setup's runs (Setup.Labels).
        public static Dictionary<string, string> Newest(string labels) => Of(labels.Split('|').LastOrDefault(l => File.Exists(FileOf(l))));
        // unread: what to say when one of them (or both) has none, so that nobody takes them for the same; null: both were read.
        public static List<(string Name, string A, string B)> Between(string labelsA, string labelsB, out string unread)
        {
            var a = Newest(labelsA); var b = Newest(labelsB);
            unread = a.Count > 0 && b.Count > 0 ? null : $"The game's own settings were not read in {(a.Count > 0 ? "B" : b.Count > 0 ? "A" : "A and B")}: more can differ.";
            return a.Where(x => b.TryGetValue(x.Key, out var v) && v != x.Value).Select(x => (x.Key, x.Value, b[x.Key])).ToList();
        }
        // rule: a CheckRule's name; asked: its value(s), small letters. null: they confirm nothing.
        public static string Confirms(string rule, string asked, Dictionary<string, string> game)
        {
            bool off = CheckRule.Off(asked), on = asked == "1" || asked == "on" || asked == "true"; string v;
            if (rule == "Motion blur" && game.TryGetValue("motion blur", out v) && (off && v == "off" || on && v == "on")) return Own + "motion blur " + v;
            if (rule == "Picture size" && Regex.Match(asked, @"^\d{3,4}x\d{3,4}$") is { Success: true } size && game.TryGetValue("picture size", out v) && v == size.Value) return Own + "picture size " + v;
            return null;
        }
    }
}
