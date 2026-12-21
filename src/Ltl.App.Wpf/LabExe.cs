// Whether a file is a Test Lab program, and its version, before the Lab replaces itself with it. Read from the version
// block Windows shows under Properties, Details: a .NET 10 program is a plain Windows .exe with the .NET code packed inside,
// so asking .NET for the .exe's assembly name (as a .NET Framework Lab did) finds nothing in it.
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
            // (the .exe is made from "Leonida Test Lab.dll" and says so: the Lab's other parts have the same product name)
            if (v.ProductName != Name || Path.GetFileNameWithoutExtension(v.OriginalFilename ?? "") != Name) return null;
            return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart, v.FilePrivatePart);
        }
    }
}
