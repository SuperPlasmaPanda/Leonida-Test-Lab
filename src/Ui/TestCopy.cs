// A test copy says so: built with  dotnet build -c Release -p:TestCopy=true  (never by build.cmd), its title bar
// and taskbar read "LTL TEST COPY", so it is never taken for the Test Lab in use.
using System.Windows;
using System.Windows.Controls;

namespace Ltl
{
    public partial class MainUi
    {
        void MarkTestCopy()
        {
#if TESTCOPY
            win.Title += " · LTL TEST COPY";
            var left = (Panel)win.FindName("HeadLeft"); var word = (UIElement)win.FindName("HeadWord");
            left.Children.Insert(left.Children.IndexOf(word) + 1, new Border { Background = Brush(BadC), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = "LTL TEST COPY", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Brush("#17131F") } });
#endif
        }
    }
}
