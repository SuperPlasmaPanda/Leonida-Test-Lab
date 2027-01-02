#!/usr/bin/env python3
"""Checks the Lab's frame timer for Linux (app/linux/libltl-timer.so) without a graphics card, on Mesa's software Vulkan driver.

  python3 tests/frame_timer_soft.py [folder of another built timer]

Needs gcc, xvfb-run, the headers of Vulkan and xcb (libvulkan-dev, libxcb1-dev; or CPATH) and the driver (mesa-vulkan-drivers). A small game
(tests/frame-timer-soft.c) says of every frame when it was handed over, with how many pieces of work, and between which two moments the card
did them. What the timer wrote has to fit that, frame by frame:
  counted      every frame once and in order; card times only while they are asked for, and then for every frame
  remade       the same while the window changes its size and the game makes its pictures again, 20 times
  two-queues   work of a second engine is counted too, no less than the game's own stamps say, and none is missed
  lost         one stamp never comes: its frame has no card times, all later ones have theirs
  killed       a game ended from outside: it is gone at once, and what was noted until then is whole
It ends with OK, or with what was WRONG. It says nothing about speed, about when a picture was shown, or about the pictures the Lab asks the
timer for; and as the software card does one thing at a time, nothing about two engines at work at the same moment.
"""
import ctypes, glob, json, mmap, os, pathlib, signal, struct, subprocess, sys, tempfile, threading, time

HERE = pathlib.Path(__file__).resolve().parent
HAS_CARD, SAME_CLOCK, FRAMES, SECOND = 1, 2, 16384, 1572976
UNASKED, ALL, SLACK = 40, 240, 1_000_000   # (as in the game. SLACK, ns: the two clocks are lined up to well under a millisecond)


def build(box):
    flags = ["gcc", "-std=gnu11", "-O1", "-Wall", "-Wno-misleading-indentation", str(HERE / "frame-timer-soft.c")]
    subprocess.run([*flags, "-o", box / "game", "-l:libvulkan.so.1", "-lxcb"], check=True)
    subprocess.run([*flags, "-DCARD", "-shared", "-fPIC", "-fvisibility=hidden", "-o", box / "libcard.so"], check=True)
    (box / "card.json").write_text(json.dumps({"file_format_version": "1.2.0", "layer": {
        "name": "VK_LAYER_TEST_card", "type": "GLOBAL", "library_path": "./libcard.so", "api_version": "1.3.0", "implementation_version": "1", "description": "a second queue"}}))


class Game:
    """The game under the timer, and what the timer writes about it."""

    def __init__(self, box, timer, how):
        driver = glob.glob("/usr/share/vulkan/icd.d/lvp_icd*.json")
        if not driver:
            sys.exit("no software Vulkan driver on this PC (mesa-vulkan-drivers)")
        layers = "VK_LAYER_LTL_timer" + (":VK_LAYER_TEST_card" if how in ("two-queues", "lost") else "")   # (the first is next to the game)
        env = dict(os.environ, VK_DRIVER_FILES=driver[0], VK_ICD_FILENAMES=driver[0], VK_ADD_LAYER_PATH=f"{timer}:{box}", VK_INSTANCE_LAYERS=layers)
        if how == "lost":
            env["TEST_LOST"] = "400"
        self.p = subprocess.Popen([box / "game", how], env=env, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        self.at = pathlib.Path(f"/dev/shm/LTL-frames-{self.p.pid}")
        self.frames, self.sizes, self.beside, self.map, self.asking = [], [], 0, None, False
        self.said = []
        threading.Thread(target=lambda: self.said.extend(self.p.stderr), daemon=True).start()
        self.watch = threading.Timer(120, self.p.kill)   # (a timer that hangs the game may not hang this)
        self.watch.daemon = True
        self.watch.start()

    def until(self, word, frames=None):
        """Reads what the game says up to this word (or so many frames)."""
        for line in self.p.stdout:
            w = line.split()
            if w[0] == "f":
                self.frames.append([int(x) for x in w[1:]])
            elif w[0] == "s":
                self.sizes.append((int(w[1]), int(w[2])))
            elif w[0] == "b":
                self.beside = int(w[1])
            if w[0] == word or frames and len(self.frames) >= frames:
                return
        raise RuntimeError(f"the game ended before \"{word}\" (exit code {self.p.wait()}): " + "".join(self.said))

    def go(self):
        self.p.stdin.write("go\n")
        self.p.stdin.flush()

    def ask(self):
        """As the Lab does while a test runs: the time of asking is written again and again."""
        with open(self.at, "r+b") as f:
            self.map = mmap.mmap(f.fileno(), 0)
        self.asking = True
        # (in one piece: struct.pack_into writes zeros first, and a game that looks just then is not asked for that moment)
        asked = ctypes.c_int64.from_buffer(self.map, 32)

        def again():
            while self.asking:
                asked.value = time.monotonic_ns()
                time.sleep(0.1)
        asked.value = time.monotonic_ns()
        self.thread = threading.Thread(target=again, daemon=True)
        self.thread.start()

    def number(self, at):
        return struct.unpack_from("<Q", self.map, at)[0]

    def end(self):
        self.asking = False
        self.watch.cancel()
        if self.p.poll() is None:
            self.p.kill()
        self.p.wait()
        self.at.unlink(missing_ok=True)


def fits(game, last, asked):
    """Every frame the timer wrote, against what the game said of it. asked: whether all from UNASKED on have card times by now."""
    wrong, before = [], 0
    for i, start, end, submits, chain, begun, through in game.frames[:last]:
        f = dict(zip("start end waited first last busy shown submits flags result chain begun input n".split(), struct.unpack_from("<7qIIiI2qQ", game.map, 64 + i % FRAMES * 96)))
        bad = []
        if f["n"] != i + 1:
            bad.append(f"its number is {f['n']}")
        if not (start <= f["start"] <= f["end"] <= end and f["start"] >= before):
            bad.append(f"handed over from {f['start'] - start} to {f['end'] - start} ns, by the game from 0 to {end - start}")
        if f["chain"] != chain or f["result"] < 0:
            bad.append(f"swapchain {f['chain']}, result {f['result']}")
        timed = f["flags"] & HAS_CARD
        if i < UNASKED and timed:
            bad.append("the card was timed though nobody asked")
        if i >= UNASKED and asked and not timed:
            bad.append("no card times")
        if timed:
            if f["submits"] != submits:
                bad.append(f"{f['submits']} pieces of work, not {submits}")
            if not f["flags"] & SAME_CLOCK or not begun - SLACK <= f["first"] < f["last"] <= through + SLACK or not 0 < f["busy"] <= f["last"] - f["first"]:
                bad.append(f"the card worked from {f['first'] - begun} to {f['last'] - begun} ns ({f['busy']} busy), by the game between 0 and {through - begun}")
        before = f["end"]
        if bad:
            wrong.append(f"frame {i}: " + "; ".join(bad))
    return wrong[:5] + ([f"... {len(wrong)} frames in all"] if len(wrong) > 5 else [])


def played(box, timer, how):
    game = Game(box, timer, how)
    try:
        game.until("ask")
        game.ask()
        if game.number(16) != UNASKED:
            return [f"{game.number(16)} frames counted before it was asked, not {UNASKED}"]
        missed = game.number(SECOND + 56)
        game.go()
        if how == "killed":
            while game.number(24) < UNASKED + 60:   # (in the middle of it, with card times of a good part of its frames)
                game.until("", len(game.frames) + 1)
            game.p.send_signal(signal.SIGKILL)
            t = time.monotonic()
            game.p.wait()
            took = time.monotonic() - t
            for line in game.p.stdout:   # (what it still said)
                w = line.split()
                if len(w) == 8 and w[0] == "f" and line.endswith("\n"):
                    game.frames.append([int(x) for x in w[1:]])
            wrong = [] if took < 2 else [f"it went {took:.1f} s after it was killed"]
            if not game.at.exists():
                return ["what was noted went with the game"]
            told, written = len(game.frames), game.number(16)
            if not told <= written <= told + 1:
                wrong.append(f"{written} frames counted, the game handed over {told} or one more")
            resolved = game.number(24)
            if not UNASKED + 60 <= resolved <= written:   # (the newest may have no card times yet)
                wrong.append(f"the card times of {resolved} of {written} frames were told")
            return wrong + fits(game, min(resolved, told), True)
        game.until("done")
        end = time.monotonic() + 20
        while game.number(24) < game.number(16) and time.monotonic() < end:
            time.sleep(0.01)
        wrong = [] if game.number(16) == game.number(24) == len(game.frames) == ALL else [f"{game.number(16)} frames counted, {game.number(24)} with all they get; the game handed over {len(game.frames)}"]
        if how == "lost":
            untimed = [i for i in range(UNASKED, ALL) if not struct.unpack_from("<I", game.map, 64 + i * 96 + 60)[0] & HAS_CARD]
            late = game.number(SECOND + 56) - missed
            return wrong + ([] if len(untimed) == 1 and late == 1 else [f"{len(untimed)} frames without card times ({untimed[:5]}), {late} pieces of work not timed: one of each was lost"])
        wrong += fits(game, ALL, True)
        size = struct.unpack_from("<2I", game.map, 44)
        if size != game.sizes[-1]:
            wrong.append(f"the picture is {size}, not {game.sizes[-1]}")
        if how == "remade" and (len(game.sizes) != 21 or len(set(game.sizes)) < 5):
            wrong.append(f"the pictures were made {len(game.sizes)} times: this checked nothing")
        if game.number(SECOND + 56) != missed:
            wrong.append(f"{game.number(SECOND + 56) - missed} pieces of work were not timed")
        drawing, compute, copying = struct.unpack_from("<3q", game.map, SECOND + 32)
        if drawing <= 0 or compute or (how != "two-queues" and copying):
            wrong.append(f"the engines worked {drawing}, {compute} and {copying} ns")
        # (the timer's stamps stand around the game's own, and how far apart depends on the PC: so never less than the game's. All work goes
        # through one queue here, so what the engines worked is what the frames together had the card busy)
        if how == "two-queues" and copying < game.beside * 0.99:
            wrong.append(f"the second queue worked {copying / 1e6:.1f} ms, {game.beside / 1e6:.1f} by the game's own stamps")
        frames = sum(struct.unpack_from("<q", game.map, 64 + i * 96 + 40)[0] for i in range(ALL))
        if abs(drawing + copying - frames) > frames * 0.01:
            wrong.append(f"the engines worked {(drawing + copying) / 1e6:.1f} ms, the frames {frames / 1e6:.1f}")
        game.go()
        code = game.p.wait(20)
        if code:
            wrong.append(f"it ended with {code}: " + "".join(game.said))
        if game.at.exists():
            wrong.append("its memory was left behind")
        return wrong
    except (RuntimeError, FileNotFoundError, subprocess.TimeoutExpired) as e:
        return [str(e)]
    finally:
        game.end()


def main():
    if not os.environ.get("LTL_XVFB"):   # (a screen of its own, also on a PC that has one)
        return subprocess.run(["xvfb-run", "-a", "-s", "-screen 0 800x600x24", sys.executable, __file__, *sys.argv[1:]], env=dict(os.environ, LTL_XVFB="1")).returncode
    timer = pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else HERE.parent / "app/linux").resolve()
    failed = False
    with tempfile.TemporaryDirectory(prefix="frame-timer-") as box:
        build(pathlib.Path(box))
        for how in ("counted", "remade", "two-queues", "lost", "killed"):
            wrong = played(pathlib.Path(box), timer, how)
            failed |= bool(wrong)
            print(f"{'WRONG' if wrong else 'OK'}: {how}", *wrong, sep="\n    ", flush=True)
    return failed


if __name__ == "__main__":
    sys.exit(main())
