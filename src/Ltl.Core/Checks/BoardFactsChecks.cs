// Checks of what the leaderboard's share picture says of the PC and settings (BoardFacts.cs). Run by --selftest and --regression.
using System;
using System.Collections.Generic;

namespace Ltl
{
    static class BoardFactsChecks
    {
        internal static void Run(Action<string, Action> step)
        {
            step("the leaderboard to share: what all runs have in common is said once, what differs under its build, and nothing the log denies", () =>
            {
                void Is(string got, string want) { if (got != want) throw new Exception($"\"{got}\", not \"{want}\""); }
                string[] Of(string height, string cap, string capOk, string fg = "0") => BoardFacts.Of(
                    Json.Parse("{\"test_lab_version\":\"3.2.0\",\"pc\":{\"os\":\"Windows\",\"gpu\":\"NVIDIA GeForce RTX 5070 Ti\",\"cpu\":\"AMD Ryzen 5 5600X3D 6-Core Processor\",\"ram_gb\":32}}"),
                    Json.Parse($"{{\"upscaler\":{{\"kind\":\"dlss\",\"mode\":\"quality\",\"output_width\":{(height == "1440" ? 2560 : 3840)},\"output_height\":{height}}},\"items\":[{{\"name\":\"Frame cap\",\"asked\":[\"LARP_FRAME_RATE={cap}\"],\"ok\":{capOk}}},{{\"name\":\"Frame generation\",\"asked\":[\"LARP_FRAME_GENERATION={fg}\"],\"ok\":true}}]}}"));
                string Said((string[] Shared, List<string>[] Own) s) => string.Join("|", s.Shared) + " / " + string.Join(" / ", Array.ConvertAll(s.Own, o => string.Join("|", o)));
                var plain = Of("1440", "unlimited", "true"); const string pc = "RTX 5070 Ti|Ryzen 5 5600X3D|32 GB RAM|Windows|";
                Is(Said(BoardFacts.Split(new[] { new[] { plain, plain }, new[] { plain } })), pc + "1440p|DLSS Quality|no fps cap||Lab 3.2.0 /  / ");
                Is(Said(BoardFacts.Split(new[] { new[] { plain }, new[] { Of("2160", "unlimited", "false", "1"), plain } })), pc + "|DLSS Quality||" + "|Lab 3.2.0 / 1440p|no fps cap / 2160p and 1440p|no fps cap|frame generation on");
                Is(Said(BoardFacts.Split(new[] { new[] { plain }, new[] { BoardFacts.Of(null, null) } })), "|||||||| / " + pc + "1440p|DLSS Quality|no fps cap|Lab 3.2.0 / graphics card not known|processor not known|memory not known|system not known|picture size not known|upscaler not known|fps cap not known|Lab version not known");
            });
            step("the leaderboard to share: a log that names no picture size or upscaler leaves what the build started with, or was asked; never what was refused", () =>
            {
                string Said(string upscaler, string started, string items, string extra) { var f = BoardFacts.Of(Json.Parse($"{{\"extra_settings\":[{extra}]}}"), Json.Parse($"{{\"upscaler\":{upscaler},\"started_with\":[{started}],\"items\":[{items}]}}")); return f[4] + "|" + f[5]; }
                void Is(string got, string want) { if (got != want) throw new Exception($"\"{got}\", not \"{want}\""); }
                const string nothing = "{\"kind\":null,\"mode\":null,\"line\":null}", on = "{\"name\":\"Upscaler / RR\",\"ok\":true}", off = "{\"name\":\"Upscaler / RR\",\"ok\":false},{\"name\":\"Picture size\",\"ok\":false}",
                    held = "{\"setting\":\"resolution\",\"value\":\"2560x1440\"},{\"setting\":\"upscaler\",\"value\":\"dlss\"},{\"setting\":\"upscaler_mode\",\"value\":\"quality\"}", asked = "\"LARP_UPSCALER=dlss\",\"LARP_UPSCALER_SCALE=0.58\",\"LARP_RESOLUTION=1920x1080\"";
                Is(Said(nothing, held, on, asked), "1440p|DLSS Quality"); Is(Said("null", "", on, asked), "1080p|DLSS Balanced"); Is(Said("null", "", on, "\"X_UPSCALER=dlss-rr\""), "|DLSS with Ray Reconstruction");
                Is(Said("null", held, off, asked), "|"); Is(Said("{\"kind\":null,\"mode\":null,\"dlss_missing\":\"no NVIDIA card\"}", "", on, asked), "1080p|"); Is(Said("null", "", "", asked), "1080p|");
            });
            step("a build's version of four numbers is no network address, in a picture, a report or a shared result", () =>
            {
                foreach (var v in new[] { "0.7.1.3", "0.7.1.3 · native", "v1.2.3.4", "2026.12.26.01", "", null }) if (BugReport.ScrubVersion(v) != (v ?? "")) throw new Exception(v + " became " + BugReport.ScrubVersion(v));
                foreach (var v in new[] { "for 192.168.1.20", "1.0 · at 192.168.1.20" }) if (!BugReport.ScrubVersion(v).EndsWith("<ip>")) throw new Exception(BugReport.ScrubVersion(v));
                var r = BugReport.Make("user-bug", "a check", "golden-hour-0.7.1.3", null, "", "", null); if ((string)r["build_version"] != "0.7.1.3") throw new Exception("in a report: " + r["build_version"]);
            });
            step("compare: a setting two builds name by their own first word is one setting", () =>
            {
                var got = string.Join(" ", Setups.SideBySide(new Dictionary<string, string> { ["BEER_UPSCALER"] = "dlss", ["BEER_BLUR"] = "0", ["ROUTE"] = "a", ["BEER_ONLY"] = "1" }, new Dictionary<string, string> { ["LARP_UPSCALER"] = "dlss", ["LARP_BLUR"] = "1", ["ROUTE"] = "b", ["LARP_RR"] = "1" }).ConvertAll(s => $"{s.Name}={s.A}/{s.B}"));
                if (got != "BEER_ONLY=1/not set BLUR=0/1 LARP_RR=not set/1 ROUTE=a/b UPSCALER=dlss/dlss") throw new Exception(got);
            });
        }
    }
}
