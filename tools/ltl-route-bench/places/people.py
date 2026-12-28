#!/usr/bin/env python3
"""What the game's own people do in the benchmark's places, written down once and given to ours.

  people.py record <file>   the route to fly once in the game with the game's own traffic: road, coast, downtown, the street at night
  people.py route <log>     that run's log (<run>-route.txt) made into the routes: the flight's street gets the cars and people seen
                            downtown, the other places theirs, boats and aircraft too (places/people-own.txt for the
                            benchmark). Or remake.py, which does all of it
  people.py test            checks both on made-up people

The game makes and takes away its cars and people all the time, most are there for some seconds only. Ours are there from the first
to the last second, so each of them stands for several of the recording, one after the other (`replay`): what is seen in a place is what
was seen when it was recorded, at the same second."""
import collections, math, os, statistics, sys

import benchmark, make

FLIGHT = "virage-downtown-60s-locked.txt"
ALIVE_AT = {"coast": 500}   # (few cars with drivers there: more places are left for those who lie on the beach)
MOST_ALIVE = 450  # (people and animals: the game has room for about 600, and up to 130 more sit in the cars)
MOST_HERE = 1200  # (cars and people of a place; scene.rs: OWN)
OWN_AT = os.path.join(make.HERE, "people-own.txt")
BANDS = (35.0, 70.0, 140.0)   # (m from the camera)
EDGE = 0.94      # (of the recorder's reach: what was first seen farther had been there before; it looks a few times a second. The game makes parked cars at 500 to 525 m on the road and at the deck: that is no edge of the recorder's 600)
FAR = 1500.0     # (m: boats and aircraft are recorded so far; scene.rs)
FAR_BANDS = (*BANDS, 400.0, FAR)
MOST_CARS = 500  # (the game itself has up to 630 at once to 600 m from the camera)
CARS_AT = {"downtown": 640, "night": 620}   # (where that is too few; its people come on top: the lists of what a script owns take 1100 cars and 2000 things)
ANY_CAR = 120.0  # (m from the camera: farther out one car stands for any other)
AT_THE_END = 0.5  # (s)
# (m from the camera: from here on a car isn't drawn at all; most are made to be seen from 350 m, some from 500. 20 m more, times the view distance)
OUT_OF_SIGHT = {"night": (300.0, 420.0), "deck": (513.0, 724.0)}
OUT_OF_SIGHT_BY_DAY = (370.0, 520.0)
HIDDEN = -150.0  # (m: one of ours that is nobody at the moment; scene.rs)
GAP = 0.2        # (seconds between two that are one of ours)
IN_VIEW = math.cos(math.radians(45))   # (a wide screen at the field of view of 50 sees 40 degrees to each side)
CAR = 4.0        # (m between the middles of two cars that would stand in each other)
SAME_LOOK = 40.0  # (m: a car that comes nearer keeps its own paint, signs and load; farther out this would cost downtown a seventh of its cars)
SAME_FACE = 50.0  # (m: who comes no nearer to the camera can be anybody)
FLIES = 1     # (an activity's word for a bird on the wing; scene.rs)
MOST_WHOLE = 115  # (people and birds of the game's full kind: it has 150 places for several of their parts, and one build stopped at 135 of ours)
NEAR = 160.0      # (m: farther than this from the camera nobody has to be of the full kind)
# (m from the camera: the game gives nobody a body farther away, 250 times how far it draws there: read in its code, and out to the 200 m that are watched it fits)
NOTICED = {"night": 200.0, "deck": 350.0}
NOTICED_ELSEWHERE = 250.0
MADE_THERE = 185.0  # (m: who is first seen nearer in the picture comes there in the game itself; farther out they were there before, the recorder looks no farther than 200 m: in four recordings a crowd is first seen at 190 to 200 m, and few from 165 on)
MOST_BIRDS = 50   # (on the wing at once)
IN_A_BUS = 12.0   # (m from its middle)
HOLD = 30   # (seconds: the game fills each place with people, and they get round to what they do)


def later():
    """The places that make.py does not record, after its own: [(route file, zone)]."""
    return [(FLIGHT, "downtown"), ("four-places.txt", "night"), ("deck-spin-locked.txt", "deck")]


def record():
    lines = make.record().splitlines() + [l for p in later() for l in benchmark.part(*p)]
    return "\n".join(f"hold {HOLD}" if l.startswith("hold ") else f"settle {HOLD}" if l.startswith("settle ") else l for l in lines) + "\n"


def box(path, wider=0.0):
    return [f(p[i] for p in path) + w for f, w in ((min, -wider), (max, wider)) for i in (0, 1)]


BOXES = {}


def box_of(o):
    k = BOXES.get(id(o.keys))
    if k is None or k[0] is not o.keys:
        k = BOXES[id(o.keys)] = o.keys, box([k[1:3] for k in o.keys])
    return k[1]


def touch(a, b):
    return a[0] <= b[2] and b[0] <= a[2] and a[1] <= b[3] and b[1] <= a[3]


def seen_at(t, zone, there=lambda s: True, bands=None):
    """Where somebody is for the camera: {(second, band)}; those beside or behind it have bands of their own."""
    bands = bands or BANDS
    _, seconds, points = zone
    cells = set()
    for s in range(int(seconds) + 1):
        if not there(s):
            continue
        after = next((p for p in points if p[0] >= s), points[-1])
        before = [p for p in points if p[0] <= s][-1]
        part = (s - before[0]) / (after[0] - before[0]) if after[0] > before[0] else 0.0
        x, y, yaw = (before[i] + (after[i] - before[i]) * part for i in (1, 2, 5))
        p, turn = make.at(t.keys, s), math.radians(yaw)
        x, y = p[1] - x, p[2] - y
        far = math.hypot(x, y)
        band = next((n for n, most in enumerate(bands) if far <= most), None)
        if band is not None:
            cells.add((s, band if y * math.cos(turn) - x * math.sin(turn) >= far * IN_VIEW else band + len(bands)))
    return cells


def in_view(cells):
    """{second: how many are in the picture}"""
    return collections.Counter(s for one in cells for s, band in one if band < len(BANDS))


def moves(t):
    return any(math.dist(t.keys[0][1:4], k[1:4]) > 0.5 for k in t.keys)


def in_the_way(t, things, first, last, apart):
    """Is a car, or another person closer than `apart`, to where t stands at some time from first to last?"""
    x, y, z = t.keys[0][1:4]
    for o in things:
        room = CAR if o.kind == "car" else apart
        if o is t or not touch((x - room, y - room, x + room, y + room), box_of(o)):
            continue
        a, b = max(first, o.keys[0][0]), min(last, o.keys[-1][0])
        if a <= b and any(math.dist(make.at(o.keys, a + (b - a) * i / 20)[1:4], (x, y, z)) < room for i in range(21)):
            return True
    return False


def worth(t, zone):
    """The seconds it is there, near ones for more; in the picture for all, beside it for a fifth."""
    return sum((1.0 / (1 + band % len(FAR_BANDS))) * (1.0 if band < len(FAR_BANDS) else 0.2) for _, band in seen_at(t, zone, lambda s: t.keys[0][0] - 0.5 <= s <= t.keys[-1][0] + 0.5, FAR_BANDS))


def nearest(t, zone):
    """How near it comes to the camera in the picture, in m, looked at each second. (Not while it waits under the ground.)"""
    return min((math.dist(make.at(t.keys, s)[1:4], make.camera(zone[2], s)) for s, band in seen_at(t, zone, lambda s: t.keys[0][0] - 0.5 <= s <= t.keys[-1][0] + 0.5 and make.at(t.keys, s)[3] > HIDDEN / 2, FAR_BANDS) if band < len(FAR_BANDS)), default=math.inf)


def at_once(spans):
    """How many of these [(first, last)] are there at the same time at most."""
    ends, most, now = sorted([(a, 1) for a, _ in spans] + [(b + GAP, -1) for _, b in spans]), 0, 0
    for _, step in ends:
        now += step
        most = max(most, now)
    return most


def stays(t):
    """Somebody who is at one activity the whole time, at one spot: the game makes such a one already at it (scene.rs, `Car::stays`)."""
    return t.kind == "person" and len(t.does) == 1 and t.does[0][1] not in (0, FLIES) and t.does[0][0] <= t.keys[0][0] + 1.0 and all(math.dist(t.keys[0][1:4], k[1:4]) < 1.0 for k in t.keys)


def at_it_already(t):
    """Somebody who came up and stood there until the recorder saw what they were about, up to 2.5 s later: they were at it from the first. Ours stood
    there stiffly first, and three who sit in a pool on a roof swam about in it."""
    if t.kind == "person" and t.does and t.does[0][1] not in (0, FLIES):
        first, begins = t.keys[0], t.does[0][0]
        if first[0] < begins <= first[0] + 2.5 and all(math.dist(first[1:3], k[1:3]) < 0.3 for k in t.keys if k[0] <= begins):
            return t._replace(does=[(first[0], *t.does[0][1:]), *t.does[1:]])
    return t


def pieces(t):
    """Somebody the game has no place left for as a full one, who would do nothing they are told: at each of their activities one of ours
    who was made at it, and one who has none in between."""
    if t.stays or not t.does:
        return [t]
    if not moves(t):   # (each piece can be somebody else: they would change before everybody's eyes)
        return [longest(t)]
    ends, found = [t.keys[0][0], *(d[0] for d in t.does if t.keys[0][0] < d[0] < t.keys[-1][0]), t.keys[-1][0]], []
    for first, last in zip(ends, ends[1:]):
        if last - first < 1.0:
            continue
        keys = [make.at(t.keys, first), *(k for k in t.keys if first < k[0] < last), make.at(t.keys, last)]
        one = t._replace(keys=keys, does=[(d[0] + first, *d[1:]) for d in make.about(t.does, first, last - first)])
        found.append(one._replace(stays=stays(one)))
    return found


def one_person(walk):
    """Somebody the game took away and made again at the same spot at once (up to 2 s later) is one of ours, not two who come and go."""
    found = []
    for t in sorted(walk, key=lambda t: t.keys[0][0]):
        begin = t.keys[0]
        n = next((n for n, o in enumerate(found) if o.what[0] == t.what[0] and 0 < begin[0] - o.keys[-1][0] < 2 and math.dist(o.keys[-1][1:4], begin[1:4]) < 1 + 1.5 * (begin[0] - o.keys[-1][0])), None)
        if n is None:
            found.append(t)
        else:
            # (what they are about goes on, unless it is another thing)
            does = [d for i, d in enumerate(t.does) if i or not found[n].does or d[1] != found[n].does[-1][1]]
            found[n] = found[n]._replace(keys=[*found[n].keys, *t.keys], does=[*found[n].does, *does])
    return found


def glimpse(t, end=math.inf):
    """Somebody the game made and took away again at once: one such look, held for 9 s, had a man hang in the air (he was not on the ground yet).
    Who does nothing in that time is not worth two seconds: nobody would know what they are about. (Who is there as the place `end`s was not
    taken away: 27 people came up at the coast in its last second.)"""
    about = moves(t) or any(d[1] for d in t.does)
    if about and t.keys[-1][0] > end - 0.5:
        return False
    return t.keys[-1][0] - t.keys[0][0] < (1.0 if about else 2.0)


def there_before(t, things, zone, room):
    """Somebody the recorder saw only from the end of its reach on (MADE_THERE) is there before the camera could notice them, and who was
    last seen there until it can't any more. Who walks comes when they set off and goes when they arrive: nobody stood there in the film."""
    if moves(t):
        return t
    noticed, points, near = NOTICED.get(zone[0], NOTICED_ELSEWHERE), zone[2], {}

    def seen(place, s):
        a, b = next(((a, b) for a, b in zip(points, points[1:]) if s <= b[0]), points[-2:])
        c = make.camera(points, s)
        x, y, turn = place[0] - c[0], place[1] - c[1], math.radians(a[5] + ((b[5] - a[5] + 180) % 360 - 180) * min(max((s - a[0]) / (b[0] - a[0]), 0.0), 1.0))
        far = math.hypot(x, y)
        return far < noticed and y * math.cos(turn) - x * math.sin(turn) >= far * IN_VIEW

    def free(key, a, b):
        if key not in near:
            x, y = key[1:3]
            # (those who were that close beside them then are company, not in the way)
            company = lambda o: o.kind == "person" and o.keys[0][0] - 0.6 <= key[0] <= o.keys[-1][0] + 0.6 and math.dist(make.at(o.keys, key[0])[1:4], key[1:4]) < room
            near[key] = [o for o in things if o is not t and touch((x - CAR, y - CAR, x + CAR, y + CAR), box_of(o)) and not company(o)]
        return not in_the_way(t._replace(keys=[key]), near[key], a, b, room)

    first, last, begins, ends = t.keys[0][0], t.keys[-1][0], t.keys[0], t.keys[-1]
    far = lambda key: math.dist(key[1:3], make.camera(points, key[0])[:2]) >= MADE_THERE
    while far(begins) and first > 0 and seen(begins[1:4], first) and free(begins, max(first - 0.5, 0.0), first):
        first = max(first - 0.5, 0.0)
    while far(ends) and last < zone[1] and seen(ends[1:4], last) and free(ends, last, min(last + 0.5, zone[1])):
        last = min(last + 0.5, zone[1])
    keys = [(first, *begins[1:]), *t.keys[1:-1], (last, *ends[1:])]
    does = [((first if i == 0 and d[0] <= begins[0] + 1.0 else d[0]), *d[1:]) for i, d in enumerate(t.does)]
    return t._replace(keys=[k for i, k in enumerate(keys) if i == 0 or k[0] > keys[i - 1][0]], does=does)


def longest(t):
    """An animal at the activity it is at for the longest time: a bird that pecks, looks up and pecks again would else be three of ours."""
    time = collections.Counter()
    for d, until in zip(t.does, [*(d[0] for d in t.does[1:]), t.keys[-1][0]]):
        time[d[1]] += until - d[0] if d[1] else 0
    if not any(time.values()):
        return t
    one = t._replace(does=[(t.keys[0][0], *next(d for d in t.does if d[1] == time.most_common(1)[0][0])[1:])])
    return one._replace(stays=stays(one))


def drivers(cars):
    """{model: who is mostly at the wheel of it}."""
    who = collections.defaultdict(collections.Counter)
    for t in cars:
        for seat in t.seats:
            if int(seat[0]) == -1:
                who[t.what[0]][tuple(seat)] += 1
    return {model: (min(seen, key=lambda s: (-seen[s], s)),) for model, seen in who.items()}


def none_stiff(feet, zone):
    """Who is of the simple kind and at nothing (animals: the people were left out before) stands there stiffly. They become full ones, the
    nearest first, as far as there is room; of the others those who come near enough to be seen are left out."""
    stiff = sorted((t for t in feet if not (t.whole or t.stays or any(d[1] for d in t.does))), key=lambda t: nearest(t, zone))
    full = {id(t) for t in stiff[:max(MOST_WHOLE - sum(t.whole for t in feet), 0)]}
    out = {id(t) for t in stiff if id(t) not in full and nearest(t, zone) < NEAR}
    return [t._replace(whole=True) if id(t) in full else t for t in feet if id(t) not in out]


def alike(t, zone=None, sort=()):
    """What one of ours can be one after the other: things of one model, at one activity if they were made at it. A person who never comes near
    the camera is anybody at that activity: the game has room for so few people that far more of them are there this way."""
    if zone and t.kind == "person" and not t.whole and t.what[0] not in sort and nearest(t, zone) > SAME_FACE:
        return ("anybody", t.does[0][1] if t.stays else 0)
    # (far off a car can be any other: with one of ours for each model, a quarter of downtown's far cars were not there while ours waited)
    if zone and t.kind == "car" and t.what[0] not in sort and not (t.seats or t.open or t.siren) and nearest(t, zone) > ANY_CAR:
        return ("any car", moves(t))
    # (nothing opens or shuts a door or a roof of ours)
    if t.open or t.siren:
        return (*t.what, "open", *t.open, t.siren)
    # (a car that comes near keeps its paint, signs and load: only one that looks the same can be it before or after)
    if zone and t.kind == "car" and nearest(t, zone) < SAME_LOOK:
        return t.what
    return (t.what[0], t.does[0][1] if t.stays else 0)


def enough(things, worth, most, positive=True, alike=alike):
    """Of the things of a recording those that `most` of ours can stand for, one after the other: what is seen near and long comes first."""
    kept, need, total = collections.defaultdict(list), {}, 0
    for value, t in sorted(((worth[id(t)], t) for t in things), key=lambda v: -v[0]):
        spans = [(k.keys[0][0], k.keys[-1][0]) for k in kept[alike(t)]] + [(t.keys[0][0], t.keys[-1][0])]
        now = at_once(spans)
        if (value > 0 or not positive) and total + now - need.get(alike(t), 0) <= most:
            total += now - need.get(alike(t), 0)
            need[alike(t)] = now
            kept[alike(t)].append(t)
    return [t for one in kept.values() for t in one]


def from_out_of_sight(t, zone):
    """A car the game made where it is just not drawn yet comes from there: the recorder first saw it a moment later. A car is drawn the more
    the nearer it is, within the last 20 m of its distance (OUT_OF_SIGHT); one of ours that comes up inside them would be half there at once."""
    first = t.keys[0]
    away = lambda k: math.dist(k[1:4], make.camera(zone[2], k[0]))
    end = next((end for end in OUT_OF_SIGHT.get(zone[0], OUT_OF_SIGHT_BY_DAY) if end - 30.0 < away(first) < end + 10.0), None)
    if end is None or first[0] <= 0.0:
        return t
    then = next((k for k in t.keys if k[0] - first[0] >= 0.15), first)
    speed = [(then[i] - first[i]) / (then[0] - first[0]) if then is not first else 0.0 for i in (1, 2, 3)]
    for n in range(1, 16 if moves(t) else 41):
        s = max(round(first[0] - 0.1 * n, 2), 0.0)
        key = (s, *(first[i] + speed[i - 1] * (s - first[0]) for i in (1, 2, 3)), *first[4:])
        if away(key) >= end + 10.0:
            return t._replace(keys=[key, *t.keys], lamps=((s, *t.lamps[0][1:]), *t.lamps[1:]) if t.lamps else t.lamps)
        if s <= 0.0:
            break
    return t


def from_start_to_end(t, seconds):
    """One that was there in the first or last second is there from the start or to the end: the recorder looks at each a few times a second."""
    keys = list(t.keys)
    for edge, near, inner in ((0.0, 0, 1), (seconds, -1, -2)):
        a = keys[near]
        if len(keys) > 1 and 0 < abs(a[0] - edge) < 1.0 and (a[0] > edge) == (near == 0):
            b = keys[inner]
            far = (edge - a[0]) / (b[0] - a[0]) if abs(b[0] - a[0]) > 0.05 and math.dist(a[1:4], b[1:4]) / abs(b[0] - a[0]) < 60 else 0.0
            keys.insert(0 if near == 0 else len(keys), (edge, *(a[i] + (b[i] - a[i]) * far for i in (1, 2, 3)), *a[4:]))
    does = [(0.0, *d[1:]) if i == 0 and 0 < d[0] < 1.0 else d for i, d in enumerate(t.does)]
    return t._replace(keys=keys, does=does, lamps=tuple((0.0, *l[1:]) if i == 0 and 0 < l[0] < 1.0 else l for i, l in enumerate(t.lamps)))


def replay(things, zone, most, room, others=(), reach=140.0, counts=lambda t: 1.0, sort=()):
    """Ours that together do what the things of a recording did, each when and where it was: [thing]. The game makes and takes away its cars
    and people all the time, ours are there from the first second to the last. So one of ours is one of them, then another of the same model.
    In between it waits far under the ground."""
    seconds = zone[1]
    clipped = []
    for t in things:
        t = from_start_to_end(t, seconds)
        first, last = max(t.keys[0][0], 0.0), min(t.keys[-1][0], seconds)
        if last > first:
            keys = [make.at(t.keys, first), *(k for k in t.keys if first < k[0] < last), make.at(t.keys, last)]
            about = lambda what: tuple((d[0] + first, *d[1:]) for d in make.about(what, first, last - first))
            clipped.append(t._replace(keys=[(round(k[0], 2), *k[1:]) for k in keys], does=list(about(t.does)), lamps=about(t.lamps)))
            clipped[-1] = clipped[-1]._replace(stays=t.stays and any(d[1] for d in clipped[-1].does[:1]))
    kinds = {id(t): alike(t, zone, sort) for t in clipped}
    like = lambda t: kinds[id(t)]
    ours, value = collections.defaultdict(list), {id(t): worth(t, zone) * counts(t) for t in clipped}
    for t in sorted(enough(clipped, value, most, alike=like), key=lambda t: t.keys[0][0]):
        free = [one for one in ours[like(t)] if one[-1].keys[-1][0] + GAP <= t.keys[0][0]]
        # (the one with the same clothes, then the one that has been free for the shortest time)
        one = max(free, key=lambda one: (one[-1].what == t.what, one[-1].keys[-1][0]), default=None)
        if one is None:
            ours[like(t)].append([t])
        else:
            one.append(t)
    # (the most seen first: a build where the game's limits can't be lifted leaves out the last, scene.rs)
    # (it looks like the one of them that is seen most)
    looks = lambda one: max(one, key=lambda t: value[id(t)])
    return [join(one, [*clipped, *others], zone, room, reach)._replace(what=looks(one).what, tall=looks(one).tall, dirt=looks(one).dirt, wet=looks(one).wet) for one in sorted(sum(ours.values(), []), key=lambda one: -sum(value[id(t)] for t in one))]


def reach(log):
    """{kind: how far from the camera a recording has them, in m}"""
    w = next((l.split() for l in log if l.startswith("bench route: recorded cars to ")), None)
    return {"car": float(w[5]), "person": float(w[9])} if w else {"car": 140.0, "person": 140.0}


def join(one, things, zone, room, reach):
    """One of ours that is these, one after the other. What stood where the recorder's reach ends when it was first seen had been there before,
    and stays when it was last seen there; what stood nearer came or went at that moment."""
    keys, does, lamps, seconds = [], [], [], zone[1]
    edge = lambda t, s: math.dist(make.at(t.keys, s)[1:4], make.camera(zone[2], s)) > EDGE * reach
    for n, t in enumerate(one):
        first, last = t.keys[0][0], t.keys[-1][0]
        free = one[n - 1].keys[-1][0] if n else 0.0
        until = one[n + 1].keys[0][0] if n + 1 < len(one) else seconds
        if not moves(t):
            if edge(t, first) and not in_the_way(t, things, free, first, room):
                first = keys[-1][0] if keys else 0.0
            if until == seconds and edge(t, last) and not in_the_way(t, things, last, until, room):
                last = seconds
        hidden = lambda s: (s, *t.keys[0][1:3], HIDDEN, *t.keys[0][4:])
        if first > (keys[-1][0] if keys else 0.0):
            keys += [hidden(keys[-1][0] if keys else 0.0), hidden(first)]
        keys += [(first, *t.keys[0][1:]), *t.keys[1:-1], (last, *t.keys[-1][1:])]
        does += [((first if i == 0 and d[0] <= t.keys[0][0] else d[0]), *d[1:]) for i, d in enumerate(t.does)] or ([(first, 0, 0.0, 0.0, 0.0, 0.0)] if does else [])
        lamps += t.lamps or ([(first, 0, 0, 0, 0)] if lamps else [])
        if last <= seconds - AT_THE_END:
            does += [(last, 0, 0.0, 0.0, 0.0, 0.0)] if t.does else []
            lamps += [(last, 0, 0, 0, 0)] if t.lamps else []
    last = keys[-1][0]
    # (the recorder's last look was up to 0.2 s before the end: who was there then is there to the end, else all are gone in the last picture)
    if seconds - AT_THE_END < last < seconds:
        keys.append((seconds, *keys[-1][1:]))
    elif last < seconds:
        keys += [(last, *keys[-1][1:3], HIDDEN, *keys[-1][4:]), (seconds, *keys[-1][1:3], HIDDEN, *keys[-1][4:])]
    return one[0]._replace(keys=keys, does=does, lamps=tuple(lamps), seats=next((t.seats for t in one if t.seats), ()))


def drawn(t):
    """Whether the game ever drew somebody. Two of three who only stood there downtown it never did: they are behind walls. Ours, there for
    longer, were seen standing stiffly where normal play has nobody."""
    return t.kind != "person" or t.tall > 0 and (t.shown is None or t.shown < t.keys[-1][0])


def from_shown(t):
    """Somebody from the moment on when the game has them drawn. Until then it keeps them going without a body (its kind 3, never seen in 7567
    looks of normal play); then they come up and fade in, also in the open, and they stay till they are gone. Ours were there from the first look
    on: 44 people and 160 animals too many downtown."""
    if t.kind != "person" or t.shown is None or t.shown <= t.keys[0][0] + 0.3:
        return t
    before = [d for d in t.does if d[0] <= t.shown][-1:]
    return t._replace(keys=[make.at(t.keys, t.shown), *(k for k in t.keys if k[0] > t.shown)], does=[(t.shown, *d[1:]) for d in before] + [d for d in t.does if d[0] > t.shown])


def not_put(t):
    """Somebody the game puts elsewhere at once, 2 to 12 m, as it takes them to their activity: they count from there on (or till then, if that
    is longer). They were taken for people on a boat and left out: ten of one night, 76 m from the camera and farther."""
    fast = [i for i, (a, b) in enumerate(zip(t.keys, t.keys[1:])) if b[0] - a[0] > 0.1 and math.dist(a[1:3], b[1:3]) / (b[0] - a[0]) > 5]
    if t.kind != "person" or len(fast) != 1:
        return t
    before, after = t.keys[:fast[0] + 1], t.keys[fast[0] + 1:]
    if before[-1][0] - before[0][0] > after[-1][0] - after[0][0]:
        return t._replace(keys=before, does=[d for d in t.does if d[0] <= before[-1][0]])
    start = after[0][0]
    return t._replace(keys=after, does=[(max(d[0], start), *d[1:]) for d in [d for d in t.does if d[0] <= start][-1:] + [d for d in t.does if d[0] > start]])


def recorded(log, which="person"):
    """{zone: its people as seen, or its animals, or its cars, boats and aircraft, in the zone's own seconds}."""
    sort, found, start = sorts(log), {}, 0.0
    all_of_it = make.things(log)
    # (an older recording doesn't say who was drawn)
    if any(t.tall for _, t in all_of_it):
        all_of_it = [(z, not_put(from_shown(t)) if sort.get(t.what[0]) != "animal" else from_shown(t)) for z, t in all_of_it if drawn(t)]
    seen = [x for x in all_of_it if which == ("animal" if sort.get(x[1].what[0]) == "animal" else x[1].kind)]
    for zone in make.zones(record()):
        found[zone[0]] = [t._replace(keys=[(k[0] - start, *k[1:]) for k in t.keys], does=[(d[0] - start, *d[1:]) for d in t.does], lamps=tuple((l[0] - start, *l[1:]) for l in t.lamps)) for z, t in seen if z == zone[0]]
        start += zone[1]
    return found


def lead(log):
    """{zone: how many seconds before its timing the recorder began (scene.rs, LEAD_IN)}"""
    cars, people = recorded(log, "car"), recorded(log)
    return {z[0]: max((-t.keys[0][0] for t in cars[z[0]] + people[z[0]]), default=0.0) if any(t.keys[0][0] < 0 for t in cars[z[0]] + people[z[0]]) else 0.0 for z in make.zones(record())}


def delayed(t, by):
    """The same so many seconds later."""
    return t._replace(keys=[(round(k[0] + by, 2), *k[1:]) for k in t.keys], does=[(round(d[0] + by, 2), *d[1:]) for d in t.does], lamps=tuple((round(l[0] + by, 2), *l[1:]) for l in t.lamps))


def sooner(zone, by):
    """The place with so many seconds before it, the camera at its start."""
    name, seconds, points = zone
    return (name, seconds + by, [[0.0, *points[0][1:]]] * (by > 0) + [[p[0] + by, *p[1:]] for p in points])


def sorts(log):
    """{model: boat, jet-ski, helicopter, plane or animal}, for those a recording says it of."""
    return {m: l.split()[4].rstrip(":") for l in log if l.startswith("bench route: recorded sort ") for m in l.split("models")[1].split()}


def on_the_ground(animal):
    """One that stays where it is above the water, as birds that sit or peck: nothing says yet how one that flies moves its wings,
    or one that runs its legs. One seen for a moment only may be flying."""
    first = animal.keys[0][1:4]
    return first[2] > 0 and animal.keys[-1][0] - animal.keys[0][0] > 1 and all(math.dist(first, k[1:4]) < 0.5 for k in animal.keys)


def birds(animals):
    """The models that fly: one of them went up or down by more than 4 m above the ground, in any place."""
    way = lambda t: [k[3] for k in t.keys if k[3] > 1]
    return {t.what[0] for all_of in animals.values() for t in all_of if way(t) and max(way(t)) - min(way(t)) > 4}


def on_the_wing(t):
    """A bird's flight, from where it is first fast to where it is last: what is told to the game is that it flies (scene.rs, FLIES); none: it doesn't."""
    fast = [i for i, (a, b) in enumerate(zip(t.keys, t.keys[1:])) if b[0] > a[0] and math.dist(a[1:4], b[1:4]) / (b[0] - a[0]) > 2.5 and min(a[3], b[3]) > 1]
    if not fast or t.keys[fast[-1] + 1][0] - t.keys[fast[0]][0] < 1.0:
        return None
    keys = t.keys[fast[0]:fast[-1] + 2]
    return t._replace(keys=keys, does=[(keys[0][0], FLIES, *keys[0][1:4], 0.0)])


def junctions(log):
    """{zone: its traffic lights as recorded: `lights <junction> <second> <ms into its cycle at 0>`}."""
    found, zone = collections.defaultdict(list), None
    for l in log:
        w = l.split()
        if len(w) >= 6 and w[:3] == ["bench", "route:", "zone"] and w[-1] == "start":
            zone = w[4]
        elif w[:1] == ["lights"] and len(w) == 4:
            found[zone].append(l.strip())
    return found


def flight(things, lights=()):
    """The locked flight with these cars and people in place of its own."""
    lines = benchmark.read(FLIGHT)
    top = lines[:next(i for i, l in enumerate(lines) if l.split()[:1] in (["car"], ["person"]))]
    return "\n".join([l for l in top if l.split()[:1] != ["lights"]] + list(lights) + [l for t in things for l in make.lines(t)]) + "\n"


def write(name, text):
    with open(f"{make.ROUTES}/{name}", "w", encoding="utf-8", newline="\n") as f:
        f.write(text)


def carried(t):
    """Somebody on a boat, or a bird that flies: too fast for their feet."""
    return any(b[0] - a[0] > 0.1 and math.dist(a[1:3], b[1:3]) / (b[0] - a[0]) > 5 for a, b in zip(t.keys, t.keys[1:]))


def turned(k):
    """What stands like this key: its right, ahead and up in the world, as rows of x, y and z."""
    (sp, cp), (sr, cr), (sy, cy) = ((math.sin(a), math.cos(a)) for a in k[4:7])
    return ((cy * cr - sy * sp * sr, -sy * cp, cy * sr + sy * sp * cr), (sy * cr + cy * sp * sr, cy * cp, sy * sr - cy * sp * cr), (-cp * sr, sp, cp * cr))


def spot_in(k, v):
    """Where somebody is in a vehicle: [m to its right, ahead, up]."""
    return [sum(row[j] * (k[i + 1] - v[i + 1]) for i, row in enumerate(turned(v))) for j in range(3)]


def on_spot(spot, v):
    """Where that spot of the vehicle is in the world."""
    return [v[i + 1] + sum(a * b for a, b in zip(row, spot)) for i, row in enumerate(turned(v))]


def passenger(t, vehicles):
    """Somebody at an activity in a bus that drives, or none. The game has them on one spot of it to the mm (from their second look on), so their way is
    the bus's own with that spot: ours can't slide in it. They are at their activity to the end, as somebody who is made at it."""
    about = longest(t)
    if not any(d[1] not in (0, FLIES) for d in about.does):
        return None
    for v in vehicles:
        first, last = max(t.keys[0][0], v.keys[0][0]), min(t.keys[-1][0], v.keys[-1][0])
        mine = [k for k in t.keys if first <= k[0] <= last]
        if len(mine) < 4 or not moves(v):
            continue
        spots = [spot_in(k, make.at(v.keys, k[0])) for k in mine]
        spot = [statistics.median(s[i] for s in spots) for i in range(3)]
        if math.hypot(*spot) > IN_A_BUS or sum(math.dist(s, spot) < 0.05 for s in spots) < 0.8 * len(spots):
            continue
        yaw = statistics.median((k[6] - make.at(v.keys, k[0])[6] + math.pi) % math.tau - math.pi for k in mine)
        way = [make.at(v.keys, first), *(k for k in v.keys if first < k[0] < last), make.at(v.keys, last)]
        keys = [(k[0], *on_spot(spot, k), 0.0, 0.0, (k[6] + yaw + math.pi) % math.tau - math.pi) for k in way]
        return about._replace(keys=keys, does=[(first, *about.does[0][1:])], stays=True, whole=False)
    return None


def on_foot_or_aboard(found, vehicles):
    """(those on their own feet, those who ride standing in a bus): it may drive slower than somebody `carried`, so all who move are asked about."""
    riders = [passenger(t, vehicles) if moves(t) else None for t in found]
    return [t for t, r in zip(found, riders) if not r and not carried(t)], [(t, r) for t, r in zip(found, riders) if r]


def route(log):
    people, animals, cars, own = recorded(log), recorded(log, "animal"), recorded(log, "car"), {}
    sort, far, fliers, early = sorts(log), reach(log), birds(animals), lead(log)
    if not all(people[z] for z in ("road", "coast", "downtown", "night")):
        raise SystemExit("a place has no people in the log: it is not the whole flight of `people.py record`")
    driven = drivers(t for found in cars.values() for t in found)
    for zone in make.zones(record()):
        name = zone[0]
        by = early[name]
        zone = sooner(zone, by)
        people[name], animals[name], cars[name] = ([delayed(t, by) for t in found[name]] for found in (people, animals, cars))
        # (the recorder found nobody in one that passes 20 m away: nothing drives by itself where it is seen)
        cars[name] = [t._replace(seats=driven[t.what[0]]) if moves(t) and not t.seats and t.what[0] in driven and nearest(t, zone) < SAME_FACE else t for t in cars[name]]
        cars[name] = [from_out_of_sight(t, zone) for t in cars[name]]
        # (what flies is few and far: it would be the first left out)
        flies = lambda t: sort.get(t.what[0]) in ("helicopter", "plane")
        ours = replay([t for t in cars[name] if flies(t)], zone, CARS_AT.get(name, MOST_CARS), CAR, reach=far["car"])
        ours += replay([t for t in cars[name] if not flies(t)], zone, CARS_AT.get(name, MOST_CARS) - len(ours), CAR, reach=far["car"], sort=sort)
        ours = [t._replace(nobody=moves(t) and t.what[0] not in driven) for t in ours]
        wings = [w for w in map(on_the_wing, (t for t in animals[name] if t.what[0] in fliers)) if w]
        fly = replay(wings, zone, MOST_BIRDS, 0.0, reach=far["person"])
        # (those who come nearest and go about are of the full kind, as many as the game has places for: others do nothing they are told later)
        driving = [t for t in cars[name] if moves(t)]
        feet, riders = on_foot_or_aboard(people[name], driving)
        walk = [t._replace(stays=stays(t)) for t in map(at_it_already, one_person(feet)) if not glimpse(t, zone[1])]
        walk = [t._replace(stays=stays(t)) for t in (there_before(t, [*walk, *driving], zone, 0.8) for t in walk)]
        close = {id(t): -nearest(t, zone) for t in walk}
        # (who goes about first, however far away: of the others none takes a step)
        near = enough([t for t in walk if not t.stays and (moves(t) or close[id(t)] > -NEAR)], {id(t): close[id(t)] + 1e6 * moves(t) for t in walk}, MOST_WHOLE - len(fly), positive=False)
        whole = replay([t._replace(whole=True) for t in near], zone, MOST_WHOLE - len(fly), 0.8, [*walk, *driving], far["person"])
        chosen = {id(t) for t in near}
        feet = [t._replace(whole=True) for t in fly + whole]
        # (a person counts for as much as three animals)
        # (one of the simple kind who is at nothing stands there with stiff arms, seen by the fault finder in ten of them: rather nobody there)
        rest = [piece for t in walk if id(t) not in chosen for piece in pieces(t) if piece.stays]
        aboard = [p for t, p in riders if not glimpse(t, zone[1]) and nearest(p, zone) < NEAR]
        rest += aboard
        print(f"{name}: passengers: {len(aboard)}")
        feet += replay(rest + [longest(t) for t in animals[name] if on_the_ground(t)], zone, ALIVE_AT.get(name, MOST_ALIVE) - len(feet), 0.8, [*near, *driving], far["person"], lambda t: 1.0 if sort.get(t.what[0]) == "animal" else 3.0, sort)
        # (the last ones are left out where the game has no room for all, scene.rs: those the camera never sees, or from far away only)
        feet = sorted(none_stiff(feet, zone), key=lambda t: nearest(t, zone) > 110)
        print(f"{name}: {len(whole)} of the full kind for {len(near)} who come nearer than {max((-close[id(t)] for t in near if not moves(t)), default=0):.0f} m; {len(rest)} others, {sum(t.stays for t in rest)} of them at one activity; ours: {sum(t.stays for t in feet)}")
        print(f"{name}: birds on the wing: {len(wings)}")
        own[name] = [delayed(t, -by) for t in ours + feet]
        for what, seen, mine in (("cars, boats and aircraft", cars[name], ours), ("people and animals", people[name] + animals[name], feet)):
            game, now = ([sum(max(0.0, min(s + 1, k[-1][0]) - max(s, k[0][0])) > 0 and make.at(k, s + 0.5)[3] > HIDDEN / 2 for k in (t.keys for t in things)) for s in range(0, int(zone[1]), 5)] for things in (seen, mine))
            print(f"{name}: {what}: {len(mine)} of ours for {len(seen)}; there each 5 s, the game's own / ours: " + ", ".join(f"{a}/{b}" for a, b in zip(game, now)))
    lights = junctions(log)
    write(FLIGHT, flight(own["downtown"], lights["downtown"]))
    with open(OWN_AT, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(["# Which cars, boats and aircraft and who is in each place of the benchmark after the flight, their seconds from the place's start. Made by places/people.py.",
                           *(l for name in own if name != "downtown" for l in [f"zone {name} 0", *lights[name], *(l for t in own[name] for l in make.lines(t))])]) + "\n")


def test():
    zones = make.zones(record())
    assert [z[0] for z in zones] == ["road", "coast", "downtown", "night", "deck"] and "same" not in record() and "traffic record" in record()
    k = lambda t, x, y=0.0, yaw=0.0: (t, x, y, 0.0, 0.0, 0.0, yaw)
    someone = lambda keys, does=(): make.Thing("person", ("1", "7"), keys, list(does))
    sits = lambda s, x: (s, 5, x, 0.0, 0.0, 0.0)
    # Two of one model that were there one after the other are one of ours, with the clothes of the first; a third at the same time is another one.
    assert [glimpse(someone([k(0.0, 0.0), k(s, 0.0)], does)) for s, does in ((0.9, [sits(0.0, 0.0)]), (1.0, [sits(0.0, 0.0)]), (1.9, []), (2.0, []))] == [True, False, True, False]
    assert [glimpse(someone([k(29.3, 0.0), k(29.8, 0.0)], does), 30.0) for does in ([sits(29.3, 0.0)], [])] == [False, True]
    zone = ("a", 30.0, [[0.0, 0, 0, 0, 0, 0], [30.0, 0, 0, 0, 0, 0]])     # (it looks north)
    van = lambda *seats: make.Thing("car", ("9",), [k(0.0, 0.0)], [], seats)
    assert drivers([van(("-1", "3", "0")), van(("-1", "4", "0"), ("0", "5", "0")), van(("-1", "4", "0")), van()]) == {"9": (("-1", "4", "0"),)}
    crab, crowd = [someone([k(0.0, 0.0, y), k(30.0, 0.0, y)]) for y in (20.0, 9.0)], [someone([k(0.0, 0.0, 50.0)])._replace(whole=True)] * MOST_WHOLE
    assert [(t.keys[0][2], t.whole) for t in none_stiff(crab, zone)] == [(20.0, True), (9.0, True)]
    assert none_stiff(crab + crowd, zone) == crowd and [t.whole for t in none_stiff(crab + crowd[1:], zone)][:1] == [True] and len(none_stiff(crab + crowd[1:], zone)) == MOST_WHOLE
    walks, lies, comes = someone([k(0.4, 0.0, 20.0), k(10.0, 9.6, 20.0)]), someone([k(15.0, 5.0, 135.0), k(20.0, 5.0, 135.0)], [sits(15.0, 5.0)]), someone([k(8.0, -9.0, 9.0), k(16.0, -1.0, 9.0)])
    # Two that are never near the camera, though of different models, can be one of ours, but not two at different activities.
    far = [make.Thing("person", (m,), [k(a, 0.0, 100.0), k(b, 0.0, 100.0)], [(a, d, 0.0, 0.0, 0.0, 0.0)], stays=True) for m, a, b, d in (("1", 0.0, 2.0, 5), ("2", 3.0, 5.0, 5), ("2", 5.5, 6.0, 6))]
    assert sorted(len(t.does) for t in replay(far, zone, 9, 0.0)) == [2, 4]
    # Far off a car can be any other, near by only its own model, and one that drives never one that is parked.
    parked = lambda m, a, b, y, x=0.0: make.Thing("car", (m, "0"), [k(a, 0.0, y), k(b, x, y)], [])
    ours = lambda y, x=0.0: len(replay([parked("1", 0.0, 9.0, y), parked("2", 12.0, 20.0, y, x)], zone, 9, 0.0))
    assert (ours(130.0), ours(110.0), ours(130.0, 60.0)) == (1, 2, 2)
    one, other = sorted(replay([walks, lies, comes], zone, 9, 0.8, sort=("1", "2")), key=lambda t: t.keys[0][3])[::-1]
    at = lambda t, s: [round(v, 1) for v in make.at(t.keys, s)[1:4]]
    # (the first is on its way from the first second on, not from the moment it was first looked at; who lies is there as soon as the place is free)
    assert (at(one, 0), at(one, 10.0 - 0.01), at(one, 10.0), at(one, 29)) == ([-0.4, 20, 0], [9.6, 20, 0], [5, 135, 0], [5, 135, 0]), one
    assert one.does == [(10.0, 0, 0.0, 0.0, 0.0, 0.0), (10.0, 5, 5.0, 0.0, 0.0, 0.0)] or one.does == [(10.0, 5, 5.0, 0.0, 0.0, 0.0)], one.does
    assert (at(other, 0)[2], at(other, 7.9)[2], at(other, 8.0), at(other, 16.0)[2], at(other, 30.0)[2]) == (HIDDEN, HIDDEN, [-9, 9, 0], HIDDEN, HIDDEN)
    assert all(a[0] <= b[0] for t in (one, other) for a, b in zip(t.keys, t.keys[1:])) and one.keys[-1][0] == other.keys[-1][0] == 30.0
    # Room for one alone: those seen near and long. Somebody else passed where the other lies: it is not there early.
    assert len(replay([walks, lies, comes], zone, 1, 0.8)) == 1
    passes = make.Thing("person", ("2", "7"), [k(11.0, 0.0, 135.0), k(14.0, 10.0, 135.0)], [])
    one = next(t for t in replay([lies, passes], zone, 9, 0.8, sort=("1", "2")) if t.what[0] == "1")
    assert at(one, 12.0)[2] == HIDDEN and at(one, 15.0) == [5, 135, 0]
    # One that came at its place in the picture comes there at that moment here too.
    near = replay([someone([k(15.0, 5.0, 30.0), k(20.0, 5.0, 30.0)])], zone, 9, 0.8, sort=("1", "2"))[0]
    assert (at(near, 14.9)[2], at(near, 15.0), at(near, 20.5)[2]) == (HIDDEN, [5, 30, 0], HIDDEN)
    # Nor is one there before who came far off, but not at the end of the recorder's reach.
    assert at(replay([someone([k(15.0, 5.0, 125.0), k(20.0, 5.0, 125.0)])], zone, 9, 0.8, sort=("1", "2"))[0], 14.9)[2] == HIDDEN
    # Who sits down before the recorder saw it sat there from the first; who walked up to their seat did not.
    late = lambda x: at_it_already(someone([k(2.0, x, 0.0), k(3.0, 0.0, 0.0), k(9.0, 0.0, 0.0)], [sits(3.5, 0.0)])).does[0][0]
    assert (late(0.0), late(2.0)) == (2.0, 3.5)
    # One that was there at the last look is there to the end.
    assert at(replay([someone([k(15.0, 5.0, 30.0), k(29.8, 5.0, 30.0)])], zone, 9, 0.8, sort=("1", "2"))[0], 30.0) == [5, 30, 0]
    stays = lambda x, y, a=0.0, b=20.0: someone([k(a, x, y), k(b, x, y)], [sits(a, x)])
    assert carried(someone([k(0.0, 0.0), k(10.0, 90.0)])) and not carried(walks) and seen_at(stays(0, 200), zone) == set()
    car = make.Thing("car", ("9",), [k(0.0, 5.0, 50.0)], [])
    # Each place gets its own people from the log, in its own seconds.
    log, start = [], 0.0
    for n, (name, seconds, points) in enumerate(zones):
        x, y, z = points[0][1:4]
        log += [f"bench route: zone {n + 1} {name} start", f"person {n + 1} 7", f"k {start:.2f} {x + 9} {y + 9} {z} 0 0 1", f"k {start + seconds:.2f} {x + 9} {y + 9} {z} 0 0 1",
                f"does {start + 3:.2f} {n + 50} {x + 9} {y + 9} {z} 1", "bench route: said"]
        start += seconds
    found = recorded(log)
    for n, z in enumerate(zones):
        assert [(t.what, [(round(d[0], 2), d[1]) for d in t.does]) for t in found[z[0]]] == [((str(n + 1), "7"), [(3.0, n + 50)])], z[0]
    after = [t for _, t in make.things(flight([car] + found["downtown"]).splitlines())]
    assert [t.what for t in after] == [("9",), ("3", "7")] and any(l.startswith("does ") for l in flight(found["downtown"]).splitlines())
    # Who sits in the middle of the picture is there before the camera comes near, but not where somebody else still stands.
    up = ("a", 30.0, [[0.0, 0, 0, 0, 0, 0], [30.0, 0, 300.0, 0, 0, 0]])   # (it flies north, 10 m a second)
    late = someone([k(20.0, 0.0, 400.0), k(21.0, 0.0, 400.0)], [(20.0, 5, 0.0, 400.0, 0.0, 0.0)])
    early = there_before(late, [late], up, 0.8)
    assert (early.keys[0][0], early.keys[-1][0], [d[0] for d in early.does]) == (15.0, 30.0, [15.0]), early
    assert there_before(late, [late, someone([k(0.0, 0.0, 400.3), k(17.0, 0.0, 400.3)])], up, 0.8).keys[0][0] == 17.5
    pair = someone([k(20.0, 0.5, 400.0), k(22.0, 0.5, 400.0)])
    assert there_before(late, [late, pair], up, 0.8).keys[0][0] == 15.0
    again = one_person([someone([k(1.0, 0.0), k(2.0, 0.0)], [sits(1.0, 0.0)]), someone([k(2.4, 0.1), k(9.0, 0.1)], [sits(2.4, 0.1)]), someone([k(9.5, 9.0)])])
    assert [(t.keys[0][0], t.keys[-1][0], len(t.does)) for t in again] == [(1.0, 9.0, 1), (9.5, 9.5, 0)], again
    walker = someone([k(20.0, 0.0, 400.0), k(22.0, 5.0, 400.0)])
    assert there_before(walker, [], up, 0.8) == walker
    # Who the game made in the picture itself comes there at that moment here too, and goes so.
    made = someone([k(26.0, 0.0, 400.0), k(28.0, 0.0, 400.0)])
    assert there_before(made, [], up, 0.8) == made
    # A car that was first seen where cars are half drawn comes from where they aren't yet; one that came out of a side street does not.
    comes = lambda y, x=0.0: from_out_of_sight(make.Thing("car", ("9",), [k(20.0, 0.0, y), k(21.0, x, y - 20.0)], []), up).keys
    assert [round(v, 1) for v in comes(555.0)[0][:3]] == [19.1, 0.0, 573.0] and [comes(y)[0][0] for y in (530.0, 600.0)] == [20.0, 20.0], comes(555.0)
    assert from_out_of_sight(parked("1", 20.0, 30.0, 560.0), up).keys[0][:3] == (18.0, 0.0, 560.0)
    # Who the game puts at their activity at once counts from there on; who is carried along stays as they are.
    put = not_put(someone([k(1.0, 0.0), k(2.0, 0.0), k(2.2, 8.0), k(9.0, 8.0)], [(1.0, 0, 0.0, 0.0, 0.0, 0.0), (2.2, 5, 8.0, 0.0, 0.0, 0.0)]))
    assert ([q[0] for q in put.keys], [d[:2] for d in put.does], carried(put)) == ([2.2, 9.0], [(2.2, 5)], False), put
    assert [q[0] for q in not_put(someone([k(1.0, 0.0), k(9.0, 0.0), k(9.2, 8.0)])).keys] == [1.0, 9.0]
    rider = someone([k(float(s), 10.0 * s) for s in range(5)])
    assert not_put(rider) == rider
    # A passenger goes where the bus goes, on one spot of it, uphill too; who only runs beside it, or is at nothing, is none.
    bus = make.Thing("car", ("9",), [(s / 5, 0.0, 2.0 * s, 0.2 * s, 0.1, 0.0, 0.0) for s in range(20)], [])
    seat = lambda k: (k[0], *on_spot([0.9, -4.0, 0.3], k), 0.0, 0.0, 1.5)
    late = [(0.0, 0.9, -6.0, 0.0, 0.0, 0.0, 1.5), *(seat(k) for k in bus.keys[1:])]
    rider = passenger(someone(late, [sits(0.0, 0.0)]), [bus])
    assert rider.stays and len(rider.keys) == 20 and all(math.dist(a[1:4], seat(b)[1:4]) < 1e-6 and abs(a[6] - 1.5) < 1e-6 for a, b in zip(rider.keys, bus.keys)), rider
    assert passenger(someone(late), [bus]) is None and passenger(someone([(k[0], 3.0, 1.5 * k[2], 0.0, 0.0, 0.0, 0.0) for k in bus.keys], [sits(0.0, 0.0)]), [bus]) is None
    # In a bus that drives no faster than somebody runs, too; who walks by themselves stays on foot.
    slow = bus._replace(keys=[(5 * k[0], *k[1:]) for k in bus.keys])
    stands, walks = someone([seat(k) for k in slow.keys], [sits(0.0, 0.0)]), someone([(k[0], 3.0, 1.5 * k[2], 0.0, 0.0, 0.0, 0.0) for k in slow.keys], [sits(0.0, 0.0)])
    feet, aboard = on_foot_or_aboard([stands, walks], [slow])
    assert not carried(stands) and feet == [walks] and [(t, r.stays) for t, r in aboard] == [(stands, True)]
    # Who was never drawn is left out.
    log = ["bench route: zone 1 road start", "person 9 7", "k 0 1 2 3 0 0 0", "k 9 1 2 3 0 0 0", "does 1 5 1 2 3 0", "state 0", "state 4 still 1 tall 1.72", "person 8 7", "k 0 1 2 3 0 0 0", "k 9 1 2 3 0 0 0", "state 0"]
    assert [(t.what[0], t.tall, t.keys[0][0], t.keys[-1][0], [d[:2] for d in t.does]) for t in recorded(log)["road"]] == [("9", 1.72, 4.0, 9.0, [(4.0, 5)])]
    # A recording that began 7 s before the timing: it is sorted from there on, and written in the place's own seconds again.
    before = recorded(["bench route: zone 1 road start", "car 9", "k -7.00 1 2 3 0 0 0", "k 3.00 1 2 3 0 0 0"], "car")["road"][0]
    assert delayed(delayed(before, 7.0), -7.0) == before and [k[0] for k in delayed(before, 7.0).keys] == [0.0, 10.0]
    assert lead(["bench route: zone 1 road start", "car 9", "k -7.00 1 2 3 0 0 0", "k 3.00 1 2 3 0 0 0"]) == {z[0]: 7.0 if z[0] == "road" else 0.0 for z in zones}
    assert sooner(up, 7.0) == ("a", 37.0, [[0.0, 0, 0, 0, 0, 0], [7.0, 0, 0, 0, 0, 0], [37.0, 0, 300.0, 0, 0, 0]])
    # Animals: a gull that sits, not one that flies and no fish; none of them is one of the people.
    log = ["bench route: zone 1 road start", *(l for m, a, b in ((1, 9, 9), (2, 9, 12), (3, -1, -1)) for l in (f"person {m} 7", f"k 1 5 5 {a} 0 0 0", f"k 9 5 5 {b} 0 0 0")), "person 2 7", "k 1 5 5 30 0 0 0", "person 4", "k 1 5 5 9 0 0 0", "bench route: recorded sort animal: 3, of the models 1 2 3"]
    assert [t.what[0] for t in recorded(log, "animal")["road"] if on_the_ground(t)] == ["1"] and [t.what[0] for t in recorded(log)["road"]] == ["4"]
    up = make.Thing("person", ("9",), [(0.0, 0, 0, 5.0, 0, 0, 0), (1.0, 0, 0, 5.0, 0, 0, 0), (2.0, 6, 0, 8.0, 0, 0, 0), (3.0, 12, 0, 12.0, 0, 0, 0), (4.0, 12, 0, 12.0, 0, 0, 0)])
    assert birds({"road": [up]}) == {"9"} and [k[0] for k in on_the_wing(up).keys] == [1.0, 2.0, 3.0] and on_the_wing(up._replace(keys=up.keys[:2])) is None
    opened = make.things(["bench route: zone 1 road start", "car 9 1 2 3", "k 0 1 2 3 0 0 0", "state 0 engine 1 headlights 0 at-the-lights 0 brakes 0 1 signals-1 0 0 signals-0 0 0 roof 2 door 0 door 5 siren 1 dirt 0.4"])[0][1]
    assert opened.open == ("0", "5", "9") and (opened.dirt, opened.siren) == (0.4, True) and opened.lamps == ((0.0, 1, 1, 0, 0),) and make.things(make.lines(opened))[0][1] == opened, opened
    assert reach(log)["car"] == 140 and reach(["bench route: recorded cars to 600 m, people to 200 m"]) == {"car": 600.0, "person": 200.0}
    lights = junctions(["bench route: zone 1 road start", "lights 7 0.00 100", "bench route: zone 2 coast start", "lights 7 3.00 9", "lights"])
    assert lights == {"road": ["lights 7 0.00 100"], "coast": ["lights 7 3.00 9"]}
    text = flight([car], ["lights 7 0.00 100"])
    assert text.count("\nlights ") == 1 and text.index("\nlights ") < text.index("\ncar 9")
    print("ok")


if __name__ == "__main__":
    match sys.argv[1:]:
        case ["record", file]:
            open(file, "w", encoding="utf-8", newline="\n").write(record())
        case ["route", log]:
            route(open(log, encoding="utf-8", errors="replace").read().splitlines())
        case ["test"]:
            test()
        case _:
            sys.exit(__doc__)
