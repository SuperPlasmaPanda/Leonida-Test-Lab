#!/usr/bin/env python3
"""clean.py <log> <file>.gz: out of a recording run's route log only what people.py needs. Stops at a line that looks like a path or a name:
the file goes to GitHub."""
import collections, getpass, gzip, platform, re, sys

KEPT = re.compile(r"(car|person|k|seat|state|does|lights) [-0-9]|bench route: zone \d+ [a-z0-9-]+ start$|bench route: recorded ")
OURS = re.compile("|".join([r"[A-Za-z]:[\\/]|users|@", *(re.escape(n) for n in (getpass.getuser(), platform.node()) if len(n) > 3)]), re.I)   # (and this PC's own names)


def main(log, to):
    out, count = [], collections.Counter()
    with open(log, encoding="utf-8", errors="replace") as f:
        for line in f:
            line = re.sub(r"\x1b\[[0-9;]*m", "", line).rstrip("\r\n")
            if KEPT.match(line):
                if OURS.search(line):
                    sys.exit("refused, looks like a path or a name: " + line[:120])
                out.append(line)
                count[line.split()[0]] += 1
    with open(to, "wb") as f:
        f.write(gzip.compress(("\n".join(out) + "\n").encode(), 9, mtime=0))
    print(dict(count))


if __name__ == "__main__":
    main(*sys.argv[1:]) if len(sys.argv) == 3 else sys.exit(__doc__)
