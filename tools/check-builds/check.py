r"""check.py: every popular build started through a packed Lab before a release (Max, 30 Dec 2026). Runs on Max's PC, on Windows.

  python -B check.py --zip Leonida-Test-Lab-X.zip --out FOLDER [--only NAME ...] [--turn NAME] [--list FILE]
  python -B check.py --selftest          the judging alone, anywhere, one second
  --old OLD.zip: afterwards also same.py, does the new Lab measure the same as that one? Its answer is "same" in builds-checked.json

Each build of builds.json is started from the zip's Lab: Play held at 40 fps, Play with the cap Off (both pressed on the Play page), Play with the cap of the
build's own launcher where it has one, then one short benchmark. Each is closed as soon as it is known. The answer per build: OK, LOOK (can't be told, a person
looks) or BROKEN, with the reason. What the game did counts, not what the Lab says it sent: Coroq was held at 60 fps while the Lab's own look and Coroq's log said uncapped.
FOLDER\builds-checked.json is for tools/release: "ok" only if every build is OK. Again with the same zip and FOLDER: the good ones are left out.
Exit 0 all good, 1 one is not, 2 the check itself could not run.
--turn: the name that stands in line 1 of pc-turn.txt already (a job of the waiting line, the release). Without it this waits until the PC is free, and takes the turn.

A Lab of its own (HOME\Lab) with the zip's own test save, sharing off. Never Max's Lab, saves or windows. Builds and their shaders are only read: a build is
started from a copy in HOME\builds (the Lab writes into a build's folder during a test), its shaders are copied into this Lab, and both copies are deleted after it.
Nothing is timed for a result: the fps never count."""
import argparse, csv, ctypes, filecmp, hashlib, json, os, re, shutil, statistics, subprocess, sys, threading, time, traceback, zipfile
from pathlib import Path

GAME = Path(r"E:\Games\GTA 6")
HOME = GAME / "check-builds"
LAB, TMP = HOME / "Lab", HOME / "temp"
IN, EXE = LAB / "Data" / "Results" / "Internal", LAB / "Leonida Test Lab.exe"
TURN = GAME / "repeatable-traffic" / "trial" / "pc-turn.txt"
HIDE, NEED = 0x08000000 * (os.name == "nt"), 5                  # (NEED: GB that stay free on E:)
CAP = 40                                    # (no build's default, which are 30 and 60: a cap that is not passed on shows)
SMALL = "1280x720"                          # (no build's default either, and fast enough to go far above 60 fps)
OK, LOOK, BROKEN = "OK", "LOOK", "BROKEN"


class Cant(Exception):
    """The check itself can't go on. Says nothing about a build."""


def say(*a):
    print(time.strftime("%H:%M:%S"), *a, flush=True)


# ---- judging: no PC in it ----
def made(text):
    """{what is counted: how far} of the shaders, from a build's log or the Lab's status. Only a count right beside the word, as the Lab reads it (CompileProgress.cs):
    a game writes lines with "shader" or "pipeline" in them all the time (Suspect 3.0.0)."""
    n = lambda x: float(x.rstrip("k").replace(",", "")) * (1000 if x.endswith("k") else 1)
    out, num = {}, r"(?<![\w=./:,-])(\d[\d,]*(?:\.\d+)?k?)"
    for line in text.splitlines():
        for m in re.finditer(num + r"\s*(?:/|of)\s*(\d[\d,]*(?:\.\d+)?k?)(?!\w|[,./]\d)", line):
            word = re.search(r"pipeline|shader", line[max(0, m.start() - 24):m.end() + 24], re.I)
            if word and 0 < n(m[2]) >= n(m[1]):
                out[word[0].lower()] = max(n(m[1]), out.get(word[0].lower(), 0))
        for what, rx in (("processed", r"unique shaders:.*processed:\s*(\d+)"), ("scanned", r"files scanned:\s*(\d+)"), ("read", num + r" files read"), ("found", num + r" found")):
            if m := re.search(rx, line):
                out[what] = max(n(m[1]), out.get(what, 0))
        if m := re.search(num + r"\s+(?:(?:shaders?|pipelines?)\s+)?being (?:made|compiled|built)", line):
            if re.search("pipeline|shader", line, re.I):
                out["left"] = max(-n(m[1]), out.get("left", float("-inf")))
    return out


class Patience:
    """How long a build is waited for: `minutes` without anything new. Making shaders is something new while a count of them goes further than ever before or their folder
    grows (Tequila 0.8.1 took 15 minutes over it, 30 Dec 2026, and was given up as hanging after 8), but never more than MOST minutes in all."""
    MOST = 40

    def __init__(self, minutes, now):
        self.minutes, self.began, self.moved, self.best, self.mb, self.making = minutes, now, now, {}, None, ""

    def more(self, now, said, mb=None):
        for what, far in made(said or "").items():
            if what in self.best and far > self.best[what]:
                self.moved, self.making = now, f"{abs(far):,.0f} {what}"
            self.best[what] = max(far, self.best.get(what, far))
        if mb is not None and self.mb is not None and mb >= self.mb + 1:
            self.moved, self.making = now, self.making or "its shader folder grows"
        if mb is not None and (self.mb is None or abs(mb - self.mb) >= 1):
            self.mb = mb
        return now - self.moved < 60 * self.minutes and now - self.began < 60 * self.MOST

    def why(self, now, said):
        spent = (now - self.began) / 60
        if self.making and now - self.moved < 60 * self.minutes:
            return f"still making shaders after {spent:.0f} minutes: {self.making[:200]}"
        return f"hangs: nothing new for {(now - self.moved) / 60:.0f} minutes, last: {(said or 'nothing')[:200]}"


def ended_so(where, after, session, last):
    """A game that is gone before this check closed it. The exit code 1 comes from an error as well as from being ended by hand: then it isn't said to be the build's fault."""
    code, how = session.get("exit_code"), session.get("end") or "how is not known"
    return (LOOK if code in (1, -1, None) else BROKEN), f"{where}: ended after {after:.0f} s, not by this check: {how} (exit code {code}). Its log ends: {last}"


def uncounted(where, seconds, anew, goes_on):
    """The Lab counts no more frames though the game runs on. In the new program of a build that started itself anew it can't on Windows: known, as long as its record goes on."""
    said = f"{where}: the Lab counted {seconds} s of frames and then no more, though the game runs on"
    if anew and goes_on:
        return LOOK, said + ": the build started itself anew, and the Lab can't count frames in the new program. The rest of its record goes on"
    return BROKEN, said + (": the build started itself anew, and the Lab's record stopped" if anew else "")


def seconds_of(ms):
    """Frame times to (fps, slowest frame in ms) of each whole second."""
    out, now = [], []
    for x in ms:
        now.append(x)
        if sum(now) >= 1000:
            out.append((len(now) * 1000 / sum(now), max(now)))
            now = []
    return out


def cap(seconds, asked, where, ms=()):
    """seconds: (fps, slowest frame in ms) of each. asked: the cap, None for Off. The fastest ones show a cap: in the slow ones the PC is the limit.
    A held second has all frames alike. Of 143 real runs on this PC (30 Dec 2026) 28 without a cap came near 60 by themselves: their slowest frame took 1.19 times
    the average or more, those of the 9 held ones 1.02 to 1.05. The fps alone can't tell them apart.
    ms: every frame, where they are known. A cap of 60 or less lets no frame be clearly shorter than 16.7 ms, and piles them up there. Coroq held at 60: 0 of 8,295 under 15 ms and
    19 % within 16 to 17 ms, ten times as many as beside it. Without a cap, at the same 41 fps: 10 % and no pile; Vodka 0.9.2 at 45 fps: 4 % and no pile."""
    top = sorted((s for s in seconds if s[0] > 1), reverse=True)
    top = top[:max(5, min(8, len(top) // 4))]
    if len(top) < 5:
        return LOOK, f"{where}: no fps could be read"
    mid, even = statistics.median(f for f, _ in top), statistics.median(f * ms / 1000 for f, ms in top)
    near = next((c for c in (30, 40, 50, 60, 120) if abs(mid - c) <= c * .03), None)
    held = near if even <= 1.12 else None
    if asked is None:
        if held:
            return BROKEN, f"{where}: held at {held} fps although the cap is Off"
        around = [sum(a <= x < a + 1 for x in ms) for a in (15.2, 16.2, 17.2)]
        if ms and sum(x < 15 for x in ms) >= .01 * len(ms) and around[1] <= around[0] + around[2]:
            return OK, f"{where}: {mid:.0f} fps with the cap Off, many frames too short for a cap of 60"
        return (OK, f"{where}: {mid:.0f} fps with the cap Off") if mid > 58 and even >= 1.15 or mid > 66 else (LOOK, f"{where}: only {mid:.0f} fps with the cap Off, too slow to see whether 60 holds it")
    if mid > asked * 1.06:
        return BROKEN, f"{where}: {mid:.0f} fps although the cap is {asked}"
    if mid >= asked * .94:
        return OK, f"{where}: held at {asked} fps as chosen"
    return (BROKEN, f"{where}: held at {held} fps although the cap is {asked}") if held else (LOOK, f"{where}: only {mid:.0f} fps, too slow to see whether the cap of {asked} holds")


def shaders(grown_mb, log, where):
    """grown_mb: how much the build's shader folder grew in this start, with the finished ones copied there before it."""
    left = max([int(n) for n in re.findall(r"(\d+) of the engine's pipelines are not finished", log)] or [0])
    if grown_mb > 10 or left > 1000:
        return BROKEN, f"{where}: shaders that were there are made again ({grown_mb:.0f} MB new" + (f", {left} not finished)" if left else ")")
    return (LOOK, f"{where}: {grown_mb:.0f} MB of new shaders") if grown_mb > 3 else (OK, f"{where}: shaders reused")


def applied(check, log, size, where):
    """The Lab's own look at the game's log (settings-check.json), and the picture size, which must stand in the log itself."""
    wrong = [f"{i['name']} (asked {', '.join(map(str, i.get('asked') or []))}, the log says {i.get('log_says')})" for i in check.get("items", []) if i.get("ok") is False]
    if wrong:
        return BROKEN, f"{where}: not applied: {'; '.join(wrong)}"
    if size and size not in "\n".join(l for l in log.splitlines() if not re.search(r"\b[A-Z0-9]+_RESOLUTION\s*=", l)):    # (a line that only repeats what was sent is no proof)
        return LOOK, f"{where}: the log doesn't show the picture size {size}"
    return (OK, f"{where}: settings applied") if any(i.get("ok") for i in check.get("items", [])) else (LOOK, f"{where}: the log shows none of the settings")


def together(parts):
    """The worst answer, and the reasons for it."""
    worst = next((w for w in (BROKEN, LOOK) if any(p[0] == w for p in parts)), OK)
    return worst, "; ".join(p[1] for p in parts if p[0] == worst) if worst != OK else ""


# ---- the PC ----
def inside(p, folder):
    """By the real place: a link or a .. in this check's folder doesn't count as inside."""
    return Path(folder).resolve() in Path(p).resolve().parents


def env():
    return dict(os.environ, TEMP=str(TMP), TMP=str(TMP), PYTHONUTF8="1", LTL_PREVIEW="check")


def ask(tool, **a):
    for p in [a[k] for k in ("folder", "exe") if a.get(k)]:
        if not inside(p, HOME):             # (30 Dec 2026: two builds were started straight from Max's own Lab, which wrote into their env.ini)
            raise Cant(f"{p} is not this check's own copy: nothing is started from there")
    r = subprocess.run([str(EXE), "agent", tool, json.dumps(a)], cwd=LAB, env=env(), capture_output=True, timeout=240, creationflags=HIDE)
    t = r.stdout.decode("utf-8", "replace").strip()
    try:
        return json.loads(t)
    except ValueError:
        return t or r.stderr.decode("utf-8", "replace").strip()


def window(tool, **a):
    """A request the window answers in its own log a moment later: that answer."""
    said = str(ask(tool, **a))
    id_ = re.search(r"asked \((\S+)\)", said)
    if not id_:
        return said
    for _ in range(240):
        line = re.search(rf"(?m)^\S+ {re.escape(id_[1])}\.json: (.*)$", read(IN / "agent-log.txt"))
        if line:
            return line[1].strip()
        time.sleep(.5)
    return "the window has not answered in 2 minutes"


def free_ram():
    """GB of RAM free now."""
    class Status(ctypes.Structure):
        _fields_ = [("length", ctypes.c_uint32), ("load", ctypes.c_uint32)] + [(x, ctypes.c_uint64) for x in ("total", "free", "page", "page_free", "virtual", "virtual_free", "extended")]
    s = Status(length=ctypes.sizeof(Status))
    ctypes.WinDLL("kernel32").GlobalMemoryStatusEx(ctypes.byref(s))
    return round(s.free / 2 ** 30, 1)


def running(under):
    """{id: path} of every program that runs from this folder."""
    k, p = ctypes.WinDLL("kernel32"), ctypes.WinDLL("psapi")
    k.OpenProcess.restype = ctypes.c_void_p
    k.CloseHandle.argtypes = [ctypes.c_void_p]
    k.QueryFullProcessImageNameW.argtypes = [ctypes.c_void_p, ctypes.c_uint32, ctypes.c_wchar_p, ctypes.c_void_p]
    ids, n, out = (ctypes.c_uint32 * 8192)(), ctypes.c_uint32(), {}
    p.EnumProcesses(ids, ctypes.sizeof(ids), ctypes.byref(n))
    for i in ids[:n.value // 4]:
        if h := k.OpenProcess(0x1000, 0, i):
            t, s = ctypes.create_unicode_buffer(1024), ctypes.c_uint32(1024)
            if k.QueryFullProcessImageNameW(h, 0, t, ctypes.byref(s)) and t.value.lower().startswith(str(under).lower() + "\\"):
                out[i] = t.value
            k.CloseHandle(h)
    return out


def close_windows(ids):
    """Asks the windows of these programs to close, as the X does."""
    u = ctypes.WinDLL("user32")

    def one(w, _):
        p = ctypes.c_uint32()
        u.GetWindowThreadProcessId(ctypes.c_void_p(w), ctypes.byref(p))
        if p.value in ids and u.IsWindowVisible(ctypes.c_void_p(w)):
            u.PostMessageW(ctypes.c_void_p(w), 0x10, None, None)
        return 1
    u.EnumWindows(ctypes.WINFUNCTYPE(ctypes.c_int, ctypes.c_void_p, ctypes.c_void_p)(one), None)


def read(p):
    """A file that another program may be writing: asked again for up to 5 s."""
    for _ in range(50):
        try:
            return p.read_text("utf-8", "replace")
        except FileNotFoundError:
            return ""
        except PermissionError:
            time.sleep(.1)
    return ""


def loads(p):
    try:
        return json.loads(read(p) or "{}")
    except ValueError:
        return {}


def link(p):
    return p.is_symlink() or getattr(p.lstat(), "st_file_attributes", 0) & 0x400


def files(root):
    """{path: (size, time)}. Links are not followed: a shader folder holds one to the driver's own."""
    out = {}
    for d, dirs, names in os.walk(root):
        dirs[:] = [x for x in dirs if not link(Path(d) / x)]
        for n in names:
            try:
                s = (Path(d) / n).stat()
                out[os.path.join(d, n)] = (s.st_size, s.st_mtime_ns)
            except OSError:                 # (gone since)
                pass
    return out


def mb(root):
    return sum(s for s, _ in files(root).values()) / 1048576


def copy(old, new):
    """Shaders into this Lab, or a build into this check's folder, without links. The old ones are only read."""
    if shutil.disk_usage(HOME).free / 1e9 < NEED + mb(old) / 953:
        raise Cant(f"too little space on E: for a copy of {old}")
    for f in files(old):
        to = new / os.path.relpath(f, old)
        to.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(f, to)


def own_copy(b):
    """The build is started from a copy of this check's own, unless it lies in the check's folder anyway. The place is the same each time: the driver finds its half of the shaders again."""
    from_ = Path(b.setdefault("from", b["folder"]))
    if inside(from_, HOME):
        return
    to = HOME / "builds" / from_.name
    unlink(to)
    links = [str(Path(d) / x) for d, dirs, _ in os.walk(from_) for x in dirs if link(Path(d) / x)]
    if links:                               # (left out, the build would lack files; followed, the Lab would write into the real ones)
        raise Cant(f"{b['name']} has a link in its folder, so it can't be copied whole: {links[0]}")
    copy(from_, to)
    for k in ("exe", "launcher_settings"):
        if b.get(k) and from_ in Path(b[k]).parents:
            b[k] = str(to / os.path.relpath(b[k], from_))
    b["folder"] = str(to)


def changed(b, before):
    """Files of the build that are not what they were. The Lab's lines are put into env.ini and taken out again: the same bytes with a new time are no change."""
    folder, from_, after = Path(b["folder"]), Path(b.get("from", b["folder"])), files(b["folder"])
    same = lambda f: from_ != folder and (from_ / os.path.relpath(f, folder)).exists() and filecmp.cmp(f, from_ / os.path.relpath(f, folder), shallow=False)
    return [os.path.relpath(f, folder) for f, s in after.items() if before.get(f) != s and Path(f).name != "fake-report.json" and not same(f)] + [os.path.relpath(f, folder) for f in before if f not in after]


def unlink(folder):
    """A folder of this check deleted; a link in it goes itself, never what it points to."""
    if HOME not in folder.parents or not folder.exists():
        return
    for d, dirs, _ in os.walk(folder):
        for x in [x for x in dirs if link(Path(d) / x)]:
            os.rmdir(Path(d) / x)
            dirs.remove(x)
    shutil.rmtree(folder, ignore_errors=True)


def sha(p):
    with open(p, "rb") as f:
        h = hashlib.sha256()
        while part := f.read(1 << 22):
            h.update(part)
    return h.hexdigest()


def take_turn(name):
    """Waits for the PC unless it is ours already. Answers whether the turn is to be given back."""
    first = lambda: (read(TURN).splitlines() or [""])[0].strip()
    if name:
        if name.lower() not in first().lower():
            raise Cant(f"--turn {name}, but line 1 of pc-turn.txt says: {first()}")
        return False
    told = ""
    while not re.match(r"(free|done)\b", first(), re.I) or games():
        if told != first():
            told = first()
            say("waiting for the PC, now:", told or "(nothing)")
        time.sleep(15)
    write_turn("check-builds")
    return True


def write_turn(first=None, second="untimed"):
    """Only the first two lines: below them stand the notes of others."""
    lines = read(TURN).splitlines()
    TURN.write_text("\n".join([first or lines[0], second] + lines[2:]) + "\n", "utf-8")


def games():
    return [p for p in running(GAME).values() if re.search(r"\\(larp|victory|beer|darner|nerr|coroq-engine|vodka-native|enginehook|game_scarlett\w*)\.exe$", p, re.I)]


def keep_logs(lab):
    """What a Lab of this check wrote, before it is deleted: the reason of a fault may only stand there. The newest 6 are kept."""
    from_, logs = lab / "Data" / "Results" / "Internal", HOME / "logs"
    if not from_.exists():
        return
    to = logs / time.strftime(f"%m%d-%H%M%S {lab.name}")
    for f, (size, _) in files(from_).items():
        if f.lower().endswith((".log", ".err", ".txt", ".json", ".csv")) and size < 8 << 20:
            into = to / os.path.relpath(f, from_)
            into.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(f, into)
    for old in sorted((d for d in logs.iterdir() if d.is_dir() and re.match(r"\d{4}-\d{6} Lab", d.name)), key=lambda d: d.stat().st_mtime)[:-6]:
        unlink(old)


def new_lab(zip_):
    """New each time: nothing of an earlier check can help or harm a build."""
    end = time.time() + 90                  # (its helper ends a little after its window)
    while running(LAB) and time.time() < end:
        time.sleep(1)
    if running(LAB):
        raise Cant("a program of this check's own Lab is still open")
    keep_logs(LAB)
    unlink(LAB)
    if LAB.exists():
        raise Cant(f"{LAB} could not be deleted")
    shutil.rmtree(HOME / "unpacked", ignore_errors=True)
    with zipfile.ZipFile(zip_) as z:
        z.extractall(HOME / "unpacked")
    exe = next((HOME / "unpacked").rglob("Leonida Test Lab.exe"), None)
    if not exe:
        raise Cant("no Leonida Test Lab.exe in the zip")
    exe.parent.replace(LAB)
    shutil.rmtree(HOME / "unpacked", ignore_errors=True)
    (LAB / "Settings.txt").write_text("\r\n".join(["# The Lab of the check before a release. Nothing is sent.", f"GameDir={GAME}", "ReportRelay=", "ShareStats=0", "ShareResults=0", "SendBugReports=0", "StatsAsked=1",
        "ReportsAsked=1", "ReportsExplained=1", "FirstRunAsked=1", "BenchmarkExplained=1", "Advanced=1", "UiMode=play", "DefaultRuns=1", "Compile=0", "DoneSound=0", "DoneFlash=0", "KeepDownloads=0", ""]), "utf-8")
    shutil.copytree(LAB / "Data" / "Benchmark save", LAB / "Data" / "My save", dirs_exist_ok=True)     # (what Play uses: the zip's test save, never Max's)


def open_lab(aside=False):
    """aside: Windows' folders for programs' files moved too. A stand-in writes there when the Lab names it no folder, and nothing of ours goes on C:. Not for real builds:
    NVIDIA's driver looks for its shaders there."""
    beat, cmd = IN / "window-heartbeat.txt", HOME / "start-lab.cmd"
    beat.unlink(missing_ok=True)
    TMP.mkdir(parents=True, exist_ok=True)
    more = "".join(f'set "{v}={TMP / v}"\r\n' for v in ("APPDATA", "LOCALAPPDATA")) if aside else ""
    for v in ("APPDATA", "LOCALAPPDATA"):
        (TMP / v).mkdir(exist_ok=True)
    (TMP / "APPDATA" / "Coroq").mkdir(exist_ok=True)     # (a player's own file with a cap: without one a cap the Lab fails to lift can't show)
    (TMP / "APPDATA" / "Coroq" / "graphics.json").write_text('{"format": "coroq-graphics", "frame_rate_cap": 60, "frame_rate_vrr": false}', "utf-8")
    # (through Explorer, never from this program: else NVIDIA's driver keeps its shaders on C:)
    cmd.write_text(f'@echo off\r\nset LTL_PREVIEW=check\r\nset "TEMP={TMP}"\r\nset "TMP={TMP}"\r\n{more}start "" /D "{LAB}" "{EXE}"\r\n')
    subprocess.run(["explorer.exe", str(cmd)], creationflags=HIDE)
    for _ in range(120):
        if beat.exists():
            return
        time.sleep(1)
    raise Cant("the Lab's window did not come in 2 minutes")


def close_ours(build=None):
    """The game this check started; with no build, its Lab too. Only programs from the Lab's folder or the build's: nobody else's."""
    ours = lambda: {i: p for i, p in ({**running(LAB), **(running(build) if build else {})}).items() if not build or Path(p).name.lower() not in (EXE.name.lower(), "presentmon.exe")}
    end = time.time() + 30
    while ours() and time.time() < end:
        close_windows(set(ours()))
        time.sleep(1)
    left = ours()
    for i in left:
        subprocess.run(["taskkill", "/F", "/PID", str(i)], capture_output=True, creationflags=HIDE)
    return not left


def agrees(answer, asked, path, where):
    """The Lab's own look at the same recording (fps_limit, from 4.1 on; an older Lab doesn't know it). Where the two differ, a person looks."""
    lab = ask("fps_limit", path=str(path), seconds=8)
    held = lab.get("held_at") if isinstance(lab, dict) else None
    if answer[0] == OK and held and (asked is None or abs(held - asked) > asked * .06):
        return LOOK, f"{where}: this check saw nothing, but the Lab's own says held at {held} fps"
    return answer


def press_cap(words):
    """The real button on the Play page, so that the value is the Lab's own. The row reads 30, 40, 60, 120, Off."""
    for _ in range(15):
        listed = ask("lab_window", action="list")
        things = listed.get("things") or [] if isinstance(listed, dict) else []
        said = [t["words"].strip() if t["kind"] == "RadioButton" else "" for t in things]
        at = next((i for i in range(len(said) - 4) if said[i:i + 5] == ["30", "40", "60", "120", "Off"]), None)
        if at is not None:
            n = at + ["30", "40", "60", "120", "Off"].index(words)
            if things[n].get("on"):
                return True
            ask("lab_window", action="press", n=things[n]["n"])
        time.sleep(1)
    return False


OVER = re.compile(r"done|fail|stop|skip|crash|not ", re.I)
EARLY = re.compile(r"closed by itself|froze|stuck|stopped after", re.I)


def going(run):
    """Whether the Lab still has this run in hand: in line, set aside, or flying. A game that closed early is put in line once more under the same name."""
    for f in [*(IN / "queue").glob("*.txt"), *(IN / "queue-paused").glob("*.txt"), IN / "current-run.txt"]:
        if (read(f).lstrip("\ufeff").splitlines() or [""])[0].strip() == run:
            return True
    return False


def wait_over(run, minutes, size=lambda: None, clock=time.time, sleep=time.sleep):
    """Until the Lab is through with the run, its second start included. Answers (its last status, None or why it was given up, how its first start ended)."""
    patience, first, free = Patience(minutes, clock()), "", 0
    while True:
        status = read(IN / f"{run}-status.txt").strip()
        still = going(run)
        if still and EARLY.search(status) and OVER.match(status):
            first = status
        # (twice in a row: between two looks the run can be on its way from one place to the next)
        free = free + 1 if OVER.match(status) and not still else 0
        if free >= 2:
            return status, None, first
        if not patience.more(clock(), status, size()):
            return status, patience.why(clock(), status), first
        sleep(2)


def drop(run, b):
    """Ends a run for good, also the second start the Lab would give it: nothing of a build may be left when the next one comes."""
    ask("cancel_queued", label=run)
    ask("skip_run")
    close_ours(root(b))
    end = time.time() + 90
    while time.time() < end and going(run):
        ask("cancel_queued", label=run)
        time.sleep(1)
    if going(run):
        raise Cant(f"the Lab does not let go of {run}")


def play(b, shown, asked, where):
    """One start with Play, until its cap is seen or 100 s are over. asked: "launcher" takes the cap from the launcher's file."""
    logs = lambda: {f for f in (IN / "play").glob("*.log") if not f.name.endswith("-timer.log")}
    out, before, cache = [], logs(), LAB / "Data" / "Cache" / b["shaders_to"]
    size, began = mb(cache), time.time()
    said = window("play", build=shown)
    wait_until = time.time() + 20
    log = None
    while not log and time.time() < wait_until:
        log = next(iter(logs() - before), None)
        time.sleep(.5)
    text = lambda: re.sub(r"\x1b\[[0-9;]*m", "", read(log)) if log else ""
    last = lambda: " / ".join([l.strip() for l in text().splitlines() if l.strip()][-3:])[-300:]
    if not said.startswith("playing") or not log:
        return [(BROKEN, f"{where}: did not open: {said}" + (f". Its log ends: {last()}" if log else ""))], text()
    record, fps, answer = log.with_suffix(""), [], (LOOK, f"{where}: no fps could be read")
    stopped = False
    want = asked or b.get("ceiling")        # (a limit in the build itself that no setting lifts, as Visix's 60: expected, not the Lab's fault)
    if asked == "launcher":
        want = int(re.findall(r"(?m)^\s*frame_rate\s*=\s*(\d+)", read(Path(b["launcher_settings"])))[-1])
    ended = lambda: (record / "session.json").exists()
    patience, looked = Patience(100 / 60, began), 0
    counted_at = goes_on = began            # (when the Lab's frame count, and its record, last went on)
    lines, events = 0, len(read(IN / "runner-events.txt"))
    while not ended():
        if len(fps) < 20 and time.time() - looked > 5:      # (a build that makes shaders first shows no picture yet)
            looked = time.time()
            if not patience.more(looked, text()[-20000:], mb(cache)):
                break
        elif time.time() - max(patience.moved, began) > 100:
            break
        time.sleep(1)
        rows = list(csv.DictReader(read(record / "timeline.csv").splitlines()))
        seconds = len(fps)
        fps = [(float(r["fps"]), float(r["slowest_ms"])) for r in rows if all(re.fullmatch(r"[\d.]+", r.get(k) or "") for k in ("fps", "slowest_ms"))]
        if len(fps) != seconds:
            counted_at = time.time()
        if len(rows) != lines:
            goes_on, lines = time.time(), len(rows)
        if fps and time.time() - max(counted_at, patience.moved) > 40:
            stopped = True
            break
        if len(fps) >= 20:                  # (the first ones are its start screens)
            answer = cap(fps[-15:], want, where)
            if answer[0] == OK:
                break
    if ended():
        out.append(ended_so(where, time.time() - began, loads(record / "session.json"), last()))
    elif stopped:                           # (Suspect 3.0.0 started itself anew after 27 s, and the Lab counted no more)
        out.append(uncounted(where, len(fps), "started itself anew" in read(IN / "runner-events.txt")[events:], time.time() - goes_on < 15))
    elif not fps:
        out.append((BROKEN, f"{where}: no picture: {patience.why(time.time(), last())}"))
    else:
        out.append(answer)
    if not close_ours(root(b)):
        out.append((LOOK, f"{where}: did not close when asked"))
    for _ in range(30):
        if ended():
            break
        time.sleep(1)
    if answer in out:
        out[out.index(answer)] = agrees(answer, want, record, where)
    if b.get("shaders") and fps:
        out.append(shaders(mb(cache) - size, text(), where))
    return out, text()


def benchmark(b, label):
    """One deck spin with a small picture, uncapped as every benchmark is."""
    where, cache = "benchmark", LAB / "Data" / "Cache" / b["shaders_to"]
    size, p, before = mb(cache), b["prefix"], reports(b) if b.get("stand_in") else []
    sets = {p + "RESOLUTION": SMALL} | b.get("settings", {})
    r = ask("queue_benchmark", **{b.get("add", "folder"): b.get("exe") if b.get("add") == "exe" else b["folder"]}, name=label, test="deck-spin", warmup=False, runs=1, settings=sets, settings_tools=False, why="Check before a release")
    if not isinstance(r, dict) or "queued" not in r:
        return [(BROKEN, f"{where}: not taken: {r}")]
    run = label + "-r1"
    if b.get("stand_in"):                   # (it can't fly: it only has to be started without refusing)
        end = time.time() + 60 * b.get("minutes", 8)
        while time.time() < end and not news(b, before):
            if OVER.match(read(IN / f"{run}-status.txt").strip()) and not going(run):
                break
            time.sleep(1)
        time.sleep(5)
        drop(run, b)                        # (after that the build's own files are as they were)
        time.sleep(2)
        new = news(b, before)
        return [(BROKEN, f"{where}: refused to start: {n['refused']}") for n in new if n.get("refused")] or [(BROKEN, f"{where}: held at {n['cap']} fps, uncapped was asked") for n in new if n["cap"] < (b.get("ceiling") or 1000)] or [(OK, "") if new else (BROKEN, f"{where}: never started: {read(IN / f'{run}-status.txt').strip()[:200]}")]
    status, given_up, first = wait_over(run, b.get("minutes", 8), lambda: mb(cache))
    if given_up:
        drop(run, b)
        return [(BROKEN, f"{where}: {given_up}")]
    log = re.sub(r"\x1b\[[0-9;]*m", "", "\n".join(read(IN / f"{run}-ztrx.{x}") for x in ("log", "err")))
    if not status.startswith("done"):
        return [(BROKEN, f"{where}: {status[:300]}")]
    rows = csv.DictReader(read(IN / f"{run}-presentmon.csv").splitlines())
    ms = [float(r["MsBetweenPresents"]) for r in rows if re.fullmatch(r"[\d.]+", r.get("MsBetweenPresents") or "")]
    folder = next((f for f in (LAB / "Data" / "Results").glob(f"{label}*/r1")), LAB)
    out = [agrees(cap(seconds_of(ms), b.get("ceiling"), where, ms), b.get("ceiling"), folder, where), applied(loads(folder / "settings-check.json"), log, SMALL, where)]
    if first:
        out.append((LOOK, f"{where}: went well only at the second start, the first one: {first[:200]}"))
    return out + ([shaders(mb(cache) - size, log, where)] if b.get("shaders") else [])


def reports(b):
    """What a stand-in wrote down of its starts so far, beside its program: in its own folder, or in the copy this Lab made of it."""
    out = []
    for f in [*root(b).rglob("fake-report.json"), *(LAB / "Data").rglob("fake-report.json")]:
        got = loads(f)
        out += [json.dumps(x, sort_keys=True) + str(i) + str(f) for i, x in enumerate(got if isinstance(got, list) else [])]
    return [x for x in out if x not in b.get("older", ())]


def news(b, before):
    return [json.JSONDecoder().raw_decode(x)[0] for x in reports(b) if x not in before]


def root(b):
    """Where all of a build lies. A stand-in's launcher has its folder beside it."""
    return Path(b["folder"]).parent if b.get("stand_in") else Path(b["folder"])


def lay_out_stand_ins():
    """Anew from stand-ins.zip beside this file (after a change in tools/fake-builds: make.py OUT --windows, then zip what is in OUT). Their launcher's file gets this PC's paths, and a cap no build has by itself."""
    to, from_ = HOME / "stand-ins", Path(__file__).with_name("stand-ins.zip")
    if not from_.exists():                  # (without them a release would go out with EngineHook never looked at)
        raise Cant(f"{from_} is missing")
    unlink(to)
    with zipfile.ZipFile(from_) as z:
        z.extractall(to)
    now = time.time()
    for f in to.rglob("*"):
        os.utime(f, (now, now))             # (a program older than its library would be made anew)
    for f in to.rglob("launcher-config.json"):
        own = f.parent.parent / "launcher"
        f.write_text(json.dumps(dict(paths=dict(dataDir=(own / "data").as_posix(), cacheDir=(own / "cache").as_posix()))), "utf-8")
        (own / "data" / "7952987A" / "settings.ini").write_text("; LARP_FRAME_RATE wins over it.\nframe_rate = 50\n", "utf-8")


def shaders_under(b, shown):
    """The Lab names a build's shader folder after the build, and may call it something else than its folder (lmb-0.8.1 is LarpMoreBetter-0.8.1): the copy goes where the Lab looks."""
    was, *rest = Path(b["shaders_to"]).parts
    cache = LAB / "Data" / "Cache"
    if was.lower() == shown.lower() or not b.get("shaders"):        # (on Windows the same folder)
        return
    unlink(cache / shown)
    (cache / was).replace(cache / shown)
    b["shaders_to"] = str(Path(shown, *rest))


def one(b, number):
    """All starts of one build."""
    folder, parts, logs = Path(b["folder"]), [], HOME / "logs"
    before = files(folder)
    b["older"] = set(reports(b))            # (what the build before left in this Lab)
    what = {"exe": b["exe"]} if b.get("add") == "exe" else {"folder": b["folder"]}
    added = ask("add_build", **what)
    if not isinstance(added, dict) or "queued" not in added:
        return BROKEN, f"could not be added: {added}"
    done = ask("wait_for_runs", labels=[added["queued"]], timeout_seconds=30)
    if not isinstance(done, dict) or not done.get("all_finished"):
        ask("lab_window", action="close")   # (a question nobody answers here counts as No)
        done = ask("wait_for_runs", labels=[added["queued"]], timeout_seconds=170)
    status = str(done["runs"][0].get("status")) if isinstance(done, dict) and done.get("runs") else str(done)
    name = re.match(r"done \(added (.+), (?:started as |with its own defaults\))", status)
    if not name:
        return BROKEN, f"could not be added: {status[:300]}"
    shown = name[1]
    shaders_under(b, shown)
    for _ in range(20):
        said = window("select_build", build=shown)
        if said == f"picked {shown}":
            break
        time.sleep(1)
    else:
        return BROKEN, f"added, but not in the BUILD menu ({said[:300]})"
    logs.mkdir(exist_ok=True)
    starts = ([("launcher", "Play with the cap of its own launcher")] if b.get("launcher_settings") else []) + [(CAP, f"Play at {CAP}"), (None, "Play with no cap")]
    if b.get("own_cap"):                    # (its cap is only in its own settings file: the Play page has none to pick)
        starts = [(b["own_cap"], f"Play with its own cap of {b['own_cap']}")]
    for asked, where in starts:
        if asked != "launcher" and not b.get("own_cap") and not press_cap("Off" if asked is None else str(asked)):
            parts.append((LOOK, f"{where}: no frame cap to pick on the Play page"))
            continue
        seen = [x for x in reports(b) if not json.JSONDecoder().raw_decode(x)[0].get("refused")] if b.get("stand_in") else []
        got, log = play(b, shown, asked, where)
        if b.get("stand_in") and (seen or b.get("launcher_settings")):      # (the first start may make them, where no launcher did before)
            got += [(BROKEN, f"{where}: {n['shaders_made']} shaders that were there are made again") for n in news(b, seen) if n["shaders_made"]]
        (logs / f"{b['name']}-{asked}.log").write_text(log, "utf-8")
        parts += got
        say(b["name"], *got)
        if any("did not open" in n[1] or "not by this check" in n[1] for n in got):
            break                           # (the next start would say the same)
    got = benchmark(b, f"check-{number}-{int(time.time()) % 1000000}")
    say(b["name"], *got)
    parts += got
    if other := changed(b, before):
        parts.append((LOOK, f"files in the build's own folder changed: {', '.join(other[:5])}"))
    return together(parts)


def same_only(o):
    import same as second
    b = next((b for b in json.loads(o.list.read_text("utf-8"))["builds"] if b["name"] == o.same_only), None)
    if not b or not b.get("shaders") or not all(Path(b[k]).exists() for k in ("folder", "shaders")):
        raise Cant(f"{o.same_only}: not in the list, or it or its shaders are not on this PC")
    b.setdefault("shaders_to", Path(b["shaders"]).name)
    earlier = o.earlier and {w: [tuple(r) for r in o.earlier[w]] for w in ("old", "new")}
    mine = take_turn(o.turn)
    try:
        close_ours()
        own_copy(b)
        got = second.compare(o.old, o.zip, b, earlier)
        (o.out / "same-only.json").write_text(json.dumps(got, indent=1, ensure_ascii=False), "utf-8")
        print(f"{got['answer']:7}{b['name']}: {got['why']}")
        return 0 if got["ok"] else 1
    finally:
        close_ours()
        unlink(HOME / "builds")
        if mine:
            write_turn("done, free")


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument("--zip", type=Path)
    a.add_argument("--out", type=Path)
    a.add_argument("--only", nargs="*")
    a.add_argument("--turn")
    a.add_argument("--old", type=Path)
    a.add_argument("--same-only", metavar="NAME", help="with --old: only the comparison of the two Labs, with this build. Writes same-only.json")
    a.add_argument("--earlier", type=json.loads, help='with --same-only: a first pair flown before, {"old": [[average, slowest]], "new": [[average, slowest]]}; two more follow')
    a.add_argument("--list", type=Path, default=Path(__file__).with_name("builds.json"))
    a.add_argument("--selftest", action="store_true")
    o = a.parse_args()
    if o.selftest:
        return selftest()
    if not o.zip or not o.out:
        a.error("--zip and --out are needed")
    if (o.same_only or o.earlier) and not (o.same_only and o.old):
        a.error("--same-only needs --old, --earlier needs --same-only")
    sum_, note, mine = sha(o.zip), o.out / "builds-checked.json", False
    o.out.mkdir(parents=True, exist_ok=True)
    HOME.mkdir(parents=True, exist_ok=True)
    if o.same_only:
        return same_only(o)
    lay_out_stand_ins()
    all_, not_checked, there = json.loads(o.list.read_text("utf-8")), [], []
    for b in all_["builds"]:
        b.setdefault("shaders_to", Path(b.get("shaders") or b["folder"]).name)
        miss = [p for p in (b["folder"], b.get("shaders"), b.get("launcher_settings")) if p and not Path(p).exists()]
        if o.only and b["name"] not in o.only:
            not_checked.append(f"{b['name']}: left out of this check")
        elif miss:
            not_checked.append(f"{b['name']}: not on this PC ({miss[0]})")
        else:
            there.append(b)
    there.sort(key=lambda b: not b.get("stand_in"))
    not_checked += all_.get("not_checked", [])
    old = loads(note)
    rows = [r for r in old.get("builds", []) if old.get("zip_sha256") == sum_ and r["ok"] and r["name"] in [b["name"] for b in there]]
    todo = [b for b in there if b["name"] not in [r["name"] for r in rows]]
    if not there:
        raise Cant("none of the builds is on this PC")
    version = re.search(r"(\d+\.\d+(?:\.\d+)?)", o.zip.name)

    same = old.get("same") if old.get("zip_sha256") == sum_ and o.old and (old.get("same") or {}).get("old_sha256") == sha(o.old) and old["same"]["ok"] else None

    def write():
        done = len(rows) == len(there) and (same is not None or not o.old)
        new = note.with_suffix(".new")
        new.write_text(json.dumps(dict(version=version and version[1], zip_sha256=sum_, ok=done and all(r["ok"] for r in rows) and (same or {}).get("ok", True), builds=rows, same=same, not_checked=not_checked + ([] if done else ["the check is not over"])), indent=1, ensure_ascii=False), "utf-8")
        new.replace(note)
        say(counted(rows))

    if todo or o.old and not same:
        mine = take_turn(o.turn)
    try:
        if todo:
            new_lab(o.zip)
        ahead, failed = None, []

        def bring(b):
            try:
                own_copy(b)
                if b.get("shaders"):
                    copy(Path(b["shaders"]), LAB / "Data" / "Cache" / b["shaders_to"])
            except Exception as e:
                failed.append((b["name"], e))
        for n, b in enumerate(todo):
            if ahead:
                ahead.join()
            else:
                bring(b)
            if failed:
                raise Cant(f"{failed[0][0]} could not be copied: {failed[0][1]}")
            if n == 0:
                open_lab(b.get("stand_in", False))
            elif todo[n - 1].get("stand_in") and not b.get("stand_in"):
                close_ours()
                open_lab()
            nxt = next(iter(todo[n + 1:]), None)
            ahead = threading.Thread(target=bring, args=(nxt,)) if nxt else None
            if ahead:
                ahead.start()               # (while this one runs: no gap between builds)
            began = time.time()
            try:
                answer, why = one(b, n)
            finally:
                close_ours(root(b))
            rows.append(dict(name=b["name"], ok=answer == OK, answer=answer, why=why, seconds=round(time.time() - began)))
            say(rows[-1]["name"], answer, why)
            write()
            if ahead:
                ahead.join()
            unlink(LAB / "Data" / "Cache" / b["shaders_to"])
            unlink(HOME / "builds" / Path(b["folder"]).name)
        if o.old and not same:
            import same as second
            pick = next((b for b in there if b["name"] == all_["same"]), None)
            if not pick:
                raise Cant(f"{all_['same']} is not on this PC: nothing to compare the two Labs with")
            close_ours()
            own_copy(pick)
            same = second.compare(o.old, o.zip, pick)
        write()
    finally:
        if todo:
            close_ours()
        unlink(HOME / "builds")
        if mine:
            write_turn("done, free")
    for r in rows:
        print(f"{r.get('answer', OK):7}{r['name']}" + (f": {r['why']}" if r["why"] else ""))
    print(counted(rows))
    if same:
        print(f"{same['answer']:7}measures the same as the old Lab: {same['why']}")
    print(*[f"not checked: {x}" for x in not_checked], sep="\n")
    return 0 if all(r["ok"] for r in rows) and (same or {}).get("ok", True) else 1


def counted(rows):
    """"7 OK" must not sound like seven real builds when they were stand-ins."""
    kinds = ("real builds, flown", [r for r in rows if "(stand-in)" not in r["name"]]), ("stand-ins, only started, no game", [r for r in rows if "(stand-in)" in r["name"]])
    return "; ".join(f"{kind}: {sum(r['ok'] for r in of)} of {len(of)} OK" for kind, of in kinds)


def waits_(is_):
    """The Lab as it went on 30 Dec 2026, a look every 2 s: what its folder holds changes with the clock."""
    import tempfile
    global IN
    real = IN
    must = lambda ok, what: ok or sys.exit(f"FAILED: {what}")
    with tempfile.TemporaryDirectory() as t:
        IN = Path(t)
        (IN / "queue").mkdir()
        now, plan = [0], {}

        def put(name, words):
            f = IN / name
            f.unlink(missing_ok=True) if words is None else f.write_text(words, "utf-8")

        def sleep(s):
            now[0] += s
            for at in sorted(a for a in plan if a <= now[0]):
                for name, words in plan.pop(at).items():
                    put(name, words)

        def fly(steps, **more):
            for f in [*IN.glob("*.txt"), *(IN / "queue").glob("*.txt")]:
                f.unlink()
            now[0] = 0
            plan.clear()
            plan.update(steps)
            sleep(0)
            return wait_over("n-r1", 8, clock=lambda: now[0], sleep=sleep, **more), now[0]
        # Nerr 7.3: closed by itself after 37 s, in line again as a-retry-..., started once more
        closed = "not done: the game closed by itself after 37 s; run once more"
        (status, why, first), at = fly({0: {"current-run.txt": "n-r1\nREPO=x", "n-r1-status.txt": "starting"}, 40: {"n-r1-status.txt": closed, "queue/a-retry-n-r1.txt": "n-r1\nRETRY=1", "current-run.txt": None},
            60: {"queue/a-retry-n-r1.txt": None, "current-run.txt": "n-r1\nRETRY=1", "n-r1-status.txt": "starting"}, 200: {"n-r1-status.txt": "done (77 fps)"}, 202: {"current-run.txt": None}})
        must(status == "done (77 fps)" and why is None and first == closed and at >= 202, f"the second start is not waited for: {status}, {why}, {first}, {at}")
        # closed both times
        (status, why, first), at = fly({0: {"current-run.txt": "n-r1", "n-r1-status.txt": closed, "queue/a-retry-n-r1.txt": "n-r1"}, 100: {"queue/a-retry-n-r1.txt": None, "current-run.txt": None, "n-r1-status.txt": "not done: the game closed by itself after 40 s"}})
        must(status.endswith("40 s") and why is None and at >= 100, f"closed twice: {status}, {why}, {at}")
        # Tequila 0.8.1: 15 minutes of shaders, told by their numbers or by their folder alone
        making = {60 * m: {"n-r1-status.txt": f"making pipelines, {m * 6}k of 90k, about {15 - m} min left"} for m in range(15)}
        end = {900: {"n-r1-status.txt": "timing"}, 1000: {"n-r1-status.txt": "done (60 fps)", "current-run.txt": None}}
        making[0]["current-run.txt"] = "n-r1"
        (status, why, _), at = fly(making | end)
        must(status == "done (60 fps)" and why is None, f"given up while it makes shaders: {why} at {at}")
        (status, why, _), at = fly({0: {"current-run.txt": "n-r1", "n-r1-status.txt": "starting"}} | end, size=lambda: min(now[0], 900) * 3)
        must(status == "done (60 fps)" and why is None, f"given up while its shader folder grows: {why} at {at}")
        # hangs: the numbers stand still while the guess of the time left goes on; and one that makes shaders without end
        (_, why, _), at = fly({0: {"current-run.txt": "n-r1"}} | {60 * m: {"n-r1-status.txt": f"making pipelines, 6k of 90k, about {m + 9} min left"} for m in range(1, 60)})
        must(why and why.startswith("hangs") and at < 600, f"a hang is not seen: {why} at {at}")
        (_, why, _), at = fly({0: {"current-run.txt": "n-r1"}} | {60 * m: {"n-r1-status.txt": f"making pipelines, {m} of 90k"} for m in range(1, 60)})
        must(why and why.startswith("still making shaders") and at <= 60 * Patience.MOST + 2, f"no end to it: {why} at {at}")
    IN = real


def copies_():
    """Nothing is ever started from, or written into, a folder that is not the check's own."""
    import tempfile
    global HOME, NEED
    real, must = (HOME, NEED), lambda ok, what: ok or sys.exit(f"FAILED: {what}")
    with tempfile.TemporaryDirectory() as t:
        t = Path(t).resolve()
        HOME, NEED = t / "check-builds", 0
        max_ = t / "Leonida Test Lab" / "Data" / "Builds" / "beer-0.15.6"
        (max_ / "bin").mkdir(parents=True)
        HOME.mkdir()
        (max_ / "env.ini").write_text("A=1\n")
        (max_ / "bin" / "beer.exe").write_text("x")
        was = files(max_)

        def refused(**a):
            try:
                ask("add_build", **a)
            except Cant:
                return True
            except OSError:                 # (there is no Lab here to start)
                return False
        must(refused(folder=str(max_)) and refused(exe=str(max_ / "bin" / "beer.exe")) and refused(folder=str(HOME / ".." / "Leonida Test Lab")), "a build of Max's own Lab is started")
        b = dict(name="Beer", folder=str(max_), exe=str(max_ / "bin" / "beer.exe"))
        for _ in range(2):                  # (again after its copy was deleted: from the real one)
            own_copy(b)
            must(not refused(folder=b["folder"]) and inside(b["exe"], HOME) and files(b["folder"]).keys() == {str(HOME / "builds" / "beer-0.15.6" / x) for x in ("env.ini", os.path.join("bin", "beer.exe"))}, f"no whole copy: {b}")
            before, ini = files(b["folder"]), Path(b["folder"]) / "env.ini"
            os.utime(ini, (1, 1))
            must(changed(b, before) == [], "the same bytes count as changed")
            ini.write_text("A=1\nB=2\n")
            must(changed(b, before) == ["env.ini"], "a changed file is not seen")
            unlink(HOME / "builds")
        must(files(max_) == was, "the real build was touched")
        global LAB
        lab, LAB = LAB, HOME / "Lab"
        (LAB / "Data/Cache/lmb-0.8.1/cache").mkdir(parents=True)
        (LAB / "Data/Cache/LarpMoreBetter-0.8.1").mkdir()
        lmb = dict(shaders="x", shaders_to="lmb-0.8.1")
        shaders_under(lmb, "LarpMoreBetter-0.8.1")
        must((LAB / "Data/Cache" / lmb["shaders_to"] / "cache").exists() and lmb["shaders_to"] == "LarpMoreBetter-0.8.1", "the shader copy is not where the Lab looks")
        (LAB / "Data/Results/Internal/play").mkdir(parents=True)
        (LAB / "Data/Results/Internal/play/tequila.log").write_text("why")
        keep_logs(LAB)
        must(any((HOME / "logs").glob("*/play/tequila.log")), "the logs go with their Lab")
        LAB = lab
        own = dict(name="own", folder=str(HOME / "copies" / "x"))
        own_copy(own)
        must(own["folder"] == str(HOME / "copies" / "x"), "a build in the check's own folder is copied once more")
        (max_ / "to").symlink_to(t)
        try:
            own_copy(b)
            must(False, "a build with a link in it is taken")
        except Cant:
            pass
    HOME, NEED = real


def selftest():
    is_ = lambda got, want: got[0] == want or sys.exit(f"FAILED: {got}, wanted {want}")
    # (fps, and the slowest frame of each second against the average one) Coroq 1.6.1 on Max's PC, 30 Dec 2026: held at 60 though "unlocked", then really uncapped
    s = lambda fps, uneven=1.03: [(f, 1000 / f * uneven) for f in fps]
    slow = s([47, 52, 41, 38] * 10, 1.4)
    is_(cap(s([60.0] * 20) + slow, None, ""), BROKEN)
    is_(cap(s([71.8, 69.6, 69.5, 68.6, 68.5, 67.6, 67.4, 66.6], 1.25) + slow, None, ""), OK)
    # near 60 by themselves: LarpSandwich 0.1.9 and Hustler 6, no cap
    is_(cap(s([60.3, 59.8, 59.6, 59.5, 59.5, 59.4, 59.4, 59.2], 1.22) + slow, None, ""), OK)
    is_(cap(s([58.9, 58.8, 58.4, 58.4, 58.2, 58.1, 57.8, 57.8], 1.19) + slow, None, ""), OK)
    is_(cap(s([55, 54, 53, 52] * 5, 1.25), None, ""), LOOK)
    # Vodka Continued in the Lab: the launcher's 120 not seen (4.0.3), seen (4.0.4), and 60 as picked
    is_(cap(s([59.7, 61.6, 60.5, 59.9, 60.2, 60.0] * 3), 120, ""), BROKEN)
    is_(cap(s([75, 74, 71, 73, 76, 70] * 3, 1.3), 120, ""), LOOK)
    is_(cap(s([59.7, 61.6, 60.5, 59.9, 60.2, 60.0] * 3), 60, ""), OK)
    is_(cap(s([30.0] * 20), 40, ""), BROKEN)
    is_(cap(s([60.0] * 20), 40, ""), BROKEN)
    is_(cap(s([40.1, 39.9] * 10), 40, ""), OK)
    is_(cap([], None, ""), LOOK)
    is_(cap(seconds_of([16.667] * 1200), None, ""), BROKEN)
    # too slow for the seconds to tell, but not for the single frames; held at 60 and falling short of it now and then
    is_(cap(seconds_of([13, 22, 18, 19] * 400), None, "", [13, 22, 18, 19] * 400), OK)
    is_(cap(seconds_of([16.7, 16.7, 16.7, 22] * 400), None, "", [16.7, 16.7, 16.7, 22] * 400), LOOK)
    waits_(is_)
    # a game that writes about pipelines all the time makes nothing new
    p = Patience(100 / 60, 0)
    end = next(t for t in range(0, 9999, 5) if not p.more(t, f"2026-12-30T23:{t // 60 % 60:02}:{t % 60:02}Z INFO gpu::host: {60 + t % 7}.0 fps, views=t248=1/48, {t} of 9999 draws dropped per frame: 0 without a host pipeline ({t % 4} being made); shader heap {t} MB", 50))
    assert end < 200, f"a log line with 'pipeline' counts as making shaders: {end} s"
    assert made("3,436 of 83,489 pipelines ready\nfiles scanned: 120, unique shaders: 900, processed: 7\ntranslated shader 5 / 20\nmaking pipelines, 6.5k of 90k") == {"pipeline": 6500, "processed": 7, "scanned": 120, "shader": 5}
    is_(uncounted("", 27, True, True), LOOK)
    is_(uncounted("", 27, True, False), BROKEN)
    is_(uncounted("", 27, False, True), BROKEN)
    slow = [(45, 30.0)] * 40                # (frames as they were in the two Coroq flights and Vodka 0.9.2's, by the ms)
    frames = lambda *n: [15.5 + i - 5 for i, k in enumerate(n) for _ in range(k)]
    is_(cap(slow, None, "", frames(2, 4, 5, 13, 17, 34, 48, 64, 69, 85, 86, 89, 90, 84)), OK)
    is_(cap(slow, None, "", frames(0, 0, 0, 0, 0, 2, 192, 24, 16, 21, 27, 44, 57, 85)), LOOK)
    is_(cap(slow, None, "", frames(0, 0, 0, 0, 12, 2, 192, 24, 16, 21, 27, 44, 57, 85)), LOOK)     # (a few short ones after late ones don't hide the pile)
    is_(ended_so("", 30, dict(exit_code=1, end="closed from outside, or by an error"), ""), LOOK)
    is_(ended_so("", 30, dict(exit_code=0xC0000005, end="the game crashed"), ""), BROKEN)
    is_(ended_so("", 30, dict(exit_code=0, end="closed normally"), ""), BROKEN)
    if os.name != "nt":                     # (makes a link, which Windows allows only administrators)
        copies_()
    assert counted([dict(name="Coroq 1.6.1 (stand-in)", ok=True), dict(name="Nerr 7.3", ok=False)]) == "real builds, flown: 0 of 1 OK; stand-ins, only started, no game: 1 of 1 OK"
    is_(shaders(37, "", ""), BROKEN)
    is_(shaders(.4, "91822 of the engine's pipelines are not finished", ""), BROKEN)
    is_(shaders(1.3, "12 of the engine's pipelines are not finished", ""), OK)
    good = dict(items=[dict(name="Upscaler", ok=True)])
    is_(applied(good, "applied: output=1280x720", SMALL, ""), OK)
    is_(applied(good, "env COROQ_RESOLUTION=1280x720\napplied: output=2560x1440", SMALL, ""), LOOK)
    is_(applied(dict(items=[dict(name="DLSS", asked=["dlss"], log_says="fsr", ok=False)]), "", None, ""), BROKEN)
    is_(applied({}, "output=1280x720", SMALL, ""), LOOK)
    is_(together([(OK, ""), (LOOK, "a"), (BROKEN, "b")]), BROKEN)
    is_(together([(OK, "")]), OK)
    print("ok")
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception as e:                  # (the check itself, never a verdict on a build)
        if not isinstance(e, Cant):
            traceback.print_exc()
        print("NOT checked:", e)
        sys.exit(2)
