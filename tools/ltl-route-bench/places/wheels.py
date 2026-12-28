"""How the wheels of vehicles stand, out of what `watch` wrote down (src/scene/wheels.rs): python3 wheels.py <a>-watch.txt [<b>-watch.txt ...]

For each file and place, ours apart from the game's own: do the wheels of those that drive turn, how high is a wheel drawn, how is it steered. To find
out why ours sit lower than in normal play, a file of a flight with `traffic record` goes beside one of ours."""
import collections
import math
import statistics
import sys

FIELDS = "t n angle radius speed steered pressed pressed_from times touching forces marks z".split()


def read(path):
    """{(place, ours): {vehicle: (model, [looks])}}"""
    out, place, cars = collections.defaultdict(dict), None, {}
    with open(path, encoding="utf-8", errors="replace") as file:
        for line in file:
            w = line.split()
            if w[:1] == ["zone"]:
                place, cars = " ".join(w[1:-1]), {}
            elif w[:1] == ["new"] and len(w) > 6:
                cars[w[2]] = (w[4], w[6] != "-")
            elif w[:1] == ["wheels"] and len(w) == len(FIELDS) + 1 and w[2] in cars:
                look = dict(zip(FIELDS, [float(w[1]), w[2], *map(float, w[3:12]), int(w[12], 16), float(w[13])]))
                model, ours = cars[w[2]]
                out[place, ours].setdefault(w[2], (model, []))[1].append(look)
    return out


def turning(looks):
    """Of neighbouring looks: whether the angle changed, for a wheel that says it goes round."""
    return [abs(math.remainder(b["angle"] - a["angle"], math.tau)) > 0.01 for a, b in zip(looks, looks[1:]) if abs(b["speed"]) > 1 and b["t"] - a["t"] < 0.5]


def main(paths):
    for path in paths:
        print(path)
        for (place, ours), cars in sorted(read(path).items()):
            looks = [x for _, them in cars.values() for x in them]
            turned = [x for _, them in cars.values() for x in turning(them)]
            goes = [x for x in looks if abs(x["speed"]) > 1]
            up = sorted(x["pressed"] - x["pressed_from"] for x in goes or looks)
            some = lambda key, of=looks: statistics.median(x[key] for x in of) if of else math.nan
            marks = collections.Counter(format(x["marks"], "x") for x in goes).most_common(3)
            up_at = " ".join(f"{up[int((len(up) - 1) * part)] * 100:.1f}" for part in (0.1, 0.5, 0.9))
            print(f"  {place}, {'ours' if ours else 'the game’s'}: {len(cars)} vehicles, {len(goes)} looks at ones that drive")
            print(f"    turned since the look before: {sum(turned)} of {len(turned)}")
            print(f"    wheel drawn higher by (cm), lowest tenth, middle, highest tenth: {up_at}"
                  f"; pressed {some('pressed', goes) * 100:.1f}, from {some('pressed_from', goes) * 100:.1f}")
            print(f"    touching {some('touching', goes):.0f}, with forces {some('forces', goes):.0f}, marks {marks}")
            print(f"    steered at most {max((abs(x['steered']) for x in looks), default=0):.2f}, drawn times {sorted({round(x['times'], 2) for x in looks})[:8]}")


if __name__ == "__main__":
    main(sys.argv[1:])
