#!/bin/sh
# Builds the Lab's frame timer, its card timer, its recorder and its camera flight for Linux into app/linux, from where they go into the Lab's program. Needs gcc, g++ and the Vulkan headers (1.4.335 or newer; not the system's: CPATH=<Vulkan-Headers>/include).
# It must load on older systems too: it may ask for no newer C library than 2.34 (Ubuntu 22.04, SteamOS 3.5, Debian 12), and for no C++ library.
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
# (the camera flight for builds with no script host of their own: tools/ltl-route-bench, bench.rs with linux_host.cpp; needs Rust)
target="${CARGO_TARGET_DIR:-$here/../../tools/ltl-route-bench/target}"
cargo build --release --locked --manifest-path "$here/../../tools/ltl-route-bench/Cargo.toml" --target-dir "$target"
cp "$target/release/libltl_route_bench.so" "$out/libltl-flight.so"; strip "$out/libltl-flight.so"
for f in libltl-timer.so libltl-cardtimer.so ltl-recorder libltl-flight.so; do
    newest=$(objdump -T "$out/$f" | grep -o 'GLIBC_[0-9.]*' | sort -Vu | tail -1)
    if objdump -p "$out/$f" | grep -q 'NEEDED.*libstdc++'; then echo "$f asks the system for its C++ library: it has to be in the file"; exit 1; fi
    echo "$f needs $newest"; [ "$(printf '%s\nGLIBC_2.34\n' "$newest" | sort -V | tail -1)" = GLIBC_2.34 ] || { echo "too new a C library is asked for"; exit 1; }
done
