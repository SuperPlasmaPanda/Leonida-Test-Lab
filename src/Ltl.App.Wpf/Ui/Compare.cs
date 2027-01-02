// Compare: A and B, marked on the leaderboard (a click: A, then B; again: out), their numbers side by side, and the export.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Ltl
{
    public partial class MainUi
    {
        internal const string ColA = "#F2709C", ColB = "#4FD1C5";
        static bool Same(BoardRow x, BoardRow y) => x != null && y != null && x.Key == y.Key && x.Mode == y.Mode && x.Build == y.Build && (x.Tools ?? "") == (y.Tools ?? "");
        void SetSlot(int i, BoardRow row)
        {
            if (Same(cmp[i], row)) cmp[i] = null; else { if (Same(cmp[1 - i], row)) cmp[1 - i] = null; cmp[i] = Ticked(row); }
        }
        void ToggleRow(BoardRow row)
        {
            if (Same(cmp[0], row)) cmp[0] = null;
            else if (Same(cmp[1], row)) cmp[1] = null;
            else if (cmp[0] == null) cmp[0] = Ticked(row);
            else cmp[1] = Ticked(row);
        }

        // Which runs of a build Compare takes: every run under its row has a box. By the build's line on the leaderboard, the runs ticked
        // there; none kept: those of the setup that was marked, as always. Not saved: the next start compares everything again.
        readonly Dictionary<string, HashSet<string>> ticks = new Dictionary<string, HashSet<string>>();
        // A run's box: whether it is in (without a pick: all that count in the build's number).
        bool IsTicked(BuildLine ln, string label) => ticks.TryGetValue(Series + ln.Line, out var on) ? on.Contains(label) : ln.Setups.SelectMany(Timed).Contains(label);
        void Tick(BuildLine ln, string label, bool on)
        {
            var usual = ln.Setups.SelectMany(Timed).ToHashSet(); var now = ticks.TryGetValue(Series + ln.Line, out var kept) ? kept : new HashSet<string>(usual);
            if (on) now.Add(label); else now.Remove(label);
            if (now.Count == 0 || now.SetEquals(usual)) ticks.Remove(Series + ln.Line); else ticks[Series + ln.Line] = now;   // (none left would compare nothing: all of them again)
            for (int i = 0; i < 2; i++) if (cmp[i]?.Line == ln.Line && cmp[i].Mode == Series) cmp[i] = Ticked(AllRows().FirstOrDefault(x => Same(x, cmp[i]))) ?? cmp[i];
            benchSig = null; ShowBench();
        }
        // A row as Compare takes it: with the ticked runs of its build alone.
        BoardRow Ticked(BoardRow row)
        {
            if (row == null || !ticks.TryGetValue(row.Mode + row.Line, out var on)) return row;
            var runs = (this.runs ?? new List<Row>()).Where(r => on.Contains(r.Label)).GroupBy(r => r.Label).Select(g => g.Last()).ToList(); if (runs.Count == 0) return row;
            var fps = runs.Select(r => r.Fps).ToList(); var lows = runs.Where(r => r.Low != null).Select(r => r.Low.Value).ToList(); var methods = runs.Select(r => r.Method).Distinct().ToList();
            return new BoardRow
            {
                Key = row.Key, Mode = row.Mode, Build = row.Build, Tools = row.Tools, Spin = row.Spin, Size = row.Size, Upscaler = row.Upscaler, Rank = row.Rank, Older = row.Older, Name = row.Name, Note = row.Note, Archived = row.Archived, Tip = row.Tip,
                Labels = string.Join("|", runs.Select(r => r.Label)), Picture = string.Join("|", runs.Select(r => r.Label).Where(Data.Index().ContainsKey).Reverse()), Runs = runs.Count, Method = methods.Count == 1 ? methods[0] : "mixed timers",
                Med = Data.OfRuns(fps), Fps = U.F(Data.OfRuns(fps), "0.0"), Low = lows.Count > 0 ? U.F(Data.OfRuns(lows), "0.0") : "-", Samples = fps.ToArray(), Noise = Data.Sd(fps) ?? typicalNoise, NoiseKnown = Data.Sd(fps) != null
            };
        }

        List<RunFrames> TestFrames(BoardRow row) => row == null ? new List<RunFrames>() : row.Labels.Split('|').Where(l => l != "" && !l.EndsWith("-warm")).Select(Data.FramesOf).Where(f => f != null).ToList();

        // Every number of A and B (the average of each one's runs), and B against A. real: whether their gap is more than the noise
        // (Verdict): a gap in it is not coloured.
        List<CmpRow> CompareRows(BoardRow a, BoardRow b, bool real)
        {
            var fa = TestFrames(a); var fb = TestFrames(b);
            // (as the leaderboard and the big numbers above take them: Data.OfRuns)
            Func<List<RunFrames>, Func<RunFrames, double?>, double?> mid = (runs, get) => { var v = runs.Select(get).Where(x => x != null).Select(x => x.Value).ToList(); return v.Count > 0 ? Data.OfRuns(v) : (double?)null; };
            Func<RunFrames, string, double?> st = (r, k) => r.Stats != null && r.Stats.TryGetValue(k, out var v) && v != null ? Convert.ToDouble(v, U.Inv) : (double?)null;
            var defs = new List<Tuple<string, Func<RunFrames, double?>, bool, string>> {
                Tuple.Create("median fps", (Func<RunFrames, double?>)(r => st(r, "fps_median")), true, "0.0"), Tuple.Create("average fps", (Func<RunFrames, double?>)(r => st(r, "fps_average")), true, "0.0"), Tuple.Create("1% low fps", (Func<RunFrames, double?>)(r => st(r, "fps_1pct_low")), true, "0.0"),
                Tuple.Create("0.1% low fps", (Func<RunFrames, double?>)(r => st(r, "fps_01pct_low")), true, "0.0"), Tuple.Create("slowest 1% average", (Func<RunFrames, double?>)(r => st(r, "fps_slowest_1pct")), true, "0.0"), Tuple.Create("99% frame ms", (Func<RunFrames, double?>)(r => st(r, "frametime_p99_ms")), false, "0"),
                Tuple.Create("stutters / run", (Func<RunFrames, double?>)(r => Frames.Stutters(r.Stats)), false, "0"), Tuple.Create("frames over 100 ms", (Func<RunFrames, double?>)(r => st(r, "frames_over_100ms")), false, "0"), Tuple.Create("CPU busy ms", (Func<RunFrames, double?>)(r => st(r, "cpu_busy_ms_median")), false, "0.0"),
                Tuple.Create("CPU total ms", (Func<RunFrames, double?>)(r => st(r, "cpu_total_ms")), false, "0"), Tuple.Create("game update ms", (Func<RunFrames, double?>)(r => st(r, "update_ms")), false, "0.0"), Tuple.Create("GPU busy ms", (Func<RunFrames, double?>)(r => st(r, "gpu_busy_ms_median")), false, "0.0"), Tuple.Create("game memory GB", (Func<RunFrames, double?>)(r => r.Ram / 1024), false, "0.0") };
            var rows = new List<CmpRow>();
            foreach (var d in defs)
            {
                var va = mid(fa, d.Item2); var vb = mid(fb, d.Item2);
                var o = new CmpRow { Name = d.Item1, A = va != null ? va.Value.ToString(d.Item4, U.Inv) : "-", B = vb != null ? vb.Value.ToString(d.Item4, U.Inv) : "-", Diff = "", DiffColor = Brush("#A39AB3") };
                if (va != null && vb != null && Math.Abs(va.Value) > 0.0001)
                {
                    double pc = 100 * (vb.Value - va.Value) / Math.Abs(va.Value); o.Diff = pc.ToString("+0;-0;0", U.Inv) + "%";
                    if (Math.Abs(pc) >= 2 && !(d.Item1.EndsWith(" fps") && !d.Item1.Contains("low") && !real)) o.DiffColor = Brush((pc > 0) == d.Item3 ? "#4FD1C5" : "#FF8A8A");
                }
                if (va != null || vb != null) rows.Add(o);
            }
            return rows;
        }

        static IEnumerable<double> NiceTicks(double lo, double hi, int want)
        {
            double span = Math.Max(hi - lo, 1e-9), raw = span / Math.Max(1, want);
            double mag = Math.Pow(10, Math.Floor(Math.Log10(raw))), step = mag;
            foreach (var m in new[] { 1, 2, 2.5, 5, 10 }) if (raw <= m * mag) { step = m * mag; break; }
            for (double t = Math.Ceiling(lo / step) * step; t <= hi + 1e-9; t += step) yield return t;
        }

        void ExportCompare()
        {
            var a = cmp[0]; var b = cmp[1]; if (a == null || b == null) return;
            win.Cursor = Cursors.Wait;
            // (every frame of both tests is read and the charts drawn in the background; the clipboard and the messages are the window's)
            Reads.Ask("the comparison to export", () => CompareExport.Export(CompareExport.Spec(a.Key, a.Mode, a.Labels), CompareExport.Spec(b.Key, b.Mode, b.Labels), Setups.ComparisonMismatch(a, b)), dir =>
            {
                win.Cursor = null; var page = dir == null ? null : System.IO.Path.Combine(dir, "Compare.md");
                if (page == null || !File.Exists(page)) { Msg("The comparison could not be exported.", "Export comparison"); return; }
                bool copied = true; try { Clipboard.SetText(U.Read(page)); } catch { copied = false; }   // (another program has it open)
                Os.Desktop.OpenFolder(dir);
                Msg($"Exported to {dir} (Compare.md and the charts as compare.png)" + (copied ? ", and copied: paste it into a chat or an AI." : ". It was not copied: another program is using the clipboard."), "Export comparison");
            }, ex => { win.Cursor = null; Msg("The comparison could not be exported:\n" + ex.Message, "Export comparison"); });
        }
    }
}
