// The environment a game or a build is started with, as one text: NAME=value, each ended by a zero, and one zero more.
using System;
using System.Text;

namespace Ltl
{
    public static class EnvBlock
    {
        // This program's environment without any setting of a build (VICTORY_, LARP_, the packs'), with these set (empty value: removed).
        public static string With(System.Collections.Generic.IEnumerable<System.Collections.Generic.KeyValuePair<string, string>> over)
        {
            var d = new System.Collections.Generic.SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (System.Collections.DictionaryEntry en in Environment.GetEnvironmentVariables()) { var k = (string)en.Key; if (!QueueCheck.GameSetting(k.ToUpperInvariant())) d[k] = (string)en.Value; }
            foreach (var kv in over) { if (string.IsNullOrEmpty(kv.Value)) d.Remove(kv.Key); else d[kv.Key] = kv.Value; }
            var sb = new StringBuilder(); foreach (var kv in d) sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\0'); sb.Append('\0');
            return sb.ToString();
        }
    }
}
