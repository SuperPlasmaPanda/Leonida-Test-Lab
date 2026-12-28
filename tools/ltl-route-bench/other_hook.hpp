// Whose turn a game function is when somebody has hooked it before the Lab's add-on came: a build with a script host of its own has
// one in the game's script interpreter. The add-on then goes in front: the game jumps to it, and it hands on to where the other
// hook's jump led. The other hook's own code and its way back into the game stay as they are. For Windows (near_hook.cpp) and Linux
// (linux_host.cpp).
#pragma once
#include <cstdint>
#include <cstring>

namespace ltl {

// How many of a function's first bytes other_hook looks at.
constexpr unsigned hook_bytes = 16;

// Where the jump leads that stands at a function's start, in the forms hooks are written in; 0: there is none.
// at: the function's address, for jumps told from their own place. peek(address, into, n): reads memory that may not be there.
template <class Peek>
uintptr_t other_hook(const uint8_t (&b)[hook_bytes], uintptr_t at, Peek peek)
{
    int32_t rel; uint64_t to = 0;
    if (b[0] == 0xE9) { memcpy(&rel, b + 1, 4); return at + 5 + intptr_t(rel); }                              // jmp to a place near it (MinHook, Detours)
    if (b[0] == 0xFF && b[1] == 0x25) { memcpy(&rel, b + 2, 4); return peek(at + 6 + intptr_t(rel), &to, sizeof to) ? uintptr_t(to) : 0; }   // jmp to the address kept there (VISE)
    if ((b[0] & 0xFE) != 0x48 || (b[1] & 0xF8) != 0xB8) return 0;                                            // mov register, address; jmp register
    const uint8_t reg = b[1] & 7; const bool high = b[0] & 1; memcpy(&to, b + 2, 8);
    const uint8_t* jump = b + 10; if (high) { if (*jump != 0x41) return 0; ++jump; }
    return jump[0] == 0xFF && jump[1] == (0xE0 | reg) ? uintptr_t(to) : 0;
}

// The first 8 bytes of a function with a jump over the first 5, to a place at most 2 GB away. Written at once they are safe while
// the game runs: whoever comes by takes the old jump whole or the new one whole.
inline uint64_t front_jump(uint64_t first8, uintptr_t at, uintptr_t to)
{
    uint8_t b[8]; memcpy(b, &first8, 8); const int32_t rel = int32_t(int64_t(to) - int64_t(at + 5));
    b[0] = 0xE9; memcpy(b + 1, &rel, 4); memcpy(&first8, b, 8); return first8;
}

} // namespace ltl
