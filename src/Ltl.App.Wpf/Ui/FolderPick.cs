// Picking a folder with Windows' own current folder window (the one with the address bar and search),
// not the old small tree. If that window can't be shown, the old one is used.
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Ltl
{
    public static class FolderPick
    {
        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class FileOpenDialog { }
        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem ppsi);
            void GetDisplayName(uint sigdn, [MarshalAs(UnmanagedType.LPWStr)] out string name);
            void GetAttributes(uint mask, out uint attribs);
            void Compare(IShellItem psi, uint hint, out int order);
        }
        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(uint count, IntPtr spec);
            void SetFileTypeIndex(uint index);
            void GetFileTypeIndex(out uint index);
            void Advise(IntPtr events, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint fos);
            void GetOptions(out uint fos);
            void SetDefaultFolder(IShellItem psi);
            void SetFolder(IShellItem psi);
            void GetFolder(out IShellItem ppsi);
            void GetCurrentSelection(out IShellItem ppsi);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void GetResult(out IShellItem ppsi);
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

        // The folder picked, or null when cancelled.
        public static string Ask(Window owner, string title, string start = null)
        {
            try
            {
                var d = (IFileDialog)new FileOpenDialog();
                uint o; d.GetOptions(out o); d.SetOptions(o | 0x20 | 0x40);   // folders only, real folders only
                d.SetTitle(title); d.SetOkButtonLabel("Pick this folder");
                if (!string.IsNullOrEmpty(start) && System.IO.Directory.Exists(start))
                {
                    try { var iid = typeof(IShellItem).GUID; IShellItem si; SHCreateItemFromParsingName(start, IntPtr.Zero, ref iid, out si); d.SetFolder(si); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                }
                var h = owner != null && owner.IsVisible ? new WindowInteropHelper(owner).Handle : IntPtr.Zero;
                if (d.Show(h) != 0) return null;
                IShellItem r; d.GetResult(out r); string path; r.GetDisplayName(0x80058000, out path); return path;
            }
            catch
            {
                using (var fb = new System.Windows.Forms.FolderBrowserDialog { Description = title, SelectedPath = start ?? "" })
                    return fb.ShowDialog() == System.Windows.Forms.DialogResult.OK ? fb.SelectedPath : null;
            }
        }
    }
}
