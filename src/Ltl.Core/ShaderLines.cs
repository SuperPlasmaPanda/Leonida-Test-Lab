// Which lines of a game's log tell of shaders or pipelines being made. The analysis, the settings page and the fair A/B test all ask
// here. A build also writes a report of its frames every second or so ("12 of 400 draws dropped per frame: 0 without a host pipeline
// (0 being made)"): that is shader work only when one of those numbers is not 0.
using System.Text.RegularExpressions;

namespace Ltl
{
    static class ShaderLines
    {
        static readonly Regex work = new Regex(@"shader translated|pipeline: make|stall on draw|waited for its pipeline|(?<!\b0 )\bpipelines? not made yet"
            + @"|(?<!\b0 )\bpipelines? (made|compiled|built)|compil(ed|ing) (shader|pipeline)|making=[1-9]|\b[1-9]\d* without a host pipeline|without a host pipeline \([1-9]|made [1-9][\d.]* that a draw", RegexOptions.IgnoreCase);
        static readonly Regex made = new Regex(@"\sINFO\s+\S+:\s+(host pipeline|host mesh pipeline|shader translated)\b");

        // Shaders or pipelines being made, or a draw that had to wait for one.
        public static bool Work(string line) => line != null && (made.IsMatch(line) || work.IsMatch(line));
        // One shader translated or one pipeline made (INFO lines of the build's own; its warnings are not counted).
        public static bool Made(string line) => line != null && made.IsMatch(line);
    }
}
