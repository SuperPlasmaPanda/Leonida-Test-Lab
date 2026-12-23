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

// Linux: started as the library is loaded, in a game the Test Lab starts for a camera flight (LD_PRELOAD reaches every
// program the game's start script runs: in any other, and when no flight is asked for, nothing happens).
#[cfg(target_os = "linux")]
#[used]
#[unsafe(link_section = ".init_array")]
static LINUX_START: extern "C" fn() = {
    extern "C" fn start() {
        let asked = |k: &str| std::env::var_os(k).is_some_and(|v| !v.is_empty());
        // (LTL_FLIGHT=1: the Lab asks this add-on to fly. Without it the route may be the build's own console's to fly.)
        if asked("LTL_FLIGHT") && (asked("LARP_BENCH_ROUTE") || asked("LARP_TELEPORT_TO")) {
            ltl_route_start_from_thread();
        } else if asked("LTL_PHASES") {
            // The Lab hook's Linux half alone: the game's render phases, for the card timer (linux_host.cpp).
            let root = std::env::var_os("LARP_ROUTE_HOST_DIR").filter(|v| !v.is_empty()).map(PathBuf::from).unwrap_or_else(|| PathBuf::from("script-host"));
            let path = CString::new(root.as_os_str().as_encoded_bytes()).unwrap_or_default();
            unsafe { ltl_phases_bootstrap(path.as_ptr()) };
        }
    }
    start
};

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

fn log(text: &str) {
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
    use std::sync::Mutex;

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
        unsafe { (*ctx).returns[0] = if hash == IS_SCREEN_FADED_IN { u64::from(!BLACK.load(Relaxed)) } else { u64::from(50.0_f32.to_bits()) } };
        0
    }
    unsafe extern "C" fn add(_: *mut c_void, _: TickFn, _: *mut c_void, _: *mut Handle) -> i32 { 0 }
    unsafe extern "C" fn drop_it(_: *mut c_void, _: Handle) -> i32 { 0 }

    #[test]
    fn a_picture_that_keeps_going_black_is_never_timed() {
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
}
