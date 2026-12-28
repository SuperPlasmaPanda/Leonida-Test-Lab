#!/usr/bin/env python3
"""Makes the cars far away that are no vehicles (src/scene/far_show.rs) from a recording of normal play (<run>-far.txt, src/scene/far.rs).

  far.py <far.txt> <watch.txt> <log> <route> <new route> <zone> ...   the route with their `far` and `f` lines at the end of these zones
  far.py test                                                         checks it on made-up traffic
(remake.py does it by itself for the benchmark.)

The route's own cars have to come from the same recording. The game turns a car far away into a vehicle and back, and it goes on in the same
place. Ours is a vehicle where the route has one, up to 2 s later than the game's or not at all: so a car is shown far away for as long as it was
there, except while one of the route's stands in its place. When ours is there before the game made it a vehicle, it isn't drawn yet: it is far
away until then. As a vehicle it goes on without one of ours only where it is FAR or more away: what is shown is a simple body. Who never comes
into the picture is left out.
All have lights, as the game's have (by day it draws them only nearer than 400 m). Which ones depends on the model and how it is painted. The log
says that of each car that was a vehicle near the camera; the others get what those have that look the same."""
import bisect, collections, math, sys

import check, faults, make

MOST = 1024   # (far_show.hpp, MOST_SHOWN)
WIDE = 16.0 / 9.0
SPARE = 0.12  # (radians beside the picture that still count as in it)
SAME = 2.5    # (m: in recording 13 one of ours is within 2 m of where its car was, and another one 3 m or more away)
SQUARE = 4.0  # (m: ours are kept by squares, so that only those next to a car are looked at)
FAR = 150.0
STEP = 0.1
# (vehicle: [(from when, which one, or None: none any more)]; gone: when, or None)
Car = collections.namedtuple("Car", "looks keys vehicle gone")


def cars(text, zone):
    """(those with a known look, how many were never drawn with one) of the first `zone` in the file."""
    found, drawn, inside, moment, waiting, vehicle, gone = {}, {}, False, None, [], collections.defaultdict(list), {}

    def look_up():
        for n, key, copy in waiting:
            car = found.setdefault(n, Car([], [], vehicle[n], []))
            if copy in drawn:
                if not car.looks or car.looks[-1] != drawn[copy]:
                    car.looks.append(drawn[copy])
            if not car.keys or car.keys[-1][0] < key[0]:
                car.keys.append(key)
        waiting.clear()

    for line in text.splitlines():
        w = line.split()
        if w[0] == "zone":
            if inside:
                break
            inside = w[1] == zone
            continue
        if not inside:
            continue
        # (what a copy looks like stands after the cars of the same look round)
        if w[0] == "copy":
            drawn[w[2], w[3]] = tuple(w[4:5] + w[6:9]) if w[5] == "2" else None
        elif w[0] == "free":
            drawn.pop((w[2], w[3]), None)
        elif w[0] == "at":
            if moment is not None and w[1] != moment:
                look_up()
            moment = w[1]
            waiting.append((w[2], [float(v) for v in w[1:2] + w[3:9]], (w[10], w[11])))
        elif w[0] == "is":
            vehicle[w[2]].append((float(w[1]), None if w[3:5] == ["0", "0"] else (int(w[3]), int(w[4]))))
        elif w[0] == "gone":
            gone[w[2]] = float(w[1])
    look_up()
    known = {n: c._replace(gone=gone.get(n)) for n, c in found.items() if any(c.looks)}
    return known, len(found) - len(known)


def path(car, vehicles, seconds):
    """Its keys for as long as it was there: as a car far away, then as the vehicle it had become, or past the end of the zone."""
    keys, last = list(car.keys), car.keys[-1]
    until = car.gone if car.gone is not None else seconds + 1.0
    # (the recorder looks a few times a second: on as it went over the last half second or more)
    first = next((k for k in reversed(keys) if last[0] - k[0] >= 0.4), keys[0])
    after = until - last[0]
    if 0.0 < after < 2.0:
        speed = [(last[i] - first[i]) / (last[0] - first[0]) if last[0] > first[0] else 0.0 for i in (1, 2, 3)]
        keys.append([until, *(last[i] + speed[i - 1] * after for i in (1, 2, 3)), *last[4:]])
    if car.gone is not None and (thing := vehicles.get(vehicle_at(car, car.gone))):
        looks = [l for l in thing.looks if l.t > keys[-1][0]]
        for l in looks:
            if l is looks[-1] or l.t >= keys[-1][0] + 0.2:
                keys.append([l.t, l.x, l.y, l.z, -math.sin(l.heading), math.cos(l.heading), 0.0])
        if looks and thing.gone is None:
            keys.append([seconds + 1.0, *keys[-1][1:]])
    return [k for i, k in enumerate(keys) if i == 0 or k[0] > keys[i - 1][0]]


def vehicle_at(car, t):
    return next((v for since, v in reversed(car.vehicle) if since <= t), None)


def changes(car, start):
    """From when on one of ours that stands there from `start` on takes its place: from when the game made it a vehicle, or `start` when it was
    one already or never became one. Ours is put there up to seconds before that, or passes, but isn't drawn yet as far away as this."""
    return start if vehicle_at(car, start) else next((since for since, v in car.vehicle if v and since > start), start)


def place(keys, t):
    b = min(max(bisect.bisect_right(keys, t, key=lambda k: k[0]), 1), len(keys) - 1)
    a = max(b - 1, 0)
    part = min(max((t - keys[a][0]) / (keys[b][0] - keys[a][0]), 0.0), 1.0) if keys[b][0] > keys[a][0] else 0.0
    return [t, *(keys[a][i] + (keys[b][i] - keys[a][i]) * part for i in range(1, 7))]


class Ours:
    """Where the route's own cars stand, each tenth of a second."""
    def __init__(self, zone):
        spells = []
        for thing in zone.things.values():
            if thing.kind != "person":
                for start, end in check.stays_shown(thing.looks):
                    keys = [[l.t, l.x, l.y, l.z, 0.0, 0.0, 0.0] for l in thing.looks if start <= l.t <= end and l.z > faults.HIDDEN]
                    keys = [k for i, k in enumerate(keys) if i == 0 or k[0] > keys[i - 1][0]]
                    if keys:
                        spells.append((keys, (start, end)))
        self.at = kept_by_place(spells)

    def there(self, keys):
        """[[from, to]] in which one of them stands where these keys are."""
        out = []
        for i in range(math.ceil(keys[0][0] / STEP), math.floor(keys[-1][0] / STEP) + 1):
            near = next_to(self.at, i, place(keys, i * STEP))
            if near:
                # (from the very moment on when it comes, not from the next tenth)
                start = max(i * STEP - STEP, min(s for s, _ in near))
                end = min(i * STEP + STEP, max(e for _, e in near))
                if out and start - out[-1][1] < 0.5:
                    out[-1][1] = end
                else:
                    out.append([start, end])
        return out


def shown(car, keys, ours, zone):
    """[(from, to, why it ends)]: while none of ours stands there; a vehicle without one of ours only far away."""
    out, start, first, last = [], None, keys[0][0], keys[-1][0]
    covered = [c for c in ([changes(car, start), end] for start, end in ours.there(keys)) if c[0] < c[1]]
    # (each change of whether it is a vehicle or one of ours is there, and tenths of a second between, for how far away it is)
    moments = sorted({first, last, *(t for c in covered for t in c if first < t < last), *(t for t, _ in car.vehicle if first < t < last),
                      *(i * STEP for i in range(math.ceil(first / STEP), math.floor(last / STEP) + 1))})
    for a, b in zip(moments, moments[1:]):
        t = (a + b) / 2
        if any(c[0] <= t <= c[1] for c in covered):
            why = "ours"
        elif (t >= car.gone if car.gone is not None else False) or vehicle_at(car, t):
            here = place(keys, t)
            why = "" if math.dist(here[1:3], make.camera(zone[2], min(max(t, 0.0), zone[1]))[:2]) >= FAR else "near"
        else:
            why = ""
        if not why and start is None:
            start = a
        elif why and start is not None:
            out.append((start, a, why))
            start = None
    if start is not None:
        out.append((start, last, "gone"))
    return out


def kept_by_place(cars):
    """{(tenth of a second, square): [(where, what)]} of [(keys, what)]"""
    out = collections.defaultdict(list)
    for keys, what in cars:
        for i in range(math.ceil(keys[0][0] / STEP), math.floor(keys[-1][0] / STEP) + 1):
            here = place(keys, i * STEP)
            out[i, here[1] // SQUARE, here[2] // SQUARE].append((here, what))
    return out


def next_to(by_place, i, here):
    """[what] of those that stand within SAME of it then"""
    return [what for x in (-1, 0, 1) for y in (-1, 0, 1) for at, what in by_place.get((i, here[1] // SQUARE + x, here[2] // SQUARE + y), ())
            if math.dist(at[1:3], here[1:3]) <= SAME]


def painted(known, cars):
    """{who: (model, hash, number, preset, parts …)}. cars: [(keys, that)] of the vehicles in the log."""
    by_place, exact = kept_by_place(cars), {}
    for n, car in known.items():
        votes = collections.Counter()
        for i in range(math.ceil(car.keys[0][0] / STEP), math.floor(car.keys[-1][0] / STEP) + 1):
            if vehicle_at(car, i * STEP):
                votes.update(next_to(by_place, i, place(car.keys, i * STEP)))
        if votes:
            exact[n] = most(votes)
    return exact


def most(votes):
    return min(votes, key=lambda what: (-votes[what], what))


def look(car):
    return next(l for l in car.looks if l)


def alike(known, exact):
    """What is known of some for the others: by what looks and is coloured the same, else by what looks the same (of its likeliest model)."""
    same, body, model = collections.defaultdict(collections.Counter), collections.defaultdict(collections.Counter), collections.defaultdict(collections.Counter)
    for who, what in exact.items():
        l = look(known[who])
        same[l][what] += 1
        body[l[0]][what] += 1
        model[l[0]][what[0]] += 1
    out = dict(exact)
    for who, car in known.items():
        l = look(car)
        if who not in out and l[0] in body:
            likely = most(model[l[0]])
            votes = next((v for v in ({w: n for w, n in of.items() if w[0] == likely} for of in (same[l], body[l[0]])) if v))
            out[who] = most(votes)
    return out


def seen(keys, zone, fov):
    """Whether it is in the picture at some time (houses and hills are not asked about)."""
    points = zone[2]
    wide = math.atan(math.tan(math.radians(fov) / 2) * WIDE) + SPARE
    first, last = max(keys[0][0], 0.0), min(keys[-1][0], zone[1])
    if last < first:
        return False
    steps = max(math.ceil((last - first) / 0.2), 1)
    for t in (first + (last - first) * step / steps for step in range(steps + 1)):
        b = next((i for i in range(1, len(keys)) if keys[i][0] >= t), len(keys) - 1)
        k, n = keys[max(b - 1, 0)], keys[b]
        part = (t - k[0]) / (n[0] - k[0]) if n[0] > k[0] else 0.0
        here = [k[i] + (n[i] - k[i]) * part for i in (1, 2)]
        p, q = next(((p, q) for p, q in zip(points, points[1:]) if t <= q[0]), points[-2:])
        yaw = math.radians(p[5] + (q[5] - p[5]) * min(max((t - p[0]) / (q[0] - p[0]), 0.0), 1.0))
        cam = make.camera(points, t)
        x, y = here[0] - cam[0], here[1] - cam[1]
        if -math.sin(yaw) * x + math.cos(yaw) * y >= math.hypot(x, y) * math.cos(wide):
            return True
    return False


def chosen(known, paints, vehicles, ours, zone, fov):
    """(those that are shown: their look, their paint and the pieces of their way; how many are never in the picture; {why a piece ends in the picture: how often})"""
    out, unseen, ends = [], 0, collections.Counter()
    for n, car in known.items():
        keys = path(car, vehicles, zone[1])
        pieces = []
        for start, end, why in shown(car, keys, ours, zone):
            piece = [place(keys, start), *(k for k in keys if start < k[0] < end), place(keys, end)]
            if seen(piece, zone, fov):
                pieces.append(piece)
                if 0.0 <= end < zone[1] and seen(piece[-1:], zone, fov):
                    ends[why] += 1
        if pieces:
            out.append((look(car), paints.get(n, ()), pieces))
        else:
            unseen += 1
    return out, unseen, ends


def lines(ours):
    out = []
    for (body, colour, metal, rough), paint, pieces in ours:
        out.append(" ".join(["far", body, colour, metal, rough, "lit", *paint]))
        for i, keys in enumerate(pieces):
            out += [f"f {t:.3f} {x:.2f} {y:.2f} {z:.2f} {a:.3f} {b:.3f} {c:.3f}" for t, x, y, z, a, b, c in keys]
            # (a key without a way: it is not there from then on)
            if i + 1 < len(pieces):
                out += [f"f {t:.3f} {x:.2f} {y:.2f} {z:.2f} 0 0 0" for t, x, y, z in (keys[-1][:4], pieces[i + 1][0][:4])]
    return out


def joined(route, more):
    """The route with these lines at the end of each zone."""
    out, zone = [], None
    for line in [*route.splitlines(), None]:
        w = line.split() if line is not None else ["zone", None]
        if w[:1] == ["zone"]:
            out += more.get(zone, [])
            zone = w[1]
        if line is not None:
            out.append(line)
    return "\n".join(out) + "\n"


def fields_of_view(route):
    fov, zone, of = 50.0, None, {}
    for w in (l.split() for l in route.splitlines()):
        if w[:1] == ["zone"]:
            zone = w[1]
            of[zone] = fov
        elif w[:1] == ["fov"]:
            if zone:
                of[zone] = float(w[1])
            else:
                fov = float(w[1])
    return of


def test():
    head = "zone road game\nfar 0 1 0 1 0 1 0 1\n"
    copy = "copy 0 3 4 900 2 111 1 2 1 0 0 0 0 1 0 0 0 0 1 0\n"
    at = lambda t, n, x, y, slot=4: f"at {t} {n} {x} {y} 5 0 1 0 12 3 {slot}\n"
    # (north at 10 m/s from 200 m before the camera's height on; a vehicle from second 2 to 6, gone at 8)
    text = head + "".join(at(t, 0, 0, 200 + 10 * t) + (copy if t == 0 else "") for t in range(3)) + "is 2 0 7 8\n"
    text += "".join(at(t, 0, 0, 200 + 10 * t) for t in range(3, 7)) + "is 6 0 0 0\n" + at(7, 0, 0, 270) + "gone 8 0\n" + at(0, 1, 5, 5, 9) + "gone 9 1\n"
    known, unknown = cars(text, "road")
    assert unknown == 1 and cars(text, "deck") == ({}, 0)
    car = known["0"]
    assert car.vehicle == [(2.0, (7, 8)), (6.0, None)] and car.gone == 8.0 and [vehicle_at(car, t) for t in (1, 2, 5, 6)] == [None, (7, 8), (7, 8), None]
    route = "route a\nfov 40\nzone road 10\np 0 0 0 5 0 0\np 10 0 0 5 0 0\nown\nzone coast 5\np 0 0 0 5 0 0\np 5 0 0 5 0 0\n"
    zone, fov = make.zones(route)[0], fields_of_view(route)["road"]
    assert fov == 40.0
    keys = path(car, {}, zone[1])
    assert keys[-1] == [8.0, 0.0, 280.0, 5.0, 0.0, 1.0, 0.0]

    class There(Ours):
        def __init__(self, *spells):   # (who, from, to: one of ours on the same way)
            self.at = collections.defaultdict(list)
            for beside, start, end in spells:
                for i in range(math.ceil(start / STEP), math.floor(end / STEP) + 1):
                    self.at[i, beside // SQUARE, (200 + i) // SQUARE].append(([i * STEP, beside, 200 + i, 5.0], (start, end)))
    spells = lambda ours, car=car, keys=keys: [(round(a, 2), round(b, 2), why) for a, b, why in shown(car, keys, ours, zone)]
    # (one of ours comes 1.45 s after the game's vehicle and goes at 6.5: it is far away until then and from then on)
    assert spells(There((0.5, 3.45, 6.5))) == [(0.0, 3.45, "ours"), (6.5, 8.0, "gone")], spells(There((0.5, 3.45, 6.5)))
    # (one that is there before the game's vehicle isn't drawn yet: it is far away until the game's own change)
    assert spells(There((0.5, 1.05, 6.5))) == [(0.0, 2.0, "ours"), (6.5, 8.0, "gone")], spells(There((0.5, 1.05, 6.5)))
    # (one that is there and gone again before that: it stays far away)
    assert spells(There((0.5, 0.45, 1.45), (0.5, 3.45, 6.5))) == [(0.0, 3.45, "ours"), (6.5, 8.0, "gone")]
    # (nobody of ours, or one in the next lane: it stays)
    assert spells(There()) == spells(There((3.0, 3.45, 6.5))) == [(0.0, 8.0, "gone")]
    # (a vehicle without one of ours that comes near ends there; it follows the game's vehicle after the car far away is gone)
    look = lambda t, y: faults.Look(t, 0.0, y, 5.0, 0.0, 1.0, 255, 1, 1, None, 0.0, 0)
    thing = faults.Thing(0, "car", "m", "0", "-", 2.0, (7, 8))
    thing.looks, thing.gone = [look(t / 2, 220 - 30 * (t / 2 - 2)) for t in range(4, 15)], 7.0
    short = car._replace(keys=car.keys[:3], vehicle=[(2.0, (7, 8))], gone=2.0)
    way = path(short, {(7, 8): thing}, zone[1])
    assert way[-1] == [7.0, 0.0, 70.0, 5.0, 0.0, 1.0, 0.0]
    [(start, end, why)] = shown(short, way, There(), zone)
    assert start == 0.0 and why == "near" and 4.2 <= end <= 4.4, end
    ours, unseen, ends = chosen(known, {}, {}, There((0.5, 3.45, 6.5)), zone, fov)
    got = lines(ours)
    assert (len(ours), unseen, ends) == (1, 0, {"ours": 1, "gone": 1}) and lines([(ours[0][0], ("77", "5", "6", "0"), [])]) == ["far 900 111 1 2 lit 77 5 6 0"]
    assert got[0] == "far 900 111 1 2 lit" and [l for l in got if l.endswith(" 0 0 0")] == ["f 3.450 0.00 234.50 5.00 0 0 0", "f 6.500 0.00 265.00 5.00 0 0 0"], got
    # (turned round: it is never in the picture)
    assert chosen(known, {}, {}, There(), (*zone[:2], [[*p[:5], 180.0] for p in zone[2]]), fov)[1] == 1
    # (who it was as a vehicle, from the log: not the one in the next lane; the others take after the same colour, then after the same body)
    near, beside = ("77", "5", "6", "0"), ("88", "9", "9", "0")
    log = [([[t, x, 200.0 + 10 * t, 5.0, 0, 0, 0] for t in (3.0, 5.0)], what) for x, what in ((0.1, near), (3.4, beside))]
    assert painted(known, log) == {"0": near} and painted({"0": car._replace(vehicle=[])}, log) == {}
    other = lambda *l: car._replace(looks=[l])
    all_known = {"0": car, "1": other(*car.looks[0]), "2": other("900", "112", "1", "2"), "3": other("901", "111", "1", "2"), "4": other("900", "113", "1", "2")}
    assert alike(all_known, {"0": near, "4": ("77", "7", "1", "0")}) == {"0": near, "1": near, "2": near, "4": ("77", "7", "1", "0")}
    new = joined(route, {"road": got}).splitlines()
    assert new[new.index("own") + 1] == got[0] and new[-3:] == route.splitlines()[-3:] and [l for l in new if l not in got] == route.splitlines()
    print("ok")


def vehicles_of(log, places, zones):
    """{place: [(keys, (model, hash, number, preset, parts …))]}. The log's clock goes on from place to place, in the order in which they were flown."""
    out, before, now = collections.defaultdict(list), {}, 0.0
    for line in log:
        w = line.split()
        if len(w) >= 6 and w[:3] == ["bench", "route:", "zone"] and w[-1] == "start":
            before[w[4]] = now
            now += zones[w[4]][1]
    for name, t in make.things(log):
        if name in places and t.kind == "car" and len(t.keys) > 1 and len(t.what) > 3:
            keys = [[k[0] - before[name], *k[1:4], 0.0, 0.0, 0.0] for k in t.keys]
            out[name].append(([k for i, k in enumerate(keys) if i == 0 or k[0] > keys[i - 1][0]], t.what))
    return out


def added(route, places, far, watch, log):
    """The route with the cars far away in these places. far, watch: a recording's -far.txt and -watch.txt; log: its log's lines."""
    more, zones, fov, own = {}, {z[0]: z for z in make.zones(route)}, fields_of_view(route), {z.name: z for z in check.zones(route)}
    seen_as = {z.name: {t.id: t for t in z.things.values() if t.kind != "person"} for z in faults.read(watch.splitlines()) if z.name in places}
    logged, known, exact, never = vehicles_of(log, places, zones), {}, {}, {}
    for name in places:
        those, never[name] = cars(far, name)
        known.update({(name, n): car for n, car in those.items()})
        exact.update({(name, n): what for n, what in painted(those, logged[name]).items()})
    paints = alike(known, exact)
    for name in places:
        those = {who: car for who, car in known.items() if who[0] == name}
        ours, unseen, ends = chosen(those, paints, seen_as[name], Ours(own[name]), zones[name], fov[name])
        print(f"{name}: {len(ours)} far away, {sum(not paint for _, paint, _ in ours)} of them of no known model; left out: {unseen} never in the picture, {never[name]} never drawn. "
              f"Ends in the picture: {ends['ours']} where one of ours stands, {ends['gone']} as in the recording, {ends['near']} that come near without one of ours")
        if len(ours) > MOST:
            sys.exit(f"{name}: only {MOST} have room")
        more[name] = lines(ours)
    return joined(route, more)


def main(far, watch, log, route, new, places):
    texts = []
    for name in (route, far, watch, log):
        with open(name, encoding="utf-8", errors="replace") as f:
            texts.append(f.read())
    made = added(texts[0], places, *texts[1:3], texts[3].splitlines())
    with open(new, "w", encoding="utf-8", newline="\n") as f:
        f.write(made)


if __name__ == "__main__":
    if sys.argv[1:] == ["test"]:
        test()
    elif len(sys.argv) > 6:
        main(*sys.argv[1:6], sys.argv[6:])
    else:
        sys.exit(__doc__)
