// Pause was pressed while a test ran: should that test have to be done again (its game closed early, shaders were compiled), its second go
// waits with the others until Resume. Without this it went into the empty queue and started at once.
using System.IO;

namespace Ltl
{
    internal static class QueuePause
    {
        static string Note => Lab.R("paused-during.txt");
        // The test going on, or null. (from the runner's own file: Pause can come from an agent's process)
        internal static string On()
        {
            var going = U.First(Lab.R("current-run.txt")); if (string.IsNullOrWhiteSpace(going)) return null;
            U.Write(Note, going + "\r\n"); return going;
        }
        internal static void Off() { try { File.Delete(Note); } catch (IOException e) { Diagnostics.Skipped(e); } }
        // Where a test that is done again goes.
        internal static string FolderFor(string label) => File.Exists(Note) && U.First(Note) == label ? Lab.Paused : Lab.Queue;
    }
}
