#!/usr/bin/env python3
"""Plays a build from the library with a controller, as a person does: a made-up controller (uinput) moves over the cards and presses A.

  play-with-a-controller.py <lab folder> <pictures folder> <the Lab's program> <screen, :1>

Linux only, and only on a screen of its own: the window has to be in front, and a game really starts there. Checked: the ring moves, the game starts with
the person's own save, the window is minimized and comes back, the session is written down. Needs xdotool (XDOTOOL), a window manager and builds that are tests/linux-game. The Lab folder's Settings.txt is put back."""
import fcntl, glob, json, os, pathlib, re, struct, subprocess, sys, time
lab, out = (pathlib.Path(p).resolve() for p in sys.argv[1:3]); program, screen = sys.argv[3:5]; out.mkdir(parents=True, exist_ok=True)
x = dict(os.environ, DISPLAY=screen, LTL_PREVIEW="controller-test"); x.pop("WAYLAND_DISPLAY", None); tool = os.environ.get("XDOTOOL", "xdotool"); bad = 0
# (NVIDIA's driver cannot draw on a made-up screen: the game draws in software, by Mesa, under the name of the card's driver, the only one the Lab lets it load)
soft = pathlib.Path("/usr/share/vulkan/icd.d/lvp_icd.json")
if soft.exists(): (out / "nvidia_software.json").write_text(soft.read_text()); x["VK_DRIVER_FILES"] = str(out / "nvidia_software.json")
def run(*a): return subprocess.run([str(v) for v in a], env=x, capture_output=True, text=True).stdout.strip()
def check(ok, what):
    global bad; bad += not ok; print("ok   " if ok else "WRONG", what, flush=True)
def until(f, s):
    end = time.time() + s
    while time.time() < end:
        v = f()
        if v: return v
        time.sleep(.2)
    return f()

def picture(name):   # (the window's own picture of itself: the screen may be one that cannot be read)
    d = lab / "Data/Results/Internal/agent-requests"; d.mkdir(exist_ok=True); f = d / f"{int(time.time() * 1000)}.json"; f.write_text(json.dumps({"action": "picture", "data": {"name": name}})); until(lambda: not f.exists(), 8); time.sleep(.5)

class Pad:
    """an Xbox pad as the kernel shows one: buttons, the left stick and the direction pad"""
    def __init__(self):
        self.f = os.open("/dev/uinput", os.O_WRONLY | os.O_NONBLOCK); io = lambda n, v: fcntl.ioctl(self.f, n, v)
        io(0x40045564, 1); io(0x40045564, 3); [io(0x40045565, k) for k in (0x130, 0x131, 0x133, 0x134, 0x13A, 0x13B)]; [io(0x40045567, a) for a in (0, 1, 0x10, 0x11)]
        lows, highs = [0] * 64, [0] * 64
        for a, r in ((0, 32767), (1, 32767), (0x10, 1), (0x11, 1)): lows[a], highs[a] = -r - (r > 1), r
        os.write(self.f, struct.pack("80sHHHHi", b"LTL test controller", 3, 0x045E, 0x0B12, 1, 0) + struct.pack("64i", *highs) + struct.pack("64i", *lows) + bytes(512)); fcntl.ioctl(self.f, 0x5501); time.sleep(1.5)
    def send(self, kind, code, value): os.write(self.f, struct.pack("qqHHi", 0, 0, kind, code, value) + struct.pack("qqHHi", 0, 0, 0, 0, 0))
    def press(self, code, axis=None): self.send(3 if axis else 1, code, axis or 1); time.sleep(.12); self.send(3 if axis else 1, code, 0); time.sleep(.5)

settings = lab / "Settings.txt"; kept = settings.read_bytes(); text = kept.decode(errors="replace")
if re.search(r"^(ShareStats|ShareResults|SendBugReports)=1", text, re.M): sys.exit("this Lab folder shares results: use one that does not")
builds = sorted(p.name for p in (lab / "Data/Builds").iterdir() if p.is_dir()); print("builds:", builds)
def value(k): m = re.findall(rf"^{k}=(.*)$", settings.read_text(errors="replace"), re.M); return m[-1].strip() if m else ""
def window(): return next(iter(run(tool, "search", "--name", "^Leonida Test Lab$").split()), None)
def minimized(): return "Iconic" in run("xprop", "-id", window(), "WM_STATE")
plays = lab / "Data/Results/Internal/play"; pad = Pad(); app = None
try:
    new = {"UiMode": "play", "PlayPick": builds[0], "MinPlay": "1", "RestorePlay": "1", "FirstRunAsked": "1", "ReportsAsked": "1", "StatsAsked": "1"}
    settings.write_text("\n".join([l for l in text.splitlines() if l.split("=")[0] not in new] + [f"{k}={v}" for k, v in new.items()]) + "\n")
    # (openbox goes on naming the last Lab's window as the one in front after it closed, and the new window gets the same number: nothing seems to change)
    run("xprop", "-root", "-remove", "_NET_ACTIVE_WINDOW")
    app = subprocess.Popen([program, "--lab", str(lab)], env=x, cwd=lab, stdout=open(out / "app.txt", "w"), stderr=subprocess.STDOUT)
    until(window, 30); time.sleep(6); run(tool, "windowactivate", window()); run(tool, "windowfocus", window()); time.sleep(1)
    pad.press(0x10, 1); first = value("PlayPick"); picture("pad-1-ring"); pad.press(0x10, 1); second = value("PlayPick"); picture("pad-2-moved")
    check(len(builds) < 2 or first != second, f"the direction pad moves over the cards: {first} -> {second}"); pad.press(0x10, -1); check(value("PlayPick") == first, f"and back: {value('PlayPick')}")
    logs = set(glob.glob(str(plays / "*.log"))); pad.press(0x130)
    log = until(lambda: next(iter(set(glob.glob(str(plays / "*.log"))) - logs - {l for l in glob.glob(str(plays / '*-timer.log'))}), None), 20); check(bool(log), f"A starts the game: {log and os.path.basename(log)}")
    if log:
        time.sleep(6); check(minimized(), "the Lab is minimized while playing"); picture("pad-3-playing")
        said = pathlib.Path(log).read_text(errors="replace"); check("My save" in said, "the person's own save is used"); check("Benchmark save" not in said, "the benchmark's save is not")
        game = next(iter(run(tool, "search", "--onlyvisible", "--name", "^Test game").split()), None); run(tool, "windowactivate", game); time.sleep(.5); run(tool, "key", "alt+F4")   # (as a person closes it)
        ended = until(lambda: re.search(r"^Ended after .*$", pathlib.Path(log).read_text(errors="replace"), re.M), 15); check(bool(ended), "closing its window ends the session: " + (ended[0] if ended else "no"))
        time.sleep(2.5); check(not minimized(), "the Lab comes back"); picture("pad-4-back")
        record = pathlib.Path(log[:-4]); check((record / "session.json").exists(), "the session is written down: " + ", ".join(sorted(p.name for p in record.glob("*"))))
finally:
    if app: app.terminate(); app.wait(15)
    settings.write_bytes(kept); os.close(pad.f)
print(f"{bad} wrong"); sys.exit(1 if bad else 0)
