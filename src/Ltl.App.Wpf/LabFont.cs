// The Lab's letters, in one place: LTL Sans (Microsoft's open Selawik), carried in the program, the same on Windows and
// Linux. Segoe UI stands behind it for the few signs it lacks (arrows, a star). The Linux app has its own LabFont, in
// Wpf/LabFont.cs; the saved pictures and charts take the same files (GdiCanvas, SkiaCanvas).
using System;
using System.Linq;

namespace Ltl
{
    static class LabFont
    {
        // (as the screens' files name it, {FONT}. WPF parts a list of fonts at its commas and reads two as one that belongs to a
        //  name, so the three of a program's own address are written twice: FontFamilyIdentifier.FindToken)
        public const string Name = "pack://application:,,,,,,/Fonts/#LTL Sans, Segoe UI";
        public static readonly System.Windows.Media.FontFamily Family = Make();
        static System.Windows.Media.FontFamily Make()
        {
            _ = System.IO.Packaging.PackUriHelper.UriSchemePack;   // (makes such an address known, also before there is an Application)
            return new System.Windows.Media.FontFamily(Name);
        }
        internal static void Check(Action<string, Action> step) => step("the Lab's own font is in the program, in every weight", () =>
        {
            foreach (var w in new[] { System.Windows.FontWeights.Light, System.Windows.FontWeights.Normal, System.Windows.FontWeights.SemiBold, System.Windows.FontWeights.Bold })
            {
                var face = new System.Windows.Media.Typeface(Family, System.Windows.FontStyles.Normal, w, System.Windows.FontStretches.Normal);
                if (!face.TryGetGlyphTypeface(out var g)) throw new Exception("no letters in " + w);
                var name = g.FamilyNames.Values.Concat(g.Win32FamilyNames.Values).FirstOrDefault(n => n.StartsWith("LTL Sans"));
                if (name == null || g.Weight != w || !g.CharacterToGlyphMap.ContainsKey('a')) throw new Exception(w + " is drawn with " + string.Join(", ", g.FamilyNames.Values) + " " + g.Weight);
            }
        });
    }
}
