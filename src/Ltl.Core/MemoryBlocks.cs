// The memory a program asked the system for while it was recorded, by the place in its code that asked: what WPR's VirtualAllocation
// profile shows on Windows, from the Linux recorder's memory calls (mmap, munmap, mprotect, mremap, brk). Memory counts from the moment
// it may be written; an address range that is only kept free (no rights) is not memory yet, as reserving is not committing on Windows.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ltl
{
    sealed class MemoryBlocks
    {
        public sealed class Place { public string Site; public long Taken, Given, Times; public long Held => Taken - Given; }
        struct Piece { public ulong At, End; public Place By; }   // (By null: kept free, not memory yet)

        readonly SortedList<ulong, Piece> pieces = new SortedList<ulong, Piece>();   // (never overlapping)
        readonly Dictionary<string, Place> places = new Dictionary<string, Place>();
        ulong heapEnd;
        public long Now { get; private set; }
        public long Most { get; private set; }
        public IEnumerable<Place> Places => places.Values.OrderByDescending(p => p.Held).ThenByDescending(p => p.Taken);

        // A new range at this address (whatever was there is gone): memory, or only kept free.
        public void Map(ulong at, ulong length, bool writable, string site) { Unmap(at, length); if (length > 0) Put(at, Pages(at + length), writable ? Of(site) : null, writable); }
        public void Unmap(ulong at, ulong length) { foreach (var p in Cut(at, Pages(at + length))) Give(p); }
        // The rights of a range change: a part kept free becomes memory, or memory is given back. Ranges not seen before are left alone (files, what was there earlier).
        public void Rights(ulong at, ulong length, bool writable, string site)
        {
            var place = writable ? Of(site) : null; bool counted = false;
            foreach (var p in Cut(at, Pages(at + length)))
                if (writable == (p.By != null)) Put(p.At, p.End, p.By, false);
                else if (writable) { Put(p.At, p.End, place, false); Take(place, p.End - p.At, !counted); counted = true; }
                else { Give(p); Put(p.At, p.End, null, false); }
        }
        public void Move(ulong from, ulong oldLength, ulong to, ulong newLength, string site)
        {
            var was = Cut(from, Pages(from + oldLength)); if (was.Count == 0) return; foreach (var p in was) Give(p); Map(to, newLength, was[0].By != null, site);
        }
        // The program's own heap ends here now (brk).
        public void Heap(ulong end, string site)
        {
            if (end == 0) return;
            if (heapEnd != 0 && end > heapEnd) Put(heapEnd, end, Of(site), true); else if (heapEnd > end) Unmap(end, heapEnd - end);
            heapEnd = end;
        }

        static ulong Pages(ulong end) => (end + 4095) & ~4095ul;
        Place Of(string site) { if (!places.TryGetValue(site, out var p)) places[site] = p = new Place { Site = site }; return p; }
        void Take(Place by, ulong bytes, bool asked) { by.Taken += (long)bytes; if (asked) by.Times++; Now += (long)bytes; Most = Math.Max(Most, Now); }
        void Give(Piece p) { if (p.By == null) return; p.By.Given += (long)(p.End - p.At); Now -= (long)(p.End - p.At); }
        void Put(ulong at, ulong end, Place by, bool taken) { if (end <= at) return; pieces[at] = new Piece { At = at, End = end, By = by }; if (taken) Take(by, end - at, true); }

        // The pieces inside a range, taken out; one that reaches over its edge is cut there and the rest stays.
        List<Piece> Cut(ulong at, ulong end)
        {
            var o = new List<Piece>(); int i = First(at);
            while (i < pieces.Count && pieces.Values[i].At < end)
            {
                var p = pieces.Values[i]; pieces.RemoveAt(i);
                if (p.At < at) { pieces[p.At] = new Piece { At = p.At, End = at, By = p.By }; i++; }
                if (p.End > end) pieces[end] = new Piece { At = end, End = p.End, By = p.By };
                o.Add(new Piece { At = Math.Max(p.At, at), End = Math.Min(p.End, end), By = p.By });
            }
            return o;
        }
        int First(ulong at) { int lo = 0, hi = pieces.Count; while (lo < hi) { int mid = (lo + hi) / 2; if (pieces.Values[mid].End <= at) lo = mid + 1; else hi = mid; } return lo; }
    }
}
