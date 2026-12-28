// A build's fingerprint: SHA-256 over its program and the .dll files beside it (names and contents), first 16 hex digits.
// Two builds with the same name and version but different files get different fingerprints. Kept per file stamp in
// Results\Internal\build-prints.txt, so each program is read once.
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Ltl
{
    static class BuildPrint
    {
        static readonly object gate = new object();
        public static string Of(string exe) => Of(exe, true);
        // The game's program alone: the .dll files beside it can be other people's (DLSS, an overlay), changed while the game stays the same.
        public static string GameFile(string exe) => Of(exe, false);
        static string Of(string exe, bool dlls)
        {
            try
            {
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return null;
                var files = new[] { exe }.Concat(dlls ? Directory.GetFiles(Path.GetDirectoryName(exe), "*.dll").OrderBy(f => f, StringComparer.OrdinalIgnoreCase) : Enumerable.Empty<string>()).ToList();
                var stamp = exe + "|" + string.Join(";", files.Select(f => { var i = new FileInfo(f); return i.Name + ":" + i.Length + ":" + i.LastWriteTimeUtc.Ticks; }));
                var key = Convert.ToBase64String(SHA256.Create().ComputeHash(Encoding.UTF8.GetBytes(stamp)));
                var cache = Lab.R("build-prints.txt");
                lock (gate) { var hit = U.Lines(cache).FirstOrDefault(l => l.StartsWith(key + " ")); if (hit != null) return hit.Substring(key.Length + 1); }
                using (var h = SHA256.Create())
                {
                    var buf = new byte[1 << 20];
                    foreach (var f in files)
                    {
                        var name = Encoding.UTF8.GetBytes(Path.GetFileName(f).ToLowerInvariant()); h.TransformBlock(name, 0, name.Length, null, 0);
                        using (var s = File.OpenRead(f)) { int n; while ((n = s.Read(buf, 0, buf.Length)) > 0) h.TransformBlock(buf, 0, n, null, 0); }
                    }
                    h.TransformFinalBlock(new byte[0], 0, 0);
                    var print = BitConverter.ToString(h.Hash).Replace("-", "").Substring(0, 16).ToLowerInvariant();
                    lock (gate) U.Log(cache, key + " " + print);
                    return print;
                }
            }
            catch { return null; }
        }
    }
}
