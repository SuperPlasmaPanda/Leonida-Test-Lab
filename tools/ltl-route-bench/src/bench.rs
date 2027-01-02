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
//!   fov <degrees>        (50); within a zone: that zone's own
//!   begin <seconds>      the first zone timed when the game's own clock says this, which wind, water and people go by, however long loading took;
//!                        each later zone at a moment of its own that follows from it
//!   area <radius>        the world round the first point asked for while the zone is held; the log says when it was loaded, or that it was not
//!   same <seed>          what the game does by chance held or begun from the seed: its own people and cars at fixed places, gusts, clouds, the sea, people's sizes
//!   still                each zone's hour and weather (one line of each, at 0) held, on dry ground, and looked at every second: a run they move in fails; the player stands
//!   still <hour> <hash>  a route with no zone: only that is done, while something else flies (the Lab's deck spin)
//!   watch                writes down everybody and every vehicle near the camera (scene/watch.rs), for places/faults.py: costs fps, not for a run that counts
//!   watch full           and twice in each zone everything the game keeps about those nearest to it, for places/full.py
//!   trial                to try a route out: what would fail the flight is said (`trial: ...`) and it goes on, so one flight shows it all
//!   traffic fixed        the game's own cars and people off, the route's `car` lines instead: the same every run
//!   gently <per second>  the route's own cars and people made one after the other, not all in one moment
//!   traffic none         the game's own cars, boats and people off, and none instead
//!   traffic record       the game's own cars and people, written to the log as `car` and `person` lines (to make a route with `traffic fixed`)
//!   car <model>          a car, by its model's 64-bit hash (`person <model> [outfit]`: a person; with any, the game's own people are off too)
//!   k <at seconds> <x> <y> <z> <pitch> <roll> <yaw>     where it is then, in radians, one moment or more, in order; the seconds
//!                        go on from zone to zone (of two zones of 30 s, 40 is 10 s into the second): the same cars serve every place
//!   seat <seat> <model> <outfit>      who sits in that car (-1: the driver); a car that drives and has none written down gets a driver anyway
//!   does <from second> <activity> <x> <y> <z> <yaw>     from then on that person is at one of the game's activities (lies, sits, sells
//!                        something), by its hash, at that place; activity 0: at none, they stand or go along their `k`s
//!   zone <name> <seconds>
//!   spin <turns>         the game's own camera turned round the player instead of a path, and written to the log as `p` lines
//!   hold <seconds>       this zone's own settle time
//!   player [seconds]     the player is in the picture of this zone, standing where the save left them; elsewhere they go along with the
//!                        camera, unseen (with `same`)
//!   own                  the `car` and `person` lines from here to the next zone are this zone's own, their seconds from its start: as it
//!                        comes, those of the zones before it are taken away and these made. Where the game does not let cars go (scene.rs, Fleet::leave),
//!                        they are put where it has its own, each of the same model where there is one. A zone without the word
//!                        goes on with those there are
//!   from <seconds>       ... whose time is at this second again as it begins
//!   clock <at seconds> <hour>
//!   weather <at seconds> <hash>
//!   p <at seconds> <x> <y> <z> <pitch> <yaw>     the path, two points or more, in order

use super::scene::{self, Car, far_show::{FarCar, FarShow}, Fleet, Kind, Sky, Still, Tape};
use super::chain::{Chain, times};
use super::{call, log, PLAYER_PED_ID};
use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, Ordering::Relaxed};
use std::time::{Duration, Instant};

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
/// (name of the order, duration_ms, a number of the game's) — cancels a fade-to-black; 0: one without a name.
const REVOKE_SCREEN_FADE_OUT: u64 = 0x4CEE_DCC2_4AA1_0604;
/// () — hides HUD / pending notification items this frame.
const DISABLE_PENDING_ITEMS_THIS_FRAME: u64 = 0xAEB8_E37D_5C57_6D96;
/// (heading, pitch), of the game's own camera, relative to the player.
const CUT_GAMEPLAY_CAM_TO_RELATIVE_HEADING_AND_PITCH: u64 = 0x19A2_2EB7_9460_2C16;
/// () -> position; (rotation order) -> rotation: of whichever camera draws the picture.
pub(super) const GET_FINAL_RENDERED_CAM_COORD: u64 = 0x13D4_BE90_ACAD_1FDA;
pub(super) const GET_FINAL_RENDERED_CAM_ROT: u64 = 0x7A22_D935_9FD9_7A42;
/// () -> f32: the field of view of whichever camera draws the picture (the guard: is it the flight's?).
pub(super) const GET_FINAL_RENDERED_CAM_FOV: u64 = 0xE1AF_7095_FB50_8868;
/// `DEFAULT_SCRIPTED_CAMERA`.
const SCRIPTED_CAMERA: u64 = 0x0192_86A9;

/// (position 2 slots, f32 radius, flags) -> whether the game took it (not while it switches players).
const LOAD_SCENE_START_SPHERE: u64 = 0x40D0_E830_AEC0_755A;
/// () -> bool: everything that was asked for is in.
const IS_LOAD_SCENE_LOADED: u64 = 0xA3F8_F868_F6F6_08E4;
/// (). (Not `NEW_LOAD_SCENE_STOP`, which only clears a timer.)
const LOAD_SCENE_STOP: u64 = 0x63C1_863C_A574_FEE6;

struct Zone {
    name: String,
    seconds: f32,
    /// Its own settle time, where it has one.
    hold: Option<f32>,
    /// Its own cars and people, in place of those of the zones before it.
    own: Option<Vec<Car>>,
    /// The second of the cars' and people's time it begins at, where that is not when the zone before it ended.
    from: Option<f32>,
    /// Its own field of view, where it has one.
    fov: Option<f32>,
    /// Turns of the game's own camera instead of a path (to write a path down from).
    spin: Option<f32>,
    /// The player stands where the save left them, to be seen.
    player: bool,
    /// And crosses their arms then (seconds).
    arms: Option<f32>,
    clock: Vec<(f32, u32)>,
    weather: Vec<(f32, u32)>,
    /// The traffic lights of the junctions around, as they were recorded.
    lights: Vec<scene::Junction>,
    /// The cars far away that are no vehicles.
    far: Vec<FarCar>,
    /// seconds, x, y, z, pitch, yaw.
    points: Vec<[f32; 6]>,
}

/// Whose cars are on the road: the game's own; ours alone, the same every run; the game's, written down as they go.
#[derive(Debug, Clone, Copy, PartialEq)]
enum Traffic {
    Game,
    Fixed,
    None,
    Record,
}

impl Traffic {
    /// The game's own are off.
    fn ours(self) -> bool {
        matches!(self, Traffic::Fixed | Traffic::None)
    }
}

struct Route {
    traffic: Traffic,
    still: bool,
    trial: bool,
    /// Everything near the camera is written down in each frame (scene/watch.rs): not in a run that counts.
    watch: bool,
    /// And twice in each zone all the game keeps about those nearest to it.
    full: bool,
    gently: Option<f32>,
    begin: Option<f32>,
    area: Option<f32>,
    same: Option<u32>,
    /// Of a route with no zone: the hour and the weather to hold.
    only: Option<(u32, u32)>,
    cars: Vec<Car>,
    name: String,
    start: f32,
    settle: f32,
    fov: f32,
    zones: Vec<Zone>,
}

enum Phase {
    /// Until the world is shown, then `start` seconds more.
    Wait(Option<Instant>),
    /// The route's own cars being made, before the first zone's settle.
    Cars(usize),
    /// The zone held at its first point until the time.
    Settle(usize, Instant),
    /// The zone timed from the instant.
    Fly(usize, Instant),
    /// The zone is over and its picture goes dark, from the instant on: then the next one.
    Leave(usize, Instant),
    /// No zone: the time and the weather held until the game closes.
    Hold,
    Done,
}

impl Phase {
    /// Before a zone is timed: also when one begins again.
    fn waiting(&self) -> bool {
        matches!(self, Phase::Wait(_) | Phase::Cars(_) | Phase::Settle(..))
    }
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

/// How long the first zone is held so that it is timed at `begin` of the game's clock, when all is ready at `ready` of it: `least` seconds are enough for that. With less left it
/// is held for `settle`, and by how much that made it late.
fn wait(begin: Option<f32>, ready: f32, settle: f32, least: f32) -> (f32, f32) {
    match begin.map(|b| b - ready) {
        Some(left) if left >= least => (left, 0.0),
        Some(left) => (settle, settle - left),
        None => (settle, 0.0),
    }
}

/// The world round a zone's first point: not asked for (or answered), or asked for at a time.
#[derive(Clone, Copy, PartialEq)]
enum Area {
    No,
    Asked(f32),
}

impl Area {
    /// What there is to say at `t`: once, when it is loaded or when there is no more time to wait.
    fn look(&mut self, t: f32, loaded: bool, over: bool) -> Option<String> {
        let Area::Asked(since) = *self else { return None };
        if !loaded && !over {
            return None;
        }
        *self = Area::No;
        Some(format!("the area was {} after {:.1} s", if loaded { "loaded" } else { "NOT loaded" }, t - since))
    }
}

/// More than a zone's hold there is between two zones' moments on the game's clock: what a slow last frame or a picture that
/// is not steady yet takes from it.
const SPARE: f32 = 3.0;

/// A zone with cars and people of its own may take so much longer: they are made then. What isn't needed of it is left out (`shorten`);
/// more than it and the hold, and the log says how late the zone began.
const MAKING: f32 = 45.0;

impl Route {
    /// Where the next `car` line belongs: to the zone it stands in, when that has its own.
    fn newest(&mut self) -> &mut Vec<Car> {
        self.zones.last_mut().and_then(|z| z.own.as_mut()).unwrap_or(&mut self.cars)
    }

    /// Whether the player goes along with the camera.
    fn along(&self) -> bool {
        self.same.is_some() || self.traffic == Traffic::Record
    }

    /// The cars' own time as a zone begins: from the start of the zone they came with, or the last `from`.
    fn cars_at(&self, zone: usize) -> f32 {
        let since = self.zones[..=zone].iter().rposition(|z| z.own.is_some() || z.from.is_some()).unwrap_or(0);
        self.before(zone) - self.before(since) + self.zones[since].from.unwrap_or(0.0)
    }

    /// Where the camera is and looks, ten times a second, for as long as the cars made for this zone are used: through the zones after it
    /// that bring none of their own, too. (With the first zone's only, cars in plain view of a later one were moved as if nobody saw them.)
    fn seen_by_these_cars(&self, zone: usize) -> scene::View {
        let more = self.zones[zone + 1..].iter().take_while(|z| z.own.is_none() && z.from.is_none()).count();
        let zones = &self.zones[zone..=zone + more];
        let mut view = Vec::new();
        for (i, z) in zones.iter().enumerate() {
            let (n, last) = ((z.seconds * 10.0).round() as usize, i == more);
            view.extend((0..n + usize::from(last)).map(|n| sample(&z.points, n as f32 / 10.0)).map(|(p, _, yaw)| [p[0], p[1], -yaw.to_radians().sin(), yaw.to_radians().cos()]));
        }
        view
    }

    /// The seconds of the zones before this one.
    fn before(&self, zone: usize) -> f32 {
        self.zones[..zone].iter().map(|z| z.seconds).sum()
    }

    fn hold(&self, zone: usize) -> f32 {
        self.zones[zone].hold.unwrap_or(self.settle)
    }

    fn fov(&self, zone: usize) -> f32 {
        self.zones[zone].fov.unwrap_or(self.fov)
    }

    /// When a zone is timed, on the game's clock: the first at `begin`, a later one so long after it that its hold is over in every run.
    fn begins(&self, zone: usize) -> Option<f32> {
        self.begin.map(|b| b + self.before(zone) + (1..=zone).map(|z| self.hold(z) + SPARE + if self.zones[z].own.is_some() { MAKING } else { 0.0 }).sum::<f32>())
    }
}

struct State {
    /// Where the player stood, and the way they looked, before they were taken along with the camera.
    from: Option<([f32; 3], f32)>,
    /// Whether the player goes along with the camera now, unseen; none: not touched yet.
    along: Option<bool>,
    route: Route,
    phase: Phase,
    cam: u64,
    /// The field of view the camera was made with.
    cam_fov: f32,
    ped: [u64; 2],
    /// The game's clock at the last tick of a zone (ms).
    clock: u32,
    /// Since when that clock has stood still, and the ticks that came meanwhile.
    still: Option<(Instant, u32)>,
    last: Instant,
    /// Where the camera was last tick (for the focus's velocity).
    at: [f32; 3],
    /// Frame times of the zone being timed, ms.
    frames: Vec<f32>,
    /// How long the game's own update of each of them took.
    chain: Chain,
    /// Those of every zone so far.
    all: Vec<f32>,
    /// How many clock and weather lines of the zone are done.
    clock_done: usize,
    /// Whether what the game draws over the picture is hidden, once that is known.
    display: Option<bool>,
    /// Whether the sounds of what is hidden are silent (scene::silence_messages); None: not asked yet.
    silent: Option<bool>,
    /// How many sounds of messages were not played (scene::kept_silent), and the lines about them: written once no zone is timed.
    kept: [u32; 4],
    kept_lines: Vec<String>,
    /// Whether the player says nothing (scene::hush); None: not asked yet.
    hushed: Option<bool>,
    weather_done: usize,
    /// The zones a picture was taken of (`LARP_BENCH_SHOTS=1`).
    shots: usize,
    /// The guard (Linux, as the Lab's Lua flight does it): once a second while a zone is timed, is the picture drawn by the
    /// flight's camera? Known by its field of view. When the next look is due, how many looks, how many found another camera.
    look_at: f32,
    looks: usize,
    astray: usize,
    /// When the player still has to cross their arms in this zone.
    arms: Option<f32>,
    /// The hour and the weather that are held, and when to look at them next.
    held: Option<Still>,
    held_at: Instant,
    /// The route's own cars, or the game's as they are written down.
    fleet: Option<Fleet>,
    tape: Tape,
    /// Whether the game's picture is there, on the clock from `born`; how often a zone began again because it went.
    shown: Shown,
    /// Since when the player's person is the same one: the game changes it while it loads, and nothing is made or taken away then.
    player: Shown,
    dark: bool,
    born: Instant,
    /// The game's clock at which the zone that is held is timed; and what was asked of the world round it.
    begin_at: Option<f32>,
    /// How far the zone's wait has come (scene::approach): every frame is of one length from its second step to the timing.
    way: scene::Way,
    /// The clock was set forward to the end of the zone's wait, or that was tried; since when the zone waits; and since when it is
    /// ready to be timed but for the picture.
    set_on: bool,
    /// When the first zone's was set forward the first time (forward()).
    room: Option<Instant>,
    /// Since when the game's own second black is waited for ([`early`]), whether it came, and since when it is over.
    early: Option<Instant>,
    /// Since when the game's save is waited for before its clocks are set.
    saving: Option<Instant>,
    no_early: bool,
    blacked: bool,
    black_over: Option<Instant>,
    /// The Lab keeps the picture black until the first zone is ready ([`show`]).
    hidden: bool,
    /// The picture goes dark (true) or comes back since then; dark from the end of one zone to the next one's place.
    curtain: Option<(bool, Instant)>,
    /// How far the picture has come back (s).
    opened: f32,
    /// Whether the game was silent behind that dark, once it was tried.
    muted: Option<i32>,
    /// How long a frame takes in this game, in seconds ([`pace`]), and the frame that was counted from, and when.
    pace: Option<f32>,
    counted: Option<(i64, Instant)>,
    settled: Instant,
    due: Option<Instant>,
    area: Area,
    again: usize,
    /// Since when the game is asked for the next zone's camera and gives none.
    asking: Option<Instant>,
    /// How often a junction's traffic lights had to be set in this zone.
    lights: usize,
    /// The recorder's: the junctions of this zone, in its own seconds.
    junctions: Vec<scene::Junction>,
    /// The next moment of a spin that is written down, and those that are.
    note_at: f32,
    notes: String,
    watch: scene::watch::Watch,
    far: FarShow,
}

/// `LARP_BENCH_SHOTS=1`: a screenshot at the end of each zone's hold (the camera at the zone's
/// first point, 1.5 s before it is timed), through [`super::SHOT_HOOK`]: the same picture of
/// every run, to compare builds and settings by.
fn shots() -> bool {
    static ON: std::sync::OnceLock<bool> = std::sync::OnceLock::new();
    *ON.get_or_init(|| std::env::var("LARP_BENCH_SHOTS").is_ok_and(|v| v.trim() == "1"))
}

/// While a zone is timed the game counts so many seconds for each frame, however long it takes to draw it: for our own try only
/// (LARP_BENCH_STEP=20, in ms). Then two runs show the very same frames, but the game runs faster or slower than it plays.
fn step() -> Option<f32> {
    static STEP: std::sync::OnceLock<Option<f32>> = std::sync::OnceLock::new();
    *STEP.get_or_init(|| step_of(&std::env::var("LARP_BENCH_STEP").unwrap_or_default()))
}

fn step_of(ms: &str) -> Option<f32> {
    ms.trim().parse::<f32>().ok().filter(|ms| (4.0..=100.0).contains(ms)).map(|ms| ms / 1000.0)
}

/// How far a zone is after `frames` frames and `seconds`.
fn time_of(step: Option<f32>, frames: usize, seconds: f32) -> f32 {
    step.map_or(seconds, |step| frames as f32 * step)
}

/// All cars and people are looked at in every second of the timing, to prove runs the same: our own tests ask for it (LARP_BENCH_LOOKS=1).
/// Else as the timing begins and as it ends: a look takes up to 2.5 ms, in a frame that is timed.
fn each_second() -> bool {
    static ON: std::sync::OnceLock<bool> = std::sync::OnceLock::new();
    *ON.get_or_init(|| std::env::var("LARP_BENCH_LOOKS").is_ok_and(|v| v.trim() == "1"))
}

/// Whether that look is due in second `n` of `seconds`.
fn looks_now(each: bool, n: usize, t: f32, seconds: f32) -> bool {
    each || n == 0 || t >= seconds
}

/// The guard is on in the Linux add-on (its flights are checked as the Lua ones are); the Windows one is as it was.
fn guarded() -> bool {
    cfg!(target_os = "linux")
}

static ON: AtomicBool = AtomicBool::new(false);
static STATE: Mutex<Option<State>> = Mutex::new(None);

fn parse(text: &str) -> Result<Route, String> {
    let mut route = Route { traffic: Traffic::Game, still: false, trial: false, watch: false, full: false, gently: None, begin: None, area: None, same: None, only: None, cars: Vec::new(), name: String::from("route"), start: 20.0, settle: 8.0, fov: 50.0, zones: Vec::new() };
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
            "fov" => {
                let fov = num(0)?.clamp(10.0, 120.0);
                match route.zones.last_mut() {
                    Some(zone) => zone.fov = Some(fov),
                    None => route.fov = fov,
                }
            }
            "trial" => route.trial = true,
            "begin" => route.begin = Some(Some(num(0)?).filter(|v| (1.0..=1200.0).contains(v)).ok_or_else(bad)?),
            "area" => route.area = Some(Some(num(0)?).filter(|v| (1.0..=5000.0).contains(v)).ok_or_else(bad)?),
            "same" => route.same = Some(rest.first().and_then(|s| s.parse().ok()).ok_or_else(bad)?),
            "gently" => route.gently = Some(num(0)?.clamp(0.5, 60.0)),
            "watch" if cfg!(feature = "watch") => {
                route.watch = true;
                route.full = rest.first() == Some(&"full");
            }
            "still" => {
                route.still = true;
                if !rest.is_empty() {
                    let weather = rest.get(1).and_then(|s| s.parse::<u32>().ok()).filter(|&w| w != 0).ok_or_else(bad)?;
                    route.only = Some(((num(0)? as u32).min(23), weather));
                }
            }
            "traffic" => {
                route.traffic = match rest.first() {
                    Some(&"fixed") => Traffic::Fixed,
                    Some(&"none") => Traffic::None,
                    Some(&"record") => Traffic::Record,
                    _ => return Err(bad()),
                }
            }
            "player" => {
                let zone = route.zones.last_mut().ok_or_else(bad)?;
                zone.player = true;
                zone.arms = if rest.is_empty() { None } else { Some(num(0)?) };
            }
            "from" => route.zones.last_mut().ok_or_else(bad)?.from = Some(Some(num(0)?).filter(|v| (0.0..=1200.0).contains(v)).ok_or_else(bad)?),
            "own" => route.zones.last_mut().ok_or_else(bad)?.own = Some(Vec::new()),
            "car" | "person" => route.newest().push(Car { kind: if key == "car" { Kind::Car } else { Kind::Person }, model: rest.first().and_then(|s| s.parse().ok()).ok_or_else(bad)?, outfit: if key == "car" { 0 } else { rest.get(1).map_or(Some(0), |s| s.parse().ok()).ok_or_else(bad)? }, look: if key == "car" { rest[1..].iter().map(|s| s.parse().ok()).collect::<Option<_>>().ok_or_else(bad)? } else { Vec::new() }, keys: Vec::new(), does: Vec::new(), seats: Vec::new(), lamps: Vec::new(), whole: false, stays: false, tall: 0.0, nobody: false, fine: scene::Fine::default() }),
            "seat" => {
                let seat = (rest.first().and_then(|s| s.parse().ok()).ok_or_else(bad)?, rest.get(1).and_then(|s| s.parse().ok()).ok_or_else(bad)?, rest.get(2).and_then(|s| s.parse().ok()).ok_or_else(bad)?);
                route.newest().last_mut().ok_or_else(bad)?.seats.push(seat);
            }
            "stays" => route.newest().last_mut().ok_or_else(bad)?.stays = true,
            "open" => route.newest().last_mut().ok_or_else(bad)?.fine.open = rest.iter().map(|s| s.parse().ok()).collect::<Option<_>>().ok_or_else(bad)?,
            "dirt" => route.newest().last_mut().ok_or_else(bad)?.fine.dirt = Some(num(0)?),
            "wet" => route.newest().last_mut().ok_or_else(bad)?.fine.wet = Some(num(0)?),
            "siren" => route.newest().last_mut().ok_or_else(bad)?.fine.siren = true,
            "nobody" => route.newest().last_mut().ok_or_else(bad)?.nobody = true,
            "tall" => route.newest().last_mut().ok_or_else(bad)?.tall = num(0)?,
            "whole" => route.newest().last_mut().ok_or_else(bad)?.whole = true,
            "lamps" => {
                let lamps = (num(0)?, [num(1)? > 0.0, num(2)? > 0.0, num(3)? > 0.0, num(4)? > 0.0]);
                route.newest().last_mut().ok_or_else(bad)?.lamps.push(lamps);
            }
            "does" => {
                let what = rest.get(1).and_then(|s| s.parse().ok()).ok_or_else(bad)?;
                let does = scene::Does { from: num(0)?, what, at: [num(2)?, num(3)?, num(4)?], yaw: num(5)? };
                route.newest().last_mut().ok_or_else(bad)?.does.push(does);
            }
            "k" => {
                let key = [num(0)?, num(1)?, num(2)?, num(3)?, num(4)?, num(5)?, num(6)?];
                route.newest().last_mut().ok_or_else(bad)?.keys.push(key);
            }
            "zone" => {
                let name = rest.first().ok_or_else(bad)?.to_string();
                let seconds = num(1)?;
                if !(1.0..=3600.0).contains(&seconds) {
                    return Err(bad());
                }
                route.zones.push(Zone { name, seconds, hold: None, own: None, from: None, fov: None, spin: None, player: false, arms: None, clock: Vec::new(), weather: Vec::new(), lights: Vec::new(), far: Vec::new(), points: Vec::new() });
            }
            "far" => route.zones.last_mut().filter(|z| z.far.len() < scene::far_show::MOST).ok_or_else(bad)?.far.push(FarCar::read(&rest).ok_or_else(bad)?),
            "f" => {
                let key = [num(0)?, num(1)?, num(2)?, num(3)?, num(4)?, num(5)?, num(6)?];
                route.zones.last_mut().and_then(|z| z.far.last_mut()).ok_or_else(bad)?.keys.push(key);
            }
            "hold" | "spin" | "clock" | "weather" | "lights" | "p" => {
                let zone = route.zones.last_mut().ok_or_else(bad)?;
                match key {
                    "hold" => zone.hold = Some(num(0)?.clamp(0.0, 600.0)),
                    "spin" => zone.spin = Some(num(0)?),
                    "clock" => zone.clock.push((num(0)?, (num(1)? as u32).min(23))),
                    "weather" => zone.weather.push((num(0)?, rest.get(1).and_then(|s| s.parse::<u32>().ok()).ok_or_else(bad)?)),
                    "lights" => zone.lights.push(scene::Junction { id: rest.first().and_then(|s| s.parse().ok()).ok_or_else(bad)?, from: num(1)?, at: rest.get(2).and_then(|s| s.parse().ok()).ok_or_else(bad)? }),
                    _ => zone.points.push([num(0)?, num(1)?, num(2)?, num(3)?, num(4)?, num(5)?]),
                }
            }
            _ => return Err(bad()),
        }
    }
    if route.only.is_some() {
        if !route.zones.is_empty() || !route.cars.is_empty() || route.traffic != Traffic::Game {
            return Err(String::from("`still` with an hour and a weather stands alone"));
        }
        return Ok(route);
    }
    if route.same.is_some() && route.traffic == Traffic::Record {
        return Err(String::from("`same` stops the game's own cars and people, which `traffic record` writes down"));
    }
    if route.zones.is_empty() {
        return Err(String::from("no zones"));
    }
    if route.still && !route.zones.iter().all(|z| matches!((&z.clock[..], &z.weather[..]), (&[(0.0, _)], &[(0.0, 1..)]))) {
        return Err(String::from("`still` needs one `clock` and one `weather` in each zone, at 0"));
    }
    let all = || route.cars.iter().chain(route.zones.iter().filter_map(|z| z.own.as_ref()).flatten());
    if (route.traffic == Traffic::Fixed) == all().next().is_none() {
        return Err(String::from("`traffic fixed` and `car` lines go together"));
    }
    if route.traffic != Traffic::Fixed && route.zones.iter().any(|z| z.own.is_some()) || route.zones.iter().any(|z| z.own.is_some() && z.points.is_empty()) {
        return Err(String::from("`own` needs `traffic fixed`, and the zone's place (`p`)"));
    }
    if all().any(|c| c.keys.is_empty() || c.keys.windows(2).any(|k| k[1][0] < k[0][0])) {
        return Err(String::from("a car needs its places (`k`), in order of time"));
    }
    if route.start <= 0.0 && route.zones[0].spin.is_some() {
        return Err(String::from("a spin needs the world shown first (`start`)"));
    }
    if route.traffic.ours() && route.zones[0].points.is_empty() {
        return Err(String::from("`traffic none` and `traffic fixed` need the first zone's place (`p`), in a spin too"));
    }
    for z in &mut route.zones {
        if z.spin.is_none() && (z.points.len() < 2 || z.points.windows(2).any(|p| p[1][0] < p[0][0])) {
            return Err(format!("zone {}: a path of two points or more, in order of time, is needed", z.name));
        }
        z.clock.sort_by(|a, b| a.0.total_cmp(&b.0));
        z.weather.sort_by(|a, b| a.0.total_cmp(&b.0));
    }
    Ok(route)
}

/// The route to fly: `LTL_BENCH_ROUTE`, which only this add-on reads, else `LARP_BENCH_ROUTE`. Some builds fly the latter by
/// themselves, and would fly beside the add-on.
pub fn route_file() -> Option<std::ffi::OsString> {
    ["LTL_BENCH_ROUTE", "LARP_BENCH_ROUTE"].iter().find_map(|name| std::env::var_os(name).filter(|v| !v.is_empty()))
}

/// Read once as the plugin starts (`super::init`): a route file's path (`super::route_file`).
pub(super) fn load() {
    let Some(path) = route_file() else { return };
    load_file(std::path::Path::new(&path));
}

/// The route of a file made ready to fly (also the stand-alone plugin's way in: `crates/larp-bench-route`).
pub(super) fn load_file(path: &std::path::Path) {
    let route = std::fs::read_to_string(path).map_err(|e| e.to_string()).and_then(|t| parse(&t));
    match route {
        Ok(route) => {
            let last = route.zones.len().saturating_sub(1);
            let seconds = (0..route.zones.len()).map(|z| route.zones[z].seconds + route.hold(z)).sum::<f32>().max(route.begins(last).map_or(0.0, |b| b + route.zones[last].seconds));
            log(&format!(
                "bench route: {} loaded, {} zones, about {:.0} s once in the world",
                route.name,
                route.zones.len(),
                seconds + route.start
            ));
            record();
            let now = Instant::now();
            *STATE.lock().unwrap_or_else(std::sync::PoisonError::into_inner) = Some(State {
                from: None,
                along: None,
                route,
                phase: Phase::Wait(None),
                cam: 0,
                cam_fov: 0.0,
                ped: [0, 0],
                last: now,
                clock: 0,
                still: None,
                at: [0.0; 3],
                frames: Vec::new(),
                chain: Chain::default(),
                all: Vec::new(),
                clock_done: 0,
                display: None,
                silent: None,
                hushed: None,
                kept: scene::kept_silent(),
                kept_lines: Vec::new(),
                weather_done: 0,
                shots: 0,
                look_at: 0.0,
                looks: 0,
                astray: 0,
                arms: None,
                held: None,
                held_at: now,
                fleet: None,
                tape: Tape::default(),
                shown: Shown::default(),
                player: Shown::default(),
                dark: false,
                born: now,
                begin_at: None,
                way: scene::Way::Far,
                set_on: false,
                room: None,
                early: None,
                saving: None,
                no_early: false,
                blacked: false,
                black_over: None,
                hidden: false,
                curtain: None,
                opened: 0.0,
                muted: None,
                pace: None,
                counted: None,
                settled: Instant::now(),
                due: None,
                area: Area::No,
                again: 0,
                asking: None,
                lights: 0,
                junctions: Vec::new(),
                note_at: 0.0,
                notes: String::new(),
                watch: Default::default(),
                far: Default::default(),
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

pub(super) fn f(v: f32) -> u64 {
    u64::from(v.to_bits())
}

pub(super) fn v3(x: f32, y: f32, z: f32) -> [u64; 2] {
    [u64::from(x.to_bits()) | (u64::from(y.to_bits()) << 32), u64::from(z.to_bits())]
}

/// Where the camera is at `t` on the path: position, pitch, yaw (the yaw turned the short way round).
fn sample(points: &[[f32; 6]], t: f32) -> ([f32; 3], f32, f32) {
    // (a spin has one place only)
    if let [p] = points {
        return ([p[1], p[2], p[3]], p[4], p[5]);
    }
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
    if s.along == Some(true) {
        scene::take_along(s.ped, pos, 0.0);
    }
}

/// The player as this zone has them: along with the camera and unseen, or back where the save left them, to be seen. Not before the
/// world is shown: until then the game itself still puts them in their place.
fn player(s: &mut State, zone: usize) {
    if !s.route.along() {
        return;
    }
    let (from, yaw) = *s.from.get_or_insert_with(|| scene::stands_at(s.ped));
    let along = !s.route.zones[zone].player;
    if !along {
        scene::take_along(s.ped, from, yaw);
    }
    scene::lift(s.ped, along);
    let _ = call(FREEZE_ENTITY_POSITION, &[s.ped[0], s.ped[1], 1]);
    if s.along.replace(along) != Some(along) {
        log(&if along { String::from("bench route: the player goes along with the camera, unseen") } else { format!("bench route: the player is in the picture, at {:.2} {:.2} {:.2}", from[0], from[1], from[2]) });
    }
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

/// Whether the game's clock says what it said at the tick before.
fn same_frame(last: &mut u32, clock: u32) -> bool {
    std::mem::replace(last, clock) == clock
}

/// So long the game's clock may stand still in a zone (seconds).
const STILL: f32 = 2.0;

/// Whether the game stands still (its menu, a halt) and isn't just drawing one long frame: scripts go on being asked meanwhile, and in
/// one frame that is a few times at most.
fn stands_still(seconds: f32, ticks: u32) -> bool {
    seconds > STILL && ticks >= 30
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

/// The game's own camera turned to where it is at `t` of a spin; its place in the picture written down four times a second.
fn spin(s: &mut State, zone: usize, t: f32, note: bool) {
    let z = &s.route.zones[zone];
    let turned = z.spin.unwrap_or(0.0) * std::f32::consts::TAU * (t / z.seconds).clamp(0.0, 1.0);
    let heading = (turned + std::f32::consts::PI).rem_euclid(std::f32::consts::TAU) - std::f32::consts::PI;
    let _ = call(CUT_GAMEPLAY_CAM_TO_RELATIVE_HEADING_AND_PITCH, &[f(heading), f(0.0)]);
    let _ = call(DISABLE_PENDING_ITEMS_THIS_FRAME, &[]);
    if !note || t < s.note_at {
        return;
    }
    s.note_at = t + 0.25;
    let read = |hash, args: &[u64]| call(hash, args).map(|r| [r[0] as u32, (r[0] >> 32) as u32, r[1] as u32].map(f32::from_bits));
    if let (Some(p), Some(r), Some(v)) = (read(GET_FINAL_RENDERED_CAM_COORD, &[]), read(GET_FINAL_RENDERED_CAM_ROT, &[2]), read(GET_FINAL_RENDERED_CAM_FOV, &[])) {
        s.notes += &format!("p {t:.2} {:.3} {:.3} {:.3} {:.3} {:.3} # roll {:.3}, fov {:.2}\n", p[0], p[1], p[2], r[0].to_degrees(), r[2].to_degrees(), r[1].to_degrees(), v[0]);
    }
}

/// Something that makes the flight count for nothing: it ends here, but for a trial. True when it did.
fn fail(s: &mut State, why: &str) -> bool {
    if s.route.trial {
        log(&format!("bench route: trial: {why}"));
        return false;
    }
    log(&format!("bench route: FAILED: {why}"));
    finish(s);
    true
}

/// (before anything is set: what the save itself brings)
fn own_sky(s: &State) {
    if s.route.still {
        log(&format!("bench route: the game's own: {}", Sky::read().map_or(String::from("not to be read"), |sky| sky.to_string())));
    }
}

/// Whether the game's clocks may be set forward. (Set in the middle of a save, the game most likely took it for one that failed: a page about it
/// covered the picture and stopped everything.) A save takes a moment; one that never ends is not waited for.
fn saved(s: &mut State, saving: bool, now: Instant) -> bool {
    if !saving {
        s.saving = None;
        return true;
    }
    if s.saving.is_none() {
        log("bench route: the game is saving: its clocks are set after that, or 5 s from now");
    }
    now.duration_since(*s.saving.get_or_insert(now)) >= SAVE
}

const SAVE: std::time::Duration = std::time::Duration::from_secs(5);

/// The game's second black, some seconds after its first picture, goes by its clock (seen: it came within a second of the clock set
/// forward). So that is done with the first picture, and the hour and the weather are set then: the Lab keeps the first black on the
/// picture until the second is over (OwnWayIn.cs), and the city comes in once. Nothing is made yet. True: go on.
fn early(s: &mut State, shown: bool, now: Instant) -> bool {
    let (Some(_), Some(at), true) = (s.route.same, s.route.begins(0), s.route.start <= 0.0 && s.cam != 0) else { return shown };
    if s.no_early {
        return shown;
    }
    let Some(since) = s.early else {
        if shown && saved(s, scene::saving(), now) {
            own_sky(s);
            if s.route.still {
                hold(s, s.route.zones[0].clock[0].1, s.route.zones[0].weather[0].1, now);
            } else {
                conditions(s, 0, 0.0);
            }
            match scene::clocks_on(((at - ROOM - MAKING) * 1000.0) as u32) {
                Some(by) => {
                    log(&format!("bench route: the game's clocks were set forward by {by} ms with the first picture"));
                    s.early = Some(now);
                    s.hidden = scene::keep_picture();
                    if s.hidden {
                        log("bench route: the picture stays black until the cars and people are there");
                    }
                }
                // (they are not known: as it was)
                None => s.no_early = true,
            }
        }
        return s.no_early;
    };
    s.blacked |= !shown;
    if shown && s.blacked && s.black_over.is_none() {
        s.black_over = Some(now);
        log("bench route: the game's second black is over");
    }
    shown && (s.blacked || now.duration_since(since) > NO_BLACK)
}

/// So long the second black is waited for; and the picture is black no longer than this, however long the cars take (the Lab lets go
/// some seconds later, should this here have stopped).
const NO_BLACK: std::time::Duration = std::time::Duration::from_secs(3);
const HELD: std::time::Duration = std::time::Duration::from_secs(30);

/// The picture is there from now on: it comes as at each later place.
fn show(s: &mut State, why: &str) {
    if std::mem::take(&mut s.hidden) {
        s.curtain = Some((false, Instant::now()));
        s.opened = 0.0;
        log(&format!("bench route: {why}: the picture is shown"));
    }
}

/// So long the picture takes to go dark after a zone, and to come back at the next one's place (s).
const FADE: f32 = 0.4;
const FADE_IN: f32 = 0.7;
/// A place's first frames take long: each brings the picture no further back than this (s), so it comes back evenly.
const FADE_STEP: f32 = 0.04;

/// How dark the picture is so long into that.
fn darkness(closing: bool, seconds: f32) -> f32 {
    let x = (seconds / if closing { FADE } else { FADE_IN }).clamp(0.0, 1.0);
    let eased = x * x * (3.0 - 2.0 * x);
    if closing { eased } else { 1.0 - eased }
}

/// Each tick: the picture as dark as it is to be now. It is never kept dark for longer than [`HELD`].
fn curtain(s: &mut State, now: Instant, frame: f32) {
    let Some((closing, since)) = s.curtain else { return };
    let mut seconds = now.duration_since(since).as_secs_f32();
    if !closing {
        // (and it is there in good time before the timing, however slow they are)
        s.opened = (s.opened + frame.min(FADE_STEP)).max(seconds - 1.0);
        seconds = s.opened;
    }
    if closing && seconds > HELD.as_secs_f32() {
        open_curtain(s, "it was dark for long", now);
    } else if !closing && seconds >= FADE_IN {
        no_curtain(s);
    } else if !scene::dark(darkness(closing, seconds)) {
        no_curtain(s);
        log("bench route: the picture can't be made dark in this game");
    } else if closing && seconds >= FADE {
        // (cars and people are made there: that is not to be heard)
        let muted = Some(scene::sound(false));
        if muted != s.muted {
            s.muted = muted;
            log(match muted {
                Some(1) => "bench route: no sound while the picture is dark",
                Some(2) => "bench route: the game has its sound off itself",
                _ => "bench route: the game's sound can't be put off",
            });
        }
    }
}

fn open_curtain(s: &mut State, why: &str, now: Instant) {
    if matches!(s.curtain, Some((true, _))) {
        s.curtain = Some((false, now));
        s.opened = 0.0;
        scene::sound(true);
        log(&format!("bench route: {why}: the picture comes back"));
    }
}

/// The game's own picture at once.
fn no_curtain(s: &mut State) {
    if s.curtain.take().is_some() {
        scene::dark(0.0);
        scene::sound(true);
    }
}

/// The camera goes on as it went while the picture gets dark, `t` seconds after the zone's end.
fn onward(s: &mut State, zone: usize, t: f32, frame: f32) {
    let z = &s.route.zones[zone];
    if z.spin.is_some() {
        spin(s, zone, z.seconds, false);
        return;
    }
    let ((end, pitch, yaw), (was, was_pitch, was_yaw)) = (sample(&z.points, z.seconds), sample(&z.points, z.seconds - t));
    let turn = (yaw - was_yaw + 540.0).rem_euclid(360.0) - 180.0;
    place(s, std::array::from_fn(|i| 2.0 * end[i] - was[i]), 2.0 * pitch - was_pitch, yaw + turn, frame);
}

/// The route's own cars first, where it has them; then the zone.
fn begin(s: &mut State, now: Instant) {
    if s.early.is_none() && !s.no_early {
        own_sky(s);
    }
    if let Some((hour, weather)) = s.route.only {
        hold(s, hour, weather, now);
        s.phase = Phase::Hold;
        return;
    }
    if let Some(seed) = s.route.same {
        scene::same(seed);
    }
    player(s, 0);
    if s.route.traffic.ours() {
        scene::clear();
        make_cars(s, 0, now);
        s.phase = Phase::Cars(0);
    } else {
        enter(s, 0, now);
    }
}

/// The cars and people a zone comes with, in place of those there are: the cars are the same ones where the game does not let them go.
fn make_cars(s: &mut State, zone: usize, now: Instant) {
    let first = s.route.zones[zone].points[0];
    let cars = s.route.zones[zone].own.as_ref().unwrap_or(&s.route.cars);
    let (old, kept) = s.fleet.take().map(Fleet::leave).unwrap_or_default();
    let said = if zone == 0 { String::from("the game's own traffic is off") } else { format!("zone {}: {} cars and people of the zones before it are taken away, {} cars are used again", zone + 1, old.len(), kept.len()) };
    let view = s.route.seen_by_these_cars(zone);
    // (a later zone's are made behind the camera, which looks up)
    let back = if zone > 0 { first[5].to_radians().sin_cos() } else { (0.0, 0.0) };
    let mut fleet = Fleet::new(cars, old, kept, view, s.route.gently, s.route.same.is_some(), [first[1] + BACK * back.0, first[2] - BACK * back.1, first[3]], now);
    // (SceneLog.cs reads this line)
    log(&format!("bench route: {said}; making {} cars", fleet.many()));
    fleet.looks_each = each_second();
    s.fleet = Some(fleet);
}

/// So far behind the camera of a later zone its cars and people are made (m): out of the picture of `look_up`, as high as they are.
const BACK: f32 = 200.0;

/// How long the game is asked for a camera between two zones.
const ASKING: Duration = Duration::from_secs(5);

/// How steeply `look_up` looks (degrees).
const UP: f32 = 80.0;

/// At the zone's first point, but at the sky: while its cars and people are made nobody sees them appear, and the place loads.
fn look_up(s: &mut State, zone: usize) {
    let [_, x, y, z, _, yaw] = s.route.zones[zone].points[0];
    place(s, [x, y, z], UP, yaw, 0.0);
}

/// A later zone's place is not in the picture until the world round it is in and its clock was set forward: then it is timed [`SHOWN`] later.
fn unseen(s: &State, zone: usize) -> bool {
    zone > 0 && !s.set_on && s.begin_at.is_some() && s.route.same.is_some() && s.route.zones[zone].spin.is_none()
}

/// From one zone to the next. One with cars of its own has them made first, with the camera there already, so that the place loads meanwhile.
fn next(s: &mut State, zone: usize, now: Instant) {
    // (each place has its own three tries, and begins at its own moment however often one before it began again)
    s.again = 0;
    if s.asking.is_none() {
        player(s, zone);
    }
    if s.route.zones[zone].own.is_none() {
        enter(s, zone, now);
        return;
    }
    if s.route.zones[zone].spin.is_none() && !camera(s, zone) {
        // (the picture stays dark and the phase is still `Leave`: asked again at the next tick. Tequila 0.8.1 once gave none for the deck, and the run was lost)
        let since = *s.asking.get_or_insert_with(|| {
            log("bench route: the game gave no camera: asked again");
            now
        });
        if now.duration_since(since) > ASKING {
            log("bench route: FAILED: the game gave no camera");
            finish(s);
        }
        return;
    }
    if let Some(since) = s.asking.take() {
        log(&format!("bench route: the game gave a camera after {:.2} s", now.duration_since(since).as_secs_f32()));
    }
    if s.route.zones[zone].spin.is_none() {
        look_up(s, zone);
    }
    if s.route.still {
        let (hour, weather) = (s.route.zones[zone].clock[0].1, s.route.zones[zone].weather[0].1);
        hold(s, hour, weather, now);
    }
    // (the same line as in `settle`, for the overlay: which zone comes, and how long it can take)
    log(&loading(&s.route.zones[zone], zone, MAKING + s.route.hold(zone), s.route.same.is_some()));
    make_cars(s, zone, now);
    s.phase = Phase::Cars(zone);
}

/// at_most: what isn't needed of the wait is left out (`shorten`), so the overlay has nothing to count down from yet.
fn loading(z: &Zone, zone: usize, hold: f32, at_most: bool) -> String {
    format!("bench route: zone {} {}: loading ({}{hold:.0} s), then {:.0} s", zone + 1, z.name, if at_most { "at most " } else { "" }, z.seconds)
}

/// The camera that draws a zone, at its first point: the one there is, or a new one where there is none or the zone has
/// another field of view. False: the game gave none.
fn camera(s: &mut State, zone: usize) -> bool {
    let (first, fov, old) = (s.route.zones[zone].points[0], s.route.fov(zone), s.cam);
    if old == 0 || s.cam_fov != fov {
        let p = v3(first[1], first[2], first[3]);
        let r = v3(first[4].to_radians(), 0.0, first[5].to_radians());
        let cam = call(CREATE_CAMERA_WITH_PARAMS, &[SCRIPTED_CAMERA, p[0], p[1], r[0], r[1], f(fov), 1, 2]).map_or(0, |r| r[0] & 0xFFFF_FFFF);
        if cam == 0 || cam == 0xFFFF_FFFF {
            return false;
        }
        (s.cam, s.cam_fov) = (cam, fov);
    }
    let _ = call(SET_CAM_ACTIVE, &[s.cam, 1]);
    let _ = call(RENDER_SCRIPT_CAMS, &[1, 0, 0, 1, 0, 0]);
    if old != 0 && old != s.cam {
        let _ = call(SET_CAM_ACTIVE, &[old, 0]);
        let _ = call(DESTROY_CAM, &[old, 0]);
    }
    let _ = call(FREEZE_ENTITY_POSITION, &[s.ped[0], s.ped[1], 1]);
    s.at = [first[1], first[2], first[3]];
    place(s, s.at, first[4], first[5], 0.0);
    true
}

fn enter(s: &mut State, zone: usize, now: Instant) {
    player(s, zone);
    if s.route.zones[zone].spin.is_some() {
        // (after a zone with a path: the picture goes back to the game's own camera, the one a spin turns)
        if s.cam != 0 {
            let _ = call(SET_CAM_ACTIVE, &[s.cam, 0]);
            let _ = call(RENDER_SCRIPT_CAMS, &[0, 0, 0, 1, 0, 0]);
        }
        let _ = call(FREEZE_ENTITY_POSITION, &[s.ped[0], s.ped[1], 1]);
        s.clock_done = 0;
        s.weather_done = 0;
        s.note_at = 0.0;
        settle(s, zone, now);
        return;
    }
    if !camera(s, zone) {
        log("bench route: FAILED: the game gave no camera");
        finish(s);
        return;
    }
    s.clock_done = 0;
    s.weather_done = 0;
    settle(s, zone, now);
    if unseen(s, zone) {
        look_up(s, zone);
    }
}

fn hold(s: &mut State, hour: u32, weather: u32, now: Instant) {
    scene::hold_still(hour, weather);
    s.held = Some(Still::new(hour, weather));
    s.held_at = now + std::time::Duration::from_secs(1);
}

/// (LockedTest.cs reads this line: such a run is not the same as the others)
fn tell_late(zone: usize, late: f32) {
    let what = if zone == 0 { String::from("the flight") } else { format!("zone {}", zone + 1) };
    log(&format!("bench route: {what} starts {late:.1} s late: loading or making the cars took too long"));
}

fn settle(s: &mut State, zone: usize, now: Instant) {
    if s.route.still {
        let (hour, weather) = (s.route.zones[zone].clock[0].1, s.route.zones[zone].weather[0].1);
        hold(s, hour, weather, now);
        scene::stand(s.ped, true);
    } else {
        conditions(s, zone, 0.0);
    }
    let z = &s.route.zones[zone];
    let (settle, begins) = (s.route.hold(zone), s.route.begins(zone));
    // (not when it begins again)
    let clock = if s.again == 0 && begins.is_some() { scene::game_clock() } else { None };
    // (the rest of a locked test's wait is left out once the world is in, so it needs no more than that takes. A flight whose cars came
    // late had 18 s left and not 62: it waited for all 62 then, was timed at another moment, and nothing was made ready before it)
    let least = if s.route.same.is_some() { settle.min(LONGEST) } else { settle };
    let (hold, late) = clock.map_or((settle, 0.0), |ms| wait(begins, ms as f32 / 1000.0, settle, least));
    s.begin_at = begins.filter(|_| clock.is_some() && late == 0.0);
    if late > 0.0 {
        tell_late(zone, late);
    }
    log(&loading(z, zone, hold, s.route.same.is_some()));
    s.phase = Phase::Settle(zone, now + std::time::Duration::from_secs_f32(hold));
    s.set_on = false;
    s.room = s.black_over.take();
    s.due = None;
    s.settled = now;
    if s.route.same.is_some() {
        super::memory::give_back();
    }
    free_frames(s);
    let _ = scene::draws();   // (looked for now, not right before the timing)
    if let Some(fleet) = &mut s.fleet {
        fleet.drive(s.route.cars_at(zone), None, scene::LEAD_IN);
    }
    s.far.show(&s.route.zones[zone].far, s.route.cars_at(zone));
    ask_area(s, zone, now);
}

/// The world round the zone's first point (of a spin: round the camera) asked for, where the route wants it.
fn ask_area(s: &mut State, zone: usize, now: Instant) {
    let Some(radius) = s.route.area else { return };
    let at = match s.route.zones[zone].points.first() {
        Some(p) => Some(v3(p[1], p[2], p[3])),
        None => call(GET_FINAL_RENDERED_CAM_COORD, &[]).map(|r| [r[0], r[1]]),
    };
    if at.and_then(|p| call(LOAD_SCENE_START_SPHERE, &[p[0], p[1], f(radius), 0])).is_some_and(|r| r[0] & 0xFF != 0) {
        s.area = Area::Asked(now.duration_since(s.born).as_secs_f32());
    } else {
        log("bench route: the area was NOT loaded: the game did not take the order");
    }
}

/// Each tick while the zone is held: is it in? `over`: the timing starts now, whether or not.
fn area(s: &mut State, now: Instant, over: bool) {
    if s.area == Area::No {
        return;
    }
    let loaded = call(IS_LOAD_SCENE_LOADED, &[]).is_some_and(|r| r[0] & 0xFF != 0);
    if let Some(said) = s.area.look(now.duration_since(s.born).as_secs_f32(), loaded, over) {
        log(&format!("bench route: {said}"));
        let _ = call(LOAD_SCENE_STOP, &[]);
    }
}

/// So much of the first zone's wait is left when its clock is set forward at `waited` seconds of it: it is timed [`SHOWN`] after its
/// picture came, but never without the steps of scene::approach.
fn rest(waited: f32) -> f32 {
    (SHOWN - waited).max(scene::STEPS)
}

/// The game takes its picture away for some 4 seconds soon after the first zone's clock was set forward (seen in every run that did
/// so): so much is left of the wait then, that it is back before the timing.
const ROOM: f32 = 30.0;
/// It is taken away within so long, if it is.
const COMES: f32 = 1.8;

/// What is left of the zone's wait when its clock is set forward now, if it is; `waited` seconds of it are over. A later zone comes into
/// the picture at that very moment (`unseen`). The first zone's goes
/// forward twice: with [`ROOM`] left, and `since` seconds after that, once the picture has stayed (`steady`), to the last steps.
fn forward(zone: usize, waited: f32, since: Option<f32>, steady: bool) -> Option<f32> {
    match since {
        None if zone == 0 => Some(ROOM),
        Some(t) if !steady || t < COMES => None,
        None => Some(SHOWN),
        Some(_) => Some(rest(waited)),
    }
}

/// Each tick while a zone waits for its moment on the game's clock: once the world is in, the rest of the wait is for nothing, and
/// the game's clocks are set forward. The timing is at the same moment in every run, however long the loading took. A game whose
/// clocks are not known waits as long as the route says.
fn shorten(s: &mut State, zone: usize, steady: bool, now: Instant) {
    let (Some(_), Some(at), Some(ms), false) = (s.route.same, s.begin_at, scene::game_clock(), s.set_on) else {
        show(s, "the wait can't be made shorter");
        return;
    };
    let waited = now.duration_since(s.settled).as_secs_f32();
    if s.area != Area::No && waited < LONGEST {
        return;
    }
    // (not when it is too late to wait: the timing begins at its moment)
    if at - ms as f32 / 1000.0 > ROOM && !saved(s, scene::saving(), now) {
        return;
    }
    // (the game drops an order for a driver at times, and one is asked for again only after the last of the others came: at night once
    // the timing was there before)
    if waited < LONGEST && at - ms as f32 / 1000.0 > LONGEST + SHOWN && s.fleet.as_ref().is_some_and(Fleet::drivers_to_come) {
        return;
    }
    if s.room.is_some() {
        // (waited for: only the picture)
        s.due = if steady { None } else { s.due.or(Some(now)) };
    }
    let (left, told) = if s.hidden {
        // (all is there behind the black: from here on it is seen, and timed so long after)
        // (and it was seen how long its frames take: until then the black only stays a second longer)
        if !steady || s.pace.is_none() && waited < PACED {
            return;
        }
        show(s, "all is there");
        (last_steps(s.pace), SHOWN)
    } else {
        let Some(left) = forward(zone, waited, s.room.map(|t| now.duration_since(t).as_secs_f32()), steady) else { return };
        if zone > 0 { (last_steps(s.pace), SHOWN) } else { (left, left) }
    };
    let by = scene::clocks_on(((at - left) * 1000.0) as u32);
    if let Some(by) = by {
        log(&format!("bench route: the game's clocks were set forward by {by} ms: the rest of the wait is left out"));
    }
    if zone == 0 && s.room.is_none() {
        s.room = Some(now);
        return;
    }
    s.set_on = true;
    // (the Lab's overlay counts down from here)
    log(&format!("bench route: zone {} {}: timed in {:.0} s", zone + 1, s.route.zones[zone].name, if by.is_some() { told } else { at - ms as f32 / 1000.0 }));
}

/// Every frame is as long as it takes again. False: that could not be put back.
fn free_frames(s: &mut State) -> bool {
    s.way = scene::Way::Far;
    scene::frame_length(None)
}

/// The game's own camera back, the player let go (unless LTL is about to close the run).
fn finish(s: &mut State) {
    super::hold_lines(false);
    let under_ltl = std::env::var_os("LARP_BENCH_RESULTS").is_some_and(|v| !v.is_empty());
    if let Some(fleet) = &mut s.fleet {
        fleet.halt();
    }
    s.far.none();
    s.kept_lines.drain(..).for_each(|line| log(&line));
    show(s, "the flight is over");
    no_curtain(s);
    free_frames(s);
    if s.cam != 0 && !under_ltl {
        let _ = call(SET_CAM_ACTIVE, &[s.cam, 0]);
        let _ = call(RENDER_SCRIPT_CAMS, &[0, 0, 0, 1, 0, 0]);
        let _ = call(DESTROY_CAM, &[s.cam, 0]);
        let _ = call(CLEAR_FOCUS, &[]);
        let _ = call(FREEZE_ENTITY_POSITION, &[s.ped[0], s.ped[1], 0]);
        s.cam = 0;
    }
    if !under_ltl && s.route.traffic.ours() {
        scene::release();
    }
    if let Some((from, yaw)) = s.from.take().filter(|_| !under_ltl) {
        s.along = None;
        scene::take_along(s.ped, from, yaw);
        scene::lift(s.ped, false);
    }
    if !under_ltl && s.route.same.is_some() {
        scene::not_same();
        scene::speak_again(s.ped);
    }
    if !under_ltl && s.route.still {
        scene::let_go();
        if s.route.only.is_none() {
            scene::stand(s.ped, false);
        }
    }
    if s.area != Area::No {
        let _ = call(LOAD_SCENE_STOP, &[]);
        s.area = Area::No;
    }
    s.phase = Phase::Done;
    ON.store(false, Relaxed);
}

/// A zone is timed so many seconds after its picture came, when the world is in by then.
pub(super) const SHOWN: f32 = 5.0;

/// No longer than this is waited for the first [`pace`] (a game that does not tell the number of its frames has none).
const PACED: f32 = 2.5;

/// What has to be left of the game's clock for that. For the last [`SHOWN`] of it the game counts a 30th of a second for each frame
/// (scene::approach), however long it takes to draw it; before that its clock is ours.
fn last_steps(pace: Option<f32>) -> f32 {
    pace.map_or(SHOWN, |p| {
        let long = p * scene::RATE;
        if long > 1.0 { (SHOWN / long).max(scene::STEPS) } else { SHOWN + SHOWN * (1.0 - long) }
    })
}

/// Each tick in which the game draws what a zone shows: about once a second, how long its frames take.
fn pace(s: &mut State, now: Instant) {
    let Some(number) = scene::frame_number() else { return };
    let Some((from, since)) = s.counted else {
        s.counted = Some((number, now));
        return;
    };
    let seconds = now.duration_since(since).as_secs_f32();
    if seconds >= 1.0 {
        // (a count that stood still for longer is from before the wait)
        if seconds < 2.0 && number > from {
            s.pace = Some(seconds / (number - from) as f32);
        }
        s.counted = Some((number, now));
    }
}

/// The world round a zone is waited for no longer than this (the log says then that it was not in).
const LONGEST: f32 = 15.0;

/// A zone that is ready waits so long for a black picture to come back, then the flight ends and says so.
const DARK: std::time::Duration = std::time::Duration::from_secs(15);

/// The numbers of chance are begun anew each tick for this long before a zone is timed.
const CHANCE: std::time::Duration = std::time::Duration::from_millis(250);

/// The picture has to have been there this long before a zone is timed.
const STEADY: f32 = 2.0;

/// The player's person has to be the same one for so many seconds before the first car.
const PLAYER: f32 = 1.0;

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

/// The camera of the zone at `t`: on its path, or the game's own turned.
fn aim(s: &mut State, zone: usize, t: f32, dt: f32, timed: bool) {
    if s.route.zones[zone].spin.is_some() {
        spin(s, zone, t, timed);
        return;
    }
    let (pos, pitch, yaw) = sample(&s.route.zones[zone].points, t);
    place(s, pos, pitch, yaw, dt);
}

/// Each script tick (`super::tick`) while a route is loaded.
pub(super) fn tick() {
    let mut guard = STATE.lock().unwrap_or_else(std::sync::PoisonError::into_inner);
    let Some(s) = guard.as_mut() else { return };
    // (VISE asks once a game script, up to 240 times a second: two ticks can fall into one frame, and that frame would be counted twice.
    // The game's clock stands still within a frame.)
    if let (Phase::Fly(..), Some(clock)) = (&s.phase, scene::game_clock()) && same_frame(&mut s.clock, clock) {
        let (since, ticks) = *s.still.insert(s.still.map_or((Instant::now(), 1), |(since, ticks)| (since, ticks + 1)));
        if stands_still(since.elapsed().as_secs_f32(), ticks) {
            log(&format!("bench route: STOPPED: the game stood still for {STILL:.0} s during the flight (its menu, or it was halted)"));
            finish(s);
        }
        return;
    }
    s.still = None;
    let now = Instant::now();
    let frame = now.duration_since(s.last).as_secs_f32();
    s.last = now;
    if super::HALTED.load(Relaxed) && !matches!(s.phase, Phase::Done) {
        log("bench route: FAILED: a native faulted inside the game");
        s.kept_lines.drain(..).for_each(|line| log(&line));
        s.far.none();
        show(s, "the flight is over");
        no_curtain(s);
        free_frames(s);
        if s.route.same.is_some() {
            scene::not_same();
        }
        s.phase = Phase::Done;
        ON.store(false, Relaxed);
        return;
    }
    if s.early.is_some_and(|since| now.duration_since(since) > HELD) {
        show(s, "it was black for long");
    }
    curtain(s, now, frame);
    if s.route.traffic.ours() && !matches!(s.phase, Phase::Done) {
        scene::quiet();
    }
    if s.route.same.is_some() && !matches!(s.phase, Phase::Done) {
        scene::same_tick(s.phase.waiting(), s.fleet.as_ref().is_some_and(Fleet::making));
        if !matches!(s.phase, Phase::Wait(_)) || s.early.is_some() {
            let hidden = scene::hide_display();
            if hidden != s.display && hidden.is_some() {
                s.display = hidden;
                log(if hidden == Some(true) { "bench route: money, map and messages are hidden" } else { "bench route: money, map and messages can't be hidden in this game" });
            }
            let silent = Some(scene::silence_messages());
            if silent != s.silent {
                s.silent = silent;
                log(if silent == Some(true) { "bench route: the sounds of messages are silent" } else { "bench route: the sounds of messages can't be silenced in this game" });
            }
            let kept = scene::kept_silent();
            s.kept_lines.extend(scene::newly_silent(s.kept, kept));
            s.kept = kept;
            if !matches!(s.phase, Phase::Fly(..)) {
                s.kept_lines.drain(..).for_each(|line| log(&line));
            }
            let hushed = Some(scene::hush(s.ped));
            if hushed != s.hushed {
                s.hushed = hushed;
                log(if hushed == Some(true) { "bench route: the player says nothing" } else { "bench route: the player can't be silenced in this game" });
            }
        }
    }
    if matches!(s.phase, Phase::Settle(..) | Phase::Fly(..))
        && let Some(fleet) = &mut s.fleet
    {
        fleet.sweep(now, s.phase.waiting());
    }
    match s.phase {
        Phase::Wait(shown) => {
            let ped = call(PLAYER_PED_ID, &[]).map_or([0, 0], |r| [r[0], r[1]]);
            let settled = s.player.steady(ped != [0, 0] && ped == s.ped, now.duration_since(s.born).as_secs_f32(), PLAYER);
            s.ped = ped;
            if ped == [0, 0] {
                s.phase = Phase::Wait(None);
                return;
            }
            // When start == 0, pre-position the camera and stream zone 1 behind the loading screen
            // so Jason's porch is never shown, then begin settle/timing once the screen has faded in.
            if s.route.only.is_some() {
                // (no camera of ours)
            } else if s.route.start <= 0.0 && s.cam == 0 {
                if camera(s, 0) {
                    scene::models(&s.route.cars);
                    log("bench route: pre-streaming zone 1 behind loading screen");
                    if let Some(seed) = s.route.same.filter(|_| s.route.traffic.ours()) {
                        scene::hold_back(seed);
                    }
                }
            } else if s.route.start <= 0.0 && s.cam != 0 {
                let first = s.route.zones[0].points[0];
                place(s, [first[1], first[2], first[3]], first[4], first[5], frame);
            }
            let faded_in = call(IS_SCREEN_FADED_IN, &[]).is_some_and(|r| r[0] & 0xFF != 0);
            if !early(s, faded_in, now) || !settled {
                s.phase = Phase::Wait(None);
                return;
            }
            if s.route.start <= 0.0 {
                log("bench route: screen faded in; starting zone 1");
                begin(s, now);
                return;
            }
            match shown {
                None => {
                    log(&format!("bench route: the world is shown; the first zone in {:.0} s", s.route.start));
                    s.phase = Phase::Wait(Some(now));
                }
                Some(since) if now.duration_since(since).as_secs_f32() >= s.route.start => begin(s, now),
                Some(_) => {}
            }
        }
        Phase::Cars(zone) => {
            if zone > 0 && s.route.zones[zone].spin.is_none() {
                look_up(s, zone);
            } else if s.cam != 0 {
                aim(s, zone, 0.0, frame, false);
            }
            if zone > 0 {
                hold_on(s, now);
            } else {
                // (so that it has been there for long enough once the cars are)
                let _ = picture(s, now);
            }
            match s.fleet.as_mut().map(|fleet| fleet.make(now)) {
                Some(Ok(false)) => {}
                Some(Err(e)) => {
                    if !fail(s, &e) {
                        enter(s, zone, now);
                    }
                }
                _ => {
                    log("bench route: every car is there");
                    if scene::lights(0.0, &[]).is_none() {
                        log("bench route: the traffic lights are the game's own: this game's junctions are not known");
                    }
                    enter(s, zone, now);
                }
            }
        }
        Phase::Settle(zone, planned) => {
            // (the game's clock stops at times while ours goes on: what is left is asked of it each tick)
            let until = match (s.begin_at, scene::game_clock()) {
                (Some(at), Some(ms)) => now + std::time::Duration::from_secs_f32((at - ms as f32 / 1000.0).max(0.0)),
                _ => planned,
            };
            if unseen(s, zone) && now + std::time::Duration::from_secs_f32(SHOWN) < until {
                look_up(s, zone);
            } else {
                aim(s, zone, 0.0, frame, false);
            }
            // (seen from here on, and timed SHOWN later)
            if s.set_on || now + std::time::Duration::from_secs_f32(SHOWN) >= until {
                open_curtain(s, "all is there", now);
            }
            hold_on(s, now);
            if s.hidden {
                pace(s, now);
            }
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
            shorten(s, zone, steady, now);
            if let (Some(seed), Some(at), Some(ms)) = (s.route.same, s.begin_at, scene::game_clock()) {
                let rest = at - ms as f32 / 1000.0;
                let way = scene::approach(s.way, seed, rest, s.ped, s.fleet.as_mut());
                // (from when it is known how long it takes yet: nobody stands about stiffly while the place is in the picture)
                if s.set_on && let Some(fleet) = &mut s.fleet {
                    fleet.drive(s.route.cars_at(zone), Some(s.at), rest.max(0.0));
                }
                s.far.show(&s.route.zones[zone].far, s.route.cars_at(zone));
                if s.route.watch && s.set_on && rest <= SHOWN {
                    s.watch.look(-rest, s.fleet.as_ref());
                }
                s.way = way;
            }
            if let Some(seed) = s.route.same.filter(|_| now + CHANCE >= until) {
                scene::chance(seed);
            }
            area(s, now, steady && now >= until);
            if now >= until && s.due.is_none() {
                s.due = Some(now);
            }
            if !steady && s.due.is_some_and(|due| now >= due + DARK) {
                log(&format!("bench route: FAILED: the game's picture stayed black for {} s after the zone was to be timed", DARK.as_secs()));
                finish(s);
                return;
            }
            if s.route.watch && s.route.traffic == Traffic::Record && steady {
                // (as long before the timing as ours are watched)
                let rest = until.saturating_duration_since(now).as_secs_f32();
                if rest > 0.0 && rest <= SHOWN {
                    s.watch.look(-rest, None);
                }
            }
            if s.route.traffic == Traffic::Record && steady && s.route.zones[zone].spin.is_none() {
                let rest = until.saturating_duration_since(now).as_secs_f32();
                // (the picture came late: what was written down is not from right before the timing)
                if now > until + std::time::Duration::from_millis(250) {
                    s.tape = Tape::default();
                } else if rest > 0.0 && rest <= scene::LEAD_IN && let Err(e) = s.tape.step(s.route.before(zone) - rest, s.at) {
                    log(&format!("bench route: FAILED: {e}"));
                    finish(s);
                    return;
                }
            }
            if steady && now >= until {
                log(&scene::draws_now("start", s.at));
                if !free_frames(s) {
                    log("bench route: FAILED: the game's own way of measuring a frame could not be put back");
                    finish(s);
                    return;
                }
                if let Some(step) = step() {
                    let done = scene::frame_length(Some(step));
                    log(&format!("bench route: a try, not to be compared: each frame counts as {:.1} ms{}", step * 1000.0, if done { "" } else { ", but this game can't" }));
                }
                // (the picture came back only after the planned moment)
                if let (Some(at), Some(ms)) = (s.begin_at, scene::game_clock()) {
                    let late = ms as f32 / 1000.0 - at;
                    if late > 0.25 {
                        tell_late(zone, late);
                    }
                }
                // (a spin is filmed by the game's own camera: `enter`)
                if s.cam != 0 && s.route.zones[zone].spin.is_none() {
                    let _ = call(SET_CAM_ACTIVE, &[s.cam, 1]);
                    let _ = call(RENDER_SCRIPT_CAMS, &[1, 0, 0, 1, 0, 0]);
                }
                if s.route.same.is_some() {
                    player(s, zone);
                    // (what the player does while they stand depends on when they began to)
                    scene::stand(s.ped, true);
                    s.arms = s.route.zones[zone].arms;
                }
                no_curtain(s);
                s.frames.clear();
                s.chain = Chain::default();
                s.lights = 0;
                log(&format!("bench route: zone {} {} start", zone + 1, s.route.zones[zone].name));
                log(&format!("bench route: clock {} start {}", zone + 1, qpc()));
                if let Some(ms) = scene::game_clock() {
                    log(&format!("bench route: the game's own clock was at {ms} ms"));
                }
                (s.look_at, s.looks, s.astray) = (0.0, 0, 0);
                s.held = s.held.as_ref().map(Still::wants).map(|(hour, weather)| Still::new(hour, weather));
                s.held_at = now;
                s.phase = Phase::Fly(zone, now);
                super::hold_lines(true);
            }
        }
        Phase::Fly(zone, since) => {
            let t = time_of(step(), s.frames.len() + 1, now.duration_since(since).as_secs_f32());
            // Black pictures are drawn so fast that the zone would read too high: it is held and timed from its start again.
            let _ = picture(s, now);
            if s.dark {
                if s.again >= 3 {
                    log("bench route: FAILED: the game's picture went black again and again during the flight");
                    finish(s);
                    return;
                }
                s.again += 1;
                super::hold_lines(false);
                log(&format!("bench route: zone {} {} begins again: the picture was black at {t:.1} s", zone + 1, s.route.zones[zone].name));
                s.tape = Tape::default();
                s.junctions.clear();
                s.watch = Default::default();
                s.notes.clear();
                free_frames(s);
                enter(s, zone, now);
                return;
            }
            s.frames.push(frame * 1000.0);
            s.chain.step(times(), frame * 1000.0);
            pace(s, now);
            if !s.route.still {
                conditions(s, zone, t);
            } else if let Some(Err(e)) = held(s, now)
                && fail(s, &e)
            {
                return;
            }
            aim(s, zone, t, frame, true);
            // (asked for from the first tick on, so that it is there by then)
            if s.arms.is_some_and(|at| scene::arms_ready() && t >= at) {
                s.arms = None;
                scene::cross_arms(s.ped);
                log(&format!("bench route: the player crosses their arms at {t:.2}"));
            }
            if let Some(fleet) = &mut s.fleet {
                fleet.drive(s.route.cars_at(zone) + t, Some(s.at), 0.0);
            }
            s.far.show(&s.route.zones[zone].far, s.route.cars_at(zone) + t);
            if s.route.watch {
                s.watch.look(t, s.fleet.as_ref());
                if s.route.full {
                    s.watch.full(t);
                }
            }
            if s.route.traffic == Traffic::Record && s.route.zones[zone].spin.is_none() {
                scene::write_lights(&mut s.junctions, t);
                if let Err(e) = s.tape.step(s.route.before(zone) + t, s.at) {
                    log(&format!("bench route: FAILED: {e}"));
                    finish(s);
                    return;
                }
            }
            if s.fleet.is_some() {
                s.lights += scene::lights(t, &s.route.zones[zone].lights).unwrap_or(0);
            }
            let look = t >= s.look_at;
            if look {
                let n = s.look_at as usize;
                s.look_at += 1.0;
                if n == 0 {
                    scene::things(&format!("zone {}", zone + 1), s.at);
                }
                let now = looks_now(each_second(), n, t, s.route.zones[zone].seconds);
                let counts = s.fleet.as_mut().filter(|_| now).map(|fleet| fleet.look(s.at));
                if now && s.route.still && s.route.zones[zone].spin.is_none() {
                    let [ours, game] = counts.unwrap_or_else(|| [[0; 2], scene::others(s.at)]);
                    let (pos, pitch, yaw) = sample(&s.route.zones[zone].points, t);
                    let cam = [pos[0], pos[1], pos[2], pitch, yaw];
                    log(&scene::second_line(n, t, scene::game_clock(), cam, ours, game, Sky::read().as_ref()));
                    if let Some(fleet) = s.fleet.as_mut().filter(|_| ours != [0; 2]) {
                        log(&fleet.places(n, t));
                    }
                }
            }
            if guarded() && look && s.route.zones[zone].spin.is_none() {
                s.looks += 1;
                let fov = call(GET_FINAL_RENDERED_CAM_FOV, &[]).map(|r| f32::from_bits(r[0] as u32));
                if fov.is_none_or(|v| (v - s.route.fov(zone)).abs() >= 0.05) {
                    s.astray += 1;
                }
            }
            if t >= s.route.zones[zone].seconds {
                let ended = qpc();
                if step().is_some() {
                    free_frames(s);
                }
                super::hold_lines(false);
                log(&format!("bench route: clock {} end {ended}", zone + 1));
                log(&scene::draws_now("end", s.at));
                if s.fleet.is_some() {
                    log(&format!("bench route: traffic lights set {} times; {}", s.lights, scene::lights_now(t, &s.route.zones[zone].lights)));
                }
                match s.fleet.as_ref().map(Fleet::check) {
                    Some(Err(e)) => {
                        if fail(s, &e) {
                            return;
                        }
                    }
                    Some(Ok(said)) => log(&format!("bench route: {said}")),
                    None => {}
                }
                if let Some(still) = &s.held {
                    log(&format!("bench route: the time and the weather stayed at {} of {} looks", still.looks - still.moved, still.looks));
                }
                if s.route.traffic == Traffic::Record {
                    s.tape.say();
                    log(&s.tape.lines());
                    log(&s.junctions.drain(..).map(|j| format!("lights {} {:.2} {}\n", j.id, j.from, j.at)).collect::<String>());
                    s.tape = Tape::default();   // (each place's own, after its zone)
                }
                if !s.notes.is_empty() {
                    log(&std::mem::take(&mut s.notes));
                }
                if s.route.watch {
                    s.watch.finish(&s.route.zones[zone].name, if s.fleet.is_some() { "ours" } else { "game" });
                }
                if guarded() && s.route.zones[zone].spin.is_none() {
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
                let said = s.chain.said().unwrap_or_else(|| format!("how long the game's update takes is not known: {}", s.chain.why_not()));
                log(&format!("bench route: zone {} {}: {said}", zone + 1, s.route.zones[zone].name));
                if let Some(fleet) = &s.fleet {
                    log(&format!("bench route: zone {} {}: {}", zone + 1, s.route.zones[zone].name, fleet.in_the_air()));
                }
                let done = std::mem::take(&mut s.frames);
                s.all.extend(done);
                if zone + 1 < s.route.zones.len() {
                    s.curtain = Some((true, now));
                    s.phase = Phase::Leave(zone, now);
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
        Phase::Leave(zone, since) => {
            let t = now.duration_since(since).as_secs_f32();
            onward(s, zone, t, frame);
            if let Some(fleet) = &mut s.fleet {
                fleet.drive(s.route.cars_at(zone) + s.route.zones[zone].seconds, Some(s.at), 0.0);
            }
            s.far.show(&s.route.zones[zone].far, s.route.cars_at(zone) + s.route.zones[zone].seconds);
            // (one frame more: the last dark step is on the picture then; at once where it can't be made dark)
            if t > FADE + frame || s.curtain.is_none() {
                next(s, zone + 1, now);
            }
        }
        Phase::Hold => {
            hold_on(s, now);
        }
        Phase::Done => {}
    }
}

/// The game sets its own time and weather as it starts the world: set again where it did. Said with the clock, so that whoever
/// times a run knows whether it was in it.
fn hold_on(s: &mut State, now: Instant) {
    let Some(Err(e)) = held(s, now) else { return };
    log(&format!("bench route: not held at {}: {e}", qpc()));
    if let Some((hour, weather)) = s.held.as_ref().map(Still::wants) {
        hold(s, hour, weather, now);
    }
}

/// Once a second: are the hour and the weather still what they were set to? Said at the first look and every tenth after it.
fn held(s: &mut State, now: Instant) -> Option<Result<(), String>> {
    let still = s.held.as_mut().filter(|_| now >= s.held_at)?;
    s.held_at = now + std::time::Duration::from_secs(1);
    let sky = still.look(Sky::read());
    if still.looks % 10 == 1
        && let Ok(sky) = &sky
    {
        log(&format!("bench route: held at {}: {sky}", qpc()));
    }
    Some(sky.map(|_| ()))
}

#[cfg(test)]
pub(super) fn cars_of(text: &str) -> Result<Vec<Car>, String> {
    parse(text).map(|r| r.cars)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_picture_goes_dark_once_and_comes_back_once() {
        for closing in [true, false] {
            let steps: Vec<f32> = (0..=50).map(|n| darkness(closing, n as f32 / 50.0)).collect();
            assert_eq!((steps[0], steps[50]), if closing { (0.0, 1.0) } else { (1.0, 0.0) });
            assert!(steps.windows(2).all(|s| if closing { s[1] >= s[0] } else { s[1] <= s[0] }));
        }
        assert!(FADE_IN + 1.0 < SHOWN / 2.0);
    }

    const ZONE: &str = "zone a 60\np 0 1 2 3 0 0\np 60 11 2 3 0 0\n";

    #[test]
    fn a_route_without_the_new_words_flies_as_before() {
        let r = parse(ZONE).unwrap();
        assert!(r.traffic == Traffic::Game && !r.still && r.cars.is_empty() && r.zones[0].spin.is_none());
    }

    #[test]
    fn fixed_traffic_needs_cars_with_places_in_order() {
        assert!(parse(&format!("traffic fixed\n{ZONE}car 5\nk 0 1 2 3 0 0 0\nk 1 2 2 3 0 0 0\n")).is_ok_and(|r| r.cars.len() == 1));
        assert!(parse(&format!("traffic fixed\n{ZONE}car 5\nk 0 1 2 3 0 0 0\nperson 6 77\nk 0 4 2 3 0 0 0\n")).is_ok_and(|r| r.cars[1].outfit == 77 && r.cars[1].lines().starts_with("person 6 77\nk ") && r.cars[0].lines().starts_with("car 5\nk ") && r.cars[0].kind == Kind::Car && r.cars[1].kind == Kind::Person && r.cars[1].keys[0][1] == 4.0));
        assert!(parse(&format!("traffic fixed\n{ZONE}")).is_err());
        assert!(parse(&format!("traffic fixed\n{ZONE}car 5\n")).is_err());
        assert!(parse(&format!("traffic fixed\n{ZONE}car 5\nk 1 1 2 3 0 0 0\nk 0 2 2 3 0 0 0\n")).is_err());
        assert!(parse(&format!("traffic none\n{ZONE}")).is_ok_and(|r| r.traffic.ours() && r.cars.is_empty()));
        assert!(parse(&format!("traffic none\n{ZONE}car 5\nk 0 1 2 3 0 0 0\n")).is_err());
        assert!(parse(&format!("traffic sometimes\n{ZONE}")).is_err());
    }

    #[test]
    fn what_is_held_still_is_one_hour_and_one_weather() {
        assert!(parse(&format!("still\n{ZONE}clock 0 10\nweather 0 7\n")).is_ok_and(|r| r.still && r.only.is_none()));
        assert!(parse(&format!("still\n{ZONE}")).is_err());
        assert!(parse(&format!("still\n{ZONE}clock 0 10\nclock 30 11\nweather 0 7\n")).is_err());
        assert!(parse(&format!("still\n{ZONE}clock 0 10\nweather 0 0\n")).is_err());
        assert_eq!(parse("route deck\nstill 10 7\n").unwrap().only, Some((10, 7)));
        assert!(parse(&format!("still 10 7\n{ZONE}")).is_err());
        assert!(parse("still 10\n").is_err());
    }

    #[test]
    fn only_a_trial_goes_on_after_a_fault() {
        assert!(parse(&format!("trial\n{ZONE}")).is_ok_and(|r| r.trial));
        assert!(parse(ZONE).is_ok_and(|r| !r.trial));
    }

    #[test]
    fn cars_are_made_gently_where_the_route_says_so() {
        assert_eq!(parse(&format!("gently 4\n{ZONE}")).unwrap().gently, Some(4.0));
        assert_eq!(parse(ZONE).unwrap().gently, None);
    }

    #[test]
    fn the_area_and_the_moment_are_read() {
        let r = parse(&format!("area 300\nbegin 120\n{ZONE}")).unwrap();
        assert_eq!((r.area, r.begin), (Some(300.0), Some(120.0)));
        let r = parse(ZONE).unwrap();
        assert_eq!((r.area, r.begin), (None, None));
        assert!(parse(&format!("area 0\n{ZONE}")).is_err());
        assert!(parse(&format!("begin 0\n{ZONE}")).is_err());
    }

    #[test]
    fn the_flight_starts_at_the_same_moment_however_long_the_cars_took() {
        // (the cars there when the game's clock says 40, or 55)
        assert_eq!(wait(Some(120.0), 40.0, 62.0, 62.0), (80.0, 0.0));
        assert_eq!(wait(Some(120.0), 55.0, 62.0, 62.0), (65.0, 0.0));
        // (a locked test needs no whole settle)
        assert_eq!(wait(Some(120.0), 102.0, 62.0, 15.0), (18.0, 0.0));
        assert_eq!(wait(Some(120.0), 110.0, 62.0, 15.0), (62.0, 52.0));
        // Too late for the full settle: it is still held as long as the route says, and that is known.
        assert_eq!(wait(Some(120.0), 70.0, 62.0, 62.0), (62.0, 12.0));
        assert_eq!(wait(None, 70.0, 62.0, 15.0), (62.0, 0.0));
    }

    #[test]
    fn the_area_is_said_once_with_how_long_it_took() {
        let mut a = Area::Asked(10.0);
        assert_eq!(a.look(12.0, false, false), None);
        assert_eq!(a.look(17.5, true, false).as_deref(), Some("the area was loaded after 7.5 s"));
        assert_eq!(a.look(18.0, true, true), None);
        assert_eq!(Area::Asked(10.0).look(72.0, false, true).as_deref(), Some("the area was NOT loaded after 62.0 s"));
        assert_eq!(Area::No.look(72.0, true, true), None);
    }

    #[test]
    fn clouds_and_sea_are_held_in_every_phase_before_the_timing() {
        let now = Instant::now();
        assert!([Phase::Wait(None), Phase::Cars(0), Phase::Settle(0, now)].iter().all(Phase::waiting));
        assert_eq!([(false, 0, 0.0), (false, 7, 7.0), (false, 30, 30.0), (true, 7, 7.0)].map(|(each, n, t)| looks_now(each, n, t, 30.0)), [true, false, true, true]);
        assert!(![Phase::Fly(0, now), Phase::Hold, Phase::Done].iter().any(Phase::waiting));
    }

    #[test]
    fn the_seed_is_read_and_never_with_a_recording() {
        assert_eq!(parse(&format!("same 7\n{ZONE}")).unwrap().same, Some(7));
        assert_eq!(parse(ZONE).unwrap().same, None);
        assert!(parse("traffic none\nstart 10\nzone deck 44\nspin 2\n").is_err(), "a spin with no place, where the cars need one");
        let one = parse("traffic none\nstart 10\nzone deck 44\nspin 2\np 0 1 2 3 4 5\n").unwrap();
        assert_eq!(sample(&one.zones[0].points, 7.0), ([1.0, 2.0, 3.0], 4.0, 5.0));
        assert!(parse(&format!("same\n{ZONE}")).is_err());
        assert!(parse(&format!("same 7\ntraffic record\n{ZONE}")).is_err());
    }

    #[test]
    fn a_later_place_has_its_own_moment_and_its_own_part_of_the_cars_time() {
        let r = parse(&format!("traffic fixed\nsettle 62\nbegin 150\n{ZONE}zone b 30\nhold 40\np 0 1 2 3 0 0\np 30 1 2 3 0 0\nzone c 20\nhold 25\np 0 1 2 3 0 0\np 20 1 2 3 0 0\ncar 5\nk 0 1 2 3 0 0 0\nk 60 2 2 3 0 0 0\nk 60 100 2 3 0 0 0\nk 90 130 2 3 0 0 0\n")).unwrap();
        assert_eq!([0, 1, 2].map(|z| r.before(z)), [0.0, 60.0, 90.0]);
        assert_eq!([0, 1, 2].map(|z| r.begins(z)), [Some(150.0), Some(253.0), Some(311.0)]);
        // At its last moment in the first place, at once in the second, half way through it, and waiting there in the third.
        assert_eq!([59.999, 60.0, 75.0, 95.0].map(|t| r.cars[0].at(t).0[0].round()), [2.0, 100.0, 115.0, 130.0]);
        assert_eq!(parse(ZONE).unwrap().begins(0), None);
    }

    #[test]
    fn a_zone_with_its_own_cars_has_only_those_from_its_start() {
        let place = "p 0 1 2 3 0 0\np 30 1 2 3 0 0\n";
        let text = format!("traffic fixed\nsettle 62\nbegin 150\nzone a 60\np 0 1 2 3 0 0\np 60 1 2 3 0 0\ncar 5\nk 0 1 2 3 0 0 0\nperson 6\nk 0 1 2 3 0 0 0\nzone b 30\nhold 45\nown\n{place}zone c 30\nhold 45\nown\n{place}car 7\nk 0 1 2 3 0 0 0\nk 30 2 2 3 0 0 0\nzone d 30\nhold 25\n{place}");
        let r = parse(&text).unwrap();
        assert_eq!((r.cars.len(), r.zones.iter().map(|z| z.own.as_ref().map(Vec::len)).collect::<Vec<_>>()), (2, vec![None, Some(0), Some(1), None]));
        assert_eq!(r.zones[2].own.as_ref().unwrap()[0].keys.len(), 2);
        assert_eq!([0, 1, 2, 3].map(|z| r.cars_at(z)), [0.0, 0.0, 0.0, 30.0]);
        // Their making has its own time before the hold; a zone that goes on with them does not.
        assert_eq!([0, 1, 2, 3].map(|z| r.begins(z).unwrap()), [150.0, 150.0 + 60.0 + 48.0 + MAKING, 258.0 + 30.0 + 48.0 + 2.0 * MAKING, 336.0 + 30.0 + 28.0 + 2.0 * MAKING]);
        // (the same street once more: its cars and people from their first second on)
        let again = parse(&text.replace("zone d 30\n", "zone d 30\nfrom 10\n")).unwrap();
        assert_eq!([2, 3].map(|z| again.cars_at(z)), [0.0, 10.0]);
        assert_eq!(again.begins(3), r.begins(3));
        assert!(parse(&text.replace("zone d 30\n", "zone d 30\nfrom -1\n")).is_err());
        assert!(parse(&text.replace("traffic fixed", "traffic none")).is_err());
        assert!(parse(&text.replace("k 0 1 2 3 0 0 0\nk 30", "k 31 1 2 3 0 0 0\nk 30")).is_err(), "a zone's own cars are looked at too");
        assert!(parse(&format!("traffic fixed\nown\n{ZONE}")).is_err());
    }

    #[test]
    fn a_zone_has_the_routes_field_of_view_or_its_own() {
        let r = parse(&format!("fov 40\n{ZONE}zone b 60\nfov 32.79\np 0 1 2 3 0 0\np 60 1 2 3 0 0\n")).unwrap();
        assert_eq!([r.fov(0), r.fov(1)], [40.0, 32.79]);
        assert_eq!(parse(ZONE).unwrap().fov(0), 50.0);
    }

    #[test]
    fn a_spin_zone_needs_no_path() {
        assert_eq!(parse("start 10\nzone deck 44\nspin 2\n").unwrap().zones[0].spin, Some(2.0));
        assert!(parse("start 0\nzone deck 44\nspin 2\n").is_err());
    }

    #[test]
    fn result_v1_is_stable() {
        let frames = [20.0; 100];
        assert_eq!(result_line(1, frames.len(), 2.0, numbers(&frames)),
            "bench route: result-v1|1|100|2.0|50.0|50.0|20|20.0|20.0|end");
    }

    #[test]
    fn a_zone_is_timed_five_seconds_after_its_picture_came() {
        assert_eq!([0.0, 0.5].map(|t| t + rest(t)), [5.0, 5.0]);
        assert_eq!(rest(3.4), scene::STEPS, "the world was in late: the last steps are not left out");
        assert!(rest(1000.0) + 0.001 < SHOWN && rest(0.0) >= STEADY);
    }

    #[test]
    fn nobody_is_seen_being_made() {
        // (the look is UP; half the picture's height is 25 degrees; places in the sky are up to 45 m off and 120 to 370 m high)
        for (back, high) in [(BACK - 45.0, 120.0f32), (BACK - 45.0, 370.0), (BACK + 45.0, 120.0), (BACK + 45.0, 370.0)] {
            let from_ahead = 180.0 - high.atan2(back).to_degrees();
            assert!(from_ahead - UP > 25.0 + 5.0, "{back} m behind, {high} m up: {from_ahead} degrees");
        }
    }

    #[test]
    fn the_first_zone_is_not_late_when_the_game_takes_its_picture_away() {
        // (25 December: the picture went as the clock was set forward, for 4 seconds, and the flight began 0.5 s late)
        let gone = |t: f32| (0.2..4.2).contains(&t);
        let (mut shown, mut left, mut since, mut t) = (Shown::default(), 130.0, None, 0.0);
        loop {
            let steady = shown.steady(since.is_none_or(|s| !gone(t - s)), t, STEADY);
            if let Some(to) = forward(0, t, since.map(|s| t - s), steady) {
                left = to;
                if since.is_some() {
                    break;
                }
                since = Some(t);
            }
            (t, left) = (t + 0.02, left - 0.02);
            assert!(left > scene::STEPS + 2.0, "its last steps began without the picture");
        }
        assert!((t - 6.2).abs() < 0.1 && left == scene::STEPS, "{t} {left}");
        // (one that stays: five seconds in all; the other zones as before)
        assert_eq!(forward(0, 1.8, Some(1.81), true), Some(scene::STEPS));
        assert_eq!((forward(0, 1.0, Some(1.0), true), forward(1, 1.0, None, false)), (None, Some(SHOWN)));
    }

    #[test]
    fn a_place_is_seen_for_five_seconds_at_any_speed() {
        let real = |fps: f32| {
            let left = last_steps(Some(1.0 / fps));
            (left - SHOWN).max(0.0) + left.min(SHOWN) * scene::RATE / fps
        };
        assert!([26.0, 30.0, 41.0, 60.0, 200.0].iter().all(|&fps| (real(fps) - SHOWN).abs() < 0.01), "{} {}", real(26.0), real(60.0));
        // (the steps are never left out, and none begins before they can)
        assert!(real(22.0) < 6.0 && last_steps(Some(1.0 / 15.0)) == scene::STEPS && last_steps(None) == SHOWN);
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
    fn cars_used_in_several_zones_know_the_camera_of_all_of_them() {
        let four = parse(include_str!("../routes/four-places.txt")).unwrap();
        let view = four.seen_by_these_cars(0);
        assert_eq!(view.len(), 1201);
        for zone in 0..4 {
            let (p, _, _) = sample(&four.zones[zone].points, 10.0);
            let at = view[((four.cars_at(zone) + 10.0) * 10.0).round() as usize];
            assert!((at[0] - p[0]).abs() < 0.01 && (at[1] - p[1]).abs() < 0.01, "zone {zone}");
        }
        // (a zone with cars of its own: only its own seconds, as ever)
        let five = parse(include_str!("../routes/benchmark-locked.txt")).unwrap();
        assert_eq!((0..5).map(|z| five.seen_by_these_cars(z).len()).collect::<Vec<_>>(), [671, 301, 441, 301, 301]);
    }

    #[test]
    fn the_locked_tests_are_whole_and_no_trials() {
        let deck = parse(include_str!("../routes/deck-spin-locked.txt")).unwrap();
        assert!(deck.zones[0].player && deck.still && !deck.trial && deck.begin == Some(120.0) && deck.zones.len() == 1);
        assert_eq!(deck.zones[0].points.last().unwrap()[0], 44.0, "two turns of the camera take 44 s");
        let r = parse(include_str!("../routes/virage-downtown-60s-locked.txt")).unwrap();
        let of = |kind| r.cars.iter().filter(|c| c.kind == kind).count();
        assert!(of(Kind::Car) > 250 && of(Kind::Person) > 300, "fewer than in normal play: {} cars, {} people", of(Kind::Car), of(Kind::Person));
        assert!(r.still && !r.trial && r.traffic == Traffic::Fixed);
        let old = parse(include_str!("../routes/virage-downtown-60s.txt")).unwrap();
        assert_eq!(r.zones[0].points, old.zones[0].points, "it flies another way than the camera flight");
        let four = parse(include_str!("../routes/four-places.txt")).unwrap();
        assert!(four.still && !four.trial && four.traffic == Traffic::Fixed && four.begin == Some(150.0));
        assert_eq!((four.zones.len(), four.cars.len()), (4, 260));
    }

    #[test]
    fn the_benchmark_is_the_flight_the_deck_and_three_of_the_four_places() {
        let flight = parse(include_str!("../routes/virage-downtown-60s-locked.txt")).unwrap();
        let deck = parse(include_str!("../routes/deck-spin-locked.txt")).unwrap();
        let four = parse(include_str!("../routes/four-places.txt")).unwrap();
        for (text, locked) in [(include_str!("../routes/benchmark-locked.txt"), true), (include_str!("../routes/benchmark.txt"), false)] {
            let r = parse(text).unwrap();
            assert_eq!(r.zones.iter().map(|z| z.name.as_str()).collect::<Vec<_>>(), ["downtown", "night", "deck", "road", "coast"]);
            assert_eq!((&r.zones[0].points, &r.zones[2].points), (&flight.zones[0].points, &deck.zones[0].points));
            assert_eq!((r.fov(0), r.fov(2), r.zones[2].seconds), (flight.fov, deck.fov, 44.0));
            for (z, place) in [(1, 1), (3, 2), (4, 3)] {
                assert_eq!((&r.zones[z].points, r.zones[z].clock[0], r.fov(z)), (&four.zones[place].points, four.zones[place].clock[0], four.fov));
            }
            assert_eq!((r.still, r.trial, r.cars.len()), (locked, false, if locked { flight.cars.len() } else { 0 }));
            assert_eq!(r.zones.iter().map(|z| z.own.is_some()).collect::<Vec<_>>(), [false, locked, locked, locked, locked]);
            assert_eq!(r.zones.iter().map(|z| z.player).collect::<Vec<_>>(), [false, false, true, false, false], "the player is seen on the deck alone");
            assert_eq!(r.zones.iter().map(|z| z.from).collect::<Vec<_>>(), [None; 5]);
        }
        let r = parse(include_str!("../routes/benchmark-locked.txt")).unwrap();
        // The flight starts at the moment it has alone; the night when its hold is over and its own cars and people are made.
        assert_eq!((r.begins(0), r.begins(1)), (flight.begins(0), Some(265.0 + MAKING)));
        // The night is the flight's own street: its camera flies the same way as in the first 30 seconds.
        for t in [0.0, 12.0, 30.0] {
            let (a, b) = (sample(&r.zones[0].points, t), sample(&r.zones[1].points, t));
            assert!((0..3).all(|i| (a.0[i] - b.0[i]).abs() < 0.05) && (a.2 - b.2).abs() < 0.1, "{t} s: {a:?} {b:?}");
        }
        // Each place has cars and people of its own, no more than there is room for in the sky, and all within the time of the place.
        for z in &r.zones[1..] {
            let own = z.own.as_ref().unwrap();
            let of = |kind| own.iter().filter(|c| c.kind == kind).count();
            assert!(own.len() <= 1000 && of(Kind::Car) > 100 && of(Kind::Person) > 0, "{}: {} cars, {} people", z.name, of(Kind::Car), of(Kind::Person));
            assert!(own.iter().all(|c| c.keys[0][0] >= -scene::LEAD_IN && c.keys.last().unwrap()[0] <= z.seconds + 0.01), "{}", z.name);
        }
    }

    #[test]
    fn the_four_places_are_flown_one_after_the_other() {
        let r = parse(&include_str!("../places/head.txt").replace("traffic fixed", "traffic none")).unwrap();
        assert!(r.still && !r.trial && r.same.is_some());
        assert_eq!(r.zones.iter().map(|z| (z.name.as_str(), z.clock[0].1)).collect::<Vec<_>>(), [("city", 10), ("night", 22), ("road", 10), ("coast", 10)]);
        assert_eq!([0, 1, 2, 3].map(|z| r.begins(z).unwrap()), [150.0, 208.0, 286.0, 364.0]);
        assert_eq!(r.zones[0].points, r.zones[1].points, "the night is another street than the city");
        for z in &r.zones {
            // The camera looks where it flies.
            let (a, b) = (z.points[0], z.points[1]);
            assert!((a[5] - (a[1] - b[1]).atan2(b[2] - a[2]).to_degrees()).abs() < 0.2, "{}", z.name);
        }
    }

    #[test]
    #[ignore = "a route file of one's own: LTL_ROUTE=<file>"]
    fn a_route_of_ones_own_is_read() {
        let r = parse(&std::fs::read_to_string(std::env::var("LTL_ROUTE").unwrap()).unwrap()).unwrap();
        println!("{}: {} zones, {} cars and people", r.name, r.zones.len(), r.cars.len());
    }

    #[test]
    fn frames_of_one_length_are_only_for_our_own_try() {
        assert_eq!(["", "0", "x", "500"].map(step_of), [None; 4]);
        assert_eq!(step_of(" 20 "), Some(0.02));
        assert_eq!((time_of(None, 50, 1.7), time_of(Some(0.02), 50, 1.7)), (1.7, 1.0));
    }

    #[test]
    fn a_second_tick_in_one_frame_is_not_a_frame() {
        let mut last = 0;
        assert_eq!([100, 100, 124, 148, 148].map(|clock| same_frame(&mut last, clock)), [false, true, false, false, true]);
    }

    #[test]
    fn a_game_that_stands_still_is_no_long_frame() {
        assert!(stands_still(2.1, 100));
        assert!(!stands_still(2.1, 3));
        assert!(!stands_still(1.0, 100));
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
