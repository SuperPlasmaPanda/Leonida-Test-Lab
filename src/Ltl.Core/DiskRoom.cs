// Room on the disks a game writes its shaders to. Shader preparation, warm-ups and timed runs must never fill a disk (the owner:
// never fill the disk): a build's prepared shaders can grow by tens of GB, and a full disk breaks the PC, not only the run.
// Each one is checked before it starts (StartGb) and while it goes (StopGb, every few seconds): too little room, and it is not
// started, or it is stopped and says which disk and how much room is left. Play warns at 5 GB as well (PlayMore.PreLaunch).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class DiskRoom
    {
        public const long StartGb = 5, StopGb = 2;

        // null: every disk these folders are on has at least gb GB free; else why not, naming the disk and the folder.
        // (a folder not made yet counts by the disk it will be on; a disk that can't be read is not held against it)
        public static string Short(IEnumerable<string> folders, long gb) => Short(folders, gb, d => new DriveInfo(d) is var di && di.IsReady ? di.AvailableFreeSpace : (long?)null);

        // Pure but for freeOf: the free bytes on a drive (null: can't tell).
        internal static string Short(IEnumerable<string> folders, long gb, Func<string, long?> freeOf)
        {
            foreach (var f in folders.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct())
            {
                string drive; try { drive = Paths.Drive(f); } catch { continue; }
                if (string.IsNullOrEmpty(drive)) continue;
                long? free; try { free = freeOf(drive); } catch { continue; }
                if (free != null && free.Value < gb << 30)
                    return $"only {free.Value / 1073741824.0:0.0} GB free on {(drive.Length > 1 ? Paths.Bare(drive) : drive)}, where {f} is (at least {gb} GB must stay free there: make room, then queue it again)";
            }
            return null;
        }
    }
}
