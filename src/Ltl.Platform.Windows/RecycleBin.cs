// A folder to Windows' Recycle Bin, and never past it. Windows deletes for good what the bin can't take: without a word when it is
// told not to ask, and on a drive that has no bin also when it is told to warn. So:
//  - the bin's own settings for the drive are read first (its size, turned off), as Explorer's Properties window of the bin sets them;
//  - each deletion is asked of the shell before it is made (IFileOperationProgressSink.PreDeleteItem): one that is not marked
//    TSF_DELETE_RECYCLE_IF_POSSIBLE is for good, and answering with an error cancels it and everything after it;
//  - a folder too big for the bin is marked so all the same: Windows then asks the person itself (FOF_WANTNUKEWARNING), and its
//    files, which it takes one by one after a yes, are not marked, so they are stopped here;
//  - PostDeleteItem tells whether it is in the bin now.
// learn.microsoft.com: IFileOperation::SetOperationFlags, IFileOperationProgressSink::PreDeleteItem and PostDeleteItem, TRANSFER_SOURCE_FLAGS.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Ltl
{
    static class RecycleBin
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)] static extern bool GetVolumePathNameW(string file, StringBuilder root, int size);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)] static extern bool GetVolumeNameForVolumeMountPointW(string root, StringBuilder volume, int size);
        [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)] static extern void SHCreateItemFromParsingName(string path, IntPtr bind, [In] ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

        internal static string Refuses(string dir, long bytes)
        {
            const string rules = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer"; long? mb = null; bool off = false, never = false;
            try
            {
                foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine }) using (var k = hive.OpenSubKey(rules)) if (k?.GetValue("NoRecycleFiles") is int n && n != 0) never = true;
                var root = new StringBuilder(1024); var volume = new StringBuilder(64);
                if (GetVolumePathNameW(dir, root, root.Capacity) && GetVolumeNameForVolumeMountPointW(root.ToString(), volume, volume.Capacity))   // (\\?\Volume{...}\)
                {
                    int at = volume.ToString().IndexOf('{');
                    if (at >= 0) using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + volume.ToString().Substring(at).TrimEnd('\\')))
                    { off = k?.GetValue("NukeOnDelete") is int nuke && nuke != 0; mb = k?.GetValue("MaxCapacity") is int max ? (long)(uint)max : null; }
                }
            }
            catch (Exception e) when (e is System.Security.SecurityException || e is UnauthorizedAccessException || e is IOException) { }   // (not told: the move itself asks)
            return BinDelete.Refuses(bytes, mb, off, never);
        }

        // kept: where in the bin it is now.
        internal static string Take(string dir, out string kept)
        {
            var sink = new Sink(Path.GetFullPath(dir).TrimEnd('\\')); var op = (IFileOperation)new FileOperation(); int error = 0; bool stopped;
            try
            {
                // FOF_SILENT, FOF_NOCONFIRMATION, FOF_NOERRORUI, FOF_WANTNUKEWARNING; FOFX_SHOWELEVATIONPROMPT, RECYCLEONDELETE, EARLYFAILURE, ADDUNDORECORD
                Marshal.ThrowExceptionForHR(op.SetOperationFlags(0x4 | 0x10 | 0x400 | 0x4000 | 0x40000 | 0x80000 | 0x100000 | 0x20000000));
                Marshal.ThrowExceptionForHR(op.Advise(sink, out var cookie)); op.SetOwnerWindow(GetActiveWindow());
                var iid = typeof(IShellItem).GUID; SHCreateItemFromParsingName(sink.Dir, IntPtr.Zero, ref iid, out var item);
                Marshal.ThrowExceptionForHR(op.DeleteItem(item, null));
                error = op.PerformOperations(); op.GetAnyOperationsAborted(out stopped); op.Unadvise(cookie);
            }
            finally { Marshal.ReleaseComObject(op); }
            kept = sink.Kept; return BinDelete.After(sink.NoBin, sink.Inside, sink.Kept != null, sink.Error < 0 ? sink.Error : error, stopped, Directory.Exists(dir));
        }

        static string PathOf(IShellItem item)
        {
            if (item == null || item.GetDisplayName(0x80058000, out var p) != 0) return "";   // (SIGDN_FILESYSPATH)
            try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
        }

        [ComVisible(true)]
        sealed class Sink(string dir) : IFileOperationProgressSink
        {
            const int E_ABORT = unchecked((int)0x80004004);
            internal readonly string Dir = dir; internal bool NoBin, Inside; internal string Kept; internal int Error;
            bool Whole(IShellItem item) => string.Equals(PathOf(item).TrimEnd('\\'), Dir, StringComparison.OrdinalIgnoreCase);
            public int PreDeleteItem(uint flags, IShellItem item)
            {
                if ((flags & 0x80) != 0) return 0;   // (TSF_DELETE_RECYCLE_IF_POSSIBLE)
                if (Whole(item)) NoBin = true; else Inside = true; return E_ABORT;
            }
            public int PostDeleteItem(uint flags, IShellItem item, int result, IShellItem inBin)
            {
                if (inBin != null && Whole(item)) Kept = PathOf(inBin); if (result < 0) Error = result; return 0;
            }
            public int StartOperations() => 0; public int FinishOperations(int result) => 0;
            public int PreRenameItem(uint f, IShellItem i, IntPtr n) => 0; public int PostRenameItem(uint f, IShellItem i, IntPtr n, int r, IShellItem c) => 0;
            public int PreMoveItem(uint f, IShellItem i, IShellItem to, IntPtr n) => 0; public int PostMoveItem(uint f, IShellItem i, IShellItem to, IntPtr n, int r, IShellItem c) => 0;
            public int PreCopyItem(uint f, IShellItem i, IShellItem to, IntPtr n) => 0; public int PostCopyItem(uint f, IShellItem i, IShellItem to, IntPtr n, int r, IShellItem c) => 0;
            public int PreNewItem(uint f, IShellItem to, IntPtr n) => 0; public int PostNewItem(uint f, IShellItem to, IntPtr n, IntPtr t, uint a, int r, IShellItem c) => 0;
            public int UpdateProgress(uint all, uint done) => 0; public int ResetTimer() => 0; public int PauseTimer() => 0; public int ResumeTimer() => 0;
        }

        // (shobjidl_core.h, in its order; what is not used here has no real arguments written out)
        [ComImport, Guid("3AD05575-8857-4850-9277-11B85BDB8E09")] class FileOperation { }
        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IShellItem
        {
            void BindToHandler(); void GetParent();
            [PreserveSig] int GetDisplayName(uint form, out IntPtr name);
            void GetAttributes(); void Compare();
        }
        [ComImport, Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOperation
        {
            [PreserveSig] int Advise(IFileOperationProgressSink sink, out uint cookie);
            [PreserveSig] int Unadvise(uint cookie);
            [PreserveSig] int SetOperationFlags(uint flags);
            void SetProgressMessage(); void SetProgressDialog(); void SetProperties();
            [PreserveSig] int SetOwnerWindow(IntPtr window);
            void ApplyPropertiesToItem(); void ApplyPropertiesToItems(); void RenameItem(); void RenameItems(); void MoveItem(); void MoveItems(); void CopyItem(); void CopyItems();
            [PreserveSig] int DeleteItem(IShellItem item, IFileOperationProgressSink sink);
            void DeleteItems(); void NewItem();
            [PreserveSig] int PerformOperations();
            [PreserveSig] int GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
        }
        [ComImport, Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IFileOperationProgressSink
        {
            [PreserveSig] int StartOperations();
            [PreserveSig] int FinishOperations(int result);
            [PreserveSig] int PreRenameItem(uint flags, IShellItem item, IntPtr name);
            [PreserveSig] int PostRenameItem(uint flags, IShellItem item, IntPtr name, int result, IShellItem made);
            [PreserveSig] int PreMoveItem(uint flags, IShellItem item, IShellItem to, IntPtr name);
            [PreserveSig] int PostMoveItem(uint flags, IShellItem item, IShellItem to, IntPtr name, int result, IShellItem made);
            [PreserveSig] int PreCopyItem(uint flags, IShellItem item, IShellItem to, IntPtr name);
            [PreserveSig] int PostCopyItem(uint flags, IShellItem item, IShellItem to, IntPtr name, int result, IShellItem made);
            [PreserveSig] int PreDeleteItem(uint flags, IShellItem item);
            [PreserveSig] int PostDeleteItem(uint flags, IShellItem item, int result, IShellItem inBin);
            [PreserveSig] int PreNewItem(uint flags, IShellItem to, IntPtr name);
            [PreserveSig] int PostNewItem(uint flags, IShellItem to, IntPtr name, IntPtr template, uint attributes, int result, IShellItem made);
            [PreserveSig] int UpdateProgress(uint all, uint done);
            [PreserveSig] int ResetTimer();
            [PreserveSig] int PauseTimer();
            [PreserveSig] int ResumeTimer();
        }
    }
}
