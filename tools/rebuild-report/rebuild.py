#!/usr/bin/env python3
"""Reads a bug report, sets up a Lab like the tester's, does what the tester did, and says whether the same problem shows up.

  python3 tools/rebuild-report/rebuild.py 75                 public GitHub issue 75 (or a file: the report's .json, or its text)
      --only-read     only what the report tells and what it lacks (a second)
      --save NAME     keeps it as a permanent test: tests/rebuilt/NAME.json. Read it before it is committed
      --keep          leaves the made-up Labs where they are, to look into
  python3 tools/rebuild-report/rebuild.py check <ltl>        rebuilds every tests/rebuilt/*.json in this Lab: none of the problems may be back
  python3 tools/rebuild-report/rebuild.py test               checks this script itself (no Lab needed)

It is the real Lab of the tester's version (its Linux program, built from the public source) and today's, with made-up builds: folders as the
real ones have them (tools/build-mix), a program (standin.c) that repeats the log lines and the exit code the report tells. So it rebuilds what the
LAB does wrong: names, lists, what it refuses, how it reads a log or an exit code. Not what a real game, a graphics card, Windows or a camera flight does.

A report is written by a stranger: it is only read. No link or file in it is opened, a name in it becomes one plain folder name inside the test's own
folder, only settings on the lists below reach a queue file, and the Labs run without any network, so nothing can be fetched or sent.
Needs what building the Lab on Linux needs (.NET 10, Rust, g++) and unshare."""
import argparse, concurrent.futures, contextlib, fcntl, importlib.util, json, os, pathlib, re, shutil, subprocess, sys, tempfile, urllib.request

here = pathlib.Path(__file__).resolve().parent; root = here.parent.parent; SAVED = root / "tests/rebuilt"; PUBLIC = "SuperPlasmaPanda/Leonida-Test-Lab"


def script(name, path):
    spec = importlib.util.spec_from_file_location(name, path); m = importlib.util.module_from_spec(spec); spec.loader.exec_module(m); return m


mix = script("mix", root / "tools/build-mix/mix.py"); bugs = script("bugs", root / "tests/reported-bugs.py")
LAYOUTS = mix.KNOWN + [("beer-0.15.6", ["beer"])]
TESTS_MAX, BUILDS_MAX, SAY_MAX, WAIT = 4, 40, 80, 2   # (how many failed tests are run again, builds are made, log lines are said, seconds a game stays)
# Lines of a report that may go into a queue file, with what their value may be. Never REPO, EXE, FETCH, GET, PREP, ARGS and the like: those are ours.
QUEUE = {"ROUTE": r"[a-z0-9-]{1,40}", "EXTERNAL": r"world:\d{1,3}", "TIMED": r"\d{1,3}", "COMMUNITY": "[01]", "TIMER": "[01]", "CAP": "keep", "PRESS": "[01]"}
VALUE = r"[\w.:+x-]{0,60}"
OWN_FOLDERS = {"native", "bin", "runtime", "app", "files", "game", "build", "release", "larp"}   # (a program's folder that says nothing about the build)


# ---------------- reading ----------------
def plain(name):
    """A name out of a report as one folder's name: no way out of the folder it is put in."""
    n = re.sub(r"[^\w .()+-]", "-", str(name or ""), flags=re.A)[:80].strip(" .-"); return n or "build"


def program_name(name): return re.sub(r"(?i)\.exe$", "", plain(name)) or "larp"


def fetch(what):
    """The report as (title, text)."""
    if re.fullmatch(r"#?\d+", what):
        ask = urllib.request.Request(f"https://api.github.com/repos/{PUBLIC}/issues/{what.lstrip('#')}", headers={"User-Agent": "rebuild-report"})
        with urllib.request.urlopen(ask, timeout=30) as r: got = json.load(r)
        return got["title"], got["body"] or ""
    text = pathlib.Path(what).read_text(encoding="utf-8-sig", errors="replace")
    try: r = json.loads(text)
    except ValueError: return text.split("\n")[0], text
    if "body" in r: return r.get("title", ""), r["body"] or ""
    # (as the Lab keeps a sent report: brought into the form the relay gives it on GitHub)
    row = lambda k, v: f"| {k} | {v or ''} |"
    return r.get("title") or f"[auto] {r.get('build')}: {r.get('check')}", "\n".join([r.get("message") or "", row("Check", "" if str(r.get("kind")).startswith("user-") else r.get("check")), row("Asked", r.get("asked")), row("The log says", r.get("log_says")),
        row("Build", f"{r.get('build_name')} {r.get('build_version')}"), row("Lab", r.get("lab_version")), "Log lines:\n```", *(r.get("proof") or []), "```"] + [f"<details><summary>{l['name']}</summary>\n\n```\n{l['text']}\n```\n</details>" for l in r.get("logs") or []])


def sections(text):
    text = text.replace("\r", "")
    got = {m[1]: m[2] for m in re.finditer(r"<details><summary>(.*?)</summary>\s*```\n(.*?)\n?```", text, re.S)}
    got.update({m[1]: m[2].strip("\n") for m in re.finditer(r"(?ms)^=== (.+?) ===\n(.*?)(?=^=== |\Z)", text)})
    return got


def build_of(label):
    """The build a test's name begins with: "native-1229-2157-warm" is one of "native"."""
    m = re.match(r"(.+?)-\d{4}-\d{4}(?:-\w+)*?-(?:warm|r\d+)$", label); return m[1] if m else re.sub(r"-(?:warm|r\d+)$", "", label)


def ended(text):
    """How a test ended, without what differs from PC to PC: times, folders, .exe."""
    t = re.sub(r"\s+", " ", text or "").strip(); t = re.sub(r"^done \((.*)\)$", r"\1", t); t = re.sub(r"(,|\()? ?\d+:\d\d in all\)?$", "", t); t = re.sub(r"; (run (once more|again).*|likely cause.*|exit code.*|ended by itself with.*|no exit code known.*)$", "", t)
    t = re.sub(r"^E\d\d, ", "", t); t = re.sub(r"(<path>|(?<![\w/])/)[^\s,;)]*", "<path>", t); t = re.sub(r"(?i)\.exe\b", "", t); t = re.sub(r"\bWindows\b|\bLinux\b", "the system", t)
    return re.sub(r"\d+(\.\d+)?", "#", t).strip(" .;(")


SIGNALS = {0xC0000005: 11, 0xC0000374: 6, 0xC0000409: 6, 0xC000001D: 4, 0xC0000094: 8}   # (Windows' codes of a crash, and what Linux ends a program with for the same)
FINE = re.compile(r"^(finished|bench route: finished|external: timed|timed|done|skipped|added|waiting|running|the build is ready|ok\b|canceled)", re.I)
# Ends that no Lab here can show again: what a real game did by itself (a stand-in would only be told to), or a part that only a Windows program has.
THE_GAMES = re.compile(r"^(not counted: |the game (closed by itself|froze|never opened|stood still)|stuck on a menu|stopped after|the flight)", re.I); WINDOWS_ONLY = re.compile(r"render\.pack|D3D12Core|D#D#|Windows version", re.I)
STAMP = r"\[?(\d{4}-\d\d-\d\d[ T]\d\d:\d\d(?::\d\d)?)\]? "


def read(title, text):
    """What a report tells, as facts: {lab, before, check, asked, proof, builds: [...], tests: [...], lacks: [...]}."""
    sec = sections(text); row = lambda k: (re.search(rf"(?m)^\| {k} \|\s*(.*?)\s*\|\s*$", text) or [None, ""])[1]; lacks = []
    f = {"title": title, "lab": (re.search(r"\d+\.\d+\.\d+", row("Lab")) or [None])[0], "before": None, "check": row("Check"), "words": " ".join(re.findall(r"(?m)^> ?(.*)$", text) or [text.partition("\n|")[0].strip()])[:600], "asked": [a.strip() for a in row("Asked").split(",") if "=" in a], "builds": {}, "tests": [], "lacks": lacks}
    f["check"] = re.sub(r" \[E\d\d\]$", "", f["check"]); state = sec.get("Builds, last tests and settings", ""); events = sec.get("Lab events (last 40 lines)", ""); errors = sec.get("Lab errors and tests not counted", "")
    m = re.search(r"Log lines:\s*```\n(.*?)\n?```", text, re.S); f["proof"] = [re.sub(r"^((DLSS|FSR|XeSS) not available|the game's own crash report): ", "", l) for l in m[1].split("\n")] if m else []   # (those words are the Lab's, not the game's)
    says = row("The log says"); f["proof"] = [says if l.endswith("…") and len(l) > 40 and says.startswith(l[:-1]) else l for l in f["proof"]]   # (a line that was cut stands there whole)
    when = {}   # (name of a build -> the first time it is told of)

    def build(name, **more):
        b = f["builds"].setdefault(name, {"name": name}); b.update({k: v for k, v in more.items() if v}); return b

    # the list of builds (reports since 4.0.2): <name>: shown as "<name>", program <file> in "<folder>" (the Lab's own copy), <kind>, ...
    for m in re.finditer(r'(?m)^  (.+?): shown as "(.*?)", program (\S+?|.+?\.exe) in "(.*?)"(.*)$', state):
        build(m[1], shown=m[2], program=program_name(m[3]), folder=m[4], copy="(the Lab's own copy)" in m[5], hidden=", HIDDEN" in m[5], half=(re.search(r"NOT READY: (.*?)(?:, ONLY|$)", m[5]) or [None, None])[1])
    # the last tests, from three places. A test tells its build's program and settings as well.
    tests = {}

    def test(at, label, how):
        name = build_of(label); when[name] = min(when.get(name, "9"), at.replace("T", " ")); build(name); t = tests.setdefault(label, {"label": label, "build": name, "at": at.replace("T", " ")}); how = ended(how)
        if how and not FINE.match(how): t["ended"] = how; t.pop("fine", None)
        elif how: t["fine"] = True
    for m in re.finditer(rf"(?m)^  {STAMP}([\w.+-]+-(?:warm|r\d+)): (.*)$", state):
        test(m[1], m[2], m[3]); code = re.search(r"exit code (-?\d+)", m[3]); tests[m[2]].update({"exit": int(code[1])} if code else {})
    for m in re.finditer(rf"(?m)^{STAMP}([\w.+-]+-(?:warm|r\d+)): (.*)$", errors.partition("Tests not counted:")[2].partition("Errors the Lab")[0]): test(m[1], m[2], m[3])
    for m in re.finditer(rf"(?m)^{STAMP}(started|done): (\S+)(?: \((.*)\))?$", events + "\n" + "\n".join(f["proof"])):
        if m[3].startswith("add-"): continue
        test(m[1], m[3], m[4] or "") if re.search(r"-(warm|r\d+)$", m[3]) else None
    for m in re.finditer(rf"(?m)^{STAMP}([\w.+-]+-(?:warm|r\d+)): (?:an? )?[\w -]*? ?fork \((\S+), ([A-Z0-9]+)_ settings\)", events): build(build_of(m[2]), program=program_name(m[3]), prefix=m[4])
    # (added while the events were kept: "started: add-<folder>-<time>", then "added: <the name the Lab gave it>")
    adding = None
    for m in re.finditer(rf"(?m)^{STAMP}(started: add-|added: )(.+?)(?:-\d{{8,}})?( \(in the BUILD menu\))?$", events):
        if m[2] == "started: add-": adding = m[3]
        elif m[2] == "added: ":
            if adding and adding != m[3] and adding in f["builds"]: f["builds"][adding]["called"] = m[3]   # (known already under the name its tests have)
            elif adding and adding != m[3]: build(adding, called=m[3]); when.setdefault(adding, m[1])
            else: build(m[3]); when.setdefault(m[3], m[1])
            adding = None
    # the test or game its last parts are about: its settings, program, log and exit code
    for part in ("Last benchmark: ", ""):
        about = (re.search(r"(?m)^(?:Test: |crash record of )(\S+)", sec.get(part + "end of the game's log (60 lines)", "") + "\n" + sec.get("Crash record", "")) or re.search(r'"source": "([^"]+)"', sec.get("Last benchmark: settings the game was started with, and the settings check", "")) or [None, None])[1]
        given = (sec.get("Last benchmark: settings the game was started with, and the settings check") if part else sec.get("Settings the game was started with")) or ""
        given = [re.sub(r"\s+\([^()]*\)$", "", l) for l in given.partition("\n{")[0].split("\n") if "=" in l]; log = next((v for k, v in sec.items() if k.lower().startswith((part + "end of the game's log").lower())), "").split("\n")
        if not given and not any(log): continue
        if part and about in tests: tests[about].update(settings=given, log=log)
        elif not part: f["given"], f["log"] = given, log
        exe = next((l.replace("\\", "/").rsplit("/", 1)[-1].removeprefix("EXE=") for l in given if l.startswith("EXE=")), None)
        if part and about and exe: build(build_of(about), program=program_name(exe))
    # an automatic report: one test, which must end in the same check
    if f["check"]:
        name = (re.match(r"\[auto\] (.+?): ", title) or [None, row("Build")])[1]; code = re.search(r"exit code: \S+ \((-?\d+)\)", text); at = (re.search(rf"(?m)^{STAMP}", "\n".join(f["proof"])) or [None, "9"])[1]; build(name); when.setdefault(name, at)
        test(at, name + "-r1", ""); tests[name + "-r1"].update(check=f["check"], settings=f.get("given") or f["asked"], log=f.get("log") or f["proof"], **({"exit": int(code[1])} if code else {}), **({"exit": 0} if text.startswith("Automatic settings") or not code and f["check"] in ("Frame cap", "Upscaler / RR") else {}))
        if "own crash report" in f["check"] and "the game's own crash report: " not in text: lacks.append("the crash line the game wrote itself")
        lacks.append("(it was Play: a test is run in its place)" if any(l.startswith("Play: ") for l in f.get("log") or []) else "whether it was Play or a test: a test is run")
    # updates: the Lab the builds were added with
    m = re.search(r"(?m)^  \S+ (?:now running (\S+) \(was (\S+?)\)|from (\S+) to (\S+): installed)", state)
    if m: f["before"] = m[2] or m[3]
    order = list(f["builds"]); f["builds"] = sorted(f["builds"].values(), key=lambda b: (when.get(b["name"], when.get(b.get("shown"), "0")), order.index(b["name"])))[:BUILDS_MAX]
    f["tests"] = sorted(tests.values(), key=lambda t: t["at"])
    for b in f["builds"]:
        b["at"] = layout(b)
        if not b["at"][1] and state == "": lacks.append(f"where {b['name']}'s program lies in its folder" + ("" if b.get("program") else ", and what it is called") + ": guessed")
        if b.get("half"): lacks.append(f"{b['name']} is only half made (\"{b['half'][:80]}\"): that kind of program is a Windows file, a Linux Lab can't have it")
    if not state:
        lacks.append("the names shown for the builds, and all builds not tested lately (reports hold that since 4.0.2)")
        if "Lab events (last 40 lines)" in sec: lacks.append("which Lab the builds were added with, if it was updated since (reports hold that since 4.0.2)")
    if not f["lab"]: lacks.append("the Lab's version")
    if not f["builds"]: lacks.append("any build")
    for t in f["tests"]:
        how = t.get("ended", "")
        if how.startswith("not counted: "): pass   # (said of a flight that was timed: no flight here)
        elif THE_GAMES.match(how): lacks.append(f"why {t['build']} did this: \"{how}\"" + ("" if t.get("exit") is not None else ", nor its exit code") + ". A made-up game can't tell")
        elif WINDOWS_ONLY.search(how): lacks.append(f"(\"{how[:70]}...\" of {t['build']} needs Windows files, so it isn't tried)")
    return f


def squeeze(name): return re.sub(r"[^a-z]", "", re.sub(r"(?i)windows|win64|x64|linux|v?\d[\w.]*", "", name).lower())


def layout(b):
    """((folder of the release, its programs, the one that is picked), known?). From tools/build-mix where a build like it is on its list."""
    name, prog = b["name"], b.get("program"); asked = squeeze(b.get("called") and name or name); of = lambda p: p.rsplit("/", 1)
    fits = [(rel, ps) for rel, ps in LAYOUTS if not prog or any(of(p)[-1] == prog for p in ps)]
    best = max(fits, key=lambda l: (len(os.path.commonprefix([squeeze(l[0]), asked])), l[0] == name), default=None)
    if best and len(os.path.commonprefix([squeeze(best[0]), asked])) < min(4, len(squeeze(best[0])) or 4): best = None
    # (known by its program's folder alone, as "native" is: the release that has such a program there)
    if name.lower() in OWN_FOLDERS: best = next(((rel, ps) for rel, ps in fits if prog and any(p.lower().startswith(name.lower() + "/") for p in ps)), None)
    if best:
        rel, ps = best; pick = next((p for p in ps if of(p)[-1] == prog and (name.lower() in OWN_FOLDERS and p.lower().startswith(name.lower() + "/") or b.get("folder") and p.lower().startswith(b["folder"].lower() + "/"))), None)
        return (plain(rel) if name.lower() in OWN_FOLDERS else plain(name), ps, pick), True
    prog = prog or "larp"; inside = b.get("folder", name) if name.lower() in OWN_FOLDERS or b.get("folder") else None
    if name.lower() in OWN_FOLDERS: return ("a build", [f"{plain(name)}/{prog}"], None), False
    return (plain(name), [f"{plain(inside)}/{prog}" if inside and plain(inside) != plain(name) else prog], None), bool(b.get("folder"))


# ---------------- the plan: all of it that a permanent test keeps ----------------
def settings(lines, prefix):
    """The report's settings that may go into a queue file."""
    o = []
    for l in lines or []:
        k, _, v = l.partition("="); k = k.strip(); v = v.strip()
        if k in QUEUE: ok = re.fullmatch(QUEUE[k], v)
        else: ok = re.fullmatch(rf"(VICTORY|LARP|{prefix})_[A-Z0-9_]{{1,60}}", k) and re.fullmatch(VALUE, v, re.A) and not re.search("DIR|PATH|FILE|DLL", k)
        if ok: o.append(f"{k}={v}")
    return o


def planned(f):
    builds, names, tests, bad = [], {}, [], {}
    for b in f["builds"]:
        (rel, ps, pick), _ = b["at"]; prog = (pick or ps[0]).rsplit("/", 1)[-1]; prefix = re.sub("[^A-Z0-9]", "", b.get("prefix") or prog.split("-")[0].upper()) or "LARP"; same = sum(x["folder"].lower() == rel.lower() for x in builds)
        one = {"folder": rel if not same else f"{same + 1}/{rel}", "programs": ps, "pick": pick, "prefix": prefix, "how": "zip" if b.get("copy") else "program" if pick else "folder"}
        one["shown"] = plain(b["shown"]) if b.get("shown") and not b.get("copy") else plain(rel.rsplit("/", 1)[-1]); names[b["name"]] = len(builds); builds.append(one)
    for t in f["tests"]:
        if not t.get("check") and (not t.get("ended") or THE_GAMES.match(t["ended"]) or WINDOWS_ONLY.search(t["ended"])): continue
        bad.setdefault((t["build"], t.get("ended"), t.get("check")), t)   # (the same end twice shows nothing new)
    for t in list(bad.values())[-TESTS_MAX:]:
        if t["build"] not in names: continue
        i = names[t["build"]]; log = [re.sub(r"[\x00-\x1f]", " ", l)[:1500] for l in t.get("log") or []][-SAY_MAX:]
        tests.append({"build": i, "settings": settings(t.get("settings"), builds[i]["prefix"]), "say": log, "exit": t.get("exit", 1), "ended": t.get("ended"), "check": t.get("check")})
    return {"about": f["title"], "lab": f["lab"], "added_with": f["before"], "builds": builds, "tests": tests}


# ---------------- the Lab ----------------
BUILDS_COMMAND = 'if (args.Length > 0 && args[0] == "builds") { foreach (var b in Data.KnownBuilds()) Console.WriteLine(Json.Write(new System.Collections.Generic.Dictionary<string, object> { ["name"] = b.Name, ["shown"] = U.PrettyFull(b.Name), ["exe"] = b.Exe, ["cache"] = Engine.CacheName(b.Dir) }).Replace("\\r", "").Replace("\\n", "")); return 0; }\n            '


@contextlib.contextmanager
def alone(name):
    """Two of these scripts at once don't build the same Lab at the same time."""
    at = root / "src/bin"; at.mkdir(exist_ok=True)
    with open(at / f"building-{name}.lock", "w") as f: fcntl.flock(f, fcntl.LOCK_EX); yield


def lab_of(version):
    """That version's ltl, built once from its public source; None: it can't be (before 3.0 the Lab was for Windows only)."""
    if not version or not re.fullmatch(r"\d+\.\d+\.\d+", version) or int(version.split(".")[0]) < 3: return None
    with alone(version): return built(version)


def built(version):
    at = root / "src/bin" / ("rebuild-" + version); exe = at / "src/bin/ltl/ltl"
    if exe.exists(): return exe
    shutil.rmtree(at, ignore_errors=True)
    if bugs.run("git", "clone", "-q", "--depth", "1", "-c", "advice.detachedHead=false", "--branch", "v" + version, f"https://github.com/{PUBLIC}", at)[0]: return None
    cli = at / "src/Ltl.Cli/Cli.cs"; text = cli.read_text(encoding="utf-8")
    if '"builds"' not in text: cli.write_text(text.replace("return Agent.Main(args);", BUILDS_COMMAND + "return Agent.Main(args);", 1), encoding="utf-8")   # (it couldn't say its list of builds yet)
    code, said = bugs.run("dotnet", "publish", at / "src/Ltl.Cli", "-c", "Release", cwd=at)
    if code: print(f"Lab {version} could not be built:\n{said[-1500:]}"); return None
    return exe


def knows(exe, key):
    """Does that version's source know this line of a queue file?"""
    return any(f'"{key}' in f.read_text(encoding="utf-8", errors="replace") for f in (pathlib.Path(exe).parents[3] / "src/Ltl.Core").glob("*.cs"))


def today():
    with alone("today"): bugs.must("dotnet", "publish", root / "src/Ltl.Cli", "-c", "Release", cwd=root)
    return root / "src/bin/ltl/ltl"


class Rebuilt:
    """One Lab with the plan's builds and tests in it."""
    def __init__(s, plan, top, standin):
        s.plan, s.top, s.standin = plan, pathlib.Path(top), standin; s.lab = s.top / "Lab"; s.res = s.lab / "Data/Results/Internal"; s.games = s.top / "Games"; s.n = 0
        save = s.lab / "Data/Benchmark save/7952987A/saves/0009000000000001/00000000-0000-0000-0000-00007952987a"; save.mkdir(parents=True); (save / "save.dat").write_text("x")
        (s.top / "thegame").mkdir(); (s.top / "thegame/game_scarlett_master.exe").write_text("x"); (s.res / "queue").mkdir(parents=True)
        # (reports on, so the Lab writes the ones it would send; no relay, so they stay in its outbox)
        (s.lab / "Settings.txt").write_text(f"GameDir={s.top / 'thegame'}\r\nReportRelay=\r\nSendBugReports=1\r\nReportsFull=1\r\nReportsMore=1\r\n")
        for i, b in enumerate(plan["builds"]):
            for p in b["programs"]: s.program(s.inside(b["folder"], p), b, f"{i}|{p}")
            (s.games / b["folder"] / "README.txt").write_text("x")

    def inside(s, *parts):
        at = s.games.joinpath(*parts).resolve()
        if not at.is_relative_to(s.games.resolve()) or at == s.games.resolve(): raise SystemExit(f"leads out of the test's folder: {parts}")
        return at

    def program(s, at, b, mark):
        words = {b["prefix"] + "_" + k for k in ("GAME_DIR", "VSYNC", "FRAME_RATE", "CACHE_DIR", "DLSS")} | {l.split("=")[0] for t in s.plan["tests"] if s.plan["builds"][t["build"]] is b for l in t["settings"]}
        body = s.standin + mix.WORDS + b"\0".join(sorted(w.encode() for w in words)) + b"\0MARK:" + mark.encode() + b"\0"
        at.parent.mkdir(parents=True, exist_ok=True); at.write_bytes(body + b"\0" * max(0, (1 << 20) + 100 - len(body))); at.chmod(0o755)

    def ltl(s, exe, *a):
        """The Lab, with no network at all: a report must never be sent and nothing fetched from here."""
        run = ["unshare", "-rn", str(exe), "--lab", str(s.lab), *a]
        r = subprocess.run(run, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, errors="replace", timeout=300, cwd=s.top, env={"PATH": os.environ["PATH"], "HOME": str(s.top), "LANG": "C.UTF-8", "DISPLAY": ""})
        if r.returncode: raise SystemExit(f"NOT CHECKED: the Lab ended with {r.returncode}: {r.stdout[-1500:]}")
        return r.stdout

    def queue(s, exe, label, lines):
        # (a key that version doesn't know yet would have it refuse the whole test)
        lines = [l for l in lines if l.split("=")[0] not in ("SHOWN", "LOCKED") or knows(exe, l.split("=")[0])]; s.n += 1
        (s.res / f"queue/0-{s.n:04d}.txt").write_text("\r\n".join([label, *lines]) + "\r\n")

    def builds(s, exe):
        got = {}
        for l in s.ltl(exe, "builds").splitlines():
            if l.startswith("{") and (b := json.loads(l)).get("exe") and os.path.exists(b["exe"]):
                m = re.search(rb"\0MARK:(\d+)\|([^\0]+)\0", pathlib.Path(b["exe"]).read_bytes())
                if m: got.setdefault(int(m[1]), []).append({**b, "program": m[2].decode()})
        return got

    def add(s, exe, i):
        b = s.plan["builds"][i]; where = s.inside(b["folder"]); name = re.sub(r"[^\w.-]", "-", b["folder"].rsplit("/", 1)[-1], flags=re.A); lines = ["WHY=Adds it"]
        if b["how"] == "zip":
            own = s.lab / "Data/Builds" / name
            while own.exists(): own = own.with_name(own.name + "-b")
            z = shutil.make_archive(str(s.top / f"download-{i}"), "zip", where.parent, where.name); lines += [f"REPO={own}", f"FETCH={z}", "AUTO=1", "COMPILE=0"]
        elif b["how"] == "program": at = where / b["pick"]; lines += [f"REPO={at.parent}", "PREBUILT=1", f"EXE={at}", "SHOWN=" + b["shown"]]
        else: lines += [f"REPO={where}", "AUTO=1", "COMPILE=0", "SHOWN=" + b["shown"]]
        s.queue(exe, f"add-{name}-{i:04d}", lines + ["LAUNCHER=capture", "PREPARE=1", "ARGS=--console series-x"]); return s.ltl(exe, "run")

    def test(s, exe, n):
        """Runs one of the tests. Answers how it ended, and the checks of the reports the Lab would have sent."""
        t = s.plan["tests"][n]; b = s.plan["builds"][t["build"]]; its = next(iter(s.builds(exe).get(t["build"], [])), None); label = f"test{n}-r1"
        if not its: return "the build is not in the Lab's list", []
        at = pathlib.Path(its["exe"]); pathlib.Path(str(at) + ".does").write_text("".join(f"say {l}\n" for l in t["say"]) + f"after {WAIT}\n" + (f"signal {SIGNALS[code]}\n" if (code := t["exit"] & 0xFFFFFFFF) in SIGNALS else f"exit {code & 255 or int(code > 0)}\n"))
        given = t["settings"]   # (no ROUTE among them: a deck spin, which every version has)
        s.queue(exe, label, ["WHY=As the tester's", f"REPO={at.parent}", "PREBUILT=1", f"EXE={at}", "LAUNCHER=1", "ARGS=--console series-x", "MAXSECONDS=60", "LOCKED=0", *([] if any(l.startswith("EXTERNAL=") for l in given) else ["EXTERNAL=world:30"]), *([] if any(l.startswith("TIMED=") for l in given) else ["TIMED=44"]), *given])
        s.ltl(exe, "run"); st = s.res / f"{label}-status.txt"; out = s.res / "reports/outbox"; checks = [json.loads(f.read_text(encoding="utf-8-sig")) for f in out.glob("*.json")] if out.exists() else []
        return ended(st.read_text(encoding="utf-8-sig") if st.exists() else ""), [c["check"] for c in checks if label.rsplit("-", 1)[0] in (c.get("build") or "")]


def like(a, b): a, b = (re.sub(r"[^a-z0-9]", "", x.lower()) for x in (a, b)); return a and b and (a in b or b in a)


def names_wrong(plan, before, now, asked):
    """What is wrong with the list of builds. before: each build's names right after it was added."""
    wrong = []; title = lambda i: plan["builds"][i]["folder"]
    for i in asked:
        its = now.get(i)
        if not before.get(i): continue   # (never added: said as such, it proves nothing)
        if not its: wrong.append(f"gone: {title(i)}"); continue
        if any(b.get("hidden") for b in its): wrong.append(f"hidden: {title(i)}")
        was = {b["program"]: b["shown"] for b in before.get(i, [])}
        for b in its:
            if b["program"] in was and not like(was[b["program"]], b["shown"]): wrong.append(f"renamed: {title(i)} was shown as {was[b['program']]}, now {b['shown']}")
            elif plan["builds"][i]["how"] != "zip" and not any(like(plan["builds"][i]["shown"], x["shown"]) for x in its): wrong.append(f"the name given is lost: {plan['builds'][i]['shown']}, shown as {b['shown']}")
    for what in ("shown", "cache"):
        of = {}; [of.setdefault(b[what].lower(), set()).add(i) for i, its in now.items() for b in its]
        wrong += [f"one {'name shown' if what == 'shown' else 'cache folder'} for several builds: {n}: {', '.join(title(i) for i in sorted(w))}" for n, w in of.items() if len(w) > 1]
    return sorted(set(wrong))


def rebuild(plan, exe, keep=False, first=None):
    """{names: [what is wrong], tests: [(how it ended, checks)]} of this plan in this Lab. first: the older Lab the builds were added with."""
    top = tempfile.mkdtemp(prefix="rebuilt-"); c = pathlib.Path(top) / "standin"; bugs.must("gcc", "-O1", "-static", "-o", c, here / "standin.c")
    try:
        lab = Rebuilt(plan, top, c.read_bytes()); before = {}; said = ""; n = range(len(plan["builds"]))
        for i in n:
            said += lab.add(first or exe, i); before[i] = lab.builds(first or exe).get(i, [])
        if first: said += lab.ltl(exe, "run")
        never = [i for i in n if not before[i]]; said = [l for l in said.splitlines() if re.search("refused|FAILED|not added|can't start yet|failed", l)]
        got = {"never": [plan["builds"][i]["folder"] for i in never], "said": said[-3:] if never else [], "names": names_wrong(plan, before, lab.builds(exe), n), "tests": [lab.test(exe, t) for t in range(len(plan["tests"]))], "at": top if keep else None}
        return got
    finally:
        if not keep: shutil.rmtree(top, ignore_errors=True)


def same(t, got):
    """Did this test end as the report says?"""
    how, checks = got; return t["check"] in checks if t.get("check") else how == t["ended"] or like(how[:60], t["ended"][:60])


def tell(f, plan, theirs, now):
    """The answer, in lines. Exit code 0: the same problem shows up."""
    o = [f"What the report tells: Lab {f['lab'] or '?'}, {len(plan['builds'])} builds, {len(f['tests'])} tests, {len(plan['tests'])} of them to run again"]
    o += [f"  {b['folder']} ({'the Lab got it' if b['how'] == 'zip' else 'its program was picked' if b['how'] == 'program' else 'its folder was picked'})" for b in plan["builds"]]
    if not f["check"]: o += ["What the person wrote:", "  " + f["words"]]
    if f["lacks"]: o += ["What the report doesn't tell:"] + ["  " + l for l in dict.fromkeys(f["lacks"])]
    if theirs is None: return o, None
    where = "their Lab " + f["lab"] if theirs is not now else "today's Lab"; asked = [t for t in plan["tests"] if t.get("check")]; shows = bool(theirs["names"]) and not asked; o.append(f"In {where}:")
    o += [f"  NOT ADDED  {b}" for b in theirs["never"]] + ["    " + l for l in theirs["said"]]
    o += [f"  WRONG  {w}" for w in theirs["names"]] or ["  the builds keep their names, shaders and places"]
    if asked and theirs["names"]: o.append("  (the report isn't about that: it doesn't count here)")
    for t, g in zip(plan["tests"], theirs["tests"]):
        hit = same(t, g); shows |= hit; o.append(f"  {'SAME  ' if hit else 'OTHER '} test of {plan['builds'][t['build']]['folder']}: theirs \"{t['check'] or t['ended']}\", here \"{g[0]}\"" + (f", would report \"{'; '.join(g[1])}\"" if g[1] else ""))
        if hit and (t["check"] or "").startswith("crash: "): o.append("         (the made-up game was told to end so: this shows what the Lab makes of it, not why the real game crashed)")
    if theirs is not now:
        o.append("In today's Lab:"); o += [f"  STILL  {w}" for w in now["names"]] or ["  the builds keep their names, shaders and places"]
        o += [f"  {'STILL ' if same(t, g) else 'GONE  ' if same(t, h) else 'OTHER '} test of {plan['builds'][t['build']]['folder']}: \"{t['check'] or t['ended']}\", here \"{g[0]}\"" + (f", would report \"{'; '.join(g[1])}\"" if g[1] else "") for t, g, h in zip(plan["tests"], now["tests"], theirs["tests"])]   # (gone: only what was there in theirs)
    said = any(same(t, g) for t, g in zip(plan["tests"], theirs["tests"]))
    o.append("THE SAME PROBLEM SHOWS UP" if said else "SOMETHING GOES WRONG HERE TOO: the lines WRONG above. Is it what the person wrote?" if shows else "CAN'T TELL: not every build could be added here" if theirs["never"] else "NOT REBUILT: nothing of it showed up here"); return o, shows


# ---------------- permanent tests ----------------
def nobody(plan):
    """The plan without what tells of a person: names given to a build or a test, and log lines with a number of a PC, a console or an account."""
    plan = json.loads(json.dumps(plan)); known = {squeeze(r) for r, _ in LAYOUTS}
    for t in plan["tests"]: t["say"] = [l for l in t["say"] if not re.search(r"(?i)\b[0-9a-f]{16,}\b|\w*Id\b|guid|serial|account|gamertag|BacktraceBreakpad", l)]
    for i, b in enumerate(plan["builds"]):
        if not like(b["shown"], b["folder"].rsplit("/", 1)[-1]): b["shown"] = f"Own name {i + 1}"
        if not any(k and squeeze(b["folder"]).startswith(k[:4]) for k in known): b["folder"] = f"{i + 1}/some-build"; b["shown"] = f"Some build {i + 1}"
    return plan


def save(name, f, plan, theirs):
    plan = nobody(plan); plan["about"] = "say in plain words what was wrong"
    plan["was"] = {"names": bool(theirs["names"]), "tests": [i for i, (t, g) in enumerate(zip(plan["tests"], theirs["tests"])) if same(t, g)]}
    text = json.dumps(plan, indent=1, ensure_ascii=False); found = bugs.private(text)
    if found: sys.exit(f"not saved, private: {found}")
    SAVED.mkdir(exist_ok=True); at = SAVED / (plain(name) + ".json"); at.write_text(text + "\n", encoding="utf-8")
    print(f"Saved: {at.relative_to(root)}. Read it, say in \"about\" what was wrong, and add this line at the report in tests/reported-bugs.txt:\n  rebuilt: {at.name}")


def check(exe):
    """Every saved one in this Lab, several at once: prints ok or FAIL for each."""
    def one(at):
        plan = json.loads(at.read_text(encoding="utf-8")); got = rebuild(plan, exe); bad = got["names"] if plan["was"]["names"] else []
        return at.name, bad + [f"ends again as \"{plan['tests'][i]['check'] or plan['tests'][i]['ended']}\"" for i in plan["was"]["tests"] if same(plan["tests"][i], got["tests"][i])]
    failed = 0
    with concurrent.futures.ThreadPoolExecutor(3) as pool:
        for name, bad in pool.map(one, sorted(SAVED.glob("*.json"))): failed += bool(bad); print(f"{'BAD' if bad else 'ok '}  rebuilt {name}" + "".join("\n       " + b for b in bad), flush=True)
    return int(failed > 0)


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter); a.add_argument("report"); a.add_argument("ltl", nargs="?"); a.add_argument("--only-read", action="store_true"); a.add_argument("--save"); a.add_argument("--keep", action="store_true"); o = a.parse_args()
    if o.report == "test": return test()
    if o.report == "check": return check(pathlib.Path(o.ltl or root / "src/bin/ltl/ltl").resolve())
    f = read(*fetch(o.report)); plan = planned(f)
    if o.only_read or not plan["builds"]: print("\n".join(tell(f, plan, None, None)[0])); return 0
    with concurrent.futures.ThreadPoolExecutor(3) as pool: new, old, first = pool.submit(today), pool.submit(lab_of, f["lab"]), pool.submit(lab_of, f["before"]); new, old, first = new.result(), old.result(), first.result()
    if not old: f["lacks"].append(f"(Lab {f['lab']} can't be built here, so only today's is tried)")
    with concurrent.futures.ThreadPoolExecutor(2) as pool: a, b = pool.submit(rebuild, plan, old, o.keep, first) if old else None, pool.submit(rebuild, plan, new, o.keep, first); now = b.result(); theirs = a.result() if a else now
    lines, shows = tell(f, plan, theirs, now); print("\n".join(lines))
    if o.keep: print("The Labs:", *{theirs["at"], now["at"]})
    if o.save:
        if not shows: sys.exit("not saved: a test of something that didn't show up here would prove nothing")
        save(o.save, f, plan, theirs)
    return 0 if shows else 1


def test():
    state = "\n".join(['Builds the Lab knows:', '  tequila-0.8.1: shown as "Tequila by Somebody", program tequila.exe in "native", Tequila, 3 settings', '  native (Vodka Continued): shown as "VODKA", program larp.exe in "native", Larp, 0 settings, HIDDEN, NOT READY: render.pack is not in <path>',
        '  my own: shown as "My own", program ../../x.exe in "..", Larp, 0 settings', '  Beer-0.15.6: shown as "Beer 0.15.6", program beer.exe in "Beer-0.15.6" (the Lab\'s own copy), Beer, 1 settings', "", "The Lab's updates:", "  2026-12-30T01:00:00 from 4.0.1 to 4.0.2: installed, restarting", "",
        "The last tests of all builds, newest first:", "  2026-12-30 02:00 Beer-0.15.6-1230-0159-r1: not run: the route /home/x/y is missing", "  2026-12-30 01:00 tequila-0.8.1-1230-0059-r1: the game closed by itself after 12 s; ended by itself with exit code 7; likely cause: x"])
    given = "LARP_UPSCALER=dlss\nLARP_DATA_DIR=/etc\nLD_PRELOAD=/x.so\nREPO=/etc\nFETCH=https://example.org/x.zip\nROUTE=../../x\nTIMED=44\nLARP_X=a b;c\nEXE=<path>\\beer.exe"
    report = json.dumps({"kind": "user-bug", "title": "names", "message": "they are mixed up", "lab_version": "4.0.2", "build_name": "Beer", "logs": [{"name": "Builds, last tests and settings", "text": state},
        {"name": "Last benchmark: settings the game was started with, and the settings check", "text": given + '\n\n{\n "source": "Beer-0.15.6-1230-0159-r1"\n}'}, {"name": "Last benchmark: end of the game's log (60 lines)", "text": "Test: Beer-0.15.6-1230-0159-r1\na line"}]})
    with tempfile.TemporaryDirectory() as top:
        at = pathlib.Path(top) / "r.json"; at.write_text(report); f = read(*fetch(str(at))); plan = planned(f); by = {b["shown"]: b for b in plan["builds"]}
        assert (f["lab"], f["before"], len(plan["builds"])) == ("4.0.2", "4.0.1", 4), f
        assert by["Tequila by Somebody"]["pick"] == "native/tequila" and by["Beer-0.15.6"]["how"] == "zip" and by["My own"]["programs"] == ["build/x"], plan
        assert [t["settings"] for t in plan["tests"]] == [["LARP_UPSCALER=dlss", "TIMED=44"]] and "a line" in plan["tests"][0]["say"] and any("half made" in l for l in f["lacks"]), (plan["tests"], f["lacks"])
        plan["tests"][0]["say"] += ["value: `a8ce6b4a97b611dd80b56b4a252f7276`", "ConsoleId 5"]; assert nobody(plan)["tests"][0]["say"] == [l for l in plan["tests"][0]["say"] if l not in plan["tests"][0]["say"][-2:]]
        assert "Somebody" not in json.dumps(nobody(plan)) and '"My own"' not in json.dumps(nobody(plan))
        for out in ("..", "a/../..", "/etc"):
            try: Rebuilt(dict(plan, builds=[dict(plan["builds"][0], folder=out)], tests=[]), tempfile.mkdtemp(dir=top), b"x")
            except (SystemExit, OSError) as e: assert isinstance(e, SystemExit), e
            else: raise AssertionError("got out: " + out)
    for bad in ("../../etc/passwd", "/abs", "..", "C:\\x\\..", "a\nb", ""): assert not re.search(r"[/\\\n]|^\.", plain(bad)), plain(bad)
    assert ended("done (the game closed by itself after 8 s; run once more, 00:08 in all)") == ended("the game closed by itself after 45 s") and build_of("native-1229-2157-warm") == "native" and build_of("my-set-r2") == "my-set"
    two = {"builds": [{"folder": "a", "shown": "A", "how": "folder"}, {"folder": "b", "shown": "B", "how": "folder"}], "tests": []}; one = lambda shown, cache: [{"program": "p", "shown": shown, "cache": cache}]
    assert not names_wrong(two, {0: one("A", "a"), 1: one("B", "b")}, {0: one("A", "a"), 1: one("B", "b")}, [0, 1])
    assert len(names_wrong(two, {0: one("A", "a"), 1: one("B", "b")}, {0: one("B", "b"), 1: one("B", "b")}, [0, 1])) == 3 and names_wrong(two, {0: one("A", "a")}, {}, [0, 1]) == ["gone: a"]
    print("ok"); return 0


if __name__ == "__main__": sys.exit(main())
