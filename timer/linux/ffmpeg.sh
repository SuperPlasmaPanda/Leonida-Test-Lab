#!/bin/sh
# Builds the two programs the Linux Lab reads the videos of runs with, ffmpeg and ffprobe, into app/linux, from where they go into the
# Lab's program: only what LinuxVideo.cs asks of them, so they stay small. Needs gcc, make, nasm, curl.
# From the makers' own release (its signature was checked against ffmpeg.org/ffmpeg-devel.asc, key FCF986EA15E6E293A5644F10B4322F04D67658D8),
# unchanged, without --enable-gpl and --enable-nonfree: LGPL 2.1 or later. Whoever passes the Lab on has to offer this very source beside it
# (ffmpeg.org/legal.html): the file named here goes with every download, and this script says how it was built.
# The Lab opens .mp4 files (RunVideo.cs): H.264, as Windows plays it by itself, and VP9. For anything else (HEVC, AV1) the Lab takes the system's own ffmpeg.
set -e
version=9.1 sum=1a4d394ae63d190a526cd052eb4415c156b5c5e2df37efab41a7de0b8fde2433
here=$(cd "$(dirname "$0")" && pwd); root=$(cd "$here/../.." && pwd); out="$root/app/linux"; work="$root/src/bin/ffmpeg"; mkdir -p "$out" "$work"
source="$work/ffmpeg-$version.tar.xz"
[ -f "$source" ] || { curl -fsSL -o "$source.part" "https://ffmpeg.org/releases/ffmpeg-$version.tar.xz"; mv "$source.part" "$source"; }
echo "$sum  $source" | sha256sum -c --quiet
rm -rf "$work/ffmpeg-$version"; tar -C "$work" -xf "$source"; cd "$work/ffmpeg-$version"
# (what a new C library has under new names or numbers is not in older systems' one)
cat > "$work/older.h" <<'END'
#include <features.h>
#undef __GLIBC_USE_C2X_STRTOL
#define __GLIBC_USE_C2X_STRTOL 0
#undef __GLIBC_USE_C23_STRTOL
#define __GLIBC_USE_C23_STRTOL 0
__asm__(".symver hypot,hypot@GLIBC_2.2.5");
END
./configure --disable-everything --disable-autodetect --disable-network --disable-doc --disable-debug --disable-ffplay --disable-avdevice --disable-swresample \
    --enable-small --extra-cflags="-include $work/older.h" \
    --enable-protocol=file,pipe,fd --enable-demuxer=mov --enable-decoder=h264,vp9 --enable-parser=h264,vp9 \
    --enable-encoder=rawvideo --enable-muxer=rawvideo --enable-filter=scale,format,showinfo,null,trim,hflip,vflip,transpose,rotate >"$work/configure.txt" 2>&1 || { tail -20 "$work/configure.txt"; exit 1; }
grep -q "^License: LGPL version 2.1 or later" "$work/configure.txt" || { echo "not under the LGPL 2.1"; exit 1; }
make -j"$(nproc)" ffmpeg ffprobe >"$work/make.txt" 2>&1 || { tail -30 "$work/make.txt"; exit 1; }
cp ffmpeg ffprobe "$out/"
{ cat <<END
The Test Lab for Linux uses FFmpeg $version to show the videos of runs: two programs, ffmpeg and ffprobe, which it unpacks into
Data/App/linux. FFmpeg isn't ours. It belongs to its makers, https://ffmpeg.org, and is under the GNU Lesser General Public License,
version 2.1 or later, which follows below.

Its source, unchanged: ffmpeg-$version.tar.xz, beside the download of this Test Lab, and https://ffmpeg.org/releases/ffmpeg-$version.tar.xz
SHA-256 $sum
Built with:
$(grep -m1 '^# *.*configure --' ffbuild/config.log | sed 's/^# *//; s/ --extra-cflags=.*older.h.\{0,1\}//')
(and with a small header that keeps to the names of the C library 2.34, so that it runs on older systems: timer/linux/ffmpeg.sh,
which lies beside the source)

END
  cat COPYING.LGPLv2.1; } > "$out/FFMPEG-LICENSE.txt"
cd "$root"; . timer/linux/parts.sh
for f in ffmpeg ffprobe; do strip "app/linux/$f"; fits_older_systems "app/linux/$f"; done
# (what they were built from, for build-linux.sh)
sha256sum timer/linux/ffmpeg.sh app/linux/FFMPEG-LICENSE.txt app/linux/ffmpeg app/linux/ffprobe > timer/linux/ffmpeg-built-from.txt
