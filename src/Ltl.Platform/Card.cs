// A graphics card, a reading of it, and what is the same on every system: the columns of <run>-gpu.csv, a driver's
// version as its maker writes it. The readings themselves come from ICards.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Ltl
{
    public sealed class Card
    {
        public string Luid = "";            // "0x00000000_0x0000EB92": as Windows' GPU counters write it
        public List<string> Luids = new List<string>();   // (a card Windows lists twice, display and render, has two)
        public int Bus = -1, Slot, Function, VendorId, DeviceId;
        public string Vendor = "other", Name = "", Driver = "", DriverShown = "", Pnp = "";
        public double VramMb;
        public bool Software, Integrated;   // (Integrated: graphics inside the processor, as far as its driver tells)
        public string BusId => Bus < 0 ? "" : $"00000000:{Bus:X2}:{Slot:X2}.{Function:X}";   // (nvidia-smi's --id: domain, bus, device, function)
        public override string ToString() => Name;
    }

    public sealed class CardReading
    {
        public double? PowerW, PowerLimitW, PowerShare, Temp, Hotspot, MemTemp, CoreMhz, MemMhz, Busy, MemBusy, MemUsedMb, FanPct, FanRpm, Volts;
        public int? Throttle;   // nvidia-smi's clocks_event_reasons bits: 0x4 power cap, 0x20 too hot (software), 0x40 too hot (hardware), 0x8 current
        public string PowerKind = "";
    }

    public static class CardFacts
    {
        // Whose power a reading is, in words (Card reading's PowerKind). Only the same kind is compared.
        public static string PowerOf(string kind) => kind == "chip" ? "the graphics chip's power, not the whole card's: it reads lower than a whole card would"
            : kind == "processor" ? "the whole processor's power: its graphics and its CPU part are measured together" : "the whole card's power";
        // The columns of <run>-gpu.csv, as nvidia-smi names them (with its units), then the ones only other makers give.
        public const string Columns = "timestamp, power.draw [W], power.limit [W], temperature.gpu, clocks.current.graphics [MHz], clocks.current.memory [MHz], utilization.gpu [%], utilization.memory [%], memory.used [MiB], memory.total [MiB], fan.speed [%], pstate, clocks_event_reasons.active, temperature.hotspot, temperature.memory, fan.rpm, power.share [%], voltage [V], power.kind, card";
        public static string Row(DateTime t, CardReading r, Card c)
        {
            Func<double?, string> f = v => v == null ? "[N/A]" : Math.Round(v.Value, 2).ToString(CultureInfo.InvariantCulture);
            return string.Join(", ", new[] { t.ToString("yyyy/MM/dd HH:mm:ss.fff", CultureInfo.InvariantCulture), f(r.PowerW), f(r.PowerLimitW), f(r.Temp), f(r.CoreMhz), f(r.MemMhz), f(r.Busy), f(r.MemBusy),
                f(r.MemUsedMb), f(c.VramMb > 0 ? c.VramMb : (double?)null), f(r.FanPct), "[N/A]", r.Throttle == null ? "[N/A]" : "0x" + r.Throttle.Value.ToString("X16"),
                f(r.Hotspot), f(r.MemTemp), f(r.FanRpm), f(r.PowerShare), f(r.Volts), r.PowerKind == "" ? "[N/A]" : r.PowerKind, c.Name.Replace(",", " ") });
        }
        // A memory size as drivers write it: a 64-bit or 32-bit number, or the same as raw bytes (REG_BINARY), by maker and age.
        public static double? Bytes(object v)
        {
            if (v is byte[] b) return b.Length >= 8 ? BitConverter.ToUInt64(b, 0) : b.Length >= 4 ? BitConverter.ToUInt32(b, 0) : (double?)null;
            if (v is long l) return (ulong)l; if (v is int i) return (uint)i;
            return null;
        }
        // The NVIDIA driver as NVIDIA numbers it (560.94), from Windows' driver version (32.0.15.6094: its last five digits).
        public static string NvVersion(string windows)
        {
            var d = new string((windows ?? "").Where(char.IsDigit).ToArray()); if (d.Length < 5 || !(windows ?? "").Contains(".")) return null;
            d = d.Substring(d.Length - 5); return d.Substring(0, 3).TrimStart('0') + "." + d.Substring(3);
        }
        public static string MakerName(Card c) => c?.Vendor == "nvidia" ? "NVIDIA" : c?.Vendor == "amd" ? "AMD" : c?.Vendor == "intel" ? "Intel" : "the driver";
    }
}
