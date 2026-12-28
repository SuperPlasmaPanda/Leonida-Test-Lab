#!/usr/bin/env python3
"""Where somebody is in the film of a run, to look at with one's own eyes what faults.py says.

  where.py <run>-route-watch.txt <zone> <name> [...]    every half second in the picture: second of the zone, metres, how far from the left and
                                                        from the top of the picture in hundredths, and the limbs (cm off the built pose)
  where.py test"""
import bisect, sys

import faults


def where(zone, name):
    out = []
    for thing in zone.things.values():
        if thing.name == name:
            t = zone.cams[0][0]
            while t <= zone.cams[-1][0]:
                if p := thing.at(t):
                    far, inside, x, y = zone.on_film(t, (*p[:2], p[2] + (0.5 if thing.kind in faults.PEOPLE else 0)))
                    look = thing.looks[bisect.bisect_right(thing.looks, t, key=lambda l: l.t) - 1]
                    if inside:
                        out.append((t, far, x, y, look.stiff))
                t += 0.5
    return out


def test():
    cam = "".join(f"cam {t} 0 0 1 0 0 50\n" for t in range(3))   # (looks north)
    [zone] = faults.read(f"zone a ours\n{cam}new 0 0 person 7 0 p1\nat 0 0 3 20 0.5 0 1 255 0 1 2 0 0\n".splitlines())
    t, far, x, y, stiff = where(zone, "p1")[0]
    assert t == 0 and 20 < far < 21 and 0.5 < x < 0.7 and abs(y - 0.5) < 0.01 and stiff == 2, (t, far, x, y, stiff)
    print("ok")


if __name__ == "__main__":
    if sys.argv[1:] == ["test"]:
        test()
    elif len(sys.argv) > 3:
        [zone] = [z for z in faults.read(open(sys.argv[1], encoding="utf-8")) if z.name == sys.argv[2]]
        for name in sys.argv[3:]:
            for t, far, x, y, stiff in where(zone, name):
                print(f"{name:6} {t:6.1f} s  {far:4.0f} m  left {x * 100:3.0f}  top {y * 100:3.0f}  limbs {'-' if stiff is None else round(stiff)}")
    else:
        sys.exit(__doc__)
