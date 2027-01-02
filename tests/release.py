#!/usr/bin/env python3
"""Checks tools/release/release.py without GitHub, Cloudflare, VirusTotal or a Lab: real git in throwaway folders, everything else a stand-in
that remembers what was put online. About 20 seconds.   python3 tests/release.py"""
import contextlib, hashlib, importlib.util, io, json, os, pathlib, re, subprocess, sys, tarfile, tempfile, zipfile

root = pathlib.Path(__file__).resolve().parent.parent
spec = importlib.util.spec_from_file_location("release", root / "tools/release/release.py"); R = importlib.util.module_from_spec(spec); spec.loader.exec_module(R)
ENV = {**os.environ, "GIT_CONFIG_GLOBAL": os.devnull, **{k: v for w in ("AUTHOR", "COMMITTER") for k, v in ((f"GIT_{w}_NAME", "t"), (f"GIT_{w}_EMAIL", "t@example.com"))}}
UP = "0" * 8 + "-1111-2222-3333-" + "4" * 12


def git(at, *a): return subprocess.run(["git", "-C", str(at), *a], check=True, capture_output=True, text=True, env=ENV).stdout.strip()
def put(at, files):
    for n, t in files.items(): p = at / n; p.parent.mkdir(parents=True, exist_ok=True); p.write_text(t)
def files(v): return {"src/Directory.Build.props": f"<Version>{v}</Version>", "src/Ltl.Core/Report.cs": f'const string Version = "{v}";', "CHANGELOG.md": f"# Log\n\n## {v}\n\n- One thing\n\n## 0.9.0\n\n- Old\n",
    "README.md": f"Leonida-Test-Lab-{v}.zip leonida-test-lab-{v}-linux-x64.tar.gz https://github.com/x/releases/tag/v{v}", "site/index.html": f"https://github.com/{R.PUBLIC}/releases/tag/v{v}", "site/trailer.mp4": "film", "packs/a.txt": "x\n", "tools/report-relay/worker.js": "1"}


class Fake(R.World):
    """Two versions are public, 1.0.0 is the latest; 1.1.0 is the private commit."""
    def __init__(self, home, **odd):
        super().__init__(home); self.odd, self.online, self.releases, self.asked, self.sent, self.n = odd, [], [], [], [], 0
        (home / "release-tools").mkdir(parents=True); (home / "release-tools/private-words.txt").write_text("Bob the tester\n"); (home / "virustotal-key.txt").write_text("k" * 64)
        self.pub, self.priv = home / "pub", home / "priv"; self.pub.mkdir(); git(self.pub, "init", "-q", "-b", "main"); put(self.pub, files("1.0.0")); git(self.pub, "add", "."); git(self.pub, "commit", "-qm", "1"); git(self.pub, "tag", "v1.0.0")
        git(self.pub, "checkout", "-q", "--detach"); git(home, "clone", "-q", str(self.pub), "priv"); put(self.priv, {**files("1.1.0"), "packs/a.txt": "y\n", **odd.get("files", {})}); git(self.priv, "add", "."); git(self.priv, "commit", "-qm", "2"); self.commit = git(self.priv, "rev-parse", "HEAD")
        git(self.priv, "config", "uploadpack.allowAnySHA1InWant", "true")
        for v in ("0.9.0", "1.0.0"): self.releases.append({"id": self.id(), "tag_name": "v" + v, "draft": False, "assets": [], "html_url": v, "body": ""})
        self.zips = {v: self.pack(v) for v in ("0.9.0", "1.0.0", "1.1.0")}
    def id(self):
        self.n += 1; return self.n
    def pack(self, v):
        z, t = io.BytesIO(), io.BytesIO()
        with zipfile.ZipFile(z, "w") as f: f.writestr(f"{R.NAME}/{R.NAME}.exe", "exe" + v)
        with tarfile.open(fileobj=t, mode="w:gz") as f: i = tarfile.TarInfo("leonida-test-lab/leonida-test-lab"); i.size = 3; f.addfile(i, io.BytesIO(b"elf"))
        return z.getvalue(), t.getvalue()
    def sleep(self, s): pass
    def token(self): R.secrets.add("tok-secret"); return "tok-secret"
    def untimed(self): pass
    def run(self, *c, **more):
        if c[0] == "git": return super().run(*[str(x).replace(f"https://github.com/{R.PUBLIC}.git", str(self.pub)).replace(f"https://github.com/{R.PRIVATE}.git", str(self.priv)) for x in c], **more)
        if "check.py" in str(c[1]):
            self.asked.append("builds"); out = pathlib.Path(c[c.index("--out") + 1]); bad = self.odd.get("bad build")
            (out / "builds-checked.json").write_text(json.dumps({"ok": not bad, "zip_sha256": R.sha(c[c.index("--zip") + 1]), "builds": [{"name": "Vodka", "ok": not bad, "why": "stuck at 60 fps"}], "not_checked": ["EngineHook"]})); return (1 if bad else 0), ""
        raise AssertionError(c)
    def github(self, method, path, body=None, raw=None, none=()):
        self.token(); path = path.replace("https://uploads.github.com/", ""); u = path.split("?")[0]; pub = u.startswith(f"repos/{R.PUBLIC}/"); u = re.sub(r"^repos/[^/]+/[^/]+/", "", u)
        if method != "GET" and pub: self.online.append(f"{method} {u}")
        if not pub:
            if u.endswith("dispatches"): self.asked.append(u); self.mark = body["inputs"].get("mark", ""); return None
            if u == "git/refs": return {}
            if u.endswith("/runs"): return {"workflow_runs": [] if "status=success" in path else [{"id": 1 if "pack" in u else 2, "display_title": "Pack " + self.mark, "head_sha": self.commit}]}
            if u.endswith("/jobs"): return {"jobs": [{"name": "linux", "conclusion": "success"}, {"name": "build", "conclusion": "failure" if self.odd.get("red") else "success", "steps": [{"name": "Self-checks", "conclusion": "failure"}]}]}
            if u.endswith("/artifacts"): return {"artifacts": [{"name": "downloads", "expired": False, "archive_download_url": "repos/a/b/zip"}]}
            if u == "zip":
                z, t = self.zips["1.1.0"]; b = io.BytesIO(); n = ("Leonida-Test-Lab-1.1.0.zip", "leonida-test-lab-1.1.0-linux-x64.tar.gz")
                with zipfile.ZipFile(b, "w") as f:
                    for k, d in zip(n, (z, t)): f.writestr(k, d)
                    f.writestr("SHA256SUMS.txt", "".join(f"{hashlib.sha256(d).hexdigest()}  {k}\n" for k, d in zip(n, (z, t))))
                return b.getvalue()
            return {"id": 1, "status": "completed", "conclusion": "failure" if self.odd.get("red") and u.endswith("/2") else "success", "html_url": "run"}
        if u == "releases/latest": return [r for r in self.releases if not r["draft"]][-1]
        if u.startswith("releases/tags/"): return next((r for r in self.releases if r["tag_name"] == u[14:] and not r["draft"]), None)
        if u == "releases" and method == "GET": return self.releases
        if u == "releases": r = {**body, "id": self.id(), "assets": [], "html_url": "PAGE"}; self.releases.append(r); return dict(r, assets=[])
        if u.startswith("releases/assets/"): return None
        m = re.match(r"releases/(\d+)(/assets)?$", u)
        if m:
            r = next(r for r in self.releases if r["id"] == int(m[1]))
            if m[2]: r["assets"].append({"id": self.id(), "name": path.split("name=")[1], "digest": "sha256:" + hashlib.sha256(raw).hexdigest()}); return {}
            if method == "PATCH":
                if not body["draft"] and self.odd.pop("publish fails", None): raise R.Stop("GitHub refused")
                r.update(body)
                if not body["draft"]: git(self.pub, "tag", r["tag_name"], body["target_commitish"])
            return r
        if u == "pulls" and method == "GET": return []
        if u == "pulls": self.head = body["head"]; return {"number": 7}
        if u == "pulls/7/merge":
            new = git(self.pub, "commit-tree", self.head + "^{tree}", "-p", "main", "-m", body["commit_title"]); git(self.pub, "update-ref", "refs/heads/main", new); return {"sha": new}
        if u.startswith("git/ref/tags/"): return {"object": {"sha": git(self.pub, "rev-parse", u[13:])}}
        raise AssertionError((method, path))
    def virustotal(self, method, path, data=None, headers=()):
        if method == "POST": self.online.append("scan"); self.sent.append(data); return {"data": {"id": "a"}}
        if path.startswith("analyses/"): return {"data": {"attributes": {"status": "completed"}}}
        if path.endswith("upload_url"): return {"data": "files"}
        if not any(path[6:] == hashlib.sha256(d.split(b"\r\n\r\n", 1)[1].rsplit(b"\r\n--", 1)[0]).hexdigest() for d in self.sent): return None
        flag = self.odd.get("flag"); return {"data": {"attributes": {"last_analysis_stats": {"undetected": 60}, "last_analysis_results": {"Scanner": {"category": "malicious" if flag else "undetected"}}}}}
    def wrangler(self, *w, cwd):
        if w[:2] == ("d1", "execute"): return '[{"results": [{"n": 260}]}]'
        if w[:2] == ("d1", "export"): pathlib.Path(w[-1][9:]).write_text("INSERT INTO results"); return ""
        if "list" in w: return f"(100%) {UP}"
        self.online.append("website"); self.page = (cwd / "index.html").read_text(); self.film = (cwd / "trailer.mp4").read_bytes(); return ""
    def shell(self, script, cwd): self.online.append("results server")
    def fetch(self, method, url, data=None, headers=(), timeout=0):
        if url.startswith(R.RELAY): return 200, b"{}"
        if url.endswith("/trailer.mp4"): return 200, self.page.encode() if self.odd.get("no film") else self.film
        if url.startswith(R.SITE): return 200, self.page.encode()
        if "raw.githubusercontent" in url: return 200, git(self.pub, "show", "main:" + url.split("/main/")[1]).encode() + b"\n"
        m = re.search(r"download/v([\d.]+)/", url); return 200, self.zips[m[1]][0] if m else b""
    def lab(self, folder): return FakeLab(self, folder)


class FakeLab:
    def __init__(self, w, at): self.w, self.at, self.set = w, at, at / "Settings.txt"
    def open(self):
        assert re.search(r"(?m)^ReportRelay=$", self.set.read_text()) and "ShareResults=0" in self.set.read_text(), "a test copy that would send something"
        v = (self.at / (R.NAME + ".exe")).read_text()[3:]; self.v = v; self.set.write_text(re.sub("LabVersionSeen=.*\n", "", self.set.read_text()) + f"LabVersionSeen={self.w.odd.get('says', v)}\n")
    def things(self): return [{"window": R.NAME, "words": "Play"}, {"window": "Update available", "words": "Update now"}]
    def press(self, words):
        new = next(r["tag_name"][1:] for r in reversed(self.w.releases) if not r["draft"]); log = self.at / "Data/Results/Internal/lab-updates.txt"; log.parent.mkdir(parents=True, exist_ok=True)
        log.write_text(f"now running {new} (was {self.v}): ok\n"); self.set.write_text(self.set.read_text().replace(f"Seen={self.v}", f"Seen={new}"))
        if self.w.odd.get("update loses"): next(p for p in (self.at / "Data/Builds").rglob("*") if p.is_file()).unlink()
    def picture(self, name): pass
    def close(self): return 0


def go(w, *more, commit=True):
    out = io.StringIO()
    with contextlib.redirect_stdout(out):
        try: code = R.main(["1.1.0", "--home", str(w.home), *(["--commit", w.commit] if commit else []), *more], w)
        except SystemExit as e: code = e.code; print(e)
    text = out.getvalue(); assert "tok-secret" not in text and "k" * 64 not in text, "a secret was shown"
    for f in w.home.glob("*-1.1.0/*.json"): assert "tok-secret" not in f.read_text() and "k" * 64 not in f.read_text(), "a secret was written down"
    return code, text


YES = ("--yes", "Release 1.1.0", "--message", "cmsg_1")
here, count = tempfile.TemporaryDirectory(prefix="ltl-release-"), 0
def case(name, **odd):
    global count
    count += 1; w = Fake(pathlib.Path(here.name) / str(count), **odd); print(name, flush=True); return w
def has(text, *words):
    for x in words: assert x in text, f"\"{x}\" isn't in:\n{text}"


def test():
    R.HERE = pathlib.Path(here.name) / "tools/release"; (R.HERE.parent / "check-builds").mkdir(parents=True); (R.HERE.parent / "check-builds/check.py").write_text("")

    w = case("without a yes nothing is public, with it everything is, once"); code, t = go(w)
    assert code == 1 and not w.online; has(t, "READY", "needs Max's yes")
    code, t = go(w, *YES, commit=False); assert code == 0, t; has(t, "OUT: 1.1.0", "way back, website: " + UP, "Revert on pull request 7")
    assert w.asked.count("builds") == 1 and len([a for a in w.asked if "pack" in a]) == 1 and w.online.count("scan") == 4 and "results server" not in w.online
    assert git(w.pub, "rev-parse", "main^{tree}") == git(w.priv, "rev-parse", "HEAD^{tree}") and git(w.pub, "rev-list", "--count", "main") == "2", "public main is one commit further, the same files"
    r = w.releases[-1]; assert not r["draft"] and r["make_latest"] == "true" and all(a["digest"][7:] in r["body"] for a in r["assets"]) and "SHA" + "256" not in r["body"]
    n = len(w.online); assert go(w, commit=False)[0] == 0; assert len(w.online) == n, "a second start puts something online again"

    w = case("a practice puts nothing online, even with a yes"); code, t = go(w, "--dry", *YES); assert code == 0 and not w.online, (t, w.online); has(t, "PRACTICE DONE", "0.9.0 to 1.0.0")
    code, t = go(w); assert code == 1 and not w.online; has(t, "READY")   # (and is no yes for the real thing)

    for words in (("--yes", "ok"), ("--message", "cmsg_1"), ("--yes", " ", "--message", "cmsg_1"), ("--without", "scan="), ("--without", "code=x"), ("--without", "yes=x")):
        w = case("refused: " + " ".join(words)); code, t = go(w, *words); assert code not in (0, 1) and not w.online, t

    for name, odd, says in [("a flag", {"flag": 1}, "a virus scanner flags"), ("a build that fails", {"bad build": 1}, "Vodka: stuck at 60 fps"), ("red checks", {"red": 1}, "Self-checks"), ("the wrong version", {"says": "1.0.0"}, "says it is 1.0.0"),
                            ("a private word", {"files": {"docs/x.md": "thanks to bob the Tester"}}, "docs/x.md, line 1, has a word from the private list"), ("a person's folder", {"files": {"a.txt": "C:" + r"\Users\karl\x"}}, "a.txt, line 1, has a person's folder"),
                            ("a key", {"files": {"a.txt": "ghp_" + "a" * 36}}, "a.txt, line 1, has a key"), ("an old link", {"files": {"site/index.html": f"https://github.com/{R.PUBLIC}/releases/tag/v1.0.0"}}, "doesn't say")]:
        w = case("stops at " + name, **odd); code, t = go(w, *YES); assert code == 1, t; has(t, "STOPPED", says, "Nothing is public.")
        assert not [o for o in w.online if o != "scan" and not re.match(r"(POST|PATCH|DELETE) releases", o)] and all(r["draft"] for r in w.releases[2:]), w.online

    w = case("a flag Max lets through, for this version", flag=1); go(w, *YES); code, t = go(w, "--without", "scan=Release with the flag"); assert code == 0, t; has(t, "Release with the flag")

    w = case("goes on after a step that failed", **{"publish fails": 1}); code, t = go(w, *YES); assert code == 1; has(t, "STOPPED at: The release", "Already online: The code", "Revert on pull request 7")
    code, t = go(w, commit=False); assert code == 0 and w.online.count("POST pulls") == 1 and w.online.count("website") == 1, t

    w = case("the results server, when its code changed", files={"tools/report-relay/worker.js": "2"}); code, t = go(w, *YES); assert code == 0 and w.online.count("results server") == 1, t; has(t, "260 results kept", "way back, results server")

    w = case("nobody's work on public main is undone"); git(w.pub, "checkout", "-q", "main"); put(w.pub, {"docs/new.md": "somebody's"}); git(w.pub, "add", "."); git(w.pub, "commit", "-qm", "x"); git(w.pub, "checkout", "-q", "--detach")
    code, t = go(w, *YES); assert code == 1 and not [o for o in w.online if "pulls" in o]; has(t, "docs/new.md was changed on public GitHub")

    w = case("an update that loses something is said", **{"update loses": 1}); code, t = go(w, *YES); assert code == 1; has(t, "STOPPED at: The Update button", "changed or removed 1", "Already online")

    w = case("a trailer that is not really on the website is said", **{"no film": 1}); code, t = go(w, *YES); assert code == 1; has(t, "STOPPED at: The website", "trailer.mp4 is not on the website")

    w = case("a changed download is never published"); go(w); z = w.home / "release-1.1.0/Leonida-Test-Lab-1.1.0.zip"; z.write_bytes(z.read_bytes() + b"x"); code, t = go(w, *YES, commit=False)
    assert code == 0 and w.releases[-1]["assets"][0]["digest"][7:] == hashlib.sha256(w.zips["1.1.0"][0]).hexdigest() and w.asked.count("builds") <= 2, t

    w = case("what stays private is not published", files={"tools/release/stays-private.txt": "# ours\ntools/ours/\n", "tools/ours/a.txt": "Bob the tester\n", "tools/theirs.txt": "x"}); code, t = go(w, *YES)
    there = git(w.pub, "ls-tree", "-r", "--name-only", "main"); assert code == 0 and "tools/theirs.txt" in there and "tools/ours" not in there, t

    w = case("packed in the cloud, without GitHub's machines"); f = w.home / "joined"; f.mkdir(parents=True); (f / "commit.txt").write_text(w.commit)
    for n, b in zip(("Leonida-Test-Lab-1.1.0.zip", "leonida-test-lab-1.1.0-linux-x64.tar.gz"), w.zips["1.1.0"]): (f / n).write_bytes(b)
    code, t = go(w, "--packed", str(f)); assert code == 1; has(t, "the Windows checks have not passed")
    (f / "windows-checks.txt").write_text("x\nFAILED: y\n"); has(go(w)[1], "the Windows checks have not passed")
    (f / "windows-checks.txt").write_text("\ufeffx\nALL GOOD\n", encoding="utf-8"); code, t = go(w); has(t, "READY"); assert not [a for a in w.asked if "pack" in a] and not w.online
    w = case("packed from another commit"); (f / "commit.txt").write_text("0" * 40); code, t = go(w, "--packed", str(f)); has(t, "packed from another commit")

    w = case("another commit starts all over"); go(w); put(w.priv, {"b.txt": "b"}); git(w.priv, "add", "."); git(w.priv, "commit", "-qm", "3"); w.commit = git(w.priv, "rev-parse", "HEAD"); go(w); assert len([a for a in w.asked if "pack" in a]) == 2, w.asked
    print("ok")


if __name__ == "__main__": test()
