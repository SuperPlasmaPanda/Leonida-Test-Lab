//! The cars far away that are no vehicles, shown as they were recorded (far_show.hpp says what they are, far.rs records them).
//!
//! In a zone of a route, after its own things:
//! `far <look> <colour> <metal> <rough> [lit [<model> <paint> <number> <preset> <parts> …]]`: one of them. (Look 0: any that this game has, to
//! try it before anything is recorded.) lit: with lights, those of its model when that is named, as a `car` line has it.
//! `f <t> <x> <y> <z> <way x> <way y> <way z>`: where it is then, by the clock of the zone's cars. It is there from its first to its last; from
//! one without a way (0 0 0) to the next it is not.

use super::log;

/// As far_show.hpp has it, and how many there can be.
#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq)]
struct Shown {
    car: u32,
    colour: u32,
    look: u64,
    matrix: [f32; 16],
    metal: u8,
    rough: u8,
    lit: u8,
    no: u8,
    paint: [u32; 11],
    model: u64,
}
pub const MOST: usize = 1024;

unsafe extern "C" {
    fn ltl_far_show(want: *const Shown, n: i32) -> i32;
    fn ltl_far_look(after: u64) -> u64;
}

#[derive(Debug, Clone, Default, PartialEq)]
pub struct FarCar {
    pub look: u64,
    pub colour: u32,
    pub metal: u8,
    pub rough: u8,
    pub lit: bool,
    /// Which car it is and how it looks, for its lights: 0 and nothing when that is not known.
    pub model: u64,
    pub paint: [u32; 11],
    pub keys: Vec<[f32; 7]>,
}

impl FarCar {
    pub fn read(rest: &[&str]) -> Option<FarCar> {
        let (lit, model, words): (_, _, &[&str]) = match rest.get(4..) {
            Some([]) => (false, 0, &[]),
            Some(["lit"]) => (true, 0, &[]),
            Some(["lit", model, words @ ..]) if (3..=11).contains(&words.len()) => (true, model.parse().ok()?, words),
            _ => return None,
        };
        let mut paint = [0; 11];
        for (to, word) in paint.iter_mut().zip(words) {
            *to = word.parse().ok()?;
        }
        Some(FarCar { look: rest[0].parse().ok()?, colour: rest[1].parse().ok()?, metal: rest[2].parse().ok()?, rough: rest[3].parse().ok()?, lit, model, paint, keys: Vec::new() })
    }

    /// Its matrix at `t`: right, forward, up, place. None: it is not there then.
    fn at(&self, t: f32) -> Option<[f32; 16]> {
        let (first, last) = (self.keys.first()?, self.keys.last()?);
        if !(first[0]..=last[0]).contains(&t) {
            return None;
        }
        let next = self.keys.partition_point(|k| k[0] <= t);
        let (a, b) = (&self.keys[next - 1], &self.keys[next.min(self.keys.len() - 1)]);
        let k = if b[0] > a[0] { (t - a[0]) / (b[0] - a[0]) } else { 0.0 };
        let mix = |i: usize| a[i] + (b[i] - a[i]) * k;
        let long = |v: [f32; 3]| v.iter().map(|x| x * x).sum::<f32>().sqrt();
        let (x, y, z) = (mix(4), mix(5), mix(6));
        let (all, flat) = (long([x, y, z]), x.hypot(y));
        if flat < 1e-3 {
            return None;
        }
        let f = [x / all, y / all, z / all];
        let r = [y / flat, -x / flat, 0.0];
        let u = [r[1] * f[2], -r[0] * f[2], r[0] * f[1] - r[1] * f[0]];
        Some([r[0], r[1], r[2], 0.0, f[0], f[1], f[2], 0.0, u[0], u[1], u[2], 0.0, mix(1), mix(2), mix(3), 1.0])
    }
}

#[derive(Default)]
pub struct FarShow {
    /// Some are there, or were asked for.
    on: bool,
    /// The looks of this game, for those that have none of their own.
    looks: Vec<u64>,
    told: Option<(usize, i32)>,
}

impl FarShow {
    /// These cars as they are at `t`, and no others.
    pub fn show(&mut self, cars: &[FarCar], t: f32) {
        if cars.is_empty() && !self.on {
            return;
        }
        if self.looks.is_empty() && cars.iter().any(|c| c.look == 0) {
            let next = |&after: &u64| Some(unsafe { ltl_far_look(after) }).filter(|&l| l != 0);
            self.looks = std::iter::successors(next(&0), next).collect();
            log(&format!("bench route: far cars: this game has {} looks", self.looks.len()));
        }
        let look = |i: usize, c: &FarCar| if c.look != 0 || self.looks.is_empty() { c.look } else { self.looks[i * 37 % self.looks.len()] };
        let want: Vec<Shown> = cars.iter().enumerate().take(MOST)
            .filter_map(|(i, c)| Some(Shown { car: i as u32, colour: c.colour, look: look(i, c), matrix: c.at(t)?, metal: c.metal, rough: c.rough, lit: c.lit.into(), no: 0, paint: c.paint, model: c.model }))
            .collect();
        let there = unsafe { ltl_far_show(want.as_ptr(), want.len() as i32) };
        self.on = !cars.is_empty();
        // (said once for each kind of answer, not each time one comes or goes)
        let short = want.len() - there.max(0) as usize;
        let now = (short, there.min(0));
        if !want.is_empty() && self.told != Some(now) {
            self.told = Some(now);
            log(&match there {
                -1 => String::from("bench route: far cars: not known in this game, none are shown"),
                _ => format!("bench route: far cars: {there} of {} are there", want.len()),
            });
        }
    }

    pub fn none(&mut self) {
        self.show(&[], 0.0);
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::sync::Mutex;

    unsafe extern "C" {
        fn ltl_far_show_in(game: *const u64, want: *const Shown, n: i32) -> i32;
    }

    #[test]
    fn a_far_car_is_on_its_way_and_only_while_it_was_recorded() {
        let mut car = FarCar::read(&["900", "7", "1", "2", "lit"]).unwrap();
        assert!(car.lit && FarCar::read(&["900", "7", "1"]).is_none() && FarCar::read(&["900", "7", "1", "2", "3"]).is_none());
        let known = FarCar::read(&["900", "7", "1", "2", "lit", "77", "5", "6", "0", "0", "8"]).unwrap();
        assert_eq!((car.model, known.lit, known.model, known.paint), (0, true, 77, [5, 6, 0, 0, 8, 0, 0, 0, 0, 0, 0]));
        assert!(FarCar::read(&["900", "7", "1", "2", "lit", "77", "5"]).is_none() && FarCar::read(&["900", "7", "1", "2", "lit", "77", "5", "6", "x"]).is_none());
        car.keys = vec![[1.0, 0.0, 0.0, 5.0, 0.0, 1.0, 0.0], [3.0, 0.0, 20.0, 5.0, 0.0, 1.0, 0.0]];
        assert_eq!((car.at(0.9), car.at(3.1)), (None, None));
        // (it goes north: its right side is east)
        assert_eq!(car.at(2.0), Some([1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 10.0, 5.0, 1.0]));
        assert!(car.at(3.0).is_some());
        // (away between 3 and 5: a key without a way)
        car.keys.extend([[3.0, 0.0, 20.0, 5.0, 0.0, 0.0, 0.0], [5.0, 0.0, 20.0, 5.0, 0.0, 0.0, 0.0], [5.0, 0.0, 40.0, 5.0, 0.0, 1.0, 0.0], [6.0, 0.0, 50.0, 5.0, 0.0, 1.0, 0.0]]);
        assert_eq!([2.9, 3.1, 4.9, 5.1, 6.0].map(|t| car.at(t).is_some()), [true, false, false, true, true]);
        // (uphill to the west: the three stay square to each other, and up is up)
        car.keys = vec![[0.0, 0.0, 0.0, 0.0, -0.8, 0.0, 0.6]];
        let m = car.at(0.0).unwrap();
        let dot = |a: usize, b: usize| (0..3).map(|i| m[a + i] * m[b + i]).sum::<f32>();
        assert!([dot(0, 4), dot(0, 8), dot(4, 8), dot(8, 8) - 1.0].iter().all(|d| d.abs() < 1e-6) && m[10] > 0.7);
    }

    /// A made-up game of one batch: whose each copy is, as the game has it.
    static ASKED: Mutex<Vec<usize>> = Mutex::new(Vec::new());
    static STORE: Mutex<usize> = Mutex::new(0);
    /// How often a copy was asked for while the game gives none.
    static REFUSED: Mutex<Option<u32>> = Mutex::new(None);
    extern "win64" fn nothing(_: *mut u8) {}
    extern "win64" fn make(_: *const u8, mine: *mut i16, _: f32) -> i32 {
        if let Some(times) = REFUSED.lock().unwrap().as_mut() {
            *times += 1;
            return -1;
        }
        let mut all = ASKED.lock().unwrap();
        all.push(mine as usize);
        unsafe { ((*STORE.lock().unwrap() + 0x98) as *mut u16).write_unaligned(all.len() as u16) };
        all.len() as i32 - 1
    }
    extern "win64" fn place(thing: *const u8, slot: i32, matrix: *const f32) {
        unsafe {
            let store = *STORE.lock().unwrap();
            assert!(!thing.is_null());
            let to = ((store + 0x90) as *const *mut f32).read_unaligned().add(slot as usize * 16);
            for i in 0..3 {
                (0..3).for_each(|k| *to.add(i * 4 + k) = *matrix.add(i * 4 + k));
                *to.add(i * 4 + 3) = *matrix.add(12 + i);
            }
        }
    }
    /// Which model, preset and record the lights were asked for with.
    static LIT: Mutex<Vec<(u64, u32, Option<[u32; 20]>)>> = Mutex::new(Vec::new());
    extern "win64" fn lights(_: *mut i16, model: u64, preset: u32, paint: *const u8) -> i32 {
        LIT.lock().unwrap().push((model, preset, (!paint.is_null()).then(|| unsafe { paint.cast::<[u32; 20]>().read_unaligned() })));
        5
    }
    /// The last one takes the place of the one that goes, and is told so.
    extern "win64" fn gone(mine: *mut i16) {
        unsafe {
            let mut all = ASKED.lock().unwrap();
            let slot = *mine.add(1) as usize;
            assert_eq!(all[slot], mine as usize);
            all.swap_remove(slot);
            if let Some(&other) = all.get(slot) {
                *(other as *mut i16).add(1) = slot as i16;
            }
            ((*STORE.lock().unwrap() + 0x98) as *mut u16).write_unaligned(all.len() as u16);
        }
    }

    #[test]
    fn copies_are_made_moved_and_taken_away() {
        fn put<T: Copy>(to: &mut [u8], at: usize, v: T) {
            assert!(at + size_of::<T>() <= to.len());
            unsafe { to.as_mut_ptr().add(at).cast::<T>().write_unaligned(v) };
        }
        let mut matrices = vec![0f32; 8 * 16];
        let lamps = [-1i16; 8];
        let (mut store, mut data, mut thing, mut batch) = (vec![0u8; 0xA0], vec![0u8; 0x118], vec![0u8; 0x40], vec![0u8; 0x40]);
        put(&mut store, 0x90, matrices.as_mut_ptr());
        put(&mut data, 0x110, store.as_ptr());
        put(&mut thing, 0x38, data.as_ptr());
        put(&mut batch, 0, thing.as_ptr());
        put(&mut batch, 0x20, lamps.as_ptr());
        let mut looks = vec![0x80u8; 0x110];
        looks[3] = 1;
        put(&mut looks, 16 + 3 * 16, 900u64);
        put(&mut looks, 24 + 3 * 16, 0i16);
        *STORE.lock().unwrap() = store.as_ptr() as usize;
        let (batches, one, list) = (batch.as_ptr() as u64, 1u32, looks.as_ptr() as u64);
        let game = [&raw const batches as u64, &raw const one as u64, &raw const list as u64, &raw const one as u64, nothing as *const () as u64, nothing as *const () as u64, 0,
            make as *const () as u64, place as *const () as u64, lights as *const () as u64, gone as *const () as u64];
        let car = |n: u32, x: f32| Shown { car: n, colour: 70 + n, look: 900, matrix: [1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, x, 2.0, 3.0, 1.0], metal: 4, rough: 5, lit: (n == 1).into(), no: 0, paint: [0; 11], model: 0 };
        let show = |want: &[Shown]| unsafe { ltl_far_show_in(game.as_ptr(), want.as_ptr(), want.len() as i32) };
        let at = |slot: usize| unsafe { let m = matrices.as_ptr().add(slot * 16); (m.add(3).read_volatile(), m.add(13).read_volatile().to_bits()) };

        // (one has a look this game does not know)
        assert_eq!(show(&[car(0, 10.0), car(1, 20.0), car(2, 30.0), Shown { look: 1, ..car(3, 0.0) }]), 3);
        assert_eq!([at(0), at(1), at(2)], [(10.0, 70), (20.0, 71), (30.0, 72)]);
        assert_eq!(unsafe { [0, 1, 2].map(|i| lamps.as_ptr().add(i).read_volatile()) }, [-1, 5, -1]);
        // The first goes: the last has its place now, and moves there. (The made-up game leaves the colours where they were.)
        assert_eq!(show(&[car(1, 21.0), car(2, 31.0)]), 2);
        assert_eq!((at(0).0, at(1).0, ASKED.lock().unwrap().len()), (31.0, 21.0, 2));
        assert_eq!(show(&[]), 0);
        assert!(ASKED.lock().unwrap().is_empty());

        // The lights are the model's: the look and each part with the car's number; a preset has a place of its own; -1 is never passed on.
        let paint = |hash, number, preset| Shown { model: 77, paint: [hash, number, preset, 0, 8, 0, 0, 0, 0, 0, 0], ..car(1, 1.0) };
        for (n, one) in [paint(5, 6, 0), paint(5, u32::MAX, 1)].into_iter().enumerate() {
            show(&[one]);
            show(&[]);
            let mut record = [0, u32::MAX].repeat(9);
            record.extend([0, 0]);
            if n == 0 { record[..2].copy_from_slice(&[5, 6]) } else { (record[1], record[18]) = (0, 5) }
            record[4..6].copy_from_slice(&[8, if n == 0 { 6 } else { 0 }]);
            assert_eq!(LIT.lock().unwrap().last(), Some(&(77, if n == 0 { 0 } else { 5 }, Some(record.try_into().unwrap()))));
        }
        assert_eq!(LIT.lock().unwrap()[0], (0, 0, None));

        // What is refused is asked for once a second, not in each frame; who comes anew is asked for at once.
        *REFUSED.lock().unwrap() = Some(0);
        (0..61).for_each(|_| assert_eq!(show(&[car(5, 1.0)]), 0));
        assert_eq!(*REFUSED.lock().unwrap(), Some(1));
        show(&[car(5, 1.0)]);
        assert_eq!(*REFUSED.lock().unwrap(), Some(2));
        *REFUSED.lock().unwrap() = None;
        show(&[]);
        assert_eq!(show(&[car(5, 1.0)]), 1);
        show(&[]);
    }
}
