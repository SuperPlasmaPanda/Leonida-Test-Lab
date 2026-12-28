// What Direct3D 12 says each graphics card can do: its feature level, shader model and the parts of it that games ask for.
// Asked in a program of its own ("Leonida Test Lab.exe" --card-says): it starts the card's driver, and a broken one takes the
// program that does so down with it. How that program ended is an answer too.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Ltl
{
    public static unsafe class DirectXSays
    {
        public const string Word = "--card-says";
        [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(in Guid iid, out IntPtr factory);
        [DllImport("d3d12.dll")] static extern int D3D12CreateDevice(IntPtr adapter, int level, in Guid iid, out IntPtr device);
        static readonly Guid Factory1 = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"), Device = new Guid("189819f1-1db6-4b57-be54-1821339b85f7");
        static void* Call(IntPtr of, int at) => (*(void***)of)[at];
        static void Release(IntPtr p) { if (p != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Call(p, 2))(p); }

        // The parent's side.
        public static IEnumerable<string> Ask()
        {
            var said = U.Run(Environment.ProcessPath, Word, null, 20000, out var code).Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l != "").ToList();
            if (code != 0) said.Add(code == null ? "asking Direct3D did not end within 20 seconds, or could not start" : $"asking Direct3D ended the program that asked (exit code 0x{code:x8})");
            return said;
        }
        // The child's side.
        public static int Tell()
        {
            int hr = CreateDXGIFactory1(Factory1, out var factory); if (hr != 0) { Console.WriteLine($"no DXGI factory (0x{hr:x8})"); return 0; }
            var d = stackalloc byte[312];
            for (uint i = 0; i < 16; i++)
            {
                IntPtr adapter; if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Call(factory, 12))(factory, i, &adapter) != 0) break;   // (EnumAdapters1)
                ((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Call(adapter, 10))(adapter, d);   // (GetDesc1: a name of 128 letters, then its numbers)
                var u = (uint*)(d + 256); var m = (ulong*)(d + 272);
                Console.WriteLine($"{new string((char*)d)} [{u[0]:X4}:{u[1]:X4} rev {u[3]:X2}] {m[0] >> 20} MB own, {m[2] >> 20} MB shared: {Of(adapter)}"); Console.Out.Flush(); Release(adapter);
            }
            Release(factory); return 0;
        }
        static string Of(IntPtr adapter)
        {
            int hr = D3D12CreateDevice(adapter, 0xb000, Device, out var dev); if (hr != 0) return $"no Direct3D 12 device (0x{hr:x8})";
            var o = new List<string>();
            bool ask(int what, void* into, int size) => ((delegate* unmanaged[Stdcall]<IntPtr, int, void*, uint, int>)Call(dev, 13))(dev, what, into, (uint)size) == 0;   // (CheckFeatureSupport)
            // (a part this Windows does not know yet is "?", which is not the same as "no")
            void add(string name, int feature, int numbers, int at, Func<int, string> say) { var v = stackalloc int[numbers]; for (int i = 0; i < numbers; i++) v[i] = 0; o.Add(name + " " + (ask(feature, v, numbers * 4) ? say(v[at]) : "?")); }
            var levels = stackalloc int[] { 0xb000, 0xb100, 0xc000, 0xc100, 0xc200 }; var fl = stackalloc long[3]; ((int*)fl)[0] = 5; fl[1] = (long)levels; fl[2] = 0;
            o.Add("feature level " + (ask(2, fl, 24) ? $"{(int)fl[2] >> 12}_{((int)fl[2] >> 8) & 15}" : "?"));
            string sm = "?"; for (int v = 0x6a; v >= 0x60; v--) { int x = v; if (ask(7, &x, 4)) { sm = $"{x >> 4}.{x & 15}"; break; } } o.Add("shader model " + sm);
            string yes(int v) => v != 0 ? "yes" : "no"; string tier(int v) => v == 0 ? "no" : $"{v / 10}.{v % 10}";
            add("binding tier", 0, 15, 4, v => v.ToString()); add("tiled resources", 0, 15, 3, v => v.ToString()); add("heap tier", 0, 15, 14, v => v.ToString());
            add("wave ops", 8, 6, 0, yes); add("smallest wave", 8, 6, 1, v => v.ToString()); add("largest wave", 8, 6, 2, v => v.ToString()); add("64-bit numbers", 8, 6, 5, yes);
            add("ray tracing", 27, 3, 2, tier); add("variable rate shading", 30, 5, 2, v => v.ToString()); add("mesh shaders", 32, 2, 0, yes); add("sampler feedback", 32, 2, 1, v => v == 0 ? "no" : U.F(v / 100.0, "0.0"));
            add("enhanced barriers", 41, 3, 1, yes); add("card memory open to the CPU", 45, 2, 1, yes); add("work graphs", 53, 4, 0, tier); add("shares the PC's memory", 16, 5, 2, yes);
            Release(dev); return string.Join(", ", o);
        }
    }
}
