// The agent interface as a program runs it: one tool from the command line, or all of them over MCP (one JSON message a line on
// standard input, one answer a line on standard output).
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using D = System.Collections.Generic.Dictionary<string, object>;

namespace Ltl
{
    public static partial class Agent
    {
        static string AsText(object r) => r is string s ? s : Json.Write(r);
        static string ImageBase64(string path)
        {
            try
            {
                using (var img = Os.Pictures.Open(path))
                {
                    int w = Math.Min(img.Width, 1280), h = (int)(img.Height * (double)w / img.Width);
                    using (var b = img.Small(w, h, Shrink.Plain)) return Convert.ToBase64String(b.Jpeg());
                }
            }
            catch { return null; }
        }

        // One tool asked as a program would (the self-checks).
        internal static object Ask(string name, string json)
        {
            if (Tools.Count == 0) Define();
            var tool = Tools.First(t => t.Name == name); var given = Sent(json); return BadCall(tool, given) ?? tool.Run(given);
        }

        public static int Main(string[] args)
        {
            if (Tools.Count == 0) Define();
            var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            if (args.Length == 0 || args[0] == "tools")
            {
                foreach (var t in Tools) { stdout.WriteLine($"{t.Name}: {t.Desc}"); foreach (var p in t.Props) stdout.WriteLine($"    {p.Key} ({((D)p.Value)["type"]}{(t.Required.Contains(p.Key) ? ", required" : "")}): {((D)p.Value)["description"]}"); }
                return 0;
            }
            if (args[0] == "mcp") { Serve(new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)), stdout); return 0; }
            var tool = Tools.FirstOrDefault(t => t.Name == args[0]); if (tool == null) { stdout.WriteLine(NoTool(args[0])); return 1; }
            object given; try { given = args.Length > 1 ? Sent(string.Join(" ", args.Skip(1))) : new D(); } catch { stdout.WriteLine($"The arguments are not valid JSON. Send one object in double quotes, like {{\"label\": \"my-run\"}}. {Usage(tool)}"); return 1; }
            var badCall = BadCall(tool, given); if (badCall != null) { stdout.WriteLine(badCall); return 1; }
            try
            {
                var res = tool.Run(given);
                if (res is D d && d.ContainsKey("__images")) d.Remove("__images");
                stdout.WriteLine(AsText(res)); return 0;
            }
            catch (Exception e) { stdout.WriteLine("Error: " + e.Message); return 1; }
        }

        // ---- MCP ----
        // The tools run one at a time, in the order asked: they share what they have read (boards, settings, run files), and two at
        // once could write the same run's analysis. Only a tool that waits (Tool.Waits) runs beside the others, and it takes its
        // turn just to look, so an agent can go on asking while wait_for_runs waits.
        static readonly object turn = new object();
        [ThreadStatic] static CancellationToken stop;   // (of the waiting call this thread runs: the client took it back)
        static bool Stopped(int ms) => stop.WaitHandle.WaitOne(ms);

        // Answers until the input ends and every waiting call has its answer (a call piped in by a script ends the input at once).
        internal static void Serve(TextReader input, TextWriter output)
        {
            if (Tools.Count == 0) Define();
            var waiting = new ConcurrentDictionary<string, CancellationTokenSource>(); var calls = new List<Task>(); string line;
            void Say(string s) { lock (output) output.WriteLine(s); }
            while ((line = input.ReadLine()) != null)
            {
                if (line.Trim() == "") continue;
                object msg; try { msg = Sent(line); } catch { Say("{\"jsonrpc\":\"2.0\",\"id\":null,\"error\":{\"code\":-32700,\"message\":\"Parse error\"}}"); continue; }   // (answered: a client waits for every request)
                if (Json.At(msg, "id") == null)   // (notifications need no answer; one matters: a waiting call taken back is ended, and never answered)
                {
                    if (Json.S(msg, "method") == "notifications/cancelled" && waiting.TryGetValue(Json.Write(Json.At(Json.At(msg, "params"), "requestId"), false), out var c)) c.Cancel();
                    continue;
                }
                if (Json.S(msg, "method") != "tools/call" || Tools.FirstOrDefault(t => t.Name == Json.S(Json.At(msg, "params"), "name"))?.Waits != true) { lock (turn) Say(Answer(msg)); continue; }
                var key = Json.Write(Json.At(msg, "id"), false); var end = new CancellationTokenSource(); waiting[key] = end;
                calls.RemoveAll(t => t.IsCompleted);
                calls.Add(Task.Factory.StartNew(() =>
                {
                    stop = end.Token; var said = Answer(msg); waiting.TryRemove(key, out _);
                    try { if (!end.IsCancellationRequested) Say(said); } catch (IOException gone) { Diagnostics.Skipped(gone); }   // (nobody reads any more)
                }, TaskCreationOptions.LongRunning));
            }
            Task.WaitAll(calls.ToArray());
        }

        // The answer to one request, as its line.
        static string Answer(object msg)
        {
            object result = null; D error = null; var prm = Json.At(msg, "params");
            switch (Json.S(msg, "method"))
            {
                case "initialize":
                    result = new D { ["protocolVersion"] = Json.S(prm, "protocolVersion") ?? "2024-11-05", ["capabilities"] = new D { ["tools"] = new D { ["listChanged"] = false } },
                        ["serverInfo"] = new D { ["name"] = "leonida-test-lab", ["version"] = Report.Version }, ["instructions"] = "The Leonida Test Lab benchmarks, profiles and compares GTA VI VIctory builds on this PC. Call lab_guide first." };
                    break;
                case "ping": result = new D(); break;
                case "tools/list":
                    result = new D { ["tools"] = Tools.Select(t => { var sch = new D { ["type"] = "object", ["properties"] = t.Props }; if (t.Required.Length > 0) sch["required"] = t.Required; return (object)new D { ["name"] = t.Name, ["description"] = t.Desc, ["inputSchema"] = sch }; }).ToList() };
                    break;
                case "tools/call":
                    var tool = Tools.FirstOrDefault(t => t.Name == Json.S(prm, "name")); var given = Json.At(prm, "arguments") ?? new D();
                    var wrong = tool == null ? NoTool(Json.S(prm, "name")) : BadCall(tool, given);
                    if (wrong != null) error = new D { ["code"] = -32602, ["message"] = wrong }; else result = Called(tool, given);
                    break;
                default: error = new D { ["code"] = -32601, ["message"] = "Method not found: " + Json.S(msg, "method") }; break;
            }
            var reply = new D { ["jsonrpc"] = "2.0", ["id"] = Json.At(msg, "id") }; if (error != null) reply["error"] = error; else reply["result"] = result;
            return Json.Write(reply, false);
        }

        // One tool's result as MCP wants it: its text, then its pictures.
        static D Called(Tool tool, object given)
        {
            try
            {
                var res = tool.Run(given); var content = new List<object>();
                if (res is D d && d.TryGetValue("__images", out var imgs))
                {
                    d.Remove("__images");
                    foreach (var p in (IEnumerable<string>)imgs) { var b = ImageBase64(p); if (b != null) content.Add(new D { ["type"] = "image", ["data"] = b, ["mimeType"] = "image/jpeg" }); }
                }
                content.Insert(0, new D { ["type"] = "text", ["text"] = AsText(res) });
                return new D { ["content"] = content, ["isError"] = false };
            }
            catch (Exception e) { return new D { ["content"] = new List<object> { new D { ["type"] = "text", ["text"] = "Error: " + e.Message } }, ["isError"] = true }; }
        }
    }
}
