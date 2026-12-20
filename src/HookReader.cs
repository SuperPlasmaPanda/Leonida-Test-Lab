// The Lab hook: what a build that carries it says about itself, live (hook\SPEC.md). A larp-family build with the hook
// started with LTL_HOOK=1 keeps a block of shared memory, Local\LTL-hook-<pid>, and gathers only while someone writes
// the time into it at least once a second (Beat). Four times a second it puts there its frames, the card's time by the
// game's render phase and kind of work, its own named jobs, its plots and its last messages. Builds without the hook
// have no block: Open answers null and everything else works as before.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Ltl
{
    public class HookEntry { public string Name; public float A, B, C; public int Kind, Extra; }
    public class HookSnapshot
    {
        public float PeriodMs, FrameMsAvg, FrameMsMax; public int Presents, GameFrames, State;
        public List<HookEntry> Entries = new List<HookEntry>(); public List<KeyValuePair<ulong, string>> Messages = new List<KeyValuePair<ulong, string>>();
        public bool Compiling => (State & 1) != 0;
        public bool Menu => (State & 2) != 0;
        public bool World => (State & 4) != 0;
        public IEnumerable<HookEntry> Phases => Entries.Where(e => e.Kind == HookReader.Phase);
        public IEnumerable<HookEntry> Works => Entries.Where(e => e.Kind == HookReader.Work);
        public IEnumerable<HookEntry> Cpu => Entries.Where(e => e.Kind == HookReader.CpuZone);
        public float? Plot(string name) => Entries.FirstOrDefault(e => e.Kind == HookReader.PlotValue && e.Name == name)?.A;
        // A phase's name as people read it: "phase 47: ray-traced directional shadows" -> "ray-traced directional shadows".
        public static string Plain(string phase) { int c = phase.IndexOf(": "); return c >= 0 && phase.StartsWith("phase ") ? phase.Substring(c + 2) : phase; }
    }

    public sealed class HookReader : IDisposable
    {
        public const string Magic = "LTLHOOK1";
        public const int Size = 131072, Phase = 1, Work = 2, CpuZone = 3, PlotValue = 4;
        const int ReaderAt = 24, LevelAt = 104, SeqAt = 32, BuildAt = 40, SnapAt = 4096, EntriesAt = SnapAt + 64, Entry = 80, MaxEntries = 1024, MsgsAt = EntriesAt + Entry * MaxEntries, Msg = 128, MaxMsgs = 64;
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();

        MemoryMappedFile map; MemoryMappedViewAccessor view; long lastSeq = -1;
        public int Pid { get; private set; }
        public string Build { get; private set; }

        // How much the game gathers while read: Frames (frames, the game's own frames, plots, messages: costs nothing
        // measurable) or Detail (also the card's time by phase and work and every named CPU job: costs a few percent of fps).
        public const int Frames = 1, Detail = 2;
        public int Level { get; set; } = Frames;

        // The block of the game with this process id; null when it has none (no hook, or not started with LTL_HOOK=1).
        // A build's own hook first; else the Lab's card timer, put into a game the Lab started (timer\cardtimer.cpp),
        // which writes the same block for the card's work only.
        public static HookReader Open(int pid, int level = Frames) => Open(pid, level, "LTL-hook-") ?? Open(pid, level, "LTL-timer-");
        // The Lab's card timer alone (in a build with its own hook too: its readings that need no names).
        public static HookReader OpenTimer(int pid, int level = Frames) => Open(pid, level, "LTL-timer-");
        // Whether this is the Lab's own card timer, not the build's hook.
        public bool Outside { get; private set; }
        static HookReader Open(int pid, int level, string prefix)
        {
            try
            {
                var m = MemoryMappedFile.OpenExisting(@"Local\" + prefix + pid, MemoryMappedFileRights.ReadWrite);
                var v = m.CreateViewAccessor(0, Size, MemoryMappedFileAccess.ReadWrite);
                var head = new byte[104]; v.ReadArray(0, head, 0, head.Length);
                if (Encoding.ASCII.GetString(head, 0, 8) != Magic || BitConverter.ToInt32(head, 12) != pid) { v.Dispose(); m.Dispose(); return null; }
                var r = new HookReader { map = m, view = v, Pid = pid, Build = Text(head, BuildAt, 64), Level = level, Outside = prefix == "LTL-timer-" };
                r.Beat(); return r;
            }
            catch (FileNotFoundException) { return null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        // Tells the game the Lab reads it (call at least every second; it stops gathering a second after the last).
        // Passive: reads only, never asks (an overlay during a benchmark, while the run's own reader asks at the run's level).
        public bool Passive { get; set; }
        public void Beat() { if (Passive) return; try { view.Write(LevelAt, Level); view.Write(ReaderAt, (long)GetTickCount64()); } catch (ObjectDisposedException) { } }

        // The newest snapshot, or null when there is none new since the last call (or it was being written: three tries).
        public HookSnapshot Read()
        {
            Beat();
            for (int tries = 0; tries < 3; tries++)
            {
                long a = view.ReadInt64(SeqAt); if ((a & 1) != 0) { Thread.Sleep(1); continue; }
                if (a == lastSeq || a == 0) return null;
                var buf = new byte[Size]; view.ReadArray(0, buf, 0, Size);
                Thread.MemoryBarrier();
                if (view.ReadInt64(SeqAt) != a) continue;
                lastSeq = a; return Parse(buf);
            }
            return null;
        }

        // A block's bytes as a snapshot; null when its sequence number says it is being written.
        public static HookSnapshot Parse(byte[] b)
        {
            if ((BitConverter.ToInt64(b, SeqAt) & 1) != 0) return null;
            int s = SnapAt, n = Math.Min(BitConverter.ToInt32(b, s + 24), MaxEntries), m = Math.Min(BitConverter.ToInt32(b, s + 28), MaxMsgs);
            var snap = new HookSnapshot
            {
                PeriodMs = BitConverter.ToSingle(b, s), Presents = BitConverter.ToInt32(b, s + 4), GameFrames = BitConverter.ToInt32(b, s + 8),
                FrameMsAvg = BitConverter.ToSingle(b, s + 12), FrameMsMax = BitConverter.ToSingle(b, s + 16), State = BitConverter.ToInt32(b, s + 20),
            };
            for (int i = 0; i < n; i++)
            {
                int at = EntriesAt + i * Entry;
                snap.Entries.Add(new HookEntry { Name = Text(b, at, 64), A = BitConverter.ToSingle(b, at + 64), B = BitConverter.ToSingle(b, at + 68), C = BitConverter.ToSingle(b, at + 72), Kind = BitConverter.ToUInt16(b, at + 76), Extra = BitConverter.ToUInt16(b, at + 78) });
            }
            for (int i = 0; i < m; i++) { int at = MsgsAt + i * Msg; snap.Messages.Add(new KeyValuePair<ulong, string>(BitConverter.ToUInt64(b, at), Text(b, at + 8, Msg - 8))); }
            return snap;
        }

        static string Text(byte[] b, int at, int room) { int e = at; while (e < at + room && b[e] != 0) e++; return Encoding.UTF8.GetString(b, at, e - at); }

        // Whether a build's program carries the hook (the block's first bytes are in it). Read once per file and date.
        static readonly Dictionary<string, bool> seen = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        public static bool HasHook(string exe)
        {
            try
            {
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return false;
                var key = exe + "|" + File.GetLastWriteTimeUtc(exe).Ticks;
                lock (seen)
                {
                    if (seen.TryGetValue(key, out var had)) return had;
                    var want = Encoding.ASCII.GetBytes(Magic); bool found = false;
                    using (var f = File.OpenRead(exe))
                    {
                        var buf = new byte[1 << 20]; int keep = 0, got;
                        while (!found && (got = f.Read(buf, keep, buf.Length - keep)) > 0)
                        {
                            int len = keep + got;
                            for (int i = 0; i + want.Length <= len && !found; i++) { int j = 0; while (j < want.Length && buf[i + j] == want[j]) j++; found = j == want.Length; }
                            keep = Math.Min(want.Length - 1, len); Buffer.BlockCopy(buf, len - keep, buf, 0, keep);
                        }
                    }
                    return seen[key] = found;
                }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        public void Dispose() { view?.Dispose(); map?.Dispose(); view = null; map = null; }

        // A block's bytes for the regression checks, laid out as a build writes them.
        internal static byte[] Fake(long seq, int state, params HookEntry[] entries)
        {
            var b = new byte[Size]; Encoding.ASCII.GetBytes(Magic).CopyTo(b, 0); BitConverter.GetBytes(seq).CopyTo(b, SeqAt);
            BitConverter.GetBytes(250f).CopyTo(b, SnapAt); BitConverter.GetBytes(15).CopyTo(b, SnapAt + 4); BitConverter.GetBytes(15).CopyTo(b, SnapAt + 8);
            BitConverter.GetBytes(16.6f).CopyTo(b, SnapAt + 12); BitConverter.GetBytes(state).CopyTo(b, SnapAt + 20); BitConverter.GetBytes(entries.Length).CopyTo(b, SnapAt + 24);
            for (int i = 0; i < entries.Length; i++)
            {
                int at = EntriesAt + i * Entry; var name = Encoding.UTF8.GetBytes(entries[i].Name); Array.Copy(name, 0, b, at, Math.Min(63, name.Length));
                BitConverter.GetBytes(entries[i].A).CopyTo(b, at + 64); BitConverter.GetBytes(entries[i].B).CopyTo(b, at + 68); BitConverter.GetBytes(entries[i].C).CopyTo(b, at + 72);
                BitConverter.GetBytes((ushort)entries[i].Kind).CopyTo(b, at + 76); BitConverter.GetBytes((ushort)entries[i].Extra).CopyTo(b, at + 78);
            }
            return b;
        }
    }
}
