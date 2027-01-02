// Windows calls the runner needs: starting programs with no window and their output in files,
// reading a process's settings (its environment), pictures of a window, file signatures.
using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Ltl
{
    public static class LabProc
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct STARTUPINFO {
            public int cb; public string lpReserved, lpDesktop, lpTitle; public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError; }
        [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
        [StructLayout(LayoutKind.Sequential)] struct SECURITY_ATTRIBUTES { public int nLength; public IntPtr lpSecurityDescriptor; public bool bInheritHandle; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcessW(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateFileW(string name, uint access, uint share, ref SECURITY_ATTRIBUTES sa, uint disp, uint flags, IntPtr tmpl);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] static extern uint ResumeThread(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr VirtualAllocEx(IntPtr p, IntPtr at, UIntPtr size, uint type, uint protect);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteProcessMemory(IntPtr p, IntPtr at, byte[] bytes, UIntPtr size, out UIntPtr written);
        [DllImport("kernel32.dll", SetLastError = true)] static extern uint QueueUserAPC(IntPtr fn, IntPtr thread, IntPtr arg);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr m, string name);
        // A started-suspended game loads `dll` before any code of its own runs: LoadLibraryW, queued to its first thread
        // (run when the thread starts, after Windows has loaded the game's own DLLs). False if it could not be queued.
        static bool QueueLoad(IntPtr process, IntPtr thread, string dll)
        {
            var bytes = Encoding.Unicode.GetBytes(dll + "\0");
            var at = VirtualAllocEx(process, IntPtr.Zero, (UIntPtr)bytes.Length, 0x3000, 0x04);
            if (at == IntPtr.Zero || !WriteProcessMemory(process, at, bytes, (UIntPtr)bytes.Length, out _)) return false;
            var load = GetProcAddress(GetModuleHandleW("kernel32.dll"), "LoadLibraryW");
            return load != IntPtr.Zero && QueueUserAPC(load, thread, at) != 0;
        }
        // The game Play starts: held at its first instruction, given `dll` (the card timer; null: none) on its own first thread,
        // then let run. Never on a thread put in from outside: that thread is then the first to run in the game, a build whose
        // memory allocator remembers its first thread as the main one (mimalloc, in VODKA 0.9.0) remembers that one, it ends,
        // and the game crashes when Windows gives its address to a new thread (22 Dec 2026).
        // line: gets each line the game writes, if the start asks for its output (RedirectStandardOutput); from two threads.
        public static System.Diagnostics.Process StartHeld(System.Diagnostics.ProcessStartInfo psi, string dll, Action<string> line, out bool loaded)
        {
            loaded = false; bool piped = psi.RedirectStandardOutput && line != null;
            System.IO.Pipes.AnonymousPipeServerStream o = null, e = null; IntPtr nul = IntPtr.Zero, env = IntPtr.Zero;
            try
            {
                var si = new STARTUPINFO(); si.cb = Marshal.SizeOf(si);
                if (piped)
                {
                    o = new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.In, System.IO.HandleInheritability.Inheritable);
                    e = new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.In, System.IO.HandleInheritability.Inheritable);
                    nul = Open("NUL", false);
                    si.dwFlags = 0x100; si.hStdInput = nul; si.hStdOutput = o.ClientSafePipeHandle.DangerousGetHandle(); si.hStdError = e.ClientSafePipeHandle.DangerousGetHandle();
                }
                var vars = new System.Collections.Generic.SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase); foreach (var kv in psi.Environment) vars[kv.Key] = kv.Value;
                var sb = new StringBuilder(); foreach (var kv in vars) sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\0'); sb.Append('\0');
                env = Marshal.StringToHGlobalUni(sb.ToString());
                // (0x4 held, 0x400 the settings are Unicode, 0x08000000 no console window)
                if (!CreateProcessW(null, new StringBuilder("\"" + psi.FileName + "\" " + psi.Arguments), IntPtr.Zero, IntPtr.Zero, piped, 0x404u | (psi.CreateNoWindow ? 0x08000000u : 0u), env, string.IsNullOrEmpty(psi.WorkingDirectory) ? null : psi.WorkingDirectory, ref si, out var pi)) throw new Win32Exception(Marshal.GetLastWin32Error());
                System.Diagnostics.Process p;
                try
                {
                    p = System.Diagnostics.Process.GetProcessById(pi.dwProcessId); var held = p.Handle;   // (opened while it is held: its exit code can be read later)
                    if (dll != null) loaded = QueueLoad(pi.hProcess, pi.hThread, dll);
                }
                finally { ResumeThread(pi.hThread); CloseHandle(pi.hThread); CloseHandle(pi.hProcess); }   // (it always runs on)
                if (piped) { o.DisposeLocalCopyOfClientHandle(); e.DisposeLocalCopyOfClientHandle(); Lines(o, line); Lines(e, line); o = e = null; }
                return p;
            }
            finally { o?.Dispose(); e?.Dispose(); if (ValidHandle(nul)) CloseHandle(nul); if (env != IntPtr.Zero) Marshal.FreeHGlobal(env); }
        }
        static void Lines(System.IO.Stream from, Action<string> line)
        {
            new System.Threading.Thread(() =>
            {
                try { using (var r = new System.IO.StreamReader(from, new UTF8Encoding(false))) for (string l; (l = r.ReadLine()) != null;) line(l); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            }) { IsBackground = true, Name = "game output" }.Start();
        }
        static bool ValidHandle(IntPtr h) => h != IntPtr.Zero && h != new IntPtr(-1);
        static IntPtr Open(string path, bool write)
        {
            var sa = new SECURITY_ATTRIBUTES(); sa.nLength = Marshal.SizeOf(sa); sa.bInheritHandle = true;
            var h = CreateFileW(path, write ? 0x40000000u : 0x80000000u, 3, ref sa, write ? 2u : 3u, 0x80, IntPtr.Zero);
            if (!ValidHandle(h)) throw new Win32Exception(Marshal.GetLastWin32Error());
            return h;
        }
        // "exe args" started in dir, stdout/stderr into files, no window of its own: its process id.
        // env: a full environment block (EnvBlock), or null for this program's own.
        // own: a game, or a program that starts the game (a launcher, `victory play`, `victory preload`): it is started
        // suspended, put in this program's job (OwnGames) and only then let run, so it and every game it starts count as
        // this program's own, the only games U.KillGame ever closes.
        // load: DLLs the game loads before its own code runs, in this order (the Lab's card timer, its flight add-on; own games only).
        public static int Start(string exe, string args, string dir, string outFile, string errFile, string env = null, bool own = false, string[] load = null)
        {
            using (var child = StartTracked(exe, args, dir, outFile, errFile, env, own, load)) return child.Id;
        }

        internal sealed class Child : IChild
        {
            readonly Microsoft.Win32.SafeHandles.SafeWaitHandle handle;
            public int Id { get; }
            [DllImport("kernel32.dll", SetLastError = true)]
            static extern uint WaitForSingleObject(Microsoft.Win32.SafeHandles.SafeWaitHandle process, uint millis);
            [DllImport("kernel32.dll", SetLastError = true)]
            static extern bool GetExitCodeProcess(Microsoft.Win32.SafeHandles.SafeWaitHandle process, out int code);
            [DllImport("kernel32.dll", SetLastError = true)]
            static extern bool TerminateProcess(Microsoft.Win32.SafeHandles.SafeWaitHandle process, int code);
            readonly System.Threading.Thread reads;   // (its output on the way to `to`)
            internal Child(int id, IntPtr process, System.Threading.Thread reads = null)
            {
                Id = id; this.reads = reads;
                handle = new Microsoft.Win32.SafeHandles.SafeWaitHandle(process, true);
            }
            public bool HasExited
            {
                get
                {
                    var status = WaitForSingleObject(handle, 0);
                    if (status == uint.MaxValue) throw new Win32Exception(Marshal.GetLastWin32Error());
                    return status == 0;
                }
            }
            public int ExitCode => GetExitCodeProcess(handle, out int code) ? code : throw new Win32Exception(Marshal.GetLastWin32Error());
            public void Kill()
            {
                if (!TerminateProcess(handle, 1) && !HasExited) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            public void Dispose() { handle.Dispose(); reads?.Join(5000); }   // (then its file is free again)
        }
        // A program's output on its way into a file that is kept small. Read to its end whatever happens to the file: a program
        // whose output nobody takes stands still.
        static System.Threading.Thread Pump(System.IO.Stream from, System.IO.Stream to)
        {
            var t = new System.Threading.Thread(() =>
            {
                using (from) using (to)
                {
                    var b = new byte[65536]; bool told = false;
                    try { for (int n; (n = from.Read(b, 0, b.Length)) > 0;) try { to.Write(b, 0, n); } catch (System.IO.IOException e) { if (!told) Diagnostics.Log("a program's output", e); told = true; } }
                    catch (System.IO.IOException) { }   // (the program is gone)
                }
            }) { IsBackground = true, Name = "output into a file" };
            t.Start(); return t;
        }

        public static bool LoadQueued { get; internal set; }
        // to: its output goes through this program into it, instead of straight into outFile. It is closed when the program ends.
        internal static Child StartTracked(string exe, string args, string dir, string outFile, string errFile, string env = null, bool own = false, string[] load = null, System.IO.Stream to = null)
        {
            var pipe = to == null ? null : new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.In, System.IO.HandleInheritability.Inheritable, 1 << 20);
            IntPtr o = pipe == null ? Open(outFile, true) : pipe.ClientSafePipeHandle.DangerousGetHandle(), e = Open(errFile, true), i = Open("NUL", false); bool begun = false;
            IntPtr envPtr = env == null ? IntPtr.Zero : Marshal.StringToHGlobalUni(env);
            try
            {
                var si = new STARTUPINFO(); si.cb = Marshal.SizeOf(si); si.dwFlags = 0x100; si.hStdInput = i; si.hStdOutput = o; si.hStdError = e;
                var cmd = new StringBuilder("\"" + exe + "\" " + args);
                if (!CreateProcessW(null, cmd, IntPtr.Zero, IntPtr.Zero, true, 0x08000000u | (env == null ? 0u : 0x400u) | (own ? 0x4u : 0u), envPtr, dir, ref si, out var pi)) throw new Win32Exception(Marshal.GetLastWin32Error());
                LoadQueued = false;
                if (own) { try { OwnGames.Assign(pi.hProcess); if (load?.Length > 0) LoadQueued = load.All(dll => QueueLoad(pi.hProcess, pi.hThread, dll)); } finally { ResumeThread(pi.hThread); } }   // (CREATE_SUSPENDED: it always runs on)
                CloseHandle(pi.hThread);
                begun = true; pipe?.DisposeLocalCopyOfClientHandle(); var child = new Child(pi.dwProcessId, pi.hProcess, pipe == null ? null : Pump(pipe, to));
                try { if (own) OwnGames.Add(pi.dwProcessId); return child; }
                catch { child.Dispose(); throw; }
            }
            finally { if (pipe == null && ValidHandle(o)) CloseHandle(o); else if (pipe != null && !begun) { pipe.Dispose(); to.Dispose(); } if (ValidHandle(e)) CloseHandle(e); if (ValidHandle(i)) CloseHandle(i); if (envPtr != IntPtr.Zero) Marshal.FreeHGlobal(envPtr); }
        }
        public static bool Alive(int pid)
        {
            try { using (var process = System.Diagnostics.Process.GetProcessById(pid)) return !process.HasExited; }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (Win32Exception) { return OwnGames.StartTicks(pid) != 0; }
        }
    }

    // The games (and the programs that start games) this program started itself. Only these are ever closed by
    // U.KillGame: a game the person started (with Play, or by hand) is never touched. Each is put in a job object of
    // this program's before its first instruction runs (LabProc.Start own), so a game that one of our launchers starts
    // as a second process is ours too; and its process id is kept with its start time (a reused id is not mistaken
    // for it). In the window the list is also kept in Results\Internal\runner-games.txt, so a game left running when
    // the window closed in the middle of a run is still known as the runner's after a restart. The job has no limits:
    // nothing changes for the programs in it (BREAKAWAY_OK: a program that asks to leave it may), and it is not
    // closed with this program, so it never ends a game either.
    public static class OwnGames
    {
        [StructLayout(LayoutKind.Sequential)] struct BASIC { public long PerProcessUserTimeLimit, PerJobUserTimeLimit; public uint LimitFlags; public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize; public uint ActiveProcessLimit; public UIntPtr Affinity; public uint PriorityClass, SchedulingClass; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObjectW(IntPtr sa, string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int cls, ref BASIC info, int len);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr proc);
        [DllImport("kernel32.dll")] static extern bool IsProcessInJob(IntPtr proc, IntPtr job, out bool result);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr h, out long create, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        const int QueryLimited = 0x1000;   // (PROCESS_QUERY_LIMITED_INFORMATION: allowed on a game run with administrator rights too)
        static IntPtr job; static string file;   // (file null: the list is kept in memory only, as in the helper and agents)
        static readonly object gate = new object();
        static readonly System.Collections.Generic.Dictionary<int, long> started = new System.Collections.Generic.Dictionary<int, long>();

        static IntPtr Job()
        {
            lock (gate)
            {
                if (job != IntPtr.Zero) return job;
                var j = CreateJobObjectW(IntPtr.Zero, null); if (j == IntPtr.Zero) return IntPtr.Zero;
                var b = new BASIC { LimitFlags = 0x800 }; SetInformationJobObject(j, 2, ref b, Marshal.SizeOf(b));
                return job = j;
            }
        }
        internal static void Assign(IntPtr process) { var j = Job(); if (j != IntPtr.Zero) AssignProcessToJobObject(j, process); }
        // When a process started (FILETIME ticks), 0 when it is gone or cannot be asked.
        public static long StartTicks(int pid)
        {
            var h = OpenProcess(QueryLimited, false, pid); if (h == IntPtr.Zero) return 0;
            try { return GetProcessTimes(h, out var c, out _, out _, out _) ? c : 0; } finally { CloseHandle(h); }
        }
        // A process this program started (or one the helper started for it and handed over): kept as its own.
        public static void Add(int pid) { var t = StartTicks(pid); if (t == 0) return; lock (gate) { started[pid] = t; Save(); } }
        // "pid start" of a process of ours, for the helper's kill request (it checks both before it closes anything).
        public static string Ticket(int pid) => pid + " " + StartTicks(pid);
        public static bool Is(int pid)
        {
            var h = OpenProcess(QueryLimited, false, pid); if (h == IntPtr.Zero) return false;
            try
            {
                long c = GetProcessTimes(h, out var c0, out _, out _, out _) ? c0 : 0;
                lock (gate) { if (c != 0 && started.TryGetValue(pid, out var t) && t == c) return true; }
                var j = job;   // (never IsProcessInJob with no job: that asks "in any job at all")
                return j != IntPtr.Zero && IsProcessInJob(h, j, out var inJob) && inJob;
            }
            finally { CloseHandle(h); }
        }
        [DllImport("kernel32.dll")] static extern bool QueryInformationJobObject(IntPtr job, int cls, byte[] info, int len, IntPtr ret);
        // Every process of ours that still runs: the ones started here (same id, same start) and whatever those started
        // (the job's own list), under any program name.
        public static System.Collections.Generic.List<int> Pids()
        {
            var l = new System.Collections.Generic.List<int>();
            lock (gate) { foreach (var kv in started) if (StartTicks(kv.Key) == kv.Value) l.Add(kv.Key); }
            var j = job; var b = new byte[8 + IntPtr.Size * 256];   // (JOBOBJECT_BASIC_PROCESS_ID_LIST: two counts, then the ids)
            if (j != IntPtr.Zero && (QueryInformationJobObject(j, 3, b, b.Length, IntPtr.Zero) || BitConverter.ToInt32(b, 4) > 0))
                for (int i = 0, n = Math.Min(256, BitConverter.ToInt32(b, 4)); i < n; i++) { int id = IntPtr.Size == 8 ? (int)BitConverter.ToInt64(b, 8 + 8 * i) : BitConverter.ToInt32(b, 8 + 4 * i); if (id != 0 && !l.Contains(id)) l.Add(id); }
            return l;
        }
        // The window: the list is kept in this file too; the processes in it that still run (same id, same start) are ours.
        public static void Keep(string path)
        {
            lock (gate)
            {
                file = path;
                try
                {
                    if (System.IO.File.Exists(path))
                        foreach (var l in System.IO.File.ReadAllLines(path))
                        {
                            var p = l.Split(' ');
                            if (p.Length == 2 && int.TryParse(p[0], out var pid) && long.TryParse(p[1], out var t) && t != 0 && StartTicks(pid) == t) started[pid] = t;
                        }
                }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                Save();
            }
        }
        static void Save()
        {
            foreach (var kv in new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<int, long>>(started)) if (StartTicks(kv.Key) != kv.Value) started.Remove(kv.Key);
            if (file == null) return;
            var sb = new StringBuilder(); foreach (var kv in started) sb.Append(kv.Key).Append(' ').Append(kv.Value).Append("\r\n");
            try { System.IO.File.WriteAllText(file, sb.ToString()); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
        }
    }

    public static class LabProcEnv
    {
        [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr h, int cls, byte[] info, int len, out int ret);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr h, IntPtr addr, byte[] buf, IntPtr size, out IntPtr read);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        static byte[] Read(IntPtr h, long addr, int n) { var b = new byte[n]; return ReadProcessMemory(h, (IntPtr)addr, b, (IntPtr)n, out _) ? b : null; }
        // [0] = current folder, then NAME=value lines of the environment.
        public static string[] Get(int pid)
        {
            IntPtr h = OpenProcess(0x0410, false, pid); if (h == IntPtr.Zero) return null;
            try
            {
                var pbi = new byte[48];
                if (NtQueryInformationProcess(h, 0, pbi, pbi.Length, out _) != 0) return null;
                long peb = BitConverter.ToInt64(pbi, 8);
                var pp = Read(h, peb + 0x20, 8); if (pp == null) return null;
                long par = BitConverter.ToInt64(pp, 0);
                var p = Read(h, par, 0x400); if (p == null) return null;
                int curLen = BitConverter.ToUInt16(p, 0x38); long curBuf = BitConverter.ToInt64(p, 0x40);
                long env = BitConverter.ToInt64(p, 0x80); long envSize = BitConverter.ToInt64(p, 0x3F0);
                if (envSize <= 0 || envSize > (1 << 22)) envSize = 1 << 16;
                var cur = Read(h, curBuf, curLen); var e = Read(h, env, (int)envSize);
                if (e == null) return null;
                var vars = Encoding.Unicode.GetString(e).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
                var all = new string[vars.Length + 1];
                all[0] = cur == null ? "" : Encoding.Unicode.GetString(cur);
                Array.Copy(vars, 0, all, 1, vars.Length);
                return all;
            }
            finally { CloseHandle(h); }
        }
        // The command line a process was started with.
        public static string CommandLine(int pid)
        {
            try
            {
                using (var s = new System.Management.ManagementObjectSearcher("SELECT CommandLine, ExecutablePath FROM Win32_Process WHERE ProcessId=" + pid))
                    foreach (System.Management.ManagementObject o in s.Get()) return Convert.ToString(o["CommandLine"]) + "\n" + Convert.ToString(o["ExecutablePath"]);
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            return "\n";
        }
    }

    public static class ZWin
    {
        [StructLayout(LayoutKind.Sequential)] struct MEMSTAT { public uint Len, Load; public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExt; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMSTAT m);
        // Windows' committed memory, its limit (RAM plus page file) and free RAM, in MB.
        public static bool Memory(out double committedMb, out double limitMb, out double ramFreeMb)
        {
            var m = new MEMSTAT { Len = 64 }; committedMb = limitMb = ramFreeMb = 0;
            if (!GlobalMemoryStatusEx(ref m)) return false;
            limitMb = m.TotalPageFile / 1048576.0; committedMb = (m.TotalPageFile - m.AvailPageFile) / 1048576.0; ramFreeMb = m.AvailPhys / 1048576.0; return true;
        }

        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
        // The game's own picture inside its window, in the window's coordinates (title bar and borders left out).
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int what, out RECT r, int size);
        // seen: counted from the frame Windows shows (the capture tool's picture), not from its whole one, which is some pixels wider and not drawn.
        public static System.Drawing.Rectangle ClientIn(IntPtr h, bool seen = false)
        {
            if (!GetWindowRect(h, out var w) || !GetClientRect(h, out var c)) return System.Drawing.Rectangle.Empty;
            if (seen && DwmGetWindowAttribute(h, 9, out var shown, 16) == 0) w = shown;   // (9: DWMWA_EXTENDED_FRAME_BOUNDS)
            var p = new POINT(); if (!ClientToScreen(h, ref p)) return System.Drawing.Rectangle.Empty;
            return new System.Drawing.Rectangle(p.X - w.L, p.Y - w.T, c.R - c.L, c.B - c.T);
        }
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, System.Text.StringBuilder s, int max);
        public static string Caption(IntPtr h) { if (h == IntPtr.Zero) return ""; var s = new System.Text.StringBuilder(512); GetWindowTextW(h, s, 512); return s.ToString(); }
        // Enter, sent to one window only (a message in its own queue: the keyboard and the window in front are left alone).
        [DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint flags);
        // (a key down and up posted to one window: nothing is typed anywhere else)
        public static void PressKey(IntPtr h, int vk, int scan) { if (h == IntPtr.Zero) return; PostMessage(h, 0x0100, (IntPtr)vk, (IntPtr)(1 | (scan << 16))); PostMessage(h, 0x0101, (IntPtr)vk, unchecked((IntPtr)(long)(0xC0000001 | ((uint)scan << 16)))); }
        public static void PressEnter(IntPtr h) { if (h == IntPtr.Zero) return; PostMessage(h, 0x0100, (IntPtr)0x0D, (IntPtr)0x001C0001); PostMessage(h, 0x0101, (IntPtr)0x0D, unchecked((IntPtr)(long)0xC01C0001)); }
        // A key as from the keyboard, for a game that asks Windows which keys are down and never sees a posted one. It goes to the window in
        // front, so only while that is this one, and not while Shift, Ctrl, Alt or the Windows key is held (Alt+Enter changes the window).
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        public static string Type(IntPtr h, int vk, int scan)
        {
            if (h == IntPtr.Zero || GetForegroundWindow() != h) return "another window had the keyboard"; foreach (var (held, name) in new[] { (0x10, "Shift"), (0x11, "Ctrl"), (0x12, "Alt"), (0x5B, "the Windows key"), (0x5C, "the Windows key"), (vk, "the same key") }) if (GetAsyncKeyState(held) < 0) return name + " was held";
            keybd_event((byte)vk, (byte)scan, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(80); keybd_event((byte)vk, (byte)scan, 2, UIntPtr.Zero);   // (2: up. 80 ms: a game looks once a frame)
            return null;
        }
        public delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint Size, Tick; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput li);
        // When a person last pressed a key or moved or clicked the mouse, anywhere (Windows' tick count). Keys the Test Lab
        // posts to a window (PressEnter, PressKey) and a build's input script are not counted: neither goes through Windows' input.
        public static uint LastInputTick() { var li = new LastInput { Size = 8 }; return GetLastInputInfo(ref li) ? li.Tick : 0; }
        // What is open that somebody watches or plays without touching the PC: a program that asks Windows to keep the screen on (a film,
        // a call, most games), or a window without a title bar over a whole screen. null: neither. Nothing is asked of the programs themselves.
        [DllImport("powrprof.dll")] static extern int CallNtPowerInformation(int level, IntPtr input, int inputSize, out uint output, int outputSize);
        [DllImport("user32.dll")] internal static extern int GetWindowLongW(IntPtr h, int index);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, System.Text.StringBuilder s, int max);
        [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] static extern int DwmNumber(IntPtr h, int what, out int value, int size);
        [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int Size; public RECT Screen, Work; public uint Flags; }
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfoW(IntPtr screen, ref MonitorInfo about);
        public static string InUse()
        {
            if (CallNtPowerInformation(16, IntPtr.Zero, 0, out var asked, 4) == 0 && (asked & 2) != 0) return "a program keeps the screen on, as a film or a call does";   // (16: SystemExecutionState; 2: ES_DISPLAY_REQUIRED)
            bool full = false;
            EnumWindows((h, l) =>
            {
                var on = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                if (!IsWindowVisible(h) || !GetWindowRect(h, out var r) || !GetMonitorInfoW(MonitorFromWindow(h, 2), ref on) || r.L > on.Screen.L || r.T > on.Screen.T || r.R < on.Screen.R || r.B < on.Screen.B) return true;
                int style = GetWindowLongW(h, -16), more = GetWindowLongW(h, -20); if ((style & 0xC00000) == 0xC00000 || IsZoomed(h) || (more & 0x080000A0) != 0) return true;   // (a title bar, or maximized; a tool window, one that clicks go through, one that is never active: overlays)
                if (DwmNumber(h, 14, out int hidden, 4) == 0 && hidden != 0) return true;   // (14: DWMWA_CLOAKED: an app that sleeps, another desktop)
                var name = new System.Text.StringBuilder(64); GetClassNameW(h, name, 64); if (name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd") return true;   // (the desktop itself)
                full = true; return false;
            }, IntPtr.Zero);
            return full ? "a program fills a whole screen" : null;
        }
        // The process whose window has the keyboard (0: none).
        public static uint FrontProcess() { GetWindowThreadProcessId(GetForegroundWindow(), out var p); return p; }
        [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
        [DllImport("user32.dll")] public static extern bool IsHungAppWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr h);
        [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        // A window kept above the others without taking the keyboard (not moved, not resized, not activated). A game
        // whose window is covered has its frames thrown away by Windows: PresentMon then records gaps that never happened.
        // (with "under": topmost, but just below that window — the Lab's overlay — so keeping the game on top never puts it over
        // the overlay for a moment, which made the overlay blink every 10 s in benchmarks)
        public static void KeepOnTop(IntPtr h, IntPtr under = default(IntPtr)) { if (h != IntPtr.Zero) SetWindowPos(h, under != IntPtr.Zero ? under : (IntPtr)(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x4000); }   // (asynchronous: a game that stopped answering never holds the runner here)
        // A window back in front with the keyboard focus. Joined to the window in front, this thread waits for that program and
        // for the other one, and a game that builds shaders or froze answers nobody: so on a thread of its own, waited for 3 s.
        public static void GiveFocus(IntPtr h)
        {
            var t = new System.Threading.Thread(() => Focus(h)) { IsBackground = true, Name = "focus" }; t.Start(); t.Join(3000);
        }
        static void Focus(IntPtr h)
        {
            uint front = GetWindowThreadProcessId(GetForegroundWindow(), out _), me = GetCurrentThreadId();
            if (front != me) AttachThreadInput(me, front, true);
            SetForegroundWindow(h); BringWindowToTop(h);
            if (front != me) AttachThreadInput(me, front, false);
        }
        public static int Height(IntPtr h) => h != IntPtr.Zero && GetClientRect(h, out var r) ? r.B - r.T : 0;
        // The largest visible window of a process (the game's, not a helper window).
        public static IntPtr Largest(uint pid)
        {
            IntPtr best = IntPtr.Zero; long area = 0;
            EnumWindows((h, l) =>
            {
                GetWindowThreadProcessId(h, out var p);
                if (p == pid && IsWindowVisible(h) && GetWindowRect(h, out var r))
                {
                    // (a window with a title beats one without: VODKA puts a larger, black, untitled backdrop behind its game window)
                    long a = (long)(r.R - r.L) * (r.B - r.T) + (Caption(h).Trim() != "" ? 1L << 40 : 0);
                    if (a > area) { area = a; best = h; }
                }
                return true;
            }, IntPtr.Zero);
            return best;
        }
    }

    // Is a file signed (valid Authenticode signature) by this maker?
    public static class Signed
    {
        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)] static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WINTRUST_DATA data);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct WINTRUST_FILE_INFO { public int cbStruct; public string pcwszFilePath; public IntPtr hFile; public IntPtr pgKnownSubject; }
        [StructLayout(LayoutKind.Sequential)] struct WINTRUST_DATA { public int cbStruct; public IntPtr pPolicyCallbackData, pSIPClientData; public int dwUIChoice, fdwRevocationChecks, dwUnionChoice; public IntPtr pFile; public int dwStateAction; public IntPtr hWVTStateData; public IntPtr pwszURLReference; public int dwProvFlags, dwUIContext; public IntPtr pSignatureSettings; }
        public static bool By(string file, string maker)
        {
            try
            {
                var fi = new WINTRUST_FILE_INFO { cbStruct = Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)), pcwszFilePath = file };
                var pFi = Marshal.AllocHGlobal(Marshal.SizeOf(fi));
                int r;
                try
                {
                    Marshal.StructureToPtr(fi, pFi, false);
                    var d = new WINTRUST_DATA { cbStruct = Marshal.SizeOf(typeof(WINTRUST_DATA)), dwUIChoice = 2, dwUnionChoice = 1, pFile = pFi };
                    var g = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
                    r = WinVerifyTrust(IntPtr.Zero, ref g, ref d);
                }
                finally { Marshal.DestroyStructure<WINTRUST_FILE_INFO>(pFi); Marshal.FreeHGlobal(pFi); }
                if (r != 0) return false;
                using var c = System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(file);
                // (the organisation itself, "O=Intel Corporation": not any signer whose name has "Intel" in it)
                return System.Text.RegularExpressions.Regex.IsMatch(c.Subject, @"(^|,\s*)O=""?" + System.Text.RegularExpressions.Regex.Escape(maker) + @" Corporation""?\s*(,|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            }
            catch { return false; }
        }
    }
}
