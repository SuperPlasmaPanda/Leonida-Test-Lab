//! Universal camera-flight route benchmark DLL (`ltl-route-bench.dll`, staged as `xinput1_4.dll`).
//! Embeds VISE's offline core (`visecore`, MIT) + Frontier's `bench.rs` route flyer so ANY larp
//! build (`Popstar`, `VODKA`, `Bandaid`, `popstar-best`, etc.) can run the exact same fixed camera
//! flight without VISE pre-installed.
//!
//! On Linux the same crate is `libltl-flight.so`, put into the game with LD_PRELOAD: there `linux_host.cpp` stands in
//! for VISE's core (it finds the game's script loop the same way, from the same profiles) and bench.rs is unchanged.

use std::ffi::{CString, c_char, c_void};
use std::io::Write;
#[cfg(windows)]
use std::os::windows::ffi::OsStrExt;
use std::path::PathBuf;
use std::sync::OnceLock;
use std::sync::atomic::{AtomicBool, AtomicPtr, Ordering::Relaxed};

mod bench;
mod chain;
mod memory;
mod scene;

const MAX_ARGS: usize = 32;
const MAX_RETURNS: usize = 4;

#[repr(C)]
struct NativeCtx {
    size: u32,
    arg_count: u32,
    return_count: u32,
    flags: u32,
    args: [u64; MAX_ARGS],
    returns: [u64; MAX_RETURNS],
}

#[repr(C)]
struct StrView {
    data: *const u8,
    len: usize,
}

#[repr(C)]
#[derive(Default, Clone, Copy)]
struct Handle {
    id: u32,
    generation: u32,
}

use visecore as _;   // (VISE's core: linked, called by its C names)

type TickFn = unsafe extern "C" fn(user: *mut c_void, dt: f64);

#[repr(C)]
struct HostApi {
    size: u32,
    abi_major: u16,
    abi_minor: u16,
    ctx: *mut c_void,
    log: unsafe extern "C" fn(*mut c_void, i32, StrView),
    register_tick: unsafe extern "C" fn(*mut c_void, TickFn, *mut c_void, *mut Handle) -> i32,
    unregister_tick: unsafe extern "C" fn(*mut c_void, Handle) -> i32,
    query_capability: *const c_void,
    register_ui: *const c_void,
    unregister_ui: *const c_void,
    invoke_native: unsafe extern "C" fn(*mut c_void, u64, *mut NativeCtx) -> i32,
    invoke_interface: *const c_void,
    resolve_native_name: *const c_void,
}

#[repr(C)]
struct PluginInfo {
    size: u32,
    abi_major: u16,
    abi_minor: u16,
    name: StrView,
    version: StrView,
    author: StrView,
}

#[cfg(windows)]
#[link(name = "visecore", kind = "static")]
unsafe extern "C" {
    fn vise_core_add_builtin(name: *const c_char, init: *const c_void, shutdown: *const c_void);
    fn vise_core_bootstrap(root_dir: *const u16) -> i32;
}

#[cfg(target_os = "linux")]
#[link(name = "ltlhost", kind = "static")]
unsafe extern "C" {
    fn vise_core_add_builtin(name: *const c_char, init: *const c_void, shutdown: *const c_void);
    fn vise_core_bootstrap(root_dir: *const c_char) -> i32;
    fn ltl_phases_bootstrap(root_dir: *const c_char);
    fn ltlhost_phases_level(level: i32);
    fn ltlhost_phases_take(out: *mut c_void, max: i32, game_frames: *mut u64) -> i32;
    fn ltlhost_phase_name(id: u32) -> *const c_char;
    fn ltlhost_phase_now() -> u32;
}

// The Lab hook's Linux half, for the Lab's card timer in the same game (timer/linux/ltl-cardtimer.cpp), which finds them
// by name: the level the Lab reads at, the game's render phases timed since the last call, and a phase's name.
#[cfg(target_os = "linux")]
#[unsafe(no_mangle)]
pub extern "C" fn ltl_phases_level(level: i32) {
    unsafe { ltlhost_phases_level(level) }
}
#[cfg(target_os = "linux")]
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ltl_phases_take(out: *mut c_void, max: i32, game_frames: *mut u64) -> i32 {
    unsafe { ltlhost_phases_take(out, max, game_frames) }
}
#[cfg(target_os = "linux")]
#[unsafe(no_mangle)]
pub extern "C" fn ltl_phase_name(id: u32) -> *const c_char {
    unsafe { ltlhost_phase_name(id) }
}
#[cfg(target_os = "linux")]
#[unsafe(no_mangle)]
pub extern "C" fn ltl_phase_now() -> u32 {
    unsafe { ltlhost_phase_now() }
}

// Linux: started with the program's own first thread, in a game the Test Lab starts for a camera flight (LD_PRELOAD reaches every
// program the game's start script runs: in any other, and when no flight is asked for, nothing happens). Not as the library is
// loaded: a program may have to be alone in its process for what it does first (PengVIn leaves the network, which Linux allows only
// a process with one thread, and closes when it can't), and one that never starts a thread is no game.
#[cfg(target_os = "linux")]
fn start_as_asked() {
    let asked = |k: &str| std::env::var_os(k).is_some_and(|v| !v.is_empty());
    // (LTL_FLIGHT=1: the Lab asks this add-on to fly. Without it the route may be the build's own console's to fly.)
    if asked("LTL_FLIGHT") && (bench::route_file().is_some() || asked("LARP_TELEPORT_TO")) {
        ltl_route_start_from_thread();
    } else if asked("LTL_PHASES") {
        // The Lab hook's Linux half alone: the game's render phases, for the card timer (linux_host.cpp).
        let root = std::env::var_os("LARP_ROUTE_HOST_DIR").filter(|v| !v.is_empty()).map(PathBuf::from).unwrap_or_else(|| PathBuf::from("script-host"));
        let path = CString::new(root.as_os_str().as_encoded_bytes()).unwrap_or_default();
        unsafe { ltl_phases_bootstrap(path.as_ptr()) };
    }
}

#[cfg(target_os = "linux")]
type ThreadCreate = unsafe extern "C" fn(*mut c_void, *const c_void, *const c_void, *mut c_void) -> i32;

// The system's pthread_create, which this library stands in front of in the whole program.
#[cfg(target_os = "linux")]
#[unsafe(no_mangle)]
unsafe extern "C" fn pthread_create(thread: *mut c_void, how: *const c_void, run: *const c_void, with: *mut c_void) -> i32 {
    unsafe extern "C" {
        fn dlsym(library: *mut c_void, name: *const std::ffi::c_char) -> *mut c_void;
    }
    const NEXT: *mut c_void = -1_isize as *mut c_void;
    const EAGAIN: i32 = 11;
    static REAL: AtomicPtr<c_void> = AtomicPtr::new(std::ptr::null_mut());
    static FIRST: AtomicBool = AtomicBool::new(true);
    let mut real = REAL.load(std::sync::atomic::Ordering::Relaxed);
    if real.is_null() {
        real = unsafe { dlsym(NEXT, c"pthread_create".as_ptr()) };
        if real.is_null() {
            return EAGAIN;
        }
        REAL.store(real, std::sync::atomic::Ordering::Relaxed);
    }
    let made = unsafe { std::mem::transmute::<*mut c_void, ThreadCreate>(real)(thread, how, run, with) };
    // (the add-on's own threads come through here too)
    if FIRST.swap(false, std::sync::atomic::Ordering::AcqRel) {
        start_as_asked();
    }
    made
}

static STARTED: AtomicBool = AtomicBool::new(false);
static HALTED: AtomicBool = AtomicBool::new(false);
static SHOT_HOOK: OnceLock<fn()> = OnceLock::new();
static HOST: AtomicPtr<HostApi> = AtomicPtr::new(std::ptr::null_mut());

const PLAYER_PED_ID: u64 = 0x6471_F11F_F69D_8A77;
const IS_SCREEN_FADED_IN: u64 = 0x0430_B50D_C806_5BD9;
const CLEAR_PED_TASKS_IMMEDIATELY: u64 = 0x834C_DF67_555C_B075;
const FREEZE_ENTITY_POSITION: u64 = 0x294E_68AB_8261_0485;
const SET_ENTITY_COORDS_NO_OFFSET: u64 = 0x53E2_5C7A_DC65_CCAE;
const SET_FOCUS_POS_AND_VEL: u64 = 0x99BA_BF1D_DA09_1077;
const CLEAR_FOCUS: u64 = 0x1B6C_1041_7933_5083;
const SET_CLOCK_TIME: u64 = 0x04D2_1127_C5AD_3A60;
const REQUEST_AUTO_SAVE: u64 = 0x8476_0FFB_BA83_E5AF;

static TELEPORT_POS: OnceLock<Option<[f32; 3]>> = OnceLock::new();
static TELEPORT_STATE: std::sync::Mutex<u8> = std::sync::Mutex::new(0);
static TELEPORT_T0: OnceLock<std::time::Instant> = OnceLock::new();

fn teleport_target() -> Option<[f32; 3]> {
    *TELEPORT_POS.get_or_init(|| {
        let raw = std::env::var("LARP_TELEPORT_TO").ok()?;
        let parts: Vec<f32> = raw.split(',').filter_map(|s| s.trim().parse().ok()).collect();
        (parts.len() == 3).then_some([parts[0], parts[1], parts[2]])
    })
}

fn teleport_tick() {
    let Some(pos) = teleport_target() else { return };
    let Ok(mut st) = TELEPORT_STATE.try_lock() else { return };
    if *st >= 3 { return; }
    let ped = call(PLAYER_PED_ID, &[]).map_or([0, 0], |r| [r[0], r[1]]);
    let faded_in = call(IS_SCREEN_FADED_IN, &[]).is_some_and(|r| r[0] & 0xFF != 0);
    if ped == [0, 0] || !faded_in { return; }
    let t0 = *TELEPORT_T0.get_or_init(std::time::Instant::now);
    let el = t0.elapsed().as_secs_f32();
    let p0 = u64::from(pos[0].to_bits()) | (u64::from(pos[1].to_bits()) << 32);
    let p1 = u64::from(pos[2].to_bits());
    if *st == 0 && el >= 6.0 {
        let _ = call(CLEAR_PED_TASKS_IMMEDIATELY, &[ped[0], ped[1]]);
        let _ = call(FREEZE_ENTITY_POSITION, &[ped[0], ped[1], 0]);
        let _ = call(SET_FOCUS_POS_AND_VEL, &[p0, p1, 0, 0]);
        log("bench route: cleared porch scenario task and pre-streaming downtown");
        *st = 1;
    } else if *st == 1 && el >= 9.0 {
        let _ = call(CLEAR_PED_TASKS_IMMEDIATELY, &[ped[0], ped[1]]);
        let _ = call(FREEZE_ENTITY_POSITION, &[ped[0], ped[1], 0]);
        let _ = call(SET_CLOCK_TIME, &[10, 0, 0, 0]);
        let _ = call(SET_ENTITY_COORDS_NO_OFFSET, &[ped[0], ped[1], p0, p1, 0, 0, 0, 0]);
        log(&format!("bench route: teleported player to ({:.2}, {:.2}, {:.2}) at 10:00", pos[0], pos[1], pos[2]));
        *st = 2;
    } else if *st == 2 && el >= 13.0 {
        let _ = call(CLEAR_FOCUS, &[]);
        let _ = call(SET_CLOCK_TIME, &[10, 0, 0, 0]);
        let _ = call(REQUEST_AUTO_SAVE, &[]);
        log("bench route: cleared focus and requested auto-save");
        *st = 3;
    }
}

/// The lines of a place that is being timed: a file opened for each of them made the frame after every full second a slow one.
static HELD: std::sync::Mutex<Option<String>> = std::sync::Mutex::new(None);

/// On: what is logged is kept, and written once it is off again.
fn hold_lines(on: bool) {
    let mut held = HELD.lock().unwrap_or_else(|e| e.into_inner());
    if on {
        held.get_or_insert_default();
    } else if let Some(text) = held.take().filter(|text| !text.is_empty()) {
        drop(held);
        log(text.trim_end());
    }
}

fn log(text: &str) {
    if let Some(held) = &mut *HELD.lock().unwrap_or_else(|e| e.into_inner()) {
        held.push_str(text);
        held.push('\n');
        return;
    }
    // Always emit to stderr so LTL (ztrx.err / Report.cs / AbSummary.cs) captures every zone line!
    let _ = writeln!(std::io::stderr(), "{text}");
    let _ = std::io::stderr().flush();

    let host = HOST.load(Relaxed);
    if !host.is_null() {
        unsafe { ((*host).log)((*host).ctx, 2, StrView { data: text.as_ptr(), len: text.len() }) };
    }
    if let Ok(path) = std::env::var("LARP_BENCH_RESULTS") {
        if !path.trim().is_empty() {
            if let Ok(mut f) = std::fs::OpenOptions::new().create(true).append(true).open(path.trim()) {
                let _ = writeln!(f, "{text}");
            }
        }
    }
}

fn call(hash: u64, args: &[u64]) -> Option<[u64; MAX_RETURNS]> {
    let host = HOST.load(Relaxed);
    if host.is_null() || HALTED.load(Relaxed) {
        return None;
    }
    let mut ctx = NativeCtx {
        size: std::mem::size_of::<NativeCtx>() as u32,
        arg_count: args.len() as u32,
        return_count: 0,
        flags: 0,
        args: [0; MAX_ARGS],
        returns: [0; MAX_RETURNS],
    };
    ctx.args[..args.len()].copy_from_slice(args);
    let status = unsafe { ((*host).invoke_native)((*host).ctx, hash, &mut ctx) };
    if status == 8 {
        HALTED.store(true, Relaxed);
        // (in the middle of a timed place too: LTL ends the run by these lines)
        hold_lines(false);
        log(&format!("bench route: STOPPED: native {hash:#018x} faulted inside the game"));
    }
    (status == 0).then_some(ctx.returns)
}

unsafe extern "C" fn tick(_user: *mut c_void, _dt: f64) {
    if bench::on() {
        bench::tick();
    } else if teleport_target().is_some() {
        teleport_tick();
    }
}

unsafe extern "C" fn ltl_route_plugin_init(host: *const c_void, info: *mut c_void) -> i32 {
    let host = host as *mut HostApi;
    if host.is_null() {
        return 1;
    }
    unsafe {
        if (*host).abi_major != 1 || (*host).abi_minor < 1 || ((*host).size as usize) < std::mem::size_of::<HostApi>() {
            return 2;
        }
        if !info.is_null() {
            let info = info as *mut PluginInfo;
            const NAME: &str = "LTL Universal Route Benchmark";
            const VERSION: &str = "1.0";
            const AUTHOR: &str = "Leonida Test Lab";
            (*info).size = std::mem::size_of::<PluginInfo>() as u32;
            (*info).abi_major = 1;
            (*info).abi_minor = 1;
            (*info).name = StrView { data: NAME.as_ptr(), len: NAME.len() };
            (*info).version = StrView { data: VERSION.as_ptr(), len: VERSION.len() };
            (*info).author = StrView { data: AUTHOR.as_ptr(), len: AUTHOR.len() };
        }
        HOST.store(host, Relaxed);
    }
    bench::load();
    if !bench::on() && teleport_target().is_none() {
        return 0;
    }
    let mut handle = Handle::default();
    let status = unsafe { ((*host).register_tick)((*host).ctx, tick, std::ptr::null_mut(), &mut handle) };
    if status != 0 {
        HOST.store(std::ptr::null_mut(), Relaxed);
    }
    status
}

unsafe extern "C" fn ltl_route_plugin_shutdown(_host: *const c_void) {
    HOST.store(std::ptr::null_mut(), Relaxed);
}

#[unsafe(no_mangle)]
pub extern "C" fn ltl_route_start_from_thread() {
    if STARTED.swap(true, std::sync::atomic::Ordering::AcqRel) {
        return;
    }
    let root = std::env::var_os("LARP_ROUTE_HOST_DIR")
        .filter(|v| !v.is_empty())
        .map(PathBuf::from)
        .unwrap_or_else(|| PathBuf::from("script-host"));
    let name = CString::new("LTL Universal Route Benchmark").unwrap_or_default();
    unsafe {
        vise_core_add_builtin(
            name.as_ptr(),
            ltl_route_plugin_init as *const c_void,
            ltl_route_plugin_shutdown as *const c_void,
        );
    }
    #[cfg(windows)]
    let ok = {
        let wide: Vec<u16> = root.as_os_str().encode_wide().chain(std::iter::once(0)).collect();
        (unsafe { vise_core_bootstrap(wide.as_ptr()) }) != 0
    };
    #[cfg(target_os = "linux")]
    let ok = {
        let path = CString::new(root.as_os_str().as_encoded_bytes()).unwrap_or_default();
        (unsafe { vise_core_bootstrap(path.as_ptr()) }) != 0
    };
    let _ = writeln!(std::io::stderr(), "bench route: universal host started (ok={ok}, root={})", root.display());
    let _ = std::io::stderr().flush();
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::sync::{Mutex, atomic::AtomicU64};

    static SAID: Mutex<Vec<String>> = Mutex::new(Vec::new());
    static BLACK: AtomicBool = AtomicBool::new(false);

    // A stand-in game: its picture goes black as soon as a zone is timed, and comes back once the zone is held again.
    unsafe extern "C" fn said(_: *mut c_void, _: i32, text: StrView) {
        let text = String::from_utf8_lossy(unsafe { std::slice::from_raw_parts(text.data, text.len) }).into_owned();
        if text.contains("clock 1 start") {
            BLACK.store(true, Relaxed);
        } else if text.contains("loading (") {
            BLACK.store(false, Relaxed);
        }
        SAID.lock().unwrap().push(text);
    }
    unsafe extern "C" fn native(_: *mut c_void, hash: u64, ctx: *mut NativeCtx) -> i32 {
        static FRAME: AtomicU64 = AtomicU64::new(0); // (its clock goes on with every tick: each is a frame)
        unsafe { (*ctx).returns[0] = if hash == IS_SCREEN_FADED_IN { u64::from(!BLACK.load(Relaxed)) } else if hash == scene::GET_GAME_TIMER { FRAME.fetch_add(5, Relaxed) } else { u64::from(50.0_f32.to_bits()) } };
        0
    }
    unsafe extern "C" fn add(_: *mut c_void, _: TickFn, _: *mut c_void, _: *mut Handle) -> i32 { 0 }
    unsafe extern "C" fn drop_it(_: *mut c_void, _: Handle) -> i32 { 0 }

    // A made-up script's program: its table of ranges, the second of which has the task that makes people as its 70th record.
    #[cfg(target_os = "linux")]
    #[test]
    fn the_task_that_makes_people_is_found_in_a_scripts_program() {
        #[link(name = "ltlhost", kind = "static")]
        unsafe extern "C" {
            fn ltlhost_ped_task(program: usize) -> u32;
        }
        let word = |b: &mut [u8], at: usize, v: u64| b[at..at + 8].copy_from_slice(&v.to_le_bytes());
        let mut records = vec![0u8; 100 * 136];
        let mut module = vec![0u8; 0x40];
        word(&mut module, 0x30, records.as_ptr() as u64);
        let mut table = vec![0u8; 48];
        for (at, v) in [(0, 0x10_0000), (16, 1 << 32), (24, module.as_ptr() as u64), (40, 1000 | 1100 << 32)] {
            word(&mut table, at, v); // (the first range's records are nowhere)
        }
        let mut program = vec![0u8; 0x150];
        word(&mut program, 0x148, table.as_ptr() as u64);
        program[0x144] = 2;
        assert_eq!(unsafe { ltlhost_ped_task(program.as_ptr() as usize) }, 0, "a program without that task");
        word(&mut records, 70 * 136 + 0x10, 0x50C4_00F3_3D4A_0D55);
        assert_eq!(unsafe { ltlhost_ped_task(program.as_ptr() as usize) }, 1070);
        assert_eq!(unsafe { ltlhost_ped_task(8) }, 0, "a program that is not there");
    }

    static BEFORE: AtomicU64 = AtomicU64::new(0);
    extern "win64" fn in_front() -> u32 {
        let before: extern "win64" fn() -> u32 = unsafe { std::mem::transmute(BEFORE.load(Relaxed) as usize) };
        before() + 100
    }

    /// In a game function that a build's own script host has hooked, in every form a hook is written in, both have their turn, and
    /// the other's bytes are left as they are.
    #[test]
    fn it_goes_in_front_of_another_programs_hook_and_hands_on_to_it() {
        unsafe extern "C" {
            fn ltl_in_front(target: *mut u8, detour: *const c_void, before: *mut u64) -> i32;
        }
        #[cfg(windows)]
        unsafe extern "system" {
            fn VirtualAlloc(at: *mut c_void, size: usize, kind: u32, protect: u32) -> *mut u8;
        }
        #[cfg(target_os = "linux")]
        unsafe extern "C" {
            fn mmap(at: *mut c_void, size: usize, protect: i32, flags: i32, file: i32, offset: i64) -> *mut u8;
        }
        let page = |at: u64| -> *mut u8 {
            #[cfg(windows)]
            return unsafe { VirtualAlloc(at as *mut c_void, 4096, 0x3000, 0x40) };
            #[cfg(target_os = "linux")]
            return unsafe { mmap(at as *mut c_void, 4096, 7, 0x22, -1, 0) };
        };
        // (the other program's code, which says 11: in the game's page for a jump that reaches only near places, and far away)
        let theirs = [0xB8, 11, 0, 0, 0, 0xC3];
        let far = page(0);
        unsafe { std::ptr::copy_nonoverlapping(theirs.as_ptr(), far, theirs.len()) };
        let address = (far as u64).to_le_bytes();
        let with = |before: &[u8], after: &[u8]| [before, &address, after].concat();
        let game = page(0x2_0000_0000);
        assert!(!game.is_null() && game as isize != -1);
        unsafe {
            std::ptr::copy_nonoverlapping(theirs.as_ptr(), game.add(0x800), theirs.len());
            std::ptr::copy_nonoverlapping(address.as_ptr(), game.add(0x900), 8);
        }
        let forms = [
            vec![0xE9, 0xFB, 0x07, 0, 0],                     // to 0x800
            with(&[0xFF, 0x25, 0, 0, 0, 0], &[]),             // the address behind it
            vec![0xFF, 0x25, 0xFA, 0x08, 0, 0],               // the address at 0x900
            with(&[0x48, 0xB8], &[0xFF, 0xE0]),               // by rax
            with(&[0x49, 0xBB], &[0x41, 0xFF, 0xE3]),         // by r11
        ];
        let mut before = 0u64;
        for form in &forms {
            unsafe {
                std::ptr::write_bytes(game, 0x90, 64);
                std::ptr::copy_nonoverlapping(form.as_ptr(), game, form.len());
                let was = std::slice::from_raw_parts(game, 64).to_vec();
                assert_eq!(ltl_in_front(game, in_front as *const c_void, &mut before), 1, "{form:x?}");
                BEFORE.store(before, Relaxed);
                assert_eq!(std::slice::from_raw_parts(game.add(5), 59), &was[5..], "{form:x?}");
                assert_eq!(std::mem::transmute::<*mut u8, extern "win64" fn() -> u32>(game)(), 111, "{form:x?}");
            }
            // (Linux gives the page back as it was, readable and runnable: written again for the next form)
            #[cfg(target_os = "linux")]
            unsafe {
                unsafe extern "C" {
                    fn mprotect(at: *mut u8, size: usize, protect: i32) -> i32;
                }
                mprotect(game, 4096, 7);
            }
        }
        // the function as the game has it, and a jump that leads nowhere: nothing is written
        for bytes in [&[0x41u8, 0x57, 0x41, 0x56, 0x41, 0x55, 0x41, 0x54, 0x56, 0x57, 0x55, 0x53, 0x48, 0x81, 0xEC, 0xD8][..], &[0xFF, 0x25, 0, 0, 0, 0, 8, 0, 0, 0, 0, 0, 0, 0, 0x90, 0x90][..]] {
            unsafe {
                std::ptr::copy_nonoverlapping(bytes.as_ptr(), game, 16);
                assert_eq!(ltl_in_front(game, in_front as *const c_void, &mut before), 0, "{bytes:x?}");
                assert_eq!(std::slice::from_raw_parts(game, 16), bytes);
            }
        }
    }

    #[test]
    fn a_picture_that_keeps_going_black_is_never_timed() {
        let _turn = scene::tests::ONE_GAME.lock().unwrap_or_else(|e| e.into_inner());
        let none = std::ptr::null();
        let mut host = HostApi {
            size: std::mem::size_of::<HostApi>() as u32, abi_major: 1, abi_minor: 1, ctx: std::ptr::null_mut(), log: said, register_tick: add, unregister_tick: drop_it,
            query_capability: none, register_ui: none, unregister_ui: none, invoke_native: native, invoke_interface: none, resolve_native_name: none,
        };
        HOST.store(&mut host, Relaxed);
        let file = std::env::temp_dir().join(format!("ltl-black-{}.txt", std::process::id()));
        std::fs::write(&file, "start 0\nsettle 0\nzone a 1\np 0 1 2 3 0 0\np 1 2 2 3 0 0\n").unwrap();
        bench::load_file(&file);
        let _ = std::fs::remove_file(&file);
        let from = std::time::Instant::now();
        while bench::on() && from.elapsed().as_secs() < 30 {
            bench::tick();
            std::thread::sleep(std::time::Duration::from_millis(5));
        }
        HOST.store(std::ptr::null_mut(), Relaxed);
        let said = SAID.lock().unwrap();
        assert_eq!(said.iter().filter(|l| l.contains("begins again")).count(), 3, "{said:#?}");
        assert!(said.last().unwrap().contains("FAILED: the game's picture went black") && !said.iter().any(|l| l.contains("result-v1")), "{said:#?}");
    }

    /// Memory that a made-up game's code runs in.
    pub(super) fn may_run(at: *mut u8, size: usize) {
        #[cfg(target_os = "linux")]
        unsafe {
            unsafe extern "C" {
                fn mprotect(at: *mut u8, size: usize, protect: i32) -> i32;
            }
            assert_eq!(mprotect(at, size, 7), 0);
        }
        #[cfg(windows)]
        unsafe {
            #[link(name = "kernel32")]
            unsafe extern "system" {
                fn VirtualProtect(at: *mut u8, size: usize, protect: u32, was: *mut u32) -> i32;
            }
            let mut was = 0;
            assert_ne!(VirtualProtect(at, size, 0x40, &mut was), 0);
        }
    }

    // Who is silenced in the stand-in game, and by which of its three orders.
    static OFF: Mutex<Vec<(u64, u64)>> = Mutex::new(Vec::new());
    unsafe extern "C" fn voices(_: *mut c_void, hash: u64, ctx: *mut NativeCtx) -> i32 {
        const ORDERS: [(u64, u64); 3] = [(0xAADF1C2C629B28BF, 0x95D3C0006CD3D2F6), (0x1CEEAF1D4D21C514, 0xD7F9C3F341479E19), (0x6BF04F17565BE3E1, 0xC02AB9DC172DC0E7)];
        let ctx = unsafe { &mut *ctx };
        let mut off = OFF.lock().unwrap();
        let Some(&(set, _)) = ORDERS.iter().find(|o| hash == o.0 || hash == o.1) else { return 1 };
        let one = (ctx.args[0], set);
        if hash != set {
            ctx.returns[0] = u64::from(off.contains(&one));
            return 0;
        }
        off.retain(|o| *o != one);
        if ctx.args[2] != 0 { off.push(one); }
        0
    }

    #[test]
    fn only_the_player_says_nothing_and_speaks_again_after_it() {
        let _turn = scene::tests::ONE_GAME.lock().unwrap_or_else(|e| e.into_inner());
        let none = std::ptr::null();
        let mut host = HostApi {
            size: std::mem::size_of::<HostApi>() as u32, abi_major: 1, abi_minor: 1, ctx: std::ptr::null_mut(), log: said, register_tick: add, unregister_tick: drop_it,
            query_capability: none, register_ui: none, unregister_ui: none, invoke_native: voices, invoke_interface: none, resolve_native_name: none,
        };
        assert!(!scene::hush([5, 5]), "a game that does not take it");
        HOST.store(&mut host, Relaxed);
        for _ in 0..2 {
            assert!(scene::hush([5, 5]));
            assert_eq!(OFF.lock().unwrap().iter().map(|o| o.0).collect::<Vec<_>>(), [5, 5, 5]);
        }
        OFF.lock().unwrap().remove(1); // (a script gives the player their voice back)
        assert!(scene::hush([5, 5]));
        assert_eq!(OFF.lock().unwrap().len(), 3);
        scene::speak_again([5, 5]);
        HOST.store(std::ptr::null_mut(), Relaxed);
        assert!(OFF.lock().unwrap().is_empty());
    }
}
