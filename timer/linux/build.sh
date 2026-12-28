#!/bin/sh
# Builds the Lab's frame timer, card timer and its recorder for Linux into app/linux, from where they go into the Lab's program (its camera flight: flight.sh). Needs gcc, g++ and the Vulkan headers (1.4.335 or newer; not the system's: CPATH=<Vulkan-Headers>/include).
set -e
# (nodelete: a game that lets go of Vulkan, at its end or after a first look at the card, has the layers unloaded with it, while the card timer's thread still runs their code)
here=$(cd "$(dirname "$0")" && pwd); out="$here/../../app/linux"; mkdir -p "$out"
gcc -std=gnu11 -O2 -Wall -Wextra -Wno-misleading-indentation -Wno-unused-parameter -shared -fPIC -fvisibility=hidden -s -Wl,-z,defs -Wl,-z,nodelete -o "$out/libltl-timer.so" "$here/ltl-timer.c" -lpthread -ldl
# (the card timer: the C++ library goes into the file, and only the one call the Vulkan loader asks for is seen from outside, so it can never be mixed up with a game's own C++ library)
echo '{ global: vkNegotiateLoaderLayerInterfaceVersion; local: *; };' > "$out/only.map"
g++ -std=gnu++20 -O2 -fno-exceptions -fno-rtti -ffunction-sections -Wall -Wextra -Wno-misleading-indentation -Wno-unused-parameter -shared -fPIC -fvisibility=hidden -static-libstdc++ -static-libgcc -s -Wl,--gc-sections -Wl,-z,defs -Wl,-z,nodelete -Wl,--version-script="$out/only.map" -o "$out/libltl-cardtimer.so" "$here/ltl-cardtimer.cpp" -lpthread -ldl
rm "$out/only.map"
cp "$here/VkLayer_LTL_timer.json" "$here/VkLayer_LTL_cardtimer.json" "$out/"
gcc -std=gnu11 -O2 -Wall -Wextra -Wno-misleading-indentation -s -o "$out/ltl-recorder" "$here/ltl-recorder.c" -lpthread
# (what they were built from, for build-linux.sh)
cd "$here/../.."; . timer/linux/parts.sh
for f in $parts; do fits_older_systems "app/linux/$f"; done
for f in $parts; do echo "$f $(made_of $f)"; done > timer/linux/built-from.txt
