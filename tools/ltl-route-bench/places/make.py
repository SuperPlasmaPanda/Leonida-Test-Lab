#!/usr/bin/env python3
"""Makes the flight through four places (routes/four-places.txt) from places/head.txt.

  make.py record <file>   the route to fly once in the game: road and coast with the game's own traffic, written to the run's log
  make.py route <log>     that run's log (<run>-route.txt) made into routes/four-places.txt
  make.py test            checks both on made-up traffic

The game takes no order for a car once 100 made by script are there, so all cars are made once, before the first place, and serve
every place: where two places have a car of the same model it is one car. A car's times go on from place to place (bench.rs, `k`).
City and night take their cars and people from the locked camera flight, which flies the same street."""
import bisect, collections, functools, math, operator, os, sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROUTES = os.path.join(HERE, "..", "routes")
STREET = os.path.join(ROUTES, "virage-downtown-60s-locked.txt")
RECORDED = ("road", "coast")             # the other places have the locked flight's street
MOST = {"car": 160, "person": 100}       # (scene.rs, NEAR; four-places.txt has all its people from the start)
NEAR = {"car": 140.0, "person": 70.0}    # (scene.rs: NEAR, NEAR_PEOPLE)

# what: model, and a person's outfit; does: what a person is about from when on: (second, activity or 0, x, y, z, yaw)
Thing = collections.namedtuple("Thing", "kind what keys does seats lamps whole stays tall nobody open dirt wet siren shown", defaults=((), (), (), False, False, 0.0, False, (), None, None, False, None))


FIRST = operator.itemgetter(0)


def head():
    with open(os.path.join(HERE, "head.txt"), encoding="utf-8") as f:
        return f.read()


def zones(text):
    return [(n, s, [list(p) for p in ps]) for n, s, ps in _zones(text)]


@functools.lru_cache(8)
def _zones(text):
    """[(name, seconds, path points)] of a route."""
    found = []
    for w in (line.split("#")[0].split() for line in text.splitlines()):
        if w[:1] == ["zone"]:
            found.append((w[1], float(w[2]), []))
        elif w[:1] == ["p"]:
            found[-1][2].append([float(v) for v in w[1:7]])
    return found


def things(lines):
    return list(_things(tuple(lines)))


@functools.lru_cache(4)
def _things(lines):
    """The cars and people of a route or a log, each with the zone its lines stand after; broken ones are left out."""
    found, zone, current = [], None, None
    for line in lines:
        w = line.split()
        if len(w) >= 6 and w[:3] == ["bench", "route:", "zone"] and w[-1] == "start":
            zone, current = w[4], None
        elif w[:1] == ["person"] and len(w) in (2, 3) or w[:1] == ["car"] and (len(w) == 2 or 5 <= len(w) <= 13):
            current = Thing(w[0], tuple(w[1:]), [], [], [], [])
            found.append((zone, current))
        elif w[:1] == ["k"] and current:
            current.keys.append(w[1:])
        elif w[:1] == ["does"] and current:
            current.does.append(w[1:])
        elif w == ["whole"] and current:   # (of the game's full kind; scene.rs)
            current = current._replace(whole=True)
            found[-1] = (zone, current)
        elif w == ["stays"] and current:   # (made already at its one activity; scene.rs)
            current = current._replace(stays=True)
            found[-1] = (zone, current)
        elif w[:1] == ["open"] and current and len(w) > 1:   # (doors that stand open, 9: the roof; scene.rs)
            current = current._replace(open=tuple(w[1:]))
            found[-1] = (zone, current)
        elif w[:1] in (["dirt"], ["wet"]) and current and len(w) == 2:
            current = current._replace(**{w[0]: float(w[1])})
            found[-1] = (zone, current)
        elif w == ["siren"] and current:
            current = current._replace(siren=True)
            found[-1] = (zone, current)
        elif w == ["nobody"] and current:   # (a car of a model nobody is ever seen in; scene.rs)
            current = current._replace(nobody=True)
            found[-1] = (zone, current)
        elif w[:1] == ["tall"] and current and len(w) == 2:
            current = current._replace(tall=float(w[1]))
            found[-1] = (zone, current)
        elif w[:1] == ["state"] and current and current.kind == "person":   # (says how tall they are last, and nothing while they aren't drawn)
            if w[-2:-1] == ["tall"]:
                current = current._replace(tall=float(w[-1]), shown=float(w[1]) if current.shown is None else current.shown, wet=next((float(w[i + 1]) for i in range(2, len(w) - 1) if w[i] == "wet"), current.wet))
            found[-1] = (zone, current)
        elif w[:1] == ["seat"] and current and len(w) == 4:
            current.seats.append(tuple(w[1:]))
        elif w[:1] == ["state"] and current:
            if w[2:3] == ["engine"] and len(w) >= 17:
                current.lamps.append((w[1], w[3], w[10], w[13], w[16]))
                # (what is open the last time it is looked at: a roof that is up is 0, any other word of the game's for it says it is down)
                opened = (*(w[i + 1] for i in range(17, len(w) - 1) if w[i] == "door"), *(["9"] if any(w[i] == "roof" and w[i + 1] != "0" for i in range(17, len(w) - 1)) else []))
                said = lambda word: next((w[i + 1] for i in range(17, len(w) - 1) if w[i] == word), None)
                fine = {"open": opened, "siren": said("siren") is not None, "dirt": float(said("dirt")) if said("dirt") else current.dirt}
                if any(getattr(current, k) != v for k, v in fine.items()):
                    current = current._replace(**fine)
                    found[-1] = (zone, current)
        elif w[:1] == ["lamps"] and current and len(w) == 6:
            current.lamps.append(tuple(w[1:]))
        else:
            current = None
    good = []
    for zone, t in found:
        try:
            keys = [tuple(float(v) for v in k) for k in t.keys]
            does = [(float(d[0]), int(d[1]), *(float(v) for v in d[2:])) for d in t.does]
            lamps = changes([(float(l[0]), *(int(v) for v in l[1:])) for l in t.lamps])
            model = int(t.what[0])
        except ValueError:
            continue
        if keys and 0 < model < 2**64 and all(len(k) == 7 and all(map(math.isfinite, k)) for k in keys) and keys == sorted(keys, key=lambda k: k[0]) and all(len(d) == 6 for d in does):
            good.append((zone, t._replace(keys=keys, does=does, seats=tuple(t.seats), lamps=lamps)))
    return good


def changes(lamps):
    """Only where something is another way than before; nothing at all of a car that never has any of them on."""
    kept = [l for before, l in zip([None, *lamps], lamps) if before is None or before[1:] != l[1:]]
    return tuple(kept) if any(any(l[1:]) for l in kept) else ()


def at(keys, t):
    """Where it is at t, as Car::at in scene.rs has it."""
    n = bisect.bisect_right(keys, t, key=FIRST)
    a, b = keys[max(n - 1, 0)], keys[min(n, len(keys) - 1)]
    part = min(max((t - a[0]) / (b[0] - a[0]), 0.0), 1.0) if b[0] > a[0] else 0.0
    turn = lambda i: a[i] + ((b[i] - a[i] + math.pi) % math.tau - math.pi) * part
    return (t, *(a[i] + (b[i] - a[i]) * part for i in (1, 2, 3)), *(turn(i) for i in (4, 5, 6)))


def camera(points, t):
    a, b = next(((a, b) for a, b in zip(points, points[1:]) if t <= b[0]), points[-2:])
    part = min(max((t - a[0]) / (b[0] - a[0]), 0.0), 1.0)
    return [a[i] + (b[i] - a[i]) * part for i in (1, 2, 3)]


def about(does, start, seconds):
    """What somebody is about in these seconds, from 0 on: first what they were about before."""
    before = [d for d in does if d[0] <= start][-1:]
    return [(max(d[0] - start, 0.0), *d[1:]) for d in before + [d for d in does if start < d[0] < start + seconds]]


def of_place(found, start, zone, reach=None):
    """What comes near the camera in a place, the nearest first, each from 0 to the place's seconds. start: its first moment in `found`."""
    _, seconds, points = zone
    near = []
    for t in found:
        keys = [k for k in t.keys if start < k[0] < start + seconds]
        keys = [(k[0] - start, *k[1:]) for k in [at(t.keys, start), *keys, at(t.keys, start + seconds - 1e-6)]]   # (just before the end: a car can be in the next place at that very moment)
        closest = min(math.dist(at(keys, s)[1:4], camera(points, s)) for s in (seconds * i / 100 for i in range(101)))
        if closest <= (reach or NEAR[t.kind]):
            near.append((closest, t._replace(keys=keys, does=about(t.does, start, seconds), lamps=about(t.lamps, start, seconds))))
    return [t for _, t in sorted(near, key=lambda n: n[0])]


def shared(places):
    """The cars and people for every place: [thing with the keys of all its places, in route time], and how many each place gets.
    places: [(first moment in route time, [things, nearest first], the earlier place it is the same street as, or None)].
    The places take turns, so none loses more than another; the same street has the very same cars again."""
    slots, got = [], [collections.Counter() for _ in places]
    for kind, most in MOST.items():
        lists = [[t for t in found if t.kind == kind and twin is None] for _, found, twin in places]
        mine = []
        for turn in range(max(map(len, lists), default=0)):
            for p, found in enumerate(lists):
                if turn >= len(found):
                    continue
                t = found[turn]
                slot = next((s for s in mine if s[0] == t.what and p not in s[1]), None)
                if slot is None and len(mine) < most:
                    slot = (t.what, {})
                    mine.append(slot)
                if slot is not None:
                    slot[1][p] = t
                    got[p][kind] += 1
        for p, (_, _, twin) in enumerate(places):
            if twin is not None:
                got[p][kind] = got[twin][kind]
                for _, used in mine:
                    if twin in used:
                        used[p] = used[twin]
        slots += [Thing(kind, what, keys_of(places, used), does_of(places, used), next(iter(used.values())).seats) for what, used in mine]
    return slots, got


def keys_of(places, used):
    keys = []
    for p in sorted(used):
        start = places[p][0]
        if keys:
            keys.append((start, *keys[-1][1:]))   # it stands where it was until the next place it is in, and is there at once
        keys += [(start + k[0], *k[1:]) for k in used[p].keys]
    slim = []
    for i, k in enumerate(keys):                  # of a moment that is there twice with the same place, one
        if not slim or k != slim[-1]:
            slim.append(k)
    return slim


def does_of(places, used):
    does = []
    for p in sorted(used):
        start, mine = places[p][0], used[p].does
        if does and does[-1][1] and not (mine and mine[0][0] == 0):
            does.append((start, 0, 0.0, 0.0, 0.0, 0.0))
        does += [(start + d[0], *d[1:]) for d in mine]
    return does


def lines(t):
    return [" ".join([t.kind, *t.what]), *(["whole"] if t.whole else []), *(["stays"] if t.stays else []), *([" ".join(["open", *t.open])] if t.open else []), *([f"dirt {t.dirt:.1f}"] if t.dirt is not None else []), *([f"wet {t.wet:.1f}"] if t.wet is not None else []), *(["siren"] if t.siren else []), *(["nobody"] if t.nobody else []), *([f"tall {t.tall:.2f}"] if t.tall else []), *(" ".join(["seat", *s]) for s in t.seats), *("lamps {:.2f} {} {} {} {}".format(*l) for l in t.lamps), *("k {:.2f} {:.3f} {:.3f} {:.3f} {:.4f} {:.4f} {:.4f}".format(*k) for k in t.keys),
            *("does {:.2f} {} {:.3f} {:.3f} {:.3f} {:.4f}".format(*d) for d in t.does)]


def record():
    text, keep, zone = [], True, None
    for line in head().splitlines():
        w = line.split()
        if w[:1] == ["zone"]:
            keep = w[1] in RECORDED
        if not keep or w[:1] in (["#"], ["same"], ["begin"]):
            continue
        text.append({"route": "route four-places-record", "traffic": "traffic record\ntrial"}.get(w[0], line))
    return "\n".join(["# Flown once: the game's own traffic on the road and at the coast, written to the run's log. Then: make.py route <log>", *text]) + "\n"


def route(log, instead=None):
    """instead: {place: its cars and people, from its own first second on}, for what is not to be taken from the log."""
    street = [t for _, t in things(open(STREET, encoding="utf-8"))]
    seen, taped = things(log), {}
    for name, seconds, _ in zones(record()):      # (the recording's own times go on from place to place too)
        taped[name] = sum(taped_seconds for _, taped_seconds in taped.values()), seconds
    places, start = [], 0.0
    for zone in zones(head()):
        if zone[0] in RECORDED:
            found = of_place(instead[zone[0]], 0.0, zone) if instead else of_place([t for z, t in seen if z == zone[0]], taped[zone[0]][0], zone)
            if not any(t.kind == "car" for t in found):
                raise SystemExit(f"the log has no cars of the {zone[0]}: it is not the whole flight of `make.py record`")
        else:
            found = of_place(street, 0.0, zone)
        places.append((start, found, next((p for p, z in enumerate(zones(head())[:len(places)]) if z[2] == zone[2]), None)))
        start += zone[1]
    slots, got = shared(places)
    for (name, _, _), (_, found, _), n in zip(zones(head()), places, got):
        print(f"{name}: " + ", ".join(f"{n[k]} of {sum(t.kind == k for t in found)} {word}" for k, word in (("car", "cars"), ("person", "people"))))
    text = [head().rstrip("\n")]
    for t in slots:
        text += lines(t)
    return "\n".join(text) + "\n"


def test():
    made = zones(record())
    assert [z[0] for z in made] == list(RECORDED) and "traffic record" in record() and "same" not in record()
    lies = Thing("person", ("5", "6"), [(0.0, 1, 2, 3, 0, 0, 0)], [(2.0, 9, 1.0, 2.0, 3.0, 0.5), (8.0, 0, 0.0, 0.0, 0.0, 0.0)])
    assert [t for _, t in things(lines(lies))] == [lies]
    assert about(lies.does, 5.0, 10.0) == [(0.0, *lies.does[0][1:]), (3.0, *lies.does[1][1:])] and about(lies.does, 0.0, 1.0) == []
    assert does_of([(0.0,), (30.0,)], {0: lies._replace(does=lies.does[:1]), 1: lies._replace(does=[])}) == [lies.does[0], (30.0, 0, 0.0, 0.0, 0.0, 0.0)]
    street = [t for _, t in things(open(STREET, encoding="utf-8"))]
    sedan = next(t.what[0] for t in street if t.kind == "car")
    log, start = [], 0.0
    for name, seconds, points in made:            # in each place: a car of the city's, one of a model of its own, one that is far away, a broken one
        log += [f"bench route: zone 1 {name} start"]
        x, y, z = points[0][1:4]
        for model, off in ((sedan, 5), (len(name), 9), (77, 900)):
            log += [f"car {model}", f"k {start:.2f} {x + off} {y} {z} 0 0 3.1", f"k {start + seconds + 0.02:.2f} {x + off + 60} {y} {z} 0 0 -3.1"]
        log += ["car 88", "k nan 1 2 3 0 0 0", "bench route: said"]
        start += seconds
    text = route(log)
    got = [t for _, t in things(text.splitlines())]
    cars = [t for t in got if t.kind == "car"]
    assert len(cars) <= MOST["car"] and len(got) - len(cars) <= MOST["person"]
    assert not any(t.what[0] in ("77", "88") for t in cars)
    begin = 0.0
    for name, seconds, points in zones(text):
        for t in (0.0, seconds / 2, seconds - 0.01):
            here = [k for k in cars if math.dist(at(k.keys, begin + t)[1:4], camera(points, t)) < 400]
            assert here, f"no car at {name} after {t} s"
        begin += seconds
    # The city and the night have the same cars at the same moments, where the locked flight has them.
    city = [k for k in got if abs(at(k.keys, 0.0)[1]) < 1500 and abs(at(k.keys, 0.0)[2]) < 1500]
    assert len(city) > 100
    for t in (0.0, 11.3, 29.9):
        for k in city:
            assert math.dist(at(k.keys, t)[1:4], at(k.keys, 30 + t)[1:4]) < 0.05, k.what
        for s in street:                          # (one of the locked flight that is near is there, where it is in that flight)
            if s.kind == "car" and math.dist(at(s.keys, t)[1:4], camera(zones(text)[0][2], t)) < 60:
                assert any(k.what == s.what and math.dist(at(k.keys, t)[1:4], at(s.keys, t)[1:4]) < 0.05 for k in city), s.what
    assert all(a[0] <= b[0] for t in got for a, b in zip(t.keys, t.keys[1:]))
    crowd = lambda n, model: [Thing("car", (str(model + i),), [(0.0, i, 0, 0, 0, 0, 0)]) for i in range(n)]
    slots, n = shared([(0.0, crowd(120, 1), None), (30.0, crowd(120, 1), 0), (60.0, crowd(120, 1000), None), (90.0, crowd(5, 1), None)])
    assert len(slots) == 160 and [c["car"] for c in n] == [80, 80, 80, 5], (len(slots), n)
    print("ok")
    return text


if __name__ == "__main__":
    match sys.argv[1:]:
        case ["record", file]:
            open(file, "w", encoding="utf-8", newline="\n").write(record())
        case ["route", log]:
            open(os.path.join(ROUTES, "four-places.txt"), "w", encoding="utf-8", newline="\n").write(route(open(log, encoding="utf-8", errors="replace")))
        case ["test"]:
            test()
        case _:
            sys.exit(__doc__)
