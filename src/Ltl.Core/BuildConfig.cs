// A build's settings kept in one file beside its launcher, which the launcher hands to the game by name (LarpMoreBetter's
// lmb.toml: --config <file>, or LARP_CONFIG). Started without it, the game runs with none of the player's choices.
// Known by the program itself: it reads <PREFIX>CONFIG and names the file.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    public static class BuildConfig
    {
        // The build's own file, or null. top: the build's folder.
        public static string Of(string exe, string top, string prefix) => Of(exe, top, prefix, w => ExeWords.Has(exe, w, true));
        internal static string Of(string exe, string top, string prefix, Func<string, bool> knows)
        {
            try
            {
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe) || !knows(prefix + "CONFIG")) return null;
                for (var d = Path.GetDirectoryName(Path.GetFullPath(exe)); d != null && Paths.In(d, top); d = Path.GetDirectoryName(d))
                    if (Directory.GetFiles(d, "*.toml").OrderBy(f => f).FirstOrDefault(f => Path.GetFileName(f) != "Cargo.toml" && knows(Path.GetFileName(f))) is string f) return f;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            return null;
        }
        // A test's own copy of it in `folder` (the game writes into the file it is given), without a frame cap for a window in
        // the background: a timed game often is one, as the Test Lab gives the keyboard back to the person.
        // A launcher's own "--config <file>" with the copy's path in it. The arguments are taken apart at their spaces later on, so a
        // path stands there as one word (Word) until they are (Said).
        const string Word = "<ltl-config>";
        internal static string InArgs(string args, Func<string, string> copy, out string with)
        {
            string to = null; var said = Regex.Replace(args ?? "", @"(?<=(?:^|\s)--config[ =])(?:""[^""]*""|\S+)", m => { var c = copy(m.Value.Trim('"')); if (c == null) return m.Value; to = c; return Word; });
            with = to; return said;
        }
        internal static string Said(string arg, string with) => with == null ? arg : arg.Replace(Word, with.Contains(' ') ? U.Quote(with) : with);
        public static string CopyFor(string config, string folder)
        {
            Directory.CreateDirectory(folder); var to = Path.Combine(folder, Path.GetFileName(config));
            File.WriteAllLines(to, File.ReadAllLines(config).Where(l => !Regex.IsMatch(l, @"^\s*(unfocused|background)_(fps|frame_rate|frame_cap)\s*=", RegexOptions.IgnoreCase)), new UTF8Encoding(false));
            return to;
        }
    }
}
