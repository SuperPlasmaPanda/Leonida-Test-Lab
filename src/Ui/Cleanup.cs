// The window's own message boxes (in its look), and "Free up space": what the Test Lab keeps on the disk
// that can be made again, to delete after a second confirmation.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace Ltl
{
    public partial class MainUi
    {
        // A message (ok) or a question (yes text given): true when confirmed.
        // owner: the window it belongs to (a dialog opened from another dialog), else the main window.
        bool Box(string text, string title, string yes = null, bool danger = false, Window owner = null)
        {
            var body = $"<TextBlock x:Name=\"Text\" TextWrapping=\"Wrap\" FontSize=\"13\" Foreground=\"#D9CFE3\"/><StackPanel Orientation=\"Horizontal\" HorizontalAlignment=\"Right\" Margin=\"0,20,0,0\">"
                + (yes != null ? "<Button x:Name=\"No\" Content=\"Cancel\" Style=\"{StaticResource Btn}\" Margin=\"0,0,8,0\"/>" : "")
                + $"<Button x:Name=\"Yes\" Content=\"{SecurityElement.Escape(yes ?? "OK")}\" Style=\"{{StaticResource Btn}}\" Background=\"{(danger ? "#E5484D" : "#FFA45C")}\" Foreground=\"#120F18\" FontWeight=\"SemiBold\" MinWidth=\"72\"/></StackPanel>";
            var d = (Window)XamlReader.Parse(Res("Dialog.xaml").Replace("{TITLE}", SecurityElement.Escape(title)).Replace("Width=\"640\"", "Width=\"480\"").Replace("{BODY}", body));
            if (owner != null && owner.IsVisible) d.Owner = owner; else if (win != null && win.IsVisible) d.Owner = win; else d.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ((TextBlock)d.FindName("Text")).Text = text; bool ok = false;
            ((Button)d.FindName("DlgClose")).Click += (s, e) => d.Close();
            ((Button)d.FindName("Yes")).Click += (s, e) => { ok = true; d.Close(); };
            if (d.FindName("No") is Button no) no.Click += (s, e) => d.Close();
            d.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Escape) d.Close(); };
            d.ShowDialog(); return ok;
        }

        class Junk { public string Name, Note; public Func<IEnumerable<string>> Files; public Func<IEnumerable<string>> Dirs; public long Bytes; public CheckBox Box; }
        static IEnumerable<string> AllFiles(string dir) { try { return Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories) : new string[0]; } catch { return new string[0]; } }
        static string LastCache(string build) { try { return build == "" ? "" : Engine.CacheName(Path.Combine(Lab.Builds, build)); } catch { return ""; } }
        static IEnumerable<string> SubDirs(string dir) { try { return Directory.Exists(dir) ? Directory.GetDirectories(dir) : new string[0]; } catch { return new string[0]; } }
        static string Size(long b) => b >= 1L << 30 ? (b / 1073741824.0).ToString("0.0", U.Inv) + " GB" : (b / 1048576.0).ToString("0", U.Inv) + " MB";

        void CleanupDialog()
        {
            if (Runner.Current != null || U.GameRunning()) { Box("A test or the game is running. Free up space when it is over.", "Free up space"); return; }
            // Compiler leftovers inside each build's target folders (the built game itself is kept).
            Func<IEnumerable<string>> buildDirs = () => SubDirs(Lab.Builds).SelectMany(b => new[] { "target", "target-tracy" }.Select(t => Path.Combine(b, t))).SelectMany(t => new[] { "debug", @"release\deps", @"release\build", @"release\incremental", @"release\.fingerprint", @"release\examples" }.Select(x => Path.Combine(t, x))).Where(Directory.Exists);
            // Pictures of finished runs other than the one shown for each run and its end picture.
            Func<IEnumerable<string>> oldPics = () =>
            {
                var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var all = new List<string>();
                foreach (var kv in Data.Index()) { keep.Add(Data.Picture(kv.Key)); foreach (var f in kv.Value) { if (f.Name.EndsWith("-shot-end.jpg") || f.Name.EndsWith("-deck.jpg")) keep.Add(f.FullName); all.Add(f.FullName); } }
                return all.Where(f => !keep.Contains(f)).ToList();
            };
            // The build run last (by the newest result), and every other build's folder and shader cache.
            string lastBuild = ""; try { lastBuild = U.Csv(Lab.R("summary.csv")).Select(r => Data.Info(r.Get("label")).Build).LastOrDefault(b => b != "" && Directory.Exists(Path.Combine(Lab.Builds, b))) ?? ""; } catch { }
            Func<IEnumerable<string>> otherBuilds = () => lastBuild == "" ? new string[0] : SubDirs(Lab.Builds).Concat(SubDirs(Lab.Cache)).Where(dd => !string.Equals(Path.GetFileName(dd), lastBuild, StringComparison.OrdinalIgnoreCase) && !string.Equals(Path.GetFileName(dd), LastCache(lastBuild), StringComparison.OrdinalIgnoreCase)
                && !new[] { "Save copy", "NVIDIA-DXCache", "AMD-DxCache", "symcache" }.Contains(Path.GetFileName(dd), StringComparer.OrdinalIgnoreCase)).ToList();   // (the card's own shader cache and the symbol files are no build's)
            var items = new List<Junk> {
                new Junk { Name = "Compiler leftovers of the builds", Note = "The built games stay and still run. The next time a build's code changes, building it takes a few minutes again.", Dirs = buildDirs },
                new Junk { Name = "Shader caches", Note = "Each build makes its shaders again on its next run (run a warm-up first, or that run is slower).", Dirs = () => SubDirs(Lab.Cache) },
                new Junk { Name = "Extra pictures of old runs", Note = "Each run keeps its picture on the deck and its last picture; the loading pictures go.", Files = oldPics },
                new Junk { Name = "Tracy captures", Note = "The timelines themselves (.tracy). Their summaries and tables are kept.", Files = () => { try { return Directory.GetFiles(Lab.Results, "*.tracy"); } catch { return new string[0]; } } },
                new Junk { Name = "Game logs of old runs", Note = "Each run's full game log (the fps, charts and warnings lists are kept).", Files = () => { try { return Directory.GetFiles(Lab.Results, "*-ztrx.log").Concat(Directory.GetFiles(Lab.Results, "*-ztrx.err")).Concat(Directory.GetFiles(Lab.Results, "*-build.txt")).Concat(Directory.GetFiles(Lab.Export, "game-log.txt", SearchOption.AllDirectories)).ToArray(); } catch { return new string[0]; } } },
                new Junk { Name = "What compiling needs (Rust, Microsoft's C++ files)", Note = "Downloaded again (about 1.2 GB) the next time a build is compiled from source code.", Dirs = () => SubDirs(Lab.Tools) },
                new Junk { Name = lastBuild == "" ? "Every build but the one run last" : $"Every build but the one run last ({lastBuild})", Note = "The other builds' folders and shader caches go, source code and any change you made to it included. They leave the BUILD menu; their results and leaderboard entries stay. This one cannot be made again: add a build again to get it back.", Dirs = otherBuilds } };
            var body = "<TextBlock TextWrapping=\"Wrap\" Foreground=\"#A39AB3\" Text=\"Everything here can be made again, except the last item (other builds). Your results, leaderboards and saves are never touched.\"/><StackPanel x:Name=\"List\" Margin=\"0,12,0,0\"/>"
                + "<StackPanel Orientation=\"Horizontal\" HorizontalAlignment=\"Right\" Margin=\"0,16,0,0\"><Button x:Name=\"No\" Content=\"Close\" Style=\"{StaticResource Btn}\" Margin=\"0,0,8,0\"/><Button x:Name=\"Yes\" Content=\"Delete the ticked\" Style=\"{StaticResource Btn}\" Background=\"#E5484D\" Foreground=\"#120F18\" FontWeight=\"SemiBold\"/></StackPanel><TextBlock x:Name=\"Err\" Foreground=\"#A39AB3\" Margin=\"0,8,0,0\"/>";
            var d = (Window)XamlReader.Parse(Res("Dialog.xaml").Replace("{TITLE}", "Free up space").Replace("{BODY}", body)); d.Owner = win;
            var list = (StackPanel)d.FindName("List"); var info = (TextBlock)d.FindName("Err");
            ((Button)d.FindName("DlgClose")).Click += (s, e) => d.Close(); ((Button)d.FindName("No")).Click += (s, e) => d.Close();
            foreach (var j in items)
            {
                var tb = new TextBlock { TextWrapping = TextWrapping.Wrap };
                tb.Inlines.Add(new System.Windows.Documents.Run(j.Name) { FontWeight = FontWeights.SemiBold }); tb.Inlines.Add(new System.Windows.Documents.Run("  counting...") { Foreground = Brush("#FFB36B") });
                tb.Inlines.Add(new System.Windows.Documents.LineBreak()); tb.Inlines.Add(new System.Windows.Documents.Run(j.Note) { Foreground = Brush("#A39AB3"), FontSize = 11 });
                j.Box = new CheckBox { Content = tb, Foreground = Brush("#EEE8F2"), Margin = new Thickness(0, 0, 0, 10), IsEnabled = false }; list.Children.Add(j.Box);
                var jj = j;
                Task.Run(() =>
                {
                    long n = 0; try { foreach (var f in (jj.Files != null ? jj.Files() : jj.Dirs().SelectMany(AllFiles))) { try { n += new FileInfo(f).Length; } catch { } } } catch { }
                    jj.Bytes = n;
                    try { d.Dispatcher.BeginInvoke(new Action(() => { ((System.Windows.Documents.Run)tb.Inlines.ElementAt(1)).Text = "  " + Size(n); jj.Box.IsEnabled = n > 0; })); } catch { }
                });
            }
            ((Button)d.FindName("Yes")).Click += (s, e) =>
            {
                var picked = items.Where(j => j.Box.IsChecked == true).ToList(); if (picked.Count == 0) { info.Text = "Tick what to delete first."; return; }
                if (!Box($"Delete {Size(picked.Sum(j => j.Bytes))} for good?\n\n{string.Join("\n", picked.Select(j => "· " + j.Name))}\n\nThis cannot be undone.", "Free up space", "Delete", true)) return;
                // (a test or a game may have started while this was open: never delete under it; and no test starts while deleting)
                if (Runner.Current != null || U.GameRunning()) { info.Text = "A test or the game is running now: delete when it ends."; return; }
                var held = MoveAll(Lab.Queue, Lab.Paused);
                info.Text = "Deleting..."; ((Button)s).IsEnabled = false;
                Task.Run(() =>
                {
                    try {
                    foreach (var j in picked)
                    {
                        try
                        {
                            if (j.Files != null) foreach (var f in j.Files().ToList()) { try { File.Delete(f); } catch { } }
                            else foreach (var dir in j.Dirs().ToList()) { try { Directory.Delete(dir, true); } catch { } }
                        }
                        catch { }
                    }
                    // (builds that are gone leave the BUILD menu)
                    try { foreach (var lf in Directory.GetFiles(Lab.R("launchers"), "*.txt")) { var ll = U.Lines(lf); if (ll.Length >= 2 && ll[1].Trim() != "" && !File.Exists(ll[1].Trim())) File.Delete(lf); } } catch { }
                    Data.ResetIndex();
                    }
                    finally { foreach (var f in held) { try { if (File.Exists(f)) File.Move(f, Data.FreePath(Lab.Queue, Path.GetFileName(f))); } catch { } } }
                    try { d.Dispatcher.BeginInvoke(new Action(() => { storageFor = "-"; resultsStamp = -1; d.Close(); SafeRefresh(); })); } catch { }
                });
            };
            d.ShowDialog();
        }
    }
}
