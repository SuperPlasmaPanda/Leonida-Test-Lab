// NVIDIA's shader heap for a build, written by the Test Lab itself (the helper, which has administrator rights).
// The larp-family builds ask the driver for a bigger shader heap through a setting of its own (0x001ABC0F) in the
// driver's per-program profiles. Writing that needs administrator rights, and the game runs as a normal program, so
// each build's own way (`larp nv-profile --mb 2048`, `vodka nvprofile`) needs an administrator prompt. The Test Lab
// does the same write here through NVAPI's driver-settings calls instead of running the build's program as
// administrator: the build's code never gets those rights.
//
// The builds read the value two ways, found from the build's program file (read, never run):
//   size  Darner, Popstar, Frontier: the value is the heap in bytes ("Larp (shader heap)" profile; 2048 MiB = 0x80000000)
//   bit   VODKA: bit 0x40000000 of the value ("larp" profile; the bit is added to the value already there)
// A program already in a profile keeps it and the value is set there, as both builds do. Nothing is saved when the
// value is already what the build wants.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Ltl
{
    public static class NvHeap
    {
        public const uint Setting = 0x001ABC0F;
        public const uint HeapBytes = 0x80000000; // 2048 MiB
        public const uint Bit = 0x40000000;

        public enum Kind { None, Size, Bit }

        // A game-log line saying the run went without the build's shader-heap setting (the driver's 512 MiB):
        // Popstar/Darner/Frontier at start ("shader heap: 512 MiB, the driver's default"), VODKA when its own write was
        // refused ("... the shader heap setting is not set ... status -137").
        public static bool LogSaysMissing(string line) =>
            line.Contains("shader heap: 512 MiB") || line.Contains("the shader heap setting is not set")
            || line.Contains("error -137") || line.Contains("NVAPI_ACCESS_DENIED")
            || (line.Contains("status -137") && line.Contains("0x001abc0f"));
        public const string MissingNote = "the run went without the build's NVIDIA shader-heap setting (the driver's 512 MiB, not the bigger heap the build asks for): its fps is not comparable with runs that had it";

        // How the build reads the setting, from its program file: the profile name of the Darner/Popstar code, or the
        // source path VODKA's code carries in its messages.
        public static Kind KindOf(byte[] exe)
        {
            var t = Encoding.ASCII.GetString(exe);
            if (t.Contains(@"larp-gpu\src\nvprofile.rs") || t.Contains("larp-gpu/src/nvprofile.rs")) return Kind.Bit;
            if (t.Contains("Larp (shader heap)")) return Kind.Size;
            return Kind.None;
        }

        public static bool Wanted(Kind k, uint? value) =>
            value is uint v && (k == Kind.Size ? v >= HeapBytes : k == Kind.Bit && (v & Bit) != 0);

        public static uint Target(Kind k, uint? value) => k == Kind.Size ? HeapBytes : (value ?? 0) | Bit;

        public static string Describe(Kind k, uint? value) =>
            value is uint v ? (k == Kind.Bit ? $"0x{v:X8} (bit 0x40000000 {((v & Bit) != 0 ? "on" : "off")})" : $"{v >> 20} MiB (0x{v:X8})") : "not set (the driver's 512 MiB)";

        // "ok ..." when the build's setting is there (already, or written now); "skip ..." for a build that does not use
        // it or a PC without NVIDIA's driver; "error ..." otherwise.
        public static string Ensure(string exePath)
        {
            Kind kind;
            try { kind = KindOf(File.ReadAllBytes(exePath)); } catch (Exception ex) { return "error: reading the program: " + ex.Message; }
            if (kind == Kind.None) return "skip: this build has no NVIDIA shader-heap setting of its own";
            var exe = Path.GetFileName(exePath);
            Drs drs;
            try { drs = Drs.Open(); } catch (NvException ex) { return ex.Skip ? "skip: " + ex.Message : "error: " + ex.Message; }
            using (drs)
            {
                try
                {
                    var found = drs.ProfileOf(exe);
                    IntPtr profile; string name; bool added = false;
                    if (found != null) { profile = found.Item1; name = found.Item2; }
                    else
                    {
                        name = kind == Kind.Size ? "Larp (shader heap)" : "larp";
                        profile = drs.FindProfile(name) ?? drs.CreateProfile(name);
                        drs.AddApp(profile, exe);
                        added = true;
                    }
                    var before = drs.Get(profile);
                    if (!added && Wanted(kind, before)) return $"ok already: {exe} in profile \"{name}\", shader heap {Describe(kind, before)}";
                    var now = Wanted(kind, before) ? before.Value : Target(kind, before);
                    if (!Wanted(kind, before)) drs.Set(profile, now);
                    drs.Save();
                    var after = drs.Get(profile);
                    if (!Wanted(kind, after)) return $"error: wrote {Describe(kind, now)} for {exe} but the driver reads {Describe(kind, after)}";
                    return $"ok set: {exe}{(added ? $" added to profile \"{name}\"" : $" in profile \"{name}\"")}, shader heap {Describe(kind, before)} -> {Describe(kind, after)} (applies from the game's next start)";
                }
                catch (NvException ex) { return "error: " + ex.Message; }
            }
        }

        // Undo: the program taken out of the profile a build makes ("Larp (shader heap)" or "larp"), so the driver's own
        // 512 MiB applies again from its next start. A profile the person made (Profile Inspector) is left as it is.
        public static string Remove(string exePath)
        {
            var exe = Path.GetFileName(exePath);
            Drs drs;
            try { drs = Drs.Open(); } catch (NvException ex) { return ex.Skip ? "skip: " + ex.Message : "error: " + ex.Message; }
            using (drs)
            {
                try
                {
                    var found = drs.ProfileOf(exe);
                    if (found == null) return $"ok already: {exe} is in no profile (the driver's 512 MiB)";
                    if (found.Item2 != "Larp (shader heap)" && found.Item2 != "larp") return $"skip: {exe} is in the profile \"{found.Item2}\", which no build made: left as it is";
                    drs.DeleteApp(found.Item1, exe);
                    drs.Save();
                    return $"ok removed: {exe} taken out of the profile \"{found.Item2}\" (the driver's 512 MiB from the game's next start)";
                }
                catch (NvException ex) { return "error: " + ex.Message; }
            }
        }

        class NvException : Exception { public readonly bool Skip; public NvException(string m, bool skip = false) : base(m) { Skip = skip; } }

        const int OK = 0, SettingNotFound = -160, ProfileNotFound = -163, ExecutableNotFound = -166, InvalidUserPrivilege = -137;
        const int Text = 2048 * 2;                      // NvAPI_UnicodeString, bytes
        const int ProfileSize = 4 + Text + 16;          // NVDRS_PROFILE_V1: 4116
        const int AppSize = 8 + 3 * Text;               // NVDRS_APPLICATION_V1: 12296
        const int SettingSize = 4 + Text + 20 + 2 * 4100; // NVDRS_SETTING_V1: 12320
        const int SettingId = 4 + Text, SettingCurrent = 4 + Text + 20 + 4100;
        static uint Version(int size) => (uint)size | (1u << 16);

        static NvException Failed(string call, int status) => status == InvalidUserPrivilege
            ? new NvException($"{call}: the driver refused the change (status -137: not administrator)")
            : new NvException($"{call} failed (status {status})");

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr QueryFn(uint id);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NoArgs();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int OutPtr(out IntPtr p);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int OnePtr(IntPtr s);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FindProfileFn(IntPtr s, IntPtr name, out IntPtr h);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int CreateProfileFn(IntPtr s, IntPtr profile, out IntPtr h);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int CreateAppFn(IntPtr s, IntPtr h, IntPtr app);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int DeleteAppFn(IntPtr s, IntPtr h, IntPtr name);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FindAppFn(IntPtr s, IntPtr name, out IntPtr h, IntPtr app);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int SetSettingFn(IntPtr s, IntPtr h, IntPtr setting);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int GetSettingFn(IntPtr s, IntPtr h, uint id, IntPtr setting);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int ProfileInfoFn(IntPtr s, IntPtr h, IntPtr profile);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryExW(string name, IntPtr file, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)] static extern IntPtr GetProcAddress(IntPtr module, string name);
        const uint LoadLibrarySearchSystem32 = 0x800;

        // Zeroed native memory for one NVAPI structure, freed with the block.
        sealed class Block : IDisposable
        {
            public readonly IntPtr P; readonly int size;
            public Block(int size) { this.size = size; P = Marshal.AllocHGlobal(size); Marshal.Copy(new byte[size], 0, P, size); }
            public void Text(int offset, string s) { var b = Encoding.Unicode.GetBytes(s.Length > 2047 ? s.Substring(0, 2047) : s); Marshal.Copy(b, 0, P + offset, b.Length); }
            public string ReadText(int offset) => Marshal.PtrToStringUni(P + offset);
            public void U32(int offset, uint v) => Marshal.WriteInt32(P + offset, unchecked((int)v));
            public uint U32(int offset) => unchecked((uint)Marshal.ReadInt32(P + offset));
            public void Dispose() => Marshal.FreeHGlobal(P);
        }

        sealed class Drs : IDisposable
        {
            IntPtr session;
            OnePtr destroy, save;
            FindProfileFn findProfile; CreateProfileFn createProfile; CreateAppFn createApp; DeleteAppFn deleteApp; FindAppFn findApp;
            SetSettingFn setSetting; GetSettingFn getSetting; ProfileInfoFn profileInfo;

            public static Drs Open()
            {
                var module = LoadLibraryExW("nvapi64.dll", IntPtr.Zero, LoadLibrarySearchSystem32);
                if (module == IntPtr.Zero) throw new NvException("nvapi64.dll is not on this PC (no NVIDIA driver)", skip: true);
                var qp = GetProcAddress(module, "nvapi_QueryInterface");
                if (qp == IntPtr.Zero) throw new NvException("nvapi64.dll has no nvapi_QueryInterface");
                var query = Marshal.GetDelegateForFunctionPointer<QueryFn>(qp);
                T Fn<T>(uint id, string what) where T : class
                {
                    var f = query(id);
                    if (f == IntPtr.Zero) throw new NvException($"this NVIDIA driver does not give {what}");
                    return Marshal.GetDelegateForFunctionPointer<T>(f);
                }
                var status = Fn<NoArgs>(0x0150E828, "NvAPI_Initialize")();
                if (status != OK) throw new NvException($"NvAPI_Initialize failed (status {status}): no NVIDIA card in use", skip: true);
                var d = new Drs
                {
                    destroy = Fn<OnePtr>(0xDAD9CFF8, "NvAPI_DRS_DestroySession"),
                    save = Fn<OnePtr>(0xFCBC7E14, "NvAPI_DRS_SaveSettings"),
                    findProfile = Fn<FindProfileFn>(0x7E4A9A0B, "NvAPI_DRS_FindProfileByName"),
                    createProfile = Fn<CreateProfileFn>(0xCC176068, "NvAPI_DRS_CreateProfile"),
                    createApp = Fn<CreateAppFn>(0x4347A9DE, "NvAPI_DRS_CreateApplication"),
                    findApp = Fn<FindAppFn>(0xEEE566B2, "NvAPI_DRS_FindApplicationByName"),
                    deleteApp = Fn<DeleteAppFn>(0x2C694BC6, "NvAPI_DRS_DeleteApplication"),
                    setSetting = Fn<SetSettingFn>(0x577DD202, "NvAPI_DRS_SetSetting"),
                    getSetting = Fn<GetSettingFn>(0x73BF8338, "NvAPI_DRS_GetSetting"),
                    profileInfo = Fn<ProfileInfoFn>(0x61CD6FD6, "NvAPI_DRS_GetProfileInfo"),
                };
                status = Fn<OutPtr>(0x0694D52E, "NvAPI_DRS_CreateSession")(out d.session);
                if (status != OK) throw new NvException($"NvAPI_DRS_CreateSession failed (status {status})");
                status = Fn<OnePtr>(0x375DBD6B, "NvAPI_DRS_LoadSettings")(d.session);
                if (status != OK) { d.Dispose(); throw new NvException($"NvAPI_DRS_LoadSettings failed (status {status})"); }
                return d;
            }

            public IntPtr? FindProfile(string name)
            {
                using (var n = new Block(Text))
                {
                    n.Text(0, name);
                    var status = findProfile(session, n.P, out var h);
                    if (status == OK) return h;
                    if (status == ProfileNotFound) return null;
                    throw Failed("NvAPI_DRS_FindProfileByName", status);
                }
            }

            public Tuple<IntPtr, string> ProfileOf(string exe)
            {
                using (var n = new Block(Text)) using (var app = new Block(AppSize))
                {
                    n.Text(0, exe); app.U32(0, Version(AppSize));
                    var status = findApp(session, n.P, out var h, app.P);
                    if (status == ExecutableNotFound) return null;
                    if (status != OK) throw Failed($"NvAPI_DRS_FindApplicationByName({exe})", status);
                    using (var info = new Block(ProfileSize))
                    {
                        info.U32(0, Version(ProfileSize));
                        status = profileInfo(session, h, info.P);
                        if (status != OK) throw Failed("NvAPI_DRS_GetProfileInfo", status);
                        return Tuple.Create(h, info.ReadText(4));
                    }
                }
            }

            public IntPtr CreateProfile(string name)
            {
                using (var p = new Block(ProfileSize))
                {
                    p.U32(0, Version(ProfileSize)); p.Text(4, name);
                    var status = createProfile(session, p.P, out var h);
                    if (status != OK) throw Failed("NvAPI_DRS_CreateProfile", status);
                    return h;
                }
            }

            public void AddApp(IntPtr profile, string exe)
            {
                using (var a = new Block(AppSize))
                {
                    a.U32(0, Version(AppSize)); a.Text(8, exe); a.Text(8 + Text, exe);
                    var status = createApp(session, profile, a.P);
                    if (status != OK) throw Failed($"NvAPI_DRS_CreateApplication({exe})", status);
                }
            }

            public void DeleteApp(IntPtr profile, string exe)
            {
                using (var n = new Block(Text))
                {
                    n.Text(0, exe);
                    var status = deleteApp(session, profile, n.P);
                    if (status != OK) throw Failed($"NvAPI_DRS_DeleteApplication({exe})", status);
                }
            }

            public uint? Get(IntPtr profile)
            {
                using (var s = new Block(SettingSize))
                {
                    s.U32(0, Version(SettingSize));
                    var status = getSetting(session, profile, Setting, s.P);
                    if (status == SettingNotFound) return null;
                    if (status != OK) throw Failed("NvAPI_DRS_GetSetting", status);
                    return s.U32(SettingCurrent);
                }
            }

            public void Set(IntPtr profile, uint value)
            {
                using (var s = new Block(SettingSize))
                {
                    s.U32(0, Version(SettingSize)); s.U32(SettingId, Setting); s.U32(SettingId + 4, 0); // NVDRS_DWORD_TYPE
                    s.U32(SettingCurrent, value);
                    var status = setSetting(session, profile, s.P);
                    if (status != OK) throw Failed("NvAPI_DRS_SetSetting", status);
                }
            }

            public void Save() { var status = save(session); if (status != OK) throw Failed("NvAPI_DRS_SaveSettings", status); }

            public void Dispose() { if (session != IntPtr.Zero) { destroy(session); session = IntPtr.Zero; } }
        }
    }
}
