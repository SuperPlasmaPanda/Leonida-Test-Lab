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

namespace Ltl
{
    public partial class MainUi
    {
        List<FrameworkElement> clickable = new List<FrameworkElement>();

        string ListClickable(double? bring)
        {
            if (bring != null && bring >= 0 && bring < clickable.Count) { clickable[(int)bring].BringIntoView(); return "scrolled to " + (int)bring; }
            clickable = new List<FrameworkElement>(); var rows = new List<object>();
            foreach (Window w in Application.Current.Windows.Cast<Window>().ToList()) if (w.IsVisible && w.Content is DependencyObject c) ClickableIn(c, w.Title, rows);
            foreach (var menu in Shell.OpenMenus()) ClickableIn(menu, "(menu)", rows);
            var dir = Lab.R("ui-shots"); Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, "clickable.json"), Json.Write(rows));
            return rows.Count + " things to click: ui-shots/clickable.json";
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
