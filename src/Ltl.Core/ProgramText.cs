using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    // The texts in a program (its settings' names, its messages), searched piece by piece. A build's program is a few hundred MB, and as one string
    // twice that: one question took nine times the size, and Windows wrote the Lab down as a memory leak (public issue 75).
    public sealed class ProgramText
    {
        // (no text the Lab looks for is near as long as Edge: what lies across the end of a piece is found whole in the next one)
        internal const int Piece = 1 << 20, Edge = 4096;
        readonly Func<Stream> open; readonly int piece;
        public ProgramText(string file) : this(() => new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.SequentialScan), Piece) { }
        public ProgramText(byte[] program) : this(() => new MemoryStream(program, false), Piece) { }
        internal ProgramText(Func<Stream> open, int piece) { this.open = open; this.piece = Math.Max(piece, 4 * Edge); }

        // look: a piece, and which of its places are its own (what starts outside of them is another piece's). False ends the reading.
        delegate bool Look(ReadOnlySpan<char> text, int from, int to);
        void Pieces(Look look)
        {
            var bytes = ArrayPool<byte>.Shared.Rent(piece); var text = ArrayPool<char>.Shared.Rent(piece);
            try
            {
                using var s = open(); int have = 0, from = 0;
                while (true)
                {
                    int got = s.ReadAtLeast(bytes.AsSpan(0, piece - have), piece - have, throwOnEndOfStream: false); bool last = got < piece - have;
                    Encoding.Latin1.GetChars(bytes.AsSpan(0, got), text.AsSpan(have)); have += got;
                    int to = last ? have : have - Edge; if (!look(text.AsSpan(0, have), from, to) || last) return;
                    // (the next piece begins one Edge before its own first place, for what a pattern asks of the letters in front)
                    int keep = 2 * Edge; text.AsSpan(have - keep, keep).CopyTo(text); have = keep; from = Edge;
                }
            }
            finally { ArrayPool<byte>.Shared.Return(bytes); ArrayPool<char>.Shared.Return(text); }
        }

        // Which of these words are in it, in one reading.
        public HashSet<string> Which(params string[] words)
        {
            var found = new HashSet<string>(); var left = words.Distinct().ToList();
            Pieces((text, from, to) => { for (int i = left.Count - 1; i >= 0; i--) if (text.IndexOf(left[i], StringComparison.Ordinal) >= 0) { found.Add(left[i]); left.RemoveAt(i); } return left.Count > 0; });
            return found;
        }
        public bool Has(string word) => Which(word).Count > 0;
        // Every place that fits a pattern, in order; most: no more than so many.
        public List<string> All(Regex pattern, int most = int.MaxValue)
        {
            var found = new List<string>();
            Pieces((text, from, to) =>
            {
                foreach (var m in pattern.EnumerateMatches(text)) { if (m.Index < from) continue; if (m.Index >= to) break; found.Add(text.Slice(m.Index, m.Length).ToString()); if (found.Count >= most) return false; }
                return true;
            });
            return found;
        }
        public string First(Regex pattern) => All(pattern, 1).FirstOrDefault();
        // How often each pattern fits, in one reading.
        public int[] Count(IList<Regex> patterns)
        {
            var n = new int[patterns.Count];
            Pieces((text, from, to) => { for (int i = 0; i < n.Length; i++) foreach (var m in patterns[i].EnumerateMatches(text)) if (m.Index >= to) break; else if (m.Index >= from) n[i]++; return true; });
            return n;
        }
    }
}
