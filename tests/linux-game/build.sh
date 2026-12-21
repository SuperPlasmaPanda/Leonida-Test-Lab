#!/bin/sh
# Builds the test game into the folder given (a build's folder in a Lab: <lab>/Data/Builds/testgame). Needs gcc, glslangValidator, the Vulkan headers and SDL3's library.
set -e
here=$(cd "$(dirname "$0")" && pwd); out=${1:?the folder to put testgame in}; mkdir -p "$out"
glslangValidator -V --target-env vulkan1.3 --vn busy_code -o "$out/busy.h" "$here/busy.comp" > /dev/null
gcc -O2 -I "$out" -Wall -Wno-maybe-uninitialized -Wno-misleading-indentation -o "$out/testgame" "$here/testgame.c" -l:libSDL3.so.0 -lvulkan -lpthread; rm "$out/busy.h"
