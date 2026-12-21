// What a game's log says about the build's NVIDIA shader-heap setting (written by the helper: NvHeap.cs).
namespace Ltl
{
    public static class HeapNote
    {
        // A game-log line saying the run went without the build's shader-heap setting (the driver's 512 MiB):
        // Popstar/Darner/Frontier at start ("shader heap: 512 MiB, the driver's default"), VODKA when its own write was
        // refused ("... the shader heap setting is not set ... status -137").
        public static bool LogSaysMissing(string line) =>
            line.Contains("shader heap: 512 MiB") || line.Contains("the shader heap setting is not set")
            || line.Contains("error -137") || line.Contains("NVAPI_ACCESS_DENIED")
            || (line.Contains("status -137") && line.Contains("0x001abc0f"));
        public const string MissingNote = "the run went without the build's NVIDIA shader-heap setting (the driver's 512 MiB, not the bigger heap the build asks for): its fps is not comparable with runs that had it";
    }
}
