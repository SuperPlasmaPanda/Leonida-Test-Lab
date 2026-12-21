#!/bin/sh
# Builds the test game into the folder given (a build's folder in a Lab: <lab>/Data/Builds/testgame). Needs gcc, glslangValidator, the Vulkan headers and SDL3's library.
#   build.sh --windows <folder>: testgame.exe, for the same test on Windows. Needs MinGW (gcc-mingw-w64-x86-64) and no SDL3.
set -e
here=$(cd "$(dirname "$0")" && pwd); windows=; if [ "$1" = --windows ]; then windows=1; shift; fi
out=${1:?the folder to put testgame in}; mkdir -p "$out"
glslangValidator -V --target-env vulkan1.3 --vn busy_code -o "$out/busy.h" "$here/busy.comp" > /dev/null
flags="-O2 -I $out -Wall -Wno-maybe-uninitialized -Wno-misleading-indentation"
if [ -z "$windows" ]; then gcc $flags -o "$out/testgame" "$here/testgame.c" -l:libSDL3.so.0 -lvulkan -lpthread; rm "$out/busy.h"; exit; fi
# (vulkan-1.dll comes with every graphics driver. MinGW has no link library for it: one is made of the functions that are used.)
gcc="${MINGW:-x86_64-w64-mingw32-}gcc${MINGW_KIND:-}"; dlltool="${MINGW:-x86_64-w64-mingw32-}dlltool"; made="$out/made"; mkdir -p "$made/vulkan"
cp -r /usr/include/vulkan /usr/include/vk_video "$made/"
$gcc $flags -I "$made" -c -o "$made/testgame.o" "$here/testgame.c"
{ echo "LIBRARY vulkan-1.dll"; echo EXPORTS; ${MINGW:-x86_64-w64-mingw32-}nm -u "$made/testgame.o" | grep -oE 'vk[A-Z][A-Za-z0-9]+'; } > "$made/vulkan.def"
$dlltool -d "$made/vulkan.def" -l "$made/libvulkan.a"
$gcc -o "$out/testgame.exe" "$made/testgame.o" "$made/libvulkan.a" -static -lwinmm -lpthread -luser32
rm -r "$made" "$out/busy.h"
