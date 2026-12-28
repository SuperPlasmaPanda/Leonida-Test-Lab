#!/usr/bin/env python3
"""Good or bad, without anyone reading: a run of ours, or a route before it is flown, against how much normal play differs from itself.

  verdict.py <run>-watch.txt | <route> <normal play>-watch.txt <normal play>-watch.txt … [--cures WORDS]… [--before <older>-verdict.json] [--to <name>] [--early]
  verdict.py test

The last line printed, and the exit code: GOOD 0, BAD 1, CAN'T SAY 2. With --to also <name>-verdict.txt and <name>-verdict.json.
--cures: what the run was meant to cure, all words of it in one of the lines (`--cures "downtown too early"`); then GOOD is: that is cured, and
nothing is bad that was not bad in --before. Without it GOOD is: nothing is bad. A cure that no line knows, a place that was cut short: CAN'T SAY.

Each number of ours is taken against each recording of normal play, and in the same way each recording of normal play against the others: the
worst of those is what normal play does to itself. Bad is what is over that by more than a quarter and by more than LEAST.

--early, while the rest of a run still flies: only STOP and why, or GO ON (exit code 1 or 0). The places that are over by then are judged.

A route flown by nobody: only who is where and when. It can't see what the game makes of it: walls, fades, stiff arms, people who jump or
don't come at all, detail, light, crashes, fps. So BAD there is worth a look before any flight; GOOD only says that it may fly."""
import bisect, collections, gc, json, math, os, statistics, sys

import check, faults
from kept import kept

NEAR = {"person": 198.0, "animal": 198.0, "car": 400.0}   # (m; people are watched to 200)
CARS_TO = 280.0  # (m, in a route: how far the game draws each model isn't known there, at night some only to 300)
CALLED = {"person": "people", "animal": "animals", "car": "cars"}
LEAST = {"each second": 1.0, "times": 4, "m": 10.0, "s": 0.25, "%": 3.0}
WHERE = ("too early or too long", "missing", "where normal play has nobody", "missing, in every recording", "where no recording has anybody")
APART = 3.0      # (m: nearer than this it is the same one)
FEW = 10         # (fewer than so many: no middle is taken)
ANIMAL_TALL = 1.0


def load(path):
    """({place: faults.Zone}, whether it is a route)"""
    with open(path, encoding="utf-8") as f:
        text = f.read()
    if any(l.startswith("cam ") for l in text[:20000].splitlines()):
        return {z.name: z for z in faults.read(text.splitlines())}, False
    out = {z.name: z for z in check.zones(text) if z.cams}
    for z in out.values():
        for thing in z.things.values():
            if thing.kind == "person" and 0 < thing.route.tall < ANIMAL_TALL:
                thing.kind = "animal"
    return out, True


def seconds(zone, flown):
    """For each second: {sort: {square of 3 m: [(place, whether it is shown in the picture, whether the game keeps it unseen)]}}. flown: only who is really drawn counts as shown."""
    out = []
    for s in range(int(zone.cams[-1][0])):
        t, now = s + 0.5, {sort: collections.defaultdict(list) for sort in NEAR}
        for thing in zone.things.values():
            if thing.kind not in NEAR or not thing.looks or thing.looks[0].t > t or (thing.gone is not None and t >= thing.gone):
                continue
            l = thing.looks[bisect.bisect_right(thing.looks, t, key=lambda l: l.t) - 1]
            if l.z <= faults.HIDDEN or (l.seated and thing.kind != "car"):
                continue
            p = thing.at(t) or l[1:4]
            far, inside = zone.view(t, p)
            seen = inside and far <= (NEAR if flown else NEAR | {"car": CARS_TO})[thing.kind] and thing.there(l) and (not flown or (l.alpha > 100 and bool(faults.drawn_now(l))))
            now[thing.kind][p[0] // APART, p[1] // APART].append((p, seen, not l.visible))
        out.append(now)
    return out


def nearest(cells, p):
    """What stands nearest to p, not farther than APART; None: nobody."""
    best = (APART, None)
    for dx in (-1, 0, 1):
        for dy in (-1, 0, 1):
            for q in cells.get((p[0] // APART + dx, p[1] // APART + dy), ()):
                if (d := math.dist(p, q[0])) < best[0]:
                    best = (d, q)
    return best[1]


def beside(one, others):
    """{(what, sort): how many each second} of `one` against `others`, all from `seconds`: on the average, and against all of them together"""
    n, sums, k = min(map(len, [one, *others])), collections.Counter(), len(others)
    for a, *of in zip(one, *others):
        for sort in NEAR:
            for p, seen, _ in (q for cell in a[sort].values() for q in cell):
                if seen:
                    there = [nearest(b[sort], p) for b in of]
                    sums["where normal play has nobody", sort] += there.count(None) / k
                    sums["too early or too long", sort] += sum(q is not None and q[2] for q in there) / k
                    if k > 1 and not any(there):
                        sums["where no recording has anybody", sort] += 1
            for i, b in enumerate(of):
                for p, seen, _ in (q for cell in b[sort].values() for q in cell):
                    if seen and nearest(a[sort], p) is None:
                        sums["missing", sort] += 1 / k
                        if k > 1 and all(nearest(c[sort], p) for c in of if c is not b):
                            sums["missing, in every recording", sort] += 1 / k
    return {(what, sort): sums[what, sort] / max(n, 1) for what in WHERE[:3 if k == 1 else None] for sort in NEAR}


def alone(zone):
    """{(what, sort): (number or None, unit)} of what one flown recording says by itself"""
    found, moves = faults.judge(zone)
    out = {(what, ""): (sum(f[3] and faults.sort_of(f[4]) == what for f in found), "times")
           for what in ("stiff arms (A pose)", "glides without moving", "jumps", "two in one place", "drives with nobody in it", "walks or pedals on the spot", "pops into view", "falls", "lies on its side or roof", "vanishes at once")}
    for sort in NEAR:
        come = [m for m in moves if m[0].kind == sort and m[3] and m[4] == "comes" and faults.drawn_now(next(l for l in m[0].looks if l.t >= m[1]))]
        out["first seen, middle distance", sort] = (statistics.median(m[2] for m in come) if len(come) >= FEW else None, "m")
        slow = [m[6] for m in come if m[6]]
        out["fades in, middle", sort] = (statistics.median(slow) if len(slow) >= FEW else None, "s")
    late = whole = 0.0
    for thing in zone.things.values():
        for a, b in zip(thing.looks, thing.looks[1:]) if thing.kind == "car" else ():
            if a.level is not None and faults.drawn_now(a) and zone.view(a.t, a[1:4])[0] < 100:
                whole += b.t - a.t
                late += (b.t - a.t) * (a.level != a.level_wanted)
    out["detail not loaded yet", "car"] = (100 * late / whole if whole else None, "%")
    return out


def name(place, what, sort):
    return f"{place}: {what}" + (f", {CALLED[sort]}" if sort else "")


def itself(paths, place, flown):
    """({line: (least, most, unit)} of normal play against itself, what `seconds` has for each recording with this place, how long it is, {model: kind})"""
    zones = [z for z in (kept(p, place + ".zone", lambda: load(p)[0].get(place)) for p in paths) if z]
    if len(zones) < 2:
        return None
    spread, by = collections.defaultdict(list), [seconds(z, flown) for z in zones]
    for i, a in enumerate(by):
        others = by[:i] + by[i + 1:]
        # (each against each; and against all the others together, for which there have to be three)
        for of in [[b] for b in others] + [others] * (len(others) > 1):
            for (what, sort), v in beside(a, of).items():
                if len(of) == 1 or what in WHERE[3:]:
                    spread[name(place, what, sort), "each second"].append(v)
    for z in zones if flown else ():
        for (what, sort), (v, unit) in alone(z).items():
            spread[name(place, what, sort), unit] += [v] if v is not None else []
    kinds = {int(thing.model): thing.kind for z in zones for thing in z.things.values()}
    return {line: (min(v), max(v), unit) for (line, unit), v in spread.items() if len(v) >= 2}, by, min(z.cams[-1][0] for z in zones), kinds


def judged(ours, a_route, paths):
    """({line: {ours, normal: [least, most], unit, bad}}, [why a place can't be judged]); paths: recordings of normal play"""
    lines, cant = {}, []
    for place, zone in ours.items():
        its = kept(paths[0], f"{place}.{'route' if a_route else 'flown'}-{len(paths)}", lambda: itself(paths, place, not a_route), *paths[1:])
        if its is None:
            cant.append(f"{place}: fewer than two recordings of normal play have it")
            continue
        limits, by, whole, kinds = its
        if a_route:   # (it calls boats and aircraft cars)
            for thing in zone.things.values():
                thing.kind = kinds.get(int(thing.model), thing.kind) if thing.kind == "car" else thing.kind
        if zone.cams[-1][0] < whole - 1:
            cant.append(f"{place}: ends at {zone.cams[-1][0]:.0f} s of {whole:.0f}")
            continue
        mine = seconds(zone, not a_route)
        # (against as many together as normal play has beside itself: the more there are, the fewer spots all of them have)
        got = beside(mine, by)
        if len(by) > 2:
            fewer = [beside(mine, by[:i] + by[i + 1:]) for i in range(len(by))]
            got |= {key: statistics.mean(g[key] for g in fewer) for key in got if key[0] in WHERE[3:]}
        got |= {} if a_route else {key: v for key, (v, _) in alone(zone).items() if v is not None}
        for key, v in got.items():
            if (line := name(place, *key)) in limits:
                least, most, unit = limits[line]
                # (of somebody who walks on the spot one is too many; a distance or a time can be wrong both ways, the others only by being too much)
                lines[line] = {"ours": round(v, 2), "normal": [round(least, 2), round(most, 2)], "unit": unit,
                               "bad": bool(v > most + max(most / 4, 0.5 if "on the spot" in line else LEAST[unit]) or (unit in "ms" and v < least - max(least / 4, LEAST[unit])))}
    return lines, cant


def decide(lines, cant, cures=(), before=None):
    """(GOOD, BAD or CAN'T SAY, {cure: is it cured}, [what is bad and was not])"""
    bad = [l for l, v in lines.items() if v["bad"]]
    new = [l for l in bad if before is not None and not before.get(l, {}).get("bad", False)]
    cured = {}
    for cure in cures:
        its = [l for l in lines if all(w in l.lower() for w in cure.lower().split())]
        cured[cure] = None if not its else not any(lines[l]["bad"] for l in its)
    if any(v is False for v in cured.values()) or new or (bad and (not cures or before is None)):
        return "BAD", cured, new
    return "CAN'T SAY" if cant or not lines or None in cured.values() else "GOOD", cured, new


def text_of(word, lines, cant, cured, new, a_route):
    out = [f"{'NOT cured' if ok is False else 'cured' if ok else 'no such line'}: {cure}" for cure, ok in cured.items()]
    out += [f"NEW: {l}" for l in new] + [f"can't say, {c}" for c in cant]
    for line, v in sorted(lines.items(), key=lambda l: (not l[1]["bad"], l[0])):
        out.append(f"{'BAD ' if v['bad'] else 'ok  '} {line}: {v['ours']:g} ({v['unit']}), normal play {v['normal'][0]:g} to {v['normal'][1]:g}")
    if a_route:
        out.append("(a route, not flown: walls, fades, stiff arms, jumps, detail, crashes and fps can't be seen here)")
    return "\n".join([*out, word])


def stop(lines, cured, before):
    """Why the rest of a run isn't worth flying, or None: a cure that failed, or a fault that --before had not, over twice as much as normal play has and may have"""
    for cure, ok in cured.items():
        if ok is False:
            return f"not cured: {cure}"
    for line, v in lines.items():
        if v["bad"] and before is not None and not before.get(line, {}).get("bad", False) and v["ours"] > 2 * (v["normal"][1] + max(v["normal"][1] / 4, LEAST[v["unit"]])):
            return f"new: {line}: {v['ours']:g}, normal play up to {v['normal'][1]:g}"


def say(ours, a_route, paths, cures=(), before=None, to=None):
    """(the text, the word); paths: recordings of normal play; before: path of an older -verdict.json; to: writes <to>-verdict.txt and .json"""
    if before:
        with open(before, encoding="utf-8") as f:
            before = json.load(f)["lines"]
    lines, cant = judged(ours, a_route, paths)
    word, cured, new = decide(lines, cant, cures, before)
    text, why = text_of(word, lines, cant, cured, new, a_route), stop(lines, cured, before)
    if to:
        for end, what in ((".txt", text + "\n"), (".json", json.dumps({"verdict": word, "stop": why, "cured": cured, "new": new, "cant": cant, "route": a_route, "lines": lines}, indent=1))):
            with open(to + "-verdict" + end + ".part", "w", encoding="utf-8") as f:
                f.write(what)
            os.replace(to + "-verdict" + end + ".part", to + "-verdict" + end)
    return text, word, why


def main(args):
    paths, cures, o, early = [], [], {}, "--early" in args
    it = iter(a for a in args if a != "--early")
    for a in it:
        if a == "--cures":
            cures.append(next(it))
        elif a in ("--before", "--to"):
            o[a[2:]] = next(it)
        else:
            paths.append(a)
    if len(paths) < 3:
        sys.exit(__doc__)
    gc.disable()   # (as after.py)
    text, word, why = say(*load(paths[0]), paths[1:], cures, **o)
    if early:
        print(f"STOP {why}" if why else "GO ON")
        return 1 if why else 0
    print(text)
    return {"GOOD": 0, "BAD": 1}.get(word, 2)


def test():
    r = random.Random(1)
    with tempfile.TemporaryDirectory() as d:
        def run(name, whose, late=0, drop=0, walks=False, long=30):
            """Forty cars 20 to 100 m ahead that all recordings have, each beside where it was by a little, and people of whom some are kept unseen until 15 s"""
            text = f"zone a {whose}\n" + "".join(f"cam {t} 0 0 1 0 0 50\n" for t in range(long + 1))
            for i in range(40):
                kind, x, y = ("car" if i % 2 else "person"), (i % 8 - 4) * 4, 20 + i * 2
                text += f"new 0 {i} {kind} 7 0 - {i} 0\n" if i >= drop else ""
                for t in range(long + 1) if i >= drop else ():
                    seen = int(i % 4 or t >= 15 - late)
                    text += f"at {t} {i} {x + r.random() * 0.4} {y} 0 0 1 255 32 {seen} 50 {i % 2} 0 200 5 5 5 1 0 0 0 0 0\n"
            if walks:   # (stays where it is, both feet go 30 cm to and fro five times a second)
                text += "new 0 99 person 7 0 - 99 0\nat 0 99 0 15 0 0 1 255 32 1 50 0 0 200 5 5 5 1 0 0 0 0 0\n"
                text += "".join(f"pose {k / 5} 99 " + "0 " * 21 + f"{30 * (k % 2)} 0 0 {30 * (k % 2)} 0 0\n" for k in range(50))
            path = os.path.join(d, name + "-watch.txt")
            with open(path, "w") as f:
                f.write(text)
            return path
        normals = [run(f"n{k}", "game") for k in range(3)]
        judge_ = lambda path, **o: say(*load(path), normals, **o)
        for _ in "ab":   # (the second time from what was kept)
            assert judge_(run("same", "ours"))[1:] == ("GOOD", None)
        late = judge_(run("late", "ours", late=14), to=os.path.join(d, "late"))
        assert late[1] == "BAD" and [l for l in late[0].splitlines() if l.startswith("BAD ")] == ["BAD  a: too early or too long, people: 4.67 (each second), normal play 0 to 0"], late[0]
        o = {"before": os.path.join(d, "late-verdict.json"), "cures": ["a too early people"]}
        assert judge_(run("same", "ours"), **o)[1:] == ("GOOD", None)
        assert judge_(run("late", "ours", late=14), **o)[1:] == ("BAD", "not cured: a too early people")
        gone = judge_(run("gone", "ours", drop=8), **o)
        assert gone[1] == "BAD" and "cured: a too early people\nNEW: a: missing" in gone[0] and gone[2].startswith("new: a: missing"), gone
        assert "BAD  a: walks or pedals on the spot: 1 (times)" in judge_(run("spot", "ours", walks=True))[0]
        assert judge_(run("short", "ours", long=20))[1] == "CAN'T SAY" and judge_(run("same", "ours"), cures=["a nonsense"])[1] == "CAN'T SAY"
        # (a route: the same people, who come up out of the ground)
        route = "route a\nzone a 30\np 0 0 0 1 0 0\np 30 0 0 1 0 0\nown\n"
        for i in range(40):
            x, y = (i % 8 - 4) * 4 + 0.2, 20 + i * 2
            route += ("car 7 1 2 0\n" if i % 2 else "person 7\nwhole\n") + (f"k -7 {x} {y} -150 0 0 0\nk 14.9 {x} {y} -150 0 0 0\n" if not i % 4 else f"k -7 {x} {y} 0 0 0 0\n") + f"k 15 {x} {y} 0 0 0 0\nk 31 {x} {y} 0 0 0 0\n"
        for name_, text, word in ("good", route, "GOOD"), ("bad", route.replace("-150", "0"), "BAD"):
            with open(os.path.join(d, name_), "w") as f:
                f.write(text)
            assert (got := judge_(os.path.join(d, name_)))[1] == word, got[0]
    print("ok")


if __name__ == "__main__":
    if sys.argv[1:] == ["test"]:
        import random, tempfile
        test()
    else:
        sys.exit(main(sys.argv[1:]))
