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

        class Junk { public string Name, Note; public Func<IEnumerable<string>> Files; public Func<IEnumerable<string>> Dirs; public string[] Targets; public Dictionary<string, CleanupPlan> Plans = new Dictionary<string, CleanupPlan>(); public CheckBox Box; }
        static bool PlainDir(string dir)
        {
            try { return Directory.Exists(dir) && (File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0; }
            catch { return false; }
        }
        static IEnumerable<string> SubDirs(string dir) => PlainDir(dir) ? Directory.GetDirectories(dir).Where(PlainDir) : Enumerable.Empty<string>();

        static bool ProtectedBuild(string name) => name.StartsWith("_") ||
            File.Exists(Path.Combine(Lab.Builds, name, ".ltl-keep")) ||
            new[] { "popstar-rr", "vodka-0.7.3" }.Contains(name, StringComparer.OrdinalIgnoreCase);

        static bool CleanupBuild(string name, string last) => !string.IsNullOrWhiteSpace(last) &&
            !ProtectedBuild(name) && !string.Equals(name, last, StringComparison.OrdinalIgnoreCase);

        static bool CompilerTool(string name) =>
            new[] { "Rust", "Microsoft C++", "Microsoft C++ libraries", "Microsoft C++ runtime" }.Contains(name, StringComparer.OrdinalIgnoreCase);

        // Only a cache belonging to a known build is a shader cache. Never call Engine.CacheName
        // while previewing a deletion, since it can move a legacy cache.
        static IEnumerable<string> BuildCaches(IEnumerable<string> builds)
        {
            var names = new HashSet<string>(builds.Select(b => Path.GetFileName(b)), StringComparer.OrdinalIgnoreCase);
            return SubDirs(Lab.Cache).Where(d => names.Contains(Path.GetFileName(d)) &&
                !new[] { "Save copy", "LabUpdate", "symcache" }.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase));
        }

        static string Size(long b) => b >= 1L << 30 ? (b / 1073741824.0).ToString("0.0", U.Inv) + " GB" : (b / 1048576.0).ToString("0", U.Inv) + " MB";

        void CleanupDialog()
        {
            if (Runner.Current != null || U.GameRunning()) { Box("A test or the game is running. Free up space when it is over.", "Free up space"); return; }
            // Compiler leftovers inside each build's target folders (the built game itself is kept).
            Func<IEnumerable<string>> buildDirs = () => SubDirs(Lab.Builds).Where(b => !ProtectedBuild(Path.GetFileName(b))).SelectMany(b => new[] { "target", "target-tracy" }.Select(t => Path.Combine(b, t))).Where(PlainDir).SelectMany(t => new[] { "debug", @"release\deps", @"release\build", @"release\incremental", @"release\.fingerprint", @"release\examples" }.Select(x => Path.Combine(t, x))).Where(d => PlainDir(Path.GetDirectoryName(d)) && PlainDir(d));
            // Pictures of finished runs other than the one shown for each run and its end picture.
            Func<IEnumerable<string>> oldPics = () =>
            {
                var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var all = new List<string>();
                foreach (var kv in Data.Index()) { keep.Add(Data.Picture(kv.Key)); foreach (var f in kv.Value) { if (f.Name.EndsWith("-shot-end.jpg") || f.Name.EndsWith("-deck.jpg")) keep.Add(f.FullName); all.Add(f.FullName); } }
                return all.Where(f => !keep.Contains(f)).ToList();
            };
            // The build run last (by the newest result), and every other build's folder and shader cache.
            string lastBuild = ""; try { lastBuild = U.Csv(Lab.R("summary.csv")).Select(r => Data.Info(r.Get("label")).Build).LastOrDefault(b => b != "" && Directory.Exists(Path.Combine(Lab.Builds, b))) ?? ""; } catch { }
            Func<IEnumerable<string>> otherBuilds = () =>
            {
                var builds = SubDirs(Lab.Builds).Where(b => CleanupBuild(Path.GetFileName(b), lastBuild)).ToList();
                return builds.Concat(BuildCaches(builds));
            };
            int days = Storage.ArchiveDays;
            var items = new List<Junk> {
                new Junk { Name = $"Replaced reports older than {days} days", Note = "Keeps the current report, pending recovery copies and any folder with a note. Set ArchiveDays in Settings.txt to change the retention period.", Dirs = () => Storage.Expired(Lab.Export, DateTime.UtcNow.AddDays(-days)) },
                new Junk { Name = "Compiler leftovers of the builds", Note = "The built games stay and still run. The next time a build's code changes, building it takes a few minutes again.", Dirs = buildDirs },
                new Junk { Name = "Shader caches", Note = "Each build makes its shaders again on its next run (run a warm-up first, or that run is slower).", Dirs = () => BuildCaches(SubDirs(Lab.Builds).Where(b => !ProtectedBuild(Path.GetFileName(b)))).Concat(SubDirs(Lab.Cache).Where(d => new[] { "NVIDIA-DXCache", "AMD-DxCache" }.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase))) },
                new Junk { Name = "Extra pictures of old runs", Note = "Each run keeps its picture on the deck and its last picture; the loading pictures go.", Files = oldPics },
                new Junk { Name = "Tracy captures", Note = "The timelines themselves (.tracy). Their summaries and tables are kept.", Files = () => { try { return Directory.GetFiles(Lab.Results, "*.tracy"); } catch { return new string[0]; } } },
                new Junk { Name = "Game logs of old runs", Note = "Each run's full game log (the fps, charts and warnings lists are kept).", Files = () => { try { return Directory.GetFiles(Lab.Results, "*-ztrx.log").Concat(Directory.GetFiles(Lab.Results, "*-ztrx.err")).Concat(Directory.GetFiles(Lab.Results, "*-build.txt")).Concat(SubDirs(Lab.Export).SelectMany(SubDirs).Where(d => !Path.GetFileName(d).StartsWith(".")).Select(d => Path.Combine(d, "game-log.txt")).Where(File.Exists)).ToArray(); } catch { return new string[0]; } } },
                new Junk { Name = "What compiling needs (Rust, Microsoft's C++ files)", Note = "Downloaded again (about 1.2 GB) the next time a build is compiled from source code.", Dirs = () => SubDirs(Lab.Tools).Where(d => CompilerTool(Path.GetFileName(d))) },
                new Junk { Name = lastBuild == "" ? "Other builds (no last build found)" : $"Other builds (keep {lastBuild} and protected builds)", Note = "The other builds' folders and shader caches go, source code and any change you made to it included. They leave the BUILD menu; their results and leaderboard entries stay. This one cannot be made again: add a build again to get it back.", Dirs = otherBuilds } };
            var body = "<TextBlock TextWrapping=\"Wrap\" Foreground=\"#A39AB3\" Text=\"Deleted logs, pictures, captures and builds cannot be recovered. Results tables and save backups stay. To protect a build, place a file named .ltl-keep in its folder.\"/><ScrollViewer MaxHeight=\"420\" VerticalScrollBarVisibility=\"Auto\"><StackPanel x:Name=\"List\" Margin=\"0,12,0,0\"/></ScrollViewer>"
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
                    long n = 0;
                    int skipped = 0;
                    try
                    {
                        foreach (var path in (jj.Files ?? jj.Dirs)().Distinct(StringComparer.OrdinalIgnoreCase))
                        {
                            try
                            {
                                var plan = new CleanupPlan(path, jj.Dirs != null);
                                jj.Plans.Add(path, plan);
                                n += plan.Bytes;
                            }
                            catch (IOException) { skipped++; }
                            catch (UnauthorizedAccessException) { skipped++; }
                        }
                    }
                    catch (Exception) { skipped++; n = 0; jj.Plans.Clear(); }
                    jj.Targets = jj.Plans.Keys.ToArray();

                    try { d.Dispatcher.BeginInvoke(new Action(() => { ((System.Windows.Documents.Run)tb.Inlines.ElementAt(1)).Text = "  " + Size(n) + (skipped > 0 ? $" ({skipped} skipped)" : ""); jj.Box.IsEnabled = n > 0; })); } catch { }
                });
            }
            ((Button)d.FindName("Yes")).Click += (s, e) =>
            {
                var picked = items.Where(j => j.Box.IsChecked == true).ToList(); if (picked.Count == 0) { info.Text = "Tick what to delete first."; return; }
                var selected = picked.SelectMany(j => j.Targets.Select(path => new { Item = j, Path = path }))
                    .GroupBy(x => x.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
                var roots = new HashSet<string>(selected.Where(x => x.Item.Dirs != null).Select(x => x.Path), StringComparer.OrdinalIgnoreCase);
                selected.RemoveAll(x =>
                {
                    for (var p = Path.GetDirectoryName(x.Path); p != null; p = Path.GetDirectoryName(p))
                        if (roots.Contains(p)) return true;
                    return false;
                });
                var buildNames = picked.Where(j => j.Dirs == otherBuilds).SelectMany(j => j.Targets).Where(d => Path.GetDirectoryName(d) == Lab.Builds).Select(d => Path.GetFileName(d));
                var buildWarning = buildNames.Any() ? "\n\nBuilds to remove: " + string.Join(", ", buildNames) : "";
                if (!Box($"Delete {Size(selected.Sum(x => x.Item.Plans[x.Path].Bytes))} for good?\n\n{string.Join("\n", picked.Select(j => "· " + j.Name))}{buildWarning}\n\nThis cannot be undone.", "Free up space", "Delete", true)) return;
                // (a test or a game may have started while this was open: never delete under it; and no test starts while deleting)
                if (Runner.Current != null || U.GameRunning()) { info.Text = "A test or the game is running now: delete when it ends."; return; }
                if (Runner.GameHold() != null || !Runner.BeginCleanup()) { info.Text = "The Test Lab is busy. Try again in a moment."; return; }
                info.Text = "Deleting..."; ((Button)s).IsEnabled = false;
                d.Closing += (sender, args) => { if (Runner.Cleaning) args.Cancel = true; };
                Task.Run(() =>
                {
                    var failed = new List<string>();
                    var removed = new List<string>();
                    try
                    {
                        foreach (var choice in selected)
                        {
                            var j = choice.Item;
                            var target = choice.Path;
                            try
                            {
                                var build = target.StartsWith(Lab.Builds + "\\", StringComparison.OrdinalIgnoreCase)
                                    ? U.BuildName(target) : Path.GetDirectoryName(target) == Lab.Cache ? Path.GetFileName(target) : null;
                                if (build != null && ProtectedBuild(build)) { failed.Add("Protected: " + target); continue; }
                                if (!Directory.Exists(target) && !File.Exists(target)) continue;
                                j.Plans[target].Delete();
                                U.Log(Lab.R("cleanup-log.txt"), $"{DateTime.Now:s} deleted {target} ({Size(j.Plans[target].Bytes)}): {j.Name}");   // (what, how big, why)
                                if (j.Dirs == otherBuilds && Path.GetDirectoryName(target) == Lab.Builds)
                                    removed.Add(target + Path.DirectorySeparatorChar);
                            }
                            catch (Exception ex) { failed.Add(target + " - " + ex.Message); U.Log(Lab.R("cleanup-log.txt"), $"{DateTime.Now:s} NOT deleted {target}: {ex.Message}"); }
                        }
                        // Only retire launchers belonging to a build removed by this operation.
                        if (removed.Count > 0 && Directory.Exists(Lab.R("launchers")))
                            foreach (var lf in Directory.GetFiles(Lab.R("launchers"), "*.txt"))
                            {
                                var exe = U.Lines(lf).Skip(1).FirstOrDefault()?.Trim();
                                if (exe != null && removed.Any(path => exe.StartsWith(path, StringComparison.OrdinalIgnoreCase)) && !File.Exists(exe))
                                    File.Delete(lf);
                            }
                        Data.ResetIndex();
                    }
                    catch (Exception ex) { failed.Add(ex.Message); }
                    finally { Runner.Cleaning = false; }
                    d.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        storageFor = "-"; resultsStamp = -1; d.Close(); SafeRefresh();
                        if (failed.Count > 0) Box($"Cleanup was incomplete ({failed.Count} errors).\n\n" + string.Join("\n", failed.Take(3)), "Free up space");
                    }));
                });
            };
            d.ShowDialog();
        }
    }
}
