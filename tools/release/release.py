#!/usr/bin/env python3
"""Releases a version of the Test Lab in one go. It runs on the PC that is signed in to GitHub (git) and Cloudflare (wrangler).

  python release.py 4.1.0 --commit <private commit>     packs, checks and tries it. Nothing goes online: it ends with READY and waits for the yes
  python release.py 4.1.0 --yes "<Max's words>" --message <id of that message>     goes on: virus scan, code, release, website, Update button
  python release.py 4.1.0 --dry --commit <commit>       a practice: does and checks all it can, puts nothing online, with or without a yes
  python release.py 4.1.0 status                        what is done, what is left

A step that fails stops what comes after it and says why. Start the same command again: it goes on from there, what is done stays done.
The yes counts for that one version. --without STEP="<Max's words>" leaves a step out of that one version, for a quick fix:
checks, opens, builds, scan or update. Nothing is ever left out by itself.

Everything is kept in <home>/release-<version>/ (a practice: practice-<version>/): state.json (what is done, the way back), both downloads, SHA256SUMS.txt.
<home> is the folder that holds release-tools/, looked for above this script, or --home.
  release-<version>/text.md          the release's text, with ZIPSHA and LINSHA where the sums go. Not there: made from CHANGELOG.md
  release-tools/private-words.txt    words that may never be public, one a line (testers' names, things Max wants unmentioned)
  virustotal-key.txt                 the key of the virus scan. It and GitHub's sign-in are never printed or written down"""
import argparse, concurrent.futures, datetime, hashlib, io, json, os, pathlib, re, shutil, subprocess, sys, tarfile, threading, time
import urllib.error, urllib.parse, urllib.request, uuid, zipfile

PUBLIC, PRIVATE = "SuperPlasmaPanda/Leonida-Test-Lab", "SuperPlasmaPanda/Leonida-Test-Lab-dev"
SITE, PAGES = "https://leonidatestlab.online/", "leonida-test-lab"
RELAY, BASE = "https://ltl-report-relay.leonida-test-lab.workers.dev/", "ltl-results"
NAME = "Leonida Test Lab"
CLAUDE = {f"GIT_{who}_{what}": v for who in ("AUTHOR", "COMMITTER") for what, v in (("NAME", "Claude"), ("EMAIL", "noreply@anthropic.com"))}
HIDE = getattr(subprocess, "CREATE_NO_WINDOW", 0)
HERE = pathlib.Path(__file__).resolve().parent
UUID = r"[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}"


class Stop(Exception):
    """A step can't go on. Its words are for Max: plain, one or two sentences."""


secrets, out_lock = set(), threading.Lock()


def clean(text):
    for s in secrets: text = text.replace(s, "<secret>")
    return re.sub(r"\x1b\[[0-9;]*m", "", text)   # (colours)


def say(text):
    with out_lock: print(time.strftime("%H:%M:%S ") + clean(str(text)), flush=True)


def sha(file):
    with open(file, "rb") as f: return hashlib.file_digest(f, "sha256").hexdigest()


# ---- the world outside: everything the tests replace (tests/release.py) ----

class World:
    def __init__(self, home): self.home, self._token, self._key, self._vt, self._vt_last = home, None, None, threading.Lock(), 0

    def sleep(self, s): time.sleep(s)

    def run(self, *command, cwd=None, env=None, timeout=1800, data=None, ok=True):
        exe = shutil.which(command[0]) or command[0]
        r = subprocess.run([exe, *map(str, command[1:])], cwd=cwd, env={**os.environ, "GIT_TERMINAL_PROMPT": "0", "GCM_INTERACTIVE": "never", **(env or {})},
                           input=data, stdin=None if data is not None else subprocess.DEVNULL, capture_output=True, timeout=timeout, creationflags=HIDE)
        said = r.stdout.decode("utf-8", "replace")
        if ok and r.returncode: raise Stop(f"{command[0]} {command[1]} ended with an error: {clean((said + r.stderr.decode('utf-8', 'replace')).strip()[-600:])}")
        return said if ok else (r.returncode, said + r.stderr.decode("utf-8", "replace"))

    def token(self):
        """GitHub's sign-in, as git has it."""
        if not self._token:
            got = re.search(r"(?m)^password=(.+)$", self.run("git", "credential", "fill", data=b"protocol=https\nhost=github.com\n\n"))
            if not got: raise Stop("this PC is not signed in to GitHub any more (git has no sign-in)")
            self._token = got[1].strip(); secrets.add(self._token)
        return self._token

    def fetch(self, method, url, data=None, headers=(), timeout=900):
        """(status, bytes). A sign-in is never passed on to another address."""
        class Kept(urllib.request.HTTPRedirectHandler):
            def redirect_request(self, req, *a):
                new = super().redirect_request(req, *a)
                if new and urllib.parse.urlsplit(new.full_url).netloc != urllib.parse.urlsplit(req.full_url).netloc:
                    for h in ("Authorization", "X-apikey"): new.headers.pop(h, None); new.unredirected_hdrs.pop(h, None)
                return new
        ask = urllib.request.Request(url, data=data, method=method, headers={"User-Agent": "Leonida-Test-Lab-release", **dict(headers)})
        try:
            with urllib.request.build_opener(Kept).open(ask, timeout=timeout) as r: return r.status, r.read()
        except urllib.error.HTTPError as e: return e.code, e.read()
        except OSError as e: raise Stop(f"{urllib.parse.urlsplit(url).netloc} did not answer: {e}")

    def github(self, method, path, body=None, raw=None, none=()):
        """GitHub's answer as JSON. `none`: the codes that mean "not there" (None)."""
        url = path if path.startswith("https://") else "https://api.github.com/" + path
        data = raw if raw is not None else json.dumps(body).encode() if body is not None else None
        code, got = self.fetch(method, url, data, {"Authorization": "Bearer " + self.token(), "Accept": "application/vnd.github+json",
                                                   "Content-Type": "application/octet-stream" if raw is not None else "application/json"})
        if code in none: return None
        if code >= 300: raise Stop(f"GitHub refused ({method} {urllib.parse.urlsplit(url).path}: {code}): {got[:300].decode('utf-8', 'replace')}")
        if got[:2] == b"PK": return got
        return json.loads(got) if got.strip() else None

    def virustotal(self, method, path, data=None, headers=()):
        if not self._key:
            file = self.home / "virustotal-key.txt"
            if not file.exists(): raise Stop("the file with the VirusTotal key is not there (virustotal-key.txt)")
            self._key = file.read_text(encoding="utf-8-sig").strip(); secrets.add(self._key)
        with self._vt:   # (a free key: 4 questions a minute)
            self.sleep(max(0, 16 - (time.time() - self._vt_last))); self._vt_last = time.time()
        url = path if path.startswith("https://") else "https://www.virustotal.com/api/v3/" + path
        if not urllib.parse.urlsplit(url).netloc.endswith("virustotal.com"): raise Stop("VirusTotal named an address that is not its own")
        code, got = self.fetch(method, url, data, {"x-apikey": self._key, "Accept": "application/json", **dict(headers)})
        if code not in (200, 404): raise Stop(f"VirusTotal refused ({code})")
        return json.loads(got) if code == 200 else None

    def wrangler(self, *words, cwd):
        # (what npx fetches stays in release-tools, not on C:)
        return self.run("npx", "--yes", "wrangler", *words, cwd=cwd, env=self.cloud_env())

    def cloud_env(self): return {"npm_config_cache": str(self.home / "release-tools/npm-cache"), "WRANGLER_LOG_PATH": str(self.home / "release-tools/wrangler-logs"),
                                 "WRANGLER_HIDE_BANNER": "true", "WRANGLER_SEND_METRICS": "false", "CI": "1"}

    def shell(self, script, cwd):
        """A .sh, with the sh that comes with git."""
        sh = shutil.which("sh") or next((str(p) for d in pathlib.Path(shutil.which("git")).parents for p in [d / "bin/sh.exe"] if p.exists()), None)
        if not sh: raise Stop("there is no sh on this PC (it comes with git)")
        return self.run(sh, script, cwd=cwd, env=self.cloud_env())

    def untimed(self):
        """Waits while fps are being measured on this PC: nothing of ours runs beside that."""
        wait = self.home / "repeatable-traffic/timer/wait-untimed.py"
        if wait.exists(): self.run(sys.executable, "-I", wait, timeout=4 * 3600)

    def lab(self, folder): return TestLab(self, folder)


class TestLab:
    """One test copy of the Lab: opened, asked and closed by its own path, never another Lab. Its TEMP is beside it."""
    def __init__(self, world, folder):
        self.w, self.at, self.exe, self.tmp = world, folder, folder / (NAME + ".exe"), folder.parent / "tmp"; self.tmp.mkdir(exist_ok=True)
        self.env = {"TEMP": str(self.tmp), "TMP": str(self.tmp), "LTL_PREVIEW": "release-" + hashlib.sha1(str(folder).encode()).hexdigest()[:8]}

    def open(self):
        # (through Windows Explorer: started from here, NVIDIA would put its shaders elsewhere)
        start = self.at.parent / "open.cmd"
        start.write_text("@echo off\r\n" + "".join(f'set "{k}={v}"\r\n' for k, v in self.env.items()) + f'start "" /D "{self.at}" "{self.exe}"\r\n')
        self.w.run("explorer.exe", str(start), ok=False)

    def ask(self, tool, **a):
        said = self.w.run(str(self.exe), "agent", tool, json.dumps(a), cwd=self.at, env=self.env, timeout=280, ok=False)[1]
        try: return json.loads(said)
        except ValueError: return {"said": said.strip()}

    def things(self): return self.ask("lab_window", action="list").get("things") or []
    def press(self, words): return self.ask("lab_window", action="press", words=words).get("said", "")
    def picture(self, name): return self.ask("lab_window", action="picture", name=name)

    def close(self):
        """How many of this copy are still open afterwards."""
        mine = "(Get-Process | Where-Object {$_.Path -eq '" + str(self.exe).replace("'", "''") + "'})"
        said = self.w.run("powershell", "-NoProfile", "-Command", f"$p={mine}; $p | ForEach-Object {{ [void]$_.CloseMainWindow() }}; $p | Wait-Process -Timeout 40 -EA SilentlyContinue; @({mine}).Count", ok=False)[1]
        return int(re.findall(r"\d+", said or "0")[-1])


# ---- what is known about one release ----

class Release:
    STEPS = {   # step -> (what it is, what has to be done before it)
        "look": ("The version, the texts and the words are right", []),
        "pack": ("Both downloads packed", ["look"]),
        "checks": ("GitHub's checks on Linux and Windows", ["look"]),
        "opens": ("The packed Lab opens and shows its version", ["pack"]),
        "builds": ("Every popular build starts through it", ["opens"]),
        "scan": ("Virus scan", ["pack", "yes"]),
        "draft": ("Both downloads on GitHub, still hidden", ["pack", "yes"]),
        "relay": ("The results server", ["checks", "opens", "builds", "scan", "yes"]),
        "code": ("The code on public GitHub", ["relay", "checks", "opens", "builds", "scan", "yes"]),
        "release": ("The release, marked latest", ["code", "draft"]),
        "website": ("The website", ["release"]),
        "update": ("The Update button in a copy of the version before", ["release"]),
    }
    CAN_BE_LEFT_OUT = ("checks", "opens", "builds", "scan", "update")

    def __init__(self, world, version, dry=False):
        self.w, self.v, self.dry, self.tag = world, version, dry, "v" + version
        self.at = world.home / (("practice-" if dry else "release-") + version); self.file = self.at / "state.json"
        self.lock, self.git_lock = threading.Lock(), threading.Lock(); self.git_at = world.home / "release-tools/git"
        self.zip, self.tar = self.at / f"Leonida-Test-Lab-{version}.zip", self.at / f"leonida-test-lab-{version}-linux-x64.tar.gz"
        self.s = json.loads(self.file.read_text(encoding="utf-8")) if self.file.exists() else {"version": version, "done": {}, "without": {}, "notes": {}}

    def save(self):
        with self.lock:
            self.at.mkdir(exist_ok=True); new = self.file.with_suffix(".new"); new.write_text(clean(json.dumps(self.s, indent=1)), encoding="utf-8"); new.replace(self.file)

    def note(self, key, value): self.s["notes"][key] = value; self.save()
    def noted(self, key): return self.s["notes"].get(key)

    @property
    def commit(self): return self.s.get("commit") or ""
    @property
    def before(self): return self.s["before"]
    @property
    def files(self): return {self.zip.name: self.zip, self.tar.name: self.tar}

    def sums(self):
        """The two sums the packing wrote, each checked against the file again: nothing else may ever be published."""
        kept = self.at / "SHA256SUMS.txt"; said = dict(reversed(l.split()) for l in kept.read_text().splitlines()) if kept.exists() else {}
        made = self.at / "packed-from.txt"
        for name, file in self.files.items():
            if not file.exists() or said.get(name) != sha(file) or not made.exists() or made.read_text().strip() != self.commit: raise Stop(f"{name} is not the packed file any more")
        return {n: said[n] for n in self.files}

    # -- git, in a store of its own: no working copy of anybody is touched --
    def git(self, *a, **more):
        if not (self.git_at / "HEAD").exists():
            self.git_at.mkdir(parents=True, exist_ok=True); self.w.run("git", "init", "-q", "--bare", self.git_at)
        return self.w.run("git", "-c", "core.autocrlf=false", "-c", "core.eol=lf", "-C", self.git_at, *a, **more)

    def url(self, repo): return f"https://github.com/{repo}.git"

    def text_of(self, path, at=None):
        code, said = self.git("show", f"{at or self.commit}:{path}", ok=False)
        return said if code == 0 else ""

    def take(self, path, into):
        """A folder of the release's commit, as files."""
        shutil.rmtree(into, ignore_errors=True); into.mkdir(parents=True); pack = into.with_suffix(".tar")
        self.git("archive", "--format=tar", "-o", pack, f"{self.commit}:{path}")
        with tarfile.open(pack) as t: t.extractall(into, filter="data")
        pack.unlink()

    def changed(self, path): return self.git("rev-parse", f"{self.commit}:{path}").strip() != self.git("rev-parse", f"refs/ltl/before:{path}").strip()

    # ---- the steps ----
    def look(self):
        v, b = self.v, self.before
        with self.git_lock:
            self.git("fetch", "-q", "--depth=1", self.url(PRIVATE), f"{self.commit}:refs/ltl/{v}", "-f")
            self.git("fetch", "-q", "--depth=1", self.url(PUBLIC), "+refs/heads/main:refs/ltl/main", f"+refs/tags/v{b}:refs/ltl/before")
        latest = self.w.github("GET", f"repos/{PUBLIC}/releases/latest")["tag_name"][1:]
        if latest != b: self.s["before"] = latest; self.save(); raise Stop(f"{latest} came out in the meantime. Start again: it is then compared with that one")
        wrong = []; texts = {p: self.text_of(p) for p in ("src/Directory.Build.props", "src/Ltl.Core/Report.cs", "README.md", "site/index.html", "CHANGELOG.md")}
        for path, words in [("src/Directory.Build.props", f"<Version>{v}</Version>"), ("src/Ltl.Core/Report.cs", f'Version = "{v}"'), ("README.md", self.zip.name), ("README.md", self.tar.name),
                            ("README.md", f"releases/tag/v{v}"), ("site/index.html", f"releases/tag/v{v}")]:
            if words not in texts[path]: wrong.append(f"{path} doesn't say {words}")
        if not self.changes(texts["CHANGELOG.md"]): wrong.append(f"CHANGELOG.md has no part for {v}")
        for path in ("README.md", "site/index.html"):
            if re.search(rf"(releases/tag/v|blob/v|Leonida-Test-Lab-|leonida-test-lab-){re.escape(b)}\b", texts[path]): wrong.append(f"{path} still links to {b}")
        if not self.dry and self.w.github("GET", f"repos/{PUBLIC}/releases/tags/v{v}", none=(404,)): wrong.append(f"{v} is public already")
        text = self.words()
        if not text.strip() or re.search(r"FIXTEXT|TODO|XXX", text) or not all(p in text for p in ("ZIPSHA", "LINSHA")): wrong.append("the release's text is not finished (text.md: it needs ZIPSHA and LINSHA where the sums go)")
        # (one commit replaces what is public: what somebody put there since the last release and isn't in this commit would be gone)
        for path in self.names("refs/ltl/before", "refs/ltl/main"):
            here, then, now = (self.git("rev-parse", "-q", "--verify", f"{c}:{path}", ok=False)[1].strip() for c in (self.tree, "refs/ltl/before", "refs/ltl/main"))
            if here == then != now: wrong.append(f"{path} was changed on public GitHub after {b}, and this commit would undo that")
        wrong += self.private(text)
        if shutil.disk_usage(self.w.home).free < 3e9: wrong.append("less than 3 GB are free on the disk")
        if wrong: raise Stop("; ".join(wrong[:12]) + (f"; and {len(wrong) - 12} more" if len(wrong) > 12 else ""))
        new = sorted({"/".join(p.split("/")[:2]) for p in self.names("refs/ltl/main", self.tree, "A")} - {"/".join(p.split("/")[:2]) for p in self.git("ls-tree", "-r", "--name-only", "refs/ltl/main").splitlines()})
        self.note("public for the first time", new)

    def changes(self, log):
        m = re.search(rf"(?ms)^## {re.escape(self.v)}\b[^\n]*\n(.*?)(?=^## |\Z)", log); return m[1].strip() if m else ""

    @property
    def tree(self):
        """The commit's files as they become public: without what tools/release/stays-private.txt names."""
        if self.s.get("tree of") != self.commit:
            code, said = self.git("show", f"{self.commit}:tools/release/stays-private.txt", ok=False)
            stays = tuple(l.strip() for l in said.splitlines() if l.strip() and l[0] != "#") if not code else ()
            keep = "".join(e + "\0" for e in self.git("ls-tree", "-r", "-z", self.commit).split("\0") if e and not e.split("\t", 1)[1].startswith(stays or ("\0",)))
            index = {"GIT_INDEX_FILE": str(self.at / "index")}; (self.at / "index").unlink(missing_ok=True)
            self.git("update-index", "-z", "--index-info", env=index, data=keep.encode()); self.s["tree"] = self.git("write-tree", env=index).strip(); self.s["tree of"] = self.commit; self.save(); (self.at / "index").unlink()
        return self.s["tree"]

    def names(self, a, b, kind="ACDMRT"): return [p for p in self.git("diff", "--name-only", "--no-renames", "-z", f"--diff-filter={kind}", a, b).split("\0") if p]

    def words(self):
        """The release's text, with ZIPSHA and LINSHA still in it."""
        own = self.w.home / f"release-{self.v}/text.md"
        if own.exists(): return own.read_text(encoding="utf-8")
        return (f"Press **Update** in the Test Lab's top bar, or download `{self.zip.name}` and unzip it over your folder. Your builds, results and settings stay. On Linux, download `{self.tar.name}`.\n\n"
                f"{self.changes(self.text_of('CHANGELOG.md'))}\n\nEvery change is in the [changelog](https://github.com/{PUBLIC}/blob/v{self.v}/CHANGELOG.md).\n\nSHA-256 of the zip: `ZIPSHA`\n\nSHA-256 of the Linux file: `LINSHA`\n")

    def private(self, text):
        """What may not be public in what would become public: names, folders, keys, game files."""
        words = self.w.home / "release-tools/private-words.txt"
        if not words.exists(): return ["the list of words that may never be public is not there (release-tools/private-words.txt, one a line)"]
        own = [w.strip() for w in words.read_text(encoding="utf-8-sig").splitlines() if w.strip() and not w.startswith("#")]
        rules = [("a person's folder", r"[A-Za-z]:[\\/]+Users[\\/]+(?!(?:somebody|someone|public|default|user|name|you|me|max|runneradmin)\b)[A-Za-z0-9]"), ("a mail address", r"[\w.+-]+@(?!example\.|users\.noreply\.|anthropic\.com)[A-Za-z][\w-]*\.(?:com|net|org|de|online)\b"),
                 ("a key", r"\b(?:gh[opsu]_[A-Za-z0-9]{30,}|github_pat_\w{30,}|AKIA[0-9A-Z]{16}|sk-[A-Za-z0-9-]{30,})|BEGIN [A-Z ]*PRIVATE KEY")]
        found, path, at = [], "", 0
        lines = [("the release's text", l) for l in text.splitlines()]
        for l in self.git("diff", "--no-renames", "--unified=0", "--no-color", "refs/ltl/main", self.tree).splitlines():
            if l.startswith("+++ "): path = l[6:]
            elif l.startswith("@@"): at = int(re.search(r"\+(\d+)", l)[1])
            elif l.startswith("+"): lines.append((f"{path}, line {at},", l[1:])); at += 1
        for where, l in lines:
            # (which word it was stays unsaid: this is read by others too)
            for what, hit in [(n, re.search(r, l)) for n, r in rules] + [("a word from the private list", any(re.search(rf"(?<!\w){re.escape(w)}(?!\w)", l, re.I) for w in own))]:
                if hit and f"{where} has {what}" not in found: found.append(f"{where} has {what}")
        for p in self.names("refs/ltl/main", self.tree, "AM"):
            size = int(self.git("cat-file", "-s", f"{self.tree}:{p}"))
            if re.search(r"\.(rpf|ytd|ydr|yft|dds|xvd|sav)$", p, re.I): found.append(f"{p} looks like a game file")
            # (a file of the website may be as big as the website's host takes: 25 MB. The trailer is one)
            elif size > (25 * 2**20 if p.startswith("site/") else 5e6) and p not in self.git("ls-tree", "-r", "--name-only", "refs/ltl/main").splitlines(): found.append(f"{p} is new and {size // 10**6} MB big")
        return found

    # -- GitHub's own machines, in the private copy --
    def job(self, workflow, ref, inputs, find, words):
        """Starts one (or finds the one started before) and waits for its end. Its run."""
        key = "run " + workflow; run_id = self.noted(key); since = (datetime.datetime.now(datetime.timezone.utc) - datetime.timedelta(minutes=2)).strftime("%Y-%m-%dT%H:%M:%SZ")
        if run_id and self.w.github("GET", f"repos/{PRIVATE}/actions/runs/{run_id}").get("conclusion") not in (None, "success"): run_id = None   # (it failed: a new one)
        if not run_id:
            self.w.github("POST", f"repos/{PRIVATE}/actions/workflows/{workflow}/dispatches", {"ref": ref, "inputs": inputs})
            for _ in range(24):
                runs = self.w.github("GET", f"repos/{PRIVATE}/actions/workflows/{workflow}/runs?event=workflow_dispatch&per_page=20&created=%3E%3D{since}")["workflow_runs"]
                run_id = next((r["id"] for r in runs if find(r)), None)
                if run_id: break
                self.w.sleep(5)
            else: raise Stop(f"GitHub did not start {words}")
            self.note(key, run_id)
        for _ in range(360):
            r = self.w.github("GET", f"repos/{PRIVATE}/actions/runs/{run_id}")
            if r["status"] == "completed": break
            self.w.sleep(10)
        else: raise Stop(f"{words} did not end within an hour: {r['html_url']}")
        if r["conclusion"] != "success":
            bad = [f"{j['name']}: {s['name']}" for j in self.w.github("GET", f"repos/{PRIVATE}/actions/runs/{run_id}/jobs")["jobs"] for s in j.get("steps", []) if s.get("conclusion") == "failure"]
            raise Stop(f"{words} failed at \"{'; '.join(bad) or r['conclusion']}\": {r['html_url']}")
        return r

    def pack(self):
        try: self.sums(); return
        except Stop: pass
        if self.packed:
            if (self.packed / "commit.txt").read_text().strip() != self.commit: raise Stop(f"the files in {self.packed.name} are packed from another commit")
            for name in self.files: shutil.copyfile(self.packed / name, self.at / name)
            (self.at / "SHA256SUMS.txt").write_text("".join(f"{sha(self.at / n)}  {n}\n" for n in self.files)); (self.at / "packed-from.txt").write_text(self.commit); self.sums(); return
        mark = self.noted("mark") or uuid.uuid4().hex[:8]; self.note("mark", mark)
        r = self.job("pack.yml", self.s["packer"], {"version": self.v, "commit": self.commit, "before": self.before, "mark": mark}, lambda r: mark in r["display_title"], "the packing")
        got = [a for a in self.w.github("GET", f"repos/{PRIVATE}/actions/runs/{r['id']}/artifacts")["artifacts"] if a["name"] == "downloads" and not a["expired"]]
        if not got: self.note("run pack.yml", None); raise Stop("the packed files are not on GitHub any more. Start again: they are packed anew")
        with zipfile.ZipFile(io.BytesIO(self.w.github("GET", got[0]["archive_download_url"]))) as z:
            for name in (*self.files, "SHA256SUMS.txt"):
                with z.open(name) as a, open(self.at / name, "wb") as b: shutil.copyfileobj(a, b)
        (self.at / "packed-from.txt").write_text(self.commit); self.sums()

    def checks(self):
        """build.yml's run of this very commit, Windows too. One that passed before counts."""
        # (tools/together/together.py packs only what passed on Linux, and on-windows.ps1 writes this answer beside it)
        if self.packed and (self.packed / "commit.txt").read_text().strip() == self.commit:
            said = self.packed / "windows-checks.txt"
            if said.exists() and said.read_text(encoding="utf-8-sig").strip().endswith("ALL GOOD"): return
            raise Stop(f"the Windows checks have not passed for the files in {self.packed.name} (on-windows.ps1 there)")
        def whole(r): return {"linux", "build"} <= {j["name"] for j in self.w.github("GET", f"repos/{PRIVATE}/actions/runs/{r['id']}/jobs")["jobs"] if j["conclusion"] == "success"}
        good = self.w.github("GET", f"repos/{PRIVATE}/actions/workflows/build.yml/runs?head_sha={self.commit}&status=success&per_page=20")["workflow_runs"]
        if any(whole(r) for r in good): return
        # (a branch that no push rule knows: only this run starts)
        ref = f"release/{self.v}-{self.commit[:8]}"
        self.w.github("POST", f"repos/{PRIVATE}/git/refs", {"ref": "refs/heads/" + ref, "sha": self.commit}, none=(422,))
        if not whole(self.job("build.yml", ref, {}, lambda r: r["head_sha"] == self.commit, "GitHub's checks")): raise Stop("GitHub's checks passed, but the Windows ones did not run")

    def unpack(self, file, into, more=""):
        """A test copy of a download, which sends nothing to anybody."""
        shutil.rmtree(into, ignore_errors=True); into.mkdir(parents=True)
        with zipfile.ZipFile(file) as z: z.extractall(into)
        (into / NAME / "Settings.txt").write_text("ShareResults=0\nReportRelay=\nShareStats=0\nSendBugReports=0\nReportsAsked=1\nStatsAsked=1\nNewStart=1\n" + more, encoding="utf-8")
        return into / NAME

    def wait_window(self, lab, good, seconds, why):
        for _ in range(seconds // 3):
            t = lab.things()
            if t and good(t): return t
            self.w.sleep(3)
        raise Stop(why)

    def opens(self):
        self.w.untimed(); folder = self.unpack(self.zip, self.at / "opens"); lab = self.w.lab(folder); lab.open()
        try:
            t = self.wait_window(lab, lambda t: any(x["window"] == NAME for x in t), 90, "the packed Lab did not open within 90 seconds")
            said = re.search(r"(?m)^LabVersionSeen=(.*)$", (folder / "Settings.txt").read_text(encoding="utf-8-sig"))
            if not said or said[1].strip() != self.v: raise Stop(f"the packed Lab says it is {said[1].strip() if said else 'no version'}, not {self.v}")
            lab.picture("opens"); self.note("windows at the first start", sorted({x["window"] for x in t}))
        finally: left = lab.close()
        if left: raise Stop("the test copy of the Lab did not close again")
        shutil.rmtree(self.at / "opens/tmp", ignore_errors=True)

    def builds(self):
        """tools/check-builds: its answer counts only for this very zip."""
        into = self.at / "builds"; file = into / "builds-checked.json"; mine = self.sums()[self.zip.name]
        def answer():
            a = json.loads(file.read_text(encoding="utf-8")) if file.exists() else {}
            return a if a.get("zip_sha256") == mine else None
        a = answer()
        if not a or not a["ok"]:
            check = HERE.parent / "check-builds/check.py"
            if not check.exists(): raise Stop("the check of every build is not there (tools/check-builds/check.py)")
            into.mkdir(exist_ok=True); code, said = self.w.run(sys.executable, check, "--zip", self.zip, "--old", self.public_zip(self.before), "--out", into, *(["--turn", self.turn] if self.turn else []), timeout=6 * 3600, ok=False); a = answer()
            if code not in (0, 1) or not a: raise Stop("the check of every build could not run: " + clean(said.strip()[-400:]))
        self.note("builds not checked", a.get("not_checked", []))
        bad = [f"{b['name']}: {b.get('why') or 'failed'}" for b in a["builds"] if not b["ok"]]
        if bad or not a["ok"]: raise Stop("; ".join(bad) or "the check of every build says no")

    def programs(self):
        """name -> bytes of what is scanned: both downloads and the program in each."""
        with zipfile.ZipFile(self.zip) as z: win = z.read(f"{NAME}/{NAME}.exe")
        with tarfile.open(self.tar) as t: lin = t.extractfile("leonida-test-lab/leonida-test-lab").read()
        return {**{n: f.read_bytes() for n, f in self.files.items()}, "the Windows program": win, "the Linux program": lin}

    def scan(self):
        self.sums(); flags, left = {}, []
        def judge(name, h):
            """Known to VirusTotal with a finished look: noted. Else None."""
            a = ((self.w.virustotal("GET", "files/" + h) or {}).get("data") or {}).get("attributes") or {}; s = a.get("last_analysis_stats") or {}
            if sum(s.get(k, 0) for k in ("malicious", "suspicious", "undetected", "harmless")) < 30: return None   # (not looked at yet, or only by a few)
            bad = [k for k, r in a["last_analysis_results"].items() if r["category"] in ("malicious", "suspicious")]
            say(f"  {name}: {len(bad)} flags"); flags[name] = bad; return True
        for name, data in self.programs().items():
            h = hashlib.sha256(data).hexdigest()
            if judge(name, h): continue
            if self.dry: left.append(name); continue
            waits = self.noted("scan " + h)
            if not waits:
                self.w.untimed(); to = self.w.virustotal("GET", "files/upload_url")["data"] if len(data) > 32e6 else "files"; q = uuid.uuid4().hex
                body = f'--{q}\r\nContent-Disposition: form-data; name="file"; filename="{name if name in self.files else "leonida-test-lab"}"\r\nContent-Type: application/octet-stream\r\n\r\n'.encode() + data + f"\r\n--{q}--\r\n".encode()
                waits = self.w.virustotal("POST", to, body, {"Content-Type": "multipart/form-data; boundary=" + q})["data"]["id"]; self.note("scan " + h, waits)
            left.append((name, h, waits))
        if self.dry: self.note("would be sent to VirusTotal", left)
        else:
            for _ in range(160):   # (about 45 minutes)
                for one in left[:]:
                    look = self.w.virustotal("GET", "analyses/" + one[2])
                    if not look: self.note("scan " + one[1], None); raise Stop(f"VirusTotal does not know {one[0]} any more. Start again: it is sent anew")
                    if look["data"]["attributes"]["status"] == "completed" and judge(one[0], one[1]): left.remove(one)
                if not left: break
            else: raise Stop("VirusTotal is not finished yet with " + ", ".join(o[0] for o in left) + ". Start again later: nothing is sent twice")
        self.note("flags", flags); bad = [f"{n} by {', '.join(b)}" for n, b in flags.items() if b]
        if bad: raise Stop("a virus scanner flags " + "; ".join(bad))

    def body(self):
        s = self.sums(); return self.words().replace("ZIPSHA", s[self.zip.name]).replace("LINSHA", s[self.tar.name])

    def mine(self):
        """This version's release on GitHub, hidden or not."""
        got = [r for r in self.w.github("GET", f"repos/{PUBLIC}/releases?per_page=100") if r["tag_name"] == self.tag]
        if len(got) > 1: raise Stop(f"GitHub has {len(got)} releases for {self.tag}: delete the wrong ones first")
        return got[0] if got else None

    def files_right(self, r): return {a["name"]: (a.get("digest") or "")[7:] for a in r["assets"]} == self.sums()

    def draft(self):
        body, r = self.body(), self.mine()
        if self.dry: return
        if not r: r = self.w.github("POST", f"repos/{PUBLIC}/releases", {"tag_name": self.tag, "target_commitish": "main", "name": f"{NAME} {self.v}", "body": body, "draft": True, "prerelease": False, "make_latest": "false"})
        elif not r["draft"]: raise Stop(f"{self.v} is public already")
        sums = self.sums()
        for a in r["assets"]:
            if (a.get("digest") or "")[7:] != sums.get(a["name"]): self.w.github("DELETE", f"repos/{PUBLIC}/releases/assets/{a['id']}")
        have = {a["name"] for a in r["assets"] if (a.get("digest") or "")[7:] == sums.get(a["name"])}
        for name, file in self.files.items():
            if name not in have: self.w.untimed(); self.w.github("POST", f"https://uploads.github.com/repos/{PUBLIC}/releases/{r['id']}/assets?name={urllib.parse.quote(name)}", raw=file.read_bytes())
        # (GitHub works out the sums itself, a moment later. The Update button refuses a file without one)
        for _ in range(30):
            if self.files_right(self.w.github("GET", f"repos/{PUBLIC}/releases/{r['id']}")): break
            self.w.sleep(3)
        else: raise Stop("GitHub's sums of the two downloads are not the packed ones")
        self.w.github("PATCH", f"repos/{PUBLIC}/releases/{r['id']}", {"tag_name": self.tag, "body": body, "draft": True})

    def relay(self):
        """The server behind the results and bug reports, only when its code changed."""
        parts = [p for p in self.names("refs/ltl/before", self.commit) if p.startswith("tools/report-relay/") and not re.search(r"/(fixtures/|test|README)", p)]
        if not parts: self.note("results server", "not changed"); return
        into = self.at / "relay"; self.take("tools/report-relay", into)
        def rows(): return int(re.search(r'"n":\s*(\d+)', self.w.wrangler("d1", "execute", BASE, "--remote", "--json", "--command", "SELECT COUNT(*) AS n FROM results", cwd=into))[1])
        old = re.findall(rf"\(100%\)\s*({UUID})", self.w.wrangler("deployments", "list", cwd=into))
        if not old: raise Stop("the results server's version of now can't be read, so there would be no way back")
        if not self.noted("way back, results server"): self.note("way back, results server", old[-1])
        before = rows()
        if self.dry: self.note("results server", f"changed: it would be updated ({before} results in it)"); return
        self.w.wrangler("d1", "export", BASE, "--remote", f"--output={self.at / 'results-before.sql'}", cwd=into)
        if "INSERT INTO" not in (self.at / "results-before.sql").read_text(encoding="utf-8", errors="replace"): raise Stop("the backup of the results is empty, so the results server was left as it is")
        self.w.shell("put-online.sh", into)
        if rows() < before: raise Stop(f"the results server has fewer results than before ({before})" + self.back())
        for q in ("board?systems=all", "board?systems=all&groups=1"):
            code, got = self.w.fetch("GET", RELAY + q)
            if code != 200 or not got.strip().startswith((b"{", b"[")): raise Stop(f"the results server does not answer as it should ({code})" + self.back())
        self.note("results server", f"updated, {before} results kept")

    def code(self):
        """One commit on public main, through one pull request, without the private history."""
        with self.git_lock: self.git("fetch", "-q", "--depth=1", self.url(PUBLIC), "+refs/heads/main:refs/ltl/main")
        tree = lambda c: self.git("rev-parse", c + "^{tree}").strip(); main = self.git("rev-parse", "refs/ltl/main").strip()
        if tree(main) == self.tree: self.note("public commit", main); return
        # (somebody may have changed public main since `look`: the same question again, and nobody's work is undone)
        for path in self.names("refs/ltl/before", main):
            here, then = (self.git("rev-parse", "-q", "--verify", f"{c}:{path}", ok=False)[1].strip() for c in (self.tree, "refs/ltl/before"))
            if here == then: raise Stop(f"{path} was changed on public GitHub in the meantime, and this release would undo that")
        title = f"{NAME} {self.v}"
        if self.dry: self.note("would become public", f"{len(self.names(main, self.tree))} changed files in one commit"); return
        new = self.git("commit-tree", self.tree, "-p", main, "-m", title, env=CLAUDE).strip(); branch = "release/" + self.v
        self.git("push", "-q", "-f", self.url(PUBLIC), f"{new}:refs/heads/{branch}")
        open_ = self.w.github("GET", f"repos/{PUBLIC}/pulls?state=open&head={PUBLIC.split('/')[0]}:{urllib.parse.quote(branch)}")
        pr = open_[0] if open_ else self.w.github("POST", f"repos/{PUBLIC}/pulls", {"title": title, "head": branch, "base": "main",
            "body": self.changes(self.text_of("CHANGELOG.md")) + ("" if "checks" in self.s["without"] else "\n\nThe checks passed on Linux and Windows before this.") + "\n\n---\n_Generated by [Claude Code](https://claude.ai/code)_"})
        for k in range(12):   # (GitHub needs a moment to see whether it fits)
            done = self.w.github("PUT", f"repos/{PUBLIC}/pulls/{pr['number']}/merge", {"merge_method": "squash", "sha": new, "commit_title": f"{title} (#{pr['number']})", "commit_message": "Co-Authored-By: Claude <noreply@anthropic.com>"}, none=(405, 409))
            if done: break
            self.w.sleep(5)
        else: raise Stop(f"GitHub does not merge pull request {pr['number']}: {pr.get('html_url')}")
        with self.git_lock: self.git("fetch", "-q", "--depth=1", self.url(PUBLIC), "+refs/heads/main:refs/ltl/main")
        if tree("refs/ltl/main") != self.tree: raise Stop("public main is not what was released: somebody changed it in the same minute. Way back: Revert on pull request " + str(pr["number"]))
        self.note("way back, code", f"Revert on pull request {pr['number']}"); self.note("public commit", done["sha"])

    def release(self):
        packs = [p for p in self.names("refs/ltl/before", self.commit, "AM") if p.startswith("packs/")]
        if self.dry: self.note("release", "would be published as latest"); return
        # (released Labs read packs/ from public main, and GitHub hands out old copies for about 5 minutes)
        for p in packs:
            for _ in range(60):
                code, got = self.w.fetch("GET", f"https://raw.githubusercontent.com/{PUBLIC}/main/{urllib.parse.quote(p)}")
                if code == 200 and got.decode("utf-8", "replace").replace("\r\n", "\n") == self.text_of(p).replace("\r\n", "\n"): break
                self.w.sleep(10)
            else: raise Stop(f"{p} on public GitHub is still the old one after 10 minutes")
        commit, r = self.noted("public commit"), self.mine()
        if not r or not self.files_right(r): raise Stop("the hidden release does not hold the two packed downloads")
        if r["draft"]: self.w.github("PATCH", f"repos/{PUBLIC}/releases/{r['id']}", {"tag_name": self.tag, "target_commitish": commit, "name": f"{NAME} {self.v}", "body": self.body(), "draft": False, "prerelease": False, "make_latest": "true"})
        self.note("way back, release", f"set release {r['id']} back to a draft, and mark v{self.before} as latest")
        for _ in range(20):
            r = self.w.github("GET", f"repos/{PUBLIC}/releases/latest"); at = self.w.github("GET", f"repos/{PUBLIC}/git/ref/tags/{self.tag}", none=(404,))
            if r["tag_name"] == self.tag and at and at["object"]["sha"] == commit and self.files_right(r): break
            self.w.sleep(3)
        else: raise Stop(f"{self.v} is out, but GitHub does not show it as the latest, on the right commit, with both files" + self.back())
        self.note("page", r["html_url"])

    def website(self):
        into = self.at / "site"; self.take("site", into)
        old = re.search(UUID, self.w.wrangler("pages", "deployment", "list", "--project-name", PAGES, cwd=into))
        if not old: raise Stop("the website's version of now can't be read, so there would be no way back")
        if not self.noted("way back, website"): self.note("way back, website", old[0])
        if self.dry: return
        self.w.wrangler("pages", "deploy", ".", "--project-name", PAGES, "--branch", "main", "--commit-dirty=true", cwd=into)
        want = f"https://github.com/{PUBLIC}/releases/tag/{self.tag}"
        for _ in range(30):
            code, got = self.w.fetch("GET", SITE + "?" + uuid.uuid4().hex[:8])
            if code == 200 and want in got.decode("utf-8", "replace"): break
            self.w.sleep(5)
        else: raise Stop(f"the website does not link to {self.v}" + self.back())
        if self.w.fetch("GET", want)[0] != 200: raise Stop("the website's download link does not open" + self.back())
        # (its pictures and the trailer, byte for byte: for a file it does not have, the host may answer with the page itself)
        for f in sorted(f for f in into.rglob("*") if f.is_file() and f.suffix != ".html" and not f.name.startswith("_")):
            name = f.relative_to(into).as_posix()
            for _ in range(6):
                code, got = self.w.fetch("GET", f"{SITE.rstrip('/')}/{name}")
                if code == 200 and got == f.read_bytes(): break
                self.w.sleep(5)
            else: raise Stop(f"{name} is not on the website as it should be" + self.back())

    def public_zip(self, v):
        """The Windows download of a version that is public."""
        have = self.w.home / f"release-{v}/Leonida-Test-Lab-{v}.zip"; zip_ = self.at / f"Leonida-Test-Lab-{v}.zip"
        if have.exists(): return have
        if not zip_.exists():
            code, got = self.w.fetch("GET", f"https://github.com/{PUBLIC}/releases/download/v{v}/Leonida-Test-Lab-{v}.zip")
            if code != 200: raise Stop(f"{v} could not be downloaded ({code})")
            zip_.write_bytes(got)
        return zip_

    def update(self):
        """The Update button, in a copy of the version before. A practice: from the version before that to the one that is public."""
        old, new = self.before, self.v; at = self.at / "update-test"; folder = at / NAME
        if self.dry:
            public = sorted((r["tag_name"] for r in self.w.github("GET", f"repos/{PUBLIC}/releases?per_page=100") if not r["draft"] and re.fullmatch(r"v\d+\.\d+\.\d+", r["tag_name"])), key=number)
            old, new, at = public[-2][1:], public[-1][1:], self.at / "update-practice"; folder = at / NAME
        def seen(f): m = re.search(r"(?m)^LabVersionSeen=(.*)$", (f / "Settings.txt").read_text(encoding="utf-8-sig")) if (f / "Settings.txt").exists() else None; return m and m[1].strip()
        def silent(f): t = (f / "Settings.txt").read_text(encoding="utf-8-sig"); return re.search(r"(?m)^ReportRelay=\s*$", t) and re.search(r"(?m)^ShareResults=0\s*$", t)
        if seen(folder) != old:
            # The used copy that the last release was tried in: it has builds and results. None at that version: a new one.
            used = [f for f in self.w.home.glob(f"release-*/update-test/{NAME}") if f != folder and seen(f) == old and silent(f)]
            if used and not self.dry: shutil.rmtree(at, ignore_errors=True); at.mkdir(parents=True); used[0].rename(folder)
            else:
                self.unpack(self.public_zip(old), at, f"LabVersionSeen={old}\n")
                for name in ("Data/Results/release-try/summary.txt", "Data/Builds/release-try/note.txt", "Data/PlaySettings/release-try.txt"):
                    p = folder / name; p.parent.mkdir(parents=True, exist_ok=True); p.write_text("here before the update\n")
        def kept(): return {str(p.relative_to(folder)): sha(p) for d in ("Results", "Builds", "PlaySettings", "My save") for p in (folder / "Data" / d).rglob("*") if p.is_file() and "Internal" not in p.parts}
        def settings(): return {l for l in (folder / "Settings.txt").read_text(encoding="utf-8-sig").splitlines() if re.match(r"(ShareResults|ReportRelay|ShareStats|SendBugReports|GameDir)=", l)}
        self.w.untimed(); was, set_ = kept(), settings(); lab = self.w.lab(folder); log = folder / "Data/Results/Internal/lab-updates.txt"; lab.open()
        try:
            self.wait_window(lab, lambda t: any(x["words"].strip() == "Update now" for x in t), 120, f"{old} does not offer the update to {new}")
            lab.press("Update now")
            for _ in range(100):
                if log.exists() and f"now running {new} (was {old}): ok" in log.read_text(encoding="utf-8", errors="replace"): break
                self.w.sleep(3)
            else: raise Stop(f"the update from {old} to {new} did not finish within 5 minutes")
            self.wait_window(lab, lambda t: any(x["window"] == NAME for x in t), 90, f"{new} did not open after the update")
        finally: left = lab.close()
        now = kept(); gone = [p for p in was if now.get(p) != was[p]]
        if gone: raise Stop(f"the update changed or removed {len(gone)} of the person's files, the first is {gone[0]}")
        if set_ - settings(): raise Stop("the update changed the person's settings")
        if left: raise Stop("the test copy of the Lab did not close again")
        self.note("update tried", f"{old} to {new}, {len(was)} files of the person's still the same")

    def back(self):
        ways = [f"{k[10:]}: {v}" for k, v in self.s["notes"].items() if k.startswith("way back, ")]
        return ". Way back: " + "; ".join(ways) if ways else ""


def number(tag): return tuple(int(n) for n in re.findall(r"\d+", tag))


def go(r):
    """Every step that can run, side by side; what depends on one that failed waits. True: all done."""
    failed, running, done = {}, {}, set(r.s["done"])
    if "pack" in done:
        try: r.sums()   # (the files were changed or moved since: nothing that was tried with them counts)
        except Stop:
            if "code" in done and not r.dry: raise
            for s in ("pack", "opens", "builds", "scan", "draft"): r.s["done"].pop(s, None); done.discard(s)
    if r.dry or r.s.get("yes"): done.add("yes")
    def one(step):
        say(f"… {r.STEPS[step][0]}"); getattr(r, step)()
    with concurrent.futures.ThreadPoolExecutor(len(r.STEPS)) as pool:
        while True:
            for step, (what, first) in r.STEPS.items():
                if step in done or step in failed or step in running.values(): continue
                if step in r.s["without"] and set(first) <= done | {"yes"}: done.add(step); say(f"– {what}: LEFT OUT, \"{r.s['without'][step]}\""); continue
                if set(first) <= done: running[pool.submit(one, step)] = step
            if not running: break
            for f in concurrent.futures.wait(running, return_when=concurrent.futures.FIRST_COMPLETED)[0]:
                step = running.pop(f); e = f.exception()
                if e is None: done.add(step); r.s["done"][step] = time.strftime("%Y-%m-%d %H:%M:%S"); r.save(); say(f"✓ {r.STEPS[step][0]}")
                else: failed[step] = clean(str(e) if isinstance(e, Stop) else f"{type(e).__name__}: {e}"); say(f"✗ {r.STEPS[step][0]}: {failed[step]}")
    r.s["failed"] = failed; r.save(); left = [s for s in r.STEPS if s not in done]
    print()
    for k, v in r.s["notes"].items():
        if v and not re.match(r"run |scan |mark", k): print(clean(f"  {k}: {v if isinstance(v, str) else json.dumps(v)}"))
    for s, words in r.s["without"].items(): print(f"  left out: {r.STEPS[s][0]} (\"{words}\")")
    if failed:
        online = [r.STEPS[s][0] for s in ("relay", "code", "release", "website") if s in r.s["done"] and not r.dry and (s != "relay" or "updated" in str(r.noted("results server")))]
        print("\nSTOPPED at: " + "; ".join(f"{r.STEPS[s][0]}. {why}" for s, why in failed.items()))
        print("Already online: " + "; ".join(online) + r.back() if online else "Nothing is public.")
        print("Start the same command again: it goes on from here."); return False
    if left: print(f"\nREADY: {r.v} is packed and tried, nothing is online. Left: {', '.join(r.STEPS[s][0] for s in left)}.\nIt needs Max's yes for {r.v}: --yes \"<the words>\" --message <id>"); return False
    print(f"\nPRACTICE DONE: nothing was put online." if r.dry else f"\nOUT: {r.v}, {r.noted('page')}{r.back()}\nNow Claude turns on the watch for bug reports: scheduled task trig_0117uEkBRtPyr6nx79U647rU, enabled=true"); return True


def main(words, world=None):
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("version"); p.add_argument("what", nargs="?", choices=["status"]); p.add_argument("--commit"); p.add_argument("--dry", action="store_true")
    p.add_argument("--yes"); p.add_argument("--message"); p.add_argument("--without", action="append", default=[], metavar="STEP=WORDS")
    p.add_argument("--packer", help="the private branch whose pack.yml packs (next)"); p.add_argument("--home", type=pathlib.Path)
    p.add_argument("--packed", type=pathlib.Path, help="a folder of tools/together/together.py here: its downloads and its checks, when GitHub starts no jobs")
    p.add_argument("--turn", help="the name in line 1 of pc-turn.txt, if this job holds the PC already")
    a = p.parse_args(words)
    if not world and "WindowsApps" in sys.base_prefix: sys.exit("this Python is the one of Microsoft's Store: Windows hides the website's sign-in from it. Start this with another python.exe (`where python` lists them)")
    if not re.fullmatch(r"\d+\.\d+\.\d+", a.version): sys.exit("the version is three numbers, like 4.1.0")
    home = a.home or next((d for d in HERE.parents if (d / "release-tools").is_dir()), None)
    if not home: sys.exit("no folder with release-tools/ above this script: give --home")
    world = world or World(home.resolve()); r = Release(world, a.version, a.dry); r.turn = a.turn
    if a.packed: r.s["packed"] = str(a.packed.resolve())
    r.packed = pathlib.Path(r.s["packed"]) if r.s.get("packed") else None
    if a.what == "status":
        for s, (what, _) in r.STEPS.items(): print(f"{'✓' if s in r.s['done'] else '–' if s in r.s['without'] else '○'} {what}  {r.s['done'].get(s) or r.s['without'].get(s) or r.s.get('failed', {}).get(s, '')}")
        return 0
    if a.yes is not None or a.message:
        if not (a.yes or "").strip() or not re.fullmatch(r"cmsg_\w+", a.message or ""): sys.exit("a yes needs both: --yes with Max's own words and --message with the id of that message")
        r.s["yes"] = {"words": a.yes, "message": a.message, "version": a.version, "at": time.strftime("%Y-%m-%d %H:%M:%S")}
    for one in a.without:
        step, _, why = one.partition("=")
        if step not in r.CAN_BE_LEFT_OUT or not why.strip(): sys.exit(f"--without takes {', '.join(r.CAN_BE_LEFT_OUT)}, each with Max's words: --without scan=\"...\"")
        r.s["without"][step] = why.strip()
    if a.commit:
        if not re.fullmatch(r"[0-9a-f]{40}", a.commit): sys.exit("--commit takes the whole id, 40 letters and numbers")
        if r.commit != a.commit:
            if "code" in r.s["done"]: sys.exit(f"{a.version}'s code is public already: another commit needs another version")
            r.s.update(commit=a.commit, done={}, notes={k: v for k, v in r.s["notes"].items() if k.startswith("way back, ")})
    if not r.commit: sys.exit("give --commit: which commit is " + a.version)
    if a.packer or "packer" not in r.s: r.s["packer"] = a.packer or "next"
    try:
        if "before" not in r.s:
            r.s["before"] = world.github("GET", f"repos/{PUBLIC}/releases/latest")["tag_name"][1:]
        if number(r.v) <= number(r.before): sys.exit(f"{r.before} is public already, {r.v} is not newer")
        r.save(); return 0 if go(r) else 1
    except Stop as e: sys.exit("STOPPED: " + clean(str(e)))


if __name__ == "__main__":
    for s in (sys.stdout, sys.stderr): s.reconfigure(encoding="utf-8", errors="replace")
    sys.exit(main(sys.argv[1:]))
