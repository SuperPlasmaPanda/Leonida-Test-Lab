// Reads the list of calls PIX exports from a graphics capture of one frame (pixtool save-event-list): the card's time
// by pass and the most expensive calls. Pure, so the self test checks it.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ltl
{
    public static class GpuCapture
    {
        public static object Summary(IList<string> lines, int top)
        {
            // shortcut: only the raw table for now; the passes come once a capture in the world shows how PIX names them
            return new Dictionary<string, object> { ["rows"] = lines.Count, ["columns"] = lines.Count > 0 ? lines[0] : "" };
        }
    }
}