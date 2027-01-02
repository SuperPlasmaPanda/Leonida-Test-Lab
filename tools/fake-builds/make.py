#!/usr/bin/env python3
"""Makes stand-ins for GTA VI builds from their fact sheets (tools/build-sheets). They behave at the start like the real build: what they refuse,
ignore and cap, and which shaders they make again. They hold no part of a build or of the game.

  python3 make.py OUT [enginehook ...]     every sheet's build, or only these, into OUT/<build>/, laid out as a player has it
  python3 make.py OUT --windows ...        Windows programs, made on Linux (x86_64-w64-mingw32-gcc)
  python3 make.py test                     checks the stand-ins themselves

Needs gcc (GitHub's Linux and Windows PCs have it). OUT/builds.json says what is where:
  folder    what a person adds to the Lab          program   the one the Lab has to start
  starts    the program to start in its place: only on Linux, for a build that is a Windows program by nature. Give it FAKE_SELF=<program>
  launcher  the folder its own launcher uses (a build that has one here): 120 picked there and every shader finished
LTL_FAKES=<such a folder>: takes a copy of that one, made on another PC with --windows, and needs no gcc.
For the cloud and test PCs, not for a person's: like the real ones, they write into %LOCALAPPDATA% when nobody names a folder."""
import json, os, pathlib, shutil, struct, subprocess, sys, tempfile

here = pathlib.Path(__file__).resolve().parent; SHEETS = here.parent / "build-sheets"
ROOM = 1 << 20   # (a smaller program is no game to the Lab)


def c(text): return '"' + "".join(ch if 32 <= ord(ch) < 127 and ch not in '"\\?' else "".join("\\%03o" % b for b in ch.encode()) for ch in text) + '"'


def words_of(sheet):
    """What stands in the real program's text and the Lab looks for: its settings' names, the words of its refusals, and the like."""
    said = sheet.get("program", sheet); file = sheet["facts"]["cap"]["is"].get("file") or {}
    return said["variables"].split() + [w for w, there in said["words"].items() if there] + [r["says"] for r in sheet["facts"]["refuses"]["is"]] + [w for w in [file.get("at", "").split("/")[-1], file.get("key", ""), *file.get("words", {}), *file.get("also", [])] if w and "program" not in sheet]


def header(sheet):
    f = {k: v.get("is", {}) for k, v in sheet["facts"].items()}; cap, start, shaders, first = f["cap"], f["start"], f["shaders"], f["questions"]; file = cap.get("file") or {}
    pairs = lambda d: "".join("{%s,%d}," % (c(k), v) for k, v in (d or {}).items()) + "{0,0}"
    text = b"\0".join(w.encode() for w in words_of(sheet) + ["VirtualAlloc2", "MapViewOfFile3", "--execute", "run <game>"]) if start["kind"] == "run" else b"\0".join(w.encode() for w in words_of(sheet) + ["VirtualAlloc2"]) if start["kind"] == "game" else b" "
    text = b"\0" + text + b"\0"
    lines = [f'#define {n} {v}' for n, v in {
        "BUILD": c(sheet["name"]), "VERSION": c(sheet["version"]), "PREFIX": c(sheet["prefix"]), "RUN": int(start["kind"] == "run"), "GAME_ALONE": int(start["kind"] == "game"), "GAME_ALONE_USAGE": c(start.get("usage", "")), "SAVES_IN": c(f["saves"].get("in", "7952987A")), "SOUNDS": c(first.get("sounds", "")), "FILE_ONLY": int(bool(file.get("only"))),
        "HOME_VARIABLE": c(f["data_home"].get("variable", "")), "HOME_ELSE": c(f["data_home"].get("else", "{beside}")),
        "DATA_VARIABLE": c(f["saves"].get("variable", "")), "DATA_ELSE": c(f["saves"]["else"]), "CACHE_VARIABLE": c(shaders["variable"]), "CACHE_ELSE": c(shaders["else"]),
        "CAP_DEFAULT": cap["default"], "CAP_VARIABLE": c(cap.get("variable") or ""), "CAP_LEAST": cap["numbers"][0], "CAP_MOST": cap["numbers"][1], "CAP_ELSE": cap.get("others", 0), "CAP_IGNORED": c(cap.get("ignored", "%s=%s not used")),
        "SCREEN_VARIABLE": c((cap.get("screen") or {}).get("variable", "")), "SCREEN_HOLDS": (cap.get("screen") or {}).get("holds", 0), "CAP_CEILING": cap.get("ceiling", 0), "CAP_FILE": c(file.get("at", "")), "CAP_FILE_VARIABLE": c(file.get("variable", "")), "CAP_KEY": c(file.get("key", "")),
        "SHADERS": shaders["count"], "SHADER_DIR": c(shaders["in"]), "SHADER_FILE": c(shaders.get("file", "finished.bin")), "WARM_UP": c(shaders.get("warm_up", "")),
        "ASKS_FIRST": c(first.get("window_unless", "")), "ASKS_ADMIN": c(first.get("admin_unless", ""))}.items()]
    lines += ["struct word { const char *text; int is; }; struct option { const char *name; int value, hidden; }; struct refusal { const char *variable; int code; const char *says; };",
              "static const struct word CAP_WORDS[] = {%s}, FILE_WORDS[] = {%s};" % (pairs(cap.get("words")), pairs(file.get("words"))),
              "static const int CAP_ONLY[] = {%s};" % ",".join(map(str, cap.get("only", []) + [0])),
              "#define PACK_VARIABLE %s" % c(start.get("pack", "")),
              "static const struct option OPTIONS[] = {%s{0,0,0}};" % "".join("{%s,%d,%d}," % (c(n), o["value"], o.get("hidden", False)) for n, o in start.get("options", {}).items()),
              "static const struct refusal REFUSES[] = {%s{0,0,0}};" % "".join("{%s,%d,%s}," % (c(r["variable"]), r["code"], c(r["says"])) for r in f["refuses"]),
              "__attribute__((used)) const char fake_words[%d] = {%s};" % (max(ROOM, len(text)), ",".join(map(str, text)))]
    return "\n".join(lines) + "\n"


def compiled(sheet, out, windows):
    """The stand-in as a program for this system, or for Windows."""
    with tempfile.TemporaryDirectory() as t:
        (pathlib.Path(t) / "sheet.h").write_text(header(sheet), encoding="ascii"); out.parent.mkdir(parents=True, exist_ok=True)
        cc = "x86_64-w64-mingw32-gcc" if windows and os.name != "nt" else "gcc"
        subprocess.run([cc, "-O1", "-s", "-Wall", "-Werror", "-Wno-unused", "-Wno-misleading-indentation", "-Wno-format-truncation", "-I", t, str(here / "fake.c"), "-o", str(out)] + (["-static", "-luser32", "-lgdi32"] if windows else ["-lrt"]), check=True)


def own_section(program, library):
    """The mark the Lab knows a game program of the Hustler family by: a section .pcdata that begins with HUSTLER and names the library."""
    b = bytearray(program.read_bytes()); pe, = struct.unpack_from("<I", b, 60); count, = struct.unpack_from("<H", b, pe + 6); opt, = struct.unpack_from("<H", b, pe + 20)
    table = pe + 24 + opt; at = table + 40 * count; file_align, = struct.unpack_from("<I", b, pe + 24 + 36); align, = struct.unpack_from("<I", b, pe + 24 + 32); size, = struct.unpack_from("<I", b, pe + 24 + 56); heads, = struct.unpack_from("<I", b, pe + 24 + 60)
    assert at + 40 <= heads and not any(b[at:at + 40]), "no room for one more section"
    body = (b"HUSTLER2\0\0" + library.encode() + b"\0").ljust(file_align, b"\0"); b += b"\0" * (-len(b) % file_align); where = len(b); b += body
    struct.pack_into("<8sIIIIIIHHI", b, at, b".pcdata", len(body), size, len(body), where, 0, 0, 0, 0, 0x40000040)
    struct.pack_into("<H", b, pe + 6, count + 1); struct.pack_into("<I", b, pe + 24 + 56, (size + len(body) + align - 1) // align * align); program.write_bytes(b)


def small_program():
    """A Windows program of headers only, where none can be compiled: the Lab reads it, nothing starts it."""
    b = bytearray(1024); b[0:2] = b"MZ"; struct.pack_into("<I", b, 60, 128); struct.pack_into("<IHHIIIHH", b, 128, 0x4550, 0x8664, 0, 0, 0, 0, 240, 0x22)
    struct.pack_into("<H", b, 152, 0x20B); struct.pack_into("<II", b, 152 + 32, 4096, 512); struct.pack_into("<II", b, 152 + 56, 185020416, 1024); return bytes(b)


def build(sheet, out, windows):
    lay = sheet["download"]; top = out / sheet["key"]; shutil.rmtree(top, ignore_errors=True); folder = top / lay["folder"]; own = sheet["facts"]["start"]["is"]["kind"] == "own"
    ending = ".exe" if windows or own else ""; program = folder / (lay["program"] + ending); note = {"key": sheet["key"], "version": sheet["version"], "folder": str(folder), "program": str(program), "ceiling": sheet["facts"]["cap"]["is"].get("ceiling", 0), "kind": sheet["facts"]["start"]["is"]["kind"]}
    if not own: compiled(sheet, program, windows); return note
    library = lay["library"]; blob = b"MZ\0" + b"\0".join(w.encode() for w in words_of(sheet)) + b"\0"

    def game(at):
        at.parent.mkdir(parents=True, exist_ok=True)
        if windows: compiled(sheet, at, True)
        else: at.write_bytes(small_program())
        own_section(at, library); (at.parent / library).write_bytes(blob)
        for part in lay.get("parts", []): (at.parent / part).parent.mkdir(parents=True, exist_ok=True); (at.parent / part).write_bytes(b"x")
    if not windows: note["starts"] = str(top / "stand-in"); compiled(sheet, top / "stand-in", False)
    for name, text in lay.get("others", {}).items(): p = folder / name; p.parent.mkdir(parents=True, exist_ok=True); p.write_bytes(b"\0".join(w.encode() for w in text) + b"\0")
    if "launcher" not in lay: game(program); return note
    # (its launcher made the program from the game, picked 120 and finished every shader)
    mine = top / "launcher"; made = mine / "cache/native/0fake" / (lay["made"] + ".exe"); game(made); shutil.copy(made.parent / library, folder / lay["library_at"])
    (made.parent.parent / "current").write_text("0fake\n"); ini = mine / "data/7952987A/settings.ini"; ini.parent.mkdir(parents=True); ini.write_text("; Frames a second. LARP_FRAME_RATE wins over it.\nframe_rate = 120\n")
    pc = mine / "cache/native/cache" / sheet["facts"]["shaders"]["is"]["in"].replace("{cache}/", ""); pc.mkdir(parents=True); shaders = sheet["facts"]["shaders"]["is"]
    (pc / shaders["file"]).write_bytes(b"\0" * 16 * shaders["count"]); (pc / "collected.txt").write_bytes(b"")
    return note | {"program": str(made), "launcher": str(mine), "tool": str(folder / lay["tool"])}


def start(note, args, env, seconds=0.1):
    """One start, as (exit code, what it said, its line of the report)."""
    program = note.get("starts", note["program"]); clean = {k: v for k, v in os.environ.items() if "_" not in k or k.startswith(("LD_", "WINE"))}
    r = subprocess.run((["wine"] if program.endswith(".exe") and os.name != "nt" else []) + [program, *args], env=clean | env | {"FAKE_SELF": note["program"], "FAKE_SECONDS": str(seconds)}, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, timeout=120)
    report = pathlib.Path(note["program"]).parent / "fake-report.json"; return r.returncode, r.stdout, json.loads(report.read_text(encoding="utf-8"))[-1] if report.exists() else None


def sheets(names=()): return [s for f in sorted(SHEETS.glob("*.json")) for s in [json.loads(f.read_text(encoding="utf-8")) | {"key": f.stem}] if not names or f.stem in names]


def make(out, names=(), windows=os.name == "nt"):
    out = pathlib.Path(out).resolve(); ready = os.environ.get("LTL_FAKES")
    if ready:   # (made before on another PC: a test PC has no gcc)
        shutil.copytree(ready, out, dirs_exist_ok=True); was = json.loads((out / "builds.json").read_text(encoding="utf-8")); top = was[0]["folder"].split(was[0]["key"])[0]
        notes = [{k: str(out / v[len(top):].replace("/", os.sep)) if str(v).startswith(top) else v for k, v in n.items()} for n in was if not names or n["key"] in names]
    else: out.mkdir(parents=True, exist_ok=True); notes = [build(s, out, windows) for s in sheets(names)]
    for n in notes:
        if "launcher" in n: (pathlib.Path(n["folder"]) / "launcher-config.json").write_text(json.dumps({"paths": {"dataDir": n["launcher"] + os.sep + "data", "cacheDir": n["launcher"] + os.sep + "cache"}}))
    (out / "builds.json").write_text(json.dumps(notes, indent=1), encoding="utf-8"); return {n["key"]: n for n in notes}


def test():
    with tempfile.TemporaryDirectory() as t:
        t = pathlib.Path(t).resolve(); made = make(t / "out"); game = t / "game"; game.mkdir(); exe = game / "game_scarlett_master.exe"; exe.write_bytes(b""); room = {"LOCALAPPDATA": str(t / "local"), "APPDATA": str(t / "roaming"), "USERPROFILE": str(t / "person")}
        for s in sheets():
            f = {k: v.get("is", {}) for k, v in s["facts"].items()}; run = f["start"]["kind"] == "run"; n = made[s["key"]]; alone = f["start"]["kind"] == "game"; args = ["run", str(exe), "--execute"] if run else [str(exe)] if alone else []
            screen = f["cap"].get("screen"); base = room | ({screen["variable"]: "off"} if screen else {}) | {s["prefix"] + "GAME_DIR": str(game), **({f["shaders"]["variable"]: str(t / "cache" / s["key"])} if f["shaders"]["variable"] else {})}
            if f["start"].get("pack"): base[f["start"]["pack"]] = next(str(p) for p in pathlib.Path(n["folder"]).rglob("render.pack"))
            if f["questions"].get("window_unless"): k, _, v = f["questions"]["window_unless"].partition("="); base[k] = v
            go = lambda more=(), **env: start(n, args + list(more), base | env); what = s["key"] + ": "
            code, said, r = go(); assert (code, r["refused"], r["cap"]) == (0, None, f["cap"]["default"]), what + said; assert r["shaders_made"] == f["shaders"]["count"], what + said
            assert go()[2]["shaders_made"] == 0, what + "the same shaders are made again"
            if f["cap"].get("variable"):
                v = f["cap"]["variable"]; cap = lambda text: go(**{v: text})[2]; most = f["cap"].get("ceiling", 1000)
                assert cap("40")["cap"] == 40 and cap("90")["cap"] == min(90, most), what + "90"; bad = cap("nonsense"); assert bad["ignored"] and bad["cap"] == f["cap"]["default"], what + str(bad)
                assert cap("1000")["cap"] == (f["cap"]["others"] if f["cap"].get("only") else most), what + "1000"
                for word, is_ in f["cap"].get("words", {}).items(): assert cap(word)["cap"] == min(is_, most), what + word
            if screen: assert go(**{screen["variable"]: "on", f["cap"]["variable"]: "1000"})[2]["cap"] == screen["holds"], what + "its screen's cap"
            for no in f["refuses"]: code, said, r = go(**{no["variable"]: "x"}); assert code == no["code"] and r["refused"] == no["says"], what + said
            if alone:
                code, said, r = start(n, [], base); assert code == 1 and r["refused"] == f["start"]["usage"], what + said
                r = go()[2]; assert r["own_save"] and not r["sounds_made"] and r["data_dir"].startswith(str(t / "person")), what + str(r)   # (not its first start; LOCALAPPDATA changes nothing)
                p = pathlib.Path(r["data_dir"]) / "settings.ini"
                for given, held in (("120", 120), ("1000", f["cap"]["default"]), ("off", f["cap"]["default"])): p.write_text(f"{file_key} = {given}\n" if (file_key := f["cap"]["file"]["key"]) else ""); assert go()[2]["cap"] == held, what + given
            if run:
                code, said, r = go(["--console", "series-x"]); knows = "--console" in f["start"]["options"]; assert (code == 0) == knows and (knows or "unexpected argument '--console' found" in said and code == 2), what + said
            if (file := f["cap"].get("file")) and file.get("variable"):
                p = t / "settings"; p.write_text('{ "%s": 75 }' % file["key"]); assert go(**{file["variable"]: str(p)})[2]["cap"] == 75, what + "its settings file"
        print("ok: " + ", ".join(made))


if __name__ == "__main__":
    a = [x for x in sys.argv[1:] if x != "--windows"]
    if not a: sys.exit(__doc__)
    if a == ["test"]: test()
    else: print(json.dumps(make(a[0], a[1:], "--windows" in sys.argv or os.name == "nt"), indent=1))
