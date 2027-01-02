// Leonida Test Lab: one program.
//   Leonida Test Lab.exe                 the window
//   Leonida Test Lab.exe --helper        the frame-timer helper (the only part with administrator rights)
//   Leonida Test Lab.exe --card-says     what Direct3D says each graphics card can do, for a bug report
//   Leonida Test Lab.exe agent ...       the AI-agent interface (MCP server or command line)
using System;
using System.Linq;

namespace Ltl
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
#if TESTCOPY
            Report.TestCopy = true;
#endif
#if PREVIEW
            Report.Preview = true;
#endif
            U.OneLanguage();
            if (args.Length > 0 && args[0] == DirectXSays.Word) return DirectXSays.Tell();   // (before the folder is touched: another Lab is open)
            Os.Use(new WindowsPlatform()); NotOnThisSystem.Told = Diagnostics.Missing;
            // (a folder that cannot be written, such as one inside Program Files, or a results folder on a drive that is gone)
            bool helper = args.Length > 0 && args[0] == "--helper";
            try { Lab.Init(); if (!helper) { OwnTemp.Use(); NativeParts.Load(typeof(Program).Assembly); } }
            catch (Exception e) when (helper || args.Length > 0 && args[0] == "agent") { Console.Error.WriteLine("The Test Lab cannot use its folder: " + e.Message); return 1; }   // (no window to answer a box: an agent or the helper is told on its error stream)
            catch (Exception e) { MessageBoxW(IntPtr.Zero, "The Test Lab cannot use its folder: " + e.Message + "\n\nUnzip it somewhere you can write to, such as a folder on your games drive.", "Leonida Test Lab", 0x10); return 1; }
            return helper ? Helper.Main(args) : Start(args);
        }
        // (Windows' own box: WPF's needs the libraries that could not be loaded)
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int MessageBoxW(IntPtr owner, string words, string title, uint kind);
        static void Say(string words) => MessageBoxW(IntPtr.Zero, words, "Leonida Test Lab", 0x40);
        static bool Ask(string words) => MessageBoxW(IntPtr.Zero, words, "Leonida Test Lab", 0x24 | 0x10000) == 6;   // (Yes and No, in front)
        // The keyboard's place: WPF's own is a black dotted line, not to be seen on the Lab's dark window. A control whose style says
        // nothing of it gets a light line with a dark one in it, so that it is seen on an orange button too; one that has its own look for it ({x:Null}) keeps that.
        static void KeyboardPlace()
        {
            var ring = (System.Windows.Style)System.Windows.Markup.XamlReader.Parse("<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'><Setter Property='Control.Template'><Setter.Value><ControlTemplate><Grid SnapsToDevicePixels='True'><Rectangle Stroke='#EEE8F2' StrokeThickness='2' RadiusX='6' RadiusY='6'/><Rectangle Margin='2' Stroke='#120F18' StrokeThickness='1' RadiusX='4' RadiusY='4'/></Grid></ControlTemplate></Setter.Value></Setter></Style>");
            System.Windows.EventManager.RegisterClassHandler(typeof(System.Windows.Controls.Control), System.Windows.Input.Keyboard.PreviewGotKeyboardFocusEvent, new System.Windows.Input.KeyboardFocusChangedEventHandler((s, e) =>
            {
                if (!ReferenceEquals(s, e.NewFocus) || s is not System.Windows.Controls.Control c) return;
                var from = System.Windows.DependencyPropertyHelper.GetValueSource(c, System.Windows.FrameworkElement.FocusVisualStyleProperty).BaseValueSource;
                if (from is System.Windows.BaseValueSource.Default or System.Windows.BaseValueSource.DefaultStyle) c.FocusVisualStyle = ring;
            }));
        }
        // (on its own, so that nothing of WPF is touched before its libraries are loaded)
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int Start(string[] args)
        {
            LabScreen.Now = new WindowScreen(); KeyboardPlace();
#if CHECKS
            if (args.Length > 0 && args[0] == "--regression") return MainUi.RegressionTest();
            if (args.Length > 0 && args[0] == "--selftest") return MainUi.SelfTest(new ChecksAsked(args.Skip(1)));
#else
            if (args.Length > 0 && (args[0] == "--regression" || args[0] == "--selftest")) return TryVersion.NoChecks();
#endif
            if (args.Length > 0 && args[0] == "agent") { Native.ToConsole(); return Agent.Main(args.Skip(1).ToArray()); }
            int pi = Array.IndexOf(args, "--play"); if (pi >= 0 && pi + 1 < args.Length) Runner.PlayAsked = MainUi.PlayArg = args[pi + 1];
            // (LTL_PREVIEW=<name>: a preview copy that may open beside the Test Lab in use)
            using (var m = new System.Threading.Mutex(true, "Local\\LeonidaTestLab.Window" + (Report.TestCopy ? ".TestCopy" : "") + Environment.GetEnvironmentVariable("LTL_PREVIEW"), out bool mine))
            {
                // (--wait: started by a window that is restarting itself; it is closing.)
                if (!mine && args.Contains("--wait")) { try { mine = m.WaitOne(15000); } catch (System.Threading.AbandonedMutexException) { mine = true; } }
                using var here = new System.Threading.Mutex(true, "Local\\" + MainUi.FolderName, out bool free);
                if (MainUi.Kept) { if (!mine) { here.Dispose(); m.Dispose(); } /* (its box may stay up: it must not keep the Lab, or a second try, from opening) */ MainUi.AskBack(mine, args.Contains("--not-opened"), Ask, Say); return 0; }
                if (!mine && free) { Native.BringToFront(); MessageBoxW(IntPtr.Zero, MainUi.OtherOpen, "Leonida Test Lab", 0x40); return 0; }
                if (!mine) { if (MainUi.PlayArg != null) MainUi.RequestPlay(MainUi.PlayArg); Native.BringToFront(); return 0; }
                if (MainUi.GoBackFirst(Ask, Say)) return 0;   // (before anything changes a list)
                Lab.MoveIntoData(); Engine.WriteList(); MixedUp.AtStart();
                // (started: the version an update replaced is not needed any more)
                MainUi.ForgetOld(); MainUi.FinishUpdate(); System.Threading.Tasks.Task.Run(() => NativeParts.ForgetOld(OwnTemp.Before));
                new MainUi().Run();
            }
            MainUi.WatchUpdate();
            return 0;
        }
    }
}
