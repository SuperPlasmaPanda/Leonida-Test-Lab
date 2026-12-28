// AMD cards' readings (AmdCard.cs), with made-up drivers' answers: nobody of us has a modern AMD card.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ltl
{
    static class AmdCardChecks
    {
        static void Must(bool ok, string what) { if (!ok) throw new Exception(what); }
        static byte[] Metrics(int size, int format, int content, params (int At, ulong Value, int Bytes)[] put)
        {
            var b = new byte[size]; BitConverter.GetBytes((ushort)size).CopyTo(b, 0); b[2] = (byte)format; b[3] = (byte)content;
            foreach (var (at, v, n) in put) Array.Copy(BitConverter.GetBytes(v), 0, b, at, n); return b;
        }
        internal static void Run(Action<string, Action> step)
        {
            step("amd: sensors by AMD's numbers, board power before the chip's, and what a card lacks stays as it was", () =>
            {
                CardReading read(string sensors, bool inside = false) { var all = sensors.Split(' ').Select(x => x.Split('=')).ToDictionary(x => int.Parse(x[0]), x => double.Parse(x[1], U.Inv)); var r = new CardReading { Temp = 40, FanPct = 33, Busy = 12, PowerKind = "share", PowerShare = 50 }; AmdCard.Sensors(i => all.TryGetValue(i, out var v) ? v : null, r, inside); return r; }
                var a = read("1=2970 2=2518 8=54 9=86 14=1320 15=38 19=99 20=61 21=1015 23=262 27=79 35=1 73=304");
                Must(a.PowerW == 304 && a.PowerKind == "board" && a.CoreMhz == 2970 && a.MemMhz == 2518 && a.Temp == 54 && a.MemTemp == 86 && a.Hotspot == 79 && a.FanRpm == 1320 && a.FanPct == 38 && a.Busy == 99 && a.MemBusy == 61 && a.Volts == 1.015 && a.Throttle == 0x4, CardFacts.Row(default, a, new Card()));
                var b = read("1=2400 8=0 23=180 35=6 73=0"); Must(b.PowerW == 180 && b.PowerKind == "chip" && b.Temp == 40 && b.FanPct == 33 && b.Busy == 12 && b.Hotspot == null && b.Volts == null && b.Throttle == 0x28, CardFacts.Row(default, b, new Card()));
                Must(read("23=45", true).PowerKind == "processor", "a processor's power taken for a card's"); Must(read("1=500").PowerKind == "share", "no power read, but its kind changed");
            });
            step("amd: the driver's log, and one that was never written", () =>
            {
                var b = new byte[AmdCard.LogSize]; int at = 16; foreach (var (id, v) in new[] { (1u, 2970u), (23u, 262u), (73u, 304u), (0u, 7u), (8u, 99u) }) { BitConverter.GetBytes(id).CopyTo(b, at); BitConverter.GetBytes(v).CopyTo(b, at + 4); at += 8; }
                Must(AmdCard.Log(b, out _).Count == 0, "read before it was written"); BitConverter.GetBytes(134000000000000000ul).CopyTo(b, 8);
                var l = AmdCard.Log(b, out var when); Must(when > 0 && l.Count == 3 && l[73] == 304, "read past its end: " + string.Join(",", l.Keys)); Must(AmdCard.Log(new byte[8], out _).Count == 0, "a log cut off");
            });
            step("amd: what holds a card back, from each kind of gpu_metrics", () =>
            {
                uint[] was = null; int? why(byte[] b, double? hot = 60) => AmdCard.Throttle(b, hot, 110, ref was);
                byte[] card(ulong bits) => Metrics(120, 1, 3, (112, bits, 8));
                Must(why(card(0)) == 0 && why(card(1)) == 0x4 && why(card(1ul << 16)) == 0x8 && why(card(1ul << 33)) == 0x20, "a card's reasons");
                Must(why(card(1ul << 36)) == 0 && why(card(1ul << 36), 106) == 0x20 && why(card(1ul << 36), null) == 0, "hotspot told by a cool card"); Must(why(card(ulong.MaxValue)) == null, "not told, taken for all");
                Must(why(Metrics(128, 2, 2, (120, 2, 8))) == 0x4 && why(Metrics(120, 2, 1, (108, 2, 4))) == null, "a processor's reasons"); Must(why(null) == null && why(new byte[3]) == null && why(Metrics(120, 1, 3).Take(60).ToArray()) == null, "a file cut off");
                Must(why(Metrics(264, 3, 0, (232, 5, 4))) == null && why(Metrics(264, 3, 0, (232, 5, 4))) == 0 && why(Metrics(264, 3, 0, (232, 9, 4))) == 0x4 && why(Metrics(264, 3, 0, (232, 9, 4), (248, 1, 4))) == 0x20, "a processor that counts how long");
                Must(AmdCard.InProcessor(card(0)) == false && AmdCard.InProcessor(Metrics(264, 3, 0)) == true && AmdCard.InProcessor(null) == null, "card or processor");
            });
            step("amd: impossible values are left out and told, real ones stay", () =>
            {
                var said = new List<string>(); var r = new CardReading { PowerW = 4294967295, PowerKind = "chip", Temp = 65535, CoreMhz = 2970, MemMhz = 2518, FanPct = 0, Busy = 100, Volts = 1.1, Hotspot = 105 }; AmdCard.OnlyPossible(r, said.Add);
                Must(r.PowerW == null && r.PowerKind == "" && r.Temp == null && r.CoreMhz == 2970 && r.FanPct == 0 && r.Busy == 100 && r.Hotspot == 105 && r.Volts == 1.1 && string.Join(",", said) == "power,temperature", string.Join(",", said));
                Must(AmdCard.Percent(9900) == 99 && AmdCard.Percent(100) == 100 && AmdCard.Percent(null) == null, "hundredths of a percent");
            });
            step("amd: names", () =>
            {
                Must(AmdCard.KnownName(0x7550, 0xC0) == "AMD Radeon RX 9070 XT" && AmdCard.KnownName(0x7550, 0xC3) == "AMD Radeon RX 9070" && AmdCard.KnownName(0x7590, 0xDF) == "AMD Radeon RX 9050 4GB" && AmdCard.KnownName(0x7550, 0x01) == null, "" + AmdCard.KnownName(0x7550, 0xC0));
                Must(AmdCard.Name("AMD Radeon(TM) Graphics") == "AMD Radeon Graphics" && AmdCard.Name("AMD Radeon (TM) R5 430") == "AMD Radeon (TM) R5 430" && AmdCard.Name(null) == "", "the trademark sign");
            });
            step("amd: the long list of numbers stands whole in a bug report", () =>
            {
                var all = string.Concat(Enumerable.Range(0, 300).Select(i => $"{i}=1234,")); var l = CardReport.Answers(new Dictionary<string, object> { ["name"] = "x", ["amd_adl"] = all }).ToList();
                Must(!l[0].Contains("1234") && l.All(x => x.Length < 700) && string.Concat(l.Skip(1).Select(x => x.Substring(2))) == "amd_adl: " + all, l.Count + " lines");
            });
        }
    }
}
