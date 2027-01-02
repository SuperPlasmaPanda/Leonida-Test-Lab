// Picture quality: the picture test's runs (PictureTest.cs), two builds' pictures of the same spots in the Lab's slider window (Slider.cs), and
// the start of a new run. No score: it shows where two builds differ, not which one is right.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ltl
{
    public partial class MainUi
    {
        // The queue lines of a picture run of this build. (Not the settings picked for every build's tests: each is shown as its maker ships it.)
        static List<string> PictureRun(KnownBuild k, string mode) =>
            PictureTest.Queued(Data.FreeName($"{k.Name}-pictures-{DateTime.Now:MMdd-HHmm}"), k.Name, Data.TreeOf(k.Dir), mode, PictureTest.Lines(SameOf(k, false), GpuIsNvidia()));
        void TakePictures()
        {
            var k = E<ComboBox>("BuildBox").SelectedItem as KnownBuild; if (k == null) { Msg("Add a build first with Add build.", "Picture quality"); return; }
            int spots = PictureTest.Spots(); if (spots == 0) { Msg("The list of spots is not on this PC (" + Words.Folder("Data\\App\\RouteBench") + ").", "Picture quality"); return; }
            var lines = PictureRun(k, E<RadioButton>("PlayS").IsChecked == true ? "series-s" : "series-x"); if ((QueueCheck.Problems(lines).FirstOrDefault() ?? LockedTest.Refused(lines)) is string not) { Msg(k.Name + " can't take these pictures: " + not, "Picture quality"); return; }
            if (!Box($"{k.Name} starts once, goes to {spots} spots and takes a picture of each in 4K. It takes about {PictureTest.Minutes()} minutes. Leave the game's window alone while it runs.\n\nNothing is timed, so this is on no leaderboard. The pictures stay on this PC.", "Take pictures", "Start", no: "Cancel")) return;
            Data.Enqueue($"t{DateTime.Now:yyyyMMddHHmmssfff}-01.txt", lines);
        }

        void PictureQuality() => PictureQuality(PictureTest.All());
        void PictureQuality(List<PictureTest.Taken> all, Action<SliderView, ComboBox, ComboBox> check = null)
        {
            string name(PictureTest.Taken t) => string.Join(" ", U.Pretty(t.Build ?? t.Label)).Trim(); ComboBox boxA = null, boxB = null;
            SliderSides of(PictureTest.Taken a, PictureTest.Taken b)
            {
                if (a == null || b == null) return new SliderSides { More = "No pictures yet. Pick a build in the main window, then press Take pictures here. Do the same with a second build, and compare them here." };
                var ofB = b.Files.ToDictionary(p => p.Name, p => p.File); var more = $"A: {a.Quality}\nB: {b.Quality}"; var other = PictureTest.Differ(a, b);
                if (other.Count > 0) more += "\nGame settings that differ: " + string.Join(", ", other.Select(d => $"{d.Name} ({d.A} / {d.B})"));
                var parts = a.Files.Where(p => ofB.ContainsKey(p.Name)).Select(p => (p.Name, (Func<ImageSource>)(() => Paint.Picture(p.File)), (Func<ImageSource>)(() => Paint.Picture(ofB[p.Name])))).ToList();
                return new SliderSides { A = "A  " + name(a), B = "B  " + name(b), Parts = parts, More = parts.Count == 0 ? "These two runs have no spot in common." : more };
            }
            // (the newest run, against the newest of another build where there is one)
            int second = Math.Max(all.FindIndex(t => t.Build != all[0].Build), Math.Min(1, all.Count - 1));
            UIElement bar(Window w, Action<SliderSides> fill)
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12) }; var take = Flat("Take pictures\u2026", "\uE8B9", TakePictures, "A run of the build picked in the main window"); DockPanel.SetDock(take, Dock.Right); row.Children.Add(take);
                ComboBox pick(string side, string color, string tip, int at)
                {
                    var t = Tx(side, 13, color, FontWeights.Bold); t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(0, 0, 8, 0); row.Children.Add(t);
                    var b = new ComboBox { Style = (Style)win.FindResource("Drop"), Width = 300, Height = 30, Margin = new Thickness(0, 0, 14, 0), HorizontalAlignment = HorizontalAlignment.Left, ToolTip = tip }; AutomationProperties.SetName(b, tip); row.Children.Add(b);
                    foreach (var x in all) b.Items.Add(new ComboBoxItem { Tag = x, Content = $"{name(x)}   {x.At.ToString("d MMM, HH:mm", U.Inv)}", ToolTip = x.Label }); b.SelectedIndex = at; return b;
                }
                boxA = pick("A", ColA, "The build left of the line", second); boxB = pick("B", ColB, "The build right of the line", all.Count == 0 ? -1 : 0);
                PictureTest.Taken now(ComboBox b) => (b.SelectedItem as ComboBoxItem)?.Tag as PictureTest.Taken;
                foreach (var b in new[] { boxA, boxB }) b.SelectionChanged += (s, e) => fill(of(now(boxA), now(boxB)));
                row.Children.Add(new Border()); return row;   // (fills what is left)
            }
            PictureSlider("Picture quality", all.Count == 0 ? of(null, null) : of(all[second], all[0]), bar, check == null ? null : v => check(v, boxA, boxB));
        }
    }
}
