#!/bin/sh
# Builds the Lab's frame timer and its recorder for Linux into app/linux, from where it goes into the Lab's program. Needs gcc and the Vulkan headers.
# It must load on older systems too: it may ask for no newer C library than 2.34 (Ubuntu 22.04, SteamOS 3.5, Debian 12).
set -e
here=$(cd "$(dirname "$0")" && pwd); out="$here/../../app/linux"; mkdir -p "$out"
gcc -std=gnu11 -O2 -Wall -Wextra -Wno-misleading-indentation -Wno-unused-parameter -shared -fPIC -fvisibility=hidden -s -Wl,-z,defs -o "$out/libltl-timer.so" "$here/ltl-timer.c" -lpthread -ldl
cp "$here/VkLayer_LTL_timer.json" "$out/"
gcc -std=gnu11 -O2 -Wall -Wextra -Wno-misleading-indentation -s -o "$out/ltl-recorder" "$here/ltl-recorder.c" -lpthread
for f in libltl-timer.so ltl-recorder; do
    newest=$(objdump -T "$out/$f" | grep -o 'GLIBC_[0-9.]*' | sort -Vu | tail -1)
    echo "$f needs $newest"; [ "$(printf '%s\nGLIBC_2.34\n' "$newest" | sort -V | tail -1)" = GLIBC_2.34 ] || { echo "too new a C library is asked for"; exit 1; }
done
