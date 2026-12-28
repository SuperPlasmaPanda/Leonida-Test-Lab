//! `watch` in a route: everybody and every vehicle near the camera, written down in every frame that something about it changes: where it
//! is, how far it has faded in, whether it has its rider, what a person is about and where their limbs are. The same for ours and for the
//! game's own (`traffic record`), so that places/faults.py finds what is wrong in ours and what is different from normal play.
//!
//! It costs frames: only for tests that don't count. The lines go to a file of their own beside the route's log (`…-watch.txt`).

use super::far::Far;
use super::super::PLAYER_PED_ID;
use super::super::bench::{GET_FINAL_RENDERED_CAM_COORD, GET_FINAL_RENDERED_CAM_FOV, GET_FINAL_RENDERED_CAM_ROT};
use super::{ANIMAL, Entity, FAR, GET_EQUIPPED_OUTFIT_FOR_PED, GET_PED_IN_VEHICLE_SEAT, IS_PED_HUMAN, IS_PED_IN_ANY_VEHICLE, IS_PED_READY_TO_RENDER, SORTS, apart, call, log, model_of, seen_doing, there, vec, yes};
use std::collections::HashMap;
use std::fmt::Write;
use std::time::{Duration, Instant};

/// Metres from the camera: people (vehicles: FAR), limbs (those of riders and drivers as far as people: a cyclist can pedal on the spot).
const PEOPLE_TO: f32 = 200.0;
const LIMBS_TO: f32 = 100.0;
/// What the game has to be asked (riders, activities) is asked so often, for those nearer than this.
const ASKED: f32 = 0.2;
const ASKED_TO: f32 = 200.0;
/// Metres: how the wheels stand of those nearer than this.
const WHEELS_TO: f32 = 100.0;
/// Metres: a limb nearer than this to the pose the body was built in changes nothing (places/faults.py: STIFF).
const STIFF: f32 = 0.03;
/// Metres off the straight way it went: written down.
const TURNED: f32 = 0.1;

/// `watch full`: at these seconds of a zone, so many people and so many vehicles, to so many metres.
const FULL_AT: [f32; 2] = [8.0, 22.0];
const FULL_MOST: i32 = 40;
const FULL_TO: f32 = 100.0;
const FULL_ROOM: usize = 64 << 20;

/// As watch.hpp has it.
#[repr(C)]
#[derive(Clone, Copy)]
struct Watched {
    id: Entity,
    place: [f32; 3],
    heading: f32,
    up: f32,
    kind: u8,
    visible: u8,
    alpha: u8,
    fade: u8,
    /// How far it is drawn, its detail type, the game's kind of it, and the kind it is to be.
    sort: [u16; 8],
    steps: [u32; 4],
    judged: f32,
    stiff: f32,
    limbs: [[f32; 3]; 9],
}

const NOTHING: Watched = Watched { id: [0; 2], place: [0.0; 3], heading: 0.0, up: 0.0, kind: 0, visible: 0, alpha: 0, fade: 0, sort: [0; 8], steps: [0; 4], judged: 0.0, stiff: 0.0, limbs: [[0.0; 3]; 9] };

unsafe extern "C" {
    fn ltl_full(people: i32, near_to: *const f32, radius: f32, most: i32, to: *mut u8, room: u64, game: *mut u64) -> i64;
    fn ltl_watch(near_to: *const f32, people_to: f32, cars_to: f32, limbs_to: f32, out: *mut Watched, most: i32) -> i32;
}

/// What the game was asked: a vehicle has a driver, a person sits in one; what a person is about; a person is all loaded.
#[derive(Clone, Copy, PartialEq, Default)]
struct Asked {
    seated: bool,
    does: u32,
    ready: bool,
}

struct Track {
    n: usize,
    /// The last look, and the last that was written down with the speed it had then.
    last: (f32, Watched, Asked),
    told: (f32, Watched, Asked),
    speed: [f32; 3],
    ask_at: f32,
    pose_at: f32,
    /// Where the game keeps it (ltl_wheels).
    kept: usize,
}

#[derive(Default)]
pub struct Watch {
    tracks: HashMap<Entity, Track>,
    sorts: HashMap<u64, Option<&'static str>>,
    text: String,
    many: usize,
    camera_at: Option<f32>,
    looks: u32,
    took: Duration,
    worst: Duration,
    failed: bool,
    /// How many of [`FULL_AT`] are done, and what was read (places/full.py says how it is laid out).
    fulls: usize,
    whole: Vec<u8>,
    /// The cars far away that are no vehicles.
    far: Far,
}

/// Whether the look says something the last line does not.
fn changed(told: &(f32, Watched, Asked), speed: [f32; 3], t: f32, w: &Watched, asked: Asked) -> bool {
    let (a, b) = (&told.1, w);
    let dt = t - told.0;
    let on: [f32; 3] = std::array::from_fn(|i| a.place[i] + speed[i] * dt);
    let still = |w: &Watched| w.stiff >= 0.0 && w.stiff < STIFF;
    told.2 != asked
        || (a.visible, a.alpha, a.fade, still(a), a.stiff < 0.0) != (b.visible, b.alpha, b.fade, still(b), b.stiff < 0.0)
        || a.sort != b.sort
        || apart(on, b.place) > TURNED
        || (a.up - b.up).abs() > 0.1
        || (a.heading - b.heading).sin().abs() > 0.2
}

fn line(text: &mut String, n: usize, (t, w, asked): &(f32, Watched, Asked)) {
    let [x, y, z] = w.place;
    let stiff = if w.stiff < 0.0 { String::from("-") } else { format!("{:.0}", w.stiff * 100.0) };
    let _ = writeln!(text, "at {t:.3} {n} {x:.2} {y:.2} {z:.2} {:.2} {:.2} {} {} {} {stiff} {} {} {} {} {} {} {} {} {} {} {} {:.0}", w.heading, w.up, w.alpha, w.fade, w.visible, u8::from(asked.seated), asked.does, w.sort[0], w.sort[1], w.sort[2], w.sort[3], u8::from(asked.ready), w.sort[4], w.sort[5], w.sort[6], w.sort[7], w.judged);
}

impl Watch {
    /// Each frame, `t` seconds into the zone (below 0 before it is timed). ours: the route's own.
    pub fn look(&mut self, t: f32, ours: Option<&super::Fleet>) {
        let began = Instant::now();
        let read = |hash, args: &[u64]| call(hash, args).map(vec);
        let (Some(at), Some(turned), Some(fov)) = (read(GET_FINAL_RENDERED_CAM_COORD, &[]), read(GET_FINAL_RENDERED_CAM_ROT, &[2]), call(GET_FINAL_RENDERED_CAM_FOV, &[])) else { return };
        if self.camera_at.is_none_or(|next| t >= next) {
            self.camera_at = Some(t + 0.1);
            let _ = writeln!(self.text, "cam {t:.3} {:.2} {:.2} {:.2} {:.2} {:.2} {:.2}", at[0], at[1], at[2], turned[0].to_degrees(), turned[2].to_degrees(), f32::from_bits(fov[0] as u32));
        }
        let mut all = vec![NOTHING; 2048];
        let n = unsafe { ltl_watch(at.as_ptr(), PEOPLE_TO, FAR, PEOPLE_TO, all.as_mut_ptr(), all.len() as i32) };
        if n < 0 && !self.failed {
            self.failed = true;
            log(if n == -1 { "bench route: watch: this game's lists can't be read" } else { "bench route: watch: nobody's limbs can be read in this game" });
        }
        all.truncate(match n { -1 => 0, n if n < 0 => (-2 - n) as usize, n => n as usize });
        let player = call(PLAYER_PED_ID, &[]).map_or([0, 0], |r| [r[0], r[1]]);
        self.far.look(t, [at[0], at[1], at[2], turned[2]], f32::from_bits(fov[0] as u32));
        self.take(t, at, &all, |id| if id == player { Some(String::from("player")) } else { ours?.name_of(id) });
        let took = began.elapsed();
        self.looks += 1;
        self.took += took;
        self.worst = self.worst.max(took);
    }

    fn take(&mut self, t: f32, camera: [f32; 3], all: &[Watched], ours: impl Fn(Entity) -> Option<String>) {
        for w in all {
            let (far, person) = (apart(w.place, camera), w.kind == 3);
            let track = match self.tracks.get_mut(&w.id) {
                Some(track) => track,
                None => {
                    let Some(model) = model_of(w.id) else { continue };
                    let sort = *self.sorts.entry(model).or_insert_with(|| match person {
                        true => (!yes(IS_PED_HUMAN, &w.id)).then_some(ANIMAL),
                        false => SORTS.iter().find(|s| yes(s.1, &[model])).map(|s| s.0),
                    });
                    let outfit = if person { call(GET_EQUIPPED_OUTFIT_FOR_PED, &w.id).map_or(0, |r| r[0] as u32) } else { 0 };
                    let n = self.many;
                    self.many += 1;
                    let mine = ours(w.id).unwrap_or_else(|| String::from("-"));
                    let _ = writeln!(self.text, "new {t:.3} {n} {} {model} {outfit} {mine} {} {}", sort.map_or(if person { "person" } else { "car" }.into(), |s| s.replace(' ', "-")), w.id[0], w.id[1]);
                    if w.steps != [0; 4] {
                        let _ = writeln!(self.text, "steps {n} {} {} {} {}", w.steps[0], w.steps[1], w.steps[2], w.steps[3]);
                    }
                    let first = (f32::MIN, *w, Asked::default());
                    self.tracks.entry(w.id).or_insert(Track { n, last: first, told: first, speed: [0.0; 3], ask_at: f32::MIN, pose_at: f32::MIN, kept: 0 })
                }
            };
            let mut asked = track.last.2;
            if t >= track.ask_at && far < ASKED_TO {
                // (not all in the same frame)
                track.ask_at = t + ASKED + (track.n % 8) as f32 * 0.01;
                if !person && far < WHEELS_TO && let Some(wheels) = super::wheels::look(w.id, &mut track.kept) {
                    let _ = writeln!(self.text, "wheels {t:.3} {} {wheels} {:.3}", track.n, w.place[2]);
                }
                asked = if person {
                    Asked { seated: yes(IS_PED_IN_ANY_VEHICLE, &[w.id[0], w.id[1], 0]), does: seen_doing(w.id, t, w.place, w.heading).what, ready: yes(IS_PED_READY_TO_RENDER, &w.id) }
                } else {
                    Asked { seated: call(GET_PED_IN_VEHICLE_SEAT, &[w.id[0], w.id[1], u64::from(-1i32 as u32)]).is_some_and(|r| [r[0], r[1]] != [0, 0] && there([r[0], r[1]])), does: 0, ready: true }
                };
            }
            let mut w = *w;
            if far > LIMBS_TO && !asked.seated {
                w.stiff = -1.0;
            }
            let w = &w;
            let now = (t, *w, asked);
            let first = track.told.0 == f32::MIN;
            if first || changed(&track.told, track.speed, t, w, asked) {
                if !first && track.last.0 > track.told.0 {
                    line(&mut self.text, track.n, &track.last);
                }
                line(&mut self.text, track.n, &now);
                let dt = t - track.last.0;
                track.speed = if first || dt <= 0.0 { [0.0; 3] } else { std::array::from_fn(|i| (w.place[i] - track.last.1.place[i]) / dt) };
                if track.speed.iter().any(|v| v.abs() > 100.0) {
                    track.speed = [0.0; 3];   // (it was put there, it does not go on like this)
                }
                track.told = now;
            }
            track.last = now;
            if w.stiff >= 0.0 && t >= track.pose_at {
                track.pose_at = t + if w.alpha < 255 { 0.1 } else { 0.2 };
                let _ = write!(self.text, "pose {t:.3} {}", track.n);
                for v in w.limbs.iter().flatten() {
                    let _ = if v.is_finite() { write!(self.text, " {:.0}", v * 100.0) } else { write!(self.text, " -") };
                }
                self.text.push('\n');
            }
        }
        let here: std::collections::HashSet<Entity> = all.iter().map(|w| w.id).collect();
        let text = &mut self.text;
        self.tracks.retain(|id, track| {
            let stays = here.contains(id);
            if !stays {
                if track.last.0 > track.told.0 {
                    line(text, track.n, &track.last);
                }
                let _ = writeln!(text, "gone {t:.3} {}", track.n);
            }
            stays
        });
    }

    /// Everything the game keeps about those nearest to the camera, at the seconds of [`FULL_AT`].
    pub fn full(&mut self, t: f32) {
        if FULL_AT.get(self.fulls).is_none_or(|&at| t < at) {
            return;
        }
        self.fulls += 1;
        let (began, Some(at)) = (Instant::now(), call(GET_FINAL_RENDERED_CAM_COORD, &[]).map(vec)) else { return };
        let mut room = vec![0u8; FULL_ROOM];
        for people in [1, 0] {
            let mut game = [0u64; 3];
            let n = unsafe { ltl_full(people, at.as_ptr(), FULL_TO, FULL_MOST, room.as_mut_ptr(), room.len() as u64, game.as_mut_ptr()) };
            let Ok(n) = usize::try_from(n) else { return log("bench route: watch full: this game's lists can't be read") };
            self.whole.extend(b"LOOK");
            self.whole.extend(t.to_le_bytes());
            self.whole.extend((people as u32).to_le_bytes());
            [n as u64, game[0], game[1], game[2]].iter().for_each(|v| self.whole.extend(v.to_le_bytes()));
            self.whole.extend(&room[..n]);
        }
        log(&format!("bench route: watch full at {t:.1}: {:.1} MB, {:.0} ms", self.whole.len() as f32 / 1e6, began.elapsed().as_secs_f32() * 1000.0));
    }

    /// A zone is over: its lines, and what it cost.
    pub fn finish(&mut self, zone: &str, whose: &str) {
        for track in self.tracks.values().filter(|x| x.last.0 > x.told.0) {
            line(&mut self.text, track.n, &track.last);
        }
        let ms = |d: Duration| d.as_secs_f32() * 1000.0;
        log(&format!("bench route: watch {zone}: {} looks, {:.2} ms each, {:.1} ms at most; {} people and vehicles", self.looks, ms(self.took) / self.looks.max(1) as f32, ms(self.worst), self.many));
        let all = std::mem::take(self);
        let text = format!("zone {zone} {whose}\n{}", all.text);
        let Some(path) = std::env::var("LARP_BENCH_RESULTS").ok().filter(|p| !p.trim().is_empty()) else { return log(&text) };
        let path = std::path::Path::new(path.trim());
        let write = |what: &str, bytes: &[u8]| {
            let path = path.with_file_name(format!("{}-{what}", path.file_stem().unwrap_or_default().to_string_lossy()));
            if let Err(e) = std::fs::OpenOptions::new().create(true).append(true).open(&path).and_then(|mut f| std::io::Write::write_all(&mut f, bytes)) {
                log(&format!("bench route: watch: {} could not be written: {e}", path.display()));
            }
        };
        write("watch.txt", text.as_bytes());
        write("far.txt", format!("zone {zone} {whose}\n{}", all.far.text).as_bytes());
        if !all.whole.is_empty() {
            write("full.bin", &[&b"ZONE"[..], &(zone.len() as u32).to_le_bytes(), zone.as_bytes(), &all.whole].concat());
        }
    }
}

impl super::Fleet {
    /// Which of the route's own this is, as the log has them: c5, p12; d3 a driver.
    fn name_of(&self, id: Entity) -> Option<String> {
        let own = self.cars.iter().position(|c| c.id == id).map(|i| format!("{}{}", if self.cars[i].car.kind == super::Kind::Car { 'c' } else { 'p' }, i + 1));
        own.or_else(|| self.drivers.iter().position(|d| d.id == id).map(|i| format!("d{}", i + 1)))
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    unsafe extern "C" {
        fn ltl_watch_walk(pool: *const u64, handle: *const (), skeleton: *const (), cores: *const u64, near_to: *const f32, radius: f32, out: *mut Watched, most: i32) -> i32;
    }
    extern "win64" fn its_number(person: *const u64, out: *mut u64, _kind: u32) {
        unsafe { *out = *person };
    }
    extern "win64" fn its_part(person: *const u64) -> *const u8 {
        unsafe { *person.add(0x40 / 8) as *const u8 }
    }

    fn put<T: Copy>(to: &mut [u8], at: usize, v: T) {
        assert!(at + size_of::<T>() <= to.len());
        unsafe { to.as_mut_ptr().add(at).cast::<T>().write_unaligned(v) };
    }

    /// The game's hash of a name.
    fn hash(name: &str) -> u32 {
        let h = name.bytes().fold(0u32, |h, c| { let h = h.wrapping_add(u32::from(c)); let h = h.wrapping_add(h << 10); h ^ h >> 6 });
        let h = h.wrapping_add(h << 3);
        let h = h ^ h >> 11;
        h.wrapping_add(h << 15)
    }

    /// Three people: one in the pose the body was built in, one with the hands down, one with no skeleton yet. The body's root is turned
    /// and moved, as the way back from the built pose has it.
    #[test]
    fn limbs_and_fading_are_read() {
        const BONES: [&str; 10] = ["skel_pelvis", "skel_head", "skel_l_forearm", "skel_r_forearm", "skel_l_hand", "skel_r_hand", "skel_l_calf", "skel_r_calf", "skel_l_foot", "skel_r_foot"];
        let built = |b: usize| [b as f32 * 0.1, 0.2 - b as f32 * 0.05, 1.0 + b as f32 * 0.03];
        let (mut names, mut bind, mut body) = (vec![0xFFu8; 16 * 8], vec![0u8; 10 * 64], vec![0u8; 0x80]);
        for (b, name) in BONES.iter().enumerate() {
            let mut k = hash(name) as usize & 15;
            while names[k * 8..k * 8 + 4] != [0xFF; 4] { k = (k + 1) & 15 }
            put(&mut names, k * 8, [hash(name), b as u32]);
            // (a quarter turn: x' = y, y' = -x, then moved so that the bone comes to 0)
            let p = built(b);
            put(&mut bind, b * 64, [[0.0f32, -1.0, 0.0, 0.0], [1.0, 0.0, 0.0, 0.0], [0.0, 0.0, 1.0, 0.0], [-p[1], p[0], -p[2], 1.0]]);
        }
        put(&mut body, 0x18, 16u32);
        put(&mut body, 0x20, names.as_ptr());
        put(&mut body, 0x30, bind.as_ptr());
        put(&mut body, 0x6C, 10u16);
        let posed = |hand: f32| {
            let mut bones = vec![0u8; 10 * 0x60 + 0x30 + 20];
            for b in 0..10 {
                let mut p = built(b);
                p[2] -= if b == 4 { hand } else { 0.0 };
                put(&mut bones, (11 + (9 - b)) * 0x30 + 0x10, p);
                put(&mut bones, 10 * 0x60 + 0x30 + b * 2, 9 - b as i16);
            }
            let mut pose = vec![0u8; 0x1E0];
            put(&mut pose, 0, Box::leak(bones.into_boxed_slice()).as_ptr());
            put(&mut pose, 0x18, body.as_ptr());
            put(&mut pose, 0x1D8, 10u32);
            let mut part = vec![0u8; 0x1B0];
            put(&mut part, 0x1A0, Box::leak(pose.into_boxed_slice()).as_ptr());
            Box::leak(part.into_boxed_slice()).as_ptr()
        };
        const SIZE: usize = 0x100;
        let mut all = vec![0u8; 4 * SIZE];
        for (i, part) in [posed(0.0), posed(0.5), std::ptr::null()].into_iter().enumerate() {
            let v = &mut all[i * SIZE..][..SIZE];
            put(v, 0, i as u64 + 1);
            (v[0x20], v[0x30], v[0x34], v[0x90], v[0x94]) = (1, 3, 1, 100 + i as u8, 0x40);
            put(v, 0x40, part);
            put(v, 0x88, 150u16);
            v[0x96] = 0x15;
            put(v, 0xC0, [5u16, 1]);
            put(v, 0x9C, 3u32 << 17 | i as u32);
            put(v, 0xE8, 5u32 << 18 | 7 << 22);
            put(v, 0x50, [-1.0f32, 0.0]);
            put(v, 0x68, 1.0f32);
            put(v, 0x70, [5.0f32, 1.0, 2.0]);
            put(v, 0x7C, 1i16);
        }
        let flags = [0x1_FFFFu32, 0x1_FFFF, 0x1_FFFF, 0];
        let pool = [all.as_ptr() as u64, SIZE as u64 | 4 << 32, 3, 0, 0, flags.as_ptr() as u64, 0x1_FFFF];
        // (19 kinds of part; the first has none of kind 18, the others have the store's second and first)
        let mut rows = [0xFFFFu16; 3 * 19];
        (rows[19 + 18], rows[2 * 19 + 18]) = (1, 0);
        let mut store = [0u8; 0x80];
        (store[0x2A], store[0x40 + 0x2A]) = (16, 7);
        let mut stores = [0u64; 19 * 2];
        (stores[36], stores[37]) = (store.as_ptr() as u64, 0x40);
        let cores = [0, 0, 19 << 32, 0, rows.as_ptr() as u64, 0, stores.as_ptr() as u64];
        let mut out = [NOTHING; 4];
        let n = unsafe { ltl_watch_walk(pool.as_ptr(), its_number as *const (), its_part as *const (), cores.as_ptr(), [30.0f32, 0.0, 0.0].as_ptr(), 20.0, out.as_mut_ptr(), 4) };
        assert_eq!(n, 3);
        assert_eq!((out[1].id, out[1].place, out[1].alpha, out[1].visible, out[1].fade), ([2, 0], [37.0, 1.0, 2.0], 101, 1, 0x40));
        assert_eq!(out[1].sort, [150, 0x15, 5, 1, 7, 5, 0xFFFF, 0xFFFF]);
        assert_eq!((out[0].sort[4], out[2].sort[4]), (0xFFFF, 16));
        assert!((out[0].heading - std::f32::consts::FRAC_PI_2).abs() < 1e-5 && out[0].up == 1.0);
        assert!(out[0].stiff.abs() < 1e-5 && (out[1].stiff - 0.5).abs() < 1e-5 && out[2].stiff == -1.0, "{:?}", [out[0].stiff, out[1].stiff, out[2].stiff]);
        assert!((out[1].limbs[3][2] - (0.12 - 0.5)).abs() < 1e-5 && out[2].limbs[0][0].is_nan());
    }

    /// Two people: the first has a part of kind 45h that points to something, the second has not got that part.
    #[test]
    fn everything_of_a_person_is_read() {
        unsafe extern "C" {
            fn ltl_full_walk(pool: *const u64, handle: *const (), records: *const u8, cores: *const u8, near_to: *const f32, radius: f32, most: i32, to: *mut u8, room: u64) -> i64;
        }
        const SIZE: usize = 0x100;
        let there = vec![7u8; 0x100];
        let mut parts = vec![0u8; 3 * 0x20];
        put(&mut parts, 2 * 0x20 + 8, there.as_ptr());
        let (rows, stores) = ([[0xFFFFu16, 2], [0xFFFF, 0xFFFF]], [[0u64, 0], [parts.as_ptr() as u64, 0x20]]);
        let mut records = vec![0xFFu8; 0x238 * 4];
        let r = &mut records[0x238 * 3..];
        put(r, 0x14, 2u32);
        put(r, 0x20, rows.as_ptr());
        put(r, 0x30, stores.as_ptr());
        r[0x45] = 1;
        // (the second has a core part, in a table of its own: column 18)
        let core = [9u8; 0x50];
        let mut core_rows = [0xFFFFu16; 2 * 20];
        core_rows[20 + 18] = 0;
        let mut core_stores = [[0u64; 2]; 20];
        core_stores[18] = [core.as_ptr() as u64, 0x50];
        let mut cores = [0u8; 0x40];
        put(&mut cores, 0x14, 20u32);
        put(&mut cores, 0x20, core_rows.as_ptr());
        put(&mut cores, 0x30, core_stores.as_ptr());
        let mut all = vec![0u8; 2 * SIZE];
        for i in 0..2 {
            let v = &mut all[i * SIZE..][..SIZE];
            put(v, 0, i as u64 + 1);
            (v[0x20], v[0x30]) = (1, 3);
            put(v, 0x70, [5.0f32 + i as f32, 1.0, 2.0]);
            put(v, 0x9C, 3u32 << 17 | i as u32);
        }
        let flags = [0x1_FFFFu32; 2];
        let pool = [all.as_ptr() as u64, SIZE as u64 | 2 << 32, 2, 0, 0, flags.as_ptr() as u64, 0x1_FFFF];
        let mut to = vec![0u8; 4 << 20];
        let n = unsafe { ltl_full_walk(pool.as_ptr(), its_number as *const (), records.as_ptr(), cores.as_ptr(), [0.0f32; 3].as_ptr(), 20.0, 9, to.as_mut_ptr(), to.len() as u64) } as usize;
        let word = |at: usize| u32::from_le_bytes(to[at..at + 4].try_into().unwrap());
        let (mut at, mut seen) = (0, Vec::new());
        while at < n {
            seen.push((word(at), 0, 0, 0));   // (whose)
            at += 32;
            while word(at) != u32::MAX || word(at + 8) != 0 {
                seen.push((word(at), word(at + 4), word(at + 8), to[at + 12]));
                at += 12 + word(at + 8) as usize;
            }
            at += 12;
        }
        assert_eq!(seen, [(1, 0, 0, 0), (0, u32::MAX, 0x100, 1), (0x45, u32::MAX, 0x20, 0), (0x45, 8, 0x100, 7), (0x2001, u32::MAX, 40, 0xFF), (2, 0, 0, 0), (0, u32::MAX, 0x100, 2), (0x2001, u32::MAX, 40, 0xFF), (0x2000, u32::MAX, 0x40, 9)]);
    }

    #[test]
    fn a_line_is_written_when_something_changes() {
        let at = |x: f32| Watched { place: [x, 0.0, 0.0], alpha: 255, visible: 1, stiff: 0.5, up: 1.0, ..NOTHING };
        let told = (1.0, at(0.0), Asked::default());
        let says = |t, w: Watched| changed(&told, [2.0, 0.0, 0.0], t, &w, Asked::default());
        assert!(!says(1.5, at(1.0)) && says(1.5, at(1.3)));   // (on its way, off it)
        assert!(says(1.5, Watched { alpha: 254, ..at(1.0) }) && says(1.5, Watched { stiff: 0.01, ..at(1.0) }));
        assert!(changed(&told, [2.0, 0.0, 0.0], 1.5, &at(1.0), Asked { seated: true, ..Asked::default() }));
    }
}
