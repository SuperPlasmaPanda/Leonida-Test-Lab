// The Lab's own files that a Windows download has lying in its folders, and the one-file Linux program carries inside: the pictures the
// benchmark's spot is known by, the camera turn, the camera flights, and the names of the card's work. Written into the Lab's folder when it is opened.
using System;
using System.IO;

namespace Ltl
{
    public static class ShippedFiles
    {
        public static void Unpack()
        {
            foreach (var picture in new[] { "deck-1.jpg", "deck-2.jpg", "deck-3.jpg" }) Write(picture, Path.Combine(Lab.AppDir, "Deck", picture), true);
            foreach (var route in new[] { "virage-downtown-60s.txt", "route-menu-only.txt" }) Write(route, Path.Combine(RouteBench.Shipped, route), true);
            Write("world-spin.txt", Path.Combine(Lab.AppDir, "world-spin.txt"), true);
            // (the game profiles the camera flight finds the game's script loop and commands by, as VISE's on Windows)
            foreach (var profile in new[] { "1.0.2.1.json", "natives.1.0.2.1.json", "phases.1.0.2.1.txt" }) Write(profile, Path.Combine(RouteBench.Shipped, "script-host", "profiles", profile), true);
            Write("passes.txt", CardNames.PassFile, false);   // (the Lab adds names of its own there: only a first file)
        }
        static void Write(string name, string file, bool renew)
        {
            if (File.Exists(file) && !renew) return;
            byte[] bytes; using (var s = typeof(ShippedFiles).Assembly.GetManifestResourceStream("Ltl.shipped." + name)) { bytes = new byte[s.Length]; s.ReadExactly(bytes); }
            if (File.Exists(file) && File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllBytes(file + ".new", bytes); File.Move(file + ".new", file, true);
        }
    }
}
