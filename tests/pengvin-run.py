#!/usr/bin/env python3
"""Runs tools/pengvin/pengvin-run beside a stand-in for PengVIn: the settings file it writes is read as PengVIn reads it. No game needed.

  python3 tests/pengvin-run.py
"""
import json, os, pathlib, shutil, subprocess, sys, tempfile, tomllib

SCRIPT = pathlib.Path(__file__).resolve().parent.parent / "tools/pengvin/pengvin-run"
bad = []


def run(folder, *args, driver=True, **env):
    """What the script said, its end, and the settings file; the stand-in writes down how it was started."""
    folder.mkdir(parents=True)
    shutil.copy(SCRIPT, folder)
    (folder / "pengvin").write_text('#!/bin/sh\necho "started: $*, preloaded: $LD_PRELOAD"\n')
    (folder / "pengvin").chmod(0o755)
    icd = folder / "data/PengVIn/deps/nvk-inst/share/vulkan/icd.d/nouveau_icd.x86_64.json"
    if driver:
        icd.parent.mkdir(parents=True)
        icd.write_text(json.dumps({"ICD": {"library_path": "/elsewhere/libvulkan_nouveau.so"}}))
    game = folder / "the game"
    game.mkdir()
    clean = {k: v for k, v in os.environ.items() if not k.startswith(("PENGVIN_", "XDG_", "LTL_", "VK_")) and k != "LOCALAPPDATA"}
    p = subprocess.run([sys.executable, folder / "pengvin-run", *args, "--game", game], env=clean | env, capture_output=True, text=True)
    file = folder / "config/PengVIn/config.toml"
    try:
        said = tomllib.loads(file.read_text(encoding="utf-8")) if file.exists() else None
    except (tomllib.TOMLDecodeError, UnicodeDecodeError) as e:
        said = f"not readable: {e}"
    return p.stdout + p.stderr, p.returncode, said, game, icd


def must(so, what):
    if not so:
        bad.append(what)


with tempfile.TemporaryDirectory() as tmp:
    tmp = pathlib.Path(tmp).resolve()
    for name in ("plain", 'with spaces, "quotes" and ümläut', "a picture \U0001F427 in its name"):
        out, code, said, game, icd = run(tmp / name, PENGVIN_RESOLUTION="1920x1080", PENGVIN_VSYNC="off", VK_INSTANCE_LAYERS="VK_LAYER_LTL_timer", PENGVIN_SET="display.vignette=false; title.menu=2")
        must(code == 0 and "started: run --profile default" in out, f"{name}: not started: {out[-300:]}")
        must(isinstance(said, dict) and said["game"] == str(game) and said["display"]["output"] == "1920x1080" and said["display"]["vsync"] is False
             and said["display"]["vignette"] is False and said["title"]["menu"] == 2 and said["driver"]["env"]["VK_INSTANCE_LAYERS"] == "VK_LAYER_LTL_timer", f"{name}: its settings: {said}")
        must(json.loads(icd.read_text())["ICD"]["library_path"].startswith(str(tmp / name)), f"{name}: the driver is looked for elsewhere")
    # (without PengVIn's own driver, as with another card's or before it was fetched: PengVIn itself is asked)
    out, code, said, *_ = run(tmp / "no driver", driver=False, PENGVIN_DRIVER="system")
    must(code == 0 and "started: run" in out and said and said["driver"]["vulkan"] == "system", f"without its own driver: {out[-300:]}")
    out, code, *_ = run(tmp / "wrong", PENGVIN_SET="display.vignette")
    must(code and "PENGVIN_SET" in out and "Traceback" not in out, f"a setting without a value: {out[-300:]}")

print("\n".join(["WRONG:", *bad]) if bad else "OK: pengvin-run")
sys.exit(bool(bad))
