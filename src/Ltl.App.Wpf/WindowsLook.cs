// The window self-checks of what only Windows' own windows have: the menus' lines and the fonts of tips and menus,
// which are windows of their own. (Ui\SelfTest.cs calls it; the Linux Lab has no such part.)
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace Ltl
{
    public partial class MainUi
    {
        static partial void OwnLook(Action<string, Action> step, MainUi ui)
        {

            step("the lines between a menu's entries are the Lab's own (a menu takes them by the menu's key, not by their kind)", () =>
            {
                var menus = (ResourceDictionary)XamlReader.Parse(Res("Menus.xaml"));
                if (!(menus[MenuItem.SeparatorStyleKey] is Style)) throw new Exception("Menus.xaml has no style under MenuItem.SeparatorStyleKey: menus draw Windows' own bright line");
            });
            step("tips and menus name the Lab's own font (each is a window of its own and takes none from the Lab's)", () =>
            {
                var menus = (ResourceDictionary)XamlReader.Parse(Res("Menus.xaml"));
                foreach (var (what, st) in new[] { ("a tip on the main window", ui.win.Resources[typeof(ToolTip)] as Style), ("a tip elsewhere", menus[typeof(ToolTip)] as Style), ("a menu", menus[typeof(ContextMenu)] as Style) })
                {
                    var f = st?.Setters.OfType<Setter>().FirstOrDefault(x => x.Property == Control.FontFamilyProperty)?.Value as FontFamily;
                    if (f == null || !f.Source.Contains("LTL Sans")) throw new Exception(what + " names " + (f?.Source ?? "no font"));
                }
            });
        }
    }
}
