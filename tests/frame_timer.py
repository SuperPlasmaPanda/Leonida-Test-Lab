#!/usr/bin/env python3
"""Checks the Lab's frame timer (timer/linux) with the test program: against the program's own count and against MangoHud.

  tests/frame_timer.py <folder with testgame> [seconds]     (build it first: tests/linux-game/build.sh <folder>)

Runs the program four times: without a timer, with ours asleep, with ours timing the card, and with ours and MangoHud together.
"""
import glob, mmap, os, re, shutil, socket, statistics as st, struct, subprocess, sys, tempfile, time
game = os.path.abspath(sys.argv[1]); secs = float(sys.argv[2]) if len(sys.argv) > 2 else 8
layer = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'app', 'linux')

def tell(what):   # (MangoHud's control socket)
    s = socket.socket(socket.AF_UNIX); s.connect('\0ltl-timer-check'); s.send(what.encode()); time.sleep(.05); s.close()

def run(timer, ask, hud=False):
    box = tempfile.mkdtemp(prefix='frame-timer-'); env = dict(os.environ, TESTGAME_AUTOSTART='1', TESTGAME_COMPILE_S='1', TESTGAME_CACHE_DIR=box, VK_LOADER_DRIVERS_SELECT='nvidia*', SDL_VIDEO_DRIVER='x11')
    if timer: env.update(VK_ADD_LAYER_PATH=os.path.realpath(layer), VK_INSTANCE_LAYERS='VK_LAYER_LTL_timer')
    if hud: env.update(MANGOHUD='1', MANGOHUD_CONFIG=f'no_display,log_interval=0,output_folder={box},control=ltl-timer-check,fps_limit=0')
    out = open(os.path.join(box, 'out'), 'w+'); p = subprocess.Popen([game + '/testgame', 'run', box, '--execute'], env=env, stdout=out, stderr=subprocess.STDOUT)
    try:
        time.sleep(6); hud and tell(':logging=1;'); time.sleep(.3); m = None
        if timer: f = open(f'/dev/shm/LTL-frames-{p.pid}', 'r+b'); m = mmap.mmap(f.fileno(), 0)
        u = lambda at: struct.unpack_from('<Q', m, at)[0]; frames = {}; t0 = time.monotonic_ns(); at = u(16) if m else 0; end = time.time() + secs
        while time.time() < end:
            if m and ask: struct.pack_into('<q', m, 32, time.monotonic_ns())
            time.sleep(.1)
            while m and at < (u(24) if ask else u(16)):
                r = struct.unpack_from('<7qIIiIQQQ', m, 64 + (at % 16384) * 96)
                if r[13] == at + 1: frames[at] = r
                at += 1
        t1 = time.monotonic_ns(); hud and tell(':logging=0;'); time.sleep(1); assert p.poll() is None, 'the program ended by itself'
    finally: p.terminate(); p.wait(10)
    out.seek(0); text = out.read(); own = [int(a) / float(b) for a, b in re.findall(r'frames (\d+) in ([\d.]+) s', text)][-int(secs) + 1:]
    say = [l for l in text.splitlines() if 'ltl-timer' in l]; logs = [open(l).read().splitlines() for l in glob.glob(box + '/*.csv') if 'summary' not in l]; shutil.rmtree(box)
    return dict(own=st.mean(own), frames=[frames[k] for k in sorted(frames)], span=(t0, t1), say=say, hud=logs, left=os.path.exists(f'/dev/shm/LTL-frames-{p.pid}'))

def ms(x): return x / 1e6
base = run(False, False); asleep = run(True, False); timed = run(True, True); both = run(True, True, True)
for n, r in (('no timer', base), ('ours, asleep', asleep), ('ours, timing the card', timed), ('ours and MangoHud', both)): print(f'{n:24}{r["own"]:8.1f} fps by the program itself', *r['say'])
for n, r in (('asleep', asleep), ('timed', timed), ('with MangoHud', both)):
    f = r['frames']; gaps = [ms(b[0] - a[0]) for a, b in zip(f, f[1:])]; card = [x for x in f if x[8] & 1]
    print(f'{n}: {len(f)} frames, {1000 / st.mean(gaps):.1f} fps, median {st.median(gaps):.3f} ms; card times on {len(card)}')
    if card:
        cpu = [ms(b[0] - a[1]) for a, b in zip(f, f[1:])]; print('  ms, medians: CPU busy %.3f (waiting in it %.3f), in present %.3f, card busy %.3f, card begins after last present %.3f' % (st.median(cpu), st.median(ms(x[2]) for x in f), st.median(ms(x[1] - x[0]) for x in f), st.median(ms(x[5]) for x in card), st.median(ms(b[3] - a[1]) for a, b in zip(f, f[1:]) if b[8] & 1)), 'submits', st.median(x[7] for x in card))
        odd = sum(1 for x in card if x[5] > x[4] - x[3] or x[3] < x[0] - 50_000_000 or x[4] > x[1] + 50_000_000); print('  card times that cannot be right:', odd)
if both['hud']:
    l = both['hud'][0]; h = next(i for i, x in enumerate(l) if x.startswith('fps,frametime')); c = l[h].split(','); ft = [float(x.split(',')[c.index('frametime')]) for x in l[h + 1:] if x.count(',') >= len(c) - 1]
    ours = [ms(b[0] - a[0]) for a, b in zip(both['frames'], both['frames'][1:])]; best = (9e9, 0)
    for k in range(0, len(ft) - len(ours) + 1): 
        d = sum(abs(ft[k + i] - ours[i]) for i in range(0, min(len(ours), 400)))
        if d < best[0]: best = (d, k)
    k = best[1]; diff = [abs(ft[k + i] - ours[i]) for i in range(min(len(ours), len(ft) - k))]; pct = lambda v, q: sorted(v)[int(len(v) * q)]
    print(f'against MangoHud, {len(diff)} frames matched one to one: median difference {st.median(diff):.4f} ms, 99% under {pct(diff, .99):.4f} ms; total {sum(ours):.2f} and {sum(ft[k:k + len(ours)]):.2f} ms; 1% low {1000 / pct(ours, .99):.2f} and {1000 / pct(ft[k:k + len(ours)], .99):.2f} fps')
else: print('MangoHud wrote no log: not compared')
print('shared memory left behind:', [n for n, r in (('asleep', asleep), ('timed', timed), ('both', both)) if r['left']] or 'none')
