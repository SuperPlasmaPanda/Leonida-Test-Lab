// What the clean-up may offer to delete.
using System;
using System.IO;
using System.Linq;

namespace Ltl
{
    static class CleanupRules
    {
        internal static bool ProtectedBuild(string name) => name.StartsWith("_") ||
            File.Exists(Path.Combine(Lab.Builds, name, ".ltl-keep")) ||
            new[] { "popstar-rr", "vodka-0.7.3" }.Contains(name, StringComparer.OrdinalIgnoreCase);


        internal static bool CleanupBuild(string name, string last) => !string.IsNullOrWhiteSpace(last) &&
            !ProtectedBuild(name) && !string.Equals(name, last, StringComparison.OrdinalIgnoreCase);

        internal static bool CompilerTool(string name) =>
            new[] { "Rust", "Microsoft C++", "Microsoft C++ libraries", "Microsoft C++ runtime" }.Contains(name, StringComparer.OrdinalIgnoreCase);
    }
}
