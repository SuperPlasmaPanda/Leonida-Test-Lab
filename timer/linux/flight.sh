#!/bin/sh
# Builds the Lab's camera flight for Linux (tools/ltl-route-bench: bench.rs with linux_host.cpp) into app/linux/libltl-flight.so, from
# where it goes into the Lab's program. It changes too often to be kept built in the repository, so whatever needs it runs this: building
# the Lab (Ltl.Platform.Linux.csproj, when the file is missing or older than its source) and tests/flight-linux.py. Needs Rust and g++.
set -e
cd "$(dirname "$0")/../.."; . timer/linux/parts.sh
command -v cargo >/dev/null || PATH="$PATH:$HOME/.cargo/bin"
command -v cargo >/dev/null || { echo "The camera flight for Linux can't be built: Rust is missing (https://rustup.rs)"; exit 1; }
target="${CARGO_TARGET_DIR:-tools/ltl-route-bench/target}"; out=app/linux/libltl-flight.so; new="$out.$$"
cargo build --release --locked --manifest-path tools/ltl-route-bench/Cargo.toml --target-dir "$target"
# (looked at before it takes its name: a file with that name is always a good one. A new name for each: two may build at once)
cp "$target/release/libltl_route_bench.so" "$new"; strip "$new"
fits_older_systems "$new" || { rm "$new"; exit 1; }
mv "$new" "$out"
