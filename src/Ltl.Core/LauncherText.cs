// What a build's start script sets, read from its text alone (.ps1, .cmd, .bat; .sh on Linux). Used only where the script
// can't be run in a copy (LauncherCopy.cs): it draws a window, or no .cmd starts it.
//
// Only what a plain start surely sets counts. A setting inside a condition counts when the condition can be told (an option
// nobody asked for, a name not set yet); one that hangs on the PC's card, on a file or on a function's work is left out and
// named in Unsure, as is a value the script works out as it runs. A guess would be a setting the player never chose.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    sealed class LauncherText
    {
        public string[] Lines = new string[0], Unsure = new string[0];

        // prefixes: the settings' prefixes, as a pattern. file: for its own folder (%~dp0, $PSScriptRoot).
        public static LauncherText Read(string file, string prefixes) => Of(U.Read(file), file, prefixes);
        internal static LauncherText Of(string text, string file, string prefixes)
        {
            var r = new LauncherText.Reader { File = file, Setting = new Regex("^" + prefixes + "[A-Z0-9_]+$", RegexOptions.IgnoreCase) };
            text = (text ?? "").TrimStart('\uFEFF').Replace("\r\n", "\n");
            if (file.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)) r.PowerShell(text); else if (file.EndsWith(".sh", StringComparison.OrdinalIgnoreCase)) r.Shell(text, prefixes); else r.Batch(text);
            // (the game's folder and the saves are the Test Lab's own, as in every run)
            bool ours(string k) => k.EndsWith("_GAME_DIR") || k.EndsWith("_DATA_DIR");
            return new LauncherText { Lines = r.Order.Where(k => r.Set.ContainsKey(k) && !ours(k)).Select(k => k + "=" + r.Set[k]).ToArray(), Unsure = r.Doubt.Where(k => !r.Set.ContainsKey(k) && !ours(k)).ToArray() };
        }

        sealed class Reader
        {
            public string File; public Regex Setting;
            public readonly Dictionary<string, string> Set = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public readonly List<string> Order = new List<string>(), Doubt = new List<string>();
            // (a script's own variables; null: assigned, but not known what)
            readonly Dictionary<string, string> vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string Here => Path.GetDirectoryName(File) ?? "";

            // value null: not known; "": taken out.
            void Put(string name, string value, bool? runs)
            {
                if (runs == false || !Setting.IsMatch(name)) return; name = name.ToUpperInvariant();
                if (runs == null || value == null) { Set.Remove(name); if (!Doubt.Contains(name)) Doubt.Add(name); return; }
                Doubt.Remove(name); if (value == "") { Set.Remove(name); return; }
                if (!Order.Contains(name)) Order.Add(name); Set[name] = value;
            }

            // ---------------- PowerShell ----------------
            sealed class Block { public bool? Runs = true; public bool? Taken; public bool Data; }   // Taken: whether an if of this level (or its elseif) ran
            public void PowerShell(string t)
            {
                t = Regex.Replace(t, @"<#.*?#>", "", RegexOptions.Singleline);
                t = Regex.Replace(t, "@(['\"])\\n.*?\\n\\1@", "''", RegexOptions.Singleline);   // (a text over several lines)
                t = Regex.Replace(t, @"`\n", " ");
                var param = Regex.Match(t, @"(?im)^\s*param\s*\("); if (param.Success) Params(Inside(t, param.Index + param.Length - 1));
                vars["PSScriptRoot"] = Here; vars["true"] = "True"; vars["false"] = ""; vars["null"] = "";
                var levels = new Stack<Block>(); levels.Push(new Block()); var word = new StringBuilder(); int round = 0; char quote = '\0'; bool stop = false;
                void end() { var s = word.ToString().Trim(); word.Clear(); if (s != "" && !stop && Statement(s, levels.Peek())) stop = true; }
                for (int i = 0; i < t.Length && !stop; i++)
                {
                    char c = t[i];
                    if (quote != '\0') { word.Append(c); if (c == '`' && quote == '"' && i + 1 < t.Length) word.Append(t[++i]); else if (c == quote) quote = '\0'; continue; }
                    if (c == '\'' || c == '"') { quote = c; word.Append(c); continue; }
                    if (c == '#' && (i == 0 || !char.IsLetterOrDigit(t[i - 1]) && t[i - 1] != '$')) { while (i < t.Length && t[i] != '\n') i++; i--; continue; }
                    if (c == '(' || c == '[') round++; else if ((c == ')' || c == ']') && round > 0) round--;
                    if (round > 0) { word.Append(c == '\n' ? ' ' : c); continue; }
                    if (c == '{') { levels.Push(Opens(word.ToString().Trim(), levels.Peek())); word.Clear(); continue; }
                    if (c == '}') { end(); if (levels.Count > 1) levels.Pop(); continue; }
                    if (c == '\n' && Regex.IsMatch(word.ToString(), @"(\||-and|-or|=|,)\s*$")) { word.Append(' '); continue; }   // (goes on on the next line)
                    if (c == '\n' && Regex.IsMatch(word.ToString(), @"^\s*(if|elseif|else|foreach|while|switch|try|catch|finally|function)\b", RegexOptions.IgnoreCase)) { word.Append(' '); continue; }   // (its { stands on the next line)
                    if (c == '\n' || c == ';') { end(); continue; }
                    word.Append(c);
                }
                if (!stop) end();
            }
            static string Inside(string t, int open) { int d = 0; for (int i = open; i < t.Length; i++) { if (t[i] == '(') d++; else if (t[i] == ')' && --d == 0) return t.Substring(open + 1, i - open - 1); } return ""; }
            void Params(string list)
            {
                foreach (Match m in Regex.Matches(list, @"(?i)\[switch\]\s*\$(\w+)")) vars[m.Groups[1].Value] = "";
                foreach (Match m in Regex.Matches(list, @"(?i)(?<!\[switch\]\s*)\$(\w+)(?:\s*=\s*('[^']*'|""[^""$]*""|-?\d+(?:\.\d+)?))?(?=\s*(,|$))")) if (!vars.ContainsKey(m.Groups[1].Value)) vars[m.Groups[1].Value] = m.Groups[2].Value.Trim('\'', '"');
            }
            static bool? Both(bool? above, bool? here) => above == false || here == false ? false : above == null || here == null ? null : true;
            Block Opens(string head, Block at)
            {
                Match m;
                if (head.EndsWith("@")) return new Block { Runs = at.Runs, Data = true };   // @{ NAME = 'value' }
                if ((m = Regex.Match(head, @"^if\s*\((.*)\)$", RegexOptions.IgnoreCase)).Success) { var is_ = Truth(m.Groups[1].Value); at.Taken = is_; return new Block { Runs = Both(at.Runs, is_) }; }
                if ((m = Regex.Match(head, @"^elseif\s*\((.*)\)$", RegexOptions.IgnoreCase)).Success)
                {
                    var before = at.Taken; var is_ = Truth(m.Groups[1].Value); at.Taken = before == true || is_ == true && before == false ? true : before == false && is_ == false ? false : null;
                    return new Block { Runs = Both(at.Runs, Both(!before, is_)) };
                }
                if (Regex.IsMatch(head, "^else$", RegexOptions.IgnoreCase)) return new Block { Runs = Both(at.Runs, !at.Taken) };
                if (Regex.IsMatch(head, "^(try|finally|do|&|)$", RegexOptions.IgnoreCase)) return new Block { Runs = at.Runs };
                if (Regex.IsMatch(head, "^(catch|trap)\\b", RegexOptions.IgnoreCase)) return new Block { Runs = false };
                Statement(head + " ?", at);   // ($env:X = if (...) {: worked out as it runs)
                return new Block { Runs = Both(at.Runs, null) };
            }
            // True: the script ends here.
            bool Statement(string s, Block at)
            {
                if (at.Runs == false) return false;
                var m = Regex.Match(s, @"^\$env:(\w+)\s*([+\-*])=\s*(.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                if (m.Success) { string had = Env(m.Groups[1].Value), more = m.Groups[2].Value == "+" ? Value(m.Groups[3].Value) : null; Put(m.Groups[1].Value, had == null || more == null ? null : had + more, at.Runs); return false; }
                m = Regex.Match(s, @"^(?:\[\w+\]\s*)?\$env:(\w+)\s*=\s*(.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                if (!m.Success) m = Regex.Match(s, @"^(?:Set-Item|New-Item)\s+(?:-(?:Path|LiteralPath)\s+)?['""]?env:\\?(\w+)['""]?\s+(?:-Value\s+)?(.+)$", RegexOptions.IgnoreCase);
                if (!m.Success) m = Regex.Match(s, @"^\[(?:System\.)?Environment\]::SetEnvironmentVariable\(\s*['""](\w+)['""]\s*,\s*(.+?)\s*(?:,[^,]*)?\)$", RegexOptions.IgnoreCase);
                if (!m.Success) m = Regex.Match(s, @"^\$\w+(?:\.\w+)*\[\s*['""](\w+)['""]\s*\]\s*=\s*(.*)$", RegexOptions.IgnoreCase);   // ($psi.Environment['NAME'] = ...)
                if (!m.Success && at.Data) m = Regex.Match(s, @"^['""]?(\w+)['""]?\s*=\s*(.*)$");
                if (m.Success) { Put(m.Groups[1].Value, Value(m.Groups[2].Value), at.Runs); return false; }
                if ((m = Regex.Match(s, @"^(?:Remove-Item|ri|del)\s+(?:-(?:Path|LiteralPath)\s+)?['""]?env:\\?(\w+)['""]?(?:\s|$)", RegexOptions.IgnoreCase)).Success) { Put(m.Groups[1].Value, "", at.Runs); return false; }
                if ((m = Regex.Match(s, @"^(?:\[[\w.\[\]]+\]\s*)?\$(?:script:|global:)?(\w+)\s*([+\-*]?)=\s*(.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline)).Success) { vars[m.Groups[1].Value] = at.Runs == true && m.Groups[2].Value == "" ? Value(m.Groups[3].Value) : null; return false; }
                return at.Runs == true && Regex.IsMatch(s, @"^(exit|return|throw)\b", RegexOptions.IgnoreCase);
            }
            // What a value is, as text; null: only the running script knows.
            string Value(string v)
            {
                v = v.Trim(); v = Regex.Replace(v, @"^\[(string|int|double|bool)\]\s*", "", RegexOptions.IgnoreCase); Match m;
                if (Regex.IsMatch(v, "^'(?:[^']|'')*'$")) return v.Substring(1, v.Length - 2).Replace("''", "'");
                if (Regex.IsMatch(v, @"^-?\d+(\.\d+)?$")) return v;
                if ((m = Regex.Match(v, @"^\$\{?(\w+)\}?$")).Success) return vars.TryGetValue(m.Groups[1].Value, out var known) ? known : null;
                if ((m = Regex.Match(v, @"^\$env:(\w+)$", RegexOptions.IgnoreCase)).Success) return Env(m.Groups[1].Value);
                if (Regex.IsMatch(v, "^\"[^\"]*\"$"))
                {
                    if (v.Contains("$(") || v.Contains("`")) return null; bool unknown = false;
                    var s = Regex.Replace(v.Substring(1, v.Length - 2), @"\$\{?(env:)?(\w+)\}?", x => { var is_ = x.Groups[1].Success ? Env(x.Groups[2].Value) : vars.TryGetValue(x.Groups[2].Value, out var k) ? k : null; unknown |= is_ == null; return is_; });
                    return unknown ? null : s;
                }
                if (v.StartsWith("(") && Inside(v, 0).Length == v.Length - 2) return Value(v.Substring(1, v.Length - 2));
                if ((m = Regex.Match(v, @"^Join-Path\s+(?:-Path\s+)?(\([^()]*\)|'[^']*'|""[^""]*""|\$\S+)\s+(?:-ChildPath\s+)?(\([^()]*\)|'[^']*'|""[^""]*""|\$\S+|[\w.\\/-]+)$", RegexOptions.IgnoreCase)).Success)
                {
                    string a = Value(m.Groups[1].Value), b = Regex.IsMatch(m.Groups[2].Value, @"^[\w.\\/-]+$") ? m.Groups[2].Value : Value(m.Groups[2].Value);
                    return string.IsNullOrEmpty(a) || b == null ? null : a.TrimEnd('\\', '/') + Paths.Sep + Paths.Local(b);
                }
                if ((m = Regex.Match(v, @"^Split-Path\s+(?:-Parent\s+)?(\([^()]*\)|""[^""]*""|\$\S+)(?:\s+-Parent)?$", RegexOptions.IgnoreCase)).Success) { var a = Value(m.Groups[1].Value); return string.IsNullOrEmpty(a) ? null : Path.GetDirectoryName(a); }
                return null;
            }
            // (a build's setting not set by the script itself: none, as the Test Lab starts a launcher without any)
            string Env(string name) => Set.TryGetValue(name, out var v) ? v : Doubt.Contains(name, StringComparer.OrdinalIgnoreCase) ? null : Setting.IsMatch(name) ? "" : Environment.GetEnvironmentVariable(name) ?? "";
            // Whether a condition holds on a plain start; null: not known.
            bool? Truth(string c)
            {
                c = c.Trim(); var or = Split(c, "-or"); if (or.Count > 1) { var all = or.Select(Truth).ToList(); return all.Contains(true) ? true : all.Contains(null) ? null : false; }
                var and = Split(c, "-and"); if (and.Count > 1) { var all = and.Select(Truth).ToList(); return all.Contains(false) ? false : all.Contains(null) ? null : true; }
                var m = Regex.Match(c, @"^(?:-not\b|!)\s*(.+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline); if (m.Success) return !Truth(m.Groups[1].Value);
                if (c.StartsWith("(") && Inside(c, 0).Length == c.Length - 2) return Truth(c.Substring(1, c.Length - 2));
                if ((m = Regex.Match(c, @"^\[string\]::IsNullOr(?:Empty|WhiteSpace)\((.+)\)$", RegexOptions.IgnoreCase)).Success) { var v = Value(m.Groups[1].Value); return v == null ? null : v.Trim() == ""; }
                if ((m = Regex.Match(c, @"^Test-Path\s+['""]?env:\\?(\w+)['""]?$", RegexOptions.IgnoreCase)).Success) { var v = Env(m.Groups[1].Value); return v == null ? null : v != ""; }
                if ((m = Regex.Match(c, @"^(\S+|'[^']*'|""[^""]*"")\s+-(eq|ne|ceq|cne|ieq|ine)\s+(\S+|'[^']*'|""[^""]*"")$", RegexOptions.IgnoreCase)).Success)
                {
                    string a = Value(m.Groups[1].Value), b = Value(m.Groups[3].Value); if (a == null || b == null) return null;
                    return string.Equals(a, b, StringComparison.OrdinalIgnoreCase) == m.Groups[2].Value.EndsWith("eq", StringComparison.OrdinalIgnoreCase);
                }
                if (Regex.IsMatch(c, @"^\$(env:)?\w+$", RegexOptions.IgnoreCase)) { var v = Value(c); return v == null ? null : v != "" && v != "0"; }
                return null;
            }
            static List<string> Split(string c, string by)
            {
                var l = new List<string>(); int d = 0, from = 0; char q = '\0';
                for (int i = 0; i < c.Length; i++)
                {
                    if (q != '\0') { if (c[i] == q) q = '\0'; continue; }
                    if (c[i] == '\'' || c[i] == '"') q = c[i]; else if (c[i] == '(') d++; else if (c[i] == ')') d--;
                    else if (d == 0 && i > 0 && string.Compare(c, i, by, 0, by.Length, StringComparison.OrdinalIgnoreCase) == 0 && !char.IsLetterOrDigit(c[i - 1]) && i + by.Length < c.Length && !char.IsLetterOrDigit(c[i + by.Length])) { l.Add(c.Substring(from, i - from)); from = i + by.Length; i = from - 1; }
                }
                l.Add(c.Substring(from)); return l;
            }

            // ---------------- .cmd and .bat ----------------
            string skipTo, doubtTo; bool ended, asks; List<string> all;   // (asks: a question was put to the player, whose answer is an errorlevel)
            // One bracket's lines: whether they run, the condition they hang on, and whether the whole if runs (for its else).
            struct Part { public bool? Runs, If, Whole; }
            public void Batch(string t)
            {
                var lines = Regex.Replace(t, @"\^\n\s*", " ").Split('\n').Select(l => l.Trim()).ToList(); all = lines;
                bool ahead(int i, string label) => lines.Skip(i + 1).Any(l => Label(l) == label);
                var levels = new Stack<Part>(); levels.Push(new Part { Runs = true });
                for (int i = 0; i < lines.Count && !ended; i++)
                {
                    var l = lines[i].TrimStart('@').Trim();
                    if (Label(l) is string at) { if (at == skipTo) skipTo = null; if (at == doubtTo) doubtTo = null; continue; }
                    if (skipTo != null || l == "" || Regex.IsMatch(l, @"^(rem\b|::)", RegexOptions.IgnoreCase)) continue;
                    // (a line may end the bracket it stands in: set A=1) or set A=1) else (...)
                    if (levels.Count > 1 && !l.StartsWith(")") && Closes(l, 0) is int at0 && at0 >= 0) { Command(l.Substring(0, at0).Trim(), levels.Peek().Runs, levels, i, ahead); l = l.Substring(at0); }
                    // ) or ) else ( or ) else if ...
                    if (l.StartsWith(")"))
                    {
                        if (levels.Count == 1) continue; var closed = levels.Pop(); Else(l.Substring(1), closed, levels, i, ahead); continue;
                    }
                    Command(l, levels.Peek().Runs, levels, i, ahead);
                }
            }
            void Else(string rest, Part closed, Stack<Part> levels, int at, Func<int, string, bool> ahead)
            {
                var m = Regex.Match(rest, @"^\s*else\b\s*(.*)$", RegexOptions.IgnoreCase); if (m.Success) Command(m.Groups[1].Value.Trim(), Both(closed.Whole, !closed.If), levels, at, ahead);
            }
            // Where a bracket opened before `from` ends in this line, outside quotes; -1: not in it.
            static int Closes(string l, int from)
            {
                int d = 0; bool q = false; for (int i = from; i < l.Length; i++) { if (l[i] == '^' && !q) i++; else if (l[i] == '"') q = !q; else if (q) continue; else if (l[i] == '(') d++; else if (l[i] == ')' && d-- == 0) return i; }
                return -1;
            }
            // A line's commands with what stands before each (& && || or nothing), split outside quotes and brackets.
            static List<(string Before, string Text)> Commands(string l)
            {
                var o = new List<(string, string)>(); int d = 0, from = 0; bool q = false; string before = "";
                for (int i = 0; i < l.Length; i++)
                {
                    if (l[i] == '^' && !q) { i++; continue; } if (l[i] == '"') q = !q; if (q) continue; if (l[i] == '(') d++; else if (l[i] == ')') d--;
                    bool two = i + 1 < l.Length && l[i + 1] == l[i]; if (d > 0 || !(l[i] == '&' && (i == 0 || l[i - 1] is not ('>' or '<')) || l[i] == '|' && two)) continue;
                    o.Add((before, l.Substring(from, i - from).Trim())); before = l.Substring(i, two ? 2 : 1); if (two) i++; from = i + 1;
                }
                o.Add((before, l.Substring(from).Trim())); return o;
            }
            static string Label(string l) { var m = Regex.Match(l, @"^:([^:\s]+)"); return m.Success ? m.Groups[1].Value.ToLowerInvariant() : null; }
            void Command(string l, bool? runs, Stack<Part> levels, int at, Func<int, string, bool> ahead, bool? cond = null, bool? whole = null)
            {
                if (l.StartsWith("("))
                {
                    var part = new Part { Runs = runs, If = cond, Whole = whole }; int end = Closes(l, 1);
                    if (end < 0) { levels.Push(part); Command(l.Substring(1).Trim(), runs, levels, at, ahead); return; }
                    Command(l.Substring(1, end - 1).Trim(), runs, levels, at, ahead); Else(l.Substring(end + 1), part, levels, at, ahead); return;
                }
                l = l.TrimStart('@').Trim(); if (Regex.IsMatch(l, @"^(rem\b|>)", RegexOptions.IgnoreCase)) return;
                var m = Regex.Match(l, @"^if\s+(?:/i\s+)?(not\s+)?(defined\s+(?<d>\S+)|exist\s+(?<e>""[^""]*""|\S+)|errorlevel\s+\d+(?<x>)|(?<a>""[^""]*""|[^\s=]*)\s*==\s*(?<b>""[^""]*""|\S+)|(?<o>""[^""]*""|\S+)\s+(?:equ|neq|lss|leq|gtr|geq)\s+(?:""[^""]*""|\S+))\s*(?<then>.*)$", RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    bool? is_ = null; var g = m.Groups;
                    if (g["d"].Success) { var v = Var(g["d"].Value); is_ = v == null ? null : v != ""; }
                    else if (g["e"].Success) { var p = Expand(g["e"].Value.Trim('"')); is_ = string.IsNullOrEmpty(p) ? null : Exists(p); }
                    else if (g["x"].Success) is_ = asks ? null : false;   // (nothing before it failed)
                    else if (g["a"].Success) { string a = Expand(g["a"].Value), b = Expand(g["b"].Value); is_ = a == null || b == null ? null : string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
                    if (g[1].Success) is_ = !is_;
                    Command(g["then"].Value.Trim(), Both(runs, is_), levels, at, ahead, is_, runs); return;
                }
                if (Regex.IsMatch(l, @"^for\b", RegexOptions.IgnoreCase))
                {
                    var body = Regex.Match(l, @"\bdo\s+(.*)$", RegexOptions.IgnoreCase); if (body.Success) Command(body.Groups[1].Value.Trim(), Both(runs, null), levels, at, ahead); return;
                }
                var parts = Commands(l);
                for (int i = 0; i < parts.Count; i++)
                {
                    var (before, one) = parts[i]; bool? now = runs == true && doubtTo != null ? null : runs;
                    // (|| comes only when the one before it fails, and what looks for something may well: its settings are not known. An end or a jump there is for a start that went wrong)
                    if (before == "||" || before == "&&" && Regex.IsMatch(parts[i - 1].Text, @"(?i)\b(find|findstr|where|reg|tasklist|powershell|wmic|fc|curl|ping|choice)\b")) { if (before == "||" && Regex.IsMatch(one, @"(?i)^(exit|goto)\b")) return; now = Both(now, null); }
                    if (i > 0 && Regex.IsMatch(one, @"^(if\b|for\b|\()", RegexOptions.IgnoreCase)) { Command(string.Join(" ", parts.Skip(i).Select((p, k) => k == 0 ? p.Text : p.Before + " " + p.Text)), now, levels, at, ahead); return; }
                    Do(one, now, at, ahead);
                }
            }
            void Do(string c, bool? runs, int at, Func<int, string, bool> ahead)
            {
                if (runs == false || ended) return; Match m;
                if ((m = Regex.Match(c, @"^set\s+(/[ap]\s+)?(?:""([^=""]+)=(.*)""[^""]*|([^=""]+)=(.*))$", RegexOptions.IgnoreCase)).Success)
                {
                    var name = (m.Groups[2].Success ? m.Groups[2].Value : m.Groups[4].Value).Trim(); var v = m.Groups[1].Success ? null : Expand(m.Groups[2].Success ? m.Groups[3].Value : Regex.Replace(m.Groups[5].Value, @"\s*\b?[12]?>{1,2}\s*(&\d|\S+)", "").TrimEnd());
                    vars[name] = runs == true ? v : null; Put(name, v, runs);
                }
                else if ((m = Regex.Match(c, @"^goto\s+:?(\S+)", RegexOptions.IgnoreCase)).Success)
                {
                    var to = m.Groups[1].Value.ToLowerInvariant(); if (to == "eof" && runs == true) { ended = true; return; }
                    if (!ahead(at, to)) return; if (runs == true) skipTo = to; else if (doubtTo == null) doubtTo = to;
                }
                else if (runs == true && Regex.IsMatch(c, @"^exit\b", RegexOptions.IgnoreCase)) ended = true;
                else if (Regex.IsMatch(c, @"^choice\b", RegexOptions.IgnoreCase)) asks = true;
                // (a part of the script called by its name: what it sets is not worked out, only named)
                else if ((m = Regex.Match(c, @"^call\s+:(\S+)", RegexOptions.IgnoreCase)).Success)
                    foreach (var l in all.SkipWhile(x => Label(x) != m.Groups[1].Value.ToLowerInvariant()).TakeWhile(x => !Regex.IsMatch(x, @"^(exit\b|goto\s+:?eof\b)", RegexOptions.IgnoreCase)))
                        foreach (Match s in Regex.Matches(l, @"(?i)\bset\s+(?:/[ap]\s+)?""?([A-Za-z_]\w*)=")) { vars[s.Groups[1].Value] = null; Put(s.Groups[1].Value, null, null); }
            }
            string Var(string name) => vars.TryGetValue(name, out var v) ? v : name.Equals("errorlevel", StringComparison.OrdinalIgnoreCase) ? asks ? null : "0"
                : Regex.IsMatch(name, "^(cd|random|date|time|cmdcmdline)$", RegexOptions.IgnoreCase) ? null : Env(name);   // (cmd's own words: no environment variables, so not known here)
            static bool? Exists(string p) { p = Paths.Local(p); return p.Contains("*") ? null : System.IO.File.Exists(p) || Directory.Exists(p); }
            // %NAME%, %~dp0 and the script's own arguments (none on a plain start); null: a variable not known.
            string Expand(string v)
            {
                bool unknown = false; v = Regex.Replace(v, "%~dp0", Paths.Folder(Here).Replace("$", "$$"), RegexOptions.IgnoreCase); v = Regex.Replace(v, @"%(~[a-z]*)?[1-9]|%\*", "", RegexOptions.IgnoreCase);
                v = Regex.Replace(v, @"%([^%\s:]+)(:[^%]*)?%|!(\w+)!", m => { var is_ = Var(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[3].Value); if (is_ == null || m.Groups[2].Success) unknown = true; return is_ ?? ""; });
                return unknown ? null : v.Replace("%%", "%");
            }

            // ---------------- .sh ----------------
            public void Shell(string t, string prefixes)
            {
                int depth = 0;
                foreach (var l0 in Regex.Replace(t, @"\\\n", " ").Split('\n'))
                {
                    var l = l0.Trim(); if (l == "" || l.StartsWith("#")) continue;
                    if (Regex.IsMatch(l, @"^(fi|esac|done|\})\b?")) { depth = Math.Max(0, depth - 1); continue; }
                    bool opens = Regex.IsMatch(l, @"^(if|case|for|while|until)\b") || Regex.IsMatch(l, @"^(function\s+)?[\w-]+\s*(\(\))?\s*\{$"), closes = opens && Regex.IsMatch(l, @"\b(fi|esac|done)\s*;?$");
                    var unset = Regex.Match(l, @"^\[+\s+-z\s+""?\$\{?(\w+)(?::?-)?\}?""?\s+\]+\s*&&"); bool? runs = depth > 0 || opens ? null : Regex.IsMatch(l, @"^(\[|test\b)") ? unset.Success ? Env(unset.Groups[1].Value) == "" : null : true;
                    foreach (var (k, v) in Runner.ShellSettings(l, prefixes)) Put(k, v.Contains("$") ? null : v, runs);
                    if (Regex.Match(l, @"^unset\s+(.*)$") is { Success: true } u) foreach (var k in u.Groups[1].Value.Split(' ')) Put(k, "", runs);
                    if (opens && !closes) depth++;
                }
            }
        }
    }
}
