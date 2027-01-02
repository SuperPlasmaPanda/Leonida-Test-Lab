"""tools/together/together.py on made-up repositories: no network. What is joined, what clashes, who is blamed, and when next moves."""
import importlib.util, os, pathlib, subprocess, tempfile

at = pathlib.Path(__file__).resolve().parent.parent / "tools/together/together.py"
spec = importlib.util.spec_from_file_location("together", at); T = importlib.util.module_from_spec(spec); spec.loader.exec_module(T)
os.environ.update(GITHUB_REPOSITORY="a/b", GITHUB_REF_NAME="next", RUN="https://x/actions/runs/1", GIT_CONFIG_GLOBAL=os.devnull)
said, started = {}, []
def api(method, path, **f):
    if path.startswith("statuses/"): said[path[9:]] = (f["state"], f["description"])
    elif path.endswith("/dispatches"): started.append(f["inputs"]["most"])
T.api = api

def git(*a): return subprocess.run(["git", "-c", "user.name=a", "-c", "user.email=a@b", *a], check=True, capture_output=True, text=True).stdout.strip()

with tempfile.TemporaryDirectory() as d:
    git("init", "-q", "--bare", d + "/there"); git("clone", "-q", d + "/there", d + "/make"); git("clone", "-q", d + "/there", d + "/job")
    def part(name, **files):
        os.chdir(d + "/make"); git("fetch", "-q"); git("checkout", "-q", "--detach", "origin/next")
        for f, words in files.items(): pathlib.Path(f).write_text(words)
        git("add", "-A"); git("commit", "-qm", name); git("push", "-q", "-f", "origin", f"HEAD:refs/heads/ready/{name}"); return git("rev-parse", "HEAD")
    def join(most=99): os.chdir(d + "/job"); git("fetch", "-q", "--prune", "origin"); return T.join(most)
    def on(ref): return git("ls-remote", d + "/there", "refs/heads/" + ref).split("\t")[0]
    os.chdir(d + "/make"); pathlib.Path("a").write_text("1\n"); pathlib.Path("b").write_text("1\n"); git("add", "-A"); git("commit", "-qm", "0"); git("push", "-q", "origin", "HEAD:refs/heads/next"); first = git("rev-parse", "HEAD")

    # two parts that fit, and one that clashes with the first of them: it waits
    one, two = part("one", a="one\n"), part("two", b="two\n"); three = part("three", a="three\n")
    commit, parts = join(); names = {n for n, _ in parts}
    assert "two" in names and len(names) == 2 and len({"one", "three"} & names) == 1 and on("next") == first, names
    late = "three" if "one" in names else "one"; assert "waits" in said[{"one": one, "three": three}[late]][1] and on("ready/" + late)
    # both good: next is exactly what was checked, the marks are gone, the late one gets its own round and is told the file
    T.finish(True, commit, parts); assert on("next") == commit and not on("ready/two") and started == ["99"] and said[two][0] == "success"
    commit, parts = join(); assert not parts and said[{"one": one, "three": three}[late]] == ("failure", "clashes with next in a") and not on("ready/" + late)
    # what is in next already is only answered
    os.chdir(d + "/make"); git("push", "-q", "origin", f"{two}:refs/heads/ready/two"); assert not join()[1] and not on("ready/two")

    # a part that clashes with next, and a newer one that holds it with the clash solved: both go in
    old = part("old", h="h\n"); os.chdir(d + "/make"); by = part("by", h="other\n"); os.chdir(d + "/job"); git("fetch", "-q", "--prune", "origin"); git("push", "-q", "origin", f"{by}:refs/heads/next", ":refs/heads/ready/by")
    os.chdir(d + "/make"); git("fetch", "-q"); git("checkout", "-q", "--detach", by); subprocess.run(["git", "-c", "user.name=a", "-c", "user.email=a@b", "merge", "-q", old], capture_output=True); pathlib.Path("h").write_text("both\n"); git("commit", "-qam", "solved"); git("push", "-q", "origin", "HEAD:refs/heads/ready/solver")
    commit, parts = join(); assert {n for n, _ in parts} == {"old", "solver"}, parts; T.finish(True, commit, parts)

    # a failure of two halves them, one alone is blamed, next stays
    was = on("next"); started.clear(); x, y = part("x", c="x\n"), part("y", e="y\n"); commit, parts = join(); assert len(parts) == 2
    T.finish(False, commit, parts, "linux: Run every check"); assert started == ["1"] and on("ready/x") and on("ready/y") and on("next") == was
    commit, parts = join(1); assert len(parts) == 1; T.finish(False, commit, parts, "linux: Run every check"); name, c = parts[0]
    assert said[c] == ("failure", "with next it fails: linux: Run every check") and not on("ready/" + name) and started == ["1", "99"] and on("next") == was

    # next moved by another hand while the checks ran: nothing is lost, it goes again. A part marked anew meanwhile keeps its new mark
    commit, parts = join(); left, c = parts[0]; os.chdir(d + "/make"); git("fetch", "-q"); git("checkout", "-q", "--detach", "origin/next"); git("commit", "-q", "--allow-empty", "-m", "by hand"); git("push", "-q", "origin", "HEAD:refs/heads/next"); hand = git("rev-parse", "HEAD")
    os.chdir(d + "/job"); started.clear(); T.finish(True, commit, parts); assert on("next") == hand and started == ["99"] and on("ready/" + left)
    commit, parts = join(); newer = part(left, g="more\n"); os.chdir(d + "/job"); T.finish(True, commit, parts); assert on("next") == commit and on("ready/" + left) == newer
    # joined in the cloud, a mark can't be deleted: one with its last answer is over, a newer commit under the same name counts again
    T.ANSWERS = pathlib.Path(d); bad = part("bad", k="k\n"); os.chdir(d + "/job"); git("fetch", "-q", "--prune", "origin"); assert ("bad", bad) in T.marks()
    T.tell(bad, "failure", "x"); assert "bad" not in dict(T.marks()); T.tell(bad, "pending", "x"); assert "bad" in dict(T.marks()); T.tell(bad, "failure", "x")
    anew = part("bad", k="better\n"); os.chdir(d + "/job"); git("fetch", "-q", "--prune", "origin"); assert ("bad", anew) in T.marks()
    os.chdir("/")
print("ok")
