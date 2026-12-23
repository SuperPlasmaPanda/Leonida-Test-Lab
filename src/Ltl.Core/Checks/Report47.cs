// Regression checks for GitHub issue #47: a build's own shader command is called as its --help says, by Play's Warm up as by a
// benchmark. LMB and Nerr take a cache folder and no files; given the game's files they stopped at "unexpected argument".
// Run by --regression (tests\regression.ps1).
using System;
using System.Collections.Generic;

namespace Ltl
{
    static class Report47Checks
    {
        const string Lmb = "Usage: larp.exe precompile [OPTIONS] --cache-dir <CACHE_DIR>\n\nOptions:\n      --cache-dir <CACHE_DIR>  Cache folder holding pipelines/ (the recipe catalog) and shaders/\n      --procs <PROCS>\n"
            + "      --tier <TIER>  Every recipe, or only compute, culling, shadow and drawn ones [default: full] [possible values: full, essential]\n      --check-sources <GAME_DIR>\n  -h, --help";
        const string Vodka = "Usage: vodka.exe prepare-shaders [OPTIONS] [PATHS]...\n\nArguments:\n  [PATHS]...\n\nOptions:\n      --pipelines\n      --prepare-mode <PREPARE_MODE>  [possible values: fast, balanced, full]\n  -h, --help";
        const string Files = "Usage: larp.exe precompile [OPTIONS] [PATHS]...\n\nArguments:\n  [PATHS]...\n\nOptions:\n  -h, --help";

        internal static void Run(Action<string, Action> step) => step("report #47: a build's shader command is called as its own help says", () =>
        {
            void Is(string command, string help, string cache, string want)
            {
                var got = Runner.PrepArgs(command, help, () => cache, () => (IEnumerable<string>)new[] { "G/shaders.rpf", "G/game.exe" });
                if (got != want) throw new Exception($"{command}: \"{got}\", not \"{want}\"");
            }
            Is("precompile", Lmb, "C/my cache", "precompile --tier essential --cache-dir \"C/my cache\"");
            Is("precompile", Lmb, null, null);   // (no cache yet: the person is told, the command is not started to fail)
            Is("prepare-shaders", Vodka, null, "prepare-shaders --prepare-mode balanced \"G/shaders.rpf\" \"G/game.exe\"");
            Is("precompile", Files, null, "precompile \"G/shaders.rpf\" \"G/game.exe\"");
        });
    }
}
