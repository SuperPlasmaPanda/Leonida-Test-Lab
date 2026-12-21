using System;
using System.IO;
using System.Linq;


namespace Ltl
{
    internal sealed class RunLifetime
    {
        internal enum Phase { Prepare, Launch, Capture, Validate, Publish }
        internal string Label { get; }
        internal string Folder { get; }
        internal string Tools => Path.Combine(Folder, "tools.txt");
        internal string Files => Path.Combine(Folder, "files.txt");
        internal string Games => Path.Combine(Folder, "games.txt");
        internal static string Root => Lab.R("run-lifetime");

        RunLifetime(string label)
        {
            if (!DiagnosticBundle.ValidLabel(label) || label.IndexOfAny(new[] { '\r', '\n' }) >= 0)
                throw new InvalidDataException("Invalid run label");
            Label = label;
            Folder = Path.Combine(Root, label);
        }

        internal static RunLifetime Open(string label) => new RunLifetime(label);

        internal void Advance(Phase phase)
        {
            Directory.CreateDirectory(Folder);
            CleanupPlan.CheckPath(Folder);
            RunExport.WriteIndex(Path.Combine(Folder, "phase.txt"), phase.ToString());
        }

        internal bool HasOwnership => File.Exists(Tools) || File.Exists(Files) || File.Exists(Games);

        internal void Retire()
        {
            if (!Directory.Exists(Folder) || HasOwnership) return;
            File.Delete(Path.Combine(Folder, "phase.txt"));
            if (!Directory.EnumerateFileSystemEntries(Folder).Any()) Directory.Delete(Folder);
        }
    }
}
