//! The game's memory before a zone is timed. In about one run of two, Direct3D's background threads read gigabytes of a file
//! into the game's memory soon after the world is shown. They are pages of files, not the game's own data, but they count as the
//! game's until Windows needs them, and a run with no free memory stutters. So those pages are given back here before the timing:
//! Windows keeps them as spare memory, and what is used again comes back without a read.

/// Files smaller than this are left alone.
const BIG: usize = 64 << 20;

/// What there is to say: each big file with how much of it there is in the game's memory, and what was free before and after.
fn said(files: &[(String, usize)], free: (u64, u64)) -> String {
    let all: usize = files.iter().map(|f| f.1).sum();
    let each: Vec<String> = files.iter().map(|(name, size)| format!("{name} {} MB", size >> 20)).collect();
    format!("bench route: memory: {} MB of big files given back ({}); free {} MB before, {} MB after", all >> 20, if each.is_empty() { String::from("none") } else { each.join(", ") }, free.0 >> 20, free.1 >> 20)
}

/// The file's name alone: its folder can hold the user's.
fn name(path: &str) -> &str {
    path.rsplit(['\\', '/']).next().unwrap_or(path)
}

/// On a thread of its own (it takes a moment). Nothing on Linux, where this has not been seen.
#[cfg(not(windows))]
pub(super) fn give_back() {
    let _ = (said, name, BIG);
}

#[cfg(windows)]
pub(super) fn give_back() {
    let _ = std::thread::Builder::new().name(String::from("ltl memory")).spawn(|| {
        let before = windows::free();
        let files = windows::unload();
        super::log(&said(&files, (before, windows::free())));
    });
}

#[cfg(windows)]
mod windows {
    use super::{BIG, name};
    use std::ffi::c_void;

    #[repr(C)]
    struct Region { base: usize, allocation: usize, allocation_protect: u32, partition: u16, size: usize, state: u32, protect: u32, kind: u32 }
    #[repr(C)]
    #[derive(Clone, Copy)]
    struct Page { address: usize, flags: usize }
    #[repr(C)]
    struct Status { length: u32, load: u32, total: u64, free: u64, rest: [u64; 5] }

    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn GetCurrentProcess() -> *mut c_void;
        fn VirtualQuery(address: *const c_void, out: *mut Region, size: usize) -> usize;
        fn VirtualUnlock(address: *const c_void, size: usize) -> i32;
        fn K32QueryWorkingSetEx(process: *mut c_void, pages: *mut Page, size: u32) -> i32;
        fn K32GetMappedFileNameW(process: *mut c_void, address: *const c_void, out: *mut u16, size: u32) -> u32;
        fn GlobalMemoryStatusEx(out: *mut Status) -> i32;
    }

    const COMMITTED: u32 = 0x1000;
    const MAPPED: u32 = 0x4_0000;
    const PAGE: usize = 0x1000;

    /// The PC's free memory.
    pub fn free() -> u64 {
        let mut s = Status { length: size_of::<Status>() as u32, load: 0, total: 0, free: 0, rest: [0; 5] };
        unsafe { GlobalMemoryStatusEx(&mut s) };
        s.free
    }

    /// How much of a region is in the game's memory now.
    fn resident(base: usize, size: usize) -> usize {
        let mut pages = vec![Page { address: 0, flags: 0 }; 4096];
        let (mut at, mut n) = (base, 0);
        while at < base + size {
            let some = pages.len().min((base + size - at) / PAGE);
            if some == 0 {
                break;
            }
            for (i, p) in pages[..some].iter_mut().enumerate() {
                *p = Page { address: at + i * PAGE, flags: 0 };
            }
            if unsafe { K32QueryWorkingSetEx(GetCurrentProcess(), pages.as_mut_ptr(), (some * size_of::<Page>()) as u32) } == 0 {
                break;
            }
            n += pages[..some].iter().filter(|p| p.flags & 1 != 0).count();
            at += some * PAGE;
        }
        n * PAGE
    }

    /// Every big file's view in the game's memory taken out of it (VirtualUnlock does that to pages that were never locked;
    /// the view stays valid): (its name, how much of it was in).
    pub fn unload() -> Vec<(String, usize)> {
        let mut out = Vec::new();
        let mut at = 0usize;
        loop {
            let mut r = Region { base: 0, allocation: 0, allocation_protect: 0, partition: 0, size: 0, state: 0, protect: 0, kind: 0 };
            if unsafe { VirtualQuery(at as *const c_void, &mut r, size_of::<Region>()) } == 0 || r.size == 0 {
                return out;
            }
            at = r.base + r.size;
            if r.state != COMMITTED || r.kind != MAPPED || r.size < BIG {
                continue;
            }
            // (a mapping with no file behind it is memory the game shares, not a file: left alone)
            let mut path = [0u16; 1024];
            let n = unsafe { K32GetMappedFileNameW(GetCurrentProcess(), r.base as *const c_void, path.as_mut_ptr(), path.len() as u32) } as usize;
            let within = resident(r.base, r.size);
            if n == 0 || within == 0 {
                continue;
            }
            unsafe { VirtualUnlock(r.base as *const c_void, r.size) };
            out.push((name(&String::from_utf16_lossy(&path[..n])).to_string(), within));
        }
    }

    #[cfg(test)]
    #[test]
    fn this_program_can_be_asked() {
        assert!(free() > 0);
        let _ = unload();
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_file_is_named_without_its_folder() {
        assert_eq!(name(r"\Device\HarddiskVolume3\Users\someone\cache.bin"), "cache.bin");
    }

    #[test]
    fn what_was_given_back_is_said() {
        assert_eq!(said(&[(String::from("a.bin"), 3000 << 20), (String::from("b.bin"), 100 << 20)], (300 << 20, 3400 << 20)),
            "bench route: memory: 3100 MB of big files given back (a.bin 3000 MB, b.bin 100 MB); free 300 MB before, 3400 MB after");
        assert!(said(&[], (0, 0)).contains("(none)"));
    }
}
