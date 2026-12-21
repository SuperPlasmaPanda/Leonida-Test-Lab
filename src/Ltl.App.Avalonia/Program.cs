// Leonida Test Lab on Linux: the same window as the Windows app (Ltl.App.Wpf), drawn by Avalonia.
//   leonida-test-lab                 the window
//   leonida-test-lab agent ...       the AI-agent interface (MCP server or command line)
//   leonida-test-lab --play <build>  the window, and that build started
//   --lab <folder>, in front         the Lab folder to use (Settings.txt, Data); without it, the one the program is in
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Simple;

namespace Ltl
{
    public partial class BaseLook : Styles { public BaseLook() => AvaloniaXamlLoader.Load(this); }

    sealed class LabApp : Avalonia.Application
    {
        public override void Initialize()
        {
            RequestedThemeVariant = ThemeVariant.Dark; Name = "Leonida Test Lab";
            Styles.Add(new SimpleTheme()); Styles.Add(new BaseLook());
        }
        const string Fonts = "avares://leonida-test-lab/Fonts#";
        public static AppBuilder Builder() => AppBuilder.Configure<LabApp>().UsePlatformDetect()
            .With(new X11PlatformOptions { WmClass = "leonida-test-lab" })
            .With(new FontManagerOptions
            {
                DefaultFamilyName = Fonts + "LTL Sans",
                // Windows' fonts, which the screens name, and the Lab's own that stand in for them (Fonts/make-fonts.py)
                FontFamilyMappings = new[] { ("Segoe UI", "LTL Sans"), ("Segoe UI Variable Text", "LTL Sans"), ("Segoe UI Variable Display", "LTL Sans"), ("Segoe MDL2 Assets", "LTL Icons"), ("Segoe Fluent Icons", "LTL Icons"), ("Cascadia Mono", "Cascadia Mono"), ("Consolas", "Cascadia Mono") }
                    .ToDictionary(f => f.Item1, f => new FontFamily(Fonts + f.Item2)),
            });
        // What WPF and Avalonia start from differently.
        public static void Defaults()
        {
            Visual.RenderTransformOriginProperty.OverrideDefaultValue<UIElement>(RelativePoint.TopLeft);
            ScrollViewer.VerticalScrollBarVisibilityProperty.OverrideDefaultValue<ScrollViewer>(ScrollBarVisibility.Visible);
            // (no tips in a window that waits for a dialog)
            ToolTip.ToolTipOpeningEvent.AddClassHandler<UIElement>((c, e) => e.Cancel |= Window.GetWindow(c) is { } w && w.OwnedWindows.Any(o => o.IsDialog));
            Look.Ready();
        }
    }

    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Os.Use(new LinuxPlatform()); LabScreen.Now = new WindowScreen(); NotOnThisSystem.Told = Diagnostics.Missing;
            string folder = null;
            if (args.Length > 1 && args[0] == "--lab") { folder = Path.GetFullPath(args[1]); args = args.Skip(2).ToArray(); if (!Directory.Exists(folder)) { Console.Error.WriteLine("There is no folder " + folder); return 1; } }
            bool agent = args.Length > 0 && args[0] == "agent";
            if (!agent) { LabApp.Builder().SetupWithoutStarting(); LabApp.Defaults(); }
            try { Lab.Init(folder); ShippedFiles.Unpack(); }
            catch (Exception e) when (agent) { Console.Error.WriteLine("The Test Lab cannot use its folder: " + e.Message); return 1; }
            catch (Exception e) { Console.Error.WriteLine("The Test Lab cannot use its folder: " + e.Message + "\n\nPut it somewhere you can write to, such as a folder in your home folder or on your games drive."); return 1; }
            if (agent) return Agent.Main(args.Skip(1).ToArray());
            if (args.Length > 0 && args[0] == "--regression") return MainUi.RegressionTest();
            if (args.Length > 0 && args[0] == "--selftest") return MainUi.SelfTest();
            int pi = Array.IndexOf(args, "--play"); if (pi >= 0 && pi + 1 < args.Length) Runner.PlayAsked = MainUi.PlayArg = args[pi + 1];
            // (LTL_PREVIEW=<name>: a preview copy that may open beside the Test Lab in use)
            // (one per person: a "session" on Linux is one terminal or one start from the menu, not the desktop)
            using (var m = new System.Threading.Mutex(true, "LeonidaTestLab.Window" + Environment.GetEnvironmentVariable("LTL_PREVIEW"), new System.Threading.NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false }, out bool mine))
            {
                // (--wait: started by a window that is restarting itself; it is closing.)
                if (!mine && args.Contains("--wait")) { try { mine = m.WaitOne(15000); } catch (System.Threading.AbandonedMutexException) { mine = true; } }
                if (!mine) { if (MainUi.PlayArg != null) MainUi.RequestPlay(MainUi.PlayArg); BringToFront(); return 0; }
                Lab.MoveIntoData(); Engine.WriteList(); MainUi.ForgetOld();
                new MainUi().Run();
            }
            return 0;
        }
        // The window that is open already.
        static void BringToFront()
        {
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(me.ProcessName))
                if (p.Id != me.Id && Os.Windows.Largest((uint)p.Id) is var w && w != IntPtr.Zero) Os.Windows.GiveFocus(w);
        }
    }
}
