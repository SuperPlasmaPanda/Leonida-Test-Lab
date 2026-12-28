// The Lab's folder for temporary files, Data\Temp: for itself and for everything it starts (games, git, compilers, Windows' recorder),
// which would otherwise use the person's own on the system drive.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;

namespace Ltl
{
    public static class OwnTemp
    {
        public static string Dir => Path.Combine(Lab.Data, "Temp");
        // The person's own, as it was before.
        public static string Before { get; private set; }
        static string[] Names => OperatingSystem.IsWindows() ? new[] { "TEMP", "TMP" } : new[] { "TMPDIR" };
        static readonly Dictionary<string, string> were = new();
        public static void Use()
        {
            Before = Path.GetTempPath(); Directory.CreateDirectory(Dir); Sweep(Dir, DateTime.UtcNow.AddDays(-3));
            if (!OperatingSystem.IsWindows() && !TakesSockets(Dir)) return;   // (programs on Linux talk through files there, which a Windows drive can't hold)
            foreach (var n in Names) { were[n] = Environment.GetEnvironmentVariable(n); Environment.SetEnvironmentVariable(n, Dir); }
        }
        // Starts something that is the person's own (a browser, a file manager) or outlives this Lab (the Lab started anew): with the
        // person's folder, not this one, which is cleared of what is old. (What Windows' shell starts can't be handed an environment of
        // its own, so this program's is as it was before for that moment.)
        public static void Outside(Action start)
        {
            lock (were)
            {
                foreach (var (n, v) in were) Environment.SetEnvironmentVariable(n, v);
                try { start(); } finally { foreach (var n in were.Keys) Environment.SetEnvironmentVariable(n, Dir); }
            }
        }
        internal static void Sweep(string dir, DateTime before)
        {
            foreach (var f in new DirectoryInfo(dir).GetFileSystemInfos())
                try { if (f.LastWriteTimeUtc < before) { if (f is DirectoryInfo d && d.LinkTarget == null) d.Delete(true); else f.Delete(); } }
                catch (IOException) { } catch (UnauthorizedAccessException) { }   // (in use)
        }
        internal static bool TakesSockets(string dir)
        {
            var f = Path.Combine(dir, "s-" + Guid.NewGuid().ToString("N")); if (System.Text.Encoding.UTF8.GetByteCount(f) > 90) return false;   // (a socket's path has room for 107, and names are longer than this one)
            try { using var s = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified); s.Bind(new UnixDomainSocketEndPoint(f)); return true; }
            catch (SocketException) { return false; }
            finally { File.Delete(f); }
        }
    }
}
