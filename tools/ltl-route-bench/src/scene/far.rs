//! With `watch` in a route: the cars far away that are no vehicles (far.hpp says what they are), so that they can be counted and replayed.
//! They go to a file of their own beside the route's log (`…-far.txt`), after a line `zone <name> <whose>`:
//!
//! `far <t> <stand-ins> <of them vehicles now> <copies drawn> <of a vehicle> <of a stand-in> <of another> <the last two, in the picture>`: each second.
//! `car <t> <n> <number in the game's list> <model> <look 1> <look 2>`: a stand-in that was not there before.
//! `at <t> <n> <x> <y> <z> <way x> <way y> <way z> <speed> <batch> <slot>`: where it is, when it left the way it went or was drawn otherwise.
//! `is <t> <n> <handle 1> <handle 2>`: it is that vehicle now (the handle that `new` has in …-watch.txt); 0 0: it is none any more.
//! `gone <t> <n>`.
//! `copy <t> <batch> <slot> <look> <whose> <colour> <metal> <rough> <twelve numbers of its matrix>`: what is drawn that is no vehicle's, when it
//! is new, looks otherwise or, if no stand-in's, was moved (a stand-in's place is in its own lines).
//! `free <t> <batch> <slot>`: drawn no more.

use super::{Entity, apart, log};
use std::collections::HashMap;
use std::fmt::Write;

/// Seconds between two looks.
const EACH: f32 = 0.2;
/// Metres off the straight way it went: written down.
const TURNED: f32 = 0.1;

/// As far.hpp has them.
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq)]
struct StandIn {
    number: u32,
    life: u32,
    model: u32,
    look: [u32; 2],
    place: [f32; 3],
    way: [f32; 3],
    up: f32,
    speed: f32,
    state: u32,
    flags: u32,
    batch: i16,
    slot: i16,
    vehicle: Entity,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq)]
struct Drawn {
    look: u64,
    batch: i16,
    slot: i16,
    whose: u32,
    matrix: [f32; 12],
    colour: u32,
    metal: u8,
    rough: u8,
    fade: u16,
}

unsafe extern "C" {
    fn ltl_far(standing: *mut StandIn, most_standing: i32, drawn: *mut Drawn, most_drawn: i32, n_drawn: *mut i32) -> i32;
}

struct Track {
    n: usize,
    /// The last look, and the last that was written down with the speed it had then.
    last: (f32, StandIn),
    told: (f32, StandIn),
    speed: [f32; 3],
}

#[derive(Default)]
pub struct Far {
    pub text: String,
    next: Option<f32>,
    second: Option<f32>,
    many: usize,
    cars: HashMap<(u32, u32), Track>,
    copies: HashMap<(i16, i16), Drawn>,
    failed: bool,
}

/// Is `p` in a picture `wide` radians to each side, for a camera at x, y, z that is turned by `view[3]`? (Houses and hills are not asked about.)
fn in_picture(view: [f32; 4], wide: f32, p: [f32; 3]) -> bool {
    let (x, y) = (p[0] - view[0], p[1] - view[1]);
    let ahead = -view[3].sin() * x + view[3].cos() * y;
    ahead > 0.0 && ahead >= x.hypot(y) * wide.cos()
}

fn at_line(text: &mut String, n: usize, (t, s): &(f32, StandIn)) {
    let ([x, y, z], [a, b, c]) = (s.place, s.way);
    let _ = writeln!(text, "at {t:.3} {n} {x:.2} {y:.2} {:.2} {a:.3} {b:.3} {c:.3} {:.2} {} {}", z + s.up, s.speed, s.batch, s.slot);
}

impl Far {
    /// `view`: the camera's place and its turn (radians); `fov`: the picture's height in degrees.
    pub fn look(&mut self, t: f32, view: [f32; 4], fov: f32) {
        if self.failed || self.next.is_some_and(|next| t < next) {
            return;
        }
        self.next = Some(t + EACH);
        let (mut standing, mut drawn, mut n_drawn) = (vec![StandIn::default(); 4096], vec![Drawn::default(); 16384], 0);
        let n = unsafe { ltl_far(standing.as_mut_ptr(), standing.len() as i32, drawn.as_mut_ptr(), drawn.len() as i32, &mut n_drawn) };
        let Ok(n) = usize::try_from(n) else {
            self.failed = true;
            return log("bench route: watch: this game's list of the cars far away can't be read");
        };
        // (as wide as 16:9 is; a wider picture shows a few more)
        let wide = ((fov.to_radians() / 2.0).tan() * 16.0 / 9.0).atan();
        self.take(t, view, wide, &standing[..n], &drawn[..n_drawn as usize]);
    }

    fn take(&mut self, t: f32, view: [f32; 4], wide: f32, standing: &[StandIn], drawn: &[Drawn]) {
        let text = &mut self.text;
        if self.second.is_none_or(|next| t >= next) {
            self.second = Some(t + 1.0);
            let of = |whose| drawn.iter().filter(|c| c.whose == whose).count();
            let seen = drawn.iter().filter(|c| c.whose != 1 && in_picture(view, wide, [c.matrix[3], c.matrix[7], c.matrix[11]])).count();
            let _ = writeln!(text, "far {t:.3} {} {} {} {} {} {} {seen}", standing.len(), standing.iter().filter(|s| s.vehicle != [0, 0]).count(), drawn.len(), of(1), of(2), of(3));
        }
        for s in standing {
            let track = self.cars.entry((s.number, s.life)).or_insert_with(|| {
                self.many += 1;
                let first = (f32::MIN, StandIn::default());
                Track { n: self.many - 1, last: first, told: first, speed: [0.0; 3] }
            });
            let (was, first) = (track.last, track.told.0 == f32::MIN);
            if first || (was.1.model, was.1.look) != (s.model, s.look) {
                let _ = writeln!(text, "car {t:.3} {} {} {} {} {}", track.n, s.number, s.model, s.look[0], s.look[1]);
            }
            let on: [f32; 3] = std::array::from_fn(|i| track.told.1.place[i] + track.speed[i] * (t - track.told.0));
            let turned = (0..3).any(|i| (track.told.1.way[i] - s.way[i]).abs() > 0.05);
            if first || turned || apart(on, s.place) > TURNED || (track.told.1.batch, track.told.1.slot) != (s.batch, s.slot) {
                if !first && was.0 > track.told.0 {
                    at_line(text, track.n, &was);
                }
                at_line(text, track.n, &(t, *s));
                track.speed = if first { [0.0; 3] } else { std::array::from_fn(|i| (s.place[i] - was.1.place[i]) / (t - was.0)) };
                track.told = (t, *s);
            }
            if was.1.vehicle != s.vehicle {
                let _ = writeln!(text, "is {t:.3} {} {} {}", track.n, s.vehicle[0], s.vehicle[1]);
            }
            track.last = (t, *s);
        }
        self.cars.retain(|_, track| {
            let stays = track.last.0 == t;
            if !stays {
                if track.last.0 > track.told.0 {
                    at_line(text, track.n, &track.last);
                }
                let _ = writeln!(text, "gone {t:.3} {}", track.n);
            }
            stays
        });
        let mut now = HashMap::new();
        for c in drawn.iter().filter(|c| c.whose != 1) {
            let key = (c.batch, c.slot);
            let same = |a: &Drawn| (a.look, a.whose, a.colour, a.metal, a.rough) == (c.look, c.whose, c.colour, c.metal, c.rough) && (c.whose == 2 || a.matrix == c.matrix);
            if !self.copies.get(&key).is_some_and(same) {
                let _ = write!(text, "copy {t:.3} {} {} {} {} {} {} {}", c.batch, c.slot, c.look, c.whose, c.colour, c.metal, c.rough);
                c.matrix.iter().for_each(|v| { let _ = write!(text, " {v:.3}"); });
                text.push('\n');
            }
            now.insert(key, *c);
        }
        for (batch, slot) in self.copies.keys().filter(|k| !now.contains_key(k)) {
            let _ = writeln!(text, "free {t:.3} {batch} {slot}");
        }
        self.copies = now;
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    unsafe extern "C" {
        fn ltl_far_walk(game: *const u64, standing: *mut StandIn, drawn: *mut Drawn, most: i32, n_drawn: *mut i32) -> i32;
    }
    extern "win64" fn its_number(vehicle: *const u64, out: *mut u64, _kind: u32) {
        unsafe { *out = *vehicle };
    }

    fn put<T: Copy>(to: &mut [u8], at: usize, v: T) {
        assert!(at + size_of::<T>() <= to.len());
        unsafe { to.as_mut_ptr().add(at).cast::<T>().write_unaligned(v) };
    }

    /// Four places in the list of stand-ins: one that drives far away and is drawn, one that is a vehicle now, one that is to be taken away, a free one.
    /// One batch with four copies: the first stand-in's, a vehicle's, a free one, and another's.
    #[test]
    fn stand_ins_and_their_copies_are_read() {
        const SIZE: usize = 3248;
        let places = [[10.0f32, 20.0, 5.0, 0.0], [1.0, 2.0, 3.0, 0.0], [0.0; 4]];
        let ways = [[0.0f32, 1.0, 0.0, 0.0]; 3];
        let goes = [0u8, 0, 1];
        let mut all = vec![0u8; 4 * SIZE];
        for i in 0..3 {
            let it = &mut all[i * SIZE..][..SIZE];
            put(it, 0xABC, 70 + i as u32);
            put(it, 0xAAC, [5u32, 6]);
            put(it, 0xB48, [0i16, 0]);
            put(it, 0xC28, places[i].as_ptr());
            put(it, 0xC30, ways[i].as_ptr());
            put(it, 0xC38, &raw const goes[i]);
            put(it, 0xC74, 0.5f32);
            put(it, 0xC84, 12.0f32);
            put(it, 0xC98, u32::from(i == 0));
            put(it, 0xC58, 3u32 << 17 | 0x8000 | 1);
        }
        let flags = [0x1_FFFFu32 | 9 << 17, 0x1_FFFF, 0x1_FFFF, 0];
        let standing = [all.as_ptr() as u64, SIZE as u64 | 4 << 32, 3, 0, 0, flags.as_ptr() as u64, 0x1_FFFF];
        let vehicles_at = [[0u64; 8], [44; 8]];
        let vehicle_flags = [0u32, 0x1_FFFF | 3 << 17];
        let vehicles = [vehicles_at.as_ptr() as u64, 64 | 2 << 32, 1, 0, 0, vehicle_flags.as_ptr() as u64, 0x1_FFFF];

        let mut matrices = vec![0u8; 4 * 64];
        for i in 0..4 {
            put(&mut matrices, i * 64, [[1.0f32, 0.0, 0.0, 10.0 + i as f32], [0.0, 1.0, 0.0, 20.0], [0.0, 0.0, 1.0, 5.5]]);
            put(&mut matrices, i * 64 + 0x34, 0xAABBCCu32);
            (matrices[i * 64 + 0x3E], matrices[i * 64 + 0x3F]) = (1, 2);
        }
        let (mut store, mut data, mut thing) = (vec![0u8; 0xA0], vec![0u8; 0x118], vec![0u8; 0x40]);
        put(&mut store, 0x90, matrices.as_ptr());
        put(&mut store, 0x98, 4u16);
        put(&mut data, 0x110, store.as_ptr());
        let things = [0u64, vehicles_at[1].as_ptr() as u64, 0, 0];
        put(&mut thing, 0x10, things.as_ptr());
        put(&mut thing, 0x38, data.as_ptr());
        let askers = [all.as_ptr() as u64 + 0xB48, 0, 0, places.as_ptr() as u64];
        let mut batch = vec![0u8; 0x40];
        put(&mut batch, 0, thing.as_ptr());
        put(&mut batch, 0x0C, 4u32);
        put(&mut batch, 0x10, askers.as_ptr());
        // (two looks share the batch, a third place in the list is free)
        let mut looks = vec![0x80u8; 0x110];
        (looks[0], looks[5]) = (1, 2);
        put(&mut looks, 16, 900u64);
        put(&mut looks, 24, 0i16);
        put(&mut looks, 16 + 5 * 16, 800u64);
        put(&mut looks, 24 + 5 * 16, 0i16);

        let game = [standing.as_ptr() as u64, vehicles.as_ptr() as u64, its_number as *const () as u64, batch.as_ptr() as u64, 1, looks.as_ptr() as u64, 1];
        let (mut out, mut drawn, mut n_drawn) = ([StandIn::default(); 8], [Drawn::default(); 8], 0);
        let n = unsafe { ltl_far_walk(game.as_ptr(), out.as_mut_ptr(), drawn.as_mut_ptr(), 8, &mut n_drawn) };
        assert_eq!((n, n_drawn), (2, 3));
        assert_eq!(out[0], StandIn { number: 0, life: 9, model: 70, look: [5, 6], place: [10.0, 20.0, 5.0], way: [0.0, 1.0, 0.0], up: 0.5, speed: 12.0, state: 1, flags: 0, batch: 0, slot: 0, vehicle: [0, 0] });
        assert_eq!((out[1].number, out[1].vehicle), (1, [44, 0]));
        assert_eq!(drawn[..3].iter().map(|c| (c.slot, c.whose)).collect::<Vec<_>>(), [(0, 2), (1, 1), (3, 3)]);
        assert_eq!((drawn[0].look, drawn[0].matrix[3], drawn[0].colour, drawn[0].metal, drawn[0].rough), (800, 10.0, 0xAABBCC, 1, 2));
    }

    #[test]
    fn a_car_is_written_down_when_it_comes_turns_becomes_a_vehicle_and_goes() {
        let car = |t: f32| StandIn { number: 4, model: 7, place: [0.0, 100.0 + 10.0 * t, 0.0], way: [0.0, 1.0, 0.0], batch: 1, slot: 2, ..Default::default() };
        let copy = |t: f32| Drawn { look: 9, batch: 1, slot: 2, whose: 2, matrix: [0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 100.0 + 10.0 * t, 0.0, 0.0, 0.0, 0.0], ..Default::default() };
        let mut far = Far::default();
        let mut look = |t: f32, cars: &[StandIn], copies: &[Drawn]| far.take(t, [0.0; 4], 0.7, cars, copies);
        for i in 0..4 {
            let t = i as f32 * 0.25;
            look(t, &[car(t)], &[copy(t)]);
        }
        look(1.0, &[StandIn { vehicle: [3, 4], ..car(1.0) }], &[]);
        look(1.25, &[], &[]);
        let said: Vec<&str> = far.text.lines().map(|l| l.split(' ').next().unwrap()).collect();
        // (its speed is known from the second look on; then nothing is said until it is a vehicle)
        assert_eq!(said, ["far", "car", "at", "copy", "at", "far", "is", "free", "at", "gone"], "{}", far.text);
    }

    #[test]
    fn the_picture_is_ahead_of_the_camera() {
        // (turned by a quarter: it looks along -x)
        let view = [0.0, 0.0, 0.0, std::f32::consts::FRAC_PI_2];
        assert_eq!([[-100.0, 0.0, 0.0], [100.0, 0.0, 0.0], [-100.0, 50.0, 0.0], [0.0, 100.0, 0.0]].map(|p| in_picture(view, 0.7, p)), [true, false, true, false]);
    }
}
