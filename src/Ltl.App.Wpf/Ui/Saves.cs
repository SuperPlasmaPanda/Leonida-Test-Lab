// The Play page's "Saves": the copies the Lab made of the picked build's save (SaveBackups.cs), and the way back to one of them.
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Ltl
{
    public partial class MainUi
    {
        // A copy that could not be made is said, or nobody knows until the day it is needed. (Busy: the next Play makes it.)
        void SaveKept(string no)
        {
            if (no == null) return; Runner.Event("the save was not copied: " + no);
            if (no != SaveBackups.Busy) Toast("Your save was not backed up", char.ToUpper(no[0]) + no.Substring(1), WarnC, null, 10);
        }
        static string SaveDay(DateTime t) => (t.Date == DateTime.Today ? "Today" : t.Date == DateTime.Today.AddDays(-1) ? "Yesterday" : t.ToString("d MMM", U.Inv)) + t.ToString(", HH:mm", U.Inv);

        // check: a self-check that gets the window in place of a person
        void SavesWindow(KnownBuild k, Action<Window> check = null)
        {
            var dir = GameStart.SaveOf(k); SaveBackups.Recover(dir); bool shared = SaveBackups.Real(dir) == SaveBackups.Real(Lab.MySave);
            var w = LabFrame("Saves", 560, 0, false); var list = new StackPanel(); var said = Para("", GoodC); said.Visibility = Visibility.Collapsed;
            void Say(string text, string color) { said.Text = text; said.Foreground = Brush(color); said.Visibility = Visibility.Visible; }
            void Fill()
            {
                list.Children.Clear(); var all = SaveBackups.All(dir); var now = SaveBackups.Now(dir); bool found = false;
                if (all.Count == 0) list.Children.Add(Gap(Para("No copies yet. The first one is made after you play."), 12));
                foreach (var copy in all)
                {
                    var c = copy; var row = new DockPanel { MinHeight = 50 }; UIElement right;
                    if (!found && c.Content == now) { found = true; right = new TextBlock { Text = "Your save now", FontSize = 12, Foreground = Brush(GoodC), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) }; }
                    else { var back = Act("Go back"); back.VerticalAlignment = VerticalAlignment.Center; back.ToolTip = "Play on from " + SaveDay(c.When); back.Click += (s, e) => Back(c); right = back; }
                    DockPanel.SetDock(right, Dock.Right); row.Children.Add(right);
                    var words = Stack(new TextBlock { Text = SaveDay(c.When), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC) }, Gap(Meta(char.ToUpper(c.Why[0]) + c.Why.Substring(1)), 2)); words.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(words);
                    list.Children.Add(new Border { BorderBrush = Brush(LineC), BorderThickness = new Thickness(0, 0, 0, c == all.Last() ? 0 : 1), Child = row });
                }
            }
            void Back(SaveCopy c)
            {
                if (check == null && !Box($"Go back to your save from {SaveDay(c.When)}?" + (shared ? " It changes for every build that plays with this save." : "") + "\n\nThe save you have now is copied first, so you can return to it.", "Saves", "Go back", owner: w)) return;
                if (playProc is { HasExited: false }) { Say("Close the game first.", WarnC); return; }
                SaveBackups.GoingBack = true; list.IsEnabled = false;
                void Done(string no)
                {
                    SaveBackups.GoingBack = false; list.IsEnabled = true; Fill(); Runner.Event(no == null ? $"the save went back to the copy of {c.When:s}" : "the save did not go back: " + no);
                    if (no == null) Say($"Done. Play goes on from {SaveDay(c.When)}.", GoodC); else Say(no, BadC);
                }
                if (check != null) Done(SaveBackups.GoBack(dir, c));
                else Task.Run(() => { string no; try { no = SaveBackups.GoBack(dir, c); } catch (Exception e) { no = e.Message; } win.Dispatcher.BeginInvoke(new Action(() => Done(no))); });
            }
            Fill(); if (SaveBackups.LastNotKept(dir) is { Length: > 0 } why) Say("The last copy was not made: " + why + ".", WarnC);
            var open = LinkBtn("Open folder"); open.Click += (s, e) => { var at = SaveBackups.CopiesOf(dir); Directory.CreateDirectory(at); Os.Desktop.OpenFolder(at); };
            var close = Act("Close"); close.Click += (s, e) => w.Close();
            SetFrame(w, new Border { Padding = new Thickness(24), Child = Stack(
                Para("The Test Lab copies your save before and after you play. " + (shared ? "Your builds share this save." : $"This is the save of {U.PrettyFull(k.Name)}, which has its own.")),
                Gap(new ScrollViewer { MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list }, 8), Gap(said, 12), Footer(open, close)) });
            if (check != null) check(w); else w.ShowDialog();
        }
    }
}
