// Text as WPF lays it out in the Lab's windows on Windows (TextFormattingMode Display): every letter takes a whole number of
// the screen's points, reckoned at a whole letter size, and so does every line (WPF's GlyphTypeface and PhysicalFontFamily). The overlay, which is
// drawn at any size over a game, is laid out freely on both systems (Paint.FreeText).
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Platform;

namespace Ltl
{
    sealed class WholePixels : ITextShaperImpl
    {
        const string Mark = "LTLf";   // (no font has a feature of this name: it only marks a text)
        static double scale = 1;
        // The size of the screen's points the Lab's window is on: 1.5 at 150%.
        public static double Scale { get => scale; set { if (value > 0) scale = value; } }

        readonly ITextShaperImpl shaper;
        WholePixels(ITextShaperImpl shaper) => this.shaper = shaper;
        public static void Use() => AvaloniaLocator.CurrentMutable.Bind<ITextShaperImpl>().ToConstant(new WholePixels(AvaloniaLocator.Current.GetService<ITextShaperImpl>()));

        public ITextShaperTypeface CreateTypeface(GlyphTypeface face) => shaper.CreateTypeface(face);
        public ShapedBuffer ShapeText(ReadOnlyMemory<char> text, TextShaperOptions how)
        {
            var b = shaper.ShapeText(text, how); if (IsFree(how.FontFeatures)) return b;
            for (int i = 0; i < b.Length; i++) { var g = b[i]; if (g.GlyphAdvance > 0) b[i] = new GlyphInfo(g.GlyphIndex, g.GlyphCluster, Wide(g.GlyphAdvance, how.FontRenderingEmSize, scale), g.GlyphOffset); }
            return b;
        }
        static bool IsFree(System.Collections.Generic.IEnumerable<FontFeature> features) { if (features != null) foreach (var f in features) if (f.Tag == Mark) return true; return false; }
        public static void Free(TextBlock t) { var all = new FontFeatureCollection(); if (t.FontFeatures != null) all.AddRange(t.FontFeatures); all.Add(FontFeature.Parse(Mark)); t.FontFeatures = all; Line(t); }

        // A letter this wide at this size: Windows takes its width at the nearest whole size, in whole points.
        internal static double Wide(double advance, double size, double scale)
        {
            double points = Math.Max(1, Math.Round(size * scale, MidpointRounding.AwayFromZero));
            return Math.Round(advance / size * points, MidpointRounding.AwayFromZero) / scale;
        }
        // Lines of the Lab's letters: 2724 of 2048 high (Fonts/make-fonts.py), in whole points.
        internal static double High(double size, double scale) => Math.Max(1, Math.Round(size * 2724 / 2048 * scale, MidpointRounding.AwayFromZero)) / scale;

        // (a style's value: what a screen file sets for itself wins)
        public static void Lines()
        {
            TextBlock.FontSizeProperty.Changed.AddClassHandler<TextBlock>((t, e) => Line(t));
            TextBlock.FontFamilyProperty.Changed.AddClassHandler<TextBlock>((t, e) => Line(t));
            // (a text with parts in sizes of their own: each line is as high as its own highest part, so it is left to do that)
            TextElement.FontSizeProperty.Changed.AddClassHandler<Inline>((i, e) => Line(Whole(i)));
            StyledElement.ParentProperty.Changed.AddClassHandler<Inline>((i, e) => Line(Whole(i)));
        }
        internal static void Check(Action<string, Action> step) => step("linux: text laid out as on Windows (whole points)", () =>
        {
            const string line = "2. The game loads the benchmark save. The Test Lab presses through the"; double was = scale; scale = 1;
            TextBlock Of(params Run[] parts) { var t = new TextBlock { FontFamily = new FontFamily("Segoe UI"), FontSize = 13 }; if (parts.Length == 0) t.Text = line; else t.Inlines.AddRange(parts); return t; }
            Size Room(TextBlock t) { t.Measure(Size.Infinity); return t.DesiredSize; }
            try
            {
                // (on Windows, with Segoe UI: 428 from the first letter's ink to the last's, and 17 a line)
                var whole = Room(Of()); if (Math.Abs(whole.Width - 430) > 1 || whole.Height != 17) throw new Exception($"a line of the window is {whole}, on Windows 430 x 17");
                var own = Of(); Free(own); var free = Room(own); if (free.Width > 421) throw new Exception($"the overlay's text is {free.Width} wide: on whole points too");
                var big = Room(Of(new Run("35.2") { FontSize = 22 }, new Run(" fps"))); if (big.Height < 29) throw new Exception($"a line with a big part is {big.Height} high: cut off");
                double at150 = Wide(6.6, 13, 1.5) * 1.5; if (Wide(6.6, 13, 1) != 7 || Math.Abs(at150 - Math.Round(at150)) > 1e-9) throw new Exception("a letter is not a whole number of points wide");
            }
            finally { scale = was; }
        });
        static TextBlock Whole(Inline i) { StyledElement at = i; while (at is Inline) at = at.Parent; return at as TextBlock; }
        static bool Mixed(InlineCollection parts, double size) { if (parts != null) foreach (var i in parts) if (i is Run r && r.FontSize != size || i is Span s && Mixed(s.Inlines, size)) return true; return false; }
        static void Line(TextBlock t)
        {
            if (t == null) return;
            bool icons = t.FontFamily?.Name is { } n && (n.Contains("MDL2") || n.Contains("Icons"));
            t.SetValue(TextBlock.LineHeightProperty, icons || t.FontSize <= 0 || IsFree(t.FontFeatures) || Mixed(t.Inlines, t.FontSize) ? double.NaN : High(t.FontSize, scale), Avalonia.Data.BindingPriority.Style);
        }
    }
}
