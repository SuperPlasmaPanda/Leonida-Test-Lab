#!/bin/sh
# Builds the Test Lab for Linux (needs the .NET 10 SDK: https://dotnet.microsoft.com/download) and packs its download:
#   src/bin/Lab-linux/leonida-test-lab                 the program, one file with .NET inside
#   src/bin/leonida-test-lab-<version>-linux-x64.tar.gz    what a release offers (Updates.IsOurs knows it by its end)
set -e
cd "$(dirname "$0")"
# The parts kept built in app/linux may not be older than their source: an old one ships old faults, or numbers that do not
# compare. (One just built and not committed yet is fine.)
if git rev-parse --git-dir >/dev/null 2>&1; then
    fresh() {   # the part, then what it is built from
        part=$1; shift
        [ -z "$(git status --porcelain -- "$part")" ] || return 0
        made=$(git log -1 --format=%H -- "$part")
        if [ -n "$(git status --porcelain -- "$@")$(git log --format=%H "$made..HEAD" -- "$@")" ]; then
            echo "NOT PACKED: $part is older than its source ($*). Build it again: timer/linux/build.sh"; exit 1
        fi
    }
    fresh app/linux/libltl-timer.so timer/linux/ltl-timer.c timer/linux/build.sh   # (how it is built is part of it)
    fresh app/linux/libltl-cardtimer.so timer/linux/ltl-cardtimer.cpp timer/linux/build.sh
    fresh app/linux/ltl-recorder timer/linux/ltl-recorder.c
    fresh app/linux/libltl-flight.so tools/ltl-route-bench/src tools/ltl-route-bench/linux_host.cpp tools/ltl-route-bench/build.rs tools/ltl-route-bench/Cargo.toml tools/ltl-route-bench/Cargo.lock
fi
dotnet publish src/Ltl.App.Avalonia -c Release
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/Directory.Build.props)
into=src/bin/pack-linux/leonida-test-lab
rm -rf src/bin/pack-linux; mkdir -p "$into"
cp src/bin/Lab-linux/leonida-test-lab CHANGELOG.md AGENTS.md "$into/"; cp LICENSE "$into/LICENSE.txt"
mkdir "$into/font-licenses"; cp src/Ltl.App.Avalonia/Fonts/*-LICENSE.txt "$into/font-licenses/"   # (their makers ask for it)
tar -C src/bin/pack-linux -czf "src/bin/leonida-test-lab-$version-linux-x64.tar.gz" leonida-test-lab
echo; echo "Built: src/bin/leonida-test-lab-$version-linux-x64.tar.gz"
