// The overlay's live recording (Results\Internal\live-presentmon.csv), kept small: a game played for a whole evening wrote gigabytes, of
// which the overlay only ever needs the last minute (LiveFrames.cs). At its limit the file begins anew with its first line, the
// columns' names, and its last rows; the overlay sees that it got shorter and reads it from the start.
using System;
using System.IO;

namespace Ltl
{
    sealed class LiveFile : Stream
    {
        public const int Limit = 32 << 20, Kept = 8 << 20;   // (Kept: a minute at 500 frames a second)
        readonly FileStream file; readonly int limit, kept;
        public LiveFile(string path, int limit = Limit, int kept = Kept) { file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete, 1); this.limit = limit; this.kept = kept; }

        public override void Write(byte[] bytes, int at, int count) { if (file.Length + count > limit) Shorten(); file.Write(bytes, at, count); }
        void Shorten()
        {
            // (PresentMon writes UTF-16 with its mark in front: two bytes a character)
            int width = Head(2) is { Length: 2 } m && m[0] == 0xFF && m[1] == 0xFE ? 2 : 1; int End(byte[] b) { for (int i = 0; i + width <= b.Length; i += width) if (b[i] == '\n' && (width == 1 || b[i + 1] == 0)) return i + width; return -1; }
            var head = Head(65536); int names = End(head); if (names < 0 || file.Length < names + kept) return;
            var last = Read((file.Length - kept) / width * width, kept + width); int row = End(last); if (row < 0) return;
            var all = new byte[names + last.Length - row]; Array.Copy(head, all, names); Array.Copy(last, row, all, names, last.Length - row);
            file.SetLength(0); file.Write(all, 0, all.Length);   // (in one piece: whoever reads between the two finds an empty file, never one without its names)
        }
        byte[] Head(int most) => Read(0, most);
        byte[] Read(long from, int most) { var b = new byte[Math.Min(most, file.Length - from)]; file.Position = from; file.ReadExactly(b); file.Position = file.Length; return b; }

        protected override void Dispose(bool all) { if (all) file.Dispose(); base.Dispose(all); }
        public override void Flush() => file.Flush();
        public override bool CanWrite => true; public override bool CanRead => false; public override bool CanSeek => false; public override long Length => file.Length;
        public override long Position { get => file.Length; set => throw new NotSupportedException(); }
        public override int Read(byte[] b, int o, int c) => throw new NotSupportedException(); public override long Seek(long o, SeekOrigin f) => throw new NotSupportedException(); public override void SetLength(long l) => throw new NotSupportedException();
    }
}
