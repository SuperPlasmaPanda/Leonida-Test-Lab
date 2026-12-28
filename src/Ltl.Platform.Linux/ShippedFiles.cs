// The Lab's own files that a Windows download has lying in its folders, and the one-file Linux program carries inside: the pictures the
// benchmark's spot is known by, the camera turn, the camera flights, and the names of the card's work. Written into the Lab's folder when it is opened.
using System;
using System.IO;
using System.Linq;

namespace Ltl
{
    public static class ShippedFiles
    {
        public static void Unpack()
        {
            foreach (var picture in new[] { "deck-1.jpg", "deck-2.jpg", "deck-3.jpg" }) Write(picture, Path.Combine(Lab.AppDir, "Deck", picture), true);
            foreach (var route in Routes) Write("route." + route, Path.Combine(RouteBench.Shipped, route), true);
            Write("world-spin.txt", Path.Combine(Lab.AppDir, "world-spin.txt"), true);
            // (the game profiles the camera flight finds the game's script loop and commands by, as VISE's on Windows)
            foreach (var profile in new[] { "1.0.2.1.json", "natives.1.0.2.1.json", "phases.1.0.2.1.txt" }) Write(profile, Path.Combine(RouteBench.Shipped, "script-host", "profiles", profile), true);
            Save();
            Write("passes.txt", CardNames.PassFile, false);   // (the Lab adds names of its own there: only a first file)
        }
        // The save every benchmark starts from, which a Windows download has as a folder (build-linux.sh puts it in): only where there is none.
        // Unpacked beside it and then given its name, so one cut off is never taken for whole.
        internal static bool HasSave => typeof(ShippedFiles).Assembly.GetManifestResourceInfo("Ltl.shipped.benchmark-save.zip") != null;
        static void Save()
        {
            if (Directory.Exists(Lab.BenchSave) && Directory.EnumerateFileSystemEntries(Lab.BenchSave).Any() || !HasSave) return;
            var part = Lab.BenchSave + ".part-" + Environment.ProcessId; if (Directory.Exists(part)) Directory.Delete(part, true);   // (its own: the window and an agent can start at once)
            using (var s = typeof(ShippedFiles).Assembly.GetManifestResourceStream("Ltl.shipped.benchmark-save.zip")) using (var zip = new System.IO.Compression.ZipArchive(s)) System.IO.Compression.ZipFileExtensions.ExtractToDirectory(zip, part);
            try { if (Directory.Exists(Lab.BenchSave)) Directory.Delete(Lab.BenchSave); Directory.Move(part, Lab.BenchSave); }
            catch (IOException) when (Directory.Exists(Lab.BenchSave) && Directory.EnumerateFileSystemEntries(Lab.BenchSave).Any()) { Directory.Delete(part, true); }
        }
        // (every route there is, so that a new one is never left out)
        internal static string[] Routes => typeof(ShippedFiles).Assembly.GetManifestResourceNames().Where(n => n.StartsWith("Ltl.shipped.route.")).Select(n => n.Substring("Ltl.shipped.route.".Length)).ToArray();
        static void Write(string name, string file, bool renew)
        {
            if (File.Exists(file) && !renew) return;
            byte[] bytes; using (var s = typeof(ShippedFiles).Assembly.GetManifestResourceStream("Ltl.shipped." + name)) { bytes = new byte[s.Length]; s.ReadExactly(bytes); }
            if (File.Exists(file) && File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllBytes(file + ".new", bytes); File.Move(file + ".new", file, true);
        }
    }
}
