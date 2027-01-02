// Play's Picture shape in the window: its rows on the Display card. What a shape is, and what it asks of a build, is Core's PictureShape.cs.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Ltl
{
    public partial class MainUi
    {
        internal const string ShapeKey = PictureShape.Key, ShapeResKey = PictureShape.SizeKey;
        internal static string ShapeOf(string wxh) => PictureShape.Of(wxh);

        // The Display card's Picture shape rows (and the size for 4:3 / wider). Returns true when the build's own
        // Resolution row is to be shown (16:9, or a build that cannot change shape).
        bool AddShapeRows(List<PlaySet> rows, KnownBuild k, Dictionary<string, string> mine, Action<string, string, PlaySet, FrameworkElement> add)
        {
            var eng = Engine.OfExe(k.Exe) ?? Engine.Victory;
            var can = PictureShape.Shapes.Where(x => x != "16:9").ToDictionary(x => x, x => PictureShape.SizesOf(eng, k.Exe, x, false));
            PlaySet row(string key, string dflt, string label, string tip)
            {
                var r = rows.FirstOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
                if (r == null)
                {
                    r = new PlaySet { Key = key, Own = "", Dflt = dflt, Name = label, Tip = tip, Value = mine.TryGetValue(key, out var v) ? v : "", Last = "", LastColor = Brush("#7E7590") };
                    r.Changed = SavePlaySets; rows.Add(r);
                }
                r.Dflt = dflt; r.Name = label; r.Tip = tip; r.Hidden = true;
                r.Info = new SetInfo { Key = key, Label = label, Hint = "", Group = "Graphics", Kind = "choice" };
                return r;
            }
            if (can.Values.All(l => l.Count == 0))
            {
                var t = new TextBlock { Text = "16:9 only", Foreground = Brush("#B5ACC4"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                cardsAdd(add, "Picture shape", "This build draws the game's own 16:9 picture only. On a 4:3 or wider screen it puts black bars around that picture, or stretches it.\nThe Test Lab looks for other shapes in the build's own program. A version that can draw them gets the choice here by itself.", t);
                return true;
            }
            var shape = row(ShapeKey, "16:9", "Picture shape", "The shape of the game's picture. Only the shapes this build can really draw are here.\n16:9: the game's own shape. The Resolution below picks its size.\n4:3 or Wider: the game itself draws that shape, with nothing stretched and no black bars. 4:3 shows less at the sides than 16:9.\nBenchmarks always run at 16:9.");
            var offered = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("16:9", "16:9") };
            foreach (var x in can.Where(x => x.Value.Count > 0)) offered.Add(new KeyValuePair<string, string>(x.Key, x.Key == "wide" ? "Wider" : x.Key));
            add("Picture shape", shape.Tip, shape, SegsFor(shape, offered, false));
            // (a picked shape without sizes is left as it is: the program may still be being read. Play starts a build that has none at 16:9)
            var cur = can.TryGetValue(shape.Value, out var drawn) && drawn.Count > 0 ? shape.Value : "16:9";
            if (cur == "16:9") return true;
            var sizes = can[cur];
            var size = row(ShapeResKey, sizes.FirstOrDefault().Key, "Resolution", "The picture's size at this shape. Only sizes this build draws are here.");
            // (a size picked for the other shape is not kept: the first size of this shape again)
            if (size.Value != "" && ShapeOf(size.Value) != cur) size.Value = "";
            add("Resolution", size.Tip, size, DropFor(size, sizes, 230));
            var way = PictureShape.Way(eng, k.Exe, size.Value != "" ? size.Value : sizes[0].Key, false); if (way == null) return false;
            cardsAdd(add, "How", (way.AddOn ? "Done by VI-Ultrawide, an add-on built into this build. " : "The build draws this size itself. ") + "Play starts it with " + way.How + (way.AddOn ? ". The size goes into ultrawide\\uw-options.ini in the build's folder. The intro movie and title cards may look zoomed." : ".") + (way.SeriesX ? "\nOnly with the Series X settings: with Series S this build stays at 16:9." : ""),
                new TextBlock { Text = (way.AddOn ? "Built-in ultrawide add-on" : "The build's own") + (way.SeriesX ? ", Series X only" : ""), Foreground = Brush(way.AddOn ? "#4FD1A5" : "#B5ACC4"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
            return false;
        }
        static void cardsAdd(Action<string, string, PlaySet, FrameworkElement> add, string label, string tip, FrameworkElement control) => add(label, tip, null, control);
    }
}
