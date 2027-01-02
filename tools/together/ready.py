#!/usr/bin/env python3
"""Marks a finished part of the next version as ready. GitHub then joins it with everything else that is ready, checks it on Linux and Windows, packs a test
version, and moves `next` only when all of it passed (.github/workflows/together.yml). Nothing is ever changed on the part's own branch.

  python3 tools/together/ready.py <branch>              marks its newest pushed commit and waits for the answer (about 20 minutes, longer with a queue)
  python3 tools/together/ready.py <branch> --no-wait    only marks it
  python3 tools/together/ready.py <branch> --look       the answer for its newest commit now
  python3 tools/together/ready.py <branch> --back       takes the mark away again
  python3 tools/together/ready.py --get <folder>        the newest test version that passed: both downloads

Exit code 0: it is in `next`. 1: it isn't, and the lines above say why. 2: GitHub starts nothing, and the line above says what to do instead. Needs `gh`, or on a PC without it GH_TOKEN."""
import io, json, os, pathlib, re, subprocess, sys, time, urllib.error, urllib.parse, urllib.request, zipfile

REPO = "SuperPlasmaPanda/Leonida-Test-Lab-dev"


def api(method, path, none=(), **fields):
    ask = urllib.request.Request(f"https://api.github.com/repos/{REPO}/{path}", method=method, data=json.dumps(fields).encode() if fields else None,
                                 headers={"Accept": "application/vnd.github+json", "User-Agent": "ready"})
    # (unredirected: the sign-in never goes along to the store the files come from)
    ask.add_unredirected_header("Authorization", "Bearer " + (os.environ.get("GH_TOKEN") or subprocess.run(["gh", "auth", "token"], capture_output=True, text=True, check=True).stdout.strip()))
    try:
        with urllib.request.urlopen(ask, timeout=600) as r: got = r.read()
    except urllib.error.HTTPError as e:
        if e.code in none: return None
        sys.exit(f"GitHub refused ({method} {path}: {e.code}): {e.read()[:300].decode('utf-8', 'replace')}")
    try: return json.loads(got or b"null")
    except ValueError: return got


def git(*a): subprocess.run(["git", *a], check=True)


def start(ref): api("POST", "actions/workflows/together.yml/dispatches", ref=ref, inputs={})


def unstarted():
    """True when GitHub refused to start the last joining: over, and not one step of it ran."""
    time.sleep(10); runs = api("GET", "actions/workflows/together.yml/runs?per_page=1")["workflow_runs"]
    return bool(runs) and runs[0]["conclusion"] == "failure" and not any(j["steps"] for j in api("GET", f"actions/runs/{runs[0]['id']}/jobs")["jobs"])


def answer(commit):
    """(state, words, page) or None."""
    here = pathlib.Path("/mnt/project-files/pc-tonight/joined/answers.txt"); local = [l.split(" ", 2)[1:] for l in here.read_text().splitlines() if l.startswith(commit)] if here.exists() else []
    if local: return local[-1][0].rstrip(":"), local[-1][1], ""   # (from together.py here)
    s = next((s for s in api("GET", f"commits/{commit}/statuses?per_page=100") if s["context"] == "together"), None)
    return s and (s["state"], s["description"], s["target_url"])


def why(page):
    """The lines of the failed steps that say what went wrong."""
    for j in api("GET", f"actions/runs/{page.rsplit('/', 1)[1]}/jobs?per_page=50")["jobs"]:
        if j["conclusion"] != "failure": continue
        log = api("GET", f"actions/jobs/{j['id']}/logs"); text = log.decode("utf-8", "replace") if isinstance(log, bytes) else str(log)
        for l in [l for l in re.sub(r"(?m)^\S+Z ", "", text).splitlines() if re.search(r"FAIL|NOT P|WRONG|BAD |BEHIND|error|panicked|Exception", l) and "##[group]" not in l][:15]: print("   ", l[:300])


def main(words):
    if words[:1] == ["--get"] and len(words) == 2:
        run = next((a for a in api("GET", "actions/artifacts?name=test-version&per_page=10")["artifacts"] if not a["expired"]), None)
        if not run: sys.exit("there is no test version (they are kept for 3 days)")
        into = pathlib.Path(words[1]); into.mkdir(parents=True, exist_ok=True)
        with zipfile.ZipFile(io.BytesIO(api("GET", f"actions/artifacts/{run['id']}/zip"))) as z: z.extractall(into)
        print((into / "commit.txt").read_text().strip(), (into / "SHA256SUMS.txt").read_text(), sep="\n"); return 0
    if not words or words[0].startswith("-") or set(words[1:]) - {"--no-wait", "--look", "--back"}: sys.exit(__doc__)
    branch = words[0].removeprefix("origin/"); name = branch.replace("claude/", "", 1).replace("/", "-"); ref = "next"
    at = api("GET", "git/ref/heads/" + urllib.parse.quote(branch), none=(404,))
    if not at: sys.exit(f"{branch} is not on GitHub: push it first")
    commit = at["object"]["sha"]
    if "--back" in words: git("push", "-q", "origin", f":refs/heads/ready/{name}"); print("not marked any more"); return 0
    if "--look" not in words:
        git("fetch", "-q", "origin", branch); git("push", "-q", "-f", "origin", f"{commit}:refs/heads/ready/{name}"); start(ref); print(f"{branch} {commit[:8]} is marked as ready", flush=True)
    said = None
    while True:
        got = answer(commit)
        if got and got != said: print(time.strftime("%H:%M ") + got[1], got[2] or "", flush=True); said = got
        if not got and "--look" in words: print("no answer yet"); return 1
        if got and got[0] != "pending":
            if got[0] == "failure" and got[2] and "clash" not in got[1]: why(got[2])
            return 0 if got[0] == "success" else 1
        if "--look" not in words and unstarted():
            print("GitHub starts nothing (the month's money is used up). It stays marked. Join it here instead, with everything else that is marked, about 15 minutes:\n  python3 tools/together/together.py here /mnt/project-files/pc-tonight/joined"); return 2
        if "--look" in words or "--no-wait" in words: return 1 if "--look" in words else 0
        time.sleep(30)


if __name__ == "__main__": sys.exit(main(sys.argv[1:]))
