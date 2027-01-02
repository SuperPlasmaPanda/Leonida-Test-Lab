#!/usr/bin/env python3
"""Fly the Lab's camera flights through its Linux add-on in a stand-in game (tests/flight-game-linux.cpp): no game, no graphics card.

  python3 tests/flight-linux.py [--real-time] [route file] ...     without one: the locked benchmark and four-places

All routes fly at once, on a clock of the stand-in's own: 6 minutes of flying take a little over 1. With --real-time they take as long as
they do, and what the add-on's work costs is in their fps. OK when each flight finished, timed every zone, had all of its own cars and
people and none of the game's in every second, everybody did what they are to, and who strayed was put back. What a flight wrote stays in
the folder named at the end.
"""
import os, pathlib, re, subprocess, sys, tempfile

ROOT = pathlib.Path(__file__).resolve().parent.parent
BENCH = ROOT / "tools/ltl-route-bench"
REAL = "--real-time" in sys.argv


def start(game, route, folder, cards):
    folder.mkdir()
    (folder / "profiles").symlink_to(BENCH / "third-party/vise/profiles")   # (the add-on writes its log beside them)
    env = dict(os.environ, LD_PRELOAD=str(ROOT / "app/linux/libltl-flight.so"), LTL_FLIGHT="1", LARP_BENCH_ROUTE=str(route),
               LARP_BENCH_RESULTS=str(folder / "results.txt"), LARP_ROUTE_HOST_DIR=str(folder),
               STANDIN_FASTER="1" if REAL else "200", LARP_BENCH_LOOKS="1")   # (the look once a second, which a timed benchmark leaves out)
    if cards:
        env["STANDIN_CARD_MEMORY"] = env["STANDIN_HOLDS_ALL"] = "1"
    return subprocess.Popen([game], env=env, cwd=folder, stdout=open(folder / "out.txt", "w"), stderr=subprocess.STDOUT)


def wrong(route, folder, code):
    said, results = (folder / "out.txt").read_text(), folder / "results.txt"
    log = results.read_text() if results.exists() else ""
    words = [line.split() for line in route.read_text().splitlines()]
    zones = [w[1] for w in words if w[:1] == ["zone"]]
    ours, own, sets = [], 0, [[0, 0]]      # (what a zone has: its own cars and people, `own`, or those of the zones before it)
    for w in words:
        if w[:1] == ["zone"]:
            ours.append(own)
        elif w[:1] == ["own"]:
            own = ours[-1] = len(sets)
            sets.append([0, 0])
        elif w[:1] in (["car"], ["person"]):
            sets[own][w[0] == "person"] += 1
    bad = re.findall(r"WRONG: .*", said) + re.findall(r".*(?:FAILED|begins again|NOT loaded| late\b).*", log)
    if code:
        bad.append(f"the stand-in ended with {code}")
    if "bench route: finished" not in log:
        bad.append("it did not finish")
    timed = re.findall(r"zone \d+ (\S+) end: ", log)
    if timed != zones:
        bad.append(f"timed {timed}, not {zones}")
    # (of a frame of 8 ms its update works 5, waits 2 and the game sleeps 1, by a clock with other ticks than ours)
    updates = [tuple(map(float, ms)) for ms in re.findall(r"zone \d+ \S+: update ([\d.]+) ms average.*?waits ([\d.]+) ms average.*?; ([\d.]+) ms average between", log)]
    if not REAL and "same" in {w[0] for w in words if w} and (len(updates) != len(zones) or any(abs(ms - want) > 0.1 for three in updates for ms, want in zip(three, (5, 2, 1)))):
        bad.append(f"the game's update, wait and sleep are 5, 2 and 1 ms in each of {len(zones)} zones, not {updates}")
    # (its frames take 8 ms. When the game script that carries the flight stops, another one has to take over within some of them)
    slow = [ms for ms in re.findall(r"zone \d+ \S+ end: .*?worst frame (\d+) ms", log) if int(ms) > 100]
    if slow and not REAL:
        bad.append(f"the flight stood still for {', '.join(slow)} ms")
    # (the stand-in has no lists of the game's to read: the people the add-on then says it leaves out of the next zone are not missing,
    # nor the cars above the 500 it makes in such a game: scene.rs, most)
    seconds, zone, left, without = [], 0, 0, 0
    for out, start, has, game in re.findall(r"route: (\d+) of \d+ people are left out|clock (\d+) start|second \d+: .*?ours (\d+ \d+); game (\d+ \d+)", log):
        if out:
            left = int(out)
        elif start:
            zone, without, left = int(start) - 1, left, 0
        else:
            seconds.append((zone + 1, has, f"{min(sets[ours[zone]][0], 500)} {sets[ours[zone]][1] - without}", game))
    off = [s for s in seconds if s[1:] != (s[2], s[2], "0 0")]
    if not seconds or off:
        bad.append(f"{len(off)} of {len(seconds)} seconds without all of its own or with some of the game's: {off[:3]} (zone, has, should have, the game's)")
    # (what people are to do in a second, how many were told and how many do it; the drivers; those on foot)
    idle = [f"second {n}: {told} of {to} were told what to be about, {about} are; {sit} of {all_} drivers sit" for n, to, told, about, sit, all_ in re.findall(
        r"alive (\d+): \d+ near the camera, (\d+) are to be about something, (\d+) were told, (\d+) are; .*?; (\d+) of (\d+) drivers", log) if min(int(told), int(about)) < int(to) or sit != all_]
    idle += [f"second {n}: {do} of {to} walk" for n, to, do in re.findall(r"on foot (\d+): (\d+) are to walk, (\d+) do", log) if to != do]
    # (what it needs memory near the game's program for)
    bad += re.findall(r".*(?:of the 4 places|memory near the game|near the game's program can't).*", log + said)
    if "asked again" in log and "the game gave a camera after" not in log:
        bad.append("the game refused a camera for a moment, and the flight did not go on")
    if idle:
        bad.append(f"not everybody does what they are to, in {len(idle)} looks: {'; '.join(idle[:3])}")
    return bad


def main():
    routes = [pathlib.Path(a).resolve() for a in sys.argv[1:] if a != "--real-time"] or [BENCH / f"routes/{r}.txt" for r in ("benchmark-locked", "four-places")]
    subprocess.run(["sh", ROOT / "timer/linux/flight.sh"], check=True)   # (builds the add-on when it is missing or its source has changed)
    out = pathlib.Path(tempfile.mkdtemp(prefix="flights-"))
    game = out / "flight-game"
    subprocess.run(["g++", "-std=gnu++20", "-O2", "-Wall", "-Wextra", "-Werror", "-rdynamic", "-o", game, ROOT / "tests/flight-game-linux.cpp"], check=True)
    # (a wrong address inside the add-on ends that look, not the game; "own": in a build that has a handler of its own for such signals)
    guard = out / "flight-guard"
    subprocess.run(["g++", "-std=gnu++20", "-O2", "-Wall", "-Wextra", "-Werror", "-pthread", "-I", BENCH, "-o", guard, ROOT / "tests/flight-guard-linux.cpp"], check=True)
    for how in ([], ["own"]):
        subprocess.run([guard, *how], check=True)
    flights = [(r, out / f"{i + 1}-{r.stem}") for i, r in enumerate(routes)]
    running = [start(game, r, f, i % 2 == 1) for i, (r, f) in enumerate(flights)]   # (every second one as PengVIn is: its memory the card driver's, and every address near it held)
    failed = False
    for (route, folder), p in zip(flights, running):
        bad = wrong(route, folder, p.wait())
        failed |= bool(bad)
        print(f"{'WRONG' if bad else 'OK'}: {route.name}", *bad, sep="\n    ", flush=True)
    print(out)
    return failed


if __name__ == "__main__":
    sys.exit(main())
