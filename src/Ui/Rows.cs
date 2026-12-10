using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;
using System.Windows;
using System.Windows.Media;

namespace Ltl
{
    public class BoardRow : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        bool isA, isB;
        public bool IsA { get => isA; set { if (isA != value) { isA = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("IsA")); } } }
        public bool IsB { get => isB; set { if (isB != value) { isB = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("IsB")); } } }
        public string Key { get; set; } public string Mode { get; set; } public string Build { get; set; }
        public string Tools { get; set; } = "";   // (the capture tools of its runs: its leaderboard, RunTools; "" = none)
        public string Low { get; set; } public int Runs { get; set; } public string Method { get; set; } public double Med { get; set; } public string Labels { get; set; }
        public int Rank { get; set; } public Brush RankColor { get; set; } public string Name { get; set; }
        public string Detail { get; set; } public string Tip { get; set; } public string Fps { get; set; } public double Bar { get; set; } public Brush BarColor { get; set; }
        public string Picture { get; set; } public Visibility PicVisible { get; set; }
        ImageSource thumb; bool asked;
        public ImageSource Thumb { get { if (!asked) { asked = true; thumb = Thumbs.Get(Picture, i => { thumb = i; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Thumb")); }); } return thumb; } }
        // LowText: the noise and the 1% low. Noise: how much this setup's runs differ (the lab's usual when it has one run).
        public GridLength BarStar { get; set; } public GridLength RestStar { get; set; } public double BarOpacity { get; set; } public Visibility RefVisible { get; set; }
        public Geometry Dots { get; set; } public double Tick { get; set; } public string NoiseText { get; set; } public string VsRef { get; set; } public Brush VsRefColor { get; set; }
        public string RunsText { get; set; }
        public string LowText { get; set; } public double Dim { get; set; } = 1; public Brush DetailColor { get; set; } public double Noise { get; set; } public bool NoiseKnown { get; set; } public string Note { get; set; } = ""; public bool Archived { get; set; }
    }
    public class RecentRow : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        ImageSource thumb; bool asked;
        public ImageSource Thumb { get { if (!asked) { asked = true; thumb = Thumbs.Get(Picture, i => { thumb = i; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Thumb")); }); } return thumb; } }
        public string Name { get; set; } public string Detail { get; set; } public string Mode { get; set; }
        public string Fps { get; set; } public string Pic { get; set; } public Brush PicBg { get; set; } public Brush PicFg { get; set; }
        public string Range { get; set; } public Visibility RangeVisible { get; set; }
        public string Delta { get; set; } public Brush DeltaColor { get; set; }
        public string ModeText { get; set; } public string ModeTip { get; set; } public Brush ModeBg { get; set; } public Brush ModeFg { get; set; }
        public string Picture { get; set; } public Visibility PicVisible { get; set; }
        public string Why { get; set; }   // (the test's purpose: on hover only)
        public double Dim { get; set; } = 1;   // (a run that was not counted: faded)
        public string Labels { get; set; } = "";   // this line's runs (labels joined by |), for its right-click menu
    }
    // A row's small deck picture: the run's <label>-deck.jpg, made small in the background (older runs without one keep the icon).
    public static class Thumbs
    {
        static readonly Dictionary<string, ImageSource> done = new Dictionary<string, ImageSource>();
        static readonly Dictionary<string, List<Action<ImageSource>>> waiting = new Dictionary<string, List<Action<ImageSource>>>();
        public static ImageSource Get(string labels, Action<ImageSource> ready)
        {
            if (string.IsNullOrEmpty(labels)) return null;
            if (done.TryGetValue(labels, out var have)) return have;
            if (waiting.TryGetValue(labels, out var w)) { w.Add(ready); return null; }
            string path = null;
            try
            {
                var idx = Data.Index();
                foreach (var l in labels.Split('|'))
                {
                    var f = idx.TryGetValue(l, out var files) ? files.FirstOrDefault(x => x.Name == l + "-deck.jpg") : null;
                    if (f != null && f.Exists) { path = f.FullName; break; }
                }
            }
            catch { }
            if (path == null) { done[labels] = null; return null; }
            waiting[labels] = new List<Action<ImageSource>> { ready };
            var disp = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            System.Threading.Tasks.Task.Run(() =>
            {
                ImageSource img = null;
                try { var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.DecodePixelWidth = 80; bi.UriSource = new Uri(path); bi.EndInit(); bi.Freeze(); img = bi; } catch { }
                disp.BeginInvoke(new Action(() =>
                {
                    done[labels] = img; var list = waiting.TryGetValue(labels, out var l0) ? l0 : new List<Action<ImageSource>>(); waiting.Remove(labels);
                    if (img != null) foreach (var a in list) { try { a(img); } catch { } }
                }));
            });
            return null;
        }
    }
    public class CmpRow { public string Name { get; set; } public string A { get; set; } public string B { get; set; } public string Diff { get; set; } public Brush DiffColor { get; set; } }
    public class DiffRow : CmpRow { public string Sub { get; set; } public Visibility HeadVis { get; set; } = Visibility.Collapsed; public Visibility RowVis { get; set; } = Visibility.Visible; }
    public class NextRow { public string Name { get; set; } public string Why { get; set; } }
    public class KnownBuild
    {
        public string Name { get; set; } public string Label { get; set; } public string Info { get; set; }
        public string Dir { get; set; } public string Exe { get; set; } public string Args { get; set; } public string[] Settings { get; set; }
        public string Folder { get; set; }   // (its own folder's name: the shader cache is kept under it)
        public bool Source { get; set; }   // (a second folder of a build, its source tree: listed last, dimmed)
        public string Title => U.Pretty(Name)[0]; public string Version => U.Pretty(Name)[1];
        public double Dim => Source ? 0.55 : 1;
        public bool New { get; set; } public Visibility NewVis => New ? Visibility.Visible : Visibility.Collapsed; public string Tip => Name + (string.IsNullOrEmpty(Info) ? "" : "\n" + Info);
        public override string ToString() => Name;
    }
}
