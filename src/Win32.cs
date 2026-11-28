// Windows calls the runner needs: starting programs with no window and their output in files,
// reading a process's settings (its environment), pictures of a window, file signatures.
using System;
using System.ComponentModel;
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
        static IntPtr Open(string path, bool write)
        {
            var sa = new SECURITY_ATTRIBUTES(); sa.nLength = Marshal.SizeOf(sa); sa.bInheritHandle = true;
            return CreateFileW(path, write ? 0x40000000u : 0x80000000u, 3, ref sa, write ? 2u : 3u, 0x80, IntPtr.Zero);
        }
        // "exe args" started in dir, stdout/stderr into files, no window of its own: its process id.
        // env: a full environment block (EnvBlock), or null for this program's own.
        public static int Start(string exe, string args, string dir, string outFile, string errFile, string env = null)
        {
            IntPtr o = Open(outFile, true), e = Open(errFile, true), i = Open("NUL", false);
            IntPtr envPtr = env == null ? IntPtr.Zero : Marshal.StringToHGlobalUni(env);
            try
            {
                var si = new STARTUPINFO(); si.cb = Marshal.SizeOf(si); si.dwFlags = 0x100; si.hStdInput = i; si.hStdOutput = o; si.hStdError = e;
                var cmd = new StringBuilder("\"" + exe + "\" " + args);
                if (!CreateProcessW(null, cmd, IntPtr.Zero, IntPtr.Zero, true, 0x08000000u | (env == null ? 0u : 0x400u), envPtr, dir, ref si, out var pi)) throw new Win32Exception(Marshal.GetLastWin32Error());
                CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
                return pi.dwProcessId;
            }
            finally { CloseHandle(o); CloseHandle(e); CloseHandle(i); if (envPtr != IntPtr.Zero) Marshal.FreeHGlobal(envPtr); }
        }
        // This program's environment without any VICTORY_ setting, with these set (empty value: removed).
        public static string EnvBlock(System.Collections.Generic.IEnumerable<System.Collections.Generic.KeyValuePair<string, string>> over)
        {
            var d = new System.Collections.Generic.SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (System.Collections.DictionaryEntry en in Environment.GetEnvironmentVariables()) { var k = (string)en.Key; if (!k.StartsWith("VICTORY_", StringComparison.OrdinalIgnoreCase)) d[k] = (string)en.Value; }
            foreach (var kv in over) { if (string.IsNullOrEmpty(kv.Value)) d.Remove(kv.Key); else d[kv.Key] = kv.Value; }
            var sb = new StringBuilder(); foreach (var kv in d) sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\0'); sb.Append('\0');
            return sb.ToString();
        }
        public static bool Alive(int pid) { try { System.Diagnostics.Process.GetProcessById(pid); return true; } catch { return false; } }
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
            catch { }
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
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, System.Text.StringBuilder s, int max);
        public static string Caption(IntPtr h) { if (h == IntPtr.Zero) return ""; var s = new System.Text.StringBuilder(512); GetWindowTextW(h, s, 512); return s.ToString(); }
        // Enter, sent to one window only (a message in its own queue: the keyboard and the window in front are left alone).
        public static void PressEnter(IntPtr h) { if (h == IntPtr.Zero) return; PostMessage(h, 0x0100, (IntPtr)0x0D, (IntPtr)0x001C0001); PostMessage(h, 0x0101, (IntPtr)0x0D, unchecked((IntPtr)(long)0xC01C0001)); }
        public delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
        [DllImport("user32.dll")] public static extern bool IsHungAppWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr h);
        [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        // A window back in front with the keyboard focus.
        public static void GiveFocus(IntPtr h)
        {
            uint front = GetWindowThreadProcessId(GetForegroundWindow(), out _), me = GetCurrentThreadId();
            if (front != me) AttachThreadInput(me, front, true);
            SetForegroundWindow(h); BringWindowToTop(h);
            if (front != me) AttachThreadInput(me, front, false);
        }
        // The largest visible window of a process (the game's, not a helper window).
        public static IntPtr Largest(uint pid)
        {
            IntPtr best = IntPtr.Zero; long area = 0;
            EnumWindows((h, l) =>
            {
                GetWindowThreadProcessId(h, out var p);
                if (p == pid && IsWindowVisible(h) && GetWindowRect(h, out var r)) { long a = (long)(r.R - r.L) * (r.B - r.T); if (a > area) { area = a; best = h; } }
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
                var pFi = Marshal.AllocHGlobal(Marshal.SizeOf(fi)); Marshal.StructureToPtr(fi, pFi, false);
                var d = new WINTRUST_DATA { cbStruct = Marshal.SizeOf(typeof(WINTRUST_DATA)), dwUIChoice = 2, dwUnionChoice = 1, pFile = pFi };
                var g = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
                int r = WinVerifyTrust(IntPtr.Zero, ref g, ref d);
                Marshal.FreeHGlobal(pFi);
                if (r != 0) return false;
                var c = System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(file);
                return c.Subject.IndexOf(maker, StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { return false; }
        }
    }
}
