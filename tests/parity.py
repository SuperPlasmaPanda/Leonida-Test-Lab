#!/usr/bin/env python3
"""Checks docs/linux-parity.md: counts its rows, and names every agent command, queue key and analysis part in the code
that has no row there. Exit code 1 when something is missing."""
import pathlib, re, sys

root = pathlib.Path(__file__).resolve().parent.parent
doc = root / "docs/linux-parity.md"
text = doc.read_text(encoding="utf-8")
core = {f.name: f.read_text(encoding="utf-8", errors="replace") for f in (root / "src/Ltl.Core").glob("*.cs")}

rows = [[c.strip() for c in line.strip("| ").split(" | ")] for line in text.splitlines() if line.startswith("| ") and not line.startswith("| Feature")]
status = {"done": 0, "in progress": 0, "not started": 0, "not counted": 0}   # (not counted: no hardware to test on, on either system)
other = 0
for row in rows:
    words = [c for c in row if re.fullmatch(r"(done|in progress|not started|not counted)( · not 1:1)?", c)]
    if len(words) != 1:
        sys.exit(f"no single status in the row: {' | '.join(row)}")
    status[words[0].split(" · ")[0]] += 1
    other += "not 1:1" in words[0]

commands = {m for name, code in core.items() if name.startswith("Agent") for m in re.findall(r'(?<!\.)\bAdd\("([a-z_]+)"', code)}
keys = set(re.findall(r'\bnew\("([A-Z_0-9]+)"', core["QueueKeys.cs"]))
parts = {m for name, code in core.items() if name.startswith("Analysis") for m in re.findall(r'(?<![.\w])Add\("([^"{|]{4,90})"', code)}
icons = {f"{int(c, 16):04X}" for c in re.findall(r"0x([0-9A-F]{4})", (root / "src/Ltl.App.Avalonia/Fonts/make-fonts.py").read_text(encoding="utf-8").split("ICONS = {")[1])}
shown = {}   # (the icons the window shows, as the letter itself, \\uE76F or &#xE76F;)
for f in [*(root / "src/Ltl.App.Wpf/Ui").glob("*.cs"), *(root / "src/Ltl.App.Wpf/Ui").glob("*.xaml")]:
    code = f.read_text(encoding="utf-8", errors="replace")
    for c in [f"{ord(c):04X}" for c in re.findall("[\ue000-\uf8ff]", code)] + [c.upper() for c in re.findall(r"(?:&#x|\\u)([eEfF][0-9a-fA-F]{3})\b", code)]:
        if 0xE000 <= int(c, 16) <= 0xF8FF: shown[c] = f.name
words = set(re.findall(r"[A-Z][A-Z_0-9]+", text))
for what, found in {"agent commands": commands, "queue keys": keys, "analysis parts": parts}.items():
    if not found: sys.exit(f"no {what} found in the code: this script looks for them the wrong way")
tools = (root / "AGENTS.md").read_text(encoding="utf-8")
told = {t for row in re.findall(r"(?m)^\| ((?:`[a-z_]+`(?:, )?)+) \|", tools.split("## The tools")[1].split("\n## ")[0]) for t in re.findall(r"`([a-z_]+)`", row)}
missing = [f"agent command {c}: not in AGENTS.md's table" for c in sorted(commands - told)] + [f"tool {c}: in AGENTS.md's table, not in the code" for c in sorted(told - commands)]
missing += [f"agent command {c}" for c in sorted(commands) if f"`{c}`" not in text]
missing += [f"queue key {k}" for k in sorted(keys) if k not in words]
missing += [f"analysis part {p}" for p in sorted(parts) if f"| {p.replace('|', '/')} |" not in text]

print(f"{len(rows)} rows: {status['done']} done, {status['in progress']} in progress, {status['not started']} not started, {status['not counted']} not counted. "
      f"{other} cannot be exactly the same.")
missing += [f"icon {c} ({f}): not in the Linux icon font (Fonts/make-fonts.py)" for c, f in sorted(shown.items()) if c not in icons]
for m in missing:
    print("missing:", m)
sys.exit(1 if missing else 0)
