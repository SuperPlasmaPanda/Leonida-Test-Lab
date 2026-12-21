#!/usr/bin/env python3
"""Checks docs/linux-parity.md: counts its rows, and names every agent command, queue key and analysis part in the code
that has no row there. --write puts the new counts into the file. Exit code 1 when something is missing."""
import pathlib, re, sys

root = pathlib.Path(__file__).resolve().parent.parent
doc = root / "docs/linux-parity.md"
text = doc.read_text()
core = {f.name: f.read_text(errors="replace") for f in (root / "src/Ltl.Core").glob("*.cs")}

rows = [[c.strip() for c in line.strip("| ").split(" | ")] for line in text.splitlines() if line.startswith("| ") and not line.startswith("| Feature")]
status = {"done": 0, "in progress": 0, "not started": 0}
other = 0
for row in rows:
    words = [c for c in row if re.fullmatch(r"(done|in progress|not started)( · not 1:1)?", c)]
    if len(words) != 1:
        sys.exit(f"no single status in the row: {' | '.join(row)}")
    status[words[0].split(" · ")[0]] += 1
    other += "not 1:1" in words[0]

commands = {m for name, code in core.items() if name.startswith("Agent") for m in re.findall(r'\bAdd\("([a-z_]+)"', code)}
known = re.search(r"Known = .*?\{(.*?)\n        \};", core["QueueCheck.cs"], re.S).group(1)
keys = set(re.findall(r'"([A-Z_0-9]+)"', re.sub(r"//.*", "", known)))
parts = {m for name, code in core.items() if name.startswith("Analysis") for m in re.findall(r'\badd\("([^"{]{4,90})"', code)}
words = set(re.findall(r"[A-Z][A-Z_0-9]+", text))
missing = [f"agent command {c}" for c in sorted(commands) if f"`{c}`" not in text]
missing += [f"queue key {k}" for k in sorted(keys) if k not in words]
missing += [f"analysis part {p}" for p in sorted(parts) if f"| {p.replace('|', '/')} |" not in text]

line = (f"**{len(rows)} rows: {status['done']} done, {status['in progress']} in progress, {status['not started']} not started. "
        f"{other} cannot be exactly the same.**")
if "--write" in sys.argv:
    text = re.sub(r"(?m)^\*\*\d+ rows: .*\*\*$", line, text)
    doc.write_text(text)
print(line.strip("*"))
for m in missing:
    print("no row:", m)
if line not in text:
    print("the counts in the file are old: run this with --write")
sys.exit(1 if missing or line not in text else 0)
