// Whether a file is signed, and by whom (Windows' own check, WinVerifyTrust).
using System;
using System.IO;

namespace Ltl
{
    public sealed class WindowsSignatures : ISignatures
    {
        public bool By(string file, string maker) => Ltl.Signed.By(file, maker);
        // A valid Authenticode signature (WinVerifyTrust) whose signer names the maker.
        public bool NamesSigner(string file, string signer)
        {
            try
            {
                if (!File.Exists(file)) return false;
                if (WinTrust.Verify(file) != 0) return false;
                using var cert = System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(file);
                return cert.Subject.IndexOf("O=" + signer, StringComparison.OrdinalIgnoreCase) >= 0 || cert.Subject.IndexOf("CN=" + signer, StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { return false; }
        }
    }

    static class WinTrust
    {
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        class FileInfo { public uint cbStruct = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(FileInfo)); public string pcwszFilePath; public IntPtr hFile = IntPtr.Zero; public IntPtr pgKnownSubject = IntPtr.Zero; }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        class Data
        {
            public uint cbStruct = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Data));
            public IntPtr pPolicyCallbackData = IntPtr.Zero, pSIPClientData = IntPtr.Zero;
            public uint dwUIChoice = 2;            // WTD_UI_NONE
            public uint fdwRevocationChecks = 0;   // WTD_REVOKE_NONE
            public uint dwUnionChoice = 1;         // WTD_CHOICE_FILE
            public IntPtr pFile;
            public uint dwStateAction = 0; public IntPtr hWVTStateData = IntPtr.Zero;   // (a handle: pointer-sized)
            public IntPtr pwszURLReference = IntPtr.Zero;
            public uint dwProvFlags = 0x10;        // WTD_CACHE_ONLY_URL_RETRIEVAL
            public uint dwUIContext = 0;
            public IntPtr pSignatureSettings = IntPtr.Zero;
        }
        [System.Runtime.InteropServices.DllImport("wintrust.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStruct)] Guid action, Data data);
        static readonly Guid GenericVerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        public static int Verify(string file)
        {
            var fi = new FileInfo { pcwszFilePath = file };
            var p = System.Runtime.InteropServices.Marshal.AllocHGlobal(System.Runtime.InteropServices.Marshal.SizeOf(fi));
            try { System.Runtime.InteropServices.Marshal.StructureToPtr(fi, p, false); return WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, new Data { pFile = p }); }
            finally { System.Runtime.InteropServices.Marshal.DestroyStructure(p, typeof(FileInfo)); System.Runtime.InteropServices.Marshal.FreeHGlobal(p); }
        }
    }
}
