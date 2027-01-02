#!/bin/sh
# Builds the Test Lab for Linux (needs the .NET 10 SDK, https://dotnet.microsoft.com/download, and for its camera flight Rust, https://rustup.rs, with g++) and packs its download:
#   src/bin/Lab-linux/leonida-test-lab                 the program, one file with .NET inside
#   src/bin/leonida-test-lab-<version>-linux-x64.tar.gz    what a release offers (Updates.IsOurs knows it by its end)
#   ./build-linux.sh preview [zip]   a preview for one other person: its title says so, it sends no results and brings a note (tools/preview-note.txt)
set -e
preview=; if [ "$1" = preview ]; then preview=-preview; shift; fi
cd "$(dirname "$0")"
# No download without every reported bug's test passed on this very source (tests/reported-bugs.txt).
python3 tests/reported-bugs.py passed || { echo "NOT PACKED: see the line above"; exit 1; }
# The parts kept built in app/linux may not be older than their source.
. timer/linux/parts.sh
for f in $parts; do
    grep -qx "$f $(made_of $f)" timer/linux/built-from.txt || { echo "NOT PACKED: app/linux/$f was built from another version of its source. Build it again: timer/linux/build.sh"; exit 1; }
done
sha256sum -c --quiet timer/linux/ffmpeg-built-from.txt || { echo "NOT PACKED: app/linux/ffmpeg was built by another version of timer/linux/ffmpeg.sh. Run it again"; exit 1; }
# The save every benchmark starts from: it is in no repository, only in the Windows downloads (tools/pack-windows hands it on from one to the next).
# Taken from the zip given (./build-linux.sh <Leonida-Test-Lab-3.x.zip>), else from the released 3.1.0, whose sum is known.
zip=${1:-src/bin/Leonida-Test-Lab-3.1.0.zip}
if [ -z "$1" ] && [ ! -f "$zip" ]; then mkdir -p src/bin; curl -fsSL -o "$zip.part" https://github.com/SuperPlasmaPanda/Leonida-Test-Lab/releases/download/v3.1.0/Leonida-Test-Lab-3.1.0.zip; mv "$zip.part" "$zip"; fi
[ -n "$1" ] || echo "97e59b3ebfa5ea4b4d871fb4dbea1aa30be9434adad9fd620ba8438164859e80  $zip" | sha256sum -c --quiet || { echo "NOT PACKED: $zip is not the released 3.1.0"; exit 1; }
python3 - "$zip" app/linux/benchmark-save.zip <<'END'
import sys, zipfile
at = "Leonida Test Lab/Data/Benchmark save/"
with zipfile.ZipFile(sys.argv[1]) as old, zipfile.ZipFile(sys.argv[2], "w", zipfile.ZIP_DEFLATED) as new:
    files = sorted(n for n in old.namelist() if n.startswith(at) and not n.endswith("/"))
    if len(files) < 10: sys.exit("NOT PACKED: no benchmark save in " + sys.argv[1])
    for n in files: new.writestr(zipfile.ZipInfo(n[len(at):], (2026, 1, 1, 0, 0, 0)), old.read(n))
END
# (building the Lab builds its camera flight too, timer/linux/flight.sh, and stops when it can't. Built afresh here: a download has today's)
rm -f app/linux/libltl-flight.so
dotnet publish src/Ltl.App.Avalonia -c Release -p:Checks=false ${preview:+-p:Preview=true}
! grep -q CoreChecks src/bin/Lab-linux/leonida-test-lab || { echo "NOT PACKED: the self-checks are in the program (a download has none)"; exit 1; }
[ -s app/linux/libltl-flight.so ] || { echo "NOT PACKED: the camera flight, app/linux/libltl-flight.so, was not built"; exit 1; }
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/Directory.Build.props)
name=leonida-test-lab${preview:+-$version-preview}; into=src/bin/pack-linux/$name
rm -rf src/bin/pack-linux; mkdir -p "$into"
cp src/bin/Lab-linux/leonida-test-lab CHANGELOG.md AGENTS.md "$into/"; cp LICENSE "$into/LICENSE.txt"
cp docs/USER-GUIDE.md "$into/README.txt"; cp tools/ltl-route-bench/third-party/vise/LICENSE "$into/VISE-LICENSE.txt"; cp app/linux/FFMPEG-LICENSE.txt "$into/"
mkdir "$into/font-licenses"; cp src/Ltl.App.Avalonia/Fonts/*-LICENSE.txt "$into/font-licenses/"   # (their makers ask for it)
[ -z "$preview" ] || sed "s/{version}/$version/g" tools/preview-note.txt > "$into/PREVIEW, READ THIS FIRST.txt"
tar -C src/bin/pack-linux -czf "src/bin/leonida-test-lab-$version$preview-linux-x64.tar.gz" "$name"
echo; echo "Built: src/bin/leonida-test-lab-$version$preview-linux-x64.tar.gz"
echo "FFmpeg's licence asks for its source beside every download. Put this file there too: $(grep -o -m1 'https://ffmpeg.org/releases/ffmpeg[^ ]*' app/linux/FFMPEG-LICENSE.txt)"
