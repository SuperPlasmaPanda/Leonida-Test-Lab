#!/bin/sh
# Builds and runs tests/card-timer-late.cpp (see there), with clang and lld, which writes the table of late imports as Windows' own linker does. DXH: the folder of newer D3D12 headers (DirectX-Headers' include/directx).
set -e
here=$(dirname "$0"); out=$(mktemp -d); trap 'rm -rf "$out"' EXIT; cc=x86_64-w64-mingw32-g++
$cc -std=c++17 -O1 -static -shared -DSTAND_IN -o "$out/d3d12.dll" "$here/card-timer-late.cpp" -Wl,--kill-at
printf 'LIBRARY d3d12.dll\nEXPORTS\nD3D12CreateDevice\nD3D12GetDebugInterface\n' > "$out/d3d12.def"
$(command -v llvm-dlltool || command -v llvm-dlltool-18) -m i386:x86-64 -d "$out/d3d12.def" -l "$out/late.a" -D d3d12.dll
clang++ --target=x86_64-w64-mingw32 -std=c++17 -O1 -DINITGUID -fpermissive -w -static ${DXH:+-I"$DXH"} -o "$out/late.exe" "$here/card-timer-late.cpp" "$out/late.a" -ldxgi -ldxguid -ldelayimp -lpthread -fuse-ld=lld -Wl,--delayload=d3d12.dll
cd "$out" && WINEDEBUG=-all WINEDLLOVERRIDES=d3d12=n wine ./late.exe
