// The bug-report windows, in the window's own look (DESIGN.md: 20 title, 13 body, 11 meta and labels; 8 px steps;
// the accent only on the one main action):
//   AddBugButton  the bug button in the title bar (both modes): opens BugForm
//   BugForm       a bug or a request in the person's own words, recent logs attached (BugReport.MakeUser)
//   AskReports    the first-start question: may the Lab send automatic reports? (asked by AskReportsLater, Trail.cs)
//   AskFullReports  once, of a person whose yes was to short reports: may a crash report hold the log's end and the settings too?
//   ReportView    one report, or several, as folding sections: a summary, the log lines, every log, the JSON as sent
//   ReportsWindow every report on this PC: waiting and sent (Settings > See reports)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace Ltl
{
    public partial class MainUi
    {
        // ---------------- pieces ----------------
        static TextBlock Heading(string t) => new TextBlock { Text = t, FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC), TextWrapping = TextWrapping.Wrap };
        static TextBlock Para(string t, string color = Txt2C) => new TextBlock { Text = t, FontSize = 13, Foreground = Brush(color), TextWrapping = TextWrapping.Wrap, LineHeight = 19 };
        static TextBlock Meta(string t, string color = Txt3C) => new TextBlock { Text = t, FontSize = 11, Foreground = Brush(color), TextWrapping = TextWrapping.Wrap };
        static TextBlock Glyph(string g, double size, string color) => new TextBlock { Text = g, FontFamily = LabFont.Icons, FontSize = size, Foreground = Brush(color), VerticalAlignment = VerticalAlignment.Center };
        static Border Card(UIElement child, double pad = 16) => new Border { Background = Brush(SurfC), CornerRadius = new CornerRadius(10), Padding = new Thickness(pad), Child = child };
        // A round badge with a glyph: the window's subject at a glance.
        static Border Badge(string g, string color) => new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)) { Opacity = 0.16 }, HorizontalAlignment = HorizontalAlignment.Left, Child = new TextBlock { Text = g, FontFamily = LabFont.Icons, FontSize = 18, Foreground = Brush(color), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        static ControlTemplate actTpl;
        // A dialog button: the main one in the accent (one per window), the others raised.
        static Button Act(string text, bool main = false)
        {
            actTpl = actTpl ?? (ControlTemplate)XamlReader.Parse("<ControlTemplate TargetType=\"Button\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"><Border x:Name=\"b\" Background=\"{TemplateBinding Background}\" CornerRadius=\"8\" Padding=\"{TemplateBinding Padding}\"><ContentPresenter HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\"/></Border><ControlTemplate.Triggers><Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"b\" Property=\"Opacity\" Value=\"0.86\"/></Trigger><Trigger Property=\"IsEnabled\" Value=\"False\"><Setter TargetName=\"b\" Property=\"Opacity\" Value=\"0.4\"/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
            return new Button { Content = text, Template = actTpl, Height = 32, Padding = new Thickness(16, 0, 16, 0), Margin = new Thickness(8, 0, 0, 0), FontSize = 13, Cursor = Cursors.Hand,
                Background = Brush(main ? AccC : RaisedC), Foreground = Brush(main ? "#17131F" : TxtC), FontWeight = main ? FontWeights.SemiBold : FontWeights.Normal, IsDefault = main };
        }
        // A text button with no box (a link inside a dialog).
        static Button LinkBtn(string text)
        {
            var b = Act(text); b.Background = Brushes.Transparent; b.Foreground = Brush(Txt2C); b.Padding = new Thickness(0); b.Margin = new Thickness(0);
            b.MouseEnter += (s, e) => b.Foreground = Brush(TxtC); b.MouseLeave += (s, e) => b.Foreground = Brush(Txt2C); return b;
        }
        static UIElement Footer(UIElement left, params Button[] right)
        {
            var d = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 24, 0, 0) };
            if (left != null) { DockPanel.SetDock(left, Dock.Left); d.Children.Add(left); }
            foreach (var b in right.Reverse()) { DockPanel.SetDock(b, Dock.Right); d.Children.Add(b); }
            return d;
        }
        // A text field in the Lab's look, with a hint while empty.
        static (Border box, TextBox text) Field(string hint, int max, double height = 0)
        {
            var t = new TextBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brush(TxtC), CaretBrush = Brush(TxtC), FontSize = 13, Padding = new Thickness(10, 8, 10, 8), MaxLength = max, VerticalContentAlignment = height > 0 ? VerticalAlignment.Top : VerticalAlignment.Center };
            if (height > 0) { t.AcceptsReturn = true; t.TextWrapping = TextWrapping.Wrap; t.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; }
            var h = new TextBlock { Text = hint, Foreground = Brush(Txt3C), FontSize = 13, Margin = new Thickness(13, 9, 10, 0), VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, TextWrapping = TextWrapping.Wrap };
            t.TextChanged += (s, e) => h.Visibility = t.Text == "" ? Visibility.Visible : Visibility.Collapsed;
            var g = new Grid(); g.Children.Add(t); g.Children.Add(h);
            var box = new Border { Background = Brush(RaisedC), BorderBrush = Brush(LineC), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Child = g };
            if (height > 0) box.Height = height; else box.MinHeight = 36;
            t.GotKeyboardFocus += (s, e) => box.BorderBrush = Brush("#5A4F6A"); t.LostKeyboardFocus += (s, e) => box.BorderBrush = Brush(LineC);
            return (box, t);
        }
        static StackPanel Stack(params UIElement[] items) { var p = new StackPanel(); foreach (var i in items) p.Children.Add(i); return p; }
        static T Gap<T>(T e, double top) where T : FrameworkElement { e.Margin = new Thickness(e.Margin.Left, top, e.Margin.Right, e.Margin.Bottom); return e; }

        // ---------------- the bug button (title bar, both modes) ----------------
        void AddBugButton()
        {
            var bar = (Panel)win.FindName("HeadRight"); var more = (UIElement)win.FindName("BtnMore");
            var b = new Button { Style = (Style)win.FindResource("Tool"), Padding = new Thickness(9, 0, 9, 0), Content = Glyph("\uEBE8", 16, "#D9CFE3"), ToolTip = "Report a bug or ask for something" };
            AutomationProperties.SetName(b, "Report a bug");
            b.Click += (s, e) => BugForm();
            bar.Children.Insert(bar.Children.IndexOf(more), b);
        }

        // ---------------- a bug or a request, in the person's words ----------------
        Window bugForm;
        void BugForm() => BugForm(null);
        // about: the failed test it is of, already written in; the person can add to it, and nothing goes before Send is pressed.
        void BugForm(FailedTest about)
        {
            if (bugForm != null) { bugForm.Activate(); return; }
            var w = LabFrame("Report a bug or request", 560, 0, false); bugForm = w; w.Closed += (s, e) => bugForm = null;
            CardReport.Prepare();   // (asks the card's driver while the person writes)
            var (build, exe, _) = about != null ? (about.Build, about.Exe, false) : BugReport.LastUsed(); var pretty = string.IsNullOrEmpty(build) ? null : U.Pretty(build);
            var sp = new StackPanel { Margin = new Thickness(24) };

            // Bug | Request
            var seg = new StackPanel { Orientation = Orientation.Horizontal };
            RadioButton segBtn(string t, string g) { var r = new RadioButton { Style = (Style)win.FindResource("Seg"), GroupName = "bugkind", Height = 32, MinWidth = 104, Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { Glyph(g, 12, Txt2C), new TextBlock { Text = t, FontSize = 13, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center } } } }; seg.Children.Add(r); return r; }
            var isBug = segBtn("Bug", "\uEBE8"); var isReq = segBtn("Request", "\uE82F"); isBug.IsChecked = true;
            var segBox = new Border { Background = Brush("#211B2B"), CornerRadius = new CornerRadius(8), Padding = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Left, Child = seg };
            var top = new DockPanel(); top.Children.Add(segBox);
            if (pretty != null) { var of = Meta($"About {pretty[0]} {pretty[1]}".Trim()); of.VerticalAlignment = VerticalAlignment.Center; of.HorizontalAlignment = HorizontalAlignment.Right; of.ToolTip = about != null ? "The test " + about.Label : "The build last played or tested"; top.Children.Add(of); }
            sp.Children.Add(top);

            var titleLbl = Gap(Caps("Title"), 24); var (titleBox, title) = Field("", BugReport.TitleMax);
            var msgLbl = Gap(Caps(""), 16); var (msgBox, msg) = Field("", BugReport.MessageMax, 148);
            var count = Meta(""); count.HorizontalAlignment = HorizontalAlignment.Right; count.Margin = new Thickness(0, 4, 0, 0);
            sp.Children.Add(titleLbl); sp.Children.Add(Gap(titleBox, 8)); sp.Children.Add(msgLbl); sp.Children.Add(Gap(msgBox, 8)); sp.Children.Add(count);

            // the logs: always with a bug, a switch with a request
            var logsOn = new CheckBox { Style = (Style)win.FindResource("Switch"), VerticalAlignment = VerticalAlignment.Center, IsChecked = false };
            var logsMark = Glyph("\uE73E", 14, GoodC);
            var logsHead = new TextBlock { FontSize = 13, Foreground = Brush(TxtC), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            var logsWhat = Gap(Meta("Logs: what your graphics card and its driver can do and refused, the builds in your Lab, how their last tests ended, a few of the Lab's settings, its recent events and errors, the last buttons pressed in it, the last shader warm-up and setup of a build, a build's own crash log, and the end of the game's log from the last Play" + (pretty != null ? $" of {pretty[0]}" : "") + " and the last benchmark. In every report: the build, this PC's graphics card, processor, memory, driver and " + Os.Name + ". Your name, PC name and folders are taken out."), 8);
            var logsRow = new StackPanel { Orientation = Orientation.Horizontal }; var markHost = new Grid { MinWidth = 14 }; markHost.Children.Add(logsMark); markHost.Children.Add(logsOn);
            logsRow.Children.Add(markHost); logsRow.Children.Add(logsHead);
            sp.Children.Add(Gap(Card(Stack(logsRow, logsWhat)), 16));

            var pub = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 16, 0, 0) };
            pub.Children.Add(Glyph("\uE774", 12, Txt3C)); var pubText = Meta("Reports are public on GitHub, so leave out anything private."); pubText.Margin = new Thickness(8, 0, 0, 0); pub.Children.Add(pubText);
            sp.Children.Add(pub);

            var peek = LinkBtn("Show what gets sent"); var cancel = Act("Cancel"); var send = Act("Send", true);
            sp.Children.Add(Footer(peek, cancel, send));

            void kind()
            {
                bool bug = isBug.IsChecked == true;
                titleLbl.Text = "TITLE"; ((TextBlock)((Grid)titleBox.Child).Children[1]).Text = bug ? "The Play button does nothing" : "A dark and light switch for Play";
                msgLbl.Text = bug ? "WHAT HAPPENED" : "WHAT YOU'D LIKE";
                ((TextBlock)((Grid)msgBox.Child).Children[1]).Text = bug ? "What did you do, what did you expect, and what happened instead?" : "What should the Lab do, and how would it help you?";
                logsMark.Visibility = bug ? Visibility.Visible : Visibility.Collapsed; logsOn.Visibility = bug ? Visibility.Collapsed : Visibility.Visible;
                logsHead.Text = bug ? "Recent logs are attached" : "Attach recent logs";
            }
            bool sending = false;
            void ready() { send.IsEnabled = !sending && title.Text.Trim() != "" && msg.Text.Trim() != ""; count.Text = $"{msg.Text.Length} / {BugReport.MessageMax}"; }
            isBug.Checked += (s, e) => kind(); isReq.Checked += (s, e) => kind(); title.TextChanged += (s, e) => ready(); msg.TextChanged += (s, e) => ready();
            if (about != null)
            {
                title.Text = $"{about.Code.Code}: {about.Code.Means}"; msg.Text = $"{about.Head}. {about.Why}\n\n";
                if (BugReport.WentByItself(about.Build, about.Since)) sp.Children.Insert(1, Gap(Meta("The Lab already sent a short report of this by itself. This one adds the logs, and what you saw."), 12));
            }
            kind(); ready();

            bool withLogs() => isBug.IsChecked == true || logsOn.IsChecked == true;
            // (what was shown is what is sent: the same report while nothing in the window is changed, the same logs after that)
            List<KeyValuePair<string, string>> shownLogs = null; Dictionary<string, object> shownReport = null; string shownFor = null;
            Dictionary<string, object> make() => BugReport.MakeUser(isBug.IsChecked == true, title.Text, msg.Text, build, exe, withLogs() ? shownLogs ?? BugReport.RecentLogs(build, Trail(), about?.Label) : null);
            string words() => $"{isBug.IsChecked}|{withLogs()}|{title.Text.Length}|{title.Text}|{msg.Text}";
            peek.Click += (s, e) =>
            {
                shownLogs = withLogs() ? BugReport.RecentLogs(build, Trail(), about?.Label) : null; shownReport = make(); shownFor = words();
                ReportView("What gets sent", "Exactly this goes to the Test Lab's GitHub page when you press Send.", new[] { shownReport });
            };
            cancel.Click += (s, e) => w.Close();
            send.Click += (s, e) =>
            {
                if (sending) return; sending = true; send.IsEnabled = false; send.Content = "Sending…"; cancel.IsEnabled = false;
                var r = words() == shownFor ? shownReport : make(); string why = ""; int issue = 0; bool saved = true, refused = false; string copy = null;
                System.Threading.Tasks.Task.Run(() => { var f = BugReport.QueueUser(r); saved = f != null; if (saved) { issue = BugReport.SendNow(f, out why); refused = issue == 0 && File.Exists(Path.Combine(BugReport.Refused, Path.GetFileName(f))); } if (issue == 0 && Report.Preview) copy = BugReport.SaveForHand(r); })
                    .ContinueWith(_ => w.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (saved && !refused) { SetFrameContent(w, BugSent(w, issue, why, copy)); return; }
                        pubText.Text = refused ? $"It was not taken: {why}. What you wrote is still here: change it and press Send again." : "It could not be saved, so it was not sent. Is the Test Lab's drive full? What you wrote is still here: try again."; pubText.Foreground = Brush(BadC);
                        sending = false; send.Content = "Send"; cancel.IsEnabled = true; ready();
                    })));
            };
            SetFrame(w, sp); w.Show(); if (about == null) title.Focus(); else { msg.Focus(); msg.CaretIndex = msg.Text.Length; }
        }
        static void SetFrameContent(Window w, UIElement content) { var d = (DockPanel)w.Content; d.Children.RemoveAt(d.Children.Count - 1); d.Children.Add(content); }
        UIElement BugSent(Window w, int issue, string why, string copy)
        {
            var sp = new StackPanel { Margin = new Thickness(24) };
            var done = Act("Done", true); done.Click += (s, e) => w.Close();
            if (issue != 0)
            {
                sp.Children.Add(Badge("\uE73E", GoodC)); sp.Children.Add(Gap(Heading("Thanks, it's sent"), 16));
                sp.Children.Add(Gap(Para(issue > 0 ? $"It is issue #{issue} on the Test Lab's GitHub page. You can follow it there." : "It is on the Test Lab's GitHub page."), 8));
                Button open = null; if (issue > 0) { open = Act("Open on GitHub"); open.Click += (s, e) => U.Open($"https://github.com/{BugReport.Repo}/issues/{issue}", ""); }
                sp.Children.Add(open == null ? Footer(null, done) : Footer(null, open, done));
            }
            else
            {
                sp.Children.Add(Badge("\uE823", WarnC)); sp.Children.Add(Gap(Heading("Saved for later"), 16));
                sp.Children.Add(Gap(Para("It goes out by itself the next time the Test Lab can send it."), 8));
                sp.Children.Add(Gap(Meta("Why it waits: " + why), 8));
                // (a preview's: a copy to hand over, should it never get out)
                Button folder = null; if (copy != null) { sp.Children.Add(Gap(Para("A copy is saved too. You can send it yourself to the person who gave you this preview."), 8)); folder = Act("Open its folder"); folder.Click += (s, e) => Os.Desktop.OpenFolder(Path.GetDirectoryName(copy)); }
                sp.Children.Add(folder == null ? Footer(null, done) : Footer(null, folder, done));
            }
            return sp;
        }

        // ---------------- the first-start question ----------------
        void AskReports()
        {
            var w = LabFrame("Bug reports", 600, 0, false); reportsAsk = w; w.Closed += (s, e) => reportsAsk = null;
            var sp = new StackPanel { Margin = new Thickness(20, 16, 20, 18) };
            sp.Children.Add(Heading("Help fix bugs?"));
            sp.Children.Add(Gap(Para("Send anonymous reports to the Test Lab's public GitHub page when a setting doesn't apply or the game crashes. You can change this any time in Settings."), 6));
            var g = Lists(new[] { "The build and setting", "The settings of a crashed game", "The end of the game's log, its first errors", "Card, CPU, RAM, driver, " + Os.Name, LedUpIs, OverlaysIs }, new[] { "Your or your PC's name", "Your folders and files", "Saves, pictures, addresses" });
            sp.Children.Add(Gap(Card(g, 12), 12));
            if (!Report.Preview) sp.Children.Add(Gap(Para(StatsWhy), 12));   // (a preview sends no stats: the finished version asks about them)
            var example = LinkBtn("Example"); var statsEx = LinkBtn("Stats example"); var no = Act("No thanks"); var only = Act(Report.Preview ? "Send reports" : "Bug reports only", Report.Preview); var yes = Act("Reports and stats", true);
            example.Click += (s, e) => ReportView("An example bug report", "One report, exactly as it is sent. Yours would be about your own builds.", new[] { (Dictionary<string, object>)Json.Parse(BugReport.Sample()) });   // (the question stays open behind it)
            statsEx.Click += (s, e) => ShowLabText("An example of anonymous stats (one, exactly as it is sent)", Stats.Sample);
            void set(Dictionary<string, string> answer) { if (Report.Preview) { answer.Remove("StatsAsked"); answer.Remove("ShareStats"); } Lab.SetMany(answer); w.Close(); }
            no.Click += (s, e) => set(new Dictionary<string, string> { ["ReportsAsked"] = "1", ["SendBugReports"] = "0", ["StatsAsked"] = "1", ["ShareStats"] = "0" });
            void say(bool stats)
            {
                set(new Dictionary<string, string> { ["ReportsAsked"] = "1", ["ReportsExplained"] = "1", ["ReportsFull"] = "1", ["ReportsMore"] = "1", ["SendBugReports"] = "1", ["StatsAsked"] = "1", ["ShareStats"] = stats ? "1" : "0" });
                System.Threading.Tasks.Task.Run(() => { BugReport.SendPending(); Stats.SendPending(); });
            }
            only.Click += (s, e) => say(false); yes.Click += (s, e) => say(true);
            var links = new StackPanel { Orientation = Orientation.Horizontal }; links.Children.Add(example); statsEx.Margin = new Thickness(12, 0, 0, 0); if (!Report.Preview) links.Children.Add(statsEx);
            sp.Children.Add(Report.Preview ? Footer(links, no, only) : Footer(links, no, only, yes));
            yes.IsDefault = false; SetFrame(w, sp); w.Show();   // (no button has the focus or answers Enter: the window comes up by itself, and a key meant for something else is not a yes. Tab reaches them)
        }
        const string StatsWhy = "Anonymous stats too? Which builds crash on which cards, how long shader warm-ups take, the settings people play with, how Play sessions end, what causes stutters, video memory use and Lab steps that fail. So we know what to fix and test first.";
        // Two columns: what is in it, what never is.
        static Grid Lists(string[] inIt, string[] never)
        {
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) }); g.ColumnDefinitions.Add(new ColumnDefinition());
            StackPanel list(string head, string glyph, string color, string[] items)
            {
                var p = Stack(Caps(head));
                foreach (var i in items) { var r = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 5, 0, 0) }; var t = new TextBlock { Text = i, FontSize = 12, Foreground = Brush(Txt2C), Margin = new Thickness(7, 0, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 190 }; var gl = Glyph(glyph, 11, color); gl.VerticalAlignment = VerticalAlignment.Top; gl.Margin = new Thickness(0, 3, 0, 0); r.Children.Add(gl); r.Children.Add(t); p.Children.Add(r); }
                return p;
            }
            var a = list("In it", "\uE73E", GoodC, inIt); var b = list("Never in it", "\uE711", BadC, never);
            Grid.SetColumn(b, 2); g.Children.Add(a); g.Children.Add(b);
            return g;
        }

        const string LedUpIs = "The last 30 seconds: memory, card, fps", OverlaysIs = "Free space, kind of drive, open overlays";
        // Once, for a person who turned bug reports on when they held less (a few log lines before 3.1.0; nothing of what led up to a crash before 4.0): may they hold more now?
        void AskFullReports()
        {
            var w = LabFrame("Bug reports", 500, 0, false); reportsAsk = w; w.Closed += (s, e) => reportsAsk = null;
            bool had = BugReport.Full;   // (3.1.0's list is known and stays, whatever is picked: only what is new is asked about)
            var sp = new StackPanel { Margin = new Thickness(20, 16, 20, 18) };
            sp.Children.Add(Heading("Send more about a crash?"));
            sp.Children.Add(Gap(Para("Thanks for sending bug reports. They often didn't say enough to find out why a build crashed, so they can now hold more. They are public, on the Test Lab's GitHub page."), 6));
            sp.Children.Add(Gap(Card(Lists((had ? new string[0] : new[] { "The whole crash record", "The settings of the game", "The end of the game's log", "Your CPU and RAM" }).Concat(new[] { "The first errors in the game's log", "How far the game got", LedUpIs, "What changed since it last worked", OverlaysIs }).ToArray(), new[] { "Your or your PC's name", "Your folders and files", "Saves, pictures, addresses" }), 12), 12));
            var example = LinkBtn("Example"); var no = Act(had ? "Keep them as they are" : "Keep them short"); var yes = Act("Yes, send more", true);
            example.Click += (s, e) => ReportView("An example bug report", "One report, exactly as it is sent. Yours would be about your own builds.", new[] { (Dictionary<string, object>)Json.Parse(BugReport.Sample()) });
            void say(string more) { Lab.SetMany(new Dictionary<string, string> { ["ReportsFullAsked"] = "1", ["ReportsMoreAsked"] = "1", ["ReportsFull"] = had ? "1" : more, ["ReportsMore"] = more }); w.Close(); }
            no.Click += (s, e) => say("0"); yes.Click += (s, e) => say("1");
            sp.Children.Add(Footer(example, no, yes));
            yes.IsDefault = false; SetFrame(w, sp); w.Show();   // (as the first-start question: only a button that was picked answers)
        }

        // Once, for a person who said yes to bug reports before the stats were asked about: just the stats.
        void AskStats()
        {
            var w = LabFrame("Anonymous stats", 500, 0, false); reportsAsk = w; w.Closed += (s, e) => reportsAsk = null;
            var sp = new StackPanel { Margin = new Thickness(20, 16, 20, 18) };
            sp.Children.Add(Heading("Share anonymous stats too?"));
            sp.Children.Add(Gap(Para("Thanks for sending bug reports. " + StatsWhy.Substring(StatsWhy.IndexOf('?') + 2) + " You can change this any time in Settings."), 6));
            sp.Children.Add(Gap(Card(Lists(new[] { "Build, setting names and values", "Times, counts, crash causes", "Card, CPU, RAM, driver" }, new[] { "Your or your PC's name", "Your folders and files", "Saves, pictures, addresses" }), 12), 12));
            var example = LinkBtn("Example"); var no = Act("No thanks"); var yes = Act("Yes, share stats", true);
            example.Click += (s, e) => ShowLabText("An example of anonymous stats (one, exactly as it is sent)", Stats.Sample);
            no.Click += (s, e) => { Lab.SetMany(new Dictionary<string, string> { ["StatsAsked"] = "1", ["ShareStats"] = "0" }); w.Close(); };
            yes.Click += (s, e) => { Lab.SetMany(new Dictionary<string, string> { ["StatsAsked"] = "1", ["ShareStats"] = "1" }); w.Close(); System.Threading.Tasks.Task.Run(() => Stats.SendPending()); };
            sp.Children.Add(Footer(example, no, yes));
            yes.IsDefault = false; SetFrame(w, sp); w.Show();   // (as the first-start question: only a button that was picked answers)
        }

        // Before the first Community test is shared: may they be? Sharing is the button that stands out; nothing goes out by itself before one is pressed.
        void AskShare()
        {
            var w = LabFrame("Share results", 560, 0, false); reportsAsk = w; w.Closed += (s, e) => reportsAsk = null;
            var sp = new StackPanel { Margin = new Thickness(20, 16, 20, 18) };
            sp.Children.Add(Heading("Share your test results?"));
            sp.Children.Add(Gap(Para("Your Community tests can go on the public results website, so people can see how builds run on a PC like theirs. Nothing goes there by itself before you choose."), 6));
            sp.Children.Add(Gap(Card(Lists(new[] { "The build and its version", "Fps, stutters, frame times", "Graphics card, processor, RAM", "Driver and " + Os.Name + " version", "Picture and changed settings", "A random number for this Lab" }, new[] { "Your or your PC's name", "Your folders and files", "Saves, pictures, logs" }), 12), 12));
            sp.Children.Add(Gap(Para("If you share, each Community test is sent when it ends. To keep one to yourself, untick Community test before you run it. You can change your answer any time in Settings, under Sharing."), 12));
            var example = LinkBtn("See what is sent"); var site = LinkBtn(SiteName); var no = Act("Don't share"); var yes = Act("Share my results", true);
            example.Click += (s, e) => Reads.Ask("what is sent for a result", () => Community.Waiting().Select(Community.Upload).LastOrDefault(u => u != null), u => ShowLabText("Your newest result, exactly as it would be sent", () => u ?? "The result can't be read any more.", true), x => Diagnostics.Log("what is sent for a result", x));
            site.Click += (s, e) => U.Open(CommunitySite, "");
            void say(bool share)
            {
                w.Close(); Reads.Ask("the answer about sharing", () => { Community.Answer(share); Community.FollowAnswer(); return true; }, _ => { glanceFor = null; SafeRefresh(); }, x => { Diagnostics.Log("the answer about sharing", x); Toast("Your answer was not saved", x.Message, BadC, null); });
            }
            no.Click += (s, e) => say(false); yes.Click += (s, e) => say(true);
            var links = new StackPanel { Orientation = Orientation.Horizontal }; links.Children.Add(example); site.Margin = new Thickness(12, 0, 0, 0); links.Children.Add(site);
            sp.Children.Add(Footer(links, no, yes));
            yes.IsDefault = false; SetFrame(w, sp); w.Show();   // (as the first-start question: only a button that was picked answers)
        }

        // ---------------- a report, readable ----------------
        // A folding section: a header row (chevron, name, a note on the right) and its body.
        static Border Section(string name, string note, string noteColor, UIElement body, bool open)
        {
            var chev = Glyph(open ? "\uE70D" : "\uE76C", 10, Txt3C); chev.Width = 16;
            var head = new DockPanel { Background = Brushes.Transparent, Cursor = Cursors.Hand };
            var n = Meta(note ?? "", noteColor ?? Txt3C); n.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(n, Dock.Right); head.Children.Add(n);
            var left = new StackPanel { Orientation = Orientation.Horizontal }; left.Children.Add(chev); left.Children.Add(new TextBlock { Text = name, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brush(TxtC), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            head.Children.Add(left);
            var holder = new Border { Margin = new Thickness(0, 12, 0, 0), Child = body, Visibility = open ? Visibility.Visible : Visibility.Collapsed };
            head.MouseUp += (s, e) => { if (e.ChangedButton != MouseButton.Left) return; bool o = holder.Visibility != Visibility.Visible; holder.Visibility = o ? Visibility.Visible : Visibility.Collapsed; chev.Text = o ? "\uE70D" : "\uE76C";
                // (opened: as much of it as the window holds comes into view, its top first)
                if (o) holder.Dispatcher.BeginInvoke(new Action(() => { var c0 = (FrameworkElement)holder.Parent; while (c0 != null && !(c0 is Border)) c0 = c0.Parent as FrameworkElement; (c0 ?? holder).BringIntoView(); }), DispatcherPriority.Loaded); };
            var c = Card(Stack(head, holder), 16); c.Margin = new Thickness(0, 0, 0, 8); return c;
        }
        static TextBox Mono(string text) => new TextBox { Text = text, IsReadOnly = true, Background = Brush(BgC), Foreground = Brush("#C4BBD1"), BorderThickness = new Thickness(0), FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, Padding = new Thickness(12, 10, 12, 10), TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };   // (no box of its own to scroll: the window scrolls, and the wheel works anywhere)
        // The summary: label and value rows, only the fields the report has.
        static UIElement Facts(IEnumerable<(string k, string v)> rows)
        {
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) }); g.ColumnDefinitions.Add(new ColumnDefinition());
            foreach (var (k, v) in rows.Where(r => !string.IsNullOrWhiteSpace(r.v)))
            {
                g.RowDefinitions.Add(new RowDefinition()); int i = g.RowDefinitions.Count - 1;
                var kt = Caps(k); kt.Margin = new Thickness(0, i == 0 ? 2 : 10, 8, 0); var vt = new TextBlock { Text = v, FontSize = 13, Foreground = Brush(TxtC), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, i == 0 ? 0 : 8, 0, 0) };
                Grid.SetRow(kt, i); Grid.SetRow(vt, i); Grid.SetColumn(vt, 1); g.Children.Add(kt); g.Children.Add(vt);
            }
            return g;
        }
        static string KindName(string k) => k == "user-bug" ? "Bug, in your words" : k == "user-request" ? "Request" : k == "settings" ? "A setting didn't apply" : k == "crash" ? "Crash or freeze" : k == "lab-error" ? "The Test Lab erred" : k;
        static List<Border> Sections(Dictionary<string, object> r, bool openFirst = true)
        {
            var o = new List<Border>(); string S(string k) => Json.S(r, k);
            var user = (S("kind") ?? "").StartsWith("user-");
            var build = $"{S("build_name")} {S("build_version")}".Trim();
            o.Add(Section("Summary", KindName(S("kind")), null, Facts(new[] {
                (user ? "Title" : "Check", user ? S("title") : S("check")), ("Asked", S("asked")), ("Log says", S("log_says")),
                ("Build", build), ("Test Lab", $"{S("lab_version")}" + (string.IsNullOrEmpty(S("self_test")) ? "" : $"  ·  self-test {S("self_test")}")),
                ("PC", string.Join(", ", new[] { S("gpu"), S("driver") == null ? null : "driver " + S("driver"), S("windows") ?? S("system"), S("cpu"), S("ram") }.Where(x => !string.IsNullOrEmpty(x)))), ("Note", S("note")) }), openFirst));
            if (user) o.Add(Section("Your message", null, null, Para(S("message") ?? "", TxtC), true));
            var proof = Json.L(r, "proof").Select(x => x?.ToString()).Where(x => !string.IsNullOrEmpty(x)).ToList();
            if (proof.Count > 0) o.Add(Section("Log lines", $"{proof.Count} line{(proof.Count == 1 ? "" : "s")}", null, Mono(string.Join("\n", proof)), true));
            foreach (var l in Json.L(r, "logs")) { var t = Json.S(l, "text") ?? ""; int n = t.Split('\n').Length; o.Add(Section(Json.S(l, "name") ?? "Log", $"{n} line{(n == 1 ? "" : "s")}", null, Mono(t), false)); }
            o.Add(Section("Everything, as sent", "JSON", null, Mono(Json.Write(r)), false));
            return o;
        }
        void ReportView(string title, string intro, IEnumerable<Dictionary<string, object>> reports)
        {
            var w = LabFrame(title, 720, Math.Max(640, Math.Min(900, SystemParameters.WorkArea.Height - 80)));
            var dock = new DockPanel();
            var close = Act("Close", true); close.Click += (s, e) => w.Close();
            var foot = (FrameworkElement)Footer(null, close); foot.Margin = new Thickness(24, 16, 24, 24); DockPanel.SetDock(foot, Dock.Bottom); dock.Children.Add(foot);
            var head = Para(intro); head.Margin = new Thickness(24, 20, 24, 16); DockPanel.SetDock(head, Dock.Top); dock.Children.Add(head);
            var list = new StackPanel { Margin = new Thickness(24, 0, 24, 0) };
            foreach (var r in reports) foreach (var s in Sections(r)) list.Children.Add(s);
            dock.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            SetFrame(w, dock); w.Show();
        }

        // ---------------- every report on this PC ----------------
        void ReportsWindow()
        {
            var w = LabFrame("Bug reports", 720, 640);
            var dock = new DockPanel();
            var close = Act("Close", true); close.Click += (s, e) => w.Close();
            var write = Act("Report a bug or request…"); write.Click += (s, e) => { w.Close(); BugForm(); };
            var foot = (FrameworkElement)Footer(null, write, close); foot.Margin = new Thickness(24, 16, 24, 24); DockPanel.SetDock(foot, Dock.Bottom); dock.Children.Add(foot);

            List<string> files(string d) => Directory.Exists(d) ? Directory.GetFiles(d, "*.json").OrderByDescending(File.GetLastWriteTime).ToList() : new List<string>();
            var waiting = files(BugReport.Outbox); var sent = files(BugReport.Sent);
            var chips = new WrapPanel { Margin = new Thickness(24, 20, 24, 16) };
            void chip(string text, string color) { var b = new Border { Background = Brush(RaisedC), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 8, 0), Child = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brush(color) } }; chips.Children.Add(b); }
            chip("Automatic reports " + (BugReport.On ? "on" : "off"), BugReport.On ? GoodC : Txt2C);
            chip($"{waiting.Count} waiting", waiting.Count > 0 ? WarnC : Txt2C);
            chip($"Automatic sent today {BugReport.SentToday()} of {BugReport.MaxPerDay}", Txt2C);
            if (!BugReport.RelayOk(BugReport.Relay)) chip("Sending is off (no relay)", BadC);
            DockPanel.SetDock(chips, Dock.Top); dock.Children.Add(chips);

            var list = new StackPanel { Margin = new Thickness(24, 0, 24, 0) };
            foreach (var (f, isSent) in waiting.Take(30).Select(f => (f, false)).Concat(sent.Take(30).Select(f => (f, true))))
            {
                object read = null; try { read = Json.Parse(U.Read(f)); } catch (Exception skipped) { Diagnostics.Skipped(skipped); }   // (cut off by a power cut)
                if (!(read is Dictionary<string, object> r)) continue;
                var name = Json.S(r, "title") ?? Json.S(r, "check") ?? Path.GetFileName(f); var b = Json.S(r, "build");
                var inner = new StackPanel(); foreach (var s in Sections(r, true).Skip(0)) { s.Background = Brush("#1A1623"); inner.Children.Add(s); }
                list.Children.Add(Section(name + (string.IsNullOrEmpty(b) ? "" : "  ·  " + b), isSent ? "sent " + File.GetLastWriteTime(f).ToString("d MMM HH:mm") : "waiting", isSent ? Txt3C : WarnC, inner, false));
            }
            if (list.Children.Count == 0) list.Children.Add(Para("No reports yet. Automatic ones show up here, and so do the bugs and requests you send."));
            dock.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            SetFrame(w, dock); w.Show();
        }
    }
}
