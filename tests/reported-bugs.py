#!/usr/bin/env python3
"""Every reported bug has a test that stays, and a release has to pass them all. The list: tests/reported-bugs.txt.

  python3 tests/reported-bugs.py          builds the Lab and runs every self-check, the window's too, and tools/build-mix; then looks for each
                                          reported bug's own test among them. Under 3 minutes, on Linux. Passed: it writes
                                          src/bin/reported-bugs-passed.txt, which tools/pack-windows and build-linux.sh ask for.
  python3 tests/reported-bugs.py list     only looks whether the list is whole (a second)
  python3 tests/reported-bugs.py passed   did today's source pass? Exit code 1: no
  python3 tests/reported-bugs.py test     checks this script itself

Needs what building the Lab on Linux needs (.NET 10, Rust, g++), xvfb, and git with the way to github.com for the older version."""
import concurrent.futures, json, os, pathlib, re, shutil, subprocess, sys, tempfile, urllib.request

root = pathlib.Path(__file__).resolve().parent.parent
LIST, REPORTS, PASSED = root / "tests/reported-bugs.txt", root / "tests/reports", root / "src/bin/reported-bugs-passed.txt"
PUBLIC = "SuperPlasmaPanda/Leonida-Test-Lab"
OLDER = "4.0.1"   # (the last version that mixed builds up: an update from it has to put them right)
ORDERS = 3        # (in how many orders tools/build-mix adds its builds)
SOURCE = ["src", "app", "packs", "rules", "tests", "tools/build-mix", "tools/build-sheets", "tools/fake-builds", "tools/rebuild-report", "tools/report-relay/fixtures"]   # (what the checks are made from; Pack.cs has no list of its own, it reads the note's)
KINDS = ("test", "saved", "mix", "rebuilt", "windows", "none")


def read(text):
    """[(who, what, [(kind, value)])], and what is wrong with the list."""
    bugs, wrong = [], []
    for n, line in enumerate(text.splitlines(), 1):
        if not line.strip() or re.match(r"#(?!\d)", line): continue
        if line[0] != " ":
            who, _, what = line.partition(": "); bugs.append((who, what.strip(), []))
            if not what.strip(): wrong.append(f"line {n}: it doesn't say what the person saw")
        else:
            kind, _, value = line.strip().partition(": ")
            if kind not in KINDS or not value or not bugs: wrong.append(f"line {n}: not understood: {line.strip()}")
            else: bugs[-1][2].append((kind, value))
    if not bugs: wrong.append("the list is empty")
    for who, what, tests in bugs:
        if not tests: wrong.append(f"{who}: {what}: no test")
    return bugs, wrong


def private(text):
    """What would tell who sent a report: a person's folder, an e-mail address."""
    return re.findall(r"(?i)[a-z]:[\\/]+users[\\/]+\w+|/home/\w+|[\w.+-]+@[\w-]+\.\w{2,}", text)


def results(said):
    """What a self-check printed -> {name: passed}. A name that failed anywhere has failed."""
    got = {name: True for name in re.findall(r"(?m)^ok +(.*) \(\d+ ms\)\r?$", said)}
    for line in re.findall(r"(?m)^FAIL +(.*?)\r?$", said):   # (its reason follows after ": ", which a name can have too: every beginning of the line counts as failed)
        got.update({line[:at]: False for at in [m.start() for m in re.finditer(": ", line)] + [len(line)]})
    return got


def missing(bugs, checks, mix, saved, sources, rebuilt={}):
    """The reported bugs whose test is not there or did not pass."""
    bad = []
    for who, what, tests in bugs:
        for kind, value in tests:
            why = None
            if kind == "test": why = None if checks.get(value) else "failed" if value in checks else "there is no such check any more"
            elif kind == "saved": why = "tests/reports has no such file" if value not in saved else None if checks.get("saved bug reports") else "failed"
            elif kind == "mix": why = None if mix.get(value) else "failed or not made"
            elif kind == "rebuilt": why = None if rebuilt.get(value) else "failed" if value in rebuilt else "tests/rebuilt has no such file"
            elif kind == "windows" and f'step("{value}"' not in sources: why = "there is no such check any more"
            if why: bad.append(f"{who}: {what}\n      {kind}: {value}\n      {why}")
    return bad


def run(*command, **more):
    r = subprocess.run([str(c) for c in command], stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, errors="replace", **more)
    return r.returncode, r.stdout


def must(*command, **more):
    code, said = run(*command, **more)
    if code: sys.exit(f"{said[-3000:]}\nNOT CHECKED: {' '.join(map(str, command))} ended with {code}")
    return said


def git(*a): return must("git", "-C", root, *a).strip()


def changed(): return git("status", "--porcelain", "--", *SOURCE)


def note(): return "".join(f"{p} {git('rev-parse', 'HEAD:' + p)}\n" for p in SOURCE)


def older():
    """The older version's ltl, built once from its public source."""
    at = root / "src/bin" / ("older-" + OLDER); exe = at / "src/bin/ltl/ltl"
    if exe.exists(): return exe
    shutil.rmtree(at, ignore_errors=True)
    must("git", "clone", "-q", "--depth", "1", "-c", "advice.detachedHead=false", "--branch", "v" + OLDER, f"https://github.com/{PUBLIC}", at)
    must("dotnet", "publish", at / "src/Ltl.Cli", "-c", "Release", cwd=at)
    return exe


def on_github(bugs):
    """Reports on the public page that the list doesn't have. None: the page could not be asked."""
    known = {int(n) for who, _, _ in bugs for n in re.findall(r"#(\d+)", who)}; got = []
    try:
        for page in range(1, 20):
            ask = urllib.request.Request(f"https://api.github.com/repos/{PUBLIC}/issues?state=all&per_page=100&page={page}", headers={"User-Agent": "reported-bugs"})
            with urllib.request.urlopen(ask, timeout=20) as r: some = json.load(r)
            got += some
            if len(some) < 100: break
    except (OSError, ValueError): return None
    return [f"#{i['number']}: {i['title']}" for i in got if "pull_request" not in i and i["number"] not in known and not re.search(r"\[request\]|\[test\]", i["title"])]


def the_list():
    text = LIST.read_text(encoding="utf-8"); bugs, wrong = read(text)
    wrong += [f"private, take it out: {p} ({f.name})" for f in [LIST, *REPORTS.glob("*.json"), *(root / "tests/rebuilt").glob("*.json")] for p in private(f.read_text(encoding="utf-8"))]
    if wrong: sys.exit("\n".join(wrong) + "\nNOT RIGHT: tests/reported-bugs.txt")
    return bugs


def main():
    bugs = the_list(); PASSED.unlink(missing_ok=True); before = (changed(), note())
    print("building the Lab", flush=True)
    must("dotnet", "publish", root / "src/Ltl.Cli", "-c", "Release", cwd=root)
    must("dotnet", "publish", root / "src/Ltl.App.Avalonia", "-c", "Release", cwd=root)
    old = older(); ltl = root / "src/bin/ltl/ltl"; ended, checks, mix = [], {}, {}

    def judge(name, code, said):
        print(said, flush=True); ended.append((name, code))

    # (alone: some of these measure time)
    code, said = run(ltl, "selftest"); judge("the self-checks", code, said); checks.update(results(said))
    with tempfile.TemporaryDirectory(prefix="ltl-window-") as own, concurrent.futures.ThreadPoolExecutor() as pool:
        app = pathlib.Path(own) / "leonida-test-lab"; shutil.copy2(root / "src/bin/Lab-linux/leonida-test-lab", app)
        # (started outside the source, so it can't fly the camera flight's check nor make the stand-in builds. The run above did: being left out is no failure here)
        env = {k: v for k, v in os.environ.items() if k not in ("LTL_FLIGHT_CHECK", "LTL_FAKE_CHECK")}
        window = pool.submit(run, "xvfb-run", "-a", app, "--selftest", cwd=own, env=env, timeout=600)
        again = pool.submit(run, sys.executable, root / "tools/rebuild-report/rebuild.py", "check", ltl)
        code, said = run(sys.executable, root / "tools/build-mix/mix.py", ltl, "--seeds", ORDERS, "--from", old); judge("many builds in one Lab", code, said)
        rounds = re.findall(r"(?m)^(ok|BAD) +(new Lab|update from .*?), order", said)
        for good, which in rounds: which = f"update from {OLDER}" if which != "new Lab" else which; mix[which] = mix.get(which, True) and good == "ok"
        code, said = again.result(); judge("problems rebuilt from reports", code, said); rebuilt = {name: good == "ok" for good, name in re.findall(r"(?m)^(ok|BAD) +rebuilt (\S+)$", said)}
        code, said = window.result(); wrote = app.parent / "Data/Results/Internal/selftest.txt"
        said = wrote.read_text(encoding="utf-8-sig", errors="replace") if wrote.exists() else said
        judge("the window's self-checks", code, said)
        for name, good in results(said).items(): checks[name] = checks.get(name, True) and good

    sources = "".join(f.read_text(encoding="utf-8", errors="replace") for f in (root / "src").glob("Ltl.App.Wpf/**/*.cs"))
    bad = missing(bugs, checks, mix, {f.name for f in REPORTS.glob("*.json")}, sources, rebuilt)
    for line in on_github(bugs) or []: print("reported on GitHub, not in tests/reported-bugs.txt yet: " + line)
    for b in bad: print("FAIL  " + b)
    failed = [name for name, code in ended if code]
    for name in failed: print(f"FAIL  {name}: see above")
    count = sum(1 for _, _, t in bugs if any(k != "none" for k, _ in t)); only = [v for _, _, t in bugs for k, v in t if k == "windows"]
    if bad or failed: print(f"NOT PASSED: {len(bad)} tests of reported bugs, {len(failed)} of {len(ended)} runs"); return 1
    print(f"ALL PASSED: {count} reported bugs with a test, {len(bugs) - count} without one ({len(only)} tests run on Windows only: GitHub's Windows job makes them)")
    if before != ("", note()) or changed(): print("Not noted as passed: there are changes that are not committed"); return 0
    PASSED.write_text(before[1], encoding="ascii"); return 0


def passed():
    if not PASSED.exists(): print("the tests of the reported bugs have not passed yet: python3 tests/reported-bugs.py"); return 1
    if changed() or PASSED.read_text(encoding="ascii") != note(): print("the source has changed since the reported bugs' tests passed: python3 tests/reported-bugs.py"); return 1
    return 0


def test():
    text = "# a comment\n#1, #2: It broke\n  test: a: check\n  mix: new Lab\nMax: Odd\n  none: why\n"
    bugs, wrong = read(text); assert not wrong and [b[0] for b in bugs] == ["#1, #2", "Max"] and bugs[0][2] == [("test", "a: check"), ("mix", "new Lab")]
    for broken in ("", "#1: It broke\n", "#1: It broke\n  tset: a\n", "#1: \n  test: a\n", "  test: a\n"): assert read(broken)[1], broken
    got = results("ok    a: check (3 ms)\nok    b (x) (12 ms)\nFAIL  c: d: System.Exception: e: f\nok lies\n")
    assert got["a: check"] and got["b (x)"] and got["c"] is False and got["c: d"] is False
    assert results("FAIL  a: why\nok    a (1 ms)\n")["a"] is False
    only = lambda kind, value: [("#1", "x", [(kind, value)])]; ok = {"a": True, "f": False, "saved bug reports": True}
    for kind, value, fine in [("test", "a", 1), ("test", "f", 0), ("test", "gone", 0), ("saved", "s.json", 1), ("saved", "t.json", 0), ("mix", "new Lab", 1), ("mix", "update", 0), ("windows", "w", 1), ("windows", "v", 0), ("none", "z", 1)]:
        assert (missing(only(kind, value), ok, {"new Lab": True}, {"s.json"}, 'step("w", () =>') == []) == bool(fine), (kind, value)
    assert not missing(only("rebuilt", "r.json"), {}, {}, set(), "", {"r.json": True}) and missing(only("rebuilt", "r.json"), {}, {}, set(), "", {"r.json": False}) and missing(only("rebuilt", "r.json"), {}, {}, set(), "")
    assert missing(only("saved", "s.json"), {"saved bug reports": False}, {}, {"s.json"}, "")
    assert private(r"C:\Users\somebody\x") and private("a.b" + "@mail.com") and not private(r"<path>\settings.ini, 1@2")
    print("ok"); return 0


if __name__ == "__main__":
    way = sys.argv[1] if len(sys.argv) > 1 else ""
    if way == "list": print(f"{len(the_list())} reported bugs")
    elif way in ("", "passed", "test"): sys.exit({"": main, "passed": passed, "test": test}[way]())
    else: sys.exit(__doc__)
