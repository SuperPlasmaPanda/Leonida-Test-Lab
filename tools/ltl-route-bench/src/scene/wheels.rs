//! The wheels of our cars: turned and steered by the way a car has gone, not by the game, which turns those of a car that drives, and ours
//! are put in place (wheels.hpp). As the way is the route's, a wheel stands the same at the same moment of every run.

use super::Entity;

/// As wheels.hpp has it: the first wheel as it was drawn last, before it is turned on.
#[repr(C)]
#[derive(Debug, Clone, Copy, Default, PartialEq)]
pub struct Seen {
    turned: f32,
    radius: f32,
    speed: f32,
    steered: f32,
    /// (m) How far its spring is pressed, and from where on: the wheel is drawn higher by the difference.
    pressed: f32,
    pressed_from: f32,
    /// The steering is drawn times this.
    times: f32,
    touching: i32,
    forces: i32,
    marks: u32,
}

/// For `watch`: angle, radius, speed (radians a second), steered, spring (m: pressed, from), what the steering is drawn times, how many wheels touch something and have
/// forces, the marks.
impl std::fmt::Display for Seen {
    fn fmt(&self, to: &mut std::fmt::Formatter) -> std::fmt::Result {
        write!(to, "{:.3} {:.3} {:.2} {:.3} {:.4} {:.4} {:.3} {} {} {:x}", self.turned, self.radius, self.speed, self.steered, self.pressed, self.pressed_from, self.times, self.touching, self.forces, self.marks)
    }
}

unsafe extern "C" {
    fn ltl_wheels(id: *const Entity, kept: *mut usize, settle: i32, way: *const f32, seen: *mut Seen) -> i32;
}

/// (s) A car is steered by how it turns within this time before and after.
const AROUND: f32 = 0.4;
/// (m) From the front wheels to the rear ones: about that of most cars.
const WHEELBASE: f32 = 2.8;
/// (m) Over less way than this it is steered less: one that hardly moves only sways.
const SHORT: f32 = 1.0;
/// (radians) No wheel is steered further.
const MOST_STEERED: f32 = 0.6;

/// How far a car has gone (metres, less as it goes back) and turned (radians, left is more) up to each key. A jump to somewhere else is no way.
#[derive(Debug, Clone, Default)]
pub struct Way(Vec<[f32; 3]>);

impl Way {
    /// keys: seconds, x, y, z, pitch, roll, yaw.
    pub fn of(keys: &[[f32; 7]]) -> Way {
        use std::f32::consts::{PI, TAU};
        // (added up in f64: thousands of small steps)
        let (mut gone, mut turned) = (0f64, 0f64);
        let first = keys.first().map(|k| [k[0], 0.0, 0.0]);
        Way(first.into_iter().chain(keys.windows(2).map(|k| {
            let (a, b) = (&k[0], &k[1]);
            if b[0] > a[0] {
                let [x, y, z] = [1, 2, 3].map(|i| b[i] - a[i]);
                let turn = (b[6] - a[6] + PI).rem_euclid(TAU) - PI;
                let (sin, cos) = (a[6] + turn / 2.0).sin_cos();
                gone += f64::from((x * x + y * y + z * z).sqrt().copysign(y * cos - x * sin));
                turned += f64::from(turn);
            }
            [b[0], gone as f32, turned as f32]
        })).collect())
    }

    fn at(&self, t: f32) -> [f32; 2] {
        let next = self.0.partition_point(|k| k[0] <= t);
        let (Some(a), Some(b)) = (self.0.get(next.saturating_sub(1)), self.0.get(next.min(self.0.len().saturating_sub(1)))) else { return [0.0; 2] };
        let part = if b[0] > a[0] { ((t - a[0]) / (b[0] - a[0])).clamp(0.0, 1.0) } else { 0.0 };
        [1, 2].map(|i| a[i] + (b[i] - a[i]) * part)
    }

    /// Metres gone, m/s, and how far the front wheels are steered (radians, left is more).
    pub fn wheels(&self, t: f32) -> [f32; 3] {
        let (a, b) = (self.at(t - AROUND), self.at(t + AROUND));
        let (gone, turned) = (b[0] - a[0], b[1] - a[1]);
        let steered = (WHEELBASE * turned / gone.abs().max(SHORT).copysign(gone)).atan();
        let speed = (self.at(t + 0.05)[0] - self.at(t - 0.05)[0]) * 10.0;
        [self.at(t)[0], speed, steered.clamp(-MOST_STEERED, MOST_STEERED)]
    }
}

/// Whether a wheel turned as far between two frames as its car went. from, to: metres gone and the angle it was drawn at; none: too little
/// way to tell, or so much that it may have gone round.
fn turned(from: [f32; 2], to: [f32; 2], radius: f32) -> Option<bool> {
    use std::f32::consts::{PI, TAU};
    let due = (from[0] - to[0]) / radius;
    let off = (to[1] - from[1] - due + PI).rem_euclid(TAU) - PI;
    (0.02..2.5).contains(&due.abs()).then_some(off.abs() < 0.5 * due.abs())
}

/// One car's.
#[derive(Debug, Clone, Default)]
pub struct Wheels {
    way: Way,
    /// Metres gone as they were turned last: how it was drawn is read in the next frame.
    to: Option<f32>,
    /// Metres gone and the angle, as the first wheel was last seen drawn.
    drawn: Option<[f32; 2]>,
    /// In so many frames it did turn as far as the car went since the one before ([`turned`]), and in so many that could be told.
    told: [u32; 2],
}

impl Wheels {
    pub fn of(keys: &[[f32; 7]]) -> Wheels {
        Wheels { way: Way::of(keys), ..Wheels::default() }
    }

    /// In each frame it is in the picture. waits: it stands until the timing begins.
    pub fn turn(&mut self, id: Entity, kept: &mut usize, t: f32, waits: bool) {
        let mut way = self.way.wheels(t);
        if waits {
            way[1] = 0.0;
        }
        self.took(way[0], ask(id, kept, true, Some(way)));
    }

    fn took(&mut self, to: f32, seen: Option<Seen>) {
        let drawn = self.to.replace(to).zip(seen).map(|(to, seen)| [to, seen.turned]);
        if let Some(did) = self.drawn.zip(drawn).and_then(|(from, to)| turned(from, to, seen?.radius)) {
            self.told = [self.told[0] + u32::from(did), self.told[1] + 1];
        }
        self.drawn = drawn;
    }

    /// Whether its wheels turn; none: no frame could be told by. (One frame of four is enough: frames that differ much in length judge a wheel
    /// that turns wrongly, and one that stands still never turned as far as its car went.)
    pub fn turns(&self) -> Option<bool> {
        (self.told[1] > 0).then_some(self.told[0] * 4 >= self.told[1])
    }

    /// It is out of the picture, or somewhere else at once: the next frame can't be compared with the last.
    pub fn rest(&mut self) {
        (self.to, self.drawn, self.told) = (None, None, [0; 2]);
    }
}

fn ask(id: Entity, kept: &mut usize, settle: bool, way: Option<[f32; 3]>) -> Option<Seen> {
    let mut seen = Seen::default();
    let n = unsafe { ltl_wheels(&id, kept, settle.into(), way.as_ref().map_or(std::ptr::null(), |way| way.as_ptr()), &mut seen) };
    (n > 0).then_some(seen)
}

/// How a car's wheels stand; none: it has none, or is not there. kept: as ltl_thing_place has it.
#[cfg(feature = "watch")]
pub fn look(id: Entity, kept: &mut usize) -> Option<Seen> {
    ask(id, kept, false, None)
}

/// Metres from the camera: nearer than this a car's wheels are put on the road in each frame.
const NEAR: f32 = 60.0;
/// Those further away take turns, one in so many in a frame: their springs were let go before and seldom move.
const TURNS: usize = 16;

/// Whether the wheels of car i, so far away, are put on the road in this frame.
pub fn due(away: f32, i: usize, frame: usize) -> bool {
    away < NEAR || i % TURNS == frame % TURNS
}

/// The wheels of a car that is not turned in this frame are put on the road: those of a parked one hang too.
pub fn settle(id: Entity, kept: &mut usize) {
    ask(id, kept, true, None);
}

/// Whether this game's way to the wheels is known. It is looked for the first time, which takes some 30 ms.
pub fn known() -> bool {
    unsafe { ltl_wheels(&[0; 2], &mut 0, 0, std::ptr::null(), &mut Seen::default()) >= 0 }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_far_car_is_put_on_the_road_too() {
        for i in 0..40 {
            assert_eq!((0..TURNS).filter(|&frame| due(300.0, i, frame)).count(), 1);
            assert!((0..TURNS).all(|frame| due(NEAR - 1.0, i, frame)));
        }
    }

    unsafe extern "C" {
        fn ltl_wheels_in(car: *mut u8, table: *const u8, settle: i32, way: *const f32, seen: *mut Seen) -> i32;
    }

    const fn key(t: f32, x: f32, y: f32, yaw: f32) -> [f32; 7] {
        [t, x, y, 0.0, 0.0, 0.0, yaw]
    }

    #[test]
    fn the_way_is_what_a_car_has_driven() {
        use std::f32::consts::FRAC_PI_2;
        // (yaw 0 is north. North for 10 m, back for 4 m, stands, and is somewhere else at once, going west)
        let way = Way::of(&[key(0.0, 0.0, 0.0, 0.0), key(1.0, 0.0, 10.0, 0.0), key(2.0, 0.0, 6.0, 0.0), key(3.0, 0.0, 6.0, 0.0), key(3.0, 500.0, 0.0, FRAC_PI_2), key(4.0, 490.0, 0.0, FRAC_PI_2)]);
        for (t, gone) in [(-1.0, 0.0), (0.5, 5.0), (1.0, 10.0), (1.5, 8.0), (2.5, 6.0), (3.5, 11.0), (9.0, 16.0)] {
            assert!((way.at(t)[0] - gone).abs() < 1e-4, "{t}: {:?}", way.at(t));
        }
        assert!((way.wheels(0.5)[1] - 10.0).abs() < 1e-3 && (way.wheels(1.5)[1] + 4.0).abs() < 1e-3 && way.wheels(2.5)[1] == 0.0);
        assert!([0.5, 1.5, 2.5, 3.0, 3.5].iter().all(|&t| way.wheels(t)[2].abs() < 1e-5), "straight on, and a jump is no bend");
        assert_eq!(Way::of(&[]).wheels(1.0), [0.0; 3]);
    }

    #[test]
    fn the_front_wheels_are_steered_into_the_bend() {
        // (a circle of 20 m, 10 m/s, to the left: over north, so yaw grows)
        let circle = |side: f32, back: f32| Way::of(&(0..200).map(|i| { let a = i as f32 * 0.05; key(i as f32 * 0.1, side * 20.0 * a.cos(), back * 20.0 * a.sin(), side * back * a) }).collect::<Vec<_>>());
        let steered = circle(1.0, 1.0).wheels(10.0);
        assert!((steered[2] - (WHEELBASE / 20.0).atan()).abs() < 0.005 && (steered[1] - 10.0).abs() < 0.1, "{steered:?}");
        assert!((circle(-1.0, 1.0).wheels(10.0)[2] + steered[2]).abs() < 0.005, "to the right");
        // (turned over its sideways way on the spot: as far as a wheel goes, not further)
        assert!(Way::of(&[key(0.0, 0.0, 0.0, 0.0), key(1.0, 0.0, 0.5, 3.0)]).wheels(0.5)[2] <= MOST_STEERED);
    }

    #[test]
    fn a_wheel_that_stands_still_is_told_from_one_that_turns() {
        // (0.5 m on with a wheel of 0.35 m)
        let due = -0.5 / 0.35;
        assert_eq!(turned([10.0, 3.0], [10.5, 3.0 + due], 0.35), Some(true));
        assert_eq!(turned([10.0, -3.0], [10.5, -3.0 + due + std::f32::consts::TAU], 0.35), Some(true), "past the half turn");
        assert_eq!(turned([10.0, 3.0], [10.5, 3.0], 0.35), Some(false));
        assert_eq!(turned([10.0, 3.0], [10.5, 3.0 - due], 0.35), Some(false), "backwards");
        assert_eq!([turned([10.0, 3.0], [10.0, 3.0], 0.35), turned([10.0, 3.0], [12.0, 3.0], 0.35)], [None; 2]);

        // What is read in a frame is how the one before was drawn.
        let mut wheels = Wheels::default();
        let drawn = |gone: f32| Some(Seen { turned: -gone / 0.35, radius: 0.35, ..Seen::default() });
        let mut frame = |to: f32, seen| { wheels.took(to, seen); wheels.told };
        assert_eq!([frame(1.0, drawn(0.0)), frame(1.5, drawn(1.0)), frame(2.0, drawn(1.5)), frame(2.5, drawn(1.5)), frame(3.0, None), frame(3.5, drawn(3.0)), frame(4.0, drawn(3.5))],
            [[0, 0], [0, 0], [1, 1], [1, 2], [1, 2], [1, 2], [2, 3]]);
        let told = |told| Wheels { told, ..Wheels::default() }.turns();
        assert_eq!([told([0, 0]), told([0, 40]), told([9, 40]), told([10, 40])], [None, Some(false), Some(false), Some(true)]);
    }

    #[test]
    fn the_wheels_of_a_car_are_turned_and_no_others() {
        fn put<T: Copy>(to: &mut [u8], at: usize, v: T) {
            assert!(at + size_of::<T>() <= to.len());
            unsafe { to.as_mut_ptr().add(at).cast::<T>().write_unaligned(v) };
        }
        let get = |from: &[u8], at: usize| f32::from_ne_bytes(from[at..at + 4].try_into().unwrap());
        // (the car is the second in its table; its first wheel steers and has forces, the second neither, the third is another car's)
        let mut car = vec![0u8; 0x100];
        put(&mut car, 0x9C, 2u32 << 17 | 1);
        let mut model = vec![0u8; 0x220];
        put(&mut model, 0x218, 1.5f32);
        put(&mut car, 0x20, model.as_ptr() as usize);
        let (mut forces, mut spring) = (vec![0u8; 0x60], vec![0u8; 0x70]);
        put(&mut spring, 0x64, 0.25f32);
        put(&mut spring, 0x3C, 0.05f32);
        let mut wheels = vec![vec![0u8; 0x1300]; 3];
        for (i, wheel) in wheels.iter_mut().enumerate() {
            put(wheel, 0x1160, if i < 2 { car.as_ptr() as usize } else { 0x1234 });
            put(wheel, 0x1290, 0.35f32);
            put(wheel, 0x1280, 1.0f32);
        }
        put(&mut wheels[0], 0x1188, forces.as_mut_ptr() as usize);
        put(&mut wheels[0], 0x1180, spring.as_ptr() as usize);
        put(&mut wheels[0], 0x1198, 8u8);
        put(&mut wheels[0], 0x12BC, 0.1f32);
        put(&mut wheels[1], 0xA0, 5u64);
        let list: Vec<usize> = wheels.iter().map(|w| w.as_ptr() as usize).collect();
        let mut parts = vec![0u8; 2 * 0x100];
        put(&mut parts, 0x194, 3i32);
        put(&mut parts, 0x198, list.as_ptr() as usize);
        let mut rows = vec![0xFFFFu16; 2 * 60];
        rows[60 + 50] = 1;
        let mut stores = vec![0u8; 60 * 16];
        put(&mut stores, 50 * 16, parts.as_ptr() as usize);
        put(&mut stores, 50 * 16 + 8, 0x100u64);
        let mut table = vec![0u8; 0x40];
        put(&mut table, 0x14, 60u32);
        put(&mut table, 0x20, rows.as_ptr() as usize);
        put(&mut table, 0x30, stores.as_ptr() as usize);

        let mut seen = Seen::default();
        assert_eq!(unsafe { ltl_wheels_in(car.as_mut_ptr(), table.as_ptr(), 0, std::ptr::null(), &mut seen) }, 2);
        assert_eq!(seen, Seen { turned: 1.0, radius: 0.35, speed: 0.0, steered: 0.1, pressed: 0.25, pressed_from: 0.05, times: 1.5, touching: 1, forces: 1, marks: 8 });
        assert_eq!([get(&wheels[0], 0x1280), get(&spring, 0x3C)], [1.0, 0.05], "only looked at");
        assert_eq!(unsafe { ltl_wheels_in(car.as_mut_ptr(), table.as_ptr(), 1, std::ptr::null(), &mut seen) }, 2);
        assert_eq!([get(&wheels[0], 0x1280), get(&wheels[0], 0x12BC), get(&spring, 0x3C)], [1.0, 0.1, 0.25], "a parked car: only put on the road");

        // (100 m on: 45 times round and a bit)
        let way = [100.0f32, 7.0, 0.3];
        assert_eq!(unsafe { ltl_wheels_in(car.as_mut_ptr(), table.as_ptr(), 1, way.as_ptr(), &mut seen) }, 2);
        let angle = (-100.0f64 / 0.35f32 as f64 + 45.0 * std::f64::consts::TAU) as f32;
        assert!((get(&wheels[0], 0x1280) - angle).abs() < 1e-4 && (get(&wheels[1], 0x1280) - angle).abs() < 1e-4, "{} {angle}", get(&wheels[0], 0x1280));
        assert_eq!([get(&forces, 0x14), get(&wheels[0], 0x12BC), get(&wheels[0], 0x12C4), get(&wheels[1], 0x12BC), get(&wheels[2], 0x1280)], [7.0 / 0.35, 0.3, 0.3, 0.0, 1.0]);

        assert_eq!([get(&spring, 0x3C), get(&spring, 0x64)], [0.25, 0.25], "drawn no lower and no higher than it stands on a flat road");

        // (a car without wheels, a boat say)
        rows[60 + 50] = 0xFFFF;
        assert_eq!(unsafe { ltl_wheels_in(car.as_mut_ptr(), table.as_ptr(), 1, way.as_ptr(), &mut seen) }, 0);
    }
}
