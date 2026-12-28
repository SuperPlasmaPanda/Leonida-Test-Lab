#!/usr/bin/env python3
"""What is wrong with the people and vehicles of a run, and what is different from normal play.

  faults.py <run>-route-watch.txt [<normal play>-route-watch.txt]
  faults.py test

A route with the word `watch` writes the file (src/scene/watch.rs), in ours and with `traffic record` in the game's own. Both are judged by the
same rules: what the game's own do too is no fault of ours. Each fault: who (p12, c5: the number in the route's log; #40: one of the game's own,
the number in the file), the second of the zone (below 0: before it is timed), metres from the camera, what."""
import bisect, collections, math, statistics, sys

STIFF = 3          # (cm: no limb is farther than this from the pose the body was built in: arms held off, legs apart)
STIFF_TO = 100.0   # (m: farther out only those of riders are read; watch.rs)
LONG = 0.25        # (s: shorter than this nobody sees it)
DRIVEN = 50.0      # (m: farther out most cars of normal play drive with nobody in them too; watch-normal-1)
HIDDEN = -100.0    # (m: one of ours that waits under the ground is nobody; scene.rs)
WIDE = 16 / 9      # (the picture)
SEEN = 128         # (of 255: who comes or goes with more than this at once pops)
EDGE = 0.9         # (of how far is looked: who comes in farther out was there before)
REACH = {"person": 200.0, "animal": 200.0, "car": 600.0}
FAR = 1500.0
LEGS = 60          # (cm a second, both feet, beside a body that stays where it is: walks or pedals on the spot; most of normal play stay below 20)
AIRCRAFT = ("helicopter", "plane")
KINDS = {1: "full", 3: "far crowd", 5: "simple", 6: "full", 9: "simple"}   # (the game's own, +C0h: people 1, 3, 5, cars 6, 9)
PEOPLE = ("person", "animal", "player")
Look = collections.namedtuple("Look", "t x y z heading up alpha fade visible stiff seated does drawn detail kind wanted ready made population level level_wanted judged", defaults=(None,) * 10)


def kind_of(look):
    return KINDS.get(look.kind, f"kind {look.kind:.0f}")


def at_once(look):
    """The game has marked it to be shown at once, without fading in."""
    return int(look.fade) & 0x80


def drawn_now(look):
    """The game really draws it: neither out of the picture nor behind a wall (2283440 takes the mark from who isn't)."""
    return int(look.fade) & 0x20


def coming(look):
    """The game has marked it to fade in (the first files have 1 for the mark)."""
    return int(look.fade) & 0x41


class Thing:
    def __init__(self, n, kind, model, outfit, own, t, id=None):
        self.n, self.kind, self.model, self.outfit, self.born, self.gone = n, "player" if own == "player" else kind, model, outfit, t, None
        self.name = own if own != "-" else f"#{n}"
        self.looks, self.poses, self.id, self.steps = [], [], id, None

    def there(self, look):
        return look.visible and look.alpha > 0 and look.z > HIDDEN

    def at(self, t):
        """Where it is at t, between two lines on a straight way; None: not there."""
        i = bisect.bisect_right(self.looks, t, key=lambda l: l.t) - 1
        if i < 0 or (self.gone is not None and t >= self.gone) or not self.there(self.looks[i]):
            return None
        a, b = self.looks[i], self.looks[min(i + 1, len(self.looks) - 1)]
        k = (t - a.t) / (b.t - a.t) if b.t > a.t else 0
        return tuple(p + (q - p) * k for p, q in zip(a[1:4], b[1:4])) if self.there(b) else a[1:4]


class Zone:
    def __init__(self, name, whose):
        self.name, self.whose, self.things, self.cams = name, whose, {}, []

    def view(self, t, p):
        """(metres from the camera, whether it is in the picture; what stands before it is not known)"""
        return self.on_film(t, p)[:2]

    def on_film(self, t, p):
        """(metres, whether it is in the picture, how far from its left and from its top: 0 to 1)"""
        i = min(max(bisect.bisect_right(self.cams, t, key=lambda c: c[0]) - 1, 0), len(self.cams) - 1)
        _, x, y, z, pitch, yaw, fov = self.cams[i]
        d = (p[0] - x, p[1] - y, p[2] - z)
        pitch, yaw = math.radians(pitch), math.radians(yaw)
        ahead = (-math.sin(yaw) * math.cos(pitch), math.cos(yaw) * math.cos(pitch), math.sin(pitch))
        right = (math.cos(yaw), math.sin(yaw), 0.0)
        up = (math.sin(yaw) * math.sin(pitch), -math.cos(yaw) * math.sin(pitch), math.cos(pitch))
        on = lambda v: sum(a * b for a, b in zip(d, v))
        high = math.tan(math.radians(fov / 2))
        if on(ahead) <= 0:
            return math.hypot(*d), False, None, None
        x, y = on(right) / (on(ahead) * high * WIDE), on(up) / (on(ahead) * high)
        return math.hypot(*d), abs(x) <= 1 and abs(y) <= 1, 0.5 + x / 2, 0.5 - y / 2


def read(lines):
    zones = []
    for line in lines:
        w = line.split()
        if not w:
            continue
        if w[0] == "zone":
            zones.append(Zone(" ".join(w[1:-1]), w[-1]))
            continue
        z = zones[-1]
        if w[0] == "cam":
            z.cams.append(tuple(map(float, w[1:])))
        elif w[0] == "new":
            z.things[int(w[2])] = Thing(int(w[2]), w[3], w[4], w[5], w[6], float(w[1]), tuple(map(int, w[7:])))
        elif w[0] == "at":
            f = [None if v == "-" else float(v) for v in [w[1], *w[3:]]]
            z.things[int(w[2])].looks.append(Look(*f))
        elif w[0] == "steps":   # (metres at which a vehicle's model takes its next detail level, as the model has them)
            z.things[int(w[1])].steps = tuple(map(int, w[2:]))
        elif w[0] == "pose":
            z.things[int(w[2])].poses.append((float(w[1]), [None if v == "-" else int(v) for v in w[3:]]))
        elif w[0] == "gone":
            z.things[int(w[2])].gone = float(w[1])
    return [z for z in zones if z.cams]


def spells(looks, is_so, end):
    """[(from, to)] in which each line says so; a line holds until the next one."""
    out = []
    for a, b in zip(looks, [*looks[1:], None]):
        if is_so(a):
            to = b.t if b else end
            if out and out[-1][1] == a.t:
                out[-1][1] = to
            else:
                out.append([a.t, to])
    return out


def comings(zone, thing, start, end):
    """[(second, metres, in the picture, comes or goes, how much of 255 at once, seconds of the fade or None)]"""
    out, looks = [], thing.looks
    reach = REACH.get(thing.kind, FAR) * EDGE
    for i, l in enumerate(looks):
        was = i > 0 and thing.there(looks[i - 1])
        if thing.there(l) and not was and l.t > start + 0.05:
            full = next((k.t for k in looks[i:] if k.alpha >= 250 and not coming(k) or not thing.there(k)), None)
            # (with the mark it is 255 for two looks in normal play, then about 30, and climbs from there: what counts is what it has once the mark is gone)
            free = next((k for k in looks[i:] if not coming(k)), None)
            out.append((l.t, *zone.view(l.t, l[1:4]), "comes", 0 if free is None else free.alpha, None if full is None else full - l.t))
        last = i == len(looks) - 1
        if thing.there(l) and ((last and thing.gone is not None and thing.gone < end - 0.05) or (not last and not thing.there(looks[i + 1]))):
            t = thing.gone if last else looks[i + 1].t
            # (with the mark it is 255 for a look or two and then 0, from where it climbs: a fade that begins, nobody who goes)
            since = next((k.t for k in reversed(looks[:i + 1]) if k.alpha >= 250), None)
            out.append((t, *zone.view(t, l[1:4]), "goes", 0 if coming(l) else l.alpha, None if since is None else t - since))
    return [c for c in out if c[1] <= reach and c[0] < end - 0.05]   # (as a place ends ours are all put away)


def on_the_spot(thing, long=2.0, stays=0.3):
    """[(from, to)] in which the body stays where it is and both feet keep going"""
    out, poses, j = [], thing.poses, 0
    # (how far each foot has gone until each pose, beside the body)
    gone = [(0.0, 0.0)]
    for (_, a), (_, b) in zip(poses, poses[1:]):
        gone.append(tuple(g + (0 if None in a[k:k + 3] + b[k:k + 3] else math.dist(a[k:k + 3], b[k:k + 3])) for g, k in zip(gone[-1], (21, 24))))
    for i, (t, _) in enumerate(poses):
        while j < len(poses) and poses[j][0] < t + long:
            j += 1
        if j == len(poses):
            break
        to = poses[j][0]
        if min(b - a for a, b in zip(gone[i], gone[j])) < LEGS * (to - t):
            continue
        where = [thing.at(t + (to - t) * k / 4) for k in range(5)]
        if None not in where and all(math.dist(where[0], p) < stays for p in where):
            if out and out[-1][1] >= t:
                out[-1][1] = to
            else:
                out.append([t, to])
    return out


def judge(zone):
    """([(thing, second, metres, in the picture, what, for how long)], comings)"""
    out, moves = [], []
    start, end = zone.cams[0][0], zone.cams[-1][0]

    def add(thing, what, spans, shortest=LONG):
        for a, b in spans:
            p = b - a >= shortest and (thing.at(a) or thing.at((a + b) / 2))
            if p:
                # (as near as it was seen in that time)
                steps = [a + (b - a) * i / 10 for i in range(11)]
                views = [(t, *zone.view(t, q)) for t in steps if (q := thing.at(t))]
                seen = [v for v in views if v[2]]
                t, far, inside = min(seen or views, key=lambda v: v[1])
                out.append((thing, t if seen else a, far, inside, what, b - a))

    for thing in zone.things.values():
        looks = thing.looks
        if not looks:
            continue
        until = thing.gone if thing.gone is not None else end
        there = thing.there
        # (there but not drawn, +90h 0, is no fault: the game does so with whoever is behind something; normal play's own on the same spots too)
        if thing.kind in PEOPLE:
            add(thing, "stiff arms (A pose)", spells(looks, lambda l: there(l) and l.stiff is not None and l.stiff <= STIFF and zone.view(l.t, l[1:4])[0] <= STIFF_TO, until))
            # (moved half a metre in half a second and no limb by a centimetre)
            glide = []
            for (a, was), (b, now) in zip(thing.poses, thing.poses[2:]):
                p, q = thing.at(a), thing.at(b)
                i = bisect.bisect_right(looks, a, key=lambda l: l.t) - 1
                same = all(x is None or y is None or abs(x - y) <= 1 for x, y in zip(was, now))
                if same and p and q and i >= 0 and not looks[i].seated and 0.2 <= b - a < 1 and 0.5 < math.dist(p[:2], q[:2]) / (b - a) < 15:
                    if glide and glide[-1][1] >= a:
                        glide[-1][1] = b
                    else:
                        glide.append([a, b])
            if thing.kind != "animal":   # (birds on the wing, fish)
                add(thing, "glides without moving", glide, 0.5)
                add(thing, "walks or pedals on the spot", on_the_spot(thing), 0.5)
        else:
            pairs = list(zip(looks, looks[1:]))
            fast = {a.t for a, b in pairs if b.t > a.t and math.dist(a[1:4], b[1:4]) / (b.t - a.t) > 2}
            falls = {a.t for a, b in pairs if b.t > a.t and (a.z - b.z) / (b.t - a.t) > 6}
            if thing.kind == "car":
                near = lambda l: zone.view(l.t, l[1:4])[0] < DRIVEN
                add(thing, "drives with nobody in it", spells(looks, lambda l: there(l) and not l.seated and l.t in fast and near(l), until), 0.5)
            if thing.kind in AIRCRAFT:
                add(thing, "falls", spells(looks, lambda l: there(l) and l.t in falls, until), 0.5)
            add(thing, "lies on its side or roof", spells(looks, lambda l: there(l) and l.up < 0.3, until), 0.5)
        for a, b in zip(looks, looks[1:]):
            if there(a) and there(b) and a.kind != b.kind and b.t < end - 0.05:
                out.append((thing, b.t, *zone.view(b.t, b[1:4]), f"changes its kind from {kind_of(a)} to {kind_of(b)}", 0))
            far = math.dist(a[1:4], b[1:4])
            if there(a) and there(b) and b.t - a.t < 0.2 and far > 1 and far / max(b.t - a.t, 0.001) > 100 and not a.seated:
                metres, inside = zone.view(b.t, b[1:4])
                out.append((thing, b.t, metres, inside, f"jumps {far:.0f} m", 0))
        if thing.kind != "player" and not (thing.kind in PEOPLE and looks[0].seated):
            for c in comings(zone, thing, start, end):
                moves.append((thing, *c))
                if thing.kind not in PEOPLE and c[2] and c[3] == "comes" and c[4] >= SEEN and drawn_now(next(l for l in looks if l.t >= c[0])):
                    out.append((thing, c[0], c[1], True, "pops into view", 0))
                if c[2] and c[4] >= SEEN:
                    out.append((thing, c[0], c[1], True, {"comes": "appears at once", "goes": "vanishes at once"}[c[3]], 0))

    # doubles, twice a second
    close = collections.defaultdict(list)
    t = start
    while t <= end:
        cells = collections.defaultdict(list)
        for thing in zone.things.values():
            i = bisect.bisect_right(thing.looks, t, key=lambda l: l.t) - 1
            if thing.kind != "animal" and i >= 0 and not (thing.kind in PEOPLE and thing.looks[i].seated) and (p := thing.at(t)):
                for dx in (-1, 0, 1):
                    for dy in (-1, 0, 1):
                        for other, q in cells[(p[0] // 1 + dx, p[1] // 1 + dy)]:
                            people = thing.kind in PEOPLE
                            if people == (other.kind in PEOPLE) and math.dist(p, q) < (0.25 if people else 1.0):
                                close[(other.n, thing.n)].append(t)
                cells[(p[0] // 1, p[1] // 1)].append((thing, p))
        t += 0.5
    for (a, b), times in close.items():
        if len(times) >= 2:
            thing = zone.things[b]
            # (as near as it was seen in that time; by the first moment alone it hung on a hair whether they count as in the picture)
            views = [(s, *zone.view(s, thing.at(s))) for s in times]
            out.append((thing, *min([v for v in views if v[2]] or views[:1], key=lambda v: v[1]), f"stands in {zone.things[a].name}", 0.5 * (len(times) - 1)))
    return sorted(out, key=lambda f: f[1]), moves


def sort_of(what):
    return "changes its kind" if what.startswith("changes") else "jumps" if what.startswith("jumps") else "two in one place" if what.startswith("stands in") else what


def middle(values, form):
    if not values:
        return "-"
    s = sorted(values)
    return f"{form(statistics.median(s))} ({form(s[len(s) // 10])} to {form(s[-1 - len(s) // 10])})"


def fades(moves, way, people):
    """Of those who come (or go) in the picture: how many, metres, seconds of the fade."""
    seen = [m for m in moves if m[3] and m[4] == way and (m[0].kind in PEOPLE) == people]
    return f"{len(seen)}, {middle([m[2] for m in seen], '{:.0f} m'.format)}, fade {middle([m[6] for m in seen if m[6] is not None], '{:.1f} s'.format)}"


def limbs_as_fading(moves):
    """How far the limbs of people who come in are from the built pose, in cm."""
    out = []
    for m in moves:
        if m[4] == "comes" and m[0].kind == "person" and m[3]:
            stiff = next((l.stiff for l in m[0].looks if l.t >= m[1] and l.stiff is not None), None)
            if stiff is not None:
                out.append(stiff)
    return f"{sum(s <= STIFF for s in out)} of {len(out)} stiff"


def growth(zone, thing):
    """(its first look in the zone, how fast the distance to which it is drawn grows in the second after it, m/s, or None); None: there from the beginning, or not written down"""
    looks = [l for l in thing.looks if l.drawn is not None and l.t > zone.cams[0][0] + 0.05]
    first = next((i for i, l in enumerate(looks) if thing.there(l)), None)
    if first is None or any(thing.there(l) for l in thing.looks if l.t <= zone.cams[0][0] + 0.05):
        return None
    soon = [l for l in looks[first:] if l.t <= looks[first].t + 1]
    up = [(b.drawn - a.drawn) / (b.t - a.t) for a, b in zip(soon, soon[5:]) if 0 < b.drawn - a.drawn < 50 * (b.t - a.t)]
    return looks[first], statistics.median(up) if up else None


def grows(zone):
    """Of the people who come in the picture: for how many the distance to which they are drawn grows in the first second (that is how normal play fades them in)."""
    all_of = [g for thing in zone.things.values() if thing.kind in PEOPLE and thing.kind != "player" and (g := growth(zone, thing))]
    speeds = [speed for look, speed in all_of if zone.view(look.t, look[1:4])[1]]
    up = [s for s in speeds if s]
    return f"{len(up)} of {len(speeds)}" + (f", {statistics.median(up):.0f} m a second" if up else "")


def first_drawn(zone):
    """[(thing, look)]: people as they are really drawn for the first time, those from the beginning left out. 255 there is all at once on the screen, or somebody who
    comes out from behind a wall: normal play has those too."""
    out = []
    for thing in zone.things.values():
        i = next((i for i, l in enumerate(thing.looks) if thing.there(l) and drawn_now(l)), None)
        if thing.kind in PEOPLE and thing.kind != "player" and i is not None and thing.looks[i].t > zone.cams[0][0] + 0.05 and not thing.looks[i].seated:
            out.append((thing, thing.looks[i]))
    return out


def told_drawn(zone):
    all_of = [(l.alpha, zone.view(l.t, l[1:4])[0], thing.name) for thing, l in first_drawn(zone)]
    full = sorted((far, name) for alpha, far, name in all_of if alpha >= SEEN)
    return f"{len(full)} of {len(all_of)} at once" + (f", middle {full[len(full) // 2][0]:.0f} m, the nearest " + ", ".join(f"{name} {far:.0f} m" for far, name in full[:8]) if full else "")


def sorts(zone, people):
    """How far they are drawn, their detail type and owner, and the game's kind, of those in the picture when they are first seen there."""
    out = collections.Counter()
    for thing in zone.things.values():
        if (thing.kind in PEOPLE) == people:
            l = next((l for l in thing.looks if thing.there(l) and zone.view(l.t, l[1:4])[1]), None)
            if l and l.drawn is not None:
                out[f"{l.drawn:.0f} m, detail {int(l.detail) & 15} owner {int(l.detail) >> 4 & 7}, {kind_of(l)}{', shown at once' if at_once(l) else ''}"] += 1
    return ", ".join(f"{n} x {what}" for what, n in out.most_common(6)) if out else "not written down"


def drivers(zone):
    """Of the cars that drive in the picture: how many have nobody at the wheel, by how near they come so. A car can count in more than one."""
    all_of, nobody = collections.defaultdict(set), collections.defaultdict(set)
    for thing in zone.things.values():
        if thing.kind == "car":
            for a, b in zip(thing.looks, thing.looks[1:]):
                if thing.there(a) and b.t > a.t and math.dist(a[1:4], b[1:4]) / (b.t - a.t) > 2:
                    far, inside = zone.view(a.t, a[1:4])
                    if inside and far < 180:
                        to = 50 if far < 50 else 100 if far < 100 else 180
                        all_of[to].add(thing.n)
                        if not a.seated:
                            nobody[to].add(thing.n)
    return ", ".join(f"{len(nobody[to])} of {len(all_of[to])} {what}" for to, what in ((50, "nearer than 50 m"), (100, "50 to 100 m"), (180, "100 to 180 m")))


def report(ours, normal=()):
    """normal: zones, or {name: (zone, *judge(zone))} where that is done already"""
    text = []
    theirs = normal if isinstance(normal, dict) else {z.name: (z, *judge(z)) for z in normal}
    for z in ours:
        faults, moves = judge(z)
        text.append(f"== {z.name} ({'ours' if z.whose == 'ours' else 'normal play'}): {len(z.things)} people and vehicles")
        sides = [(z, faults, moves)] + ([theirs[z.name]] if z.name in theirs else [])
        if (normal or isinstance(normal, dict)) and len(sides) == 1:
            text.append("(not in the file of normal play)")
        text.append(f"{'in the picture':32}" + "".join(f"{side[0].whose:>10}" for side in sides))
        for what in sorted({sort_of(f[4]) for side in sides for f in side[1] if f[3]}):
            text.append(f"{what:32}" + "".join(f"{sum(f[3] and sort_of(f[4]) == what for f in side[1]):10}" for side in sides))
        for way in ("comes", "goes"):
            for people in (True, False):
                text.append(f"{'people' if people else 'vehicles'} who {'come' if way == 'comes' else 'go'}, middle (most): " + " | ".join(f"{side[0].whose}: {fades(side[2], way, people)}" for side in sides))
        text.append("limbs of people who come: " + " | ".join(f"{side[0].whose}: {limbs_as_fading(side[2])}" for side in sides))
        text += [f"cars that drive with nobody at the wheel, {side[0].whose}: {drivers(side[0])}" for side in sides]
        text += [f"people really drawn for the first time, {side[0].whose}: {told_drawn(side[0])}" for side in sides]
        text += [f"people who come with a draw distance that grows, {side[0].whose}: {grows(side[0])}" for side in sides]
        for people in (True, False):
            text += [f"{'people' if people else 'vehicles'}, {side[0].whose}, drawn to: {sorts(side[0], people)}" for side in sides]
        text += [f"  {t:7.2f} s  {far:5.0f} m  {thing.name:6} {thing.kind:10} {what}" + (f", for {long:.1f} s" if long else "") + ("" if inside else "  (not in the picture)")
                 for thing, t, far, inside, what, long in faults]
    return "\n".join(text)


def test():
    cam = "".join(f"cam {t / 10:.1f} 0 0 1 0 0 50\n" for t in range(101))   # (looks north)
    far = lambda n, x="0", y="20", **k: f"{n} {x} {y} {k.get('z', 0)} 0 {k.get('up', 1)} {k.get('alpha', 255)} 0 {k.get('visible', 1)} {k.get('stiff', 50)} {k.get('seated', 0)} 0\n"
    new = lambda n, kind="person", own="-", t=0: f"new {t} {n} {kind} 7 0 {own}\n"
    text = "zone beach part ours\n" + cam
    text += new(0, own="p1") + "at 0 " + far(0, stiff=1) + "at 2 " + far(0)                                   # stiff for 2 s
    text += new(1, own="p2") + "at 0 " + far(1, x=5) + "at 3 " + far(1, x=5) + "at 3.02 " + far(1, x=9)       # jumps 4 m
    text += new(2, "car", "c1") + "at 0 " + far(2, y=30) + "at 5 " + far(2, y=60)                             # nobody in it
    text += new(3, "car", "c2") + "at 0 " + far(3, y=30, x=5, seated=1) + "at 5 " + far(3, y=60, x=5, seated=1)
    text += new(4, t=4) + "at 4 " + far(4, x=-5) + "gone 6 4\n"                                               # pops in and out
    text += new(5, t=4) + "".join(f"at {4 + i / 10:.1f} " + far(5, x=-8, alpha=25 + 23 * i) for i in range(11))   # fades in for 1 s
    text += new(6, "helicopter", "c3") + "at 0 " + far(6, y=300, z=90) + "at 4 " + far(6, y=300, z=2)         # falls
    text += new(7, own="p9") + "at 0 " + far(7, x=-3) + new(8, own="p10") + "at 0 " + far(8, x="-3.1")        # two in one place
    text += "".join(new(n, own=own) + "at 0 " + far(n, y=-20, x=x) + "at 10 " + far(n, y=40, x=x) for n, own, x in ((30, "p30", -8), (31, "p31", "-8.1")))   # two in one place, seen only later
    text += new(9) + "at 0 " + far(9, y=-20, stiff=1)                                                         # behind the camera
    text += new(10, own="p11") + "at 0 " + far(10, x=2) + "at 9.9 " + far(10, x=2, y=35) + "".join(f"pose {i / 5:.1f} 10 {' '.join(['5'] * 27)}\n" for i in range(50))
    text += new(11, own="p12") + "at 0 " + far(11, z=-150) + "at 5 " + far(11, x=7)                           # out of the ground, at once
    text += new(13, own="p14") + "at 0 " + far(13, x=-7, y=30)[:-1] + " 150 5 5 5\nat 5 " + far(13, x=-7, y=30)[:-1] + " 150 5 1 1\n"     # simple, then full
    # (the mark at 255, then a climb from 30: as the game's own; and the mark at 0, then all of it at once)
    text += new(14, own="p15", t=3) + "".join(f"at {t} 14 -7 25 0 0 1 {alpha} {mark} 1 50 0 0\n" for t, alpha, mark in ((3, 255, 64), (3.05, 30, 0), (4, 255, 0)))
    text += new(17, "animal", "p18", t=3) + "".join(f"at {t} 17 -6 25 0 0 1 {alpha} {mark} 1 50 0 0\n" for t, alpha, mark in ((3, 255, 64), (3.05, 0, 0), (3.5, 60, 0), (4, 255, 0)))
    text += new(18, own="p19", t=2) + "at 2 18 5 20 0 0 1 0 64 1 50 0 0\nat 4 18 5 20 0 0 1 255 32 1 50 0 0\n" + new(19, own="p20", t=2) + "at 2 19 6 20 0 0 1 10 32 1 50 0 0\nat 3 19 6 20 0 0 1 255 32 1 50 0 0\n"
    text += new(15, own="p16", t=3) + "".join(f"at {t} 15 -9 25 0 0 1 {alpha} {mark} 1 50 0 0\n" for t, alpha, mark in ((3, 0, 64), (3.05, 255, 0)))
    text += new(16, own="p17", t=3) + "".join(f"at {3 + i / 10:.1f} 16 -11 45 0 0 1 {25 * i} 0 1 50 0 0 {50 + int(1.5 * i)} 5 5 5\n" for i in range(11))   # drawn farther, 15 m/s
    [zone] = read(text.splitlines())
    assert zone.name == "beach part" and zone.whose == "ours"
    faults, moves = judge(zone)
    got = {(f[0].name, sort_of(f[4]), f[3]) for f in faults}
    want = {("p1", "stiff arms (A pose)", True), ("p2", "jumps", True), ("c1", "drives with nobody in it", True), ("#4", "appears at once", True), ("#4", "vanishes at once", True),
            ("c3", "falls", True), ("p10", "two in one place", True), ("p31", "two in one place", True), ("#9", "stiff arms (A pose)", False), ("p11", "glides without moving", True), ("p12", "appears at once", True), ("p14", "changes its kind", True), ("p16", "appears at once", True), ("p19", "appears at once", True)}
    assert got == want, got ^ want
    fade = [m for m in moves if m[0].name == "#5"]
    assert len(fade) == 1 and abs(fade[0][6] - 1.0) < 0.01 and fade[0][4:6] == ("comes", 25), fade
    said = report([zone], [zone])
    assert "1 of 2 nearer than 50 m" in said, said
    assert "grows, ours: 1 of 1, 16 m a second" in said, said   # (15, in whole metres)
    assert "for the first time, ours: 1 of 2 at once, middle 21 m, the nearest p19 21 m" in said, said
    assert "2.0 s" in said and "stands in p9" in said, said
    print("ok")


if __name__ == "__main__":
    if sys.argv[1:] == ["test"]:
        test()
    elif len(sys.argv) in (2, 3):
        print(report(*(read(open(p, encoding="utf-8")) for p in sys.argv[1:])))
    else:
        sys.exit(__doc__)
