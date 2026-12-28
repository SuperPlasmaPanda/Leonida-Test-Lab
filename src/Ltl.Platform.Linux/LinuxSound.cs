// Whether a program plays sound now, by PipeWire's own list (pw-dump). A film or a call is heard; a program that only keeps the
// PC awake while it works (an AI app that waits for a test, a download) is not.
using System;
using System.Linq;
using System.Text.Json;

namespace Ltl
{
    static class LinuxSound
    {
        static readonly object gate = new object(); static long askedAt, heardAt; static bool? last;
        // Also for a minute after the last sound (between two films). null: this system does not tell. Asked every 5 s at most.
        public static bool? Heard()
        {
            lock (gate)
            {
                long now = Environment.TickCount64; if (askedAt != 0 && now - askedAt < 5000) return last;
                bool? plays = Sys.Program("pw-dump") == null ? null : Plays(Sys.Ask("pw-dump", "", 3000)); askedAt = now; if (plays == true) heardAt = now;
                return last = plays == false && heardAt != 0 && now - heardAt < 60000 ? true : plays;
            }
        }
        internal static bool? Plays(string dump)
        {
            try
            {
                using var all = JsonDocument.Parse(dump ?? "");
                return all.RootElement.EnumerateArray().Any(o => o.TryGetProperty("info", out var i) && i.ValueKind == JsonValueKind.Object && i.TryGetProperty("state", out var s) && s.ValueKind == JsonValueKind.String && s.GetString() == "running"
                    && i.TryGetProperty("props", out var p) && p.ValueKind == JsonValueKind.Object && p.TryGetProperty("media.class", out var c) && c.ValueKind == JsonValueKind.String && c.GetString() == "Stream/Output/Audio");
            }
            catch (Exception e) when (e is JsonException || e is InvalidOperationException) { return null; }
        }
    }
}
