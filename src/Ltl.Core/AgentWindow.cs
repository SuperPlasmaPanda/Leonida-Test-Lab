// The Lab's window used by an AI agent without the person noticing (lab_window): look at it, press what is in it, open and close its
// windows. It is all done inside the window's own program (MainRequests.cs): the person's mouse and keyboard are never used, and
// nothing comes to the front.
using System;
using System.IO;
using System.Linq;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace Ltl
{
    static partial class Agent
    {
        // Asks the window and waits for what it says of it (agent-log.txt); null: no answer in that time.
        internal static string AnswerOfWindow(string action, D data, int seconds)
        {
            var log = Lab.R("agent-log.txt"); var id = AskWindow(action, data); string mark = id + ".json: ";
            for (var until = DateTime.UtcNow.AddSeconds(seconds); ;)
            {
                var line = U.Tail(log, 60).LastOrDefault(l => l.Contains(mark)); if (line != null) return line.Substring(line.IndexOf(mark, StringComparison.Ordinal) + mark.Length).Trim();
                if (DateTime.UtcNow > until || Stopped(150)) return null;
            }
        }
        static void DefineWindow()
        {
            Add("shader_jobs", "Makes the shaders of several builds ahead of time, one after another, in the Test Lab's window (the same warm-up as its Warm up button, with its progress bar). Only for shaders the person asked you to make. It uses as many threads as the PC's memory allows, at low priority, pauses by itself while the person plays, a game is open, the person's own tests wait or a timed job has the PC (pc_turn), and goes on afterwards from what it made; the tests agents queued wait while it works. `add` builds, `list` the line, or `remove` one (one being made ends; what it made is kept). The window must be open for it to go on.",
                new[] { "action:string:list (default), add or remove", "builds:strings:add, remove: builds in the BUILD menu, in the order they are to be made" }, null, a =>
            {
                var act = S(a, "action") ?? "list"; var builds = Json.L(a, "builds").Select(b => Convert.ToString(b).Trim()).Where(b => b != "").ToList(); var o = new D();
                if (act != "list" && act != "add" && act != "remove") return "action: list, add or remove."; if (act != "list" && builds.Count == 0) return "Give builds.";
                if (act == "add")
                {
                    var known = Data.KnownBuilds(); var no = builds.Where(b => !known.Any(k => k.Name == b)).ToList(); if (no.Count > 0) return $"No build '{string.Join("', '", no)}' in the BUILD menu (see list_builds).";
                    o["added"] = ShaderLine.Add(builds);
                }
                if (act == "remove") o["removed"] = builds.Where(ShaderLine.Remove).ToList();
                var l = ShaderLine.Look(); o["line"] = l.Waiting; o["now"] = File.Exists(ShaderLine.NowFile) ? U.Read(ShaderLine.NowFile).Trim() : null; o["over"] = l.Done; if (l.Waiting.Count > 0 && (!WindowOpen() || WindowIsRunner())) o["note"] = "The Test Lab window is not open: it makes them when it is."; return o;
            });
            Add("lab_window", "Uses the Test Lab's window from inside it: nothing comes to the front, and the person's mouse and keyboard are not touched. `list`: everything that can be pressed in its open windows (number, window, kind, name, words, on or off). `press`: one of them, by its number in the last list or by its name or words; with `text` it fills a text box or picks that line of a drop-down. `picture`: a PNG of every open window. `open`: one of its windows by name; `close`: all but the main one. Prefer the other tools for what they do (queue_benchmark, play, set_option): this is for checking the window itself.",
                new[] { "action:string:list, press, picture, open or close", "n:integer:press: the thing's number in the last list", "words:string:press: or its name or its words, exactly (upper or lower case is the same)", "window:string:press: only in the window with this title", "text:string:press: what to write in a text box, or the line to pick in a drop-down",
                    "what:string:open: add, benchmark, tutorial, settings, cleanup, share, pictures, tools, events, thispc, first-run, compiling, bug-form, reports", "name:string:picture: how the files are called (default: window)" }, new[] { "action" }, a =>
            {
                var act = S(a, "action"); if (!new[] { "list", "press", "picture", "open", "close" }.Contains(act)) return "action: list, press, picture, open or close.";
                if (act == "press" && Json.N(a, "n") == null && S(a, "words") == null) return "press: give n or words."; if (act == "open" && S(a, "what") == null) return "open: give what.";
                if (!WindowOpen() || WindowIsRunner()) return "The Test Lab window is not open.";
                var data = new D(); foreach (var k in new[] { "n", "words", "window", "text", "what", "name" }) if (Json.At(a, k) is { } v) data[k] = v;
                var said = AnswerOfWindow(act == "list" ? "clickable" : act, data, 30); if (said == null) return "The window has not answered in 30 s: it may be busy, or a box in it waits for an answer.";
                var o = new D { ["said"] = said }; var dir = Lab.R("ui-shots");
                if (act == "list") o["things"] = Json.Parse(U.Read(Path.Combine(dir, "clickable.json")));
                if (act == "picture") { o["folder"] = dir; o["pictures"] = System.Text.RegularExpressions.Regex.Matches(said, @"[\w-]+\.png").Select(m => (object)m.Value).ToList(); }
                return o;
            }, waits: true);
        }
    }
}
