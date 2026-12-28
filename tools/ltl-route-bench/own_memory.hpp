// This process's memory read without a fault when it is not there (Linux: the kernel says so instead). For linux_host.cpp and full.hpp.
//
// process_vm_readv refuses memory that belongs to the graphics card's driver, though the program itself reads it as any other: a build may keep
// all of the game's memory in such (PengVIn does with NVIDIA's cards). What it refuses is read once more through a pipe, which the kernel
// fills the way the program itself would read, and also without a fault.
#pragma once
#include <algorithm>
#include <cerrno>
#include <cstddef>
#include <cstdint>
#include <fcntl.h>
#include <sys/uio.h>
#include <unistd.h>

namespace ltl {
struct Pipe {
    int ends[2] = {-1, -1};
    Pipe() { if (pipe2(ends, O_CLOEXEC | O_NONBLOCK) != 0) ends[0] = ends[1] = -1; }
    ~Pipe() { if (ends[0] >= 0) { close(ends[0]); close(ends[1]); } }
    Pipe(const Pipe&) = delete; Pipe& operator=(const Pipe&) = delete;
    bool copy(const uint8_t* from, uint8_t* to, size_t n)
    {
        if (ends[0] < 0) return false;
        for (size_t done = 0; done < n;) {
            const ssize_t in = write(ends[1], from + done, std::min<size_t>(n - done, 4096)); if (in <= 0) return false;
            for (ssize_t out = 0; out < in;) { const ssize_t got = read(ends[0], to + done + out, size_t(in - out)); if (got <= 0) { close(ends[0]); close(ends[1]); ends[0] = ends[1] = -1; return false; } out += got; }
            done += size_t(in);
        }
        return true;
    }
};
inline bool read_own(const void* from, void* to, size_t n)
{
    iovec a{to, n}, b{const_cast<void*>(from), n};
    if (process_vm_readv(getpid(), &a, 1, &b, 1, 0) == ssize_t(n)) return true;
    thread_local Pipe pipe; return pipe.copy(static_cast<const uint8_t*>(from), static_cast<uint8_t*>(to), n);
}
}
