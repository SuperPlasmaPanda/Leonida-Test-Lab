#!/usr/bin/env python3
"""Makes the Lab's one benchmark, routes/benchmark.txt and routes/benchmark-locked.txt, out of the camera flight, the deck spin and three of
the four places.

  benchmark.py          writes both again (after the flight, the deck, four-places.txt or PARTS changed)
  benchmark.py check    are they what those routes make?

The flight comes first: its start is the one proven to be the same in every run. Its first 30 seconds are the city of
four-places.txt, so that place is not flown a second time. Every part has the cars, boats, aircraft and people the
game itself had there (places/people.py): the flight in its own file, the others in people-own.txt (`own`), made then,
once those of the part before are gone.
One more line of PARTS is one more part, and makes it another version of the benchmark."""
import math, os, sys

import make

ROUTES = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "routes")
HOLD = 45   # (seconds a later part is held before it is timed: the world there loads, as for the road and the coast of four-places.txt)
ARMS = 5.3  # (second of the deck the player crosses their arms: recording 9, whose film has them hang until 5 and crossed by 6)
PARTS = [("four-places.txt", "night"), ("deck-spin-locked.txt", "deck"), ("four-places.txt", "road"), ("four-places.txt", "coast")]


def read(name):
    with open(os.path.join(ROUTES, name), encoding="utf-8") as f:
        return f.read().splitlines()


def part(name, zone):
    """One zone of a route with its own hold and the route's field of view."""
    lines, fov, own, inside = read(name), "50", [], False
    for line in lines:
        w = line.split("#")[0].split()
        if w[:1] == ["fov"] and not inside:
            fov = w[1]
        if w[:1] == ["zone"]:
            inside = w[1] == zone
            if inside:
                own += [line, f"hold {HOLD}", f"fov {fov}"]
        elif inside and w == ["player"]:
            own.append(f"player {ARMS}")
        elif inside and w[:1] in (["clock"], ["weather"], ["p"]):
            own.append(line)
    return own


def cars(name, zone):
    """The cars and people of a zone, their seconds from its start."""
    return [*(l for l in place(zone) if l.startswith("lights ")), "own", *(l for t in own(zone) for l in make.lines(t))]


def place(zone):
    """The cars and people a place has (places/people.py); four-places.txt has 160 and a hundred for all its places."""
    with open(os.path.join(make.HERE, "people-own.txt"), encoding="utf-8") as f:
        lines = f.read().splitlines()
    begin = lines.index(f"zone {zone} 0")
    end = next((i for i in range(begin + 1, len(lines)) if lines[i].startswith("zone ")), len(lines))
    return lines[begin + 1:end]


def own(zone):
    return [t for _, t in make.things(place(zone))]


def made(flight, name, says, locked):
    lines = [l for l in read(flight) if not l.startswith("#")]
    lines[[l.split()[:1] for l in lines].index(["route"])] = "route " + name
    later = [l for p in PARTS for l in part(*p) + (cars(*p) if locked else [])]
    return "\n".join(["# " + says + " Made by places/benchmark.py.", *lines, *later]) + "\n"


def main(check=False):
    for flight, name, says, locked in (("virage-downtown-60s.txt", "benchmark", "The benchmark for builds and systems that can't hold everything the same: the camera flight, a street at night, the deck, a road and the coast.", False),
                                       ("virage-downtown-60s-locked.txt", "benchmark-locked", "The benchmark: the camera flight, a street at night, the deck, a road and the coast, with everything the same in every run.", True)):
        text, file = made(flight, name, says, locked), os.path.join(ROUTES, name + ".txt")
        if not check:
            with open(file, "w", encoding="utf-8", newline="\n") as f:
                f.write(text)
        elif text != "".join(l + "\n" for l in read(name + ".txt") if l.split(" ", 1)[0] not in ("far", "f")):   # (remake.py puts those in, and checks them)
            sys.exit(f"{name}.txt is not what its parts' routes make: run places/remake.py")
        elif locked and not any(l.startswith("far ") for l in read(name + ".txt")):
            sys.exit(f"{name}.txt has no cars far away: run places/remake.py")


if __name__ == "__main__":
    main(sys.argv[1:] == ["check"])
    if sys.argv[1:] != ["check"]:
        print("benchmark-locked.txt is without its cars far away now: run places/remake.py")
