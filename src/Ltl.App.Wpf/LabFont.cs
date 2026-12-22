// The Lab's letters, in one place: LTL Sans (Microsoft's open Selawik), carried in the program, the same on Windows and
// Linux. Segoe UI stands behind it for the few signs it lacks (arrows, a star). The Linux app has its own LabFont, in
// Wpf/LabFont.cs; the saved pictures and charts take the same files (GdiCanvas, SkiaCanvas).
using System;
using System.Linq;

namespace Ltl
{
    static class LabFont
    {
        // (as the screens' files name it, {FONT}: an address from the program's own files, which is where a screen read by
        //  XamlReader.Parse starts from, and where Make starts from. The program's whole address in the name itself
        //  ("pack://application:,,,/Fonts/#...", its commas doubled or not) finds no font, since WPF parts the name at its
        //  commas: every letter was drawn with Segoe UI and every icon with Segoe MDL2 Assets, 22 Dec 2026.)
        public const string Name = "./Fonts/#LTL Sans, Segoe UI";
        // The icons: LTL Icons (drawn from Microsoft's open Fluent UI System Icons, under the numbers Segoe MDL2 Assets has them
        // under), the same on Windows and Linux ({ICONS} in the screens' files). Segoe MDL2 Assets stands behind it.
        public const string IconsName = "./Fonts/#LTL Icons, Segoe MDL2 Assets";
        public static readonly System.Windows.Media.FontFamily Family = Make(Name), Icons = Make(IconsName);
        static System.Windows.Media.FontFamily Make(string name)
        {
            _ = System.IO.Packaging.PackUriHelper.UriSchemePack;   // (makes such an address known, also before there is an Application)
            return new System.Windows.Media.FontFamily(new Uri("pack://application:,,,/"), name);
        }
        internal static void Check(Action<string, Action> step) => step("the Lab's own font and icons are in the program, in every weight", () =>
        {
            foreach (var w in new[] { System.Windows.FontWeights.Light, System.Windows.FontWeights.Normal, System.Windows.FontWeights.SemiBold, System.Windows.FontWeights.Bold })
            {
                var face = new System.Windows.Media.Typeface(Family, System.Windows.FontStyles.Normal, w, System.Windows.FontStretches.Normal);
                if (!face.TryGetGlyphTypeface(out var g)) throw new Exception("no letters in " + w);
                var name = g.FamilyNames.Values.Concat(g.Win32FamilyNames.Values).FirstOrDefault(n => n.StartsWith("LTL Sans"));
                if (name == null || g.Weight != w || !g.CharacterToGlyphMap.ContainsKey('a')) throw new Exception(w + " is drawn with " + string.Join(", ", g.FamilyNames.Values) + " " + g.Weight);
            }
            var icons = new System.Windows.Media.Typeface(Icons, System.Windows.FontStyles.Normal, System.Windows.FontWeights.Normal, System.Windows.FontStretches.Normal);
            if (!icons.TryGetGlyphTypeface(out var i) || !i.FamilyNames.Values.Contains("LTL Icons") || !i.CharacterToGlyphMap.ContainsKey(0xE768)) throw new Exception("the icons are drawn with " + (i == null ? "nothing" : string.Join(", ", i.FamilyNames.Values)));
        });
    }
}
