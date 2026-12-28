// What can be clicked in the windows that are open, for a check that presses everything with a real mouse (tests/press-everything.py).
// The window request {"action":"clickable"} writes Results\Internal\ui-shots\clickable.json: each button, box, menu entry and card, with
// its window, its words and its middle in screen pixels. {"action":"clickable","data":{"bring":n}} scrolls the n-th of that list into view first.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ltl
{
    public partial class MainUi
    {
        List<FrameworkElement> clickable = new List<FrameworkElement>(); List<object> clickableRows = new List<object>();

        string ListClickable(double? bring)
        {
            if (bring != null && bring >= 0 && bring < clickable.Count) { clickable[(int)bring].BringIntoView(); return "scrolled to " + (int)bring; }
            clickable = new List<FrameworkElement>(); var rows = new List<object>();
            foreach (Window w in Application.Current.Windows.Cast<Window>().ToList()) if (w.IsVisible && w.Content is DependencyObject c) ClickableIn(c, w.Title, rows);
            foreach (var menu in Shell.OpenMenus()) ClickableIn(menu, "(menu)", rows);
            clickableRows = rows; var dir = Lab.R("ui-shots"); Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, "clickable.json"), Json.Write(rows));
            return rows.Count + " things to click: ui-shots/clickable.json";
        }

        // {"action":"press"}: one of them pressed as a person's click presses it, without the mouse: by its number in the last list, or by its
        // name or words in a new one. text: what a box is filled with, or the line picked in a drop-down. What it opens comes a moment later.
        static string NoIcons(string words) => new string((words ?? "").Where(c => char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.PrivateUse).ToArray()).Trim();   // (a tick's mark and a button's icon are letters too)
        string PressOne(double? n, string words, string window, string text)
        {
            if (n == null) ListClickable(null);
            bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            var found = Enumerable.Range(0, clickable.Count).Where(i => n != null ? i == n : (window == null || Is(Json.S(clickableRows[i], "window"), window)) && (Is(Json.S(clickableRows[i], "name"), words) || Is(NoIcons(Json.S(clickableRows[i], "words")), NoIcons(words)))).ToList();
            if (found.Count == 0) return "not pressed: nothing there called that (see the list)"; if (found.Count > 1) return $"not pressed: {found.Count} things are called that: numbers {string.Join(", ", found)}";
            var e = clickable[found[0]]; var called = NoIcons(Json.S(clickableRows[found[0]], "words")) is { Length: > 0 } w ? w : e.Name;
            if (!e.IsVisible) return "not pressed: it is gone since the list was made"; if (!e.IsEnabled) return $"not pressed: '{called}' is greyed out now";
            Action act = null;
            if (e is TextBox box) { if (text == null) return "not filled: give text"; if (box.IsReadOnly) return "not filled: this box is only for reading"; act = () => box.Text = text; }
            else if (e is ComboBox list)
            {
                if (text == null) { act = () => list.IsDropDownOpen = true; }
                else
                {
                    string Line(object x) => x is ContentControl c ? c.Content as string : x is KnownBuild b ? b.Name : x?.ToString(); var item = list.Items.Cast<object>().FirstOrDefault(x => Is(Line(x), text));
                    if (item == null) return "not picked: its lines are " + string.Join(" | ", list.Items.Cast<object>().Select(Line).Take(60)); act = () => list.SelectedItem = item;
                }
            }
            else if (e is MenuItem line) act = () => Shell.Pick(line);
            else if (e is ButtonBase b) act = () => Shell.Press(b);
            else act = () => Shell.Click(e, new Point(e.ActualWidth / 2, e.ActualHeight / 2));
            win.Dispatcher.BeginInvoke(act, DispatcherPriority.Background); return (text != null ? "set " : "pressed ") + $"'{called}' ({e.GetType().Name})";
        }

        void ClickableIn(DependencyObject o, string window, List<object> rows)
        {
            if (o is UIElement u && !u.IsVisible) return;
            bool stop = o is ButtonBase || o is MenuItem || o is ComboBox || o is TextBox;
            if (o is FrameworkElement e && e.ActualWidth > 0 && (stop || (e.Cursor == Cursors.Hand && (VisualTreeHelper.GetParent(e) as FrameworkElement)?.Cursor != Cursors.Hand)))
            {
                Point at; try { at = Shell.OnScreen(e, new Point(e.ActualWidth / 2, e.ActualHeight / 2)); } catch (InvalidOperationException) { return; }   // (a window that is closing)
                var words = new List<string>(); WordsIn(e, words);
                rows.Add(new Dictionary<string, object> { ["n"] = clickable.Count, ["window"] = window, ["kind"] = e.GetType().Name, ["name"] = e.Name ?? "", ["words"] = string.Join(" ", words), ["tip"] = e.ToolTip as string ?? "",
                    ["x"] = Math.Round(at.X), ["y"] = Math.Round(at.Y), ["width"] = Math.Round(e.ActualWidth), ["height"] = Math.Round(e.ActualHeight), ["enabled"] = e.IsEnabled, ["on"] = (e as ToggleButton)?.IsChecked });
                clickable.Add(e);
            }
            if (stop) return;
            for (int i = 0, n = VisualTreeHelper.GetChildrenCount(o); i < n; i++) ClickableIn(VisualTreeHelper.GetChild(o, i), window, rows);
        }
        static void WordsIn(DependencyObject o, List<string> words)
        {
            if (o is TextBlock t && !string.IsNullOrWhiteSpace(t.Text)) words.Add(t.Text.Trim());
            for (int i = 0, n = VisualTreeHelper.GetChildrenCount(o); i < n; i++) WordsIn(VisualTreeHelper.GetChild(o, i), words);
        }
    }
}
