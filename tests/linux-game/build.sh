#!/bin/sh
# Builds the test game into the folder given (a build's folder in a Lab: <lab>/Data/Builds/testgame). Needs gcc, the Vulkan headers and SDL3's library.
set -e
here=$(cd "$(dirname "$0")" && pwd); out=${1:?the folder to put testgame in}; mkdir -p "$out"
gcc -O2 -Wall -Wno-maybe-uninitialized -Wno-misleading-indentation -o "$out/testgame" "$here/testgame.c" -l:libSDL3.so.0 -lvulkan -lpthread
