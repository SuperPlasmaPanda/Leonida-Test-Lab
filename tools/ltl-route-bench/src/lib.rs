//! Universal camera-flight route benchmark DLL (`ltl-route-bench.dll`, staged as `xinput1_4.dll`).
//! Embeds VISE's offline core (`visecore`, MIT) + Frontier's `bench.rs` route flyer so ANY larp
//! build (`Popstar`, `VODKA`, `Bandaid`, `popstar-best`, etc.) can run the exact same fixed camera
//! flight without VISE pre-installed.

use std::ffi::{CString, c_char, c_void};
use std::io::Write;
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

#[link(name = "visecore", kind = "static")]
unsafe extern "C" {
    fn vise_core_add_builtin(name: *const c_char, init: *const c_void, shutdown: *const c_void);
    fn vise_core_bootstrap(root_dir: *const u16) -> i32;
}

static STARTED: AtomicBool = AtomicBool::new(false);
static HALTED: AtomicBool = AtomicBool::new(false);
static SHOT_HOOK: OnceLock<fn()> = OnceLock::new();
static HOST: AtomicPtr<HostApi> = AtomicPtr::new(std::ptr::null_mut());

const PLAYER_PED_ID: u64 = 0x6471_F11F_F69D_8A77;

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
    if !bench::on() {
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
    let wide: Vec<u16> = root.as_os_str().encode_wide().chain(std::iter::once(0)).collect();
    let ok = unsafe { vise_core_bootstrap(wide.as_ptr()) } != 0;
    let _ = writeln!(std::io::stderr(), "bench route: universal host started (ok={ok}, root={})", root.display());
    let _ = std::io::stderr().flush();
}
