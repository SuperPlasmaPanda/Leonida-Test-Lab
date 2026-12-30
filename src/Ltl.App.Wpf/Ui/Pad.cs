// A controller, read for Play (Ui\PadCards.cs moves over the cards with it). A DualSense is read as HID input only (Sony,
// 054C: 0CE6, 0DF2): nothing is ever written to it. Any XInput pad works too.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;

namespace Ltl
{
    static class Pad
    {
        // ---- XInput ----
        [StructLayout(LayoutKind.Sequential)] struct XGamepad { public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
        [StructLayout(LayoutKind.Sequential)] struct XState { public uint Packet; public XGamepad Pad; }
        [DllImport("xinput1_4.dll")] static extern int XInputGetState(int i, out XState s);
        static bool xinputOk = true;
        static PadB ReadXInput()
        {
            if (!xinputOk) return PadB.None; var b = PadB.None;
            try
            {
                for (int i = 0; i < 4; i++)
                {
                    if (XInputGetState(i, out var s) != 0) continue; var p = s.Pad;
                    if ((p.Buttons & 0x1) != 0 || p.LY > 16000) b |= PadB.Up; if ((p.Buttons & 0x2) != 0 || p.LY < -16000) b |= PadB.Down;
                    if ((p.Buttons & 0x4) != 0 || p.LX < -16000) b |= PadB.Left; if ((p.Buttons & 0x8) != 0 || p.LX > 16000) b |= PadB.Right;
                    if ((p.Buttons & 0x1000) != 0) b |= PadB.Ok; if ((p.Buttons & 0x2000) != 0) b |= PadB.Back; if ((p.Buttons & 0x10) != 0) b |= PadB.Menu;
                }
            }
            catch { xinputOk = false; }
            return b;
        }

        // ---- DualSense over HID: input reports only ----
        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle h, ref HidAttr a);
        [StructLayout(LayoutKind.Sequential)] struct HidAttr { public int Size; public ushort Vid, Pid, Ver; }
        [DllImport("setupapi.dll", CharSet = CharSet.Auto)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr w, int f);
        [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid g, int i, ref DevIf d);
        [DllImport("setupapi.dll", CharSet = CharSet.Auto)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref DevIf d, IntPtr detail, int size, out int need, IntPtr info);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [StructLayout(LayoutKind.Sequential)] struct DevIf { public int Size; public Guid Cls; public int Flags; public IntPtr Res; }
        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)] static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);

        static readonly ushort[] SensePids = { 0x0CE6, 0x0DF2 };
        // What controllers are connected, read-only (the device's name from its ids, USB or Bluetooth from its path; nothing is sent to it).
        static string described; static DateTime describedAt;
        public static string Describe()
        {
            if ((DateTime.UtcNow - describedAt).TotalSeconds < 5 && described != null) return described;
            var found = new List<string>();
            try
            {
                foreach (var p in HidPaths())
                {
                    using (var t = CreateFile(p, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                    {
                        if (t.IsInvalid) continue; var a = new HidAttr { Size = Marshal.SizeOf(typeof(HidAttr)) };
                        if (!HidD_GetAttributes(t, ref a) || a.Vid != 0x054C) continue;
                        string n = a.Pid == 0x0CE6 ? "DualSense" : a.Pid == 0x0DF2 ? "DualSense Edge" : a.Pid == 0x05C4 || a.Pid == 0x09CC ? "DualShock 4" : null; if (n == null) continue;
                        var how = p.IndexOf("00001124-0000-1000-8000-00805f9b34fb", StringComparison.OrdinalIgnoreCase) >= 0 || p.IndexOf("bth", StringComparison.OrdinalIgnoreCase) >= 0 ? "Bluetooth" : "USB";
                        var s = n + " · " + how; if (!found.Contains(s)) found.Add(s);
                    }
                }
            }
            catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            try { for (int i = 0; i < 4 && xinputOk; i++) if (XInputGetState(i, out _) == 0) { found.Add("Xbox controller"); break; } } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            describedAt = DateTime.UtcNow; return described = string.Join(", ", found);
        }
        static volatile int sense;   // the DualSense's buttons now (PadB), from its reader thread
        static Thread reader; static volatile bool want;

        static IEnumerable<string> HidPaths()
        {
            HidD_GetHidGuid(out var g); var set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12); if (set == IntPtr.Zero || set == new IntPtr(-1)) yield break;
            try
            {
                for (int i = 0; ; i++)
                {
                    var d = new DevIf { Size = Marshal.SizeOf(typeof(DevIf)) }; if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d)) break;
                    SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out int need, IntPtr.Zero); if (need <= 0) continue;
                    var buf = Marshal.AllocHGlobal(need);
                    try { Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 4 + Marshal.SystemDefaultCharSize); if (SetupDiGetDeviceInterfaceDetail(set, ref d, buf, need, out need, IntPtr.Zero)) yield return Marshal.PtrToStringAuto(buf + 4); }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
        }
        static void ReadSense()
        {
            while (want)
            {
                SafeFileHandle h = null;
                try
                {
                    foreach (var p in HidPaths())
                    {
                        // GENERIC_READ only: this handle can't send anything to the controller.
                        var t = CreateFile(p, 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero); if (t.IsInvalid) continue;
                        var a = new HidAttr { Size = Marshal.SizeOf(typeof(HidAttr)) };
                        if (HidD_GetAttributes(t, ref a) && a.Vid == 0x054C && SensePids.Contains(a.Pid)) { h = t; break; }
                        t.Dispose();
                    }
                    if (h == null) { sense = 0; for (int i = 0; i < 30 && want; i++) Thread.Sleep(100); continue; }
                    using (var fs = new FileStream(h, FileAccess.Read, 1, false))
                    {
                        var r = new byte[547];
                        while (want)
                        {
                            int n = fs.Read(r, 0, r.Length); if (n <= 0) break; if (n < 10) continue;   // (too short to hold the buttons)
                            sense = (int)Decode(r, n);
                        }
                    }
                }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); }
                finally { try { h?.Dispose(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); } sense = 0; }
                for (int i = 0; i < 10 && want; i++) Thread.Sleep(100);
            }
            sense = 0;
        }
        // USB report 0x01 (64 bytes): sticks at 1..4, buttons at 8 (hat low nibble; square, cross, circle, triangle) and 9
        // (L1 R1 L2 R2 create options L3 R3). Bluetooth: the short 0x01 report (buttons at 5 and 6) or 0x31 (USB's, one later).
        static PadB Decode(byte[] r, int n)
        {
            int lx, ly, b0, b1;
            // (Windows hands every report at the longest size the pad declares: 64 bytes over USB, 78 over Bluetooth, so a
            //  Bluetooth pad's short 0x01 report comes padded; told apart by that size, not by its own length)
            if (r[0] == 0x01 && ((n >= 11 && n < 20) || n > 64)) { lx = r[1]; ly = r[2]; b0 = r[5]; b1 = r[6]; }
            else if (r[0] == 0x01) { lx = r[1]; ly = r[2]; b0 = r[8]; b1 = r[9]; }
            else if (r[0] == 0x31 && n > 11) { lx = r[2]; ly = r[3]; b0 = r[9]; b1 = r[10]; }
            else return PadB.None;
            var b = PadB.None; int hat = b0 & 0x0F;
            if (hat == 7 || hat == 0 || hat == 1 || ly < 50) b |= PadB.Up; if (hat == 3 || hat == 4 || hat == 5 || ly > 205) b |= PadB.Down;
            if (hat == 5 || hat == 6 || hat == 7 || lx < 50) b |= PadB.Left; if (hat == 1 || hat == 2 || hat == 3 || lx > 205) b |= PadB.Right;
            if ((b0 & 0x20) != 0) b |= PadB.Ok; if ((b0 & 0x40) != 0) b |= PadB.Back; if ((b1 & 0x20) != 0) b |= PadB.Menu;
            return b;
        }
        public static void Listen(bool on)
        {
            if (on == want) return; want = on;
            if (on && (reader == null || !reader.IsAlive)) { reader = new Thread(ReadSense) { IsBackground = true, Name = "dualsense input" }; reader.Start(); }
        }
        public static PadB Now() => ReadXInput() | (PadB)sense;
    }

    // The ring round the card a controller points at.
    sealed class CardRing : Adorner
    {
        AdornerLayer layer;
        CardRing(UIElement e) : base(e) { IsHitTestVisible = false; }
        // null: the card is not on the screen yet.
        public static CardRing Around(UIElement card) { var l = AdornerLayer.GetAdornerLayer(card); if (l == null) return null; var r = new CardRing(card) { layer = l }; l.Add(r); return r; }
        public void Remove() => layer.Remove(this);
        protected override void OnRender(DrawingContext dc)
        {
            var r = new Rect(AdornedElement.RenderSize); r.Inflate(3, 3);
            dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0xA4, 0x5C)), 2.5), r, 12, 12);
        }
    }
}
