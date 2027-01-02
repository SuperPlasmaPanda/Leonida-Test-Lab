// What a game's log says about the build's NVIDIA shader-heap setting (written by the helper: NvHeap.cs).
namespace Ltl
{
    public static class HeapNote
    {
        // A game-log line saying the run went without the build's shader-heap setting (the driver's 512 MiB):
        // Popstar/Darner/Frontier at start ("shader heap: 512 MiB, the driver's default"), VODKA when its own write was
        // refused ("... the shader heap setting is not set ... status -137"), Suspect ("REQUIRED NVIDIA SETUP MISSING"),
        // Hustler's family ("the driver should keep more room for this program's programs, and only an administrator may say so").
        public static bool LogSaysMissing(string line) =>
            line.Contains("shader heap: 512 MiB") || line.Contains("the shader heap setting is not set") || line.Contains("NVIDIA SETUP MISSING") || line.Contains("the driver should keep more room for this program") || (line.Contains("the driver keeps only ") && line.Contains("for this program's programs"))
            || line.Contains("error -137") || line.Contains("NVAPI_ACCESS_DENIED")
            || (line.Contains("status -137") && line.Contains("0x001abc0f"));
        // The same when it is known whether the driver has the bigger heap (driverHas). Tequila says one thing of two settings, "the shader heap /
        // DXCache settings are not set": the heap, and a folder of its own for the driver's saved shaders. The Lab sets only the first, so with it
        // there that line is about the folder, which costs no fps (issues #49 and #72).
        public static bool Missing(string line, bool driverHas) => LogSaysMissing(line) && !(driverHas && line.Contains("shader heap / DXCache settings"));
        public const string MissingNote = "the run went without the build's NVIDIA shader-heap setting (the driver's 512 MiB, not the bigger heap the build asks for): its fps is not comparable with runs that had it";

        // How big it was in a run, from the helper's answer (NvHeap.Ensure): "2048 MiB (0x80000000)"; null: the build has none, or it isn't known.
        public static string SizeIn(string said) =>
            said != null && said.StartsWith("ok") && System.Text.RegularExpressions.Regex.Match(said, @"shader heap (?:.* -> )?(.+?)(?: \(applies.*)?$") is { Success: true } m ? m.Groups[1].Value : null;
    }
}
