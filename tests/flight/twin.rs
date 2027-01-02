//! The stand-in game of game.lua round tools/ltl-route-bench/src/bench.rs, the flight every other build flies: the same clock,
//! the same things happen, the same pictures.txt. FlightTwinChecks.cs builds it with rustc and compares the two flights.
//!     twin <the route's file> <what happens in the game> <folder for what came of it>      (game.lua says what can happen)
//! bench.rs is taken as it is: this file is copied beside it and stands where src/lib.rs does. Linux alone, where a program can answer for its own clock.

use std::cell::RefCell;
use std::fmt::Write as _;
use std::sync::OnceLock;
use std::sync::atomic::{AtomicBool, AtomicI64, Ordering::Relaxed};

#[allow(dead_code)]
mod bench;
#[allow(dead_code)]
mod chain;
#[allow(dead_code)]
mod scene;
#[allow(dead_code)]
mod memory;

// ---------- what bench.rs has from lib.rs ----------
static HALTED: AtomicBool = AtomicBool::new(false);
static SHOT_HOOK: OnceLock<fn()> = OnceLock::new();
const PLAYER_PED_ID: u64 = 0x6471_F11F_F69D_8A77;
/// (what a route's own cars ask of the game's memory: no route with cars is flown here. A function of ours that is missing here is no fault until it is called: the program then ends there)
#[unsafe(no_mangle)]
extern "C" fn ltl_things_near(_: i32, _: *const f32, _: f32, _: *mut [u64; 2], _: i32) -> i32 { 0 }
#[unsafe(no_mangle)]
extern "C" fn ltl_wheels(_: *const [u64; 2], _: *mut usize, _: i32, _: *const f32, _: *mut u8) -> i32 { -1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_far_show(_: *const u8, _: i32) -> i32 { -1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_far_look(_: u64) -> u64 { 0 }
#[unsafe(no_mangle)]
extern "C" fn ltl_lights(_: f32, _: *const [u32; 2], _: i32) -> i32 { -1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_junctions(_: f32, _: *mut [u32; 3], _: i32) -> i32 { -1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_same(_: i32, _: u32) -> i32 { 0 }
#[unsafe(no_mangle)]
extern "C" fn ltl_same_tick(_: i32, _: i32) {}
#[unsafe(no_mangle)]
extern "C" fn ltl_same_leaves(_: i32) {}
#[unsafe(no_mangle)]
extern "C" fn ltl_waves(_: *mut f32) -> i32 { 0 }
#[unsafe(no_mangle)]
extern "C" fn ltl_noise(_: i32) -> i32 { 1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_poses(_: i32) -> i32 { 1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_places_guarded(_: i32) -> i32 { 1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_poses_told(_: *mut i32) -> i32 { 0 }
#[unsafe(no_mangle)]
extern "C" fn ltl_person_pose(_: *const [u64; 2], _: *mut u32) -> i32 { -1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_display(_: i32) -> i32 { 1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_message_sounds(_: i32) -> i32 { 1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_message_sounds_kept(_: *mut [u32; 4]) {}
#[unsafe(no_mangle)]
extern "C" fn ltl_time_of_day() -> i32 { 0 }
#[unsafe(no_mangle)]
extern "C" fn ltl_frame(seconds: f32) -> i32 { i32::from(seconds <= 0.0) }
#[unsafe(no_mangle)]
extern "C" fn ltl_frame_number() -> i64 { -1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_waited(_: *mut [i64; 8]) -> i32 { 0 }
#[unsafe(no_mangle)]
extern "C" fn ltl_clocks_together(_: u32) -> i32 { -1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_clocks_on(_: u32) -> i32 { -1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_person_at(_: u32, _: u32, _: *const [u64; 2]) -> i32 { -1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_person_at_done() -> i32 { -1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_person_in(_: *const [u64; 2], _: i32) -> i32 { -1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_vehicle_look(_: *const [u64; 2], _: *mut u32) -> i32 { 0 }
#[unsafe(no_mangle)]
extern "C" fn ltl_part_six() -> i32 { 0 }
#[unsafe(no_mangle)]
extern "C" fn ltl_vehicle_dirt(_id: *const [u64; 2]) -> f32 { -1.0 }
#[unsafe(no_mangle)]
extern "C" fn ltl_vehicle_has_roof(_id: *const [u64; 2]) -> i32 { 0 }
#[unsafe(no_mangle)]
extern "C" fn ltl_person_has_height(_id: *const [u64; 2]) -> i32 { -1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_part_six_missed(_gap: i32) -> i32 { 0 }
#[unsafe(no_mangle)]
extern "C" fn ltl_vehicle_made(_: *const [u64; 2], _: *mut i32) -> i32 { 0 }
#[unsafe(no_mangle)]
extern "C" fn ltl_vehicles_kind(_: *const [u64; 2], _: i32, _: i32) -> i32 { -1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_vehicles_move(_: *const [u64; 2], _: i32, _: *mut i32) -> i32 { -1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_keep_picture() -> i32 { -1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_dark(_: f32) -> i32 { 1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_sound(_: i32) -> i32 { 1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_room(_: i32) -> i32 { -1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_simple(_: i32) -> i32 { 0 }
#[unsafe(no_mangle)]
extern "C" fn ltl_parts(_: *mut i32) -> i32 { 0 }
#[unsafe(no_mangle)]
extern "C" fn ltl_draws(_: *mut f32) {}
#[unsafe(no_mangle)]
extern "C" fn ltl_thing_place(_: i32, _: *const [u64; 2], _: *const f32, _: *mut usize, _: i32) -> i32 { -1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_own_numbers(_: i32, _: *const [u64; 2], _: *const u16, _: i32) -> i32 { -1 }
#[unsafe(no_mangle)]
extern "C" fn ltl_things(_: *const f32, _: f32, _: *mut u8, _: i32) -> i32 { -1 }

/// The clock std::time::Instant and bench.rs read: the game's, in nanoseconds, not this PC's.
static CLOCK: AtomicI64 = AtomicI64::new(START);
const START: i64 = 100_000_000_000;
#[repr(C)]
struct Timespec { sec: i64, nsec: i64 }
#[unsafe(no_mangle)]
unsafe extern "C" fn clock_gettime(_: i32, t: *mut Timespec) -> i32 {
    let now = CLOCK.load(Relaxed);
    unsafe { *t = Timespec { sec: now / 1_000_000_000, nsec: now % 1_000_000_000 } };
    0
}
fn clock() -> f64 { CLOCK.load(Relaxed) as f64 / 1e9 }
fn time() -> f64 { clock() - START as f64 / 1e9 }

#[derive(Default)]
struct Game {
    happens: Vec<(String, Vec<f64>)>,
    said: String, pictures: String,
    zone: usize, began: f64, tries: [usize; 32], picture: usize,
    black_to: f64, done: Vec<(usize, usize)>,
    made: Option<f64>, p: [f32; 3], r: [f32; 3], fov: f32, drawn: f32,
    focus: [f32; 6], hour: i64, weather: u64,
    more: bool,
}
thread_local! { static GAME: RefCell<Game> = RefCell::default(); }

impl Game {
    fn on(&self, what: &str) -> impl Iterator<Item = &Vec<f64>> { self.happens.iter().filter(move |h| h.0 == what).map(|h| &h.1) }
    fn past(&self, what: &str) -> bool { self.on(what).next().is_none_or(|h| time() >= h[0]) }
    fn flown(&self) -> f64 { clock() - self.began }
    fn black(&mut self) -> bool {
        if !self.past("shown") || self.on("black").any(|b| time() >= b[0] && time() < b[1]) { return true; }
        let (flown, tries) = (self.flown(), self.tries[self.zone]);
        let new: Vec<_> = self.on("dark").enumerate().filter(|(i, d)| self.zone == d[0] as usize && flown >= d[1] && tries <= d[3] as usize && !self.done.contains(&(*i, tries))).map(|(i, d)| (i, d[2])).collect();
        for (i, long) in new { self.done.push((i, tries)); self.black_to = clock() + long; }
        clock() < self.black_to
    }
    fn draw(&mut self) {
        let lost = self.on("lose").next().is_some_and(|l| time() >= l[0] && self.made.is_some_and(|m| m < l[0]));
        let stolen = self.on("steal").any(|s| self.zone == s[0] as usize && self.flown() >= s[1] && self.flown() < s[1] + s[2]);
        self.drawn = if self.made.is_some() && !lost && !stolen { self.fov } else { 33.0 };
        if self.zone > 0 {
            let (p, r, f) = (self.p, self.r.map(f32::to_degrees), self.focus);
            let _ = writeln!(self.pictures, "{} {} {:.4} {:.4} {:.4} {:.4} {:.4} {:.4} {:.3} {:.4} {:.4} {:.4} {:.4} {:.4} {:.4} {} {}",
                self.zone, self.tries[self.zone], self.flown(), p[0], p[1], p[2], r[0], r[2], self.fov, f[0], f[1], f[2], f[3], f[4], f[5], self.hour, self.weather);
        }
        let frame = self.on("frame").next().map_or(0.02, |f| f[0]) * [1.0, 1.3, 0.8, 1.1, 0.9][self.picture % 5];
        let long = self.on("slow").find(|s| self.zone == s[0] as usize && self.picture == s[1] as usize).map_or(frame, |s| s[2]);
        CLOCK.fetch_add((long * 1e9).round() as i64, Relaxed);
        self.picture += 1;
    }
}

fn hold_lines(_on: bool) {}

fn log(text: &str) {
    GAME.with_borrow_mut(|g| {
        g.said += text; g.said.push('\n');
        if text.contains(" begins again: ") || text.contains("FAILED") { g.zone = 0; }   // (held again, or over: bench.rs says no end of what it flew, the Lua flight does)
        let Some(rest) = text.strip_prefix("bench route: clock ") else { return };
        let mut w = rest.split(' ');
        let zone: usize = w.next().unwrap().parse().unwrap();
        if w.next() == Some("start") { g.zone = zone; g.began = clock(); g.picture = 0; g.tries[zone] += 1; } else { g.zone = 0; }
    });
}

fn call(hash: u64, a: &[u64]) -> Option<[u64; 4]> {
    let fl = |x: u64| f32::from_bits(x as u32);
    let v3 = |i: usize| [fl(a[i]), fl(a[i] >> 32), fl(a[i + 1])];
    GAME.with_borrow_mut(|g| {
        let mut answer = [0u64; 4];
        match hash {
            PLAYER_PED_ID => if g.past("player") { answer = [5, 5, 0, 0] },
            0x0430_B50D_C806_5BD9 => answer[0] = u64::from(!g.black()),
            0xD81D_29F4_6746_6460 => {
                if !g.past("camera") { return Some(answer); }
                (g.p, g.r, g.fov, g.made) = (v3(1), v3(3), fl(a[5]), Some(time())); answer[0] = 7;
            }
            0x611B_6219_0611_82BE => g.p = v3(1),
            0xF528_78E6_9C20_597E => g.r = v3(1),
            0x99BA_BF1D_DA09_1077 => { let (p, v) = (v3(0), v3(2)); g.focus = [p[0], p[1], p[2], v[0], v[1], v[2]]; }
            0x04D2_1127_C5AD_3A60 => g.hour = a[0] as i64,
            0x01F6_A4A5_A6E8_B0E5 => g.weather = a[0],
            0xE1AF_7095_FB50_8868 => answer[0] = u64::from(g.drawn.to_bits()),
            // (where the picture ends, for the log alone: not known here)
            0x8F2A_F590_9D14_2522 => return None,
            scene::GET_GAME_TIMER => answer[0] = (time() * 1000.0) as u64,
            // (the camera on, the view, the player held, no fade, no waiting messages)
            0x9EC7_FF37_78D6_A435 | 0x1B6B_D1B0_CCD7_EE98 | 0x294E_68AB_8261_0485 | 0x4CEE_DCC2_4AA1_0604 | 0xAEB8_E37D_5C57_6D96 => {}
            // (a route's own cars and weather, and a spin, which the Lua flight does not have: this game has nothing for them)
            _ if g.more => return None,
            _ => panic!("the stand-in game has no function {hash:#018x}"),
        }
        Some(answer)
    })
}

fn main() {
    let a: Vec<String> = std::env::args().collect();
    let happens = std::fs::read_to_string(&a[2]).unwrap();
    GAME.with_borrow_mut(|g| {
        g.hour = -1;
        g.more = std::fs::read_to_string(&a[1]).unwrap().lines().any(|l| ["spin", "still", "traffic"].iter().any(|w| l.starts_with(w)));
        g.happens = happens.lines().filter_map(|l| l.split_once(' ')).map(|(what, n)| (what.into(), n.split_whitespace().map(|x| x.parse().unwrap()).collect())).collect();
    });
    bench::load_file(std::path::Path::new(&a[1]));
    while bench::on() {
        bench::tick();
        GAME.with_borrow_mut(Game::draw);
        assert!(time() < 3000.0, "the flight never ended");
    }
    GAME.with_borrow(|g| { std::fs::write(format!("{}/said.txt", a[3]), &g.said).unwrap(); std::fs::write(format!("{}/pictures.txt", a[3]), &g.pictures).unwrap(); });
}
