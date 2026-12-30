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
    // One setup on a leaderboard, as the window shows it (its numbers and names: Setup).
    public class BoardRow : Setup
    {
        public SpinKind Spin { get; set; }   // (how long its deck spins were timed, and whether they were locked: LockedTest.cs)
        public string Size { get; set; } public string Upscaler { get; set; }   // (the picture of its runs, where known: BoardFacts.Picture)
        public bool Older { get; set; }   // (of the older version of the test, on a board that has locked results: it has no place among those)
        public int Rank { get; set; } public string Tip { get; set; }
        public string Picture { get; set; }   // (its runs that have pictures, newest first, joined by |)
    }
    // A line of the newest tests: a run, or the runs of one setup made in a row.
    public class RecentRow
    {
        public string Name { get; set; } public string Mode { get; set; } public string Fps { get; set; }
        public string Why { get; set; }   // (the test's purpose: on hover only)
        public double Dim { get; set; } = 1;   // (a run that was not counted: faded)
        public string Labels { get; set; } = "";   // this line's runs (labels joined by |)
    }
    public class CmpRow { public string Name { get; set; } public string A { get; set; } public string B { get; set; } public string Diff { get; set; } public Brush DiffColor { get; set; } }
}
