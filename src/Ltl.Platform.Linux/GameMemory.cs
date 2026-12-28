// A running game's memory: read (Core: HeldSettings), and changed only where it was opened for that (Core: OwnWayIn). The kernel lets a program do that with the ones it started.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Ltl
{
    public sealed class LinuxGameMemory : IGameMemories
    {
        public IGameMemory Open(int pid, bool change = false)
        {
            try { return new Memory(pid, change); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
        sealed class Memory : IGameMemory
        {
            readonly int pid; readonly bool change; FileStream mem; internal Memory(int pid, bool change) { this.pid = pid; this.change = change; mem = Opened(); }
            FileStream Opened() => new FileStream($"/proc/{pid}/mem", FileMode.Open, change ? FileAccess.ReadWrite : FileAccess.Read, FileShare.ReadWrite, 0);
            public bool Read(long at, byte[] into)
            {
                if (at <= 0) return false;
                try
                {
                    int got = RandomAccess.Read(mem.SafeFileHandle, into, at);
                    // (nothing at all: the memory opened is gone. A start script became the game, whose memory is a new one)
                    if (got == 0) { var now = Opened(); mem.Dispose(); mem = now; got = RandomAccess.Read(mem.SafeFileHandle, into, at); }
                    return got == into.Length;
                }
                catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
            }
            public bool Write(long at, byte[] bytes)
            {
                try { RandomAccess.Write(mem.SafeFileHandle, bytes, at); return true; } catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
            }
            public IEnumerable<long> Areas()
            {
                foreach (var l in File.ReadLines($"/proc/{pid}/maps")) if (long.TryParse(l.AsSpan(0, Math.Max(0, l.IndexOf('-'))), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var start) && start > 0) yield return start;
            }
            public bool Kinds(out double ownMb, out double mappedMb, out double filesMb)
            {
                var s = Sys.Numbers($"/proc/{pid}/status"); long N(string k) => s.TryGetValue(k, out var v) ? v : 0;
                ownMb = (N("RssAnon") + N("VmSwap")) / 1024.0; mappedMb = N("RssShmem") / 1024.0; filesMb = N("RssFile") / 1024.0; return ownMb > 0;
            }
            public void Dispose() => mem.Dispose();
        }
    }
}
