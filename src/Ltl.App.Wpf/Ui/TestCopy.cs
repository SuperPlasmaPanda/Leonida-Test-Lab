// A test copy says so: built with  dotnet build -c Release -p:TestCopy=true  (never by build.cmd), its title bar
// and taskbar read "LTL TEST COPY", so it is never taken for the Test Lab in use.
// One built with -p:Preview=true reads "4.0 PREVIEW".
using System.Windows;
using System.Windows.Controls;

namespace Ltl
{
    public partial class MainUi
    {
        void MarkTestCopy()
        {
#if TESTCOPY
            var words = Report.Preview ? Report.Version.Substring(0, Report.Version.LastIndexOf('.')) + " PREVIEW" : "LTL TEST COPY"; win.Title += " · " + words;
            var left = (Panel)win.FindName("HeadLeft"); var word = (UIElement)win.FindName("HeadWord");
            left.Children.Insert(left.Children.IndexOf(word) + 1, new Border { Background = Brush(BadC), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = words, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Brush("#17131F") } });
#endif
        }
    }
}
