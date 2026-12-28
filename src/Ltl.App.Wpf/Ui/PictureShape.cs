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
        static List<KeyValuePair<string, string>> ShapeSizes(string shape) => PictureShape.Sizes(shape);

        // The Display card's Picture shape rows (and the size for 4:3 / wider). Returns true when the build's own
        // Resolution row is to be shown (16:9, or a build that cannot change shape).
        bool AddShapeRows(List<PlaySet> rows, KnownBuild k, Dictionary<string, string> mine, Action<string, string, PlaySet, FrameworkElement> add)
        {
            var eng = Engine.OfExe(k.Exe) ?? Engine.Victory; var sw = eng.Ultrawide; var own = string.IsNullOrEmpty(sw) ? eng.ShapeSize : null;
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
            if (string.IsNullOrEmpty(sw) && string.IsNullOrEmpty(own))
            {
                var t = new TextBlock { Text = "16:9 only", Foreground = Brush("#B5ACC4"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                cardsAdd(add, "Picture shape", "This build has no ultrawide add-on built in, so it draws the game's own 16:9 picture. 4:3 and wider pictures need VI-Ultrawide inside the build (VODKA and Beer have it).", t);
                return true;
            }
            var shape = row(ShapeKey, "16:9", "Picture shape", own != null ? "The shape of the game's picture.\n16:9: the game's own shape; the Resolution below picks its size.\n4:3 or Wider: this build draws any shape itself, at the size picked below." : "The shape of the game's picture.\n16:9: the game's own shape; the Resolution below picks its size.\n4:3 or Wider: VI-Ultrawide (built into this build) reshapes the game, its menus and HUD; " + sw + " is turned on and the size goes into ultrawide\\uw-options.ini.\nThe intro movie and title cards still look zoomed at 4:3 (the add-on does not reshape them yet).");
            add("Picture shape", shape.Tip, shape, SegsFor(shape, new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("16:9", "16:9"), new KeyValuePair<string, string>("4:3", "4:3"), new KeyValuePair<string, string>("wide", "Wider") }, false));
            var cur = shape.Value != "" ? shape.Value : "16:9";
            if (cur == "16:9") return true;
            var sizes = ShapeSizes(cur);
            var size = row(ShapeResKey, sizes.FirstOrDefault().Key, "Resolution", "The picture's size at this shape, written into the add-on's options file when Play starts.");
            // (a size picked for the other shape is not kept: the first size of this shape again)
            if (size.Value != "" && ShapeOf(size.Value) != cur) size.Value = "";
            add("Resolution", size.Tip, size, DropFor(size, sizes, 230));
            if (own != null) { cardsAdd(add, "How", "This build draws any shape itself: the size goes into its own setting " + own + ".", new TextBlock { Text = "The build's own", Foreground = Brush("#B5ACC4"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center }); return false; }
            cardsAdd(add, "How", "Done by the VI-Ultrawide add-on built into this build (" + sw + "). The build's own Resolution setting is left on its default, as the add-on needs.", new TextBlock { Text = "Built-in Ultrawide add-on", Foreground = Brush("#4FD1A5"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Intro movie and title cards still look zoomed (an add-on limit)." });
            return false;
        }
        static void cardsAdd(Action<string, string, PlaySet, FrameworkElement> add, string label, string tip, FrameworkElement control) => add(label, tip, null, control);
    }
}
