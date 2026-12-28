// The folder the part with administrator rights runs PresentMon from: Data\Results\Internal\helper-own-<random>, made when the helper
// starts and deleted when it ends. The Lab's own folder is one any program of the person's may write to, and a PresentMon started from there
// with administrator rights could be swapped, or given a DLL beside it, between the look at it and its start. In this one only administrators
// can write; it is held open meanwhile, so that it can't be moved away and another put in its place. (A drive without rights, exFAT:
// PresentMon is held open from before its signature is looked at, so it can't be swapped, but a DLL could be put beside it.)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Ltl
{
    sealed class SafeFolder : IDisposable
    {
        internal sealed class Refused : Exception { public Refused(string why) : base(why) { } }
        const string Prefix = "helper-own-";
        // Everything for administrators and Windows itself, reading and running for the others; for the owner no more than that
        // (OW: else whoever owns a file in it could always give himself more). All of it counts for what is made inside.
        internal const string Rights = "O:BAG:BAD:P(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)(A;OICI;0x1200a9;;;BU)(A;OICI;0x1200a9;;;OW)";

        public string Dir { get; }
        readonly SafeFileHandle hold; readonly Dictionary<string, FileStream> files = new(StringComparer.OrdinalIgnoreCase);
        SafeFolder(string dir, SafeFileHandle hold) { Dir = dir; this.hold = hold; }
        public static SafeFolder Make(string inside)
        {
            var dir = Path.Combine(inside, Prefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant());
            var s = new DirectorySecurity(); s.SetSecurityDescriptorSddlForm(Rights);
            try { s.CreateDirectory(dir); }
            catch (UnauthorizedAccessException) { throw new Refused($"{dir} could not be made: it was started without administrator rights, or a protection program does not allow it"); }
            catch (IOException e) { throw new Refused($"{dir} could not be made: {e.Message}"); }
            var hold = Hold(dir, out var real);
            try { Look(real, hold); return new SafeFolder(real, hold); } catch { hold.Dispose(); throw; }
        }
        // What helpers left that did not end by themselves (the PC went off). One that is not as the Lab makes them is left alone.
        // recording: called for each whose helper left a Windows recording running (its note, WprNote).
        public void Sweep(string inside, Action recording)
        {
            foreach (var d in Directory.GetDirectories(inside, Prefix + "*").Where(d => !string.Equals(Path.GetFileName(d), Path.GetFileName(Dir), StringComparison.OrdinalIgnoreCase)))
                try { using (var h = Hold(d, out var real)) { Look(real, h); if (Recording(real, DateTime.UtcNow.AddMilliseconds(-Environment.TickCount64))) recording(); Empty(real); } Directory.Delete(d); }
                catch (Refused e) { Diagnostics.Skipped(e); } catch (IOException e) { Diagnostics.Skipped(e); } catch (UnauthorizedAccessException e) { Diagnostics.Skipped(e); }
        }
        internal const string WprNote = "wpr.txt";
        // Whether the helper of this folder was ended while its recording ran. (One from before the PC started ended with the PC.)
        internal static bool Recording(string dir, DateTime pcStarted) { var f = new FileInfo(Path.Combine(dir, WprNote)); return f.Exists && f.LastWriteTimeUtc > pcStarted; }
        // PresentMon, copied here: its signature is looked at on the copy, which nobody can swap any more.
        public string PresentMon(string from, out string why)
        {
            var bytes = File.ReadAllBytes(from); var f = Path.Combine(Dir, "PresentMon-" + Convert.ToHexString(SHA256.HashData(bytes)).Substring(0, 16) + ".exe"); why = null; if (files.ContainsKey(f)) return f;
            File.WriteAllBytes(f, bytes); var held = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (Signed.By(f, "Intel")) { files[f] = held; return f; }
            held.Dispose(); File.Delete(f); why = "PresentMon is not signed by Intel: not run"; return null;
        }
        public void Dispose()
        {
            foreach (var f in files.Values) f.Dispose(); files.Clear();
            for (int i = 0; ; i++)   // (a PresentMon that was just ended holds its file a moment longer)
                try { Empty(Dir); break; }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { if (i == 20) { Diagnostics.Skipped(e); break; } Thread.Sleep(100); }
            hold.Dispose(); try { Directory.Delete(Dir); } catch (IOException e) { Diagnostics.Skipped(e); } catch (UnauthorizedAccessException e) { Diagnostics.Skipped(e); }
        }
        static void Empty(string dir) { foreach (var f in Directory.GetFiles(dir)) File.Delete(f); foreach (var d in Directory.GetDirectories(dir)) Directory.Delete(d, true); }

        // ---------------- is it as the Lab made it ----------------
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr rights, uint how, uint flags, IntPtr like);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern uint GetFinalPathNameByHandleW(SafeFileHandle h, [Out] char[] path, uint size, uint flags);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetVolumeInformationByHandleW(SafeFileHandle h, IntPtr name, uint size, IntPtr serial, IntPtr longest, out uint can, IntPtr system, uint systemSize);
        // Open for reading, and shared with nobody who would move or delete it. real: where it is, whatever links led there.
        static SafeFileHandle Hold(string dir, out string real)
        {
            const uint Read = 0x80000000, ShareReadWrite = 3, Existing = 3, FolderNotLink = 0x02000000 | 0x00200000;
            var h = CreateFileW(dir, Read, ShareReadWrite, IntPtr.Zero, Existing, FolderNotLink, IntPtr.Zero); if (h.IsInvalid) throw new Refused($"{dir} could not be opened (error {Marshal.GetLastWin32Error()})");
            var path = new char[1024]; var n = GetFinalPathNameByHandleW(h, path, (uint)path.Length, 0); if (n == 0 || n >= path.Length) { h.Dispose(); throw new Refused($"Windows does not say where {dir} is"); }
            real = new string(path, 0, (int)n); real = real.StartsWith(@"\\?\UNC\") ? @"\\" + real.Substring(8) : real.StartsWith(@"\\?\") ? real.Substring(4) : real; return h;
        }
        static void Look(string dir, SafeFileHandle hold) { if (!GetVolumeInformationByHandleW(hold, IntPtr.Zero, 0, IntPtr.Zero, IntPtr.Zero, out var can, IntPtr.Zero, 0)) throw new Refused($"Windows does not say what the drive of {dir} can do"); Look(dir, (can & 8) != 0); }   // (8: it keeps who may do what)
        internal static void Look(string dir, bool keepsRights)
        {
            var d = new DirectoryInfo(dir); var why = !d.Exists ? "it is not a folder" : (d.Attributes & FileAttributes.ReparsePoint) != 0 ? "it is a link to another place" : keepsRights ? Wrong(d.GetAccessControl()) : null;
            if (why != null) throw new Refused($"the folder {dir} is not as the Test Lab makes it: {why}");
        }
        static readonly HashSet<string> trusted = new() { "S-1-5-32-544", "S-1-5-18", "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464" };   // (Administrators, Windows itself, its installer)
        const int MayChange = (int)(FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteExtendedAttributes | FileSystemRights.WriteAttributes | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership) | 0x10000000 | 0x40000000;
        // Why a folder with these rights is not safe; null: only administrators can change it.
        internal static string Wrong(FileSystemSecurity s)
        {
            string Name(SecurityIdentifier who) { try { return who.Translate(typeof(NTAccount)).Value; } catch (IdentityNotMappedException) { return who.Value; } catch (SystemException) { return who.Value; } }
            var owner = s.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier; if (owner == null || !trusted.Contains(owner.Value)) return owner == null ? "it has no owner" : $"it belongs to {Name(owner)}";
            var rules = s.GetAccessRules(true, true, typeof(SecurityIdentifier)); if (rules.Count == 0) return "it says nothing of who may change it";   // (to Windows that can mean everyone)
            foreach (FileSystemAccessRule r in rules)
                if (r.AccessControlType == AccessControlType.Allow && ((int)r.FileSystemRights & MayChange) != 0 && !trusted.Contains(r.IdentityReference.Value)) return $"{Name((SecurityIdentifier)r.IdentityReference)} may change what is in it";
            return null;
        }
        internal static void Clean(IDictionary<string, string> env, string windows)
        {
            foreach (var k in env.Keys.Where(k => Regex.IsMatch(k, "^(DOTNET|COMPlus|CORECLR|COREHOST|COR|MSBUILD)_|^__COMPAT_LAYER$", RegexOptions.IgnoreCase)).ToList()) env.Remove(k);
            env["SystemRoot"] = env["windir"] = windows; env["PATH"] = string.Join(";", Path.Combine(windows, "System32"), windows, Path.Combine(windows, "System32", "Wbem"));
        }
    }
}
