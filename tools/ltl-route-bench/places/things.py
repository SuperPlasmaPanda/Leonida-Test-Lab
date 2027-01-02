"""Which loose things of the game (carts, bins, boxes) are there in some runs only? LARP_BENCH_TRY=things writes them down as each place begins.
python3 things.py <log> <log> ...      (the first place alone: --first)"""
import re, sys

def read(path):
    """{place: [(model, origin, x, y, z)]}"""
    said = {}
    for line in open(path, encoding='utf-8', errors='replace'):
        m = re.search(r'bench route: things zone (\d+):((?: [0-9a-f]+/\d+/\S+)+)\s*$', line)
        for model, origin, at in re.findall(r' ([0-9a-f]+)/(\d+)/(\S+)', m[2]) if m else []:
            said.setdefault(int(m[1]), []).append((model, int(origin), *map(float, at.split(','))))
    return said

def same(a, b):
    return a[0] == b[0] and max(abs(x - y) for x, y in zip(a[2:], b[2:])) < 0.5

paths = [a for a in sys.argv[1:] if a != '--first']
runs = [read(p) for p in paths]
places = sorted({place for run in runs for place in run})
for place in places[:1] if '--first' in sys.argv else places:
    print(f'place {place}: ' + ', '.join(str(len(run.get(place, []))) for run in runs) + ' things')
    known = []
    for run in runs:
        known += [t for t in run.get(place, []) if not any(same(t, k) for k in known)]
    for t in known:
        there = [any(same(t, other) for other in run.get(place, [])) for run in runs]
        if not all(there):
            print(f'  {t[0]} origin {t[1]} at {t[2]:.1f} {t[3]:.1f} {t[4]:.1f}: ' + ''.join('x' if x else '-' for x in there))
