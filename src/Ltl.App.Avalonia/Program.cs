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
                FontFamilyMappings = new[] { ("LTL Sans", "LTL Sans"), ("LTL Icons", "LTL Icons"), ("Segoe MDL2 Assets", "LTL Icons"), ("Segoe Fluent Icons", "LTL Icons"), ("Cascadia Mono", "Cascadia Mono"), ("Consolas", "Cascadia Mono") }
                    .ToDictionary(f => f.Item1, f => new FontFamily(Fonts + f.Item2)),
            });
        // What WPF and Avalonia start from differently.
        public static void Defaults()
        {
            Visual.RenderTransformOriginProperty.OverrideDefaultValue<UIElement>(RelativePoint.TopLeft);
            ScrollViewer.VerticalScrollBarVisibilityProperty.OverrideDefaultValue<ScrollViewer>(ScrollBarVisibility.Visible);
            // (no tips in a window that waits for a dialog)
            ToolTip.ToolTipOpeningEvent.AddClassHandler<UIElement>((c, e) => e.Cancel |= Window.GetWindow(c) is { } w && w.OwnedWindows.Any(o => o.IsDialog));
            WholePixels.Use(); WholePixels.Lines();
            Look.Ready();
        }
    }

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
            Os.Use(new LinuxPlatform()); LabScreen.Now = new WindowScreen(); NotOnThisSystem.Told = Diagnostics.Missing;
            string folder = null;
            if (args.Length > 1 && args[0] == "--lab") { folder = Path.GetFullPath(args[1]); args = args.Skip(2).ToArray(); if (!Directory.Exists(folder)) { Console.Error.WriteLine("There is no folder " + folder); return 1; } }
            bool agent = args.Length > 0 && args[0] == "agent";
            NativeParts.Load(typeof(Program).Assembly);
            if (!agent) { try { Lab.Init(folder); NativeParts.OwnDriverCache(); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } LabApp.Builder().SetupWithoutStarting(); LabApp.Defaults(); }
            try { Lab.Init(folder); OwnTemp.Use(); ShippedFiles.Unpack(); }
            catch (Exception e) when (agent) { Console.Error.WriteLine("The Test Lab cannot use its folder: " + e.Message); return 1; }
            catch (Exception e) { Tell("The Test Lab cannot use its folder: " + e.Message + "\n\nPut it somewhere you can write to, such as a folder in your home folder or on your games drive."); return 1; }
            if (agent) return Agent.Main(args.Skip(1).ToArray());
#if CHECKS
            if (args.Length > 0 && args[0] == "--regression") return MainUi.RegressionTest();
            if (args.Length > 0 && args[0] == "--selftest") return MainUi.SelfTest(new ChecksAsked(args.Skip(1)));
#else
            if (args.Length > 0 && (args[0] == "--regression" || args[0] == "--selftest")) return TryVersion.NoChecks();
#endif
            int pi = Array.IndexOf(args, "--play"); if (pi >= 0 && pi + 1 < args.Length) Runner.PlayAsked = MainUi.PlayArg = args[pi + 1];
            // (LTL_PREVIEW=<name>: a preview copy that may open beside the Test Lab in use)
            // (one per person: a "session" on Linux is one terminal or one start from the menu, not the desktop)
            using (var m = new System.Threading.Mutex(true, "LeonidaTestLab.Window" + (Report.TestCopy ? ".TestCopy" : "") + Environment.GetEnvironmentVariable("LTL_PREVIEW"), new System.Threading.NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false }, out bool mine))
            {
                // (--wait: started by a window that is restarting itself; it is closing.)
                if (!mine && args.Contains("--wait")) { try { mine = m.WaitOne(15000); } catch (System.Threading.AbandonedMutexException) { mine = true; } }
                using var here = new System.Threading.Mutex(true, MainUi.FolderName, new System.Threading.NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false }, out bool free);
                if (MainUi.Kept) { if (!mine) { here.Dispose(); m.Dispose(); } /* (its box may stay up: it must not keep the Lab, or a second try, from opening) */ MainUi.AskBack(mine, args.Contains("--not-opened"), Ask, Tell); return 0; }
                if (!mine && free) { BringToFront(); Tell(MainUi.OtherOpen); return 0; }
                if (!mine) { if (MainUi.PlayArg != null) MainUi.RequestPlay(MainUi.PlayArg); BringToFront(); return 0; }
                CosmicShortcut.LeftOver();   // (only the one window: an agent's process took the open window's key out of a game being played)
                if (MainUi.GoBackFirst(Ask, Tell)) return 0;   // (before anything changes a list)
                Lab.MoveIntoData(); Engine.WriteList(); MixedUp.AtStart(); MainUi.ForgetOld(); MainUi.FinishUpdate(); System.Threading.Tasks.Task.Run(() => NativeParts.ForgetOld(OwnTemp.Before));
                new MainUi().Run();
            }
            MainUi.WatchUpdate();
            return 0;
        }
        // A message in a window of its own, before the Lab's own window can be made (Windows' message box); on the error stream too.
        static void Tell(string words) => Shown(words, "OK", null);
        static bool Ask(string words) => Shown(words, "Yes", "No");
        static bool Shown(string words, string yes, string no)
        {
            Console.Error.WriteLine(words); var frame = new Avalonia.Threading.DispatcherFrame(); bool said = false;
            Avalonia.Controls.Button Button(string text, bool sure) => new() { Content = text, MinWidth = 88, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, IsDefault = sure, IsCancel = !sure || no == null };
            var row = new Avalonia.Controls.StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right }; var ok = Button(yes, true); row.Children.Add(ok);
            var all = new Avalonia.Controls.StackPanel { Margin = new Thickness(20), Spacing = 18 }; all.Children.Add(new Avalonia.Controls.TextBlock { Text = words, TextWrapping = TextWrapping.Wrap }); all.Children.Add(row);
            var w = new Avalonia.Controls.Window { Title = "Leonida Test Lab", Width = 460, SizeToContent = Avalonia.Controls.SizeToContent.Height, CanResize = false, WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen, Content = all };
            if (no != null) { var refuse = Button(no, false); refuse.Click += (s, e) => w.Close(); row.Children.Add(refuse); }
            ok.Click += (s, e) => { said = true; w.Close(); }; w.Closed += (s, e) => frame.Continue = false; w.Show(); Avalonia.Threading.Dispatcher.UIThread.PushFrame(frame); return said;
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
