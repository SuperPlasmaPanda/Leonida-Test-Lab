// A running game's memory: read (Core: HeldSettings), and changed only where it was opened for that (Core: OwnWayIn).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Ltl
{
    public sealed class WindowsGameMemory : IGameMemories
    {
        [StructLayout(LayoutKind.Sequential)] struct Region { public IntPtr Base, AllocationBase; public uint AllocationProtect, Partition; public IntPtr Size; public uint State, Protect, Type; }
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr h, IntPtr at, byte[] into, IntPtr size, out IntPtr read);
        [DllImport("kernel32.dll")] static extern IntPtr VirtualQueryEx(IntPtr h, IntPtr at, out Region r, IntPtr size);
        [DllImport("kernel32.dll")] static extern bool WriteProcessMemory(IntPtr h, IntPtr at, byte[] bytes, IntPtr size, out IntPtr written);
        [DllImport("kernel32.dll")] static extern bool VirtualProtectEx(IntPtr h, IntPtr at, IntPtr size, uint protect, out uint was);
        [DllImport("kernel32.dll")] static extern bool FlushInstructionCache(IntPtr h, IntPtr at, IntPtr size);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        public IGameMemory Open(int pid, bool change = false) { var h = OpenProcess(change ? 0x0438 : 0x0410, false, pid); return h == IntPtr.Zero ? null : new Memory(h); }   // (query and read; to change it, write too)
        sealed class Memory : IGameMemory
        {
            IntPtr h; internal Memory(IntPtr h) { this.h = h; }
            public bool Read(long at, byte[] into) => ReadProcessMemory(h, (IntPtr)at, into, (IntPtr)into.Length, out var got) && (long)got == into.Length;
            public bool Write(long at, byte[] bytes)
            {
                var size = (IntPtr)bytes.Length; if (!VirtualProtectEx(h, (IntPtr)at, size, 0x40, out var was)) return false;   // (0x40: read, write and run)
                bool ok = WriteProcessMemory(h, (IntPtr)at, bytes, size, out var got) && (long)got == bytes.Length;
                VirtualProtectEx(h, (IntPtr)at, size, was, out _); FlushInstructionCache(h, (IntPtr)at, size); return ok;
            }
            public IEnumerable<long> Areas()
            {
                long at = 0, last = -1;
                while (VirtualQueryEx(h, (IntPtr)at, out var r, (IntPtr)Marshal.SizeOf<Region>()) != IntPtr.Zero && (long)r.Size > 0)
                {
                    long start = (long)r.AllocationBase; if (r.State == 0x1000 && start != last) yield return last = start;   // (0x1000: in use)
                    at = (long)r.Base + (long)r.Size;
                }
            }
            public bool Kinds(out double ownMb, out double mappedMb, out double filesMb)
            {
                ownMb = mappedMb = filesMb = 0; long at = 0; bool any = false;
                while (VirtualQueryEx(h, (IntPtr)at, out var r, (IntPtr)Marshal.SizeOf<Region>()) != IntPtr.Zero && (long)r.Size > 0)
                {
                    if (r.State == 0x1000) { any = true; double mb = (long)r.Size / 1048576.0; if (r.Type == 0x20000) ownMb += mb; else if (r.Type == 0x40000) mappedMb += mb; else filesMb += mb; }
                    at = (long)r.Base + (long)r.Size;
                }
                return any;
            }
            public void Dispose() { if (h != IntPtr.Zero) CloseHandle(h); h = IntPtr.Zero; }
        }
    }
}
