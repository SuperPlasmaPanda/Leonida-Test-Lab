// Whether a file is a Test Lab program, and its version, before the Test Lab replaces itself with it. Read from the version
// block Windows shows under Properties, Details: 3.0 and later are .NET 10 programs, a plain Windows .exe with the .NET code
// packed inside, so asking .NET for the .exe's assembly name (as 2.0.12 did) finds nothing in them.
using System;
using System.Diagnostics;
using System.IO;

namespace Ltl
{
    static class LabExe
    {
        const string Name = "Leonida Test Lab";
        // null: no such file, or another program.
        internal static Version VersionOf(string exe)
        {
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return null;
            var v = FileVersionInfo.GetVersionInfo(exe);
            // (the program was made from "Leonida Test Lab.exe" or, from 3.0 on, "Leonida Test Lab.dll", and says so)
            if (v.ProductName != Name || Path.GetFileNameWithoutExtension(v.OriginalFilename ?? "") != Name) return null;
            return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart, v.FilePrivatePart);
        }
    }
}
