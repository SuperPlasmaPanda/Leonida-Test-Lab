// A controller on Linux, read for Play (Ui/PadCards.cs moves over the cards with it): the kernel's own input files,
// /dev/input/event*, which a desktop opens to the person sitting at it. They are only ever read.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace Ltl
{
    static class Pad
    {
        // (linux/input-event-codes.h)
        const int Keys = 1, Axes = 3, South = 0x130, East = 0x131, Start = 0x13B, StickX = 0, StickY = 1, HatX = 0x10, HatY = 0x11;
        sealed record Device(string File, string Name, int Maker, int Model, int Bus);

        // A pad is an input device that has the lower face button; its motion sensors and touchpad are devices of their own, without it.
        static List<Device> Devices()
        {
            var found = new List<Device>();
            foreach (var dir in Directory.Exists("/sys/class/input") ? Directory.GetDirectories("/sys/class/input", "event*") : new string[0])
                try
                {
                    string text(string f) => File.ReadAllText(Path.Combine(dir, "device", f)).Trim(); int hex(string f) => Convert.ToInt32(text(f), 16);
                    var words = text("capabilities/key").Split(' '); int at = words.Length - 1 - South / 64;   // (64 keys a word, the highest first)
                    if (at < 0 || (Convert.ToUInt64(words[at], 16) >> (South % 64) & 1) == 0) continue;
                    found.Add(new Device("/dev/input/" + Path.GetFileName(dir), text("name"), hex("id/vendor"), hex("id/product"), hex("id/bustype")));
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is FormatException || e is ArgumentException) { }   // (unplugged while it was read)
            return found;
        }

        // What controllers are connected.
        static string described; static DateTime describedAt;
        public static string Describe()
        {
            if ((DateTime.UtcNow - describedAt).TotalSeconds < 5 && described != null) return described;
            var names = Devices().Select(d =>
            {
                string n = d.Maker == 0x054C ? d.Model switch { 0x0CE6 => "DualSense", 0x0DF2 => "DualSense Edge", 0x05C4 or 0x09CC => "DualShock 4", _ => d.Name } : d.Maker == 0x045E ? "Xbox controller" : d.Name;
                return d.Maker == 0x054C ? n + " · " + (d.Bus == 5 ? "Bluetooth" : "USB") : n;
            }).Distinct();
            describedAt = DateTime.UtcNow; return described = string.Join(", ", names);
        }

        // ---------------- the buttons now ----------------
        [StructLayout(LayoutKind.Sequential)] struct Poll { public int File; public short Want, Got; }
        [StructLayout(LayoutKind.Sequential)] struct AxisRange { public int Value, Low, High, Fuzz, Flat, Fine; }
        [DllImport("libc", SetLastError = true)] static extern int open(string path, int flags);
        [DllImport("libc")] static extern int close(int file);
        [DllImport("libc", SetLastError = true)] static extern nint read(int file, byte[] into, nint count);
        [DllImport("libc")] static extern int poll([In, Out] Poll[] files, nuint count, int ms);   // (Out: without it what poll writes into Got is not copied back)
        [DllImport("libc")] static extern int ioctl(int file, nuint request, out AxisRange range);
        const int NonBlocking = 0x800, EventSize = 24;   // (struct input_event: a 16-byte time, u16 kind, u16 code, s32 value)

        sealed class Open
        {
            public string Path; public int File; public PadB Buttons; readonly Dictionary<int, AxisRange> range = new(); readonly Dictionary<int, int> at = new();
            public void Range() { foreach (var a in new[] { StickX, StickY }) if (ioctl(File, 0x80184540u + (nuint)a, out AxisRange r) >= 0 && r.High > r.Low) { range[a] = r; at[a] = r.Value; } }   // (EVIOCGABS)
            public void Take(int kind, int code, int value)
            {
                if (kind == Axes) { at[code] = value; return; }
                if (kind != Keys) return; var b = code == South ? PadB.Ok : code == East ? PadB.Back : code == Start ? PadB.Menu : PadB.None;
                Buttons = value != 0 ? Buttons | b : Buttons & ~b;
            }
            // (half way out counts as a push, as with an XInput pad)
            int Way(int stick, int hat)
            {
                if (at.TryGetValue(hat, out var h) && h != 0) return Math.Sign(h);
                if (!range.TryGetValue(stick, out var r)) return 0; double x = (at[stick] - r.Low) * 2.0 / (r.High - r.Low) - 1; return x < -0.5 ? -1 : x > 0.5 ? 1 : 0;
            }
            public PadB Now() { int x = Way(StickX, HatX), y = Way(StickY, HatY); return Buttons | (x < 0 ? PadB.Left : x > 0 ? PadB.Right : 0) | (y < 0 ? PadB.Up : y > 0 ? PadB.Down : 0); }
        }

        static volatile int now; static Reading reading; static readonly object one = new object(); static readonly HashSet<string> refused = new();
        public static PadB Now() => (PadB)now;
        public static void Listen(bool on)
        {
            // (each reader has its own word to stop. One told to may still be on its way out: the new one waits for it)
            if (on == (reading != null)) return; if (reading != null) reading.Over = true; reading = on ? new Reading() : null;
            if (reading is { } mine) new Thread(() => { lock (one) ReadOn(mine); }) { IsBackground = true, Name = "controller" }.Start();
        }
        sealed class Reading { public volatile bool Over; }
        static void ReadOn(Reading mine)
        {
            var pads = new List<Open>(); var buffer = new byte[EventSize * 64]; var lookedAt = DateTime.MinValue;
            try
            {
                while (!mine.Over)
                {
                    if ((DateTime.UtcNow - lookedAt).TotalSeconds > 3)   // (one plugged in later is found too)
                    {
                        lookedAt = DateTime.UtcNow;
                        foreach (var d in Devices().Where(d => pads.All(p => p.Path != d.File)))
                        {
                            int f = open(d.File, NonBlocking | 0x80000); if (f < 0) { if (refused.Add(d.File)) U.Log(Lab.R("window-errors.txt"), $"{DateTime.Now:s} controller {d.Name}: {d.File} could not be opened (error {Marshal.GetLastPInvokeError()})"); continue; }
                            var p = new Open { Path = d.File, File = f }; p.Range(); pads.Add(p);
                        }
                    }
                    if (pads.Count == 0) { Thread.Sleep(100); continue; }
                    var waits = pads.Select(p => new Poll { File = p.File, Want = 1 }).ToArray(); poll(waits, (nuint)waits.Length, 100);
                    for (int i = waits.Length - 1; i >= 0; i--)
                    {
                        if (waits[i].Got == 0) continue; var p = pads[i]; var n = (int)read(p.File, buffer, buffer.Length);
                        if (n <= 0) { if ((waits[i].Got & 1) == 0 || n == 0 || Marshal.GetLastPInvokeError() == 19) { close(p.File); pads.RemoveAt(i); } continue; }   // (19: it is gone)
                        for (int o = 0; o + EventSize <= n; o += EventSize) p.Take(BitConverter.ToUInt16(buffer, o + 16), BitConverter.ToUInt16(buffer, o + 18), BitConverter.ToInt32(buffer, o + 20));
                    }
                    now = (int)pads.Aggregate(PadB.None, (b, p) => b | p.Now());
                }
            }
            finally { foreach (var p in pads) close(p.File); now = 0; }
        }
    }

    // The ring round the card a controller points at.
    sealed class CardRing : UIElement
    {
        static readonly Pen Line = new(new SolidColorBrush(Color.FromRgb(0xFF, 0xA4, 0x5C)), 2.5); AdornerLayer layer;
        // null: the card is not on the screen yet.
        public static CardRing Around(UIElement card)
        {
            var l = AdornerLayer.GetAdornerLayer(card); if (l == null) return null;
            var r = new CardRing { layer = l, IsHitTestVisible = false }; AdornerLayer.SetAdornedElement(r, card); AdornerLayer.SetIsClipEnabled(r, false); l.Children.Add(r); return r;
        }
        public void Remove() => layer.Children.Remove(this);
        public override void Render(DrawingContext dc) => dc.DrawRectangle(null, Line, new Rect(Bounds.Size).Inflate(3), 12, 12);
    }
}
