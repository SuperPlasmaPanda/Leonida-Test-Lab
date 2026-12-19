// What a Play session leaves behind, beside its game log (Results\Internal\play\<build>-<time>.log): a folder of the same
// name with settings.txt (exactly what was handed to the game) and settings-check.json (what the game's log shows of it).
// Called when the game closes, off the window's thread. Never throws: a record must not break Play.
using System;
using System.Collections.Generic;
using System.IO;

namespace Ltl
{
    static class PlayRecord
    {
        // The folder of a session's record: its log's path without .log.
        public static string DirOf(string logFile) => Path.Combine(Path.GetDirectoryName(logFile), Path.GetFileNameWithoutExtension(logFile));

        public static SettingsCheck.Result Save(string build, string logFile, IList<string> settings)
        {
            try
            {
                var dir = DirOf(logFile); Directory.CreateDirectory(dir);
                File.WriteAllLines(Path.Combine(dir, "settings.txt"), settings);
                return SettingsCheck.Save(dir, settings, logFile, build, 3);   // (the log's first three lines are the Lab's own)
            }
            catch (Exception e) { Diagnostics.Log("play record", e, build); return null; }
        }
    }
}
