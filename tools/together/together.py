"""What .github/workflows/together.yml does between its checks. Marks are branches ready/<name>, each at the commit to join; the answer for a
part is a status named "together" on that commit, which ready.py reads.
  join     joins the marked parts with next, pushes the whole to `trial`, names what clashes
  finish   GOOD=true: moves next. Else: halves the parts, or blames the only one
When GitHub starts nothing (the month's money is used up), the same without its machines, in a cloud container with .NET 10, Rust and `gh`:
  here <folder>              joins, runs the Linux job's checks here, packs both downloads into <folder>/<commit>, with what to run on a Windows PC
  last <folder>              the same for a release: also when nothing is marked or nothing changed for Windows, so that there are downloads of
                             exactly the commit that is released (release.py --packed takes them)
  windows <commit> good      the Windows checks passed on a PC with that zip: moves next
  windows <commit> "<what>"  they failed: the parts stay out of next, each is told
"""
import atexit, concurrent.futures, json, os, pathlib, re, shutil, subprocess, sys, tempfile, zipfile


def git(*a, ok=True):
    r = subprocess.run(["git", *a], capture_output=True, text=True)
    if ok and r.returncode: sys.exit(f"git {' '.join(a)}: {r.stderr}")
    return r.stdout.strip() if ok else r.returncode == 0


def api(method, path, **fields):
    r = subprocess.run(["gh", "api", "-X", method, f"repos/{os.environ['GITHUB_REPOSITORY']}/{path}", "--input", "-"], input=json.dumps(fields), capture_output=True, text=True)
    if r.returncode: sys.exit(f"{path}: {r.stderr}")
    return json.loads(r.stdout or "null")


ANSWERS = None   # (the folder of `here`)


def tell(commit, state, words):
    print(f"{commit[:8]} {state}: {words}", flush=True)
    if ANSWERS:   # (the cloud may not write a status: a line in a file every thread can read)
        with open(ANSWERS / "answers.txt", "a") as f: f.write(f"{commit} {state}: {words}\n")
    else: api("POST", f"statuses/{commit}", state=state, context="together", description=words[:140], target_url=os.environ["RUN"])


def again(most=99): api("POST", "actions/workflows/together.yml/dispatches", ref=os.environ["GITHUB_REF_NAME"], inputs={"most": str(most)})


def marks():
    """[(name, commit)], the one marked longest ago first (by its commit's date)."""
    all_ = [tuple(l.split()) for l in git("for-each-ref", "--sort=committerdate", "--format=%(refname:lstrip=4) %(objectname)", "refs/remotes/origin/ready/").splitlines()]
    # (the cloud can't delete a mark on GitHub: one that has its last answer is over, until its branch has a newer commit)
    last = {l.split(" ", 1)[0]: l.split(" ", 2)[1] for l in (ANSWERS / "answers.txt").read_text().splitlines() if l.count(" ") > 1} if ANSWERS and (ANSWERS / "answers.txt").exists() else {}
    all_ = [m for m in all_ if last.get(m[1]) not in ("success:", "failure:")]
    # (a part that holds others goes before them: its thread has solved their clashes in it already)
    return sorted(all_, key=lambda m: -sum(git("merge-base", "--is-ancestor", c, m[1], ok=False) for _, c in all_))


def unmark(name, commit):
    # (only while it still stands where it was looked at: marked again meanwhile, it stays)
    git("push", "-q", f"--force-with-lease=refs/heads/ready/{name}:{commit}", "origin", f":refs/heads/ready/{name}", ok=False)


def join(most):
    """(the joined commit, the parts in it). A clash with next itself goes back to its thread; one with another part waits until that is in next."""
    git("config", "user.name", "Claude"); git("config", "user.email", "noreply@anthropic.com"); git("checkout", "-q", "--detach", "origin/next"); parts, waits = [], []
    for name, commit in marks():
        if git("merge-base", "--is-ancestor", commit, "HEAD", ok=False):
            if git("merge-base", "--is-ancestor", commit, "origin/next", ok=False): tell(commit, "success", "is in next"); unmark(name, commit)
            else: parts.append((name, commit))   # (it came with another part)
            continue
        if len(parts) >= most: waits.append(name); continue
        if git("merge", "-q", "--no-ff", "-m", f"Join {name} [skip ci]", commit, ok=False): parts.append((name, commit)); tell(commit, "pending", "joined, being checked"); continue
        files = git("diff", "--name-only", "--diff-filter=U").splitlines(); git("merge", "--abort", ok=False); git("reset", "-q", "--hard")
        if parts and git("merge-tree", "--write-tree", "origin/next", commit, ok=False): waits.append(name); tell(commit, "pending", f"waits: clashes with another ready part in {', '.join(files)}"); continue
        tell(commit, "failure", "clashes with next in " + ", ".join(files)); unmark(name, commit)
    if waits: print("later:", ", ".join(waits))
    return git("rev-parse", "HEAD"), parts


def finish(good, commit, parts, failed=""):
    if good:
        # (a plain push: refused if next moved in the meantime by another hand. Then everything is joined and checked again)
        if not git("push", "-q", "origin", f"{commit}:refs/heads/next", ok=False): print("next has moved"); again(); return
        for name, c in parts: tell(c, "success", f"is in next {commit[:8]}"); unmark(name, c)
        git("fetch", "-q", "--prune", "origin")
        if marks(): again()
    elif len(parts) > 1:
        for name, c in parts: tell(c, "pending", f"{len(parts)} parts together failed ({failed}): looking for which")
        again((len(parts) + 1) // 2)
    else:
        name, c = parts[0]; tell(c, "failure", "with next it fails: " + failed); unmark(name, c); git("fetch", "-q", "--prune", "origin")
        if marks(): again()


# What build.yml's Linux job runs besides tests/reported-bugs.py, which goes alone: its checks measure times.
CHECKS = {
    "parts of app/linux": "sh timer/linux/parts.sh check && . timer/linux/parts.sh && for f in $parts ffmpeg ffprobe; do fits_older_systems app/linux/$f || exit 1; done",
    "Windows frame timer": "git hash-object timer/cardtimer.cpp timer/crumbs.h timer/hook.h timer/picture.h timer/vtable.h timer/details.rc app/ltl-cardtimer.dll | diff --strip-trailing-cr timer/built-from.txt -",
    "parity": "python3 tests/parity.py",
    "list of reported bugs": "python3 tests/reported-bugs.py test && python3 tests/reported-bugs.py list",
    "release, watch, joining": "python3 tests/release.py && python3 tests/together.py && python3 tests/release-watch.py",
    "check of every build": "python3 tools/check-builds/check.py --selftest",
    "PengVIn's start script": "python3 tests/pengvin-run.py",
    "relay and results board": "node tools/report-relay/test.mjs",
    "website": "NODE_PATH=${NODE_PATH:-$(npm root -g)} node tests/website.mjs",
    "flight's Rust code": "cargo test --release --locked --manifest-path tools/ltl-route-bench/Cargo.toml",
    "routes' tools": "python3 tools/ltl-route-bench/places/$([ -f tools/ltl-route-bench/places/remake.py ] && echo remake || echo make).py test",
    "Windows program compiles": "dotnet publish src/Ltl.App.Wpf -c Release -p:EnableWindowsTargeting=true -p:TreatWarningsAsErrors=true",
}
# (these are tried twice before a part is blamed; the first failure stays in the output. The frame timer's: about 1 in 4000 times the software card
# never delivers a stamp, and its frame and all later ones stay without card times. Measured 30 Dec 2026, not seen on a real card)
AFTER = {"locked benchmark without the game": "python3 tests/flight-linux.py tools/ltl-route-bench/routes/benchmark-locked.txt", "Linux frame timer": "python3 tests/frame_timer_soft.py"}
PUBLIC = "https://github.com/SuperPlasmaPanda/Leonida-Test-Lab/releases"


def run(name, line, logs):
    """None, or what failed."""
    log = logs / (re.sub(r"\W+", "-", name) + ".txt")
    with open(log, "w") as f: code = subprocess.run(["bash", "-c", line], stdout=f, stderr=subprocess.STDOUT, env={**os.environ, "LTL_FLIGHT_CHECK": "1", "LTL_FAKE_CHECK": "1"}).returncode
    print(f"{'ok  ' if not code else 'FAIL'} {name}", flush=True)
    if code: print("\n".join("     " + l for l in log.read_text(errors="replace").splitlines()[-15:]), flush=True)
    return name if code else None


def here(into, last=False):
    global ANSWERS; ANSWERS = into
    git("fetch", "-q", "--prune", "origin"); work = tempfile.mkdtemp(prefix="together-") + "/lab"; git("worktree", "add", "-q", "--detach", work, "origin/next"); atexit.register(subprocess.run, ["git", "-C", os.getcwd(), "worktree", "remove", "--force", work]); os.chdir(work);   # (2 GB each: they filled the disk, and then checks fail. The logs beside it stay)
    most, seen = 99, []
    while True:
        commit, parts = join(most)
        if not parts and not last: print("nothing is marked as ready"); return 0
        print(f"{commit}: " + ", ".join(n for n, _ in parts), flush=True); logs = pathlib.Path(work).parent / commit[:8]; logs.mkdir(exist_ok=True)
        with concurrent.futures.ThreadPoolExecutor(4) as pool: bad = [b for b in pool.map(lambda c: run(*c, logs), CHECKS.items()) if b]
        bad = bad or [b for b in [run("every check, and each reported bug's", "python3 tests/reported-bugs.py", logs)] if b] or [b for b in (run(*c, logs) and run(*c, logs) for c in AFTER.items()) if b]
        if not bad: break
        if not parts: print(f"next itself fails, logs: {logs}"); return 1
        # (halved until the one that fails is alone. It is told, and the others go on without it)
        for name, c in parts: tell(c, *(("failure", "with next it fails: " + "; ".join(bad)) if len(parts) == 1 else ("pending", f"{len(parts)} parts together failed ({'; '.join(bad)}): looking for which")))
        # (the same files as before, because one part holds the others: halving finds nothing. A second time is for a check that fails only now and then)
        tree = git("rev-parse", commit + "^{tree}"); seen.append(tree)
        if len(parts) > 1 and seen.count(tree) == 2:
            for name, c in parts: tell(c, "failure", "fails twice, and one part holds the others: " + "; ".join(bad))
            print(f"logs: {logs}"); return 1
        if len(parts) == 1: unmark(*parts[0]); git("fetch", "-q", "--prune", "origin"); most = 99
        else: most = (len(parts) + 1) // 2
    # (nothing the Windows program is made from has changed, by build.yml's own list: no PC is needed)
    calm = re.search(r"grep -qvE '([^']+)'", pathlib.Path(".github/workflows/build.yml").read_text())[1]
    if not last and all(re.search(calm + r"|^\.github/", f) for f in git("diff", "--name-only", "origin/next", commit).splitlines()):
        git("push", "-q", "origin", f"{commit}:refs/heads/next")
        for name, c in parts: tell(c, "success", f"is in next {commit[:8]} (nothing for Windows in it)")
        return 0
    out = into / commit[:8]; out.mkdir(parents=True, exist_ok=True); before = subprocess.run(["curl", "-fsSLI", "-o", "/dev/null", "-w", "%{url_effective}", PUBLIC + "/latest"], capture_output=True, text=True, check=True).stdout.split("/v")[-1]
    # (the Windows parts of this very source: tools/pack-windows refuses any other)
    want = [f"{d} " + git("rev-parse", f"{commit}:{d}") for d in ("tools/ltl-route-bench", "tools/ltl-capture")]
    parts_of = next((n.parent for n in into.glob("parts-*/built-from.txt") if set(want) <= set(n.read_text().splitlines())), None)
    if not parts_of:
        for name, c in parts: tell(c, "pending", "good on Linux, not packed: it needs the two Windows parts built from " + " and ".join(want))
        print(f"no folder {into}/parts-... was built from " + " and ".join(want) + ". On Windows: both stage.ps1 with -Into that folder, and these two lines in its built-from.txt"); return 1
    # (the program in the zip has no self-checks: the one with them goes along, and only the parts GitHub's Windows job has beside it)
    with zipfile.ZipFile(out / "with-checks.zip", "w", zipfile.ZIP_DEFLATED) as z: z.write("src/bin/Lab/Leonida Test Lab.exe", "with-checks.exe")
    for line in ("sh ./build-linux.sh", f"curl -fsSL -o ../before.zip {PUBLIC}/download/v{before}/Leonida-Test-Lab-{before}.zip && dotnet run --project tools/pack-windows -- ../before.zip '{parts_of.resolve()}'"):
        if run("packing", line, logs): return 1
    for f in [*pathlib.Path("src/bin").glob("Leonida-Test-Lab-4*.zip"), *pathlib.Path("src/bin").glob("leonida-test-lab-*-linux-x64.tar.gz"), pathlib.Path("tests/regression.ps1"), pathlib.Path("tools/together/on-windows.ps1")]: shutil.copyfile(f, out / f.name)
    shutil.copytree(parts_of / "Capture", out / "App/Capture", dirs_exist_ok=True)
    (out / "parts.txt").write_text("".join(f"{n}:{c}\n" for n, c in parts)); (out / "commit.txt").write_text(commit + "\n")
    git("push", "-q", "-f", "origin", f"{commit}:refs/heads/trial")
    for name, c in parts: tell(c, "pending", "good on Linux and packed, waits for the Windows checks on the PC")
    # the PC gets them through a private branch of their own, without any history
    env = {**os.environ, "GIT_INDEX_FILE": str(out.parent / f".index-{commit[:8]}")}
    def plain(*a): return subprocess.run(["git", *a], check=True, capture_output=True, text=True, env=env).stdout.strip()
    plain("--work-tree", str(out), "add", "-f", "-A", "."); c = plain("commit-tree", plain("write-tree"), "-m", f"{commit[:8]} for the PC [skip ci]"); os.remove(env["GIT_INDEX_FILE"])
    git("push", "-q", "-f", "origin", f"{c}:refs/heads/claude/packed-joined")
    print(f"{out}: both downloads, on the private branch claude/packed-joined too. On the PC, untimed: on-windows.ps1. Then here: together.py windows {commit[:8]} good"); return 0


def windows(into, short, said):
    global ANSWERS; ANSWERS = into
    commit = (into / short / "commit.txt").read_text().strip(); parts = [tuple(l.rsplit(":", 1)) for l in (into / short / "parts.txt").read_text().split()]; git("fetch", "-q", "--prune", "origin")
    if said == "good":
        if not git("push", "-q", "origin", f"{commit}:refs/heads/next", ok=False): sys.exit("next has moved in the meantime: `here` again")
        for name, c in parts: tell(c, "success", f"is in next {commit[:8]}"); unmark(name, c)
    else:
        for name, c in parts: tell(c, "failure", "on Windows, with next: " + said); unmark(name, c)
    return 0


def main():
    if sys.argv[1] in ("here", "last", "windows"):
        into = pathlib.Path(sys.argv[2]).resolve() if sys.argv[1] != "windows" else pathlib.Path("/mnt/project-files/pc-tonight/joined/")
        sys.exit(here(into, sys.argv[1] == "last") if sys.argv[1] != "windows" else windows(into, sys.argv[2], sys.argv[3]))
    if sys.argv[1] == "join":
        commit, parts = join(int(os.environ.get("MOST") or 99))
        if parts: git("push", "-q", "-f", "origin", f"{commit}:refs/heads/trial")
        with open(os.environ["GITHUB_OUTPUT"], "a") as f: f.write(f"commit={commit}\nparts={' '.join(n + ':' + c for n, c in parts)}\n")
    else:
        jobs = api("GET", f"actions/runs/{os.environ['RUN_ID']}/jobs?per_page=50")["jobs"] if os.environ["GOOD"] != "true" else []
        failed = "; ".join(f"{re.sub('^checks / ', '', j['name'])}: {s['name']}" for j in jobs for s in j["steps"] if s["conclusion"] in ("failure", "timed_out")) or "no step says why"
        finish(os.environ["GOOD"] == "true", os.environ["COMMIT"], [tuple(p.rsplit(":", 1)) for p in os.environ["PARTS"].split()], failed)


if __name__ == "__main__": main()
