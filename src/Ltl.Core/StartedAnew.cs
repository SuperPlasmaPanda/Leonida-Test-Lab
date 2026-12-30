// Some builds start themselves anew: the game asks its system for it (XLaunchNewGame) at its start screens, and the build opens a second program of its own,
// then ends the first (LMB 0.8.1, VIctory Suspect 2.4.0: they overlap by a second). The game goes on in the second one, so that is no end
// and no crash. Told by the word the game gives its new start, which the programs that only make shaders never get.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class StartedAnew
    {
        // exe: the build's program. gone: the one that ended, begun at since. Null: no second one is there, the game is over.
        internal static Process Of(string exe, int gone, DateTime since)
        {
            if (string.IsNullOrEmpty(exe)) return null;
            Process next = null;
            foreach (var p in Os.Processes.Named(Path.GetFileNameWithoutExtension(exe)))
                try
                {
                    if (next == null && p.Id != gone && !p.HasExited && p.StartTime > since && Is(exe, Os.Processes.ProgramOf(p), Os.Processes.CommandLine(p.Id))) next = p;
                }
                catch (Exception skipped) { Diagnostics.Skipped(skipped); }   // (it ended meanwhile, or is not ours to read)
                finally { if (p != next) p.Dispose(); }
            return next;
        }
        internal static bool Is(string exe, string program, string commandLine) =>
            string.Equals(Path.GetFullPath(program), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase) && (commandLine ?? "").Split('\n')[0].Split(' ', '"').Contains(StraightIn.Argument);
    }
}
