#!/usr/bin/env python3
"""Makes the locked routes again from the recordings, in one go.

  remake.py         sources.txt says which recording each place comes from. Writes the flight's cars and people, places/people-own.txt and both
                    benchmark routes, the locked one with the cars far away (far.py), then runs the route tools' tests
  remake.py check   the same, but only says whether the files that are there are what the recordings make, and leaves them as they were
  remake.py test    only the route tools' tests

A new recording: `people.py record <file>` writes the route to fly once in the game with its own traffic, `clean.py <log> <file>.gz` takes
out of that run's log what is needed. Push it on a branch claude/people-recording-<n>, then name its commit in sources.txt, with the run's
-far.txt and -watch.txt (a build with the watch in it writes them).
four-places.txt and deck-spin-locked.txt are not made here: their own cars and people are older (make.py)."""
import concurrent.futures, gzip, os, re, subprocess, sys, time

import benchmark, far, make, people

FILES = [os.path.join(make.ROUTES, f) for f in (people.FLIGHT, "benchmark.txt", "benchmark-locked.txt")] + [people.OWN_AT]
TESTS = ("make.py", "people.py", "check.py", "faults.py", "full.py", "after.py", "where.py", "far.py", "verdict.py", "spots.py")


def text_of(commit, file):
    git = lambda *a: subprocess.run(["git", "-C", make.HERE, *a], capture_output=True)
    if git("cat-file", "-e", commit).returncode and (got := git("fetch", "-q", "--depth=1", "origin", commit)).returncode:
        sys.exit(f"{file} of {commit} can't be fetched: {got.stderr.decode(errors='replace').strip()}")
    if (got := git("show", f"{commit}:{file}")).returncode:
        sys.exit(f"{file} is not in {commit}: {got.stderr.decode(errors='replace').strip()}")
    return gzip.decompress(got.stdout).decode("utf-8")


def parts(lines):
    """{place: its lines} of a recording."""
    at = [(i, m[1]) for i, l in enumerate(lines) if (m := re.match(r"bench route: zone \d+ (\S+) start$", l))]
    return {name: lines[i:end] for (i, name), (end, _) in zip(at, [*at[1:], (len(lines), "")])}


def sources():
    """[(place, its recording, (far, watch) or none)], each file as (commit, name)."""
    with open(os.path.join(make.HERE, "sources.txt"), encoding="utf-8") as f:
        places = [w for l in f if (w := l.split("#")[0].split())]
    return [(w[0], tuple(w[1:3]), tuple(tuple(file.split(":", 1)) for file in w[4:6])) for w in places]


def joined(places, recordings):
    read = {source: parts(lines) for source, lines in recordings.items()}
    return [l for name, source, _ in places for l in read[source][name]]


def with_far(places, recordings, texts):
    """The cars far away go into the locked benchmark last: where they change into cars of ours depends on those."""
    path = os.path.join(make.ROUTES, "benchmark-locked.txt")
    with open(path, encoding="utf-8") as f:
        route = f.read()
    for source, files in dict.fromkeys((s, f) for _, s, f in places if f):
        route = far.added(route, [p for p, s, f in places if (s, f) == (source, files)], *(texts[f] for f in files), recordings[source])
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(route)


def test():
    run = lambda f: (f, subprocess.run([sys.executable, os.path.join(make.HERE, f), "test"], capture_output=True, text=True))
    with concurrent.futures.ThreadPoolExecutor() as pool:
        bad = [f"{f}: {r.stderr.strip()[-1500:]}" for f, r in pool.map(run, TESTS) if r.returncode]
    if bad:
        sys.exit("\n".join(bad))
    print("tests: ok")


def main(check):
    began, before = time.time(), {}
    for f in FILES:
        with open(f, "rb") as was:
            before[f] = was.read()
    # (all of them first: when one can't be had, nothing has changed yet)
    places, done = sources(), False
    texts = {source: text_of(*source) for source in {source for _, s, far_files in places for source in (s, *far_files)}}
    recordings = {s: texts[s].splitlines() for _, s, _ in places}
    try:
        people.route(joined(places, recordings))
        benchmark.main()
        with_far(places, recordings, texts)
        now = {}
        for f in FILES:
            with open(f, "rb") as made:
                now[f] = made.read()
        done = True
    finally:
        if check or not done:   # (a route made halfway has lost its cars far away)
            for f, was in before.items():
                with open(f, "wb") as back:
                    back.write(was)
    other = [os.path.basename(f) for f in FILES if now[f] != before[f]]
    print(f"{time.time() - began:.0f} s;", "changed: " + ", ".join(other) if other else "every file is what the recordings make")
    test()
    return bool(check and other)


if __name__ == "__main__":
    match sys.argv[1:]:
        case [] | ["check"]:
            sys.exit(main(bool(sys.argv[1:])))
        case ["test"]:
            test()
        case _:
            sys.exit(__doc__)
