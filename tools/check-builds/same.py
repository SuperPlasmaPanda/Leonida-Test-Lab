r"""same.py: does a new Lab measure the same as the old one? (Max, 30 Dec 2026). check.py --old OLD.zip runs it; --selftest is the judging alone.

1. Both zips' files that measure (the flight add-on and its routes, the timers, the save) are compared, then one short deck spin in each Lab shows what each starts the
   game with. All the same: no long runs, the answer is OK and says so.
2. Else the whole benchmark, one run in each Lab, the same build and shaders in the same folder. Within what two runs normally differ: OK. Not: two more pairs in turned
   order, and the averages of three decide.

What is normal, from 98 counted runs of 31 builds on this PC (26 to 30 Dec 2026), each compared with runs of the same build in the same Lab: one run is off by 0.85 % (standard
deviation) in the average fps and by 2.6 % in the slowest 1 %; of all pairs 95 in 100 lie within 2.0 % and 7.2 %.
A first pair that was flown with an earlier pack of the new Lab can be taken on (--earlier): then the two pairs that follow must also be fine by themselves, so that the
earlier pack can't hide what the newest one does.
So one pair shows a real change of about 3 % or more (4 times in 5), three pairs one of about 2 %. For 1 % it would take 12 runs with each Lab."""
import csv, json, re, statistics, sys, time, zipfile
import check as c

LIMITS = {1: (2.0, 7.2), 2: (1.7, 5.1), 3: (1.4, 4.2)}      # (pairs: % in the average, % in the slowest 1 %. One pair: as measured. Two and three: 1.96 * deviation * sqrt(2/pairs))
SEES = {1: 3, 3: 2}                         # (the smallest real change of the average, in %, that this many pairs show 4 times in 5)
MEASURES = re.compile(r"/Data/(App/(RouteBench|PresentMon)/|App/(ltl-cardtimer\.dll|world-spin\.txt)$|Benchmark save/)")


def judge(old, new):
    """old, new: [(average, slowest 1 %)], as many of each. Answers (within the limits?, words)."""
    off = [100 * (statistics.mean(r[i] for r in new) / statistics.mean(r[i] for r in old) - 1) for i in (0, 1)]
    fine = all(abs(o) <= m for o, m in zip(off, LIMITS[len(old)]))
    show = lambda rs: ", ".join(f"{a}/{l}" for a, l in rs)
    return fine, f"average {off[0]:+.1f} %, slowest 1 % {off[1]:+.1f} % (old {show(old)}, new {show(new)} fps; allowed {LIMITS[len(old)][0]} % and {LIMITS[len(old)][1]} %)"


def judge_on(earlier, got):
    """Three pairs, the first from an earlier pack: all three together, and the two new ones alone. Fixed on 30 Dec 2026, before the two were flown."""
    all_, new = judge(earlier["old"] + got["old"], earlier["new"] + got["new"]), judge(got["old"], got["new"])
    return all_[0] and new[0], f"all three pairs: {all_[1]}; the two new ones alone: {new[1]}"


def ram(name):
    """The least free RAM of a flight, in GB."""
    rows = [r.get("ram_free_mb") or "" for r in csv.DictReader(c.read(c.IN / f"{name}-r1-from-start.csv").splitlines())]
    return round(min((float(x) for x in rows if re.fullmatch(r"[\d.]+", x)), default=0) / 1024, 1)


def measuring(zip_):
    with zipfile.ZipFile(zip_) as z:
        return {re.sub("^[^/]*", "", i.filename): (i.file_size, i.CRC) for i in z.infolist() if MEASURES.search(i.filename)}


def start_of(run):
    """What the game was started and timed with. Names of this run's own save copy are left out."""
    m = run.get("measurement") or {}
    plain = lambda x: re.sub(r"(Save copy\\+)[0-9a-f]+", r"\1*", json.dumps(x, sort_keys=True))
    return {k: plain(v) for k, v in dict(settings=sorted(run.get("extra_settings") or []), launcher=run.get("launcher_settings"), arguments=run.get("launcher_arguments"), console=run.get("console"),
        timing=m.get("key"), method=run.get("method"), locked=run.get("locked"), blur=run.get("motion_blur")).items()}


def compare(old_zip, new_zip, b, earlier=None):
    zips, parked = dict(old=old_zip, new=new_zip), {w: c.HOME / f"Lab-{w}" for w in ("old", "new")}
    cache, shaders = c.HOME / "same-shaders", c.LAB / "Data" / "Cache" / b["shaders_to"]
    first, memory = {}, []

    def move(a, to):
        """(the Lab's helper holds its folder up to a minute after the window closed)"""
        for i in range(120):
            try:
                return a.replace(to)
            except PermissionError:
                if i == 119:
                    raise c.Cant(f"{a} is still in use")
                time.sleep(1)

    def run(which, test):
        """One run in one of the two Labs. Both stand in the same folder in turn, so that no path differs."""
        if which not in first:
            c.new_lab(zips[which])
        else:
            move(parked[which], c.LAB)
        try:
            if cache.exists():
                shaders.parent.mkdir(parents=True, exist_ok=True)
                move(cache, shaders)
            c.open_lab()
            if which not in first:
                added = c.ask("add_build", folder=b["folder"])
                if not isinstance(added, dict) or "queued" not in added:
                    raise c.Cant(f"{b['name']} could not be added: {added}")
                done = c.ask("wait_for_runs", labels=[added["queued"]], timeout_seconds=200)
                called = re.search(r"done \(added (.+?), (?:started as |with its own defaults\))", json.dumps(done))
                if not called or called[1].lower() != c.Path(b["shaders_to"]).parts[0].lower():      # (its finished shaders would not be found, and be made again in a timed run)
                    raise c.Cant(f"{b['name']}: the Lab calls it {called and called[1]}, its shaders lie under {b['shaders_to']}")
                first[which] = True
            name = f"same-{which}-{test}-{int(time.time()) % 1000000}"
            at_start = c.free_ram()
            asked = c.ask("queue_benchmark", folder=b["folder"], name=name, test=test, warmup=False, runs=1, settings_tools=False, why="Does the new Lab measure the same?")
            if not isinstance(asked, dict) or "queued" not in asked:
                raise c.Cant(f"the {which} Lab doesn't take the benchmark: {asked}")
            status, given_up, _ = c.wait_over(f"{name}-r1", 15)
            if given_up:
                c.drop(f"{name}-r1", b)
                raise c.Cant(f"the run in the {which} Lab: {given_up}")
            result = next((c.loads(f) for f in (c.LAB / "Data" / "Results").glob(f"{name}*/r1/run.json")), {})
            if not status.startswith("done") or not result:
                raise c.Cant(f"the run in the {which} Lab did not end well: {status[:200]}")
            memory.append(dict(lab=which, test=test, free_gb_at_start=at_start, least_free_gb=ram(name)))
            c.say(which, test, status[:200], f"RAM free: {at_start} GB at the start, {memory[-1]['least_free_gb']} GB at the least")
            return result
        finally:
            c.close_ours()
            if shaders.exists():
                move(shaders, cache)
            if which in first:
                if parked[which].exists():
                    raise c.Cant(f"{parked[which]} is in the way")
                move(c.LAB, parked[which])

    def fps(run_):
        m = re.search(r"([\d.]+) fps average, slowest 1% together ([\d.]+) fps", run_.get("result", ""))
        if not m or run_.get("integrity_issue"):
            raise c.Cant(f"a run without a proper result: {run_.get('integrity_issue') or run_.get('result')}")
        return float(m[1]), float(m[2])

    def answer(fine, why, **more):
        return dict(ok=fine, answer=c.OK if fine else c.BROKEN, why=why, build=b["name"], old_sha256=c.sha(old_zip), new_sha256=c.sha(new_zip), memory=memory, **more)

    for w in parked.values():
        c.unlink(w)
    try:
        c.copy(c.Path(b["shaders"]), cache)
        files = [measuring(old_zip), measuring(new_zip)]
        if not files[0] or not files[1]:
            raise c.Cant("one of the zips has none of the files that measure")
        differ = sorted(f for f in files[0].keys() | files[1].keys() if files[0].get(f) != files[1].get(f))
        starts = [start_of(run(w, "deck-spin")) for w in ("old", "new")]
        differ += [f"the start: {k}" for k in starts[0] if starts[0][k] != starts[1][k]]
        if not differ and not earlier:
            return answer(True, "the flight, the timers, the save and everything the game is started with are the same as in the old Lab, so no long runs. The work the Lab itself does during a run is not compared by this", runs=0)
        c.say("not the same as in the old Lab:", *differ)
        c.write_turn(second="timed")
        got = dict(old=[], new=[])
        for pair in (("old", "new"), ("new", "old"), ("old", "new"))[1 if earlier else 0:]:
            for w in pair:
                got[w].append(fps(run(w, "benchmark")))
            n = len(got["old"])
            if earlier:
                if n == 2:
                    fine, words = judge_on(earlier, got)
                    return answer(fine, f"{words}. Three pairs show a change of about {SEES[3]} % or more, not a smaller one", runs=4, differs=differ, earlier=earlier)
                continue
            if n != 2:                      # (after the first pair, and after all three)
                fine, words = judge(got["old"], got["new"])
                if fine or n == 3:
                    return answer(fine, f"{words}. {n} run{'s' * (n > 1)} with each Lab show a change of about {SEES[n]} % or more, not a smaller one", runs=2 * n, differs=differ)
    finally:
        c.write_turn(second="untimed")
        for w in parked.values():
            c.keep_logs(w)
            c.unlink(w)
        c.unlink(cache)


def selftest():
    must = lambda x, what: x or sys.exit("FAILED: " + what)
    must(judge([(51.7, 33.2)], [(51.5, 34.2)])[0], "two runs of Nerr 7.2 are the same")
    must(not judge([(51.7, 33.2)], [(50.0, 33.0)])[0], "3 % less is not seen")
    must(judge([(47.3, 32.9), (45.4, 32.6), (45.4, 33.5)], [(45.4, 33.5), (45.5, 33.1), (47.0, 33.2)])[0], "one odd run on each side")
    must(not judge([(51.7, 33.2), (51.5, 34.2), (51.5, 33.7)], [(50.6, 33.5), (50.5, 33.6), (50.4, 33.9)])[0], "2 % less in three runs is not seen")
    must(not judge([(51.7, 33.2)] * 3, [(51.7, 31.0)] * 3)[0], "more stutter is not seen")
    first = dict(old=[(28.0, 21.0)], new=[(27.4, 21.0)])         # (Hustler 10, 30 Dec 2026)
    on = lambda old, new: judge_on(first, dict(old=[(x, 21.0) for x in old], new=[(x, 21.0) for x in new]))[0]
    must(on([28.0, 27.9], [27.9, 28.0]), "the same twice after one odd pair")
    must(not on([28.0, 28.0], [27.5, 27.5]), "2 % less three times is not seen")
    must(not on([28.0, 28.0], [28.6, 28.6]), "an earlier pack that was slower hides a newer one that is off the other way")
    a = dict(extra_settings=[r"X_SAVE=E:\L\Data\Cache\Save copy\0cea85e1", "X_FRAME_RATE=1000"], measurement=dict(key="v3"))
    b = dict(a, extra_settings=["X_FRAME_RATE=1000", r"X_SAVE=E:\L\Data\Cache\Save copy\bb5daea5"])
    must(start_of(a) == start_of(b), "the same start in another order")
    must(start_of(a) != start_of(dict(a, extra_settings=a["extra_settings"][:1])), "a cap that is gone is not seen")
    must(all(MEASURES.search(f) for f in ("L/Data/App/RouteBench/ltl-route-bench.dll", "L/Data/App/ltl-cardtimer.dll", "L/Data/Benchmark save/x")) and not MEASURES.search("L/Data/App/Deck/deck-1.jpg"), "which files measure")
    print("ok")


if __name__ == "__main__":
    selftest() if "--selftest" in sys.argv else sys.exit("check.py --old OLD.zip runs this")
