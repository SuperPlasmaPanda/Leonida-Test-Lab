// The Lab's letters, in one place, as on Windows (Ltl.App.Wpf/LabFont.cs). Signs it lacks come from the PC's own fonts.
namespace Ltl
{
    static class LabFont
    {
        public const string Name = "LTL Sans";   // (as the screens' files name it, {FONT}; where it is: Program.cs)
        public const string IconsName = "LTL Icons";   // ({ICONS} in the screens' files)
        public static readonly FontFamily Family = new(Name), Icons = new(IconsName);
    }
}
