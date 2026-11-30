using System.ComponentModel;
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
        // LowText: the noise and the 1% low. Noise: how much this setup's runs differ (the lab's usual when it has one run).
        public GridLength BarStar { get; set; } public GridLength RestStar { get; set; } public double BarOpacity { get; set; } public Visibility RefVisible { get; set; }
        public Geometry Dots { get; set; } public double Tick { get; set; } public string NoiseText { get; set; } public string VsRef { get; set; } public Brush VsRefColor { get; set; }
        public string RunsText { get; set; }
        public string LowText { get; set; } public double Dim { get; set; } = 1; public Brush DetailColor { get; set; } public double Noise { get; set; } public bool NoiseKnown { get; set; } public string Note { get; set; } = ""; public bool Archived { get; set; }
    }
    public class RecentRow
    {
        public string Name { get; set; } public string Detail { get; set; } public string Mode { get; set; }
        public string Fps { get; set; } public string Pic { get; set; } public Brush PicBg { get; set; } public Brush PicFg { get; set; }
        public string Range { get; set; } public Visibility RangeVisible { get; set; }
        public string Delta { get; set; } public Brush DeltaColor { get; set; }
        public string ModeText { get; set; } public string ModeTip { get; set; } public Brush ModeBg { get; set; } public Brush ModeFg { get; set; }
        public string Picture { get; set; } public Visibility PicVisible { get; set; }
        public string Labels { get; set; } = "";   // this line's runs (labels joined by |), for its right-click menu
    }
    public class CmpRow { public string Name { get; set; } public string A { get; set; } public string B { get; set; } public string Diff { get; set; } public Brush DiffColor { get; set; } }
    public class DiffRow : CmpRow { public string Sub { get; set; } public Visibility HeadVis { get; set; } = Visibility.Collapsed; public Visibility RowVis { get; set; } = Visibility.Visible; }
    public class NextRow { public string Name { get; set; } public string Why { get; set; } }
    public class KnownBuild
    {
        public string Name { get; set; } public string Label { get; set; } public string Info { get; set; }
        public string Dir { get; set; } public string Exe { get; set; } public string Args { get; set; } public string[] Settings { get; set; }
        public override string ToString() => Name;
    }
}
