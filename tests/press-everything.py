#!/usr/bin/env python3
"""Presses every button, box, menu entry and card of the Test Lab's window with a real mouse (cards and rows with the right button too), types in every text box, and says what went wrong.

  press-everything.py <lab folder> <pictures folder> [--screen :90] [--minutes 20] [--start bench,play,settings,...] [--known log.txt,...]

Linux only. The Lab runs in a sealed box (bubblewrap): no network, no way to the desktop in use, and a throw-away layer over the lab folder,
so nothing it is made to do lasts or leaves the PC. It needs Xvfb, xdotool and bwrap (XVFB, XDOTOOL, LAB_PROGRAM name other places).
What is wrong: a line in window-errors.txt, the program ending, or a button after which nothing at all changed (told apart: only listed).
--known: logs of earlier rounds; what they pressed is not pressed again, unless it leads to more.
Written: <pictures>/log.txt, one line a press, and a small picture after each."""
import json, os, re, shutil, subprocess, sys, time, pathlib, hashlib

root = pathlib.Path(__file__).resolve().parent.parent
lab, out = (pathlib.Path(p).resolve() for p in sys.argv[1:3])
opt = dict(zip(sys.argv[3::2], sys.argv[4::2])); screen = opt.get("--screen", ":90"); minutes = float(opt.get("--minutes", 20)); starts = opt.get("--start", "").split(",") if opt.get("--start") else "bench play add benchmark settings cleanup share pictures tools events thispc how-benchmark bug-form reports report-example".split()
program = os.environ.get("LAB_PROGRAM", str(root / "src/Ltl.App.Avalonia/bin/Release/net10.0/leonida-test-lab"))
x = dict(os.environ, DISPLAY=screen); internal = lab / "Data/Results/Internal"
box = out / "box"; (box / "work/work").chmod(0o700) if (box / "work/work").exists() else None   # (the kernel leaves it locked)
if out.exists() and any(out.iterdir()) and not (out / "log.txt").exists(): sys.exit(f"{out} holds files that are not an earlier round's: give a folder of its own, it is emptied first")
shutil.rmtree(out, ignore_errors=True)
for d in ("requests/done", "shots", "bin", "home", "run", "kept", "work"): (box / d).mkdir(parents=True)
(box / "errors.txt").touch(); (box / "opened.txt").touch()
(box / "bin/xdg-open").write_text(f'#!/bin/sh\necho "$*" >> {box}/opened.txt\n'); (box / "bin/xdg-open").chmod(0o755)
settings = (lab / "Settings.txt").read_text(errors="replace")
if re.search(r"^(ShareStats|ShareResults|SendBugReports)=1", settings, re.M): sys.exit("this Lab folder shares results: use one that does not")
log = open(out / "log.txt", "w", buffering=1)
def say(s): print(s, flush=True); log.write(s + "\n")
if starts == ["drag"]:   # (a queue to put in another order: its first test runs a program that only waits, so the others stay queued)
    game = box / "kept/Data/Builds/testgame/testgame"; game.parent.mkdir(parents=True); (box / "waits.c").write_text("#include <unistd.h>\n#include <string.h>\nconst char padding[1200000] = \"TESTGAME_GAME_DIR\"; int main(int n, char **a){ for (int i = 1; i < n; i++) if (!strcmp(a[i], \"--execute\")) sleep(600); return padding[n]; }"); subprocess.run(["cc", "-static", "-o", str(game), str(box / "waits.c")], check=True)
    (box / "kept/Data/Results/Internal/queue").mkdir(parents=True)
    (box / "kept/Data/Benchmark save").mkdir(parents=True); (box / "kept/Data/Benchmark save/7952987A/saves/0009000000000001/00000000-0000-0000-0000-00007952987a").mkdir(parents=True)
    for i in range(1, 6): (box / f"kept/Data/Results/Internal/queue/t2026-0{i}.txt").write_text(f"wait{i}-r1\nWHY=test {i}\nREPO={lab}/Data/Builds/testgame\nPREBUILT=1\nEXE={lab}/Data/Builds/testgame/testgame\nARGS=--console series-x\n")
server = subprocess.Popen([os.environ.get("XVFB", "Xvfb"), screen, "-screen", "0", "1920x1200x24", "-nolisten", "tcp"], env=x, stderr=subprocess.DEVNULL); time.sleep(1)
manager = subprocess.Popen([os.environ["WINDOW_MANAGER"], screen], env=x, stderr=subprocess.DEVNULL) if os.environ.get("WINDOW_MANAGER") else None   # (gives the window in front the keys, as a desktop does; needed by compare)

class App:
    def __init__(self): self.n = 0; self.start()
    def start(self):
        here = str(lab); args = ["bwrap", "--ro-bind", "/", "/", "--dev-bind", "/dev", "/dev", "--proc", "/proc", "--unshare-net", "--unshare-pid", "--die-with-parent", "--tmpfs", "/run/user", "--tmpfs", "/tmp", "--ro-bind", "/tmp/.X11-unix", "/tmp/.X11-unix", "--ro-bind", str(pathlib.Path(program).parent), str(pathlib.Path(program).parent), "--bind", str(box), str(box), "--bind", str(out), str(out),
            "--overlay-src", here, *(["--overlay", str(box / "kept"), str(box / "work"), here] if starts in (["kept"], ["drag"]) else ["--tmp-overlay", here]), "--bind", str(box / "requests"), str(internal / "agent-requests"), "--bind", str(box / "shots"), str(internal / "ui-shots"), "--bind", str(box / "errors.txt"), str(internal / "window-errors.txt"),
            "--setenv", "HOME", str(box / "home"), "--setenv", "XDG_RUNTIME_DIR", str(box / "run"), "--setenv", "PATH", f"{box}/bin:/usr/bin:/bin", "--unsetenv", "WAYLAND_DISPLAY", "--unsetenv", "DBUS_SESSION_BUS_ADDRESS",
            "--setenv", "DISPLAY", screen, "--setenv", "LTL_PREVIEW", "press" + screen.strip(":"), "--chdir", here, program, "--lab", here]
        self.p = subprocess.Popen(args, env=x, stdout=open(out / "app.txt", "a"), stderr=subprocess.STDOUT)
        for _ in range(60):
            time.sleep(.5)
            if self.up() and "Leonida Test Lab" in subprocess.run(["xwininfo", "-root", "-tree"], env=x, capture_output=True, text=True).stdout: break
        time.sleep(3)
    def up(self): return self.p.poll() is None
    def settings(self):
        """the Lab's Settings.txt as the program in the box sees it (its layer over the folder cannot be read from outside)"""
        pid = str(self.p.pid)
        for _ in range(3):
            kids = subprocess.run(["pgrep", "-P", pid], capture_output=True, text=True).stdout.split()
            if not kids: break
            pid = kids[-1]
        try: return set(open(f"/proc/{pid}/root{lab}/Settings.txt", errors="replace").read().split("\n"))
        except OSError: return set()
    def ask(self, action, data=None, wait=10):
        self.n += 1; name = f"{int(time.time() * 1000)}{self.n}.json"; tmp = box / "requests" / (name + ".tmp"); tmp.write_text(json.dumps({"action": action, "data": data or {}})); tmp.rename(box / "requests" / name)
        for _ in range(int(wait / .05)):
            if (box / "requests/done" / name).exists(): return True
            if not self.up(): return False
            time.sleep(.05)
        return False
    def things(self):
        f = box / "shots/clickable.json"; f.unlink(missing_ok=True)
        if not self.ask("clickable"): return None
        for _ in range(20):
            try: return json.loads(f.read_text())
            except (OSError, ValueError): time.sleep(.05)
        return None

def mouse(*a): subprocess.run([os.environ.get("XDOTOOL", "xdotool"), *map(str, a)], env=x, stderr=subprocess.DEVNULL)
def look():
    r = subprocess.run(["import", "-window", "root", "-resize", "50%", "jpg:-"], env=x, capture_output=True).stdout if shutil.which("import") else b""
    if not r:
        sys.path.insert(0, str(root / "tests")); from screenpicture import picture; r = picture(screen)
    return r
def ident(t): return (t["window"], t["kind"], t["name"], re.sub(r"\d+", "#", t["words"])[:70], t["tip"][:40])
def family(t): return (t["window"], t["kind"], t["name"], t["tip"][:25], t["width"] // 40, t["height"], t["words"] if t["kind"] == "MenuItem" else "")   # (every item of a menu; of cards and rows of one list: three of them are pressed)
RIGHT = "right button"
def told(key): return "right button on " + told(key[1]) if key[0] == RIGHT else f"[{key[0]}] {key[1]} {key[2]} '{key[3]}' {('tip: ' + key[4]) if not key[3] else ''}"
def way(path): return " > ".join([path[0]] + ["menu of " + (k[1][2] or k[1][3]) if k[0] == RIGHT else k[2] or k[3] for k in path[1:]])
def errors(): return (box / "errors.txt").read_text(errors="replace")

app = App(); seen = {}; fam = {}; todo = [([s], None) for s in starts]; end = time.time() + 60 * minutes; count = wrong = 0; pictures = 0
def button(name=None, words=None):
    t = next((t for t in app.things() or [] if (name and t["name"] == name) or (words and t["words"].endswith(words) and t["kind"] == "Button")), None)
    if t: mouse("mousemove", t["x"], t["y"], "click", 1); time.sleep(.25)
def go(path):
    """back to the plain page (a run's page closed, every window closed), then the presses of the path again"""
    if not app.up(): app.start()
    mouse("key", "Escape"); app.ask("close"); button(words="Back"); start = path[0]
    button("ModePlay" if start == "play" else "ModeBench")
    if start not in ("bench", "play"): app.ask("open", {"what": start}); time.sleep(.6)
    for step in path[1:]:
        if not press(step): return False
    return True
def press(key):
    right = key[0] == RIGHT; key = key[1] if right else key
    t = next((t for t in app.things() or [] if ident(t) == key and t["enabled"]), None)
    if t is None: return False
    app.ask("clickable", {"bring": t["n"]}); time.sleep(.12)
    t = next((t for t in app.things() or [] if ident(t) == key), None)
    if t is None: return False
    mouse("mousemove", t["x"], t["y"]); time.sleep(.05); mouse("click", 3 if right else 1); time.sleep(.45)
    if t["kind"] == "TextBox": mouse("key", "ctrl+a"); mouse("type", "beer"); mouse("key", "Return"); time.sleep(.3)
    return not right or any(t["window"] == "(menu)" for t in app.things() or [])
known, leads = set(), set()   # (what earlier rounds pressed, and which of it opened something)
for f in filter(None, opt.get("--known", "").split(",")):
    for l in open(f, errors="replace"):
        if re.match(r"(ok|same) +\d+\.jpg ", l): parts = l.split(".jpg ", 1)[1].rstrip("\n").split(" > "); known.add(parts[-1].strip()); leads.update(p.strip() for p in parts[1:-1])
def done(k): return told(k).strip() in known and not {way(["", k]).split(" > ", 1)[1].strip()} & leads
def found(path):
    for t in app.things() or []:
        k = ident(t)
        if k in seen or not t["enabled"]: continue
        f = family(t); fam[f] = fam.get(f, 0) + 1
        if fam[f] > 3: continue
        seen[k] = True
        if not done(k): todo.insert(0, (path, k))
        if t["kind"] == "Border" and t["height"] > 30 and fam[f] == 1 and len(path) < 2 and not done((RIGHT, k)): todo.insert(0, (path, (RIGHT, k)))   # (a menu of its own, where it has one)

def kept_test():
    """"kept" as the only start: every choice of the settings window changed, the window's size too, then the program is started
    again: what was changed has to be in Settings.txt, and the window has to show it (closing it writes what it shows)."""
    def values(): return {l.split("=")[0]: l.split("=", 1)[1].strip() for l in app.settings() if "=" in l and not l.startswith("#")}
    def differ(a, b): return {k: (a.get(k), b.get(k)) for k in sorted(set(a) | set(b)) if a.get(k) != b.get(k) and not k.startswith("WarmCmd")}
    def again(): app.p.terminate(); app.p.wait(20); app.start()
    def shut():
        button("DlgClose"); time.sleep(.5)
    bad = 0; ever = set()
    for turn in (0, -1):   # (the first choice of every row, then the last: whichever stood there, one of the two is a change)
        before = values(); app.ask("open", {"what": "settings"}); time.sleep(1); boxes = lines = 0
        # (rows of choices have the same words more than once, "Off Small Detailed": pressed by their place)
        def state(key): return next((t["on"] for t in app.things() or [] if ident(t) == key), None)
        for tab in [t["name"] for t in app.things() or [] if t["window"] == "Settings" and t["name"].startswith("Tab")]:
            button(tab); button("PartsBtn"); rows = {}; keys = []   # (the overlay's parts show after their button)
            for t in app.things() or []:
                if t["window"] != "Settings" or not t["enabled"]: continue
                if t["kind"] == "CheckBox" and t["name"] not in ("StatsBox", "Reports", "Share"): keys.append(ident(t))
            for key in keys:
                was = state(key); press(key)
                if state(key) == was: bad += 1; say(f"WRONG  {told(key)} was pressed and did not change"); (out / f"kept-{turn}-{tab}-{keys.index(key)}.jpg").write_bytes(look())
            for t in app.things() or []:   # (asked again: a ticked box can bring more boxes, and the numbers move)
                if t["window"] == "Settings" and t["kind"] == "RadioButton" and not t["name"].startswith("Tab") and t["name"] not in ("StartSmall", "ShowAll", "AdvMode"): rows.setdefault(t["y"], []).append(t)
            for y in list(rows):
                rows[y].sort(key=lambda t: t["x"])
                t = next((q for q in app.things() or [] if q["n"] == rows[y][turn]["n"]), None)
                if t: app.ask("clickable", {"bring": t["n"]}); time.sleep(.12); t = (app.things() or [])[t["n"]]; mouse("mousemove", t["x"], t["y"], "click", 1); time.sleep(.2)
            box_ = next((t for t in app.things() or [] if t["name"] == "OverlayKeyBox"), None)
            if box_: app.ask("clickable", {"bring": box_["n"]}); time.sleep(.12); box_ = app.things()[box_["n"]]; mouse("mousemove", box_["x"], box_["y"], "click", 1, "key", "ctrl+a"); mouse("type", "F8" if turn == 0 else "F9")
            (out / f"kept-{turn}-{tab}.jpg").write_bytes(look()); boxes += len(keys); lines += len(rows)
        shut(); mid = values(); d = differ(before, mid); ever |= set(d); say(f"turn {turn}: {boxes} boxes, {lines} rows of choices; changed: " + ", ".join(f"{k}: {a} -> {b}" for k, (a, b) in d.items()))
        wid = subprocess.run([os.environ.get("XDOTOOL", "xdotool"), "search", "--name", "^Leonida Test Lab$"], env=x, capture_output=True, text=True).stdout.split()
        if wid: mouse("windowsize", wid[-1], 1500 + 90 * turn, 980 + 40 * turn); time.sleep(.6)
        button("WinClose"); time.sleep(2)
        if app.up(): app.p.terminate()
        app.p.wait(20); app.start(); size = values(); d = differ(mid, size); ever |= set(d); say("  after a restart also: " + ", ".join(f"{k}: {a} -> {b}" for k, (a, b) in d.items()))
        app.ask("open", {"what": "settings"}); time.sleep(1); (out / f"kept-{turn}-shown.jpg").write_bytes(look()); shut(); lost = differ(size, values())
        if lost: bad += 1; say("WRONG  the settings window showed something else than was saved: " + str(lost))
        else: say("ok     the settings window shows every saved choice after a restart")
    want = "DefaultRuns AbRounds TimedSeconds WarmUp BusyCheck Compile StraightIn MinPlay RestorePlay Overlay BenchOverlay OverlayHide OverlayKey DoneFlash DoneSound WindowPlace".split()
    for k in want:
        if k not in ever: bad += 1; say(f"WRONG  {k} was never changed")
    say(f"kept: {len(ever)} settings changed and read back, {bad} wrong"); return bad

DRAGGED = """import sys, gi; gi.require_version('Gtk', '3.0'); from gi.repository import Gtk, Gdk
w = Gtk.Window(title='dragged'); w.set_default_size(160, 80); b = Gtk.EventBox(); b.add(Gtk.Label(label='drag me')); w.add(b); what = sys.argv[1]; link = what.startswith('http')
b.drag_source_set(Gdk.ModifierType.BUTTON1_MASK, [], Gdk.DragAction.COPY); b.drag_source_add_text_targets() if link else b.drag_source_add_uri_targets()
b.connect('drag-data-get', lambda s, c, d, i, n: d.set_text(what, -1) if link else d.set_uris(['file://' + what.replace(' ', '%20')])); w.show_all(); w.move(1500, 60); Gtk.main()"""
def drag(x0, y0, x1, y1):
    mouse("mousemove", x0, y0, "mousedown", 1); time.sleep(.2)
    for i in range(1, 16): mouse("mousemove", int(x0 + (x1 - x0) * i / 15), int(y0 + (y1 - y0) * i / 15)); time.sleep(.05)
    time.sleep(.3); shot = look(); mouse("mouseup", 1); time.sleep(1); return shot
def drag_test():
    """"drag" as the only start: a folder, a packed build, a program and a link dropped on the window from another program (GTK), then a board's row on
    the A of the comparison."""
    bad = 0; box_dir = box / "drop"; (box_dir / "a build").mkdir(parents=True); shutil.copy("/bin/true", box_dir / "a build/victory"); subprocess.run(["tar", "czf", str(box_dir / "game-linux.tar.gz"), "-C", str(box_dir), "a build"]); (box_dir / "notes.txt").write_text("x")
    for name, what, wanted in (("folder", box_dir / "a build", True), ("packed", box_dir / "game-linux.tar.gz", True), ("program", box_dir / "a build/victory", True), ("link", "https://example.com/game-linux.zip", True), ("text file", box_dir / "notes.txt", False)):
        source = subprocess.Popen([sys.executable, "-c", DRAGGED, str(what)], env=dict(x, GDK_BACKEND="x11"), stderr=subprocess.DEVNULL); time.sleep(1.5)
        n = len(errors()); (out / f"drag-{name}-over.jpg").write_bytes(drag(1580, 110, 700, 500)); (out / f"drag-{name}-after.jpg").write_bytes(look()); source.kill()
        opened = any(t["window"] == "Add a build" for t in app.things() or []); ok = opened == wanted and app.up() and len(errors()) == n; bad += not ok; say(f"{'ok   ' if ok else 'WRONG'}  {name} dropped: Add a build {'opened' if opened else 'did not open'} {errors()[n:][:600]}"); app.ask("close"); time.sleep(.4)
    source = subprocess.Popen([sys.executable, "-c", DRAGGED, str(box_dir / "a build")], env=dict(x, GDK_BACKEND="x11"), stderr=subprocess.DEVNULL); time.sleep(1.5); before = look()
    mouse("mousemove", 1580, 110, "mousedown", 1); time.sleep(.2)
    for px in (1500, 1300, 1000, 700, 1000, 1390, 1450, 1500, 1580): mouse("mousemove", px, 300); time.sleep(.12)
    mouse("mousemove", 1580, 110); time.sleep(.2); mouse("mouseup", 1); time.sleep(1); (out / "drag-away.jpg").write_bytes(look()); source.kill()
    def queue(): return [t for t in app.things() or [] if t["tip"].startswith("Take it out of the queue")]
    def names():
        pid = str(app.p.pid)
        for _ in range(3): pid = (subprocess.run(["pgrep", "-P", pid], capture_output=True, text=True).stdout.split() or [pid])[-1]
        d = pathlib.Path(f"/proc/{pid}/root{lab}/Data/Results/Internal/queue"); return [f.read_text().split("\n")[0].strip("\ufeff") for f in sorted(d.glob("*.txt"))]
    q = queue(); was = names(); say(f"queue: {was}, {len(q)} rows shown")
    if len(q) >= 3:
        left = 1140   # (the grip at the row's left end)
        (out / "drag-queue-over.jpg").write_bytes(drag(left, q[-1]["y"], left + 30, q[0]["y"])); time.sleep(1.5); (out / "drag-queue-after.jpg").write_bytes(look()); now = names(); ok = now == was[-1:] + was[:-1] and app.up(); bad += not ok; say(f"{'ok   ' if ok else 'WRONG'}  the last test dragged to the top: {now}")
        gone = q[-1]; mouse("mousemove", gone["x"], gone["y"], "click", 1); time.sleep(1.5); left_over = names(); ok = left_over == now[:-1] and app.up(); bad += not ok; say(f"{'ok   ' if ok else 'WRONG'}  the last test taken out of the queue: {left_over}")
    else: bad += 1; say("WRONG  no queue to drag in")
    return bad

def compare_test():
    """what only the mouse does, on two setups of the deck spin: a row dragged to the comparison, the curves zoomed and moved, the pictures' divider, the picture viewer; then the search and the command box"""
    bad = 0; shown = [look()]; n = 0
    def step(what, changes=True):
        nonlocal bad, n
        n += 1; now = look(); (out / f"compare-{n:02}.jpg").write_bytes(now); err = errors()[start_errors:].strip(); ok = (now != shown[0]) == changes and app.up() and not err; bad += not ok; shown[0] = now
        say(f"{'ok   ' if ok else 'WRONG'}  {n:02} {what}{': ' + err if err else ''}")
    def wheel(x, y, up, times=3): mouse("mousemove", x, y); time.sleep(.1); [mouse("click", 4 if up else 5) for _ in range(times)]; time.sleep(.5)
    def named(name): return next((t for t in app.things() or [] if t["name"] == name), None)
    def press_on(t): mouse("mousemove", t["x"], t["y"], "click", 1); time.sleep(.8)
    def titled(words): return next((t for t in app.things() or [] if words in t["words"]), None)
    def windows(): return subprocess.run(["xwininfo", "-root", "-tree"], env=x, capture_output=True, text=True).stdout.count('": ("')
    start_errors = len(errors()); button("ModeBench"); time.sleep(1); press_on(titled("Separate tests")); time.sleep(3); shown[0] = look()
    def rows(): return [t for t in app.things() or [] if re.match(r"^\d+ ", t["words"]) and t["width"] > 600]
    r = rows(); say(f"rows: {[t['words'][:40] for t in r]}")
    if len(r) < 2: say("WRONG  no two rows to compare"); return 1
    for t in r[:2]: press_on(t); step("clicked " + t["words"][:30])
    toast = next((t for t in app.things() or [] if t["words"].strip().startswith("Continue:")), None)
    if toast: mouse("mousemove", toast["x"] + 158, toast["y"] - 10, "click", 1); time.sleep(.8); shown[0] = look()   # (it lies over the buttons)
    mouse("mousemove", 637, 467); time.sleep(.2); mouse("mousemove", 638, 468); time.sleep(1.2); step("pointed at a stutter: its cause is told")
    wheel(1190, 700, False, 25); step("the comparison's panel scrolled")
    pictures = titled("Pictures")
    if pictures:
        press_on(pictures); step("the pictures side by side opened"); drag(960, 600, 1200, 600); step("the divider dragged"); mouse("key", "Escape"); time.sleep(.6); step("Escape closed it")
    head = named("HeadSearch"); press_on(head); mouse("type", "--delay", 40, "vodka"); time.sleep(.8); step("typed in the search"); found = rows(); ok = found and all("vodka" in t["words"].lower() for t in found); bad += not ok; say(f"{'ok   ' if ok else 'WRONG'}  only VODKA is left: {[t['words'][:30] for t in found]}")
    mouse("key", "ctrl+a"); mouse("key", "BackSpace"); time.sleep(.8); step("search emptied"); ok = len(rows()) == len(r); bad += not ok; say(f"{'ok   ' if ok else 'WRONG'}  every row is back")
    mouse("key", "ctrl+k"); time.sleep(.7); step("Ctrl+K opened the command box"); mouse("type", "--delay", 40, "add a b"); time.sleep(.6); step("typed an action"); mouse("key", "Return"); time.sleep(1.2); step("Enter did it")
    ok = any(t["window"] == "Add a build" for t in app.things() or []); bad += not ok; say(f"{'ok   ' if ok else 'WRONG'}  Add a build opened from the command box")
    mouse("key", "Escape"); time.sleep(.5); press_on(titled("Clear")); time.sleep(.5); test = next((t for t in app.things() or [] if re.match(r"^\d+:\d+ ", t["words"].strip())), None); press_on(test); time.sleep(1); step("a recent test's page opened")
    pictures = [t for t in app.things() or [] if t["tip"].startswith("Open the picture")]; bad += not pictures; say(f"{len(pictures)} pictures on it")
    for t in pictures[:1]:
        press_on(t); step("a build's picture opened"); wheel(960, 600, True); step("zoomed in with the wheel"); drag(960, 600, 700, 450); step("moved by dragging")
        mouse("mousemove", 960, 600, "click", "--repeat", 2, "--delay", 80, 1); time.sleep(.6); step("double click fits it again"); mouse("key", "Escape"); time.sleep(.6); step("Escape closed it")
    return bad

try:
    if starts == ["compare"]: todo = []; wrong = compare_test()
    if starts == ["drag"]: todo = []; wrong = drag_test()
    if starts == ["kept"]: todo = []; wrong = kept_test()
    while todo and time.time() < end:
        path, key = todo.pop(0)
        if key is None: go(path); found(path); continue
        if not go(path): continue
        before = look(); kept = app.settings(); n = len(errors()); o = (box / "opened.txt").read_text(); count += 1
        if not press(key):
            if key[0] != RIGHT: say(f"?     {way(path)} > {told(key)}: not found again")   # (a card without a menu is nothing to tell)
            continue
        time.sleep(.25); after = look(); name = f"{count:04}.jpg"; (out / name).write_bytes(after); new = errors()[n:].strip(); went = (box / "opened.txt").read_text()[len(o):].strip()
        kept2 = app.settings(); changed = [x.strip() for x in sorted(kept2 - kept) if x.strip()] + ["no longer: " + x.split("=")[0] for x in sorted(kept - kept2) if x.split("=")[0] not in {y.split("=")[0] for y in kept2}]
        verdict = "WRONG" if new or not app.up() else "ok" if before != after or went else "same"
        if verdict == "WRONG": wrong += 1
        say(f"{verdict:5} {name} {way(path)} > {told(key)}" + (f"\n        opened outside: {went}" if went else "") + (f"\n        Settings.txt: {', '.join(changed)}" if changed else "") + ("\n        THE PROGRAM ENDED" if not app.up() else "") + ("\n        " + new.replace("\n", "\n        ")[:1500] if new else ""))
        if app.up() and len(path) < 4: found(path + [key])
finally:
    say(f"{count} pressed, {wrong} wrong, {len(todo)} left"); app.p.kill(); manager and manager.kill(); server.kill()
sys.exit(1 if wrong else 0)
