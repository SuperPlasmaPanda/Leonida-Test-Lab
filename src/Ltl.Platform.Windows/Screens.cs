// The screens of this PC as Windows has them set.
using System;
using System.Runtime.InteropServices;

namespace Ltl
{
    static class Screens
    {
        // The main screen's refresh rate now (Hz; 0 when Windows does not say).
        internal static int PrimaryHz() => Hz(null);
        // Every screen's (one that is off or not plugged in tells nothing).
        internal static int[] AllHz() { var l = new System.Collections.Generic.List<int>(); for (int i = 1; i <= 16; i++) if (Hz(@"\\.\DISPLAY" + i) is int hz && hz > 0) l.Add(hz); return l.ToArray(); }
        static int Hz(string screen)
        {
            try { var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) }; return EnumDisplaySettings(screen, -1, ref dm) && dm.dmDisplayFrequency > 1 ? dm.dmDisplayFrequency : 0; }
            catch { return 0; }
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra; public int dmFields;
            public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels; public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE devMode);
    }
}
