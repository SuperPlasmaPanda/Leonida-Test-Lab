#!/usr/bin/env python3
"""Everything the game keeps about the people and vehicles of a run, beside normal play: which values differ, the clearest first.

  full.py <ours>-watch.txt <normal play>-watch.txt [how many]
  full.py test

A route with `watch full` writes <run>-route-full.bin beside the watch file (full.hpp, src/scene/watch.rs). Ours are set beside the game's own of
the same sort and model. A byte counts by how much more often it differs between one of ours and one of the game's than between two of the same
side: 1.00 is always one value in ours and another in normal play; places, clocks and addresses, different in everybody, come out near 0.

A line: the difference; how many of ours and of the game's own; where: `itself` or `part 61h`, `+1A0h` in it, `> +20h` in what it points to there;
the four bytes there as most of ours and most of the game's own have them."""
import collections, os, struct, sys

import faults

FIRST = {0x90: "+90h how far it has faded in", 0x94: "+94h its fade marks, +96h detail type", 0x88: "+88h how far it is drawn", 0xC0: "+C0h its kind, +C2h the kind to be"}
CORE, HAS = 0x2000, 0x2001   # (a person's core part, and which parts they have: per part a u16, FFFF is none; full.hpp)
HEAP = b"\xEEheap\xEE\xEE\xEE"
LEAST = 3       # (of each side with that model)
SHOWS = 0.35    # (less than this is not told)


def read(path):
    """[(zone, second, people?, id, {(part, pointer's place or None): bytes})]"""
    out = []
    with open(path, "rb") as f:
        zone = None
        while tag := f.read(4):
            if tag == b"ZONE":
                zone = f.read(struct.unpack("<I", f.read(4))[0]).decode()
                continue
            if tag != b"LOOK":
                raise ValueError(f"{path}: not at a look at {f.tell() - 4}")
            t, people, n, base, size, known = struct.unpack("<fIQQQQ", f.read(40))
            data, at = f.read(n), 0
            if not known and people:   # (each moment is two looks: people, vehicles)
                print(f"{zone} {t:.0f} s: this game's parts are not known, only the things themselves are compared")
            while at < n:
                who, at, pieces = struct.unpack_from("<QQ", data, at), at + 32, {}
                while True:
                    part, where, long = struct.unpack_from("<III", data, at)
                    at += 12
                    if part == where == 0xFFFFFFFF and long == 0:
                        break
                    small = () if where != 0xFFFFFFFF else (0x88, 0x90, 0xC0, 0xE8) if part == 0 else (0x28,) if part == CORE else ()
                    if part == HAS:
                        pieces[HAS] = {i for i in range(long // 2) if data[at + 2 * i:at + 2 * i + 2] != b"\xFF\xFF"}
                        at += long
                        continue
                    pieces[part, None if where == 0xFFFFFFFF else where] = plain(data[at:at + long], base, size, small)
                    at += long
                out.append((zone, t, bool(people), who, pieces))
    return out


def plain(piece, base, size, small=()):
    """Addresses of the heap are all one, those in the game are counted from its start; `small`: where small values stand side by side that can look like one."""
    words = list(struct.unpack(f"<{len(piece) // 8}Q", piece[:len(piece) // 8 * 8]))
    out = [HEAP if 0x100000000 <= w < 0x7FF000000000 and not w & 3 and not base <= w < base + size else struct.pack("<Q", w - base + (1 << 60)) if base <= w < base + size else struct.pack("<Q", w) for w in words]
    out = b"".join(out) + piece[len(out) * 8:]
    for at in small:
        out = out[:at] + piece[at:at + 8] + out[at + 8:]
    return out


def things(path, watched=None):
    """{(kind, model): [pieces]}, with what the watch file knows of them (watched: its zones, if they are read already)"""
    of, zones = collections.defaultdict(list), {}
    if watched is None:
        with open(path, encoding="utf-8") as f:
            watched = faults.read(f)
    for z in watched:
        zones[z.name] = z
        for thing in z.things.values():
            of[z.name, thing.id].append(thing)
    out = collections.defaultdict(list)
    for zone, t, people, who, pieces in read(path.removesuffix("watch.txt") + "full.bin"):
        thing = next((x for x in of[zone, who] if x.born <= t + 0.1 and (x.gone is None or x.gone >= t)), None)
        if thing and thing.kind != "player" and (l := next((l for l in reversed(thing.looks) if l.t <= t + 0.1), None)) and thing.there(l):
            if people and (grows := faults.growth(zones[zone], thing)):
                pieces["grows"] = (zones[zone].view(grows[0].t, grows[0][1:4])[0], grows[1])
            out[thing.kind, thing.model].append(pieces)
    return out


def alike(a, b, same):
    """How often two of these are of one value."""
    n, m = sum(a.values()), sum(b.values())
    if same:
        return sum(k * (k - 1) for k in a.values()) / (n * (n - 1))
    return sum(k * b[v] for v, k in a.items()) / (n * m)


def columns(x, y):
    """(offset, those bytes of x, those bytes of y) for every offset at which not all are the same"""
    n, every = min(map(len, x + y)), [*{*x, *y}]
    first, differs = int.from_bytes(every[0][:n], "little"), 0
    for v in every[1:]:
        differs |= first ^ int.from_bytes(v[:n], "little")
    x, y = b"".join(v[:n] for v in x), b"".join(v[:n] for v in y)
    return [(i, x[i::n], y[i::n]) for i, d in enumerate(differs.to_bytes(n, "little")) if d]


def compare(ours, normal):
    """{(kind, part, pointer's place, offset): (difference, ours, normal, Counter, Counter)} by words, over all models both sides have"""
    found = collections.defaultdict(lambda: [0.0, 0, 0, collections.Counter(), collections.Counter()])
    for key in ours.keys() & normal.keys():
        a, b = ours[key], normal[key]
        if len(a) < LEAST or len(b) < LEAST:
            continue
        for piece in {p for t in a + b for p in t if isinstance(p, tuple)}:
            x, y = [t[piece] for t in a if piece in t], [t[piece] for t in b if piece in t]
            # (a part only one side has is a difference too)
            has = abs(len(x) / len(a) - len(y) / len(b))
            if has > SHOWS and piece[1] is None:
                e = found[key[0], *piece, None]
                w = min(len(a), len(b))
                e[0] += has * w
                e[1] += w
                e[3].update({"has it": len(x), "has not": len(a) - len(x)})
                e[4].update({"has it": len(y), "has not": len(b) - len(y)})
            if len(x) < LEAST or len(y) < LEAST:
                continue
            words = {}
            for i, p, q in columns(x, y):
                p, q = collections.Counter(p), collections.Counter(q)
                d = (alike(p, p, True) + alike(q, q, True)) / 2 - alike(p, q, False)
                if d > words.get(i // 4, 0):
                    words[i // 4] = d
            w = min(len(x), len(y))
            for i, d in words.items():
                e = found[key[0], *piece, 4 * i]
                e[0] += d * w
                e[1] += w
                e[3].update(v[4 * i:4 * i + 4] for v in x)
                e[4].update(v[4 * i:4 * i + 4] for v in y)
    return found


def told(values, most=3):
    def word(v):
        if isinstance(v, str):
            return v
        if len(v) < 4:
            return v.hex()
        if v in (HEAP[:4], HEAP[4:]):
            return "an address"
        n, f = struct.unpack("<I", v)[0], struct.unpack("<f", v)[0]
        return f"{n:X}h" + (f" ({f:.4g})" if 1e-4 < abs(f) < 1e7 else "")
    n = sum(values.values())
    return ", ".join(f"{word(v)} {100 * k / n:.0f}%" for v, k in sorted(values.items(), key=lambda i: (-i[1], i[0]))[:most])


def report(ours, normal, most=150):
    all_of = lambda side, kind: sum(len(v) for k, v in side.items() if k[0] == kind)
    paired = collections.Counter()
    for key in ours.keys() & normal.keys():
        if len(ours[key]) >= LEAST and len(normal[key]) >= LEAST:
            paired[key[0]] += min(len(ours[key]), len(normal[key]))
    text = []
    found = compare(ours, normal)
    both = [k for k in ours.keys() & normal.keys() if len(ours[k]) >= LEAST and len(normal[k]) >= LEAST]
    for kind in sorted(paired):
        rows = [(e[0] / paired[kind], e[1], k, e) for k, e in found.items() if k[0] == kind and e[0] / paired[kind] >= SHOWS]
        # (a tie goes by the place, so that the same files give the same text)
        rows.sort(key=lambda r: (-round(r[0], 9), [-1 if x is None else x for x in r[2][1:]]))
        text.append(f"== {kind}: {all_of(ours, kind)} of ours, {all_of(normal, kind)} of the game's own, {paired[kind]} of a model both have; {len(rows)} values differ")
        # (what decides how somebody comes is told also when it is the same)
        for at, what in FIRST.items():
            has = [collections.Counter(t[0, None][at:at + 4] for k in both if k[0] == kind for t in side[k] if len(t.get((0, None), b"")) >= at + 4) for side in (ours, normal)]
            if all(has):
                text.append(f"  {what}: ours: {told(has[0])} | normal play: {told(has[1])}")
        if kind in faults.PEOPLE:
            # (only those with 7, 16, 22 or 26 in the core's +2Ah fade in by a draw distance that grows; determinism/for-the-code.md, AA. Read in the code, not tried)
            for what, get in (("+E8h population type", lambda t: struct.unpack_from("<I", t[0, None], 0xE8)[0] >> 18 & 15), ("core part's +2Ah", lambda t: t[CORE, None][0x2A])):
                has = [collections.Counter() for _ in "ab"]
                for side, of in zip((ours, normal), has):
                    for t in (t for k in both if k[0] == kind for t in side[k]):
                        try:
                            of[str(get(t))] += 1
                        except (KeyError, IndexError, struct.error):
                            of["not read"] += 1
                text.append(f"  {what}: ours: {told(has[0], 6)} | normal play: {told(has[1], 6)}")
            # (whose draw distance grows as they come, by that byte; those who were there from the beginning are not told)
            for side, whose in (ours, "ours"), (normal, "normal play"):
                by = collections.defaultdict(list)
                for t in (t for k, v in side.items() if k[0] == kind for t in v if "grows" in t and (CORE, None) in t):
                    by[t[CORE, None][0x2A]].append(t["grows"])
                for byte, those in sorted(by.items()):
                    still = sorted(far for far, speed in those if not speed)
                    text.append(f"  +2Ah is {byte}, {whose}: draw distance grows for {len(those) - len(still)} of {len(those)}" + (f"; the others came {still[0]:.0f} to {still[-1]:.0f} m away, middle {still[len(still) // 2]:.0f} m" if still else ""))
            # (which parts somebody has, by the kind the game says they are: 1Ah and 40h are those that simple ones lack)
            for side, whose in (ours, "ours"), (normal, "normal play"):
                by = collections.defaultdict(list)
                for t in (t for k, v in side.items() if k[0] == kind for t in v if HAS in t and len(t[0, None]) >= 0xC2):
                    by[struct.unpack_from("<H", t[0, None], 0xC0)[0]].append(t[HAS])
                for is_now, sets in sorted(by.items()):
                    some = {i: sum(i in s for s in sets) for i in set().union(*sets)}
                    text.append(f"  parts, {whose}, kind {is_now} ({len(sets)}): 1Ah {some.get(0x1A, 0)}, 40h {some.get(0x40, 0)}; all have " + " ".join(f"{i:X}" for i in sorted(some) if some[i] == len(sets))
                                + "; some have " + " ".join(f"{i:X}:{some[i]}" for i in sorted(some) if some[i] < len(sets)))
        for d, _, (_, part, where, at), e in rows[:most]:
            name = ("itself" if part == 0 else f"part {part:X}h") + ("" if where is None else f" +{where:X}h >") + ("" if at is None else f" +{at:X}h")
            text.append(f"  {d:.2f}  {name:28} ours: {told(e[3])} | normal play: {told(e[4])}")
    return "\n".join(text) or "nobody of the same model on both sides"


def test():
    import random, tempfile
    r = random.Random(1)

    def side(path, whose, flag, drawn, n):
        looks, text = b"", f"zone beach {whose}\ncam 0 0 0 0 0 0 50\ncam 9 0 0 0 0 0 50\n"
        for i in range(n):
            itself = struct.pack("<QIfQI4x", 0x7FF600000000 + 0x500, flag, r.random(), 0x20000000000 + i * 64, i).ljust(0x94, b"\0") + bytes([0x80 if whose == "ours" else 0]) + bytes(0x53) + struct.pack("<I", (7 if whose == "game" else 6) << 18 | 3)
            part = struct.pack("<Q", r.getrandbits(64) | 1)
            pieces = [(0, 0xFFFFFFFF, itself), (HAS, 0xFFFFFFFF, struct.pack("<3H", 5, 0xFFFF, i if whose == "game" else 0xFFFF)), (CORE, 0xFFFFFFFF, bytes(0x2A) + bytes([16 if whose == "game" else 4]) + bytes(5)), (0, 16, struct.pack("<II", drawn[i % len(drawn)], 5))] + ([(0x61, 0xFFFFFFFF, part)] if whose == "game" else [])
            looks += struct.pack("<QQ16x", i + 1, 0) + b"".join(struct.pack("<III", p, w, len(b)) + b for p, w, b in pieces) + struct.pack("<III", 0xFFFFFFFF, 0xFFFFFFFF, 0)
            text += f"new 1 {i} {'person' if i % 4 else 'animal'} 7 0 - {i + 1} 0\n" + "".join(f"at {1 + k / 10} {i} 0 9 0 0 1 255 0 1 50 0 0 {50 + 2 * k * (whose == 'game')} 5 5 5\n" for k in range(9))
        open(path + "-route-watch.txt", "w").write(text)
        open(path + "-route-full.bin", "wb").write(b"ZONE" + struct.pack("<I", 5) + b"beach" + b"LOOK" + struct.pack("<fIQQQQ", 8, 1, len(looks), 0x7FF600000000, 0x1000, 1) + looks)
        return things(path + "-route-watch.txt")

    with tempfile.TemporaryDirectory() as d:
        found = report(side(os.path.join(d, "a"), "ours", 0x42000, [1, 1, 1, 9], 20), side(os.path.join(d, "b"), "game", 0x2000, [1, 9, 1, 1], 24))
    assert "+2Ah is 4, ours: draw distance grows for 0 of 15; the others came 9 to 9 m away, middle 9 m" in found and "+2Ah is 16, normal play: draw distance grows for 18 of 18\n" in found, found
    assert "its fade marks, +96h detail type: ours: 80h 100% | normal play: 0h 100%" in found and "type: ours: 6 100% | normal play: 7 100%" in found and "+2Ah: ours: 4 100% | normal play: 16 100%" in found and "kind 0 (15): 1Ah 0, 40h 0; all have 0; some have \n" in found and "all have 0 2;" in found, found
    rows = [l.split("ours:")[0].split() for l in found.splitlines()[1:] if not l.startswith("  +") and "+94h " not in l and "+E8h " not in l and "+2Ah" not in l and "  parts, " not in l and "part 2000h" not in l and not l.startswith("==")]
    # (two kinds: people and animals)
    assert rows[:2] == rows[2:], found
    rows = rows[:2]
    assert [row[1:] for row in rows] == [["itself", "+8h"], ["part", "61h"]] or [row[1:] for row in rows] == [["part", "61h"], ["itself", "+8h"]], found
    assert all(row[0] == "1.00" for row in rows) and "42000h 100%" in found and "ours: has not 100%" in found and "normal play: has it 100%" in found, found
    print("ok")


if __name__ == "__main__":
    if sys.argv[1:] == ["test"]:
        test()
    elif len(sys.argv) in (3, 4):
        print(report(things(sys.argv[1]), things(sys.argv[2]), *map(int, sys.argv[3:])))
    else:
        sys.exit(__doc__)
