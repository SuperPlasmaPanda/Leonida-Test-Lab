#!/bin/sh
# trial-merge.sh <branch> ...: joins these branches of origin, one after the other, onto origin/next in a folder of its own ($TRIAL, by
# default /tmp/trial-merge), says which files clash, and runs the checks that need no Windows and no game. Nothing is pushed, and the folder
# you work in stays as it is. A branch that clashes is left out, and the next one is tried without it.
#   CHECKS=no    only the merging (seconds)
cd "$(dirname "$0")/.." || exit 1
T="${TRIAL:-/tmp/trial-merge}"; git fetch -q origin || exit 1
[ -e "$T/.git" ] || git worktree add -q --detach "$T" origin/next || exit 1
cd "$T" || exit 1; git merge --abort 2>/dev/null; git checkout -qf --detach origin/next; bad=0
# (files that are built from the others: a clash in them says nothing. The Linux flight is no longer kept in the repository, though older
# branches still bring it: it goes. The note of what the other parts were built from has to be written again)
for b in "$@"; do
    if git merge -q --no-edit "origin/$b" >/dev/null 2>&1; then echo "ok      $b"; continue; fi
    git diff --name-only --diff-filter=U | grep -qx app/linux/libltl-flight.so && git rm -qf app/linux/libltl-flight.so
    git diff --name-only --diff-filter=U | grep -qx timer/linux/built-from.txt && git checkout -q --ours -- timer/linux/built-from.txt && git add timer/linux/built-from.txt
    left=$(git diff --name-only --diff-filter=U)
    if [ -z "$left" ] && git commit -q --no-edit; then echo "ok      $b (only files built from the others clashed)"; continue; fi
    bad=1; echo "CLASH   $b:"
    for f in $left; do echo "          $f: $(git log -3 --format='%h %s' "HEAD..origin/$b" -- "$f" | cut -c1-90 | paste -sd'|')"; done
    git merge --abort 2>/dev/null || git reset -q --hard
done
[ "$CHECKS" = no ] && exit $bad
# (each check writes into a file of its own, so that those that don't need each other run side by side)
check() { n=$1; shift; L="$T.$(echo "$n" | tr -cd a-zA-Z).log"; if "$@" > "$L" 2>&1; then echo "passed  $n"; else echo "FAILED  $n"; grep -E "FAIL|WRONG|rror|missing|panicked|BEHIND" "$L" | head -8 | cut -c1-240 | sed 's/^/          /'; : > "$T.failed"; return 1; fi; }
rm -f "$T.failed"
{
    check "features' list (parity.py)" python3 tests/parity.py
    [ -f tools/ltl-route-bench/places/remake.py ] && check "route tools" python3 tools/ltl-route-bench/places/remake.py test
    command -v node >/dev/null && check "relay" node tools/report-relay/test.mjs && check "website" node tests/website.mjs
} &
{
    check "flight's Rust tests" cargo test -q --release --locked --manifest-path tools/ltl-route-bench/Cargo.toml
    check "benchmark flown without the game" python3 tests/flight-linux.py tools/ltl-route-bench/routes/benchmark-locked.txt
} &
if command -v dotnet >/dev/null; then
    # (one after the other: both build the same Core)
    check "Linux commands build" dotnet publish src/Ltl.Cli -c Release && check "the Lab's checks" src/bin/ltl/ltl selftest
    check "Windows Lab builds" dotnet build src/Ltl.App.Wpf -c Release -p:EnableWindowsTargeting=true
else echo "left out: no .NET here, so the Lab itself wasn't built"; fi
wait; [ -e "$T.failed" ] && bad=1
sh timer/linux/parts.sh check 2>/dev/null | grep BEHIND | sed 's/^/note:   /' | cut -c1-120
exit $bad
