#!/usr/bin/env python3
"""Fact sheets of GTA VI builds: what each accepts, refuses and caps at its start, one .json a build (README.md). This reads a build's
public source code, compares it with the sheet and says what changed. It only reads: nothing of a build is ever started.

  python3 read.py                      every sheet in short
  python3 read.py KEY SOURCE [--version V]   the source of a new version (a folder) against the sheet. Exit code 1: something to look at
  python3 read.py KEY --tag TAG        the same, fetched from the maker's page
  ... --fill                           also writes what can be read by itself into the sheet: start options, setting names, words, the version
                                       (the facts themselves are changed by hand, after looking)
  python3 read.py KEY --program FILE   what stands in the downloaded program itself (its game library, for a build that has one): the Lab goes by
                                       that, and a program that carries another one packed inside says less than its source. Read, never started
  python3 read.py test                 checks this script and that every sheet is whole"""
import difflib, json, pathlib, re, subprocess, sys, tempfile

here = pathlib.Path(__file__).resolve().parent
FACTS = ("start", "refuses", "cap", "shaders", "saves", "data_home", "launcher", "questions")   # (every sheet has these; more are welcome)
FROM = ("source", "run", "guess")
# What the Lab looks for in a program's text (ExeWords, Engine, Community, SetUp): a build that gains or loses one is treated differently.
WORDS = ("unlimited", "can be; the file counts", "render.pack", "created.bin", "uw-options.ini", "is no longer read", "Arguments for the title, after `--`", "WebView2", "tauri", "egui", "native-later")
START_VARIABLES = r"GAME_DIR|DATA_DIR|CACHE_DIR|HOME|FRAME_RATE\w*|VSYNC|FRAME_PACING|GRAPHICS_FILE|CONSOLE|SKIP\w*|DRIVER_ROOM|PC_RENDER_(PREPARE|COMPILE)|\w*(FPS|CAP)|UPDATE_CHECK|MOTION_BLUR|LOG\w*|ENGINE"


def squeezed(text): return re.sub(r"\s+", " ", text)


class Source:
    def __init__(self, top, code):
        self.top = pathlib.Path(top); roots = [self.top / c for c in code or ["."]]; self.gone = [str(r) for r in roots if not r.is_dir()]
        self.files = {}
        for r in roots:
            for f in sorted(r.rglob("*")) if r.is_dir() else []:
                if f.suffix == ".patch" and f.is_file() and not f.is_symlink(): self.files[f.relative_to(self.top).as_posix()] = None; continue   # (Suspect Native is only that: another build's source, changed)
                if f.suffix in (".rs", ".toml", ".cmd", ".ps1", ".ts", ".tsx", ".json", ".md", ".py", ".cs", ".kt") and f.is_file() and not f.is_symlink() and "target" not in f.parts and f.stat().st_size < 4 << 20: self.files[f.relative_to(self.top).as_posix()] = None

    def text(self, name):
        if self.files.get(name) is None:
            f = self.top / name; self.files[name] = f.read_text(encoding="utf-8", errors="replace") if f.is_file() and f.resolve().is_relative_to(self.top.resolve()) else ""
        return self.files[name]

    def rust(self): return [n for n in self.files if n.endswith(".rs") and not re.search(r"(^|[/_])tests?([/_.]|$)", n)]

    def variables(self, prefix): return sorted({v for n in self.rust() + [n for n in self.files if n.endswith(".patch")] for v in re.findall(r"(?<![A-Z0-9_])" + prefix + r"[A-Z0-9_]*[A-Z0-9](?![A-Z0-9_])", self.text(n))})

    def words(self):   # (in its texts and its menus' translations, not in what the maker wrote beside the code: only those are in the program)
        said = "\n".join(s for n in self.rust() for s in re.findall(r'"((?:[^"\\]|\\.)*)"', re.sub(r"(?m)^\s*//.*$", "", self.text(n)), re.S)) + "\n".join(self.text(n) for n in self.files if n.endswith(".json") and "locale" in n); return {w: w in said for w in WORDS}

    def options(self):
        """The options of `run`, from the clap code: {"--console": {"value": true}, ...}; None: it has no such command."""
        for n in self.rust():
            t = self.text(n); m = re.search(r"\n +Run \{", t)
            if not m or "Subcommand" not in t: continue
            body, more = block(t, m.end() - 1), []
            for part in re.findall(r"#\[command\(flatten\)\][^\n]*\n\s*(?:pub )?\w+: ([\w:]+)", body):
                s = re.search(r"\bstruct " + part.split("::")[-1] + r" \{", t); more += [block(t, s.end() - 1)] if s else []
            got = {}
            for b in more + [body]:
                b = re.sub(r"(?m)^\s*//[^\n]*\n", "", b)
                for args, name, kind in re.findall(r"((?:\s*#\[(?:[^\]\"]|\"(?:[^\"\\]|\\.)*\")*\])+)\s*(?:pub )?(\w+): ([^\n]+?),?\n", b):
                    if not re.search(r"\blong\b", re.sub(r'"(?:[^"\\]|\\.)*"', '""', args)): continue
                    said = re.search(r'\blong = "([\w-]+)"', args); o = {"value": not kind.startswith("bool")}
                    if re.search(r"hide = true", args): o["hidden"] = True
                    got["--" + (said[1] if said else name.replace("_", "-"))] = o
            return got
        return None

    def find(self, file, text):
        """Where a proof stands now: (file, None), or (None, the nearest line of its old file)."""
        want = squeezed(text)
        if want in squeezed(self.text(file)): return file, None
        for n in self.files:
            if want in squeezed(self.text(n)): return n, None
        near = difflib.get_close_matches(want, [squeezed(l).strip() for l in self.text(file).splitlines()], 1, 0.5)
        return None, near[0] if near else ""


def block(text, at):
    depth = 0
    for i in range(at, len(text)):
        depth += {"{": 1, "}": -1}.get(text[i], 0)
        if depth == 0: return text[at + 1:i]
    return ""


def load(key): return json.loads((here / f"{key}.json").read_text(encoding="utf-8"))


def write(key, sheet):
    text = json.dumps(sheet, indent=1, ensure_ascii=False)
    text = re.sub(r"\[\n\s+(\"(?:[^\"\\]|\\.)*\"|\d+)((?:,\n\s+(?:\"(?:[^\"\\]|\\.)*\"|\d+))*)\n\s+\]", lambda m: "[" + re.sub(r",\n\s+", ", ", m[1] + m[2]) + "]", text)
    (here / f"{key}.json").write_text(text + "\n", encoding="utf-8")


def compare(sheet, source):
    """What to look at, and what is only new, as lines."""
    look, new = [f"a folder of its code is gone: {g}" for g in source.gone], []
    for name, fact in sheet["facts"].items():
        for file, text in fact.get("proof", []):
            now, near = source.find(file, text)
            if now is None: look.append(f"{name}: the code behind this changed. The sheet says: {fact['says']}\n      was: {squeezed(text)}  ({file})" + (f"\n      now: {near}" if near else "\n      now: gone"))
            elif now != file: new.append(f"{name}: the code moved to {now}")
    if sheet["facts"]["start"]["is"]["kind"] == "run" and not sheet.get("patches"):
        was, now = sheet["facts"]["start"]["is"].get("options", {}), source.options() or {}
        if not now: look.append("start: it has no `run` command any more")
        look += [f"start: `run` no longer knows {o}" for o in was if o not in now] + [f"start: {o} changed: {was[o]} -> {now[o]}" for o in was if o in now and was[o] != now[o]]
        new += [f"start: `run` has a new option {o}" for o in now if o not in was]
    was, now = set(sheet["variables"].split()), set(source.variables(sheet["prefix"])); at_start = re.compile("^" + sheet["prefix"] + "(" + START_VARIABLES + ")$")
    for v in sorted(was ^ now, key=lambda v: (not at_start.match(v), v)): (look if at_start.match(v) else new).append(f"setting {'new' if v in now else 'gone'}: {v}")
    look += [f"a word the Lab goes by is {'new' if there else 'gone'}: \"{w}\"" for w, there in source.words().items() if there != sheet["words"].get(w) and not sheet.get("patches")]
    return look, new


def fill(sheet, source, version):
    if version: sheet["version"] = version
    if sheet["facts"]["start"]["is"]["kind"] == "run" and not sheet.get("patches"): sheet["facts"]["start"]["is"]["options"] = source.options()
    if sheet.get("patches"): return sheet   # (its source is only changes to another build: words and settings are copied by hand)
    sheet["words"] = source.words(); sheet["variables"] = " ".join(source.variables(sheet["prefix"])); return sheet


def in_program(sheet, file):
    """The words and setting names in the program as people have it."""
    b = pathlib.Path(file).read_bytes(); names = re.findall(rb"(?<![A-Z0-9_])" + sheet["prefix"].encode() + rb"[A-Z0-9_]*[A-Z0-9]", b)
    return {"words": {w: w.encode() in b for w in WORDS}, "variables": " ".join(sorted({n.decode() for n in names}))}


def whole(key, sheet):
    wrong = [f"{key}: no {k}" for k in ("name", "version", "page", "prefix", "code", "download", "words", "variables") if k not in sheet] + [f"{key}: no fact {f}" for f in FACTS if f not in sheet["facts"]]
    for n, f in sheet["facts"].items():
        if f.get("from") not in FROM or not f.get("says"): wrong.append(f"{key}: {n}: says and from (source, run or guess) are needed")
        if f.get("from") == "source" and not f.get("proof"): wrong.append(f"{key}: {n}: from source, but no proof")
    return wrong


def keys(): return sorted(f.stem for f in here.glob("*.json"))


def test():
    with tempfile.TemporaryDirectory() as t:
        main = pathlib.Path(t) / "apps/x/src/main.rs"; main.parent.mkdir(parents=True)
        code = '#[derive(Subcommand)]\nenum C {\n    Run {\n        #[command(flatten)]\n        launch: Launch,\n        // --console was dropped\n        #[arg(long, hide = true)]\n        execute: bool,\n        #[arg(help = "a [b] long")]\n        #[arg(last = true)]\n        title_args: Vec<String>,\n    },\n}\nstruct Launch {\n    exe: PathBuf,\n    #[arg(long, value_enum)]\n    console: Option<C>,\n    #[arg(long = "card")]\n    card_budget: u64,\n}\nconst A: &str = "NEWG_FRAME_RATE"; // NEWG_OTHER\nlet cap =\n   60;\n'
        main.write_text(code); s = Source(t, None)
        assert s.options() == {"--console": {"value": True}, "--card": {"value": True}, "--execute": {"value": False, "hidden": True}}, s.options()
        sheet = {"prefix": "NEWG_", "facts": {"start": {"is": {"kind": "run"}}, "cap": {"says": "60", "proof": [["apps/x/src/main.rs", "let cap = 60;"]]}}, "words": {}}; fill(sheet, s, "1"); assert sheet["variables"] == "NEWG_FRAME_RATE NEWG_OTHER"
        assert compare(sheet, s) == ([], []); main.write_text(code.replace("60", "30").replace("NEWG_FRAME_RATE", "NEWG_OLD").replace("#[arg(long, value_enum)]\n", "").replace("&str =", "&str = \"unlimited\";"))
        look, new = compare(sheet, Source(t, None)); assert [l.split(":")[0] for l in look] == ["cap", "start", "setting gone", "a word the Lab goes by is new"] and "now: 30;" not in look[0] and new == ["setting new: NEWG_OLD"], (look, new)
    wrong = [w for k in keys() for w in whole(k, load(k))]; assert not wrong, "\n".join(wrong); print(f"ok: {len(keys())} sheets")


def main(a):
    def take(name): i = a.index(name); v = a[i + 1]; del a[i:i + 2]; return v
    if not a:
        for k in keys(): s = load(k); print(f"{s['name']} {s['version']}"); [print(f"  {n}: {f['says']}" + ("" if f["from"] == "source" else f" ({f['from']})")) for n, f in s["facts"].items()]
        return 0
    if a == ["test"]: return test()
    program = take("--program") if "--program" in a else None; tag = take("--tag") if "--tag" in a else None; version = take("--version") if "--version" in a else tag; filling = "--fill" in a and not a.remove("--fill"); key = a[0]; sheet = load(key)
    if program:
        was, now = sheet.get("program"), in_program(sheet, program); sheet["program"] = now; write(key, sheet)
        for w, there in now["words"].items():
            if was and was["words"].get(w) != there: print(f"  LOOK  a word the Lab goes by is {'new' if there else 'gone'} in the program: \"{w}\"")
            elif there != sheet["words"].get(w): print(f"  note  \"{w}\" stands in the {'program' if there else 'source'} only")
        return 0
    with tempfile.TemporaryDirectory() as t:
        top = a[1] if len(a) > 1 else t
        if tag: subprocess.run(["git", "-c", "core.symlinks=false", "-c", "advice.detachedHead=false", "clone", "-q", "--depth", "1", "--branch", tag, "--", sheet["source"], t], check=True)
        elif len(a) < 2: sys.exit(__doc__)
        sheet.setdefault("variables", ""); sheet.setdefault("words", {}); source = Source(top, sheet["code"]); look, new = compare(sheet, source)
        print(f"{sheet['name']}: sheet for {sheet['version']}, read {version or top}")
        for l in look: print("  LOOK  " + l)
        for l in new[:60]: print("  new   " + l)
        if len(new) > 60: print(f"  new   and {len(new) - 60} more")
        if not look: print("  every fact on the sheet still stands in the code")
        if filling: write(key, fill(sheet, source, version))
    return int(bool(look))


if __name__ == "__main__": sys.exit(main(sys.argv[1:]))
