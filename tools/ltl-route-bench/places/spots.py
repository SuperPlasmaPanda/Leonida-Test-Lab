#!/usr/bin/env python3
"""Makes the picture test's route out of spots.txt: at each spot the camera stands still for a second that is timed like a part of the
benchmark, so the cars, people, sky and hour are the same in every build, and the Lab takes its picture just before (PartPictures.cs).

  spots.py                      writes routes/picture-spots-locked.txt again
  spots.py test                 is it what spots.txt makes?
  spots.py <list> <route.txt>   the same out of another list, for looking for new spots"""
import os, sys

import benchmark, make, people

HEAD = ["start 0", "traffic fixed", "still", "settle 62", "fov 50", "same 7", "begin 150", "area 300"]   # (as the benchmark's)
EARLY, LATE = 7.0, 2.0   # (seconds of the place round the spot's own: the add-on has the cars drive in from -7, and the spot lasts one)
KNOWN = {"spot": 1, "hold": 1, "clock": 1, "weather": 1, "fov": 1, "cars": 2, "player": 0, "at": 5}


def read(file):
    spots = []
    with open(file, encoding="utf-8") as f:
        for n, line in enumerate(f, 1):
            w = line.split("#")[0].split()
            if not w:
                continue
            if KNOWN.get(w[0]) != len(w) - 1 or not spots and w[0] != "spot":
                sys.exit(f"{file}:{n}: not understood: {line.strip()}")
            if w[0] == "spot":
                spots.append({"name": w[1]})
            else:
                spots[-1][w[0]] = w[1:]
    for s in spots:
        if missing := {"clock", "weather", "at"} - s.keys():
            sys.exit(f"{s['name']}: no {', '.join(sorted(missing))}")
    if not spots or "cars" not in spots[0]:
        sys.exit("the first spot needs its cars")
    return spots


def cars(place, second):
    """A place's cars and people round one of its seconds, which becomes 0."""
    whole = benchmark.read(people.FLIGHT) if place == "downtown" else benchmark.place(place)   # (the flight's own are in its own file)
    # (a junction's last number is where its cycle was at 0, in ms: scene.rs, Junction)
    found = ["lights {} {:.2f} {}".format(l[1], float(l[2]) - second, int(l[3]) + round(second * 1000)) for l in (l.split() for l in whole if l.startswith("lights "))] + ["own"]
    for _, t in make.things(whole):
        first, last = second - EARLY, second + LATE
        if t.keys[-1][0] < first or t.keys[0][0] > last:
            continue
        keys = [make.at(t.keys, max(first, t.keys[0][0])), *(k for k in t.keys if first < k[0] < last), make.at(t.keys, min(last, t.keys[-1][0]))]
        moved = lambda some: [(round(s[0] - second, 2), *s[1:]) for s in some]
        before = lambda some: [(max(s[0], first), *s[1:]) for s in [x for x in some if x[0] <= first][-1:] + [x for x in some if first < x[0] < last]]
        found += make.lines(t._replace(keys=moved(keys), does=moved(before(t.does)), lamps=moved(before(t.lamps))))
    return found


def made(file, name):
    lines = ["# The picture test's spots, each with everything the same in every run. Made by places/spots.py.", "route " + name, *HEAD]
    for n, s in enumerate(read(file)):
        at = " ".join(s["at"])
        lines += [f"zone {s['name']} 1", f"hold {s.get('hold', [benchmark.HOLD])[0]}", *([f"fov {s['fov'][0]}"] if "fov" in s else []), *(["player"] if "player" in s else []),
                  f"clock 0 {s['clock'][0]}", f"weather 0 {s['weather'][0]}", f"p 0 {at}", f"p 1 {at}"]
        if "cars" in s:
            own = cars(s["cars"][0], float(s["cars"][1]))
            lines += [l for l in own if n or l != "own"]   # (the first spot's are the route's, as in the benchmark)
    return "\n".join(lines) + "\n"


def main(args):
    check = args == ["test"]
    file, out = args if len(args) == 2 else (os.path.join(make.HERE, "spots.txt"), os.path.join(benchmark.ROUTES, "picture-spots-locked.txt"))
    text = made(file, os.path.splitext(os.path.basename(out))[0])
    if not check:
        with open(out, "w", encoding="utf-8", newline="\n") as f:
            f.write(text)
    elif text.splitlines() != benchmark.read("picture-spots-locked.txt"):
        sys.exit("picture-spots-locked.txt is not what spots.txt makes: run places/spots.py")


if __name__ == "__main__":
    main(sys.argv[1:])
