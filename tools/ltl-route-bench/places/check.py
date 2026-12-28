#!/usr/bin/env python3
"""Reads a route before it is flown, without the game, and names the faults that are known to look wrong in it.

  check.py <route> [metres]    who (p12, c5, as the run's log counts them), the second, metres from the camera, what. Nearer than 100 m, if not said
  check.py test

The rules, each from a fault that was seen in the game:
- somebody of the game's simple kind (no `whole`) with no activity stands there with stiff arms, and one who has to walk slides (scene.rs, `stays`)
- a car that drives as the timing begins has to have driven before it
- a car that drives needs somebody at the wheel (`seat -1`), but for those nobody is ever seen in (`nobody`)
- nobody is somewhere else at once while they are in the picture; nobody stands in somebody else; no aircraft falls; nothing lies on its roof
- people and cars stand as high as those around them
- who is there for a second only was in the recording for one look; who has an activity near the camera, goes farther than 120 m and then waits under
  the ground comes back up out of it; more than the game holds is dropped"""
import math, os, re, statistics, sys

import faults, make, people

NEAR = 100.0
LEAD = 5.0       # (s before the timing that are in the picture; bench.rs, SHOWN)
FAST = 70.0      # (m/s: nobody goes faster)
WALKS = 1.0      # (m)
FLIES = 1        # (an activity's word for a bird on the wing)
ALIVE = 300.0    # (m: nearer than this they do what they do by themselves; scene.rs)
HIGH = 3.0       # (m over or under those around)
AROUND = 8.0


def most(name):
    """How many at once people.py puts into a place."""
    return {"cars": people.CARS_AT.get(name, people.MOST_CARS), "people": people.ALIVE_AT.get(name, people.MOST_ALIVE), "birds on the wing": people.MOST_BIRDS}


def zones(text):
    """[faults.Zone] with the route's own cars and people as if they had been watched."""
    lines = text.splitlines()
    begins = [i for i, l in enumerate(lines) if l.split()[:1] == ["zone"]]
    before = [t for _, t in make.things(lines[:begins[0]])]
    out, since = [], 0.0
    for z, (i, end) in enumerate(zip(begins, [*begins[1:], len(lines)])):
        part = lines[i:end]
        [(name, seconds, points)] = make.zones("\n".join(part))
        # (those of the first zone stand before it or in it; a zone without `own` goes on with those of the one before)
        if any(l.split()[:1] == ["own"] for l in part) or z == 0:
            found, since = [*(before if z == 0 else []), *(t for _, t in make.things(part))], 0.0
        zone = faults.Zone(name, "ours")
        steps = [-LEAD + 0.1 * k for k in range(int((seconds + LEAD) * 10) + 1)]
        for t in steps if points else []:
            a, b = next(((a, b) for a, b in zip(points, points[1:]) if t <= b[0]), points[-2:]) if len(points) > 1 else (points[0], points[0])
            k = min(max((t - a[0]) / (b[0] - a[0]), 0.0), 1.0) if b[0] > a[0] else 0.0
            zone.cams.append((t, *(a[n] + (b[n] - a[n]) * k for n in range(1, 6)), 50.0))
        zone.steps = steps
        for n, t in enumerate(found):
            thing = faults.Thing(n, t.kind, t.what[0], "0", f"{t.kind[0]}{n + 1}", t.keys[0][0] - since)
            thing.route, driven = t, any(int(s[0]) == -1 for s in t.seats) or t.nobody
            thing.looks = [faults.Look(k[0] - since, *k[1:4], k[6], math.cos(k[4]) * math.cos(k[5]), 255, 1, 1, None, float(driven), 0) for k in t.keys]
            zone.things[n] = thing
        since += seconds
        out.append(zone)
    return out


def does_at(t, second):
    now = [d for d in t.does if d[0] <= second]
    return now[-1][1] if now else 0


def stays_shown(looks):
    """[(from, to)] in which it is not under the ground"""
    return faults.spells(looks, lambda l: l.z > faults.HIDDEN, looks[-1].t)


def check(zone, near=NEAR):
    """[(thing, second, metres or None, what)]"""
    out, start, end = [], zone.steps[0], zone.steps[-1]

    def closest(thing, a, b):
        """(second, metres) in the picture between a and b; None: never within `near` there."""
        if not zone.cams:
            return max(a, start), None   # (the camera is the player's: every one counts)
        seen = [(far, t) for t in zone.steps[::2] if a <= t <= b and (p := thing.at(t)) for far, inside in [zone.view(t, p)] if inside and far <= near]
        return (min(seen)[1], min(seen)[0]) if seen else None

    def add(thing, what, a=start, b=end):
        if at := closest(thing, a, b):
            out.append((thing, *at, what))

    for thing in zone.things.values():
        t, looks = thing.route, thing.looks
        shown = [(a, b) for a, b in zip(looks, looks[1:]) if a.t < end and b.t > start and a.z > faults.HIDDEN and b.z > faults.HIDDEN]
        moves = [(a, b, math.dist(a[1:4], b[1:4])) for a, b in shown]
        for a, b, far in moves:
            if far > 1 and far > FAST * (b.t - a.t):
                add(thing, f"is {far:.0f} m farther at once", a.t - 0.2, b.t + 0.2)
        for a, b in stays_shown(looks):
            if a > start and b < end and b - a < (1 if t.kind == "car" or does_at(t, a) else 2):
                add(thing, f"is there for {b - a:.1f} s only", a, b)
        if t.kind == "person":
            flies = any(d[1] == FLIES for d in t.does)
            if t.whole and not t.stays and not flies and any(d[1] for d in t.does) and zone.cams:
                was = False
                for a, b in stays_shown(looks):
                    far = [zone.view(s, p)[0] for s in zone.steps[::5] if a <= s < b and (p := thing.at(s))]
                    was = was or min(far, default=1e9) < ALIVE
                    if was and far and far[-1] > ALIVE and b < end:
                        out.append((thing, b, far[-1], "may come up out of the ground again"))
                        break
            # (who is at their activity in a bus goes where it goes; scene.rs, `rides`)
            if not t.whole and not flies and not (t.stays and people.carried(t)):
                steps = [(a, b) for a, b, far in moves if b.t > a.t and 0.3 < far / (b.t - a.t) < FAST]
                # (a step or two on the spot, or a change of place, is no walk)
                walks = steps[0] if steps and math.dist(steps[0][0][1:4], steps[-1][1][1:4]) > WALKS else None
                idle = [(max(a.t, start), min(b.t, end)) for a, b in shown if not t.stays and does_at(t, a.t) == 0]
                if walks:
                    add(thing, "of the simple kind has to walk", walks[0].t, end)
                elif idle:
                    add(thing, "of the simple kind has nothing to do", idle[0][0], idle[-1][1])
        else:
            speed = lambda a, b: math.dist(a, b) / 0.5 if a and b else 0.0
            before, after = (thing.at(-0.7), thing.at(-0.2)), (thing.at(0.1), thing.at(0.6))
            if looks[0].t <= -0.7 and speed(*after) > 2 and speed(*before) < 0.2:
                add(thing, "stands still until the timing begins", start, 1.0)
    # (falls, on its roof, with nobody in it, two in one place: as in a run that was watched)
    if zone.cams:
        for thing, t, far, inside, what, long in faults.judge(zone)[0]:
            if inside and far <= near and not what.startswith(("appears", "vanishes", "jumps", "glides", "stiff")):
                out.append((thing, t, far, what))
    # (as high as those around, at a few moments)
    for t in zone.steps[:: 50]:
        there = [(thing, p) for thing in zone.things.values() if thing.route.whole is not None and (p := thing.at(t)) and not any(d[1] == FLIES for d in thing.route.does)]
        still = [(thing, p) for thing, p in there if (q := thing.at(t + 0.5)) and math.dist(p, q) < 3]
        for thing, p in still:
            around = [q[2] for other, q in still if other is not thing and math.dist(p[:2], q[:2]) < AROUND]
            if len(around) >= 3 and all(abs(p[2] - h) > HIGH for h in around) and not any(o[0] is thing and "around" in o[3] for o in out):
                add(thing, f"is {p[2] - statistics.median(around):+.0f} m from the height of those around", t - 0.1, t + 0.5)
    return sorted(out, key=lambda f: (f[1], f[0].n))


def report(text, near=NEAR):
    out = []
    for zone in zones(text):
        found = check(zone, near)
        many = {"cars": 0, "people": 0, "birds on the wing": 0}
        for t in zone.steps[::10]:
            now = {"cars": 0, "people": 0, "birds on the wing": 0}
            for thing in zone.things.values():
                if thing.at(t):
                    now["cars" if thing.kind == "car" else "birds on the wing" if does_at(thing.route, t) == FLIES else "people"] += 1
            many = {k: max(v, now[k]) for k, v in many.items()}
        kinds = {f"{k} at once, people.py puts {top} there at most": v for k, v in many.items() if v > (top := most(zone.name)[k])}
        for f in found:
            what = faults.sort_of(f[3]) if not f[3].startswith("is ") else "there for a moment only" if "only" in f[3] else "farther at once" if "farther" in f[3] else "not as high as those around"
            kinds[what] = kinds.get(what, 0) + 1
        out.append(f"== {zone.name}: {len(zone.things)} cars and people, {len(found)} faults" + "".join(f"\n  {n:4} {what}" for what, n in sorted(kinds.items(), key=lambda k: -k[1])))
        out += [f"    {t:6.1f} s  {'' if far is None else f'{far:3.0f} m'}  {thing.name:6} {what}" for thing, t, far, what in found]
    return "\n".join(out)


def test():
    key = lambda t, x, y, z=0: f"k {t} {x} {y} {z} 0 0 0\n"
    here = lambda x, y, z=0: key(-7, x, y, z) + key(20, x, y, z)
    text = "route a\nzone a 20\np 0 0 0 1 0 0\np 20 0 1 1 0 0\nown\n"
    text += "person 5\n" + here(0, 20)                                                # p1 nothing to do
    text += "person 5\nstays\ndoes -7 77 1 20 0 0\n" + here(2, 20)
    text += "person 5\n" + key(-7, 4, 20) + key(20, 4, 60)                            # p3 has to walk
    text += "person 5\nstays\ndoes -7 77 1 20 0 0\n" + key(-7, 5, 30) + key(4, 5, 30) + key(4.2, 5, 30.5) + key(20, 5, 30.5)   # a step on the spot
    text += "person 5\nwhole\n" + key(-7, 6, 20) + key(5, 6, 20) + key(5.2, 6, 40) + key(20, 6, 40)   # p5 at once 20 m farther
    text += "car 6 1 2 0\nseat -1 5 0\n" + key(-7, -5, 30) + key(0, -5, 30) + key(9, -5, 90)            # c6 stands until 0
    text += "car 6 1 2 0\n" + key(-7, -9, 30) + key(20, -9, 130)                      # c7 nobody drives
    text += "".join("person 5\nwhole\n" + here(-3 - i, 40) for i in range(3)) + "person 5\nwhole\n" + here(-4, 42, 8)     # p11 hangs
    [zone] = zones(text)
    got = {(f[0].name, faults.sort_of(f[3]).split(" m ")[0]) for f in check(zone)}
    want = {("p1", "of the simple kind has nothing to do"), ("p3", "of the simple kind has to walk"), ("p5", "is 20"), ("c6", "stands still until the timing begins"),
            ("c7", "drives with nobody in it"), ("p11", "is +8")}
    assert got == want, got ^ want
    assert "1 of the simple kind has nothing to do" in report(text)
    # what is written here and in the flight itself has to be the same
    with open(os.path.join(make.HERE, "..", "src", "scene.rs"), encoding="utf-8") as f:
        rust = f.read()
    const = lambda name: float(re.search(rf"const {name}: \w+ = (-?[\d.]+)", rust)[1])
    assert const("ALIVE") == ALIVE, "ALIVE is another one in scene.rs"
    assert const("OWN") == people.MOST_HERE, "MOST_HERE is not OWN of scene.rs"
    assert people.HIDDEN < const("HIDDEN"), "who waits has to be deeper than HIDDEN of scene.rs"
    print("ok")


if __name__ == "__main__":
    if sys.argv[1:] == ["test"]:
        test()
    elif len(sys.argv) in (2, 3):
        with open(sys.argv[1], encoding="utf-8") as f:
            print(report(f.read(), *map(float, sys.argv[2:])))
    else:
        sys.exit(__doc__)
