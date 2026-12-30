// What a build's shader making looks like while it goes on (CompileProgress.cs reads it): its steps with a bar each, the time left
// in the step going on, how fast it goes and what it takes of the PC. The same panel stands on the first test's page (FirstTest.cs)
// and in a window of its own, opened from the line at the top while a test compiles or from Play's Warm up.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace Ltl
{
    public partial class MainUi
    {
        // Made once and filled again and again: a moving bar goes on moving, and nothing in it jumps.
        sealed class CompilePanel
        {
            static readonly (ShaderStep Step, string Name)[] Known = { (ShaderStep.Finding, "1. Find shaders"), (ShaderStep.Translating, "2. Translate shaders"), (ShaderStep.Pipelines, "3. Make pipelines") };
            readonly TextBlock title = Tx("", 20, TxtC, FontWeights.SemiBold), sub = Tx("", 13, Txt2C), left = Num("", 14, TxtC, FontWeights.SemiBold), leftSub = Num("", 12, Txt2C);
            readonly (Grid Bar, TextBlock Name, TextBlock Percent, TextBlock Numbers)[] rows; readonly Grid three = new Grid(); readonly StackPanel one = new StackPanel(); readonly Grid oneBar = Track(); readonly ProgressBar moving; readonly TextBlock oneSays = Wrapped(13, TxtC), oneMore = Wrapped(13, Txt2C);
            readonly (Border Box, TextBlock Value, TextBlock What)[] tiles; readonly Border low; readonly UniformGrid tileRow = new UniformGrid { Rows = 1, Columns = 4, Margin = new Thickness(-5, 20, -5, 0) };
            public readonly StackPanel Root = new StackPanel();
            // What a person can do meanwhile, for a page that has room for it.
            public readonly TextBlock Meanwhile = Tx("", 13, Txt2C);
            bool allMade;

            static TextBlock Wrapped(double size, string color) => new TextBlock { FontSize = size, Foreground = Brush(color), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
            static Grid Track() { var g = new Grid { Height = 10 }; g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition()); return g; }
            // A bar filled to a part of its width, 0 to 1.
            internal static void Fill(Grid bar, double part, string color)
            {
                part = double.IsNaN(part) ? 0 : Math.Max(0, Math.Min(1, part)); bar.Children.Clear();
                var back = new Border { Background = Brush(LineC), CornerRadius = new CornerRadius(5) }; Grid.SetColumnSpan(back, 2); bar.Children.Add(back);
                bar.ColumnDefinitions[0].Width = new GridLength(part, GridUnitType.Star); bar.ColumnDefinitions[1].Width = new GridLength(1 - part, GridUnitType.Star);
                if (part > 0) bar.Children.Add(new Border { Background = Brush(color), CornerRadius = new CornerRadius(5) });
            }

            public CompilePanel()
            {
                var head = new DockPanel(); var right = new StackPanel(); right.Children.Add(left); right.Children.Add(leftSub); DockPanel.SetDock(right, Dock.Right); head.Children.Add(right);
                var said = new StackPanel(); said.Children.Add(title); sub.Margin = new Thickness(0, 4, 0, 0); said.Children.Add(sub); head.Children.Add(said); Root.Children.Add(head);
                rows = Known.Select((k, i) =>
                {
                    three.ColumnDefinitions.Add(new ColumnDefinition()); var bar = Track(); var name = Tx(k.Name, 13, TxtC, FontWeights.SemiBold); var pct = Num("", 13, AccC, FontWeights.SemiBold); var nums = Tx("", 12, Txt2C);
                    var line = new DockPanel { Margin = new Thickness(0, 8, 0, 2) }; DockPanel.SetDock(pct, Dock.Right); line.Children.Add(pct); line.Children.Add(name);
                    var col = new StackPanel { Margin = new Thickness(i == 0 ? 0 : 5, 0, i == 2 ? 0 : 5, 0) }; col.Children.Add(bar); col.Children.Add(line); col.Children.Add(nums); Grid.SetColumn(col, i); three.Children.Add(col);
                    return (bar, name, pct, nums);
                }).ToArray();
                three.Margin = one.Margin = new Thickness(0, 20, 0, 0); Root.Children.Add(three);
                moving = new ProgressBar { Height = 10, Maximum = 100, IsIndeterminate = true, Foreground = Brush(AccC), Background = Brush(LineC), BorderThickness = new Thickness(0) };
                one.Children.Add(moving); one.Children.Add(oneBar); one.Children.Add(oneSays); one.Children.Add(oneMore); Root.Children.Add(one);
                tiles = Enumerable.Range(0, 4).Select(_ =>
                {
                    var v = Tx("", 16, TxtC, FontWeights.SemiBold); var w = Tx("", 12, Txt2C); var sp = new StackPanel(); sp.Children.Add(v); w.Margin = new Thickness(0, 2, 0, 0); sp.Children.Add(w);
                    var box = new Border { Background = Brush(SurfC), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10, 14, 11), Margin = new Thickness(5, 0, 5, 0), Child = sp }; tileRow.Children.Add(box); return (box, v, w);
                }).ToArray();
                Root.Children.Add(tileRow);
                low = Warning("Low on memory, so compiling is slower. Closing other programs helps."); low.Margin = new Thickness(0, 14, 0, 0); Root.Children.Add(low);
            }

            // then: what follows by itself ("The test starts by itself after this."), "" for a warm-up on its own.
            public void Show(CompileProgress.View v, string then)
            {
                title.Text = "Compiling " + U.Pretty(v.Build)[0]; sub.Text = ((v.InGame ? "The game makes the rest itself, only the first time. " : "Only the first time. ") + then).Trim();
                Meanwhile.Text = v.InGame ? "Leave the game's window open." : "You can use your PC meanwhile. It may feel slower.";
                var at = v.At; allMade = v.InGame && Done(at); bool counted = at.Percent >= 0, named = !v.InGame && Known.Any(k => k.Step == at.Step);
                left.Text = allMade ? "" : v.MinutesLeft != null ? Capital(CompileProgress.Left(v.MinutesLeft.Value)) + " left" : Time(v.Minutes) + " so far";
                leftSub.Text = v.MinutesLeft == null || v.InGame ? "" : named ? $"in step {Array.FindIndex(Known, k => k.Step == at.Step) + 1} of 3" : "in this step";
                three.Visibility = named ? Visibility.Visible : Visibility.Collapsed; one.Visibility = named ? Visibility.Collapsed : Visibility.Visible;
                for (int i = 0; i < rows.Length; i++)
                {
                    var step = Known[i].Step; var seen = v.Steps.LastOrDefault(s => s.Step == step); bool was = v.Steps.Any(s => s.Step == step), now = step == at.Step, past = step < at.Step;
                    Fill(rows[i].Bar, past ? 1 : now && counted ? at.Percent / 100 : now ? 0.5 : 0, past ? GoodC : now && !counted ? "#7A5638" : AccC);
                    rows[i].Name.Foreground = Brush(now ? AccC : past ? TxtC : Txt2C); rows[i].Percent.Text = now && counted ? $"{Math.Floor(at.Percent):0}%" : "";
                    rows[i].Numbers.Text = now ? Says(seen) : past ? (was ? step == ShaderStep.Finding ? $"{seen.Total:N0} found" : $"{seen.Total:N0} made" : "Done") : "Waiting";
                }
                if (!named)
                {
                    moving.Visibility = counted ? Visibility.Collapsed : Visibility.Visible; oneBar.Visibility = counted ? Visibility.Visible : Visibility.Collapsed; if (counted) Fill(oneBar, at.Percent / 100, AccC);
                    oneSays.Text = allMade ? $"All {at.Total:N0} are made. The game goes into its world now." : counted ? $"{Says(at)}{(v.InGame ? at.Step == ShaderStep.Pipelines ? " pipelines" : " shaders" : "")}, {Math.Floor(at.Percent):0}%" : v.MadeMbLastMinute is double mb ? mb >= 1 ? $"Still working: {mb:N0} MB of shaders made in the last minute." : "No new shaders in the last minute. The build may be reading the game's files." : "Starting.";
                    oneMore.Text = counted ? v.InGame ? "" : (v.MinutesLeft == null && at.Work >= 0 ? "The time left shows once most of it is done. " : "") + "When the game opens it may make more. That is shown here too." : v.Minutes < 1 ? "" : "This build gives no total, so there is no time left to show.";
                    oneMore.Visibility = oneMore.Text == "" ? Visibility.Collapsed : Visibility.Visible;
                }
                tileRow.Visibility = Visibility.Visible;
                Tile(0, Time(v.Minutes), "so far", v.MinutesLeft != null);
                Tile(1, v.PerMinute == null ? "" : v.PerMinute.Value.ToString(v.PerMinute < 10 ? "0.#" : "N0", U.Inv), at.Step == ShaderStep.Pipelines ? "pipelines a minute" : "shaders a minute", v.PerMinute != null && !allMade);
                Tile(2, v.ThreadsBusy == null ? "" : $"{Math.Round(v.ThreadsBusy.Value):0} of {v.Threads}", "processor threads busy", v.ThreadsBusy >= 0.5);
                string free = v.FreeGb == null ? "" : $"{v.FreeGb:0} GB still free";
                if (v.MadeGb != null) Tile(3, v.MadeGb >= 1 ? $"{v.MadeGb.Value.ToString("0.0", U.Inv)} GB" : $"{v.MadeGb * 1024:0} MB", "made" + (free == "" ? "" : ", " + free), true); else Tile(3, v.FreeGb == null ? "" : $"{v.FreeGb:0} GB", "disk still free", v.FreeGb != null);
                low.Visibility = v.LowMemory ? Visibility.Visible : Visibility.Collapsed;
            }
            static bool Done(CompileProgress.Said s) => s.Total > 0 && s.Done >= s.Total;
            // Between the shaders made beforehand and the game's own, and between those and its world: nothing is counted.
            // The last count read can be a little short of the end, so it doesn't stay up.
            public void Opening(string then)
            {
                if (allMade) return;   // (that says already what comes next)
                sub.Text = ("The game is opening. " + then).Trim(); left.Text = leftSub.Text = ""; Meanwhile.Text = "Leave the game's window open.";
                low.Visibility = tileRow.Visibility = Visibility.Collapsed;
                three.Visibility = oneBar.Visibility = oneMore.Visibility = Visibility.Collapsed; one.Visibility = moving.Visibility = Visibility.Visible;
                oneSays.Text = "The game may make more shaders. That is shown here too.";
            }
            void Tile(int i, string value, string what, bool show) { tiles[i].Value.Text = value; tiles[i].What.Text = what; tiles[i].Box.Visibility = show ? Visibility.Visible : Visibility.Collapsed; }
            static string Says(CompileProgress.Said s) => s.Step == ShaderStep.Finding ? $"{s.Total:N0} found so far" : $"{s.Done:N0} of {s.Total:N0}";
            static string Capital(string s) => s == "" ? s : char.ToUpper(s[0]) + s.Substring(1);
            internal static string Time(double minutes) => minutes < 1 ? "Under a minute" : minutes < 120 ? $"{Math.Floor(minutes):0} min" : $"{Math.Floor(minutes / 60):0} h {Math.Floor(minutes % 60):0} min";
        }
        static Border Warning(string text) => new Border { Background = Brush("#2A2118"), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10, 14, 11), Child = new TextBlock { Text = text, FontSize = 13, Foreground = Brush(WarnC), TextWrapping = TextWrapping.Wrap } };

        // "Tell me when it's ready": once the shaders are made, the taskbar button blinks and a sound plays.
        CheckBox TellTick()
        {
            var tick = new CheckBox { Style = (Style)win.FindResource("Tick"), FontSize = 13, Content = "Tell me when it's ready", IsChecked = Lab.Get("TellCompiled", "1") != "0", ToolTip = "The taskbar button blinks and a sound plays when the shaders are made" };
            tick.Click += (s, e) => Lab.Set("TellCompiled", tick.IsChecked == true ? "1" : "0"); return tick;
        }
        object making, hushed;   // (the making that was looked at last; one that was stopped is not "ready")
        void HushReady() => hushed = CompileProgress.Now ?? making;
        string compiling;   // (the build whose shaders were being made at the last refresh)
        void CompileTick()
        {
            var now = CompileProgress.Now; var v = now?.Look();
            if (v == null && compiling != null && MoreToMake()) return;
            if (v == null && compiling != null && making != hushed && making is not CompileProgress { Failed: true } && Lab.Get("TellCompiled", "1") != "0") try { if (!win.IsActive) Shell.Flash(win); Os.Desktop.DoneSound(); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }
            if (now != null) making = now;
            compiling = v?.Build; ui["NowDetails"].Visibility = v != null ? Visibility.Visible : Visibility.Collapsed;
        }
        // The shaders made beforehand are done, and the game that makes the rest is only opening: not ready yet.
        static bool MoreToMake() => Runner.Current is string on && Runner.IsWarmUp(on) && !WarmUpInWorld(U.Read(Lab.R(on + "-status.txt")));
        internal static bool WarmUpInWorld(string status) => Regex.IsMatch(status.TrimStart(), @"^(In the world|On the deck|Timing|Next: |One moment|Flight done|done)");
        void ShowCompileLog(CompileProgress.View v) => ShowLabText("Compiling " + U.Pretty(v.Build)[0], () => { var a = U.Read(v.Log).Trim(); return a != "" ? a : "Nothing written yet."; });

        // The panel in a window of its own; it closes by itself when all shaders are made.
        Window compileWindow;
        void CompileWindow()
        {
            if (compileWindow != null) { compileWindow.Activate(); return; }
            var v = CompileProgress.Now?.Look(); if (v == null) return;
            var w = LabFrame("Compiling " + U.Pretty(v.Build)[0], 820, 0, false); compileWindow = w; var panel = new CompilePanel();
            string Then() => Runner.Warming != null ? "" : "The test starts by itself after this."; panel.Show(v, Then());
            var log = LinkBtn("Show the log"); log.Click += (s, e) => { var now = CompileProgress.Now?.Look(); if (now != null) ShowCompileLog(now); };
            var tick = TellTick(); tick.Margin = new Thickness(0, 18, 0, 0); var close = Act("Close");
            close.Click += (s, e) => w.Close();
            SetFrame(w, new Border { Padding = new Thickness(28, 24, 28, 22), Child = Stack(panel.Root, tick, Footer(log, close)) });
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            t.Tick += (s, e) => StandstillWatch.While("the compiling window", () => { var now = CompileProgress.Now?.Look(); if (now != null) panel.Show(now, Then()); else if (!MoreToMake()) w.Close(); });
            w.Closed += (s, e) => { t.Stop(); compileWindow = null; }; t.Start(); w.Show();
        }
    }
}
