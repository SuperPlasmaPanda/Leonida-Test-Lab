//! The bench route: a fixed flight through the world for the bench tool (`tools\bench.ps1 -Route`), so every run
//! of every build shows the same places for the same time. On with `LARP_BENCH_ROUTE=<file>` (the tool writes
//! the file from a tracks file: `ConvertTo-RouteFile` in `tools\common.ps1`); off, nothing here runs.
//!
//! A route is zones; a zone is a camera path flown in a set time, with the hour and the weather set at given
//! seconds. The game's own scripted camera is used (`CREATE_CAMERA_WITH_PARAMS`, `RENDER_SCRIPT_CAMS`) and the
//! world streams around it (`SET_FOCUS_POS_AND_VEL`); the player stands frozen where the save left them. Each
//! zone is held at its first point for the settle time, then timed: its start and its end are log lines, the
//! end with the zone's frames (script ticks, one a game frame), its average and its 1% low, which the tool
//! reads. Written for larp after the zone settings of the Virage benchmark's tracks (start, end, seconds,
//! hour, weather, recorded paths); none of its code is used.
//!
//! This file is also the whole of the stand-alone plugin for other builds (`crates/larp-bench-route`, a VISE
//! `.asi`, which includes it by path): it uses only its parent's `call`, `log`, `HALTED` and `PLAYER_PED_ID`.
//!
//! The file, a line each (`#` starts a comment):
//!   route <name>
//!   start <seconds>      after the world is shown, before the first zone (20)
//!   settle <seconds>     held at a zone's first point before it is timed (8)
//!   fov <degrees>        (50)
//!   zone <name> <seconds>
//!   hold <seconds>       this zone's own settle time
//!   clock <at seconds> <hour>
//!   weather <at seconds> <hash>
//!   p <at seconds> <x> <y> <z> <pitch> <yaw>     the path, two points or more, in order

use super::{call, log, PLAYER_PED_ID};
use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, Ordering::Relaxed};
use std::time::Instant;

#[cfg(windows)]
unsafe extern "system" {
    fn QueryPerformanceCounter(count: *mut i64) -> i32;
}

/// Windows' performance counter now: the clock PresentMon's `--qpc_time` column uses, so the Test Lab can cut its
/// capture to exactly the frames of each zone.
#[cfg(windows)]
fn qpc() -> i64 {
    let mut n = 0i64;
    unsafe { QueryPerformanceCounter(&mut n) };
    n
}

/// On Linux the same is CLOCK_MONOTONIC in nanoseconds, the clock of the Lab's frame timer there (and .NET's Stopwatch).
#[cfg(target_os = "linux")]
fn qpc() -> i64 {
    #[repr(C)]
    struct Timespec { sec: i64, nsec: i64 }
    unsafe extern "C" {
        fn clock_gettime(clock: i32, t: *mut Timespec) -> i32;
    }
    let mut t = Timespec { sec: 0, nsec: 0 };
    unsafe { clock_gettime(1, &mut t) };
    t.sec * 1_000_000_000 + t.nsec
}

// Natives (GTA VI 1.0.2.1, `profiles/natives.1.0.2.1.json`); the argument slots read from each handler
// (docs/title-interfaces.md, "Bench route").
/// (type hash, position 2 slots, rotation 2 slots, fov f32, active, rotation order) -> camera.
const CREATE_CAMERA_WITH_PARAMS: u64 = 0xD81D_29F4_6746_6460;
/// (camera, flag).
const DESTROY_CAM: u64 = 0x2802_AEBA_B198_1F49;
/// (camera, on).
const SET_CAM_ACTIVE: u64 = 0x9EC7_FF37_78D6_A435;
/// (camera, position 2 slots, flag).
const SET_CAM_COORD: u64 = 0x611B_6219_0611_82BE;
/// (camera, rotation 2 slots, rotation order, flag).
const SET_CAM_ROT: u64 = 0xF528_78E6_9C20_597E;
/// (render, ease, ease ms, flag, flag, int).
const RENDER_SCRIPT_CAMS: u64 = 0x1B6B_D1B0_CCD7_EE98;
/// () -> bool.
const IS_SCREEN_FADED_IN: u64 = 0x0430_B50D_C806_5BD9;
/// (hour, minute, second, flag).
const SET_CLOCK_TIME: u64 = 0x04D2_1127_C5AD_3A60;
/// (weather hash, flag, flag, flag, f32 seconds, flag, flag).
const SET_WEATHER_TYPE: u64 = 0x01F6_A4A5_A6E8_B0E5;
/// (position 2 slots, velocity 2 slots).
const SET_FOCUS_POS_AND_VEL: u64 = 0x99BA_BF1D_DA09_1077;
/// ().
const CLEAR_FOCUS: u64 = 0x1B6C_1041_7933_5083;
/// (entity 2 slots, on).
const FREEZE_ENTITY_POSITION: u64 = 0x294E_68AB_8261_0485;
/// (duration_ms, flag, flag) — cancels screen fade-to-black.
const REVOKE_SCREEN_FADE_OUT: u64 = 0x4CEE_DCC2_4AA1_0604;
/// () — hides HUD / pending notification items this frame.
const DISABLE_PENDING_ITEMS_THIS_FRAME: u64 = 0xAEB8_E37D_5C57_6D96;
/// `DEFAULT_SCRIPTED_CAMERA`.
/// () -> f32: the field of view of whichever camera draws the picture (the guard: is it the flight's?).
const GET_FINAL_RENDERED_CAM_FOV: u64 = 0xE1AF_7095_FB50_8868;
const SCRIPTED_CAMERA: u64 = 0x0192_86A9;

struct Zone {
    name: String,
    seconds: f32,
    /// Its own settle time, where it has one.
    hold: Option<f32>,
    clock: Vec<(f32, u32)>,
    weather: Vec<(f32, u32)>,
    /// seconds, x, y, z, pitch, yaw.
    points: Vec<[f32; 6]>,
}

struct Route {
    name: String,
    start: f32,
    settle: f32,
    fov: f32,
    zones: Vec<Zone>,
}

enum Phase {
    /// Until the world is shown, then `start` seconds more.
    Wait(Option<Instant>),
    /// The zone held at its first point until the time.
    Settle(usize, Instant),
    /// The zone timed from the instant.
    Fly(usize, Instant),
    Done,
}

/// Whether the game's picture is there: it fades to black and back once more some seconds after the world is first shown,
/// and black pictures are drawn so fast that a flight timed through them reads too high.
#[derive(Default)]
struct Shown {
    since: Option<f32>,
}

impl Shown {
    /// Each tick, `t` on any clock in seconds: has it been there for `long` without a break?
    fn steady(&mut self, there: bool, t: f32, long: f32) -> bool {
        if !there {
            self.since = None;
            return false;
        }
        t - *self.since.get_or_insert(t) >= long
    }
}

struct State {
    route: Route,
    phase: Phase,
    cam: u64,
    ped: [u64; 2],
    last: Instant,
    /// Where the camera was last tick (for the focus's velocity).
    at: [f32; 3],
    /// Frame times of the zone being timed, ms.
    frames: Vec<f32>,
    /// Those of every zone so far.
    all: Vec<f32>,
    /// How many clock and weather lines of the zone are done.
    clock_done: usize,
    weather_done: usize,
    /// The zones a picture was taken of (`LARP_BENCH_SHOTS=1`).
    shots: usize,
    /// The guard (Linux, as the Lab's Lua flight does it): once a second while a zone is timed, is the picture drawn by the
    /// flight's camera? Known by its field of view. When the next look is due, how many looks, how many found another camera.
    look_at: f32,
    looks: usize,
    astray: usize,
    /// Whether the game's picture is there, on the clock from `born`; how often a flight began again because it went.
    shown: Shown,
    dark: bool,
    born: Instant,
    again: usize,
}

/// `LARP_BENCH_SHOTS=1`: a screenshot at the end of each zone's hold (the camera at the zone's
/// first point, 1.5 s before it is timed), through [`super::SHOT_HOOK`]: the same picture of
/// every run, to compare builds and settings by.
fn shots() -> bool {
    static ON: std::sync::OnceLock<bool> = std::sync::OnceLock::new();
    *ON.get_or_init(|| std::env::var("LARP_BENCH_SHOTS").is_ok_and(|v| v.trim() == "1"))
}

/// The guard is on in the Linux add-on (its flights are checked as the Lua ones are); the Windows one is as it was.
fn guarded() -> bool {
    cfg!(target_os = "linux")
}

static ON: AtomicBool = AtomicBool::new(false);
static STATE: Mutex<Option<State>> = Mutex::new(None);

fn parse(text: &str) -> Result<Route, String> {
    let mut route = Route { name: String::from("route"), start: 20.0, settle: 8.0, fov: 50.0, zones: Vec::new() };
    for (n, line) in text.lines().enumerate() {
        let line = line.split('#').next().unwrap_or("").trim();
        let mut w = line.split_whitespace();
        let Some(key) = w.next() else { continue };
        let rest: Vec<&str> = w.collect();
        let bad = || format!("line {}: {line}", n + 1);
        let num = |i: usize| rest.get(i).and_then(|s| s.parse::<f32>().ok()).filter(|v| v.is_finite()).ok_or_else(bad);
        match key {
            "route" => route.name = rest.join(" "),
            "start" => route.start = num(0)?.clamp(0.0, 600.0),
            "settle" => route.settle = num(0)?.clamp(0.0, 120.0),
            "fov" => route.fov = num(0)?.clamp(10.0, 120.0),
            "zone" => {
                let name = rest.first().ok_or_else(bad)?.to_string();
                let seconds = num(1)?;
                if !(1.0..=3600.0).contains(&seconds) {
                    return Err(bad());
                }
                route.zones.push(Zone { name, seconds, hold: None, clock: Vec::new(), weather: Vec::new(), points: Vec::new() });
            }
            "hold" | "clock" | "weather" | "p" => {
                let zone = route.zones.last_mut().ok_or_else(bad)?;
                match key {
                    "hold" => zone.hold = Some(num(0)?.clamp(0.0, 600.0)),
                    "clock" => zone.clock.push((num(0)?, (num(1)? as u32).min(23))),
                    "weather" => zone.weather.push((num(0)?, rest.get(1).and_then(|s| s.parse::<u32>().ok()).ok_or_else(bad)?)),
                    _ => zone.points.push([num(0)?, num(1)?, num(2)?, num(3)?, num(4)?, num(5)?]),
                }
            }
            _ => return Err(bad()),
        }
    }
    if route.zones.is_empty() {
        return Err(String::from("no zones"));
    }
    for z in &mut route.zones {
        if z.points.len() < 2 || z.points.windows(2).any(|p| p[1][0] < p[0][0]) {
            return Err(format!("zone {}: a path of two points or more, in order of time, is needed", z.name));
        }
        z.clock.sort_by(|a, b| a.0.total_cmp(&b.0));
        z.weather.sort_by(|a, b| a.0.total_cmp(&b.0));
    }
    Ok(route)
}

/// Read once as the plugin starts (`super::init`): `LARP_BENCH_ROUTE`, a route file's path.
pub(super) fn load() {
    let Some(path) = std::env::var_os("LARP_BENCH_ROUTE").filter(|p| !p.is_empty()) else { return };
    load_file(std::path::Path::new(&path));
}

/// The route of a file made ready to fly (also the stand-alone plugin's way in: `crates/larp-bench-route`).
pub(super) fn load_file(path: &std::path::Path) {
    let route = std::fs::read_to_string(path).map_err(|e| e.to_string()).and_then(|t| parse(&t));
    match route {
        Ok(route) => {
            let seconds: f32 = route.zones.iter().map(|z| z.seconds + z.hold.unwrap_or(route.settle)).sum();
            log(&format!(
                "bench route: {} loaded, {} zones, about {:.0} s once in the world",
                route.name,
                route.zones.len(),
                seconds + route.start
            ));
            record();
            let now = Instant::now();
            *STATE.lock().unwrap_or_else(std::sync::PoisonError::into_inner) = Some(State {
                route,
                phase: Phase::Wait(None),
                cam: 0,
                ped: [0, 0],
                last: now,
                at: [0.0; 3],
                frames: Vec::new(),
                all: Vec::new(),
                clock_done: 0,
                weather_done: 0,
                shots: 0,
                look_at: 0.0,
                looks: 0,
                astray: 0,
                shown: Shown::default(),
                dark: false,
                born: now,
                again: 0,
            });
            ON.store(true, Relaxed);
        }
        Err(e) => log(&format!("bench route: FAILED: {} not usable: {e}", path.display())),
    }
}

/// What a result needs to be checked against, said once as the route is loaded: the program, every switch of
/// the environment the build reads (`LARP_`, and VISE's), and the game's settings that are not at their default
/// (`settings.ini` of the title's data folder, where `LARP_DATA_DIR` names it). Lines `bench route: program`,
/// `bench route: env` and `bench route: setting`.
fn record() {
    if let Ok(exe) = std::env::current_exe() {
        let bytes = std::fs::metadata(&exe).map_or(0, |m| m.len());
        log(&format!("bench route: program {} ({bytes} bytes)", exe.display()));
    }
    let mut vars: Vec<(String, String)> =
        std::env::vars_os().filter_map(|(k, v)| Some((k.into_string().ok()?, v.to_string_lossy().into_owned()))).filter(|(k, _)| k.starts_with("LARP_") || k.starts_with("VISE_")).collect();
    vars.sort();
    for (k, v) in &vars {
        log(&format!("bench route: env {k}={v}"));
    }
    let Some(data) = std::env::var_os("LARP_DATA_DIR").filter(|d| !d.is_empty()) else { return };
    let file = std::path::Path::new(&data).join("7952987A").join("settings.ini");
    let Ok(text) = std::fs::read_to_string(&file) else { return };
    let (mut section, mut set, mut all) = (String::new(), 0, 0);
    for line in text.lines() {
        let line = line.trim();
        if let Some(name) = line.strip_prefix('[').and_then(|l| l.strip_suffix(']')) {
            section = name.to_string();
        } else if let Some((key, value)) = line.split_once('=').filter(|_| !line.starts_with(';') && !line.starts_with('#')) {
            let (key, value) = (key.trim(), value.split(';').next().unwrap_or("").trim());
            all += 1;
            if !value.eq_ignore_ascii_case("default") && !value.is_empty() {
                set += 1;
                log(&format!("bench route: setting [{section}] {key}={value}"));
            }
        }
    }
    log(&format!("bench route: settings file {}: {set} of {all} options set (the rest at the game's own value)", file.display()));
}

pub(super) fn on() -> bool {
    ON.load(Relaxed)
}

fn f(v: f32) -> u64 {
    u64::from(v.to_bits())
}

fn v3(x: f32, y: f32, z: f32) -> [u64; 2] {
    [u64::from(x.to_bits()) | (u64::from(y.to_bits()) << 32), u64::from(z.to_bits())]
}

/// Where the camera is at `t` on the path: position, pitch, yaw (the yaw turned the short way round).
fn sample(points: &[[f32; 6]], t: f32) -> ([f32; 3], f32, f32) {
    let i = points.partition_point(|p| p[0] <= t).clamp(1, points.len() - 1);
    let (a, b) = (&points[i - 1], &points[i]);
    let span = b[0] - a[0];
    let k = if span > 0.0 { ((t - a[0]) / span).clamp(0.0, 1.0) } else { 1.0 };
    let mix = |i: usize| a[i] + (b[i] - a[i]) * k;
    let turn = (b[5] - a[5] + 540.0).rem_euclid(360.0) - 180.0;
    ([mix(1), mix(2), mix(3)], mix(4), a[5] + turn * k)
}

/// The camera put at a place, and the world's streaming with it.
fn place(s: &mut State, pos: [f32; 3], pitch: f32, yaw: f32, dt: f32) {
    let p = v3(pos[0], pos[1], pos[2]);
    // GTA VI 1.0.2.1 CAMERA::SET_CAM_ROT passes vec3 directly into EulerToMatrix (radians, not degrees).
    let r = v3(pitch.to_radians(), 0.0, yaw.to_radians());
    let _ = call(SET_CAM_ACTIVE, &[s.cam, 1]);
    let _ = call(RENDER_SCRIPT_CAMS, &[1, 0, 0, 1, 0, 0]);
    let _ = call(REVOKE_SCREEN_FADE_OUT, &[0, 0, 0]);
    let _ = call(DISABLE_PENDING_ITEMS_THIS_FRAME, &[]);
    let _ = call(SET_CAM_COORD, &[s.cam, p[0], p[1], 0]);
    let _ = call(SET_CAM_ROT, &[s.cam, r[0], r[1], 2, 0]);
    let vel = if dt > 0.0 && dt < 1.0 {
        [(pos[0] - s.at[0]) / dt, (pos[1] - s.at[1]) / dt, (pos[2] - s.at[2]) / dt]
    } else {
        [0.0; 3]
    };
    // A jump between zones is no speed.
    let vel = if vel.iter().any(|v| v.abs() > 150.0) { [0.0; 3] } else { vel };
    let v = v3(vel[0], vel[1], vel[2]);
    let _ = call(SET_FOCUS_POS_AND_VEL, &[p[0], p[1], v[0], v[1]]);
    s.at = pos;
}

/// The zone's clock and weather lines due by `t`.
fn conditions(s: &mut State, zone: usize, t: f32) {
    let z = &s.route.zones[zone];
    while let Some(&(at, hour)) = z.clock.get(s.clock_done) {
        if at > t {
            break;
        }
        let _ = call(SET_CLOCK_TIME, &[u64::from(hour), 0, 0, 0]);
        s.clock_done += 1;
    }
    while let Some(&(at, hash)) = z.weather.get(s.weather_done) {
        if at > t {
            break;
        }
        if hash != 0 {
            let _ = call(SET_WEATHER_TYPE, &[u64::from(hash), 1, 0, 1, f(0.0), 0, 0]);
        }
        s.weather_done += 1;
    }
}

// Stable wire order for LTL. Keep the readable summary for older hosts.
fn result_line(zones: usize, frames: usize, seconds: f32, stats: (f32, f32, f32, f32, f32)) -> String {
    let (average, low, worst, median, p99) = stats;
    format!("bench route: result-v1|{zones}|{frames}|{seconds:.1}|{average:.1}|{low:.1}|{worst:.0}|{median:.1}|{p99:.1}|end")
}

/// Average frames a second, the 1% low (the frames a second of the slowest hundredth of the frames, together),
/// the slowest frame in ms, and the frame time's median and 99th percentile in ms.
fn numbers(frames: &[f32]) -> (f32, f32, f32, f32, f32) {
    if frames.is_empty() {
        return (0.0, 0.0, 0.0, 0.0, 0.0);
    }
    let total: f32 = frames.iter().sum();
    let mut sorted = frames.to_vec();
    sorted.sort_by(|a, b| b.total_cmp(a));
    let n = sorted.len().div_ceil(100);
    let slow: f32 = sorted[..n].iter().sum();
    // Sorted slowest first: the 99th percentile is a hundredth of the way in.
    let (median, p99) = (sorted[sorted.len() / 2], sorted[(sorted.len() / 100).min(sorted.len() - 1)]);
    (frames.len() as f32 * 1000.0 / total.max(0.001), n as f32 * 1000.0 / slow.max(0.001), sorted[0], median, p99)
}

fn enter(s: &mut State, zone: usize, now: Instant) {
    let first = s.route.zones[zone].points[0];
    if s.cam == 0 {
        let p = v3(first[1], first[2], first[3]);
        let r = v3(first[4].to_radians(), 0.0, first[5].to_radians());
        let cam = call(CREATE_CAMERA_WITH_PARAMS, &[SCRIPTED_CAMERA, p[0], p[1], r[0], r[1], f(s.route.fov), 1, 2]).map_or(0, |r| r[0] & 0xFFFF_FFFF);
        if cam == 0 || cam == 0xFFFF_FFFF {
            log("bench route: FAILED: the game gave no camera");
            finish(s);
            return;
        }
        s.cam = cam;
    }
    let _ = call(SET_CAM_ACTIVE, &[s.cam, 1]);
    let _ = call(RENDER_SCRIPT_CAMS, &[1, 0, 0, 1, 0, 0]);
    let _ = call(FREEZE_ENTITY_POSITION, &[s.ped[0], s.ped[1], 1]);
    s.clock_done = 0;
    s.weather_done = 0;
    s.at = [first[1], first[2], first[3]];
    conditions(s, zone, 0.0);
    place(s, [first[1], first[2], first[3]], first[4], first[5], 0.0);
    let z = &s.route.zones[zone];
    let hold = z.hold.unwrap_or(s.route.settle);
    log(&format!("bench route: zone {} {}: loading ({hold:.0} s), then {:.0} s", zone + 1, z.name, z.seconds));
    s.phase = Phase::Settle(zone, now + std::time::Duration::from_secs_f32(hold));
}

/// The game's own camera back, the player let go (unless LTL is about to close the run).
fn finish(s: &mut State) {
    let under_ltl = std::env::var_os("LARP_BENCH_RESULTS").is_some_and(|v| !v.is_empty());
    if s.cam != 0 && !under_ltl {
        let _ = call(SET_CAM_ACTIVE, &[s.cam, 0]);
        let _ = call(RENDER_SCRIPT_CAMS, &[0, 0, 0, 1, 0, 0]);
        let _ = call(DESTROY_CAM, &[s.cam, 0]);
        let _ = call(CLEAR_FOCUS, &[]);
        let _ = call(FREEZE_ENTITY_POSITION, &[s.ped[0], s.ped[1], 0]);
        s.cam = 0;
    }
    s.phase = Phase::Done;
    ON.store(false, Relaxed);
}

/// The picture has to have been there this long before a zone is timed.
const STEADY: f32 = 2.0;

/// Each tick from the first zone on: has the game's picture been there for a while? Says when it goes and comes back.
fn picture(s: &mut State, now: Instant) -> bool {
    // (no answer is no black picture)
    let there = call(IS_SCREEN_FADED_IN, &[]).is_none_or(|r| r[0] & 0xFF != 0);
    if there == s.dark {
        s.dark = !there;
        log(if there { "bench route: the picture is back" } else { "bench route: the game took the picture away" });
    }
    s.shown.steady(there, now.duration_since(s.born).as_secs_f32(), STEADY)
}

/// Each script tick (`super::tick`) while a route is loaded.
pub(super) fn tick() {
    let mut guard = STATE.lock().unwrap_or_else(std::sync::PoisonError::into_inner);
    let Some(s) = guard.as_mut() else { return };
    let now = Instant::now();
    let frame = now.duration_since(s.last).as_secs_f32();
    s.last = now;
    if super::HALTED.load(Relaxed) && !matches!(s.phase, Phase::Done) {
        log("bench route: FAILED: a native faulted inside the game");
        s.phase = Phase::Done;
        ON.store(false, Relaxed);
        return;
    }
    match s.phase {
        Phase::Wait(shown) => {
            let ped = call(PLAYER_PED_ID, &[]).map_or([0, 0], |r| [r[0], r[1]]);
            if ped == [0, 0] {
                s.phase = Phase::Wait(None);
                return;
            }
            s.ped = ped;
            // When start == 0, pre-position the camera and stream zone 1 behind the loading screen
            // so Jason's porch is never shown, then begin settle/timing once the screen has faded in.
            if s.route.start <= 0.0 && s.cam == 0 {
                let first = s.route.zones[0].points[0];
                let p = v3(first[1], first[2], first[3]);
                let r = v3(first[4].to_radians(), 0.0, first[5].to_radians());
                if let Some(res) = call(CREATE_CAMERA_WITH_PARAMS, &[SCRIPTED_CAMERA, p[0], p[1], r[0], r[1], f(s.route.fov), 1, 2]) {
                    let cam = res[0] & 0xFFFF_FFFF;
                    if cam != 0 && cam != 0xFFFF_FFFF {
                        s.cam = cam;
                        let _ = call(SET_CAM_ACTIVE, &[cam, 1]);
                        let _ = call(RENDER_SCRIPT_CAMS, &[1, 0, 0, 1, 0, 0]);
                        let _ = call(FREEZE_ENTITY_POSITION, &[s.ped[0], s.ped[1], 1]);
                        s.at = [first[1], first[2], first[3]];
                        place(s, s.at, first[4], first[5], 0.0);
                        log("bench route: pre-streaming zone 1 behind loading screen");
                    }
                }
            } else if s.route.start <= 0.0 && s.cam != 0 {
                let first = s.route.zones[0].points[0];
                place(s, [first[1], first[2], first[3]], first[4], first[5], frame);
            }
            let faded_in = call(IS_SCREEN_FADED_IN, &[]).is_some_and(|r| r[0] & 0xFF != 0);
            if !faded_in {
                s.phase = Phase::Wait(None);
                return;
            }
            if s.route.start <= 0.0 {
                log("bench route: screen faded in; starting zone 1");
                enter(s, 0, now);
                return;
            }
            match shown {
                None => {
                    log(&format!("bench route: the world is shown; the first zone in {:.0} s", s.route.start));
                    s.phase = Phase::Wait(Some(now));
                }
                Some(since) if now.duration_since(since).as_secs_f32() >= s.route.start => enter(s, 0, now),
                Some(_) => {}
            }
        }
        Phase::Settle(zone, until) => {
            let first = s.route.zones[zone].points[0];
            place(s, [first[1], first[2], first[3]], first[4], first[5], frame);
            if shots()
                && s.shots == zone
                && now + std::time::Duration::from_millis(1500) >= until
                && let Some(shot) = super::SHOT_HOOK.get()
            {
                s.shots = zone + 1;
                shot();
                log(&format!("bench route: zone {} {} picture", zone + 1, s.route.zones[zone].name));
            }
            let steady = picture(s, now);
            if !steady && now >= until + std::time::Duration::from_secs(60) {
                log("bench route: FAILED: the game's picture did not come back in a minute");
                finish(s);
                return;
            }
            if steady && now >= until {
                let _ = call(SET_CAM_ACTIVE, &[s.cam, 1]);
                let _ = call(RENDER_SCRIPT_CAMS, &[1, 0, 0, 1, 0, 0]);
                s.frames.clear();
                log(&format!("bench route: zone {} {} start", zone + 1, s.route.zones[zone].name));
                log(&format!("bench route: clock {} start {}", zone + 1, qpc()));
                (s.look_at, s.looks, s.astray) = (0.0, 0, 0);
                s.phase = Phase::Fly(zone, now);
            }
        }
        Phase::Fly(zone, since) => {
            let t = now.duration_since(since).as_secs_f32();
            // Black pictures are drawn so fast that the zone would read too high: it is held and timed from its start again.
            let _ = picture(s, now);
            if s.dark {
                if s.again >= 3 {
                    log("bench route: FAILED: the game's picture went black again and again during the flight");
                    finish(s);
                    return;
                }
                s.again += 1;
                log(&format!("bench route: zone {} {} begins again: the picture was black at {t:.1} s", zone + 1, s.route.zones[zone].name));
                enter(s, zone, now);
                return;
            }
            s.frames.push(frame * 1000.0);
            conditions(s, zone, t);
            let (pos, pitch, yaw) = sample(&s.route.zones[zone].points, t);
            place(s, pos, pitch, yaw, frame);
            if guarded() && t >= s.look_at {
                s.look_at += 1.0;
                s.looks += 1;
                let fov = call(GET_FINAL_RENDERED_CAM_FOV, &[]).map(|r| f32::from_bits(r[0] as u32));
                if fov.is_none_or(|v| (v - s.route.fov).abs() >= 0.05) {
                    s.astray += 1;
                }
            }
            if t >= s.route.zones[zone].seconds {
                log(&format!("bench route: clock {} end {}", zone + 1, qpc()));
                if guarded() {
                    if s.astray > 0 {
                        log(&format!("bench route: FAILED: the picture was not the flight's: at {} of {} looks another camera drew it", s.astray, s.looks));
                        finish(s);
                        return;
                    }
                    log(&format!("bench route: zone {} {}: the picture was the flight's at all {} looks", zone + 1, s.route.zones[zone].name, s.looks));
                }
                let (average, low, worst, median, p99) = numbers(&s.frames);
                log(&format!(
                    "bench route: zone {} {} end: {} frames in {t:.1} s, {average:.1} fps average, 1% low {low:.1} fps, worst frame {worst:.0} ms, median {median:.1} ms, 99th percentile {p99:.1} ms",
                    zone + 1,
                    s.route.zones[zone].name,
                    s.frames.len()
                ));
                let done = std::mem::take(&mut s.frames);
                s.all.extend(done);
                if zone + 1 < s.route.zones.len() {
                    enter(s, zone + 1, now);
                } else {
                    let stats = numbers(&s.all);
                    let (average, low, worst, median, p99) = stats;
                    let seconds: f32 = s.all.iter().sum::<f32>() / 1000.0;
                    log(&result_line(s.route.zones.len(), s.all.len(), seconds, stats));
                    log(&format!(
                        "bench route: finished: {} zones, {} frames in {seconds:.1} s, {average:.1} fps average, 1% low {low:.1} fps, worst frame {worst:.0} ms, median {median:.1} ms, 99th percentile {p99:.1} ms",
                        s.route.zones.len(),
                        s.all.len()
                    ));
                    finish(s);
                }
            }
        }
        Phase::Done => {}
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn result_v1_is_stable() {
        let frames = [20.0; 100];
        assert_eq!(result_line(1, frames.len(), 2.0, numbers(&frames)),
            "bench route: result-v1|1|100|2.0|50.0|50.0|20|20.0|20.0|end");
    }

    #[test]
    fn the_picture_is_steady_only_after_the_last_fade() {
        let mut s = Shown::default();
        assert!(!s.steady(true, 0.0, 2.0));
        assert!(s.steady(true, 2.0, 2.0));
        // Black again: the time counts from when it is back.
        assert!(!s.steady(false, 3.0, 2.0));
        assert!(!s.steady(true, 4.0, 2.0));
        assert!(!s.steady(true, 5.9, 2.0));
        assert!(s.steady(true, 6.0, 2.0));
    }

    #[test]
    fn a_route_file_is_read() {
        let r = parse("route test\nstart 5\nzone a 60 # one\nhold 30\nclock 30 22\nclock 0 12\nweather 0 1632247697\np 0 1 2 3 0 170\np 60 11 2 3 0 -170\n").unwrap();
        assert_eq!((r.name.as_str(), r.start, r.zones.len()), ("test", 5.0, 1));
        assert_eq!(r.zones[0].clock, vec![(0.0, 12), (30.0, 22)]);
        assert_eq!(r.zones[0].hold, Some(30.0));
        let (pos, _, yaw) = sample(&r.zones[0].points, 30.0);
        assert!((pos[0] - 6.0).abs() < 1e-3);
        // 170 to -170 turns through 180, not back through 0.
        assert!((yaw - 180.0).abs() < 1e-3);
        assert!(parse("zone a 60\np 0 1 2 3 0 0\n").is_err());
        assert!(parse("p 0 1 2 3 0 0\n").is_err());
    }

    #[test]
    fn the_one_percent_low_is_the_slowest_hundredth() {
        let mut frames = vec![10.0_f32; 198];
        frames.extend([50.0, 50.0]);
        let (average, low, worst, median, p99) = numbers(&frames);
        // The two slow frames are the slowest hundredth itself: the 99th percentile is the next one down.
        assert!((median - 10.0).abs() < 0.01 && (p99 - 10.0).abs() < 0.01);
        frames.push(50.0);
        assert!((numbers(&frames).4 - 50.0).abs() < 0.01);
        assert!((average - 200.0 * 1000.0 / 2080.0).abs() < 0.01);
        assert!((low - 20.0).abs() < 0.01);
        assert!((worst - 50.0).abs() < 0.01);
    }
}
