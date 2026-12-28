#!/usr/bin/env python3
"""After a test run: the fault finder and the full compare over whatever the run left, beside normal play.

  after.py <folder with the run's files> <normal play>-watch.txt
  after.py test

Every <run>-watch.txt there that has no <run>-faults.txt yet gets one, and <run>-differs.txt where <run>-full.bin is there. What is
printed is the summary. With more recordings of normal play (…-watch.txt) beside that one each run also gets <run>-verdict.txt and .json
(verdict.py), and the summary ends with GOOD, BAD or CAN'T SAY; in the environment CURES (more than one: with ; between) and BEFORE, as there. A run that was not watched leaves nothing and says so."""
import gc, glob, os, sys, tempfile

import faults, full, verdict
from kept import kept


def read(path):
    with open(path, encoding="utf-8") as f:
        return faults.read(f)


def after(folder, normal):
    gc.disable()   # (a run is hundreds of thousands of small things that all stay: looking for some to throw away took a third of the time)
    said, places = [], None
    for watch in sorted(glob.glob(os.path.join(glob.escape(folder), "*-watch.txt"))):
        run = watch.removesuffix("watch.txt")
        if os.path.exists(run + "faults.txt") or os.path.realpath(watch) == os.path.realpath(normal):
            continue
        ours = read(watch)
        if places is None:
            places = kept(normal, "places", lambda: [z.name for z in read(normal)])
        theirs = {z.name: kept(normal, z.name, lambda: next((z, *faults.judge(z)) for z in read(normal) if z.name == name)) for z in ours if (name := z.name) in places}
        text = faults.report(ours, theirs)
        whole = normal.removesuffix("watch.txt") + "full.bin"
        if os.path.exists(run + "full.bin") and os.path.exists(whole):
            text_of = full.report(full.things(watch, ours), kept(normal, "full", lambda: full.things(normal), whole))   # (nothing is written until it is done)
            with open(run + "differs.txt", "w", encoding="utf-8") as f:
                f.write(text_of + "\n")
        others = [p for p in sorted(glob.glob(os.path.join(glob.escape(os.path.dirname(os.path.abspath(normal))), "*-watch.txt"))) if not os.path.samefile(p, normal) and not os.path.samefile(p, watch)]
        judged = "" if not others else verdict.say({z.name: z for z in ours}, False, [normal, *others], [c.strip() for c in os.environ.get("CURES", "").split(";") if c.strip()], os.environ.get("BEFORE") or None, run.removesuffix("-"))[0]
        # (last: until it is there the run counts as not looked at)
        with open(run + "faults.txt", "w", encoding="utf-8") as f:
            f.write(text + "\n")
        said.append(os.path.basename(run) + "faults.txt\n" + "\n".join(l for l in text.splitlines() if not l.startswith("  ")) + "".join("\n" + l for l in judged.splitlines() if not l.startswith("ok ")))
    return "\n".join(said) or "no run here that was watched and not looked at yet"


def test():
    with tempfile.TemporaryDirectory() as d:
        text = "zone a {}\ncam 0 0 0 1 0 0 50\ncam 9 0 0 1 0 0 50\nnew 0 0 person 7 0 - 1 0\nat 0 0 0 20 0 0 1 255 0 1 {} 0 0\n"
        for name, whose, stiff in ("run-route-watch.txt", "ours", 1), ("normal-watch.txt", "game", 50):
            with open(os.path.join(d, name), "w") as f:
                f.write(text.format(whose, stiff))
        said = after(d, os.path.join(d, "normal-watch.txt"))
        assert said.startswith("run-route-faults.txt\n") and any(l.split() == ["stiff", "arms", "(A", "pose)", "1", "0"] for l in said.splitlines()), said
        assert after(d, os.path.join(d, "normal-watch.txt")).startswith("no run here")
    print("ok")


if __name__ == "__main__":
    if sys.argv[1:] == ["test"]:
        test()
    elif len(sys.argv) == 3:
        print(after(*sys.argv[1:]))
    else:
        sys.exit(__doc__)
