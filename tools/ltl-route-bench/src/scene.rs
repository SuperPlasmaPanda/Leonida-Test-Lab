//! What makes a route the same every run: cars of our own on written paths, the game's own traffic and people off, the
//! clock and the weather held still. A route file asks for it (bench.rs, `traffic` and `still`); without them nothing here runs.
//!
//! The paths come from the game's own traffic: a route with `traffic record` flies with it and writes down where each car
//! near the flight was (`Tape`), and those lines go into the route file that has `traffic fixed`.

use super::bench::{SHOWN, f, v3};
use super::{call, log};
use std::sync::Mutex;
use std::sync::atomic::{AtomicU32, Ordering::Relaxed};
use std::time::{Duration, Instant};

/// Only for our own tests: the Lab others get is built without it, and `watch` in a route is an error there.
#[cfg(feature = "watch")]
mod far;
#[path = "scene/far_show.rs"]   // (tests/flight/twin.rs takes this file by its path too)
pub(super) mod far_show;
mod wheels;
#[cfg(feature = "watch")]
pub(super) mod watch;
#[cfg(not(feature = "watch"))]
pub(super) mod watch {
    #[derive(Default)]
    pub struct Watch;
    impl Watch {
        pub fn look(&mut self, _: f32, _: Option<&super::Fleet>) {}
        pub fn full(&mut self, _: f32) {}
        pub fn finish(&mut self, _: &str, _: &str) {}
    }
}

/// (multiplier f32), each for this frame alone: moving, random and parked cars, cars on roads, people, people in scenarios, walkers.
const DENSITIES: [u64; 7] = [
    0x03D8_4ECC_9F9C_8B14,
    0x6F1E_15F3_E06E_2BBB,
    0xC729_E2B5_0120_5689,
    0x48E2_4B32_73B0_167D,
    0x20E1_0293_D13A_DD21,
    0x5E3F_C767_85AA_9EBC,
    0x1DF5_91DA_54F2_AAC0,
];
/// (on): boats, trains, police.
const RANDOM_OTHERS: [u64; 3] = [0xB1C9_2478_0BB2_BB92, 0x817D_5675_EEA9_3911, 0xFDB2_AC92_EFD1_974D];
/// ().
const CLEAR_AMBIENT_VEHICLE_POPULATION: u64 = 0xDDC1_7215_3612_9101;
/// (fixed spots, traffic starters): none are made for as long as this script does not enable them again; ().
const DISABLE_AMBIENT_ROAD_POPULATION: u64 = 0x577D_A37A_3923_3D5C;
const ENABLE_AMBIENT_ROAD_POPULATION: u64 = 0x1ADD_715E_436F_420B;
/// (multiplier f32): the most there may be of moving and of parked cars. The game sets the densities back each frame, not these.
const DENSITY_CAPS: [u64; 2] = [0x5500_241F_DEFF_E663, 0xE065_0B81_A99A_C517];
/// (on, kind 0..3): stays until it is set again. The game's own maker of single cars works only while kind 3 is on.
const ENABLE_AMBIENT_POPULATION_TYPE: u64 = 0xBEF1_70AE_2373_F20A;
/// What kinds 0 to 2 make is not known: other ambient cars and people. They are off with kind 3.
const AMBIENT_KINDS: u64 = 4;
/// (f32, 0 to 1): below 1 it is the density of the people itself, until it is set again. (VISE's list has it as a modifier for
/// weapon damage; the game's code works out the number of people with it. It puts the DENSITIES back to 1 itself, not this.)
const PEOPLE_DENSITY: u64 = 0x78ED_A361_3BAC_C1C1;
/// (): the game deletes those that are on the road, some ticks later.
const CLEAR_AMBIENT_ROAD_POPULATION: u64 = 0xAA02_2C2D_AAC9_1D0E;
/// (flag, flag, flag).
const CLEAR_ALL_PED_POPULATION: u64 = 0x6191_1F28_A157_AEF7;
/// (hour, minute, second, flag).
const SET_CLOCK_TIME: u64 = 0x04D2_1127_C5AD_3A60;
/// (on, flag).
const PAUSE_CLOCK: u64 = 0x6D40_C881_B2E5_A6F3;
/// (weather hash, at once, keep it, blend, f32 seconds, flag, dry the ground). At once and kept: both flags on. With the first
/// alone only the game's schedule moves, and a freeze right after it stops that from ever being seen.
const SET_WEATHER_TYPE: u64 = 0x01F6_A4A5_A6E8_B0E5;
/// (on). Every way of setting the weather can switch it off: it comes last.
const SET_WEATHER_TYPE_FROZEN: u64 = 0x247E_EB50_28B5_3208;
/// (): ends "keep it", and the freeze.
const CLEAR_WEATHER_TYPE_PERSIST: u64 = 0xECE1_B516_27A2_01A3;
/// (f32) holds it there, () lets go: the ground's wetness, the puddles. Left alone they dry by the frame, clock paused or not.
/// (VISE's list calls the first pair the wind's direction; the game's code says wetness.)
const HOLD_WET: [u64; 2] = [0xA0A8_2DD5_D52B_BF6E, 0x6A9F_030D_8D98_4D25];
const FREE_WET: [u64; 2] = [0xA117_AF47_CF2C_2E11, 0x3A56_D3FE_817F_F82F];
/// () -> what the game has now. The two weathers are the one it comes from and the one it goes to.
const GET_CLOCK_HOURS: u64 = 0x3D4E_6E66_37D3_0DF7;
const GET_CLOCK_MINUTES: u64 = 0x47DC_2440_B1E9_DDCE;
const GET_PREV_WEATHER: u64 = 0x4358_CD16_B414_BD51;
const GET_NEXT_WEATHER: u64 = 0x09D5_557C_AEFD_E2C9;
const GET_RAIN: u64 = 0x3ECF_DDB4_6CE4_A0B3;
const GET_PUDDLES: u64 = 0xDBF7_81FA_DEF1_8E60;
const GET_WIND_SPEED: u64 = 0xFBEE_AF5B_0048_18B1;
/// (model, flag), (model) -> bool.
const REQUEST_MODEL: u64 = 0x9DB9_03CF_05D7_01C5;
const HAS_MODEL_LOADED: u64 = 0x622A_2E49_ED7C_4747;
/// VISE's: (model, position 2 slots, heading, look) -> 1 taken, 0 busy, -1 refused; and the game's own word on it: 2 the place,
/// the look or too many, 3 the model, 4 no room, 5 taken. The car is there some ticks later. The look is the number of one of the
/// model's; without it the game takes the next one each time, so it hangs on every car made before.
const CREATE_VEHICLE: u64 = 0x5649_5345_4352_5631;
/// () -> how many people the game can still have.
const GET_NUM_FREE_SLOTS_IN_PED_POOL: u64 = 0x356E_A71D_CEC8_8712;
/// (entity 2 slots, ...).
const DOES_ENTITY_EXIST: u64 = 0xD1F0_E988_2BD4_2914;
const GET_ENTITY_COORDS: u64 = 0x6C66_0BB2_5792_A0F9;
const GET_ENTITY_ROTATION: u64 = 0x3CD3_4B70_1F63_5079;
const GET_ENTITY_MODEL: u64 = 0x6DEF_2C9A_2589_560C;
const SET_ENTITY_COORDS_AND_HEADING_NO_OFFSET: u64 = 0xA3DF_0FC3_F6E7_1CA9;
const SET_ENTITY_ROTATION: u64 = 0x0121_BBE1_6337_CEB2;
const SET_ENTITY_COLLISION: u64 = 0xF6BA_C473_0990_7DF6;
/// (model, pointer to its least x y z, pointer to its most), seen from where the game has the thing itself.
const GET_MODEL_DIMENSIONS: u64 = 0x2FAB_5818_2347_222A;
const SET_ENTITY_VELOCITY: u64 = 0x9169_2E90_E366_4484;
const FREEZE_ENTITY_POSITION: u64 = 0x294E_68AB_8261_0485;
/// (entity 2 slots, on).
const SET_ENTITY_DYNAMIC: u64 = 0x0993_1CBB_0403_BB8C;
/// (entity 2 slots).
const ACTIVATE_PHYSICS: u64 = 0x0F1D_F8CF_8EFC_EE52;
/// (car 2 slots, on, at once, used only for off).
const SET_VEHICLE_ENGINE_ON: u64 = 0x3465_D187_49B3_05EB;
/// (car 2 slots) -> bool.
const GET_IS_VEHICLE_ENGINE_RUNNING: u64 = 0xD336_13CF_E552_CF8A;
const SET_ENTITY_AS_MISSION_ENTITY: u64 = 0xF7D1_A791_23E6_3D77;
/// (entity 2 slots) -> what made it (0 to 9).
const GET_ENTITY_POPULATION_TYPE: u64 = 0x4928_47A4_521D_779D;
/// (pointer to the entity's 2 slots): a script's own only, so it is made ours first. The game only puts a car on a list of those to go,
/// and as far as was seen it stays there; a person is gone at once.
const DELETE_VEHICLE: u64 = 0x73B5_8F07_1DF5_6F62;

/// VISE's: (model, position 2 slots, heading, outfit or 0) -> 1 taken, 0 not now; and 1 when the model has that outfit. The
/// person is there some ticks later.
const CREATE_PED: u64 = 0x5649_5345_5045_4431;
const DELETE_PED: u64 = 0x066C_9A3A_33F1_0EBF;
/// (person 2 slots) -> bool.
const IS_PED_A_PLAYER: u64 = 0x7393_4974_EDAC_B3CB;
/// (person 2 slots, flag) -> bool.
const IS_PED_IN_ANY_VEHICLE: u64 = 0xE2DA_35F4_6685_4298;
/// (person 2 slots) -> bool. A bird on a roof is a person to the game's list too.
const IS_PED_HUMAN: u64 = 0x566D_8862_467F_F9E2;
const IS_PED_READY_TO_RENDER: u64 = 0x2730_14C3_5F43_7051;
const IS_ENTITY_ON_SCREEN: u64 = 0x2724_87E0_9EC3_EA2A;
const GET_FINAL_RENDERED_CAM_FAR_CLIP: u64 = 0x8F2A_F590_9D14_2522;
const IS_ENTITY_VISIBLE: u64 = 0x805B_FB35_0036_9134;
/// (person 2 slots) -> the outfit's 32-bit hash, 0 for none.
const GET_EQUIPPED_OUTFIT_FOR_PED: u64 = 0xC876_0534_6745_7493;
/// (person 2 slots, on): goes on with what it does, whatever happens around it.
const SET_BLOCKING_OF_NON_TEMPORARY_EVENTS: u64 = 0x9268_240B_6075_56B2;

/// How far from the flight a car or a person is still written down. (A route gets the nearest 160 cars: of 200 ordered at once the game
/// made the first 172, both times, and never the rest.)
const NEAR: f32 = 140.0;
/// A recording has them all: how many there are in normal play is what ours are measured by.
/// (car 2 slots, seat: -1 the driver's) -> person 2 slots
const GET_PED_IN_VEHICLE_SEAT: u64 = 0x8F49_AC99_44BF_22DD;
/// (place 2 slots, where to write an f32) -> whether there is water.
const GET_WATER_HEIGHT: u64 = 0xD77E_C096_0357_4DC0;
/// How many seats are looked at.
const SEATS: i32 = 7;
/// What a thing is about beside its way, written down as the game says it, to be replayed: of a car, a person.
/// (Not how it steers: the game stops when it is asked that about a car without the record for it.)
const CAR_STATES: [(&str, u64); 3] = [("engine", GET_IS_VEHICLE_ENGINE_RUNNING), ("headlights", 0x869C_1F48_18C6_90F1), ("at-the-lights", 0xA6F8_F9EA_DD35_F464)];
/// (car 2 slots, the light's name) -> what is set of that light: its flag, its state.
const LIGHT: [u64; 2] = [0x4D64_9D5A_69C1_BD17, 0x67AB_7A08_3869_3A63];
/// (Which side each of the two is on is not known.)
const LIGHTS: [(&str, u64); 3] = [("brakes", 0x6D5B_C0DC), ("signals-1", 0xE91D_4563), ("signals-0", 0xF9C8_D7FC)];
const PERSON_STATES: [(&str, u64); 7] = [("still", 0x1070_FE7F_53D6_DAC1), ("walks", IS_PED_WALKING), ("runs", 0xE890_D75D_3AD7_9003), ("sprints", 0xD3F0_3E97_A81B_A832), ("swims", 0xED6A_4B3D_621C_D89C), ("in-air", 0xB68D_FF49_7791_C813), ("bird", 0x9ED3_B656_3CB9_5AB9)];
/// (On a road the cars that go the camera's way are far ahead of it: with 140 m for cars none was in the recording, and in ours none went that way.)
const RECORDED: [(f32, usize); 2] = [(600.0, 4000), (200.0, 4000)];
/// So many seconds before a place is timed the recorder already writes down who is about; ours do that then ([`Fleet::lead`]).
pub(super) const LEAD_IN: f32 = 7.0;
/// Boats and aircraft are seen from this far.
const FAR: f32 = 1500.0;
/// Birds, dogs and the like: the game has them among its people.
const ANIMAL: &str = "animal";
const IS_THIS_MODEL_A_HELI: u64 = 0x6241_EB3F_464A_92E9;
/// (model) -> yes/no
const SORTS: [(&str, u64); 4] = [("boat", 0xA48B_C4EA_8663_0383), ("jet ski", 0xB987_4E62_FB53_9C94), ("helicopter", IS_THIS_MODEL_A_HELI), ("plane", 0x5350_7852_9427_C5E3)];
/// The places in the sky for a route's own cars and people.
const OWN: usize = 1200;
/// Metres: every vehicle there is.
const EVERYWHERE: f32 = 100_000.0;

type Entity = [u64; 2];

fn yes(hash: u64, args: &[u64]) -> bool {
    call(hash, args).is_some_and(|r| r[0] & 0xFF != 0)
}

fn vec(r: [u64; 4]) -> [f32; 3] {
    [f32::from_bits(r[0] as u32), f32::from_bits((r[0] >> 32) as u32), f32::from_bits(r[1] as u32)]
}

fn apart(a: [f32; 3], b: [f32; 3]) -> f32 {
    ((a[0] - b[0]).powi(2) + (a[1] - b[1]).powi(2) + (a[2] - b[2]).powi(2)).sqrt()
}

fn there(id: Entity) -> bool {
    id != [0, 0] && yes(DOES_ENTITY_EXIST, &id)
}

unsafe extern "C" {
    fn ltl_things_near(people: i32, near_to: *const f32, radius: f32, out: *mut Entity, most: i32) -> i32;
    fn ltl_lights(seconds: f32, known: *const [u32; 2], n: i32) -> i32;
    fn ltl_junctions(seconds: f32, out: *mut [u32; 3], most: i32) -> i32;
    fn ltl_same(on: i32, seed: u32) -> i32;
    fn ltl_same_tick(waiting: i32, making: i32);
    fn ltl_same_leaves(what: i32);
    fn ltl_waves(out: *mut f32) -> i32;
    fn ltl_noise(on: i32) -> i32;
    fn ltl_poses(on: i32) -> i32;
    fn ltl_places_guarded(on: i32) -> i32;
    fn ltl_poses_told(out: *mut i32) -> i32;
    fn ltl_person_pose(id: *const Entity, name: *mut u32) -> i32;
    fn ltl_frame(seconds: f32) -> i32;
    fn ltl_frame_number() -> i64;
    fn ltl_display(on: i32) -> i32;
    fn ltl_message_sounds(on: i32) -> i32;
    fn ltl_message_sounds_kept(out: *mut [u32; 4]);
    fn ltl_time_of_day() -> i32;
    fn ltl_clocks_together(apart: u32) -> i32;
    fn ltl_clocks_on(to: u32) -> i32;
    fn ltl_keep_picture() -> i32;
    fn ltl_dark(how: f32) -> i32;
    fn ltl_sound(on: i32) -> i32;
    fn ltl_room(kind: i32) -> i32;
    fn ltl_simple(on: i32) -> i32;
    fn ltl_parts(out: *mut i32) -> i32;
    fn ltl_draws(out: *mut f32);
    fn ltl_thing_place(person: i32, id: *const Entity, pose: *const f32, kept: *mut usize, check: i32) -> i32;
    fn ltl_vehicles_kind(ids: *const Entity, n: i32, kind: i32) -> i32;
    fn ltl_person_at(what: u32, random: u32, point: *const Entity) -> i32;
    fn ltl_person_at_done() -> i32;
    fn ltl_person_in(vehicle: *const Entity, seat: i32) -> i32;
    fn ltl_vehicle_look(id: *const Entity, out: *mut u32) -> i32;
    fn ltl_part_six() -> i32;
    fn ltl_part_six_missed(gap: i32) -> i32;
    fn ltl_vehicle_made(id: *const Entity, out: *mut i32) -> i32;
    fn ltl_vehicle_dirt(id: *const Entity) -> f32;
    fn ltl_vehicle_has_roof(id: *const Entity) -> i32;
    fn ltl_person_has_height(id: *const Entity) -> i32;
    fn ltl_vehicles_move(ids: *const Entity, n: i32, marked: *mut i32) -> i32;
    fn ltl_things(near: *const f32, radius: f32, out: *mut Thing, most: i32) -> i32;
    fn ltl_own_numbers(people: i32, ids: *const Entity, numbers: *const u16, n: i32) -> i32;
}

/// (): the characters the game puts at places of their own are not made any more, or are again.
const PAUSE_ALL_PERSCHAR_SPAWNING: u64 = 0xF1F4_6645_103A_3998;
const ALLOW_PERSCHAR_GLOBAL_SPAWNING: u64 = 0xE0D3_9E36_D16A_8557;
/// (strength 0 to 12 or -1 for the game's own, at once).
const OVERRIDE_OCEAN_BEAUFORT_SCALE: u64 = 0x077E_C096_03F2_1411;
const SEA: i32 = 3;
/// () -> ms.
pub(super) const GET_GAME_TIMER: u64 = 0x582C_0998_B098_1713;
/// (person 2 slots, preset 0 to 299) -> 1 when they have that size now. (The SDK's names for it speak of dirt.)
const SET_PED_SIZE: u64 = 0x895D_CFB4_6986_74C9;
const SIZES: usize = 300;
/// What is set of a car or a person once, when they have come.
#[derive(Debug, Clone, Default, PartialEq)]
pub(super) struct Fine {
    /// The doors of a car that stand open, and [`ROOF`] for its roof.
    pub open: Vec<u8>,
    /// How dirty a car is, 0 to 1; none: as the game made it.
    pub dirt: Option<f32>,
    /// How wet a person is; none: as the game made them.
    pub wet: Option<f32>,
    /// A car whose siren lights are on.
    pub siren: bool,
}
/// (car 2 slots, f32)
const SET_VEHICLE_DIRT_LEVEL: u64 = 0x116E_A2F5_8A73_CB9F;
/// (car 2 slots) -> yes/no; the other: (car 2 slots, on)
const IS_VEHICLE_SIREN_ON: u64 = 0x2BD8_340A_7E06_12F6;
const SET_VEHICLE_SIREN: u64 = 0xBF8D_B170_0AE9_3DC1;
/// (person 2 slots) -> f32; the other: (person 2 slots, f32). Only of those who are wholly there.
const GET_PED_WETNESS: u64 = 0x4C68_AA23_7855_126A;
const SET_PED_WETNESS: u64 = 0x8F17_5D34_0630_0A44;
/// (person 2 slots) -> the thing in their hand, 2 slots.
const GET_HELD: u64 = 0x4B9A_8E71_9260_63E3;
/// How many doors are looked at, the bonnet and the boot too, and the number the roof has among them.
const DOORS: u64 = 6;
const ROOF: u8 = 9;
/// (car 2 slots, door) -> f32, 0: shut, 1: wide open.
const GET_VEHICLE_DOOR_ANGLE_RATIO: u64 = 0x098A_5D55_219F_EBD4;
/// (car 2 slots, door, loose, at once)
const SET_VEHICLE_DOOR_OPEN: u64 = 0x5B98_DBED_AAF3_1C6D;
/// (car 2 slots, at once) It uses a part of the car without looking whether that is there: never for a car of the simple kind.
const LOWER_CONVERTIBLE_ROOF: u64 = 0x2B04_D92D_74EB_602D;
/// (car 2 slots, 0) -> yes/no; the other: (car 2 slots) -> 0: up.
const IS_VEHICLE_A_CONVERTIBLE: u64 = 0x4393_C2F1_8484_220C;
const GET_CONVERTIBLE_ROOF_STATE: u64 = 0xB0FD_0B99_6326_BA85;
/// (person 2 slots) -> f32.
const GET_PED_HEIGHT: u64 = 0x8DEE_048B_E2B6_E330;

/// The words for the parts of [`ltl_same`] this game's code has not got.
fn unknown(known: i32) -> Vec<&'static str> {
    let parts = ["the first maker of people", "the second maker of people", "the gusts", "the main generator of chance", "the wind's generator", "the clouds", "the finer clouds", "the sea", "the third maker of people", "the number of gusts", "the wind's unrest", "the wind's finer unrest", "the wind's strength", "the groups of people", "the other generators of chance", "the generator of the other kind", "the clouds' other layers", "the sea's second drift", "the length of a frame", "the other clocks", "the game's ready-made scenes", "the shore waves"];
    parts.into_iter().enumerate().filter(|(i, _)| known & (1 << i) == 0).map(|(_, p)| p).collect()
}

/// What can be left as it was before we held it, a bit each: the game's ready-made scenes, the shore waves, how walkers are held to
/// their way, that the birds begin together, the noise of the last picture step, which poses people take at their activities, and
/// that those who walk close to each other don't bump.
const LEAVES: [&str; 7] = ["scenes", "waves", "walkers", "birds", "noise", "poses", "bumps"];
const WALKERS: u32 = 4;
const TOGETHER: u32 = 8;
const APART: u32 = 64;
static LEFT: AtomicU32 = AtomicU32::new(0);

/// Those of [`LEAVES`] that `what` names: for our own tests (LARP_BENCH_LEAVE=scenes,waves), to compare.
fn leave(what: &str) -> Vec<&'static str> {
    let named = |part: &str| what.split(',').any(|w| w.trim() == part);
    let bits = LEAVES.iter().enumerate().filter(|(_, part)| named(part)).map(|(i, _)| 1 << i).sum();
    LEFT.store(bits, Relaxed);
    unsafe { ltl_same_leaves(bits as i32) };
    LEAVES.into_iter().filter(|part| named(part)).collect()
}

/// Is this one of [`LEAVES`] held by us?
fn holds(part: u32) -> bool {
    LEFT.load(Relaxed) & part == 0
}

/// (): every effect made of particles ends; what the map and the things in it make begins anew by itself (read in the code, not seen).
const REMOVE_PARTICLE_FX_GLOBALLY: u64 = 0x4660_FB5C_5161_0A71;
/// Our own try (LARP_BENCH_TRY=steam): the steam and spray of a place begin together too.
fn steam() -> bool {
    static ON: std::sync::OnceLock<bool> = std::sync::OnceLock::new();
    *ON.get_or_init(|| std::env::var("LARP_BENCH_TRY").is_ok_and(|v| v.split(',').any(|w| w.trim() == "steam")))
}

/// For the log: how far the waves at the shore are, `t` seconds after the timing began.
fn waves(t: f32) -> Option<String> {
    let mut far = [0.0; 4];
    (unsafe { ltl_waves(far.as_mut_ptr()) } == 1).then(|| format!("bench route: the shore waves at {t:.3} s: {:.4} {:.4} {:.4} {:.4}", far[0], far[1], far[2], far[3]))
}

/// Once, before the game's own are cleared away: what it does by chance stopped or begun from `seed`.
pub(super) fn same(seed: u32) {
    let left = leave(&std::env::var("LARP_BENCH_LEAVE").unwrap_or_default());
    if !left.is_empty() {
        log(&format!("bench route: left as the game has them: {}", left.join(", ")));
    }
    let _ = call(PAUSE_ALL_PERSCHAR_SPAWNING, &[]);
    let _ = call(OVERRIDE_OCEAN_BEAUFORT_SCALE, &[SEA as u64, 1]);
    let not = unknown(chance(seed));
    log(&if not.is_empty() { String::from("bench route: what the game does by chance is held") } else { format!("bench route: what the game does by chance is held, but not: {}", not.join(", ")) });
    // (said on its own: a run counts without it, for it is a grain of the picture that costs no time)
    if unsafe { ltl_noise(1) } == 0 && !left.contains(&"noise") {
        log("bench route: the noise of the last picture step is the game's own");
    }
    if unsafe { ltl_poses(1) } == 0 && !left.contains(&"poses") {
        log("bench route: the poses at activities are the game's own");
    }
    // (no chance, but a crash now and then as the first people are made: see there)
    if unsafe { ltl_places_guarded(1) } == 0 {
        log("bench route: places for activities are made without the game's lock");
    }
}

/// As the first place begins to load behind the loading screen: none of the game's own from here on. What came to that place before [`same`]
/// and [`clear`] was taken away again, but not the things it had with it: a shopping cart stood downtown in 4 films of 11.
/// Only for our own tests (LARP_BENCH_TRY=early): CNF stayed behind its loading screen for good with it, and flew without (1 Jan 2027). Which
/// of the three steps below the game waits for is not known.
pub(super) fn hold_back(seed: u32) {
    if !std::env::var("LARP_BENCH_TRY").is_ok_and(|v| v.split(',').any(|w| w.trim() == "early")) {
        return;
    }
    leave(&std::env::var("LARP_BENCH_LEAVE").unwrap_or_default());
    let _ = call(PAUSE_ALL_PERSCHAR_SPAWNING, &[]);
    chance(seed);
    clear();
    log("bench route: none of the game's own cars and people come while the first place loads");
}

/// A loose thing of the game's (game_cars.cpp): a cart, a bin, a box. Where it comes from is a number of the game's, its meaning not known.
#[repr(C)]
#[derive(Debug, Clone, Copy, Default, PartialEq)]
struct Thing {
    id: Entity,
    origin: u32,
    at: [f32; 3],
}

/// For our own tests (LARP_BENCH_TRY=things): all loose things within 120 m, for places/things.py.
pub(super) fn things(when: &str, near: [f32; 3]) {
    static ON: std::sync::OnceLock<bool> = std::sync::OnceLock::new();
    if !*ON.get_or_init(|| std::env::var("LARP_BENCH_TRY").is_ok_and(|v| v.split(',').any(|w| w.trim() == "things"))) {
        return;
    }
    let mut all = vec![Thing::default(); 6000];
    let n = unsafe { ltl_things(near.as_ptr(), 120.0, all.as_mut_ptr(), all.len() as i32) };
    log(&format!("bench route: things {when}: {n} within 120 m"));
    all.truncate(n.max(0) as usize);
    let model = |id: Entity| if id == [0, 0] { 0 } else { call(GET_ENTITY_MODEL, &id).map_or(0, |r| r[0]) };
    let said: Vec<String> = all.iter().map(|x| format!(" {:x}/{}/{:.2},{:.2},{:.2}", model(x.id), x.origin, x.at[0], x.at[1], x.at[2])).collect();
    said.chunks(40).for_each(|some| log(&format!("bench route: things {when}:{}", some.concat())));
}

/// The same numbers of chance from here on. Other threads of the game may draw at this moment, so it is done some ticks in a row.
pub(super) fn chance(seed: u32) -> i32 {
    unsafe { ltl_same(1, seed) }
}

/// Each tick from then on: the makers of people stay stopped, and until a zone is timed (`waiting`) the clouds and the sea stay
/// where they begin, so that they do not jump as the timing starts. But for one maker while our own cars are made (`making`).
pub(super) fn same_tick(waiting: bool, making: bool) {
    unsafe { ltl_same_tick(waiting.into(), making.into()) };
}

/// Before a zone is timed the game is given frames of one length for its last seconds, by its clock. First as many as it takes for the
/// number of frames to be a multiple of [`NOISE`] at the end, for the shaders' noise goes by that number.
const LEAD: f32 = 3.0;
const NOISE: i64 = 64;
/// Then everybody begins anew, and every run comes to the timing after the same number of frames from there.
const APPROACH: f32 = 2.0;
const APPROACH_FRAMES: i64 = 60;
/// So many of these frames make a second of the game's clock: about as many as a full street lets a PC draw, so it takes about as long.
pub(super) const RATE: f32 = 30.0;
/// The least time that both need: with less for the first, [`NOISE`] could leave it so few frames that they are far too long.
pub(super) const STEPS: f32 = APPROACH + 2.2;
/// The game's other clocks run while it loads too. They are set forward to so many ms, or twice as many, from the scripts' clock.
const CLOCKS_APART: u32 = 120_000;

/// How long each frame is so that `n` of them end in `rest` seconds (and a hair past it: the clock is told in whole ms).
fn paced(rest: f32, n: i64) -> f32 {
    (rest + 0.001) / n as f32
}

/// How many frames of about a 30th to give the game in `rest` seconds, when it is at frame `number`.
fn lead_frames(rest: f32, number: i64) -> i64 {
    let about = (rest * RATE).round() as i64 - NOISE / 2;
    about + (-(number + about + APPROACH_FRAMES)).rem_euclid(NOISE)
}

/// The cars' own time, and how long they still wait for the timing, `rest` seconds before it: with a `lead` they are about already.
fn before(lead: f32, t: f32, rest: f32) -> (f32, f32) {
    if lead > 0.0 { (t - rest.min(lead), 0.0) } else { (t, rest.min(SHOWN)) }
}

/// How far a zone's wait has come.
#[derive(Debug, Clone, Copy, PartialEq)]
pub(super) enum Way {
    Far,
    Lead,
    Near,
}

/// Each tick of a zone's wait, `rest` seconds of the game's clock before it is timed: a step on the way, when it is time for one.
pub(super) fn approach(way: Way, seed: u32, rest: f32, player: Entity, fleet: Option<&mut Fleet>) -> Way {
    if way == Way::Far && rest > APPROACH + 1.0 && rest <= APPROACH + LEAD {
        if let Some(fleet) = fleet.filter(|_| holds(TOGETHER)) {
            chance(seed);
            let n = fleet.wings_anew();
            if n > 0 {
                log(&format!("bench route: {n} birds on the wing begin to fly anew {rest:.3} s before the timing"));
            }
        }
        if steam() {
            let done = call(REMOVE_PARTICLE_FX_GLOBALLY, &[]).is_some();
            log(&format!("bench route: the effects begin anew {rest:.3} s before the timing: {}", if done { "told" } else { "this game can't" }));
        }
        let number = unsafe { ltl_frame_number() };
        let left = rest - APPROACH;
        let n = lead_frames(left, number.max(0));
        if frame_length(Some(paced(left, n))) {
            log(&format!("bench route: every frame is of one length until the timing: first {n}, from the game's {number}th"));
        }
        return Way::Lead;
    }
    if way == Way::Near || rest <= 0.0 || rest > APPROACH + 0.0004 {
        return way;
    }
    chance(seed);
    let ahead = unsafe { ltl_clocks_together(CLOCKS_APART) };
    stand(player, true);
    if let Some(fleet) = fleet {
        fleet.begin_anew();
    }
    let step = paced(rest, APPROACH_FRAMES);
    let how = if frame_length(Some(step)) { format!("{APPROACH_FRAMES} frames of {:.3} ms", step * 1000.0) } else { String::from("frames as long as they take: this game's way of measuring them is not known") };
    log(&format!("bench route: {rest:.3} s before the timing everybody begins anew: {how}, the clocks set forward by {ahead} ms at most"));
    Way::Near
}

/// The number of the frame the game is at; none: not known in this game.
pub(super) fn frame_number() -> Option<i64> {
    Some(unsafe { ltl_frame_number() }).filter(|&n| n > 0)
}

/// Every frame of the game as long as this; none: as long as it takes. Only while nothing is timed. False: this game's way of
/// measuring a frame is not known, or could not be put back.
pub(super) fn frame_length(seconds: Option<f32>) -> bool {
    unsafe { ltl_frame(seconds.unwrap_or(0.0)) != 0 }
}

/// A number of chance for the car or person at `i` of the route, 0 to 7FFF as the game has them.
fn own_number(i: usize) -> u16 {
    ((i * 7919 + 1234) & 0x7FFF) as u16
}

/// Each tick of a locked test: the money, the mini map, text messages and all else the game draws over the picture stay hidden.
/// They come at another moment in each run. None: the game has not loaded them yet; false: this game's code is not known.
pub(super) fn hide_display() -> Option<bool> {
    match unsafe { ltl_display(0) } {
        0 => None,
        n => Some(n > 0),
    }
}

/// The sounds of messages are not played either, those a script asks for and those the game adds: hidden ones were still heard.
/// All others stay.
/// false: this game's code is not known.
pub(super) fn silence_messages() -> bool {
    unsafe { ltl_message_sounds(0) > 0 }
}

/// How many were not played so far: those of scripts, those of messages, and which the last of these was.
pub(super) fn kept_silent() -> [u32; 4] {
    let mut kept = [0; 4];
    unsafe { ltl_message_sounds_kept(&mut kept) };
    kept
}

/// What was not played since `was`, with the PC's own time, for the log: that it works is seen without anybody listening.
pub(super) fn newly_silent(was: [u32; 4], now: [u32; 4]) -> Option<String> {
    let t = unsafe { ltl_time_of_day() };
    let (script, own) = (now[0].wrapping_sub(was[0]), now[1].wrapping_sub(was[1]));
    (script + own > 0).then(|| format!("bench route: not played at {:02}:{:02}:{:02}: {script} of a script's message sounds, {own} of the messages' own (last {:08x} {:08x})", t / 3600, t / 60 % 60, t % 60, now[2], now[3]))
}

/// What a person says of their own accord, what a script has them say, their cries: (person 2 slots, off), and (person 2 slots) ->
/// whether it is off. The game holds these for each person by themselves, and a line being said ends too.
const SPEECH: [(u64, u64); 3] = [
    (0xAADF_1C2C_629B_28BF, 0x95D3_C000_6CD3_D2F6), // STOP_PED_SPEAKING, IS_AMBIENT_SPEECH_DISABLED
    (0x1CEE_AF1D_4D21_C514, 0xD7F9_C3F3_4147_9E19), // SET_IS_SCRIPTED_SPEECH_DISABLED, _IS_PED_SCRIPTED_SPEECH_DISABLED
    (0x6BF0_4F17_565B_E3E1, 0xC02A_B9DC_172D_C0E7), // DISABLE_PED_PAIN_AUDIO, _IS_PED_PAIN_AUDIO_DISABLED
];

/// Each tick of a locked test: the player says nothing, seen or not. It came at another moment in each run. All others talk on.
/// Asked each time, as a script can give them their voice back. false: this game does not take it.
pub(super) fn hush(ped: Entity) -> bool {
    SPEECH.iter().all(|&(set, off)| {
        yes(off, &ped) || {
            let _ = call(set, &[ped[0], ped[1], 1]);
            yes(off, &ped)
        }
    })
}

pub(super) fn speak_again(ped: Entity) {
    for (set, _) in SPEECH {
        let _ = call(set, &[ped[0], ped[1], 0]);
    }
}

pub(super) fn not_same() {
    unsafe { ltl_display(1) };
    unsafe { ltl_message_sounds(1) };
    let _ = call(ALLOW_PERSCHAR_GLOBAL_SPAWNING, &[]);
    let _ = call(OVERRIDE_OCEAN_BEAUFORT_SCALE, &[-1i32 as u32 as u64, 1]);
    unsafe { ltl_noise(0) };
    unsafe { ltl_poses(0) };
    unsafe { ltl_places_guarded(0) };
    unsafe { ltl_same(0, 0) };
}

/// The game's own clock, in ms: wind and water move by it.
pub(super) fn game_clock() -> Option<u32> {
    call(GET_GAME_TIMER, &[]).map(|r| r[0] as u32)
}

/// () -> yes/no: a save is being written, or about to be.
const SAVES: [u64; 2] = [0xF5B0_5E48_C919_637E, 0xCAF5_A18E_7A23_4107];

pub(super) fn saving() -> bool {
    SAVES.iter().any(|&asked| yes(asked, &[]))
}

/// The game's clocks set forward, its own to `to` ms: by how much. None: they are not known, or it is there already.
pub(super) fn clocks_on(to: u32) -> Option<u32> {
    u32::try_from(unsafe { ltl_clocks_on(to) }).ok().filter(|&by| by > 0)
}

/// The black the Lab keeps on the picture (OwnWayIn.cs) stays until [`dark`] says 0: whether that could be said.
pub(super) fn keep_picture() -> bool {
    unsafe { ltl_keep_picture() == 1 }
}

/// The picture as dark as asked for (0 to 1; 0: the game's own again): whether this game's way to it is known.
pub(super) fn dark(how: f32) -> bool {
    unsafe { ltl_dark(how) == 1 }
}

/// The game's sound off, or on again where it was put off here: 1 done, 2 the game had it off itself, 0 its way to it is not known.
pub(super) fn sound(on: bool) -> i32 {
    unsafe { ltl_sound(i32::from(on)) }
}

/// The sizes to try for the person at `i` of the route, in the same order every run: a model has only some of the presets, and
/// some of those are a child's.
fn sizes(i: usize) -> impl Iterator<Item = u64> {
    (0..SIZES).map(move |n| ((i * 37 + n) % SIZES) as u64)
}

/// The person made as tall as `want`, as near as their model has it; 0: one of the grown heights, another for the next person; else the last size that `set` takes.
/// (`set` gives the height the person has with it.)
fn sized(i: usize, want: f32, mut set: impl FnMut(u64) -> Option<f32>) -> Option<(u64, f32)> {
    let took: Vec<(u64, f32)> = sizes(i).filter_map(|n| set(n).map(|tall| (n, tall))).collect();
    if want > 0.0 {
        let one = took.iter().min_by(|a, b| (a.1 - want).abs().total_cmp(&(b.1 - want).abs()))?;
        return set(one.0).map(|tall| (one.0, tall));
    }
    let mut grown: Vec<(u64, f32)> = took.iter().copied().filter(|(_, tall)| GROWN.contains(tall)).collect();
    grown.sort_by(|a, b| a.1.total_cmp(&b.1).then(a.0.cmp(&b.0)));
    grown.dedup_by(|a, b| (a.1 - b.1).abs() < 0.005);
    let one = if grown.is_empty() { *took.last()? } else { grown[i % grown.len()] };
    set(one.0).map(|tall| (one.0, tall))
}
const GROWN: std::ops::RangeInclusive<f32> = 1.55..=1.95;

/// The traffic lights as they are in every flight at `t`, each tick: how many junctions had to be set; none where this game's
/// are not known. (The first call searches the game's code for them, a frame of 80 ms: it is made before the hold.)
pub(super) fn lights(t: f32, known: &[Junction]) -> Option<usize> {
    let known = lights_at(known, t);
    usize::try_from(unsafe { ltl_lights(t, known.as_ptr(), known.len() as i32) }).ok()
}

/// A junction's traffic lights as they were recorded (`id`: its place; game_cars.cpp): from `from` on they go as if they had been `at` ms into their cycle at 0.
/// (The game leaves out a phase nobody waits for, and that moves them on.)
#[derive(Debug, Clone, Copy, PartialEq)]
pub(super) struct Junction {
    pub id: u32,
    pub from: f32,
    pub at: u32,
}

/// Each junction's number and place at `t`; before it was first seen it was as it was then.
fn lights_at(known: &[Junction], t: f32) -> Vec<[u32; 2]> {
    let mut now: Vec<[u32; 2]> = Vec::new();
    for j in known {
        match now.iter_mut().find(|n| n[0] == j.id) {
            Some(n) if j.from <= t => n[1] = j.at,
            Some(_) => {}
            None => now.push([j.id, j.at]),
        }
    }
    now
}

/// For the log: the junctions the game has around now, those of them that were recorded, and those of these that are where they belong.
pub(super) fn lights_now(t: f32, known: &[Junction]) -> String {
    let mut all = [[0u32; 3]; 128];
    let Ok(n) = usize::try_from(unsafe { ltl_junctions(t, all.as_mut_ptr(), all.len() as i32) }) else { return "this game's junctions are not known".into() };
    let known = lights_at(known, t);
    let ours: Vec<(u32, [u32; 3])> = all[..n].iter().filter_map(|j| known.iter().find(|k| k[0] == j[0]).map(|k| (k[1], *j))).collect();
    let right = ours.iter().filter(|(at, j)| (at % j[2]).abs_diff(j[1]).min(j[2] - (at % j[2]).abs_diff(j[1])) <= 300).count();
    format!("{n} junctions around, {} of the {} recorded, {right} right", ours.len(), known.len())
}

/// The recorder's look at the junctions around, `t` seconds into a zone: those new or moved on since are written down.
pub(super) fn write_lights(to: &mut Vec<Junction>, t: f32) {
    let mut all = [[0u32; 3]; 128];
    let n = usize::try_from(unsafe { ltl_junctions(t, all.as_mut_ptr(), all.len() as i32) }).unwrap_or(0);
    moved_on(to, t, &all[..n]);
}

fn moved_on(to: &mut Vec<Junction>, t: f32, all: &[[u32; 3]]) {
    for &[id, at, length] in all {
        let apart = |was: u32| at.abs_diff(was).min(length - at.abs_diff(was).min(length));
        if to.iter().rev().find(|j| j.id == id).is_none_or(|j| apart(j.at) > 300) {
            to.push(Junction { id, from: t, at });
        }
    }
}

#[derive(Debug, Clone, Copy, PartialEq)]
pub(super) enum Kind {
    Car,
    Person,
}

impl Kind {
    fn word(self) -> &'static str {
        match self {
            Kind::Car => "car",
            Kind::Person => "person",
        }
    }
    fn all(self) -> &'static str {
        match self {
            Kind::Car => "cars",
            Kind::Person => "people",
        }
    }
}

/// The game's cars, or its people but for the player, within `radius` of a place (game_cars.cpp: the game's own searches
/// can fault). Someone the game can't say is no player is left out.
fn near(kind: Kind, place: [f32; 3], radius: f32) -> Result<Vec<Entity>, String> {
    newcomers(kind, place, radius, |_| false)
}

/// The same without those that are known already (100 people of ours need not be asked each tick whether they are the player).
fn newcomers(kind: Kind, place: [f32; 3], radius: f32, known: impl Fn(&Entity) -> bool) -> Result<Vec<Entity>, String> {
    let mut out = vec![[0; 2]; 2048];
    let n = unsafe { ltl_things_near(i32::from(kind == Kind::Person), place.as_ptr(), radius, out.as_mut_ptr(), out.len() as i32) };
    out.truncate(usize::try_from(n).map_err(|_| format!("this game's list of {} could not be read", kind.all()))?);
    out.retain(|id| !known(id));
    if kind == Kind::Person && !out.is_empty() {
        // (a person not yet marked as the player can be the player already while the game loads)
        let player = call(super::PLAYER_PED_ID, &[]).map_or([0, 0], |r| [r[0], r[1]]);
        out.retain(|id| *id != player && call(IS_PED_A_PLAYER, id).is_some_and(|r| r[0] & 0xFF == 0));
    }
    Ok(out)
}

fn model_of(id: Entity) -> Option<u64> {
    call(GET_ENTITY_MODEL, &id).map(|r| r[0]).filter(|&m| m != 0)
}

/// A car or a person, and where it is at each moment: seconds, x, y, z, pitch, roll, yaw (radians, as the game gives them).
#[derive(Debug, Clone, PartialEq)]
pub(super) struct Car {
    pub kind: Kind,
    pub model: u64,
    /// A person's clothes, by the hash the game has for them; 0: whatever the game picks.
    pub outfit: u32,
    /// How a car of the game's own looked (paint, signs, load): a hash, its number, whether it is a preset's, and up to eight parts; none: the
    /// game picks one by the car's number on the route.
    pub look: Vec<u32>,
    pub keys: Vec<[f32; 7]>,
    /// What a person is about, one after the other.
    pub does: Vec<Does>,
    /// Who sits in it: the seat (-1 the driver's), model and outfit. None are written down of a car that only stands or has nobody known.
    pub seats: Vec<(i32, u64, u32)>,
    /// From each second on: whether its engine runs, whether it brakes, and its two indicators (as [`LIGHTS`] has them).
    pub lamps: Vec<(f32, [bool; 4])>,
    /// A person who comes near the camera, or a bird that flies: of the game's full kind (FULL_PEOPLE).
    pub whole: bool,
    /// Somebody who is at one activity the whole time: made already at it, as the game makes its own. One of the simple kind does nothing
    /// a script tells them later.
    pub stays: bool,
    /// (m) How tall a person was when recorded; 0: not known.
    pub tall: f32,
    /// Nobody was ever seen in a car of this model, a trailer say: it gets no driver.
    pub nobody: bool,
    pub fine: Fine,
}

/// From this second on a person is at one of the game's activities (lies on a towel, sits, leans, sells something), by its hash, at this
/// place and turned this way (radians); 0: at none, they stand or go along their keys.
#[derive(Debug, Clone, Copy, PartialEq)]
pub(super) struct Does {
    pub from: f32,
    pub what: u32,
    pub at: [f32; 3],
    pub yaw: f32,
}

impl Car {
    /// Position and rotation at `t`: before its first moment and after its last it stands there.
    pub fn at(&self, t: f32) -> ([f32; 3], [f32; 3]) {
        use std::f32::consts::{PI, TAU};
        let next = self.keys.partition_point(|k| k[0] <= t);
        let a = &self.keys[next.saturating_sub(1)];
        let b = &self.keys[next.min(self.keys.len() - 1)];
        let k = if b[0] > a[0] { ((t - a[0]) / (b[0] - a[0])).clamp(0.0, 1.0) } else { 0.0 };
        let mix = |i: usize| a[i] + (b[i] - a[i]) * k;
        let turn = |i: usize| a[i] + ((b[i] - a[i] + PI).rem_euclid(TAU) - PI) * k;
        ([mix(1), mix(2), mix(3)], [turn(4), turn(5), turn(6)])
    }

    /// [`Car::still_until`], and no lamp of it goes on or off. (Brake lights are asked for in each frame.)
    fn nothing_until(&self, t: f32) -> f32 {
        if !self.lamps.is_empty() && self.shows(t)[0] {
            return t;
        }
        let next = self.lamps.get(self.lamps.partition_point(|l| l.0 <= t)).map_or(f32::INFINITY, |l| l.0);
        self.still_until(t).min(next)
    }

    /// Until when it stays exactly as it is at `t`; `t`: it moves.
    fn still_until(&self, t: f32) -> f32 {
        let next = self.keys.partition_point(|k| k[0] <= t);
        match (next.checked_sub(1).map(|i| &self.keys[i]), self.keys.get(next)) {
            (Some(a), Some(b)) if a[1..] != b[1..] => t,
            (_, Some(b)) => b[0],
            _ => f32::INFINITY,
        }
    }

    /// When it is somewhere else at once (two keys of the same moment) after `from` and by `to`: one stands for several of a recording, one after the
    /// other, and waits under the ground in between ([`HIDDEN`]).
    fn jump(&self, from: f32, to: f32) -> Option<f32> {
        let first = self.keys.partition_point(|k| k[0] <= from);
        self.keys[first..].windows(2).take_while(|k| k[0][0] <= to).find(|k| k[1][0] == k[0][0] && (1..4).any(|i| (k[1][i] - k[0][i]).abs() > 0.5)).map(|k| k[0][0])
    }

    /// Where it is `by` seconds after `t`, or right before it is somewhere else at once.
    fn soon(&self, t: f32, by: f32) -> [f32; 3] {
        self.at(self.jump(t, t + by).map_or(t + by, |jump| (jump - 0.001).max(t))).0
    }

    /// Where somebody is `rest` seconds before they are to be where they are at `t`: on their way there, so that nobody sets off as the
    /// timing begins.
    fn on_the_way(&self, t: f32, rest: f32) -> ([f32; 3], [f32; 3]) {
        let (mut pose, soon) = (self.at(t), self.soon(t, 1.0));
        for i in 0..2 {
            pose.0[i] -= (soon[i] - pose.0[i]) * rest;
        }
        pose
    }

    /// Which way and how fast somebody who is at `here`, `rest` seconds before `t`, has to go to be on their way again [`AHEAD`] seconds later, in m/s.
    fn going(&self, t: f32, rest: f32, here: [f32; 3]) -> [f32; 2] {
        let to = if rest > AHEAD { self.on_the_way(t, rest - AHEAD).0 } else { self.soon(t, AHEAD - rest) };
        [(to[0] - here[0]) / AHEAD, (to[1] - here[1]) / AHEAD]
    }

    /// What a person is about at `t`; none: they are on their feet.
    fn doing(&self, t: f32) -> Option<Does> {
        self.does.iter().rev().find(|d| d.from <= t).copied().filter(|d| d.what != 0)
    }

    /// The activities it is at from `t` on for `ahead` seconds (a bird's flight is none).
    fn does_soon(&self, t: f32, ahead: f32) -> Vec<u32> {
        let over = |i: usize| self.does.get(i + 1).is_some_and(|next| next.from <= t);
        self.does.iter().enumerate().filter(|&(i, d)| d.what != 0 && d.what != FLIES && d.from <= t + ahead && !over(i)).map(|(_, d)| d.what).collect()
    }

    /// In m/s.
    fn speed(&self, t: f32) -> [f32; 3] {
        let (a, b) = (self.at(t).0, self.soon(t, 0.1));
        std::array::from_fn(|i| (b[i] - a[i]) * 10.0)
    }

    /// Its brake lights and indicators at `t`.
    fn shows(&self, t: f32) -> [bool; 3] {
        self.lamps.iter().rev().find(|l| l.0 <= t).map_or([false; 3], |(_, [_, brakes, one, other])| [*brakes, *one, *other])
    }

    /// One that waits at the lights with its engine on has its headlights on too.
    fn runs(&self) -> bool {
        self.drives() || self.lamps.iter().any(|l| l.1[0])
    }

    /// A bird that is on the wing at `t`.
    fn flies(&self, t: f32) -> bool {
        self.doing(t).is_some_and(|d| d.what == FLIES)
    }

    /// A car that goes somewhere, not one that is parked or only sways.
    fn drives(&self) -> bool {
        self.kind == Kind::Car && self.keys.chunk_by(|a, b| a[0] < b[0]).any(goes_somewhere)
    }

    /// One that drives at another moment, but not from when it came to where it is at `t` until it is somewhere else at once.
    fn parked(&self, t: f32) -> bool {
        let next = self.keys.partition_point(|k| k[0] <= t);
        let way = self.keys.chunk_by(|a, b| a[0] < b[0]).scan(0, |from, way| { *from += way.len(); Some((*from, way)) }).find(|(until, _)| *until >= next);
        way.is_none_or(|(_, way)| !goes_somewhere(way))
    }

    /// A car that is under way at that moment, faster than one that only rocks where it stands.
    fn under_way(&self, t: f32) -> bool {
        self.drives() && self.speed(t).iter().map(|v| v * v).sum::<f32>() > 0.2 * 0.2
    }

    /// Somebody who is carried along by a car or boat: faster at some moment than a person walks or jogs.
    fn rides(&self) -> bool {
        self.keys.windows(2).any(|k| k[1][0] - k[0][0] > 0.1 && (k[1][1] - k[0][1]).hypot(k[1][2] - k[0][2]) / (k[1][0] - k[0][0]) > 5.0)
    }

    /// The next moment. While the car stands still, only the first and the last moment of it are kept.
    pub fn add(&mut self, key: [f32; 7]) {
        let same = |a: &[f32; 7]| (1..4).all(|i| (a[i] - key[i]).abs() < 0.02) && (4..7).all(|i| (a[i] - key[i]).abs() < 0.005);
        if let [.., a, b] = self.keys.as_mut_slice()
            && same(a)
            && same(b)
        {
            b[0] = key[0];
        } else {
            self.keys.push(key);
        }
    }

    /// As a route file has it.
    pub fn lines(&self) -> String {
        let mut text = format!("{} {}", self.kind.word(), self.model);
        if self.outfit != 0 {
            text += &format!(" {}", self.outfit);
        }
        for part in &self.look {
            text += &format!(" {part}");
        }
        text += "\n";
        if self.whole {
            text += "whole\n";
        }
        if self.stays {
            text += "stays\n";
        }
        if !self.fine.open.is_empty() {
            text += &format!("open {}\n", self.fine.open.iter().map(u8::to_string).collect::<Vec<_>>().join(" "));
        }
        for (word, much) in [("dirt", self.fine.dirt), ("wet", self.fine.wet)] {
            text += &much.map_or(String::new(), |much| format!("{word} {much:.1}\n"));
        }
        if self.fine.siren {
            text += "siren\n";
        }
        if self.nobody {
            text += "nobody\n";
        }
        if self.tall > 0.0 {
            text += &format!("tall {:.2}\n", self.tall);
        }
        for (seat, model, outfit) in &self.seats {
            text += &format!("seat {seat} {model} {outfit}\n");
        }
        for (from, [engine, brakes, one, other]) in &self.lamps {
            text += &format!("lamps {from:.2} {} {} {} {}\n", u8::from(*engine), u8::from(*brakes), u8::from(*one), u8::from(*other));
        }
        for k in &self.keys {
            text += &format!("k {:.2} {:.3} {:.3} {:.3} {:.4} {:.4} {:.4}\n", k[0], k[1], k[2], k[3], k[4], k[5], k[6]);
        }
        for d in &self.does {
            text += &format!("does {:.2} {} {:.3} {:.3} {:.3} {:.4}\n", d.from, d.what, d.at[0], d.at[1], d.at[2], d.yaw);
        }
        text
    }
}

#[derive(Debug, Clone, Copy, PartialEq)]
enum Empty {
    Wait,
    Remove,
    Done,
}

/// How a car of the game's own looks ([`Car::look`]).
fn look_of(id: Entity) -> Vec<u32> {
    let mut look = [0; LOOK];
    let known = unsafe { ltl_vehicle_look(&id, look.as_mut_ptr()) } > 0;
    // (each part has its place, and those before it may be empty)
    let parts = look[3..].iter().rposition(|&p| p != 0).map_or(0, |last| last + 1);
    if known { look[..3 + parts].to_vec() } else { Vec::new() }
}

/// So many numbers say how a car looks.
const LOOK: usize = 11;

/// What a car was ordered as and what it is now: 6 full, 9 simple; none where that is not known.
fn made_as(id: Entity) -> Option<[i32; 2]> {
    let mut made = [0; 2];
    (unsafe { ltl_vehicle_made(&id, made.as_mut_ptr()) } > 0).then_some(made)
}

/// So many cars are taken away in one tick: each takes a place in a list of the game's while it goes, and 500 at once stopped the game.
const GROUP: usize = 40;

/// Of those that are `left` the ones to take away now, `t` seconds after the first: people all at once, cars in groups. told: who was told when.
fn group(left: &[(Kind, Entity)], people: bool, told: &mut Vec<(Entity, f32)>, t: f32) -> Vec<(Kind, Entity)> {
    told.retain(|x| t - x.1 < 1.0);
    let now: Vec<_> = left.iter().copied().filter(|x| (!people || x.0 == Kind::Person) && told.iter().all(|y| y.0 != x.1)).collect();
    let (persons, cars): (Vec<_>, Vec<_>) = now.into_iter().partition(|x| x.0 == Kind::Person);
    let now: Vec<_> = persons.into_iter().chain(cars.into_iter().take(GROUP)).collect();
    told.extend(now.iter().map(|x| (x.1, t)));
    now
}

/// What to do with `left` cars and people of the game's, `t` seconds after it was asked to take them away; there have been so many
/// since `same`. (The game keeps one or two of the story: waiting longer does not take them away.)
/// `later`: before a zone that is not the first the game's own are gone already, and its beach sends new ones without end; only ours of the
/// zone before have to go, and those who come are taken away as they come (Fleet::sweep).
fn emptying(left: usize, t: f32, same: f32, later: bool) -> Empty {
    match left {
        _ if later && t >= 0.5 => Empty::Done,
        0 if t >= 0.5 => Empty::Done,
        0 => Empty::Wait,
        _ if t >= 15.0 || t - same >= 1.5 => Empty::Done,
        _ => Empty::Remove,
    }
}

/// Every tick: none of the game's own cars and people.
pub(super) fn quiet() {
    for hash in DENSITIES {
        let _ = call(hash, &[f(0.0)]);
    }
}

/// Once, as the flight takes over: no new ones, those that are there already gone, and no boats, trains or police.
pub(super) fn clear() {
    let _ = call(DISABLE_AMBIENT_ROAD_POPULATION, &[1, 1]);
    for hash in DENSITY_CAPS {
        let _ = call(hash, &[f(0.0)]);
    }
    let _ = call(PEOPLE_DENSITY, &[f(0.0)]);
    for kind in 0..AMBIENT_KINDS {
        let _ = call(ENABLE_AMBIENT_POPULATION_TYPE, &[0, kind]);
    }
    let _ = call(CLEAR_AMBIENT_ROAD_POPULATION, &[]);
    for hash in RANDOM_OTHERS {
        let _ = call(hash, &[0]);
    }
    let _ = call(CLEAR_AMBIENT_VEHICLE_POPULATION, &[]);
    let _ = call(CLEAR_ALL_PED_POPULATION, &[0, 0, 0]);
}

/// The game's own traffic again.
pub(super) fn release() {
    let _ = call(ENABLE_AMBIENT_ROAD_POPULATION, &[]);
    let _ = call(PEOPLE_DENSITY, &[f(1.0)]);
    for kind in 0..AMBIENT_KINDS {
        let _ = call(ENABLE_AMBIENT_POPULATION_TYPE, &[1, kind]);
    }
    for hash in DENSITY_CAPS {
        let _ = call(hash, &[f(1.0)]);
    }
}

/// One of the game's cars or people taken away. The game takes some frames for it: out of the picture at once, or two people of the beach were
/// seen for one frame in one run of eleven.
fn remove(kind: Kind, id: Entity) {
    let _ = call(SET_ENTITY_VISIBLE, &[id[0], id[1], 0]);
    let _ = call(SET_ENTITY_AS_MISSION_ENTITY, &[id[0], id[1], 1, 1]);
    let mut gone = id; // (the game writes it empty)
    let delete = if kind == Kind::Car { DELETE_VEHICLE } else { DELETE_PED };
    let _ = call(delete, &[(&raw mut gone) as u64]);
}

/// What our cars are in the game's books. As it makes them ("by a script") it takes no order for more than a hundred, and never lets
/// one go, for no script owns them.
const NOT_COUNTED: i32 = 6;
/// The kind of its own cars that may go: a script can own one, and so delete it.
const MAY_GO: i32 = 5;

/// Cars of ours put down as another kind: whether all are now. Not in a game whose way to it is not known.
fn put_down(cars: &[Entity], kind: i32) -> bool {
    cars.is_empty() || unsafe { ltl_vehicles_kind(cars.as_ptr(), cars.len() as i32, kind) } == cars.len() as i32
}

/// The cars that are under way, told to the game four times a second. Put in place in each frame they stand still for it, and a street lamp
/// drew their shadows anew only now and then: a shadow stayed on the road and jumped back to its car.
#[derive(Default)]
struct Moving {
    /// The quarter of a second they were told in last.
    step: Option<i32>,
    cars: usize,
    /// How many of them the game was told of (-1: its way to it is not known), and how many it still took for standing then.
    told: i32,
    marked: i32,
}

/// Whether cars (or birds) can be put in place in one go: only once the matrix we make was seen to be the one the game makes of the same place and
/// angles, for [`SEEN_RIGHT`] cars. One that isn't, and it is never done.
#[derive(Default)]
struct Quick {
    right: u32,
    wrong: u32,
}

const SEEN_RIGHT: u32 = 20;

impl Quick {
    /// In one go: a sixth of the time. Once a second, and when it comes from somewhere else, with all the game does for it.
    fn put(&mut self, c: &mut Placed, t: f32, i: usize, pose: ([f32; 3], [f32; 3]), elsewhere: bool) {
        let second = (t + (i % 30) as f32 / 30.0).floor() as i32;
        let whole = std::mem::replace(&mut c.second, second) != second || elsewhere;
        let said = if whole || !self.right() { 0 } else { c.put_quick(pose) };
        if said < 0 {
            self.wrong += 1;
            log(&format!("bench route: {} are put in place in two steps from now on: in one go it failed; the fps of this run are not to be compared", c.car.kind.all()));
        }
        if said != 1 {
            c.put(pose);
            self.check(c, pose);
        }
    }

    fn right(&self) -> bool {
        self.right >= SEEN_RIGHT && self.wrong == 0
    }

    /// Right after the game has put a car there itself.
    fn check(&mut self, c: &mut Placed, pose: ([f32; 3], [f32; 3])) {
        if self.right >= SEEN_RIGHT || self.wrong > 0 {
            return;
        }
        let ([x, y, z], [pitch, roll, yaw]) = pose;
        match unsafe { ltl_thing_place(i32::from(c.car.kind == Kind::Person), &c.id, [x, y, z, pitch, roll, yaw].as_ptr(), &mut c.kept, 1) } {
            1 => self.right += 1,
            said => self.wrong += u32::from(said < 0 || c.kept != 0),
        }
        if self.right == SEEN_RIGHT || self.wrong > 0 {
            log(&format!("bench route: {} are put in place {}", c.car.kind.all(), if self.wrong == 0 { "in one go" } else { "in two steps: this game's way to do it in one is not known, or not as we make it" }));
        }
    }
}

impl Moving {
    /// The game's way to it is looked for: that takes some 60 ms, once, and is not to fall into the timing.
    fn look() {
        unsafe { ltl_vehicles_move([[0u64; 2]].as_ptr(), 0, &mut 0) };
    }

    fn tell(step: i32, cars: &[Entity]) -> Self {
        let mut marked = 0;
        let told = if cars.is_empty() { 0 } else { unsafe { ltl_vehicles_move(cars.as_ptr(), cars.len() as i32, &mut marked) } };
        Moving { step: Some(step), cars: cars.len(), told, marked }
    }
}

/// The hour and the weather set at once, and held there with the ground dry.
pub(super) fn hold_still(hour: u32, weather: u32) {
    let _ = call(SET_CLOCK_TIME, &[u64::from(hour), 0, 0, 0]);
    let _ = call(PAUSE_CLOCK, &[1, 0]);
    let _ = call(SET_WEATHER_TYPE, &[u64::from(weather), 1, 1, 0, f(0.0), 0, 1]);
    let _ = call(SET_WEATHER_TYPE_FROZEN, &[1]);
    for hash in HOLD_WET {
        let _ = call(hash, &[f(0.0)]);
    }
}

/// The game's own clock and weather again.
pub(super) fn let_go() {
    let _ = call(PAUSE_CLOCK, &[0, 0]);
    let _ = call(CLEAR_WEATHER_TYPE_PERSIST, &[]);
    for hash in FREE_WET {
        let _ = call(hash, &[]);
    }
}

/// (person 2 slots, flag, flag); (person 2 slots, ms, -1 for good); (person 2 slots, on).
const CLEAR_PED_TASKS_IMMEDIATELY: u64 = 0x834C_DF67_555C_B075;
const TASK_STAND_STILL: u64 = 0x126C_E6A6_6E64_1EC1;
const SET_PED_CAN_PLAY_AMBIENT_ANIMS: u64 = 0x66DA_58F1_9C8C_2ECB;

/// (entity 2 slots, on).
const SET_ENTITY_VISIBLE: u64 = 0x37B2_7ED0_E86B_4B03;

/// The player is not to be seen in a test, wherever they stand, or is again.
pub(super) fn show(ped: Entity, on: bool) {
    let _ = call(SET_ENTITY_VISIBLE, &[ped[0], ped[1], u64::from(on)]);
}

/// The player held in the air and touched by nothing, for [`take_along`], or free again.
pub(super) fn lift(ped: Entity, on: bool) {
    let _ = call(FREEZE_ENTITY_POSITION, &[ped[0], ped[1], u64::from(on)]);
    let _ = call(SET_ENTITY_COLLISION, &[ped[0], ped[1], u64::from(!on), u64::from(!on), 0]);
    show(ped, !on);
}

/// The player goes along with the camera, unseen: the game does much only near them. Far away its own people were gone again as soon as
/// they were made (552 at the coast in 30 s).
pub(super) fn take_along(ped: Entity, to: [f32; 3], yaw: f32) {
    let p = v3(to[0], to[1], to[2]);
    let _ = call(SET_ENTITY_COORDS_AND_HEADING_NO_OFFSET, &[ped[0], ped[1], p[0], p[1], f(yaw), 1, 0, f(0.0)]);
}

/// (dictionary) asks for it; (dictionary) whether it is there.
const ANIM_DICT: [u64; 2] = [0xCDE0_6B4B_579D_5D52, 0xFF64_BF35_D800_9017];
/// (person 2 slots, a block of 0x90 bytes: see [`cross_arms`]).
const PLAY_ENTITY_SCRIPTED_ANIM: u64 = 0xB818_030E_885E_113A;
/// Standing with crossed arms, a man's: the dictionary, the clip.
const ARMS: [u32; 2] = [0xFCAA_C564, 0xE58B_A1FC];

/// Loads what [`cross_arms`] needs: true when it is there.
pub(super) fn arms_ready() -> bool {
    let _ = call(ANIM_DICT[0], &[u64::from(ARMS[0])]);
    yes(ANIM_DICT[1], &[u64::from(ARMS[0])])
}

/// The player crosses their arms and stays so. In normal play the game has them do it by itself while nobody plays, but at a moment of its own.
pub(super) fn cross_arms(ped: Entity) {
    let mut block = [0u32; 0x24];
    let mut put = |at: usize, v: u32| block[at / 4] = v;
    put(0x08, ARMS[0]);
    put(0x0C, ARMS[1]);
    put(0x14, 1f32.to_bits()); // (how fast)
    put(0x18, 1f32.to_bits()); // (its weight)
    put(0x20, 0.5f32.to_bits()); // (seconds until it is there wholly, and until it is gone)
    put(0x24, 0.5f32.to_bits());
    put(0x28, u32::MAX); // (to its end, which with the 1 below never comes: again and again)
    put(0x38, 1);
    put(0x50, (-1f32).to_bits());
    let _ = call(PLAY_ENTITY_SCRIPTED_ANIM, &[ped[0], ped[1], block.as_ptr() as u64]);
}

/// The player stands, whatever they were about (leaning on a railing, one run in two), or does as they like again.
pub(super) fn stand(ped: Entity, on: bool) {
    let _ = call(CLEAR_PED_TASKS_IMMEDIATELY, &[ped[0], ped[1], 0, 0]);
    let _ = call(SET_PED_CAN_PLAY_AMBIENT_ANIMS, &[ped[0], ped[1], u64::from(!on)]);
    if on {
        let _ = call(TASK_STAND_STILL, &[ped[0], ped[1], u64::from(u32::MAX)]);
    }
}

/// (person 2 slots, then what the task takes in one piece: the place 2 slots, how fast f32 and for how long i32 (-1: for good), 0,
/// the way to look in the end f32 (40000: any), 0 ...).
const TASK_GO_STRAIGHT_TO_COORD: u64 = 0xB0E1_9074_2894_A84B;
/// (person 2 slots, how fast f32 as the tasks have it: up to 1 a walk, 2 a run) -> m/s f32. Its name has it the other way round.
const SPEED_OF_BLEND_RATIO: u64 = 0xF986_2919_B940_D57E;
const IS_PED_WALKING: u64 = 0xD464_F8E5_21B3_E7B4;

/// Slower than this somebody stands, in m/s.
const STANDS: f32 = 0.25;
/// Someone goes on as they were told to until their way is this much another, in m/s.
const TURNS: f32 = 0.25;
/// Seconds: somebody who is beside their way walks back to it in about this time.
const AHEAD: f32 = 2.0;
/// (m) One who is not there at the moment waits so far under the ground (places/people.py, HIDDEN).
const HIDDEN: f32 = -100.0;
/// Metres: further from their way than this, somebody is put back on it.
const LOST: f32 = 2.5;
/// The same for one who goes `speed` (m/s): as far as they get in 2.5 s. Who jogs is 2.5 m on after a second, before they have set off, and
/// put back they began anew: four at the coast stood for 3 to 4 s so.
fn astray(speed: f32) -> f32 {
    LOST.max(2.5 * speed)
}
/// (entity)
const IS_ENTITY_ATTACHED: u64 = 0x40A6_3F48_1195_29C5;
/// (entity, with its speed, with collision)
const DETACH_ENTITY: u64 = 0x4071_352C_9B32_1629;
/// (entity, on) The game loads the ground around it, however far from the camera that is.
const SET_ENTITY_LOAD_COLLISION_FLAG: u64 = 0x12B7_F8D1_6461_1CE5;
/// Metres and seconds: nearer than this the ground is there by itself, and so long before somebody comes up farther out it is asked for.
const GROUND: f32 = 140.0;
const GROUND_AHEAD: f32 = 3.0;

/// Somebody on their way: where they were as they were last looked at (each quarter of a second), how far they were led back since then and when last,
/// and whether they walked before it, or were told to.
#[derive(Clone, Copy, Default)]
struct Led {
    from: [f32; 3],
    by: [f32; 2],
    at: f32,
    walks: bool,
    /// How far off they were left; none: not led yet.
    off: Option<f32>,
}

/// (entity, entity, whether only until they are apart): those two go through each other. The game keeps 20 of them for each, and nobody on our
/// route meets more than seven.
const SET_ENTITY_NO_COLLISION_ENTITY: u64 = 0x7DDC_3C72_1FC8_40F9;
/// Metres: who is on their way so close to another doesn't bump into them. Where they went when they were recorded is where they had gone round
/// each other already; bumping anew, one of five who walk in a group was held between two others in some runs and got past them in others.
const BESIDE: f32 = 1.5;

/// Of people (where they are, whether they walk): which two are that close, one of them walking.
fn close(people: &[([f32; 3], bool)]) -> Vec<(usize, usize)> {
    let mut all = Vec::new();
    for (i, (a, walks)) in people.iter().enumerate().filter(|(_, p)| p.1) {
        // (two who walk are found from the first of them)
        all.extend(people.iter().enumerate().filter(|&(j, (b, too))| *walks && j != i && (j > i || !too) && apart(*a, *b) < BESIDE).map(|(j, _)| (i, j)));
    }
    all
}

/// Did they walk by themselves this quarter of a second, by 0.4 m/s and more? (`by`: what they were led.) Who stands is not to glide.
fn walks(from: [f32; 3], here: [f32; 3], by: [f32; 2]) -> bool {
    (0.1..2.0).contains(&(here[0] - from[0] - by[0]).hypot(here[1] - from[1] - by[1]))
}

/// Metres a second: so fast somebody gets back to their way, and so much of what the game leads them off it is taken back at once.
const BACK: f32 = 0.4;
const PULL: f32 = 1.5;

/// How far somebody at `here` is moved to be on `way`, and how far off they are then. They were `was` metres off it, `after` seconds ago:
/// what the game added since is taken back, for that is where two runs differ (they make way for each other in other frames), and of the
/// rest a little. So they go as fast as recorded, and are as far off as in the last run. Moves of 3 mm are left for the next frame.
fn held_to(here: [f32; 3], way: [f32; 3], was: Option<f32>, after: f32) -> ([f32; 2], f32) {
    let (x, y) = (way[0] - here[0], way[1] - here[1]);
    let off = x.hypot(y);
    if off >= LOST || !(0.0..0.1).contains(&after) {
        return ([0.0; 2], off);
    }
    let to = (was.unwrap_or(off).min(off) - BACK * after).max(0.0);
    let by = (off - to).min(PULL * after);
    if by < 0.003 {
        return ([0.0; 2], off);
    }
    ([x * by / off, y * by / off], off - by)
}

/// The same as it was before [`WALKERS`]: the farther off, the faster, 0.4 m/s at most, and not over the last 5 cm.
fn leads(here: [f32; 3], way: [f32; 3], after: f32) -> [f32; 2] {
    let (x, y) = (way[0] - here[0], way[1] - here[1]);
    let off = x.hypot(y);
    if !(0.05..LOST).contains(&off) || !(0.0..0.1).contains(&after) {
        return [0.0; 2];
    }
    let part = after * off.min(0.4) / off;
    [x * part, y * part]
}

/// Metres: who stands so much higher than recorded is put down, [`PUT_DOWN`] times at most (something may be in the way there).
/// (Nobody who walks falls of themselves: some went through a whole place 1 m above the ground.)
const TOO_HIGH: f32 = 0.5;
const PUT_DOWN: u8 = 3;
/// Metres: a parked car this far from its place is put back. (Boats rock.)
const SHOVED: f32 = 0.5;
/// Metres: people this near the camera walk by themselves and are about something. Those beyond are put in place in each frame, and glide
/// with their legs together: at 120 that was seen in the film from there on.
const ALIVE: f32 = 300.0;

/// Does a car go anywhere on this part of its way, or is it parked and only sways?
fn goes_somewhere(way: &[[f32; 7]]) -> bool {
    way.iter().any(|k| (k[1] - way[0][1]).hypot(k[2] - way[0][2]) > 5.0)
}

/// Metres: from so far away a person is drawn.
const DRAWN: f32 = 300.0;
/// Metres: who is less tall is an animal.
const ANIMAL_TALL: f32 = 1.0;

/// From how far away somebody new is drawn who is `away` metres from the camera now: from a little nearer, so that they are not seen yet.
/// The game does so with its own people (read in its code at 6e81b0 and f5abf0), and with nobody that a script made. `close`: they came
/// up nearer than [`CLOSE`]; all others have a least (from the second frame on, seen in 23 of 24 people of normal play). Where the game `draws` farther than it was made to, everything is that much nearer
/// to it; where it draws less far (0.8 at night) it makes up for that only in the 20 m, so there people come into sight later.
fn drawn_at_first(away: f32, draws: f32, animal: bool, close: bool) -> f32 {
    let away = away / draws.max(1.0);
    let nearer = away - 20.0 / draws;
    match animal {
        true if nearer >= 21.5 => nearer - 0.5,
        true if away > 25.0 => 20.0,
        true => (away - 5.5).max(5.0),
        false => nearer.max(if close { 0.0 } else { 50.0 }) + 2.5,
    }
}
/// (metres) A person who comes up nearer than this has no least distance to be drawn from (f5aa20).
const CLOSE: f32 = 50.0;

/// From how far away they are drawn `after` so many seconds: it grows by 15 m a second (7e95b0), and is never less than for one who came
/// up where they are `now`. And whether they are wholly seen: from then on they are drawn from as far away as anybody.
fn drawn_from(first: f32, after: f32, now: f32, away: f32, draws: f32) -> (f32, bool) {
    let from = now.max(first + if after < 0.25 { 0.0 } else { 15.0 * after });
    if from * draws > away + 10.0 { (from.max(DRAWN), true) } else { (from, false) }
}

/// Is a car at that distance not drawn at all yet? Its model is made to be seen from its `own` metres (most 350, some 150 to 500), times how far
/// the game `draws`, and grows to that from 20 m farther on (watched in 6095 cars of normal play). One that comes up out there is to do so too,
/// not to come out of nothing by itself.
fn not_drawn_yet(away: f32, own: f32, draws: f32) -> bool {
    away > own * if draws > 0.0 { draws } else { 1.0 } + 20.0
}

/// For how many frames from this one on somebody is told to come out of nothing slowly. `comes`: they are somewhere else at once.
/// A person who waited under the ground is not drawn yet in the first: told only then, they were there at once. The game's own are told
/// for two or three frames too, and fade in from there.
fn fades(left: u8, kind: Kind, comes: bool, height: f32) -> u8 {
    match kind {
        _ if height <= HIDDEN => 0,
        Kind::Person if comes => 3,
        Kind::Car if comes => 1,
        _ => left.saturating_sub(1),
    }
}

/// Do they do by themselves what they do at `p`? One who waits under the ground is held there, however near: let go, they would fall.
fn by_themselves(camera: Option<[f32; 3]>, p: [f32; 3]) -> bool {
    p[2] > HIDDEN && camera.is_some_and(|camera| apart(camera, p) < ALIVE)
}
/// The speeds that are asked for of each person: these many, this far apart.
const GAITS: usize = 8;
const GAIT: f32 = 0.25;

/// What somebody who was told to go `told` (none: to stand) is told now that their way is `way`; none: nothing new.
fn gait(told: Option<[f32; 2]>, way: [f32; 2]) -> Option<Option<[f32; 2]>> {
    let new = (way[0].hypot(way[1]) >= STANDS).then_some(way);
    match (told, new) {
        (None, None) => None,
        (Some(a), Some(b)) if (a[0] - b[0]).hypot(a[1] - b[1]) < TURNS => None,
        _ => Some(new),
    }
}

/// The game's measure for `speed`, by the speeds that a person has at each [`GAIT`] of it; one who has none walks as most do.
fn blend_ratio(speeds: &[f32], speed: f32) -> f32 {
    let mut below = (0.0, 0.0);
    for (i, &v) in speeds.iter().enumerate() {
        let here = ((i + 1) as f32 * GAIT, v);
        if v >= speed && v > below.1 {
            return below.0 + (here.0 - below.0) * (speed - below.1) / (v - below.1);
        }
        below = (here.0, v.max(below.1));
    }
    if below.1 > 0.0 { below.0 } else { (speed / 1.4).min(2.0) }
}

/// A person told to go the way `way` for good, or to stand.
fn told_to_go(id: Entity, from: [f32; 3], way: Option<[f32; 2]>) {
    let Some(way) = way else {
        let _ = call(TASK_STAND_STILL, &[id[0], id[1], u64::from(u32::MAX)]);
        return;
    };
    let speed = way[0].hypot(way[1]);
    let speeds: Vec<f32> = (1..=GAITS).map(|n| call(SPEED_OF_BLEND_RATIO, &[id[0], id[1], f(n as f32 * GAIT)]).map_or(0.0, |r| f32::from_bits(r[0] as u32))).collect();
    let to = v3(from[0] + way[0] / speed * 200.0, from[1] + way[1] / speed * 200.0, from[2]);
    let how = f(blend_ratio(&speeds, speed)) & 0xFFFF_FFFF | 0xFFFF_FFFF << 32;
    let _ = call(TASK_GO_STRAIGHT_TO_COORD, &[id[0], id[1], to[0], to[1], how, 0, f(40000.0) & 0xFFFF_FFFF, 0, 0, 0, 0, 0]);
}

/// (person 2 slots, activity, place 2 slots, way to look in radians f32, ms i32 (-1: for good), sits, there at once, variant, f32, flag).
const TASK_START_SCENARIO_AT_POSITION: u64 = 0xCB50_C32E_B2E0_9E03;
/// (person 2 slots, activity, number, variant) -> a number to ask with; (that number) -> bool.
const REQUEST_SCENARIO_TYPE_FOR_PED: u64 = 0x1E5C_6769_E414_BD3C;
const HAS_SCENARIO_TYPE_LOADED: u64 = 0xD1BF_6B5B_6BD8_36B2;
/// (that number): it is not needed any more. The game has one list of all that scripts want loaded; full, one of its own scripts stopped it.
const REMOVE_SCENARIO_REQUEST: u64 = 0x35A5_067A_B122_2616;
/// (person 2 slots) -> bool; (person 2 slots) -> the activity's hash; (person 2 slots, flag) -> its place in the game, 2 slots; (that, flag) -> x y z.
const IS_PED_USING_ANY_SCENARIO: u64 = 0x7F07_AEBC_A854_B5CF;
const SCENARIO_TYPE_PED_IS_USING: u64 = 0xAA78_625D_D2FA_8E44;
const SCENARIO_POINT_PED_IS_USING: u64 = 0x90AD_CA65_2086_6CCA;
const SCENARIO_POINT_COORDS: u64 = 0xDE9F_8FD6_57BA_D22C;
/// (person 2 slots, how fast f32, place 2 slots, flag, straight there): a bird flies.
const TASK_FLY_TO_COORD: u64 = 0x6258_DFBD_2930_3D2A;
/// A route's word for a bird on the wing, where others have an activity.
const FLIES: u32 = 1;
/// The game's word for no activity.
const NO_ACTIVITY: u32 = 0x6C85_55B7;

/// What one of the game's own people is about, who is at `p` and looks towards `yaw`.
fn seen_doing(id: Entity, t: f32, p: [f32; 3], yaw: f32) -> Does {
    let none = Does { from: t, what: 0, at: [0.0; 3], yaw: 0.0 };
    // (the game stops when one is asked about who is not wholly there yet)
    if !yes(IS_PED_READY_TO_RENDER, &id) || !yes(IS_PED_USING_ANY_SCENARIO, &id) {
        return none;
    }
    let what = call(SCENARIO_TYPE_PED_IS_USING, &id).map_or(0, |r| r[0] as u32);
    if what == 0 || what == NO_ACTIVITY {
        return none;
    }
    let point = call(SCENARIO_POINT_PED_IS_USING, &[id[0], id[1], 1]).filter(|r| r[0] != 0);
    let at = point.and_then(|r| call(SCENARIO_POINT_COORDS, &[r[0], r[1], 1])).map(vec).filter(|&at| apart(at, p) < 5.0);
    Does { what, at: at.unwrap_or(p), yaw, ..none }
}

/// `new` as the next thing that somebody does. While it is the same activity, only the way they look is kept up to date: they turn to it at first.
fn then(does: &mut Vec<Does>, new: Does) {
    match does.last_mut() {
        Some(last) if last.what == new.what => last.yaw = new.yaw,
        None if new.what == 0 => {}
        _ => does.push(new),
    }
}

/// The time and the weather as the game says they are. (It has no word on its clouds.)
#[derive(Debug, Clone, Copy, PartialEq)]
pub(super) struct Sky {
    hour: u32,
    minute: u32,
    from: u32,
    to: u32,
    rain: f32,
    puddles: f32,
    wind: f32,
}

impl Sky {
    pub fn read() -> Option<Sky> {
        let word = |hash| call(hash, &[]).map(|r| r[0] as u32);
        let part = |hash| word(hash).map(f32::from_bits);
        Some(Sky {
            hour: word(GET_CLOCK_HOURS)?,
            minute: word(GET_CLOCK_MINUTES)?,
            from: word(GET_PREV_WEATHER)?,
            to: word(GET_NEXT_WEATHER)?,
            rain: part(GET_RAIN)?,
            puddles: part(GET_PUDDLES).unwrap_or(f32::NAN),
            wind: part(GET_WIND_SPEED).unwrap_or(f32::NAN),
        })
    }

    /// Is it the hour that was asked for, one weather and no change under way, and the weather and rain of the first look?
    /// (The game says its weather by another number than the one it is set by, so the two can't be compared.)
    pub fn is(&self, hour: u32, first: &Sky) -> bool {
        (self.hour, self.minute) == (hour, 0) && self.from == self.to && self.to == first.to && (self.rain - first.rain).abs() <= 0.01
    }
}

/// What a second of a timed run was like, for the Test Lab to lay two runs side by side: `ours` and `game` are cars and people.
/// The Lab reads this line (`name value ...; name value ...`): a name keeps its place and meaning, new ones go to the end.
pub(super) fn second_line(n: usize, t: f32, clock: Option<u32>, cam: [f32; 5], ours: [usize; 2], game: [usize; 2], sky: Option<&Sky>) -> String {
    let [x, y, z, pitch, yaw] = cam;
    let sky = sky.map_or(String::from("time -; weather -; rain -; puddles -; wind -"), |s| {
        format!("time {:02}:{:02}; weather {} {}; rain {:.3}; puddles {:.3}; wind {:.3}", s.hour, s.minute, s.from, s.to, s.rain, s.puddles, s.wind)
    });
    let clock = clock.map_or(String::from("-"), |c| c.to_string());
    format!("bench route: second {n}: at {t:.3}; clock {clock}; cam {x:.2} {y:.2} {z:.2} {pitch:.2} {yaw:.2}; ours {} {}; game {} {}; {sky}", ours[0], ours[1], game[0], game[1])
}

/// Where our own cars (c) and people (p) are in that second, as the game says, by their number in the route: `off` is the most one
/// is from where the route has it then, `cars-off` the most one of the cars is. Only those that are not where the last line had them;
/// `-`: gone. The Lab reads this line too.
pub(super) fn places_line(n: usize, t: f32, [off, cars_off]: [f32; 2], moved: &[(Kind, usize, Option<[i32; 3]>)]) -> String {
    let mut line = format!("bench route: places {n}: at {t:.3}; off {off:.3}; cars-off {cars_off:.3}");
    for (kind, i, place) in moved {
        line += &format!("; {}{}", if *kind == Kind::Car { 'c' } else { 'p' }, i + 1);
        match place {
            Some(p) => p.iter().for_each(|&cm| line += &format!(" {:.2}", cm as f32 / 100.0)),
            None => line += " -",
        }
    }
    line
}

/// How far the game draws, the build's setting for that, and how many buildings are there of how many: each -1 where that is not known.
/// (The first time it is looked for, some 100 ms: not in the timing.)
pub(super) fn draws() -> [f32; 4] {
    let mut now = [-1.0; 4];
    unsafe { ltl_draws(now.as_mut_ptr()) };
    now
}

/// How much is drawn as a place begins or ends: builds that draw less are faster for it. The Lab keeps this line with the result.
/// `shown`: of the cars and of the people how many are there, how many of them are in the picture, and how far away the farthest of those is.
pub(super) fn draws_line(when: &str, [far, set, buildings, room]: [f32; 4], ends: Option<f32>, shown: [(usize, usize, f32); 2]) -> String {
    let known = |x: f32, digits: usize| if x < 0.0 { String::from("not known") } else { format!("{x:.digits$}") };
    let [cars, people] = shown.map(|(there, seen, far)| format!("{there}, {seen} in the picture, the farthest {far:.0} m away"));
    format!("bench route: draws at the {when}: view distance {}, the build's setting {}; the picture ends at {} m; buildings {} of {}; cars {cars}; people {people}", known(far, 3), known(set, 3), known(ends.unwrap_or(-1.0), 0), known(buildings, 0), known(room, 0))
}

/// The same, asked of the game now.
pub(super) fn draws_now(when: &str, camera: [f32; 3]) -> String {
    let ends = call(GET_FINAL_RENDERED_CAM_FAR_CLIP, &[]).map(|r| f32::from_bits(r[0] as u32));
    let shown = [Kind::Car, Kind::Person].map(|kind| {
        // (ours that wait under the ground are not there)
        let there: Vec<_> = near(kind, camera, EVERYWHERE).unwrap_or_default().into_iter().map(|id| (id, place_of(id))).filter(|(_, p)| p[2] > HIDDEN).collect();
        // (the game says so of some that are kilometres away too)
        let seen: Vec<f32> = there.iter().filter(|(id, _)| yes(IS_ENTITY_ON_SCREEN, id)).map(|(_, p)| apart(camera, *p)).filter(|&far| ends.is_none_or(|ends| far < ends)).collect();
        (there.len(), seen.len(), seen.iter().copied().fold(0.0, f32::max))
    });
    draws_line(when, draws(), ends, shown)
}

/// The game's own cars and people near a place, where the route has none of ours.
pub(super) fn others(camera: [f32; 3]) -> [usize; 2] {
    [Kind::Car, Kind::Person].map(|kind| near(kind, camera, 2.0 * NEAR).map_or(0, |all| all.len()))
}

impl std::fmt::Display for Sky {
    fn fmt(&self, out: &mut std::fmt::Formatter) -> std::fmt::Result {
        write!(out, "{:02}:{:02}, weather {} to {}, rain {:.2}, puddles {:.2}, wind {:.1}", self.hour, self.minute, self.from, self.to, self.rain, self.puddles, self.wind)
    }
}

/// The hour and the weather a route holds, looked at once a second.
pub(super) struct Still {
    hour: u32,
    weather: u32,
    first: Option<Sky>,
    pub looks: usize,
    /// At how many of them they were something else.
    pub moved: usize,
}

impl Still {
    pub fn new(hour: u32, weather: u32) -> Self {
        Still { hour, weather, first: None, looks: 0, moved: 0 }
    }

    pub fn wants(&self) -> (u32, u32) {
        (self.hour, self.weather)
    }

    pub fn look(&mut self, sky: Option<Sky>) -> Result<Sky, String> {
        self.looks += 1;
        let sky = sky.ok_or_else(|| {
            self.moved += 1;
            "this build can't say what its time and weather are"
        })?;
        let first = *self.first.get_or_insert(sky);
        if sky.is(self.hour, &first) {
            Ok(sky)
        } else {
            self.moved += 1;
            Err(format!("the time or the weather did not stay {:02}:00 and {}: {sky}", self.hour, first.to))
        }
    }
}

/// Where car `i` is made: in the sky, in layers of five by five.
fn spot(over: [f32; 3], i: usize) -> [f32; 3] {
    let at = |n: usize| 16.0 * (n % 5) as f32 - 32.0;
    [over[0] + at(i), over[1] + at(i / 5), over[2] + 8.0 * (i / 25) as f32]
}

/// Is a thing at `p` the one that was made at `sky`? It falls until it is found, and one slow frame is enough for it to fall
/// far: anywhere under its place, half the way to the next at most.
fn fell_from(sky: [f32; 3], p: [f32; 3]) -> bool {
    (p[0] - sky[0]).hypot(p[1] - sky[1]) < 8.0 && p[2] < sky[2] + 3.0
}

/// The game takes an order and drops it later without a word (its model gone by then, a limit reached). So long after it was asked
/// for, a car that is not there is loaded and asked for again. (One that comes late after all is still the one.)
const ASK_AGAIN: Duration = Duration::from_secs(10);
/// The same for a car in a later zone: at a full beach they all came, but late.
const ASK_AGAIN_CAR: Duration = Duration::from_secs(5);
/// The same for a person in a later zone, where nothing else loads: all but the lost ones came within 0.4 s, and three lost ones made the coast wait 5 s.
const ASK_AGAIN_LATER: Duration = Duration::from_secs(2);
/// Whether one ordered at `since` will not come any more. While others still come the game is at it, only slowly: on a busy PC 451
/// were ordered twice and came twice. And as long as none has come at all, little says that this one was
/// passed over. (It does happen: ten seconds of waiting there made Beer's night late, 25 December.)
fn lost(now: Instant, since: Instant, came: Option<Instant>, patience: Duration) -> bool {
    match came {
        Some(came) => now.saturating_duration_since(since.max(came)) >= patience,
        None => now.saturating_duration_since(since) >= patience.max(ASK_AGAIN_CAR),
    }
}

/// A refused one waits so long before it is asked for again, and the others have their turn.
const REFUSED: Duration = Duration::from_secs(1);
/// The most orders in one tick. Cars: all at once, for the game takes no order for one any more when a hundred made this way are
/// there, and none is there yet in the tick they are ordered in.
const ORDERS: [usize; 2] = [usize::MAX, 5];

/// Made gently, so many of the cars come one by one; the rest in one tick, before the hundred is reached that ends all orders.
const ONE_BY_ONE: usize = 90;

/// The orders of a tick for cars and for people when they are made gently: one of either when its time has come.
fn gentle(due: bool, ordered: usize) -> [usize; 2] {
    [if ordered >= ONE_BY_ONE { usize::MAX } else { usize::from(due) }, usize::from(due)]
}

enum Step {
    Load,
    /// (not before)
    Ask(Instant),
    Look(Instant),
    Here,
}

pub(super) struct Placed {
    car: Car,
    step: Step,
    id: Entity,
    /// Where in the sky it was found, until all are made; and whether it came loose there and was put back up.
    held: Option<[f32; 3]>,
    slipped: bool,
    /// Where it was put last: a parked car is put there once.
    pose: Option<([f32; 3], [f32; 3])>,
    /// A bike whose rider did not come: it stays under the ground.
    empty: bool,
    /// A person: carried along, not on foot; and which way they were told to go last (none: they stand).
    rides: bool,
    going: Option<[f32; 2]>,
    /// A person near the camera, who moves by themselves; what they are about; and how often they were put back on their way.
    alive: bool,
    about: Option<Does>,
    /// They were told to do something and never to leave it: it goes on when they are held again, and would pull them back to its place.
    busy: bool,
    /// So many frames more they are told to come out of nothing slowly.
    fade: u8,
    /// They are coming into sight.
    sight: Option<Sight>,
    /// Till then nothing is to be done about it: it stays where it is held ([`Car::still_until`]).
    rests: f32,
    /// The car that was last let loose to drive; none: it is held.
    loose: Option<Entity>,
    /// The tenth of a second it was put in place in last.
    tenth: i32,
    /// The second it was put in place in last with all the game does for that ([`Placed::put`]).
    second: i32,
    /// The ground around them is asked for.
    ground: bool,
    /// How they are led back to their way.
    led: Led,
    /// Where the game keeps it (ltl_thing_place); 0: not looked up.
    kept: usize,
    back: usize,
    /// A car that drives, not frozen as the others are ([`Placed::roll`]).
    rolls: bool,
    /// Of a car that drives; none: it has none that turn (one that flies).
    wheels: Option<wheels::Wheels>,
    /// A car's indicators as they were told last.
    signals: [bool; 2],
    /// The moment of its way it was driven to last.
    last: f32,
    /// The way a bird was told to fly last.
    wing: Option<[f32; 2]>,
    /// The quarter of a second in which their way was looked at last.
    step_told: Option<i32>,
    /// The activities of theirs that are asked for.
    loads: Vec<Load>,
    /// Where they were made at their one activity ([`Car::stays`]); none: they were not.
    point: Option<Point>,
    /// How often they were told again to do what they are about, and when it is looked at next whether they do.
    told_does: u32,
    /// How often they were put down from the air.
    put_down: u8,
    again_at: f32,
    /// Ordered once at least: it may come from then on.
    asked: bool,
    /// How often it was ordered.
    asks: u32,
    /// The game's word on its last refusal.
    refused: Option<u64>,
    /// The place last written down, in cm; none: not there.
    told: Option<[i32; 3]>,
}

/// So many frames an activity is waited for before it is asked for again.
const ASKED_IN_VAIN: u32 = 60;
/// (s) So long after they were told it is looked whether they do it, and so often they are told again.
const TOLD_AGAIN: f32 = 2.0;
const TOLD_AT_MOST: u32 = 4;
/// (s) An activity is asked for this long before it begins.
const LOADS_AHEAD: f32 = 8.0;

/// An activity the game was asked to load, given back when it goes.
struct Load {
    what: u32,
    /// The number to ask with whether it is there; 0: the game had no place for it.
    number: u64,
    /// So many frames it was not.
    vain: u32,
}

impl Load {
    fn ask(id: Entity, what: u32) -> Load {
        Load { what, number: call(REQUEST_SCENARIO_TYPE_FOR_PED, &[id[0], id[1], u64::from(what), 0, 0]).map_or(0, |r| r[0]), vain: 0 }
    }
}

/// A place for one activity in the game, for the one who is made at it, and kept while they are there.
struct Point(Entity);

/// (an id of one's own or 0 0, activity, place 2 slots, way to look, -, radius, flag) -> its id, 2 slots; (where that id stands).
const CREATE_SCENARIO_POINT_HASH: u64 = 0xBE24_A75E_6B48_BA31;
const DELETE_SCENARIO_POINT: u64 = 0xB0A5_FD7C_7E6B_7201;

impl Point {
    fn new(what: u32, p: [f32; 3]) -> Option<Point> {
        let p = v3(p[0], p[1], p[2]);
        call(CREATE_SCENARIO_POINT_HASH, &[0, 0, u64::from(what), p[0], p[1], f(0.0), 0, f(0.0), 0]).map(|r| [r[0], r[1]]).filter(|&id| id != [0, 0]).map(Point)
    }
}

/// Those whose people are gone. They go a few in a tick: about ten frames of a second each came right after 169 had gone in one.
static POINTS_TO_GO: Mutex<Vec<Entity>> = Mutex::new(Vec::new());
const POINTS_A_TICK: usize = 5;
/// More than this of a tick doesn't count as time in which the game could have made something.
const LONG_TICK: Duration = Duration::from_millis(100);

fn points_go() {
    let Ok(mut all) = POINTS_TO_GO.lock() else { return };
    let from = all.len().saturating_sub(POINTS_A_TICK);
    for id in all.drain(from..) {
        // (it wants to be told where the id stands, not the id)
        let _ = call(DELETE_SCENARIO_POINT, &[(&raw const id) as u64]);
    }
}

impl Drop for Point {
    fn drop(&mut self) {
        if let Ok(mut all) = POINTS_TO_GO.lock() {
            all.push(self.0);
        }
    }
}

impl Drop for Load {
    fn drop(&mut self) {
        if self.number != 0 {
            let _ = call(REMOVE_SCENARIO_REQUEST, &[self.number]);
        }
    }
}

impl Placed {
    /// Not there yet and not dropped either: not ordered so far, or only just.
    fn to_come(&self, now: Instant) -> bool {
        match self.step {
            Step::Look(since) => self.asks == 1 && now.duration_since(since) < WHOLE_FIRST,
            Step::Here => false,
            // (one the game refused has to wait itself, and the others don't wait for it)
            _ => self.asks == 0 && self.refused.is_none(),
        }
    }

    /// In each frame: its brake lights and indicators are on when those of the recorded car were.
    fn lamps(&mut self, t: f32) {
        let [brakes, one, other] = self.car.shows(t);
        if brakes {
            let _ = call(SET_VEHICLE_BRAKE_LIGHTS, &[self.id[0], self.id[1], 1]);
        }
        for (i, (on, side)) in [(one, 1), (other, 0)].into_iter().enumerate() {
            if self.signals[i] != on {
                self.signals[i] = on;
                let _ = call(SET_VEHICLE_INDICATOR_LIGHTS, &[self.id[0], self.id[1], side, u64::from(on)]);
            }
        }
    }

    /// After `put`, in each frame: a car that drives is loose, has its true speed (none while it `waits` for the timing), and its physics
    /// are awake.
    fn roll(&mut self, t: f32, waits: bool) {
        let (id, v) = (self.id, if waits { [0.0; 3] } else { self.car.speed(t) });
        let v = v3(v[0], v[1], v[2]);
        if self.loose.replace(id) != Some(id) {
            let _ = call(FREEZE_ENTITY_POSITION, &[id[0], id[1], 0]);
        }
        let _ = call(SET_ENTITY_VELOCITY, &[id[0], id[1], v[0], v[1]]);
        let _ = call(SET_ENTITY_DYNAMIC, &[id[0], id[1], 1]);
        let _ = call(ACTIVATE_PHYSICS, &[id[0], id[1]]);
    }

    /// 1: done; 0: it is not there; below: this game can't.
    fn put_quick(&mut self, pose: ([f32; 3], [f32; 3])) -> i32 {
        let ([x, y, z], [pitch, roll, yaw]) = pose;
        let said = unsafe { ltl_thing_place(i32::from(self.car.kind == Kind::Person), &self.id, [x, y, z, pitch, roll, yaw].as_ptr(), &mut self.kept, 0) };
        if said == 1 {
            self.pose = Some(pose);
        }
        said
    }

    fn put(&mut self, pose: ([f32; 3], [f32; 3])) {
        let (p, r) = (v3(pose.0[0], pose.0[1], pose.0[2]), v3(pose.1[0], pose.1[1], pose.1[2]));
        // (the 1: whatever a person is about goes on)
        let _ = call(SET_ENTITY_COORDS_AND_HEADING_NO_OFFSET, &[self.id[0], self.id[1], p[0], p[1], f(pose.1[2]), 1, 0, f(0.0)]);
        if self.car.kind == Kind::Car {
            let _ = call(SET_ENTITY_ROTATION, &[self.id[0], self.id[1], r[0], r[1], 2, 0]);
        }
        self.pose = Some(pose);
    }

    /// Somebody who comes up `away` metres from the camera is seen a little more with each frame, as the game's own are.
    /// Who is not in the picture is there wholly at once, as in the game (7e95b0): they are not to fade in as the camera turns to them.
    fn come_into_sight(&mut self, t: f32, away: f32, comes: bool, in_picture: bool) {
        if !comes && self.sight.is_none() {
            return;
        }
        if !in_picture {
            let _ = call(SET_ENTITY_LOD_DIST, &[self.id[0], self.id[1], DRAWN as u64]);
            self.sight = None;
            return;
        }
        let draws = Some(draws()[0]).filter(|&far| far > 0.0).unwrap_or(1.0);
        let animal = (0.01..ANIMAL_TALL).contains(&self.car.tall);
        if comes {
            self.sight = Some(Sight { first: drawn_at_first(away, draws, animal, away < CLOSE), since: t, close: away < CLOSE });
        }
        let Some(Sight { first, since, close }) = self.sight else { return };
        let (from, done) = drawn_from(first, t - since, drawn_at_first(away, draws, animal, close), away, draws);
        let _ = call(SET_ENTITY_LOD_DIST, &[self.id[0], self.id[1], from as u64]);
        if done {
            self.sight = None;
        }
    }

    /// Metres: from so far away its model is drawn, before the game's own factor.
    fn drawn_to(&self) -> f32 {
        call(GET_ENTITY_LOD_DIST, &self.id).map(|r| r[0] as i32).filter(|far| (1..5000).contains(far)).map_or(350.0, |far| far as f32)
    }

    /// A person on their own feet on the ground, or held where they are put.
    fn live(&mut self, on: bool) {
        let id = self.id;
        let _ = call(SET_ENTITY_COLLISION, &[id[0], id[1], u64::from(on), u64::from(on), 0]);
        let _ = call(FREEZE_ENTITY_POSITION, &[id[0], id[1], u64::from(!on)]);
        (self.alive, self.going, self.about, self.step_told) = (on, None, None, None);
        self.loads.clear();
        (self.told_does, self.again_at) = (0, f32::MIN);
    }

    /// A bird on the wing: it is put in place in each frame, and beats its wings because it was told to fly the way it goes.
    /// Told where to fly to; and where it is at `t`.
    fn fly(&mut self, t: f32, elsewhere: bool) -> ([f32; 3], [f32; 3]) {
        let (pose, v, id) = (self.car.at(t), self.car.speed(t), self.id);
        let way = [v[0], v[1]].map(|x| x / v[0].hypot(v[1]).max(0.1));
        if elsewhere || self.wing.is_none_or(|w| w[0] * way[0] + w[1] * way[1] < 0.7) {
            if self.wing.is_none() {
                self.live(false);
            }
            let to = v3(pose.0[0] + way[0] * 2000.0, pose.0[1] + way[1] * 2000.0, pose.0[2] + 20.0);
            let _ = call(TASK_FLY_TO_COORD, &[id[0], id[1], f(1.0), to[0], to[1], 0, 1]);
            self.wing = Some(way);
        }
        (pose.0, [0.0, 0.0, pose.1[2]])
    }

    /// Asks for the activities that this person needs from `t` on for a while, and gives back the others.
    fn load(&mut self, t: f32) {
        let id = self.id;
        let soon = self.car.does_soon(t, LOADS_AHEAD);
        self.loads.retain(|l| soon.contains(&l.what));
        for what in soon {
            if self.loads.iter().all(|l| l.what != what) {
                self.loads.push(Load::ask(id, what));
            }
        }
    }

    /// Is `what` loaded? In each frame until it is.
    fn loaded(&mut self, what: u32) -> bool {
        let Some(n) = self.loads.iter().position(|l| l.what == what) else { return false };
        if self.loads[n].number != 0 && yes(HAS_SCENARIO_TYPE_LOADED, &[self.loads[n].number]) {
            return true;
        }
        // (the game lets go of what it loaded once they are told to leave all they are about: it is asked for anew)
        self.loads[n].vain += 1;
        if self.loads[n].vain >= ASKED_IN_VAIN {
            self.loads.swap_remove(n);
        }
        false
    }

    /// Does the ground have to be asked for? For somebody who is to walk farther out, a while before they come up. (The game holds who is on
    /// ground that isn't loaded yet: six at the coast stood for 5 to 7 s where they came up at 200 m and were put back 3 to 8 m at a time.)
    fn wants_ground(&self, t: f32, camera: [f32; 3]) -> bool {
        self.car.kind == Kind::Person && self.car.whole && !self.rides && self.point.is_none() && [0.0, 1.0, 2.0, GROUND_AHEAD].iter().any(|ahead| {
            let p = self.car.at(t + ahead).0;
            by_themselves(Some(camera), p) && apart(camera, p) > GROUND && !self.car.flies(t + ahead)
        })
    }

    /// Somebody who walks beside their way is brought back to it by a little in each frame: told the same, they are up to 2 m apart in two runs.
    fn led_back(&mut self, t: f32, way: [f32; 3]) {
        let after = t - std::mem::replace(&mut self.led.at, t);
        if !self.led.walks {
            self.led.off = None;
            return;
        }
        let by = if holds(WALKERS) {
            let (by, off) = held_to(place_of(self.id), way, self.led.off, after);
            self.led.off = Some(off);
            by
        } else {
            leads(place_of(self.id), way, after)
        };
        if by != [0.0; 2] && unsafe { ltl_thing_place(1, &self.id, [by[0], by[1], 0.0, 0.0, 0.0, 0.0].as_ptr(), &mut self.kept, 2) } == 1 {
            self.led.by = [self.led.by[0] + by[0], self.led.by[1] + by[1]];
        }
    }

    /// A person who moves by themselves: at their activity, or on their way. Placed anew in each frame, the game has them at a standstill
    /// each time and they shuffle along with stiff arms, so they are told where to go and walk there. Seldom told: at the same moments
    /// in every run.
    fn live_on(&mut self, t: f32, rest: f32) {
        let pose = self.car.on_the_way(t, rest);
        self.pose = Some(pose);
        self.load(t);
        let does = self.car.doing(t);
        if let Some(d) = does {
            if self.about != does && self.loaded(d.what) {
                let (id, p) = (self.id, v3(d.at[0], d.at[1], d.at[2]));
                let _ = call(TASK_START_SCENARIO_AT_POSITION, &[id[0], id[1], u64::from(d.what), p[0], p[1], f(d.yaw), u64::from(u32::MAX), 0, 1, 0, f(0.0), 0]);
                (self.about, self.going, self.busy) = (does, None, true);
                self.again_at = t - rest + TOLD_AGAIN;
            } else if self.about == does && self.told_does < TOLD_AT_MOST && t - rest >= self.again_at {
                // (a few of those who come near the camera late do nothing when told at once)
                self.again_at = t - rest + TOLD_AGAIN;
                if yes(IS_PED_READY_TO_RENDER, &self.id) && !yes(IS_PED_USING_ANY_SCENARIO, &self.id) {
                    self.told_does += 1;
                    self.about = None;
                }
            }
            return;
        }
        if std::mem::take(&mut self.busy) {
            self.about = None;
            let _ = call(CLEAR_PED_TASKS_IMMEDIATELY, &[self.id[0], self.id[1], 0, 0]);
            self.put(pose);
        }
        self.led_back(t, pose.0);
        let step = ((t - rest) * 4.0).floor() as i32;
        if self.step_told == Some(step) {
            return;
        }
        self.step_told = Some(step);
        let mut here = place_of(self.id);
        // (who was told to walk and gets nowhere has something in the way that the game's own had not: led on, their legs go already)
        self.led = Led { walks: walks(self.led.from, here, self.led.by) || self.going.is_some(), from: here, by: [0.0; 2], at: t, off: self.led.off };
        let soon = self.car.soon(t, 1.0);
        if apart(here, pose.0) > astray((soon[0] - pose.0[0]).hypot(soon[1] - pose.0[1])) {
            self.put(pose);
            // (15 people of one night stood still till here and were put back again and again: held yet, as it looks. Let go and told anew)
            self.live(true);
            self.step_told = Some(step);
            self.back += 1;
            self.led.off = None;
            here = pose.0;
        } else if self.put_down < PUT_DOWN && here[2] - pose.0[2] > TOO_HIGH {
            self.put_down += 1;
            self.put(([here[0], here[1], pose.0[2]], pose.1));
            here[2] = pose.0[2];
        }
        if let Some(new) = gait(self.going, self.car.going(t, rest, here)) {
            told_to_go(self.id, here, new);
            self.going = new;
        }
    }
}

/// Somebody at the wheel of one of our cars that drive.
struct Driver {
    car: usize,
    seat: i32,
    model: u64,
    outfit: u32,
    id: Entity,
    /// How often the game was asked for them, and since when (seconds) it has been the last time.
    asked: u32,
    since: f32,
    /// The last order was for one in the seat already.
    in_seat: bool,
    /// How often they were put in, and when next.
    tries: u32,
    next: f32,
}

impl Driver {
    /// Not there yet, but still to come.
    fn comes(&self) -> bool {
        self.id == [0, 0] && self.asked <= DRIVER_ORDERS
    }
}

/// So often a driver is put in, twice a second.
const SEATINGS: u32 = 20;
/// The game drops an order for a driver without a word at times, as for a car: so often it is asked.
const DRIVER_ORDERS: u32 = 6;

/// (seconds) One is lost when none came for so long since they were ordered; with ten a dropped one was asked for once only before the timing.
const DRIVER_LOST: f32 = 2.0;
/// (model): one with two wheels, with an engine or without.
const BIKES: [u64; 2] = [0xDEDA_3388_8CCE_42E0, 0xD7CA_5AE9_D45F_5198];
/// The wheels of a car that drives; one that flies keeps its still.
fn turning(car: &Car) -> Option<wheels::Wheels> {
    (car.drives() && !AIRCRAFT.iter().any(|&is| yes(is, &[car.model]))).then(|| wheels::Wheels::of(&car.keys))
}

/// (s) So long after the timing began it is written down whether the wheels turn.
const WHEELS_AFTER: f32 = 0.8;
/// (s) So often the poses are written down.
const POSES_EACH: f32 = 5.0;
/// (model): one that flies.
const AIRCRAFT: [u64; 2] = [IS_THIS_MODEL_A_HELI, 0x5350_7852_9427_C5E3];
/// (entity 2 slots, on).
const SET_ENTITY_INVINCIBLE: u64 = 0x3BD9_0347_5A3C_78C9;
/// (person 2 slots, seconds f32), -1: no end. (Not SET_PED_MAX_TIME_UNDERWATER: that takes a place in the list of damage that people and
/// cars share: likely why the game closed when a car under water found none. Who is invincible has no such clock.)
const SET_PED_MAX_TIME_IN_WATER: u64 = 0xF99D_EEC2_BC37_AE96;

/// Nobody of ours dies: some did while they waited under the beach, and lay there when it was their turn to walk.
fn lives_on(id: Entity) {
    let _ = call(SET_ENTITY_INVINCIBLE, &[id[0], id[1], 1]);
    let _ = call(SET_PED_MAX_TIME_IN_WATER, &[id[0], id[1], f(-1.0)]);
}

/// (thing 2 slots): it is dead; it is on fire.
const WRECK: [u64; 2] = [0x18AF_B445_82A4_E077, 0x31DA_83C1_E428_3C8E];
/// So many of these orders are for one in the seat; the rest are put in later.
const IN_SEAT_ORDERS: u32 = 4;
/// The first place in the sky that is a driver's: above all of the route's own.
const THEIR_SKY: usize = OWN;
/// (person 2 slots, car 2 slots, seat: -1 the driver's): at once; nothing happens while the person is not wholly there yet.
const SET_PED_INTO_VEHICLE: u64 = 0x61E3_F9C2_08A4_F29D;

/// The cars whose engine should run and doesn't. The game's headlights go by the engine: a car with nobody at the wheel stayed dark.
fn engines_off(cars: &[Placed]) -> impl Iterator<Item = (usize, &Placed)> {
    cars.iter().enumerate().filter(|(_, c)| c.id != [0, 0] && c.car.runs() && !yes(GET_IS_VEHICLE_ENGINE_RUNNING, &c.id))
}

/// Those that move stay where they are from now on. Nobody puts them in place any more: helicopters fell, crashed and burned.
fn stop(cars: &mut [Placed]) {
    for c in cars.iter_mut().filter(|c| c.rolls && c.id != [0, 0]) {
        let _ = call(FREEZE_ENTITY_POSITION, &[c.id[0], c.id[1], 1]);
        c.rolls = false;
    }
}

fn engines_on(cars: &[Placed]) {
    for (_, c) in engines_off(cars) {
        let _ = call(SET_VEHICLE_ENGINE_ON, &[c.id[0], c.id[1], 1, 1, 0]);
    }
    // (their blades take a while to turn as fast as in the air)
    for c in cars.iter().filter(|c| c.id != [0, 0] && c.car.drives() && yes(IS_THIS_MODEL_A_HELI, &[c.car.model])) {
        let _ = call(SET_HELI_BLADES_FULL_SPEED, &c.id);
    }
}

/// (entity 2 slots, metres): from how far away it is drawn.
const SET_ENTITY_LOD_DIST: u64 = 0x5837_8840_A04B_F80F;
const GET_ENTITY_LOD_DIST: u64 = 0xD56B_797C_20DB_F2F3;
/// (thing 2 slots, yes/no): from now on it comes into view little by little.
const SET_ENTITY_FADE_IN: u64 = 0xBBFB_1736_56E1_9306;
/// (car 2 slots, yes/no): for this frame alone.
const SET_VEHICLE_BRAKE_LIGHTS: u64 = 0x50DA_6AD7_E069_1AF6;
/// (car 2 slots, which side, yes/no): until it is told otherwise.
const SET_VEHICLE_INDICATOR_LIGHTS: u64 = 0x1561_A233_A564_614A;
/// (helicopter 2 slots)
const SET_HELI_BLADES_FULL_SPEED: u64 = 0xEF04_CB32_67A6_0B06;

/// (m) A car that comes no nearer than this in the picture gets no driver, as in the game itself: of its own cars that drive nearly all
/// have one within 35 m of the camera, half of them to 70 m, a fifth to 100 m, and one in 25 beyond. Those that were seen are written down
/// (`seats`): this is for the few near ones where the recorder saw nobody in time.
const DRIVER_SEEN: f32 = 50.0;

/// Those who were written down for a car; else one for each car that drives and is seen from near, always the same: they look like the others who drive there, one after the other,
/// or like the route's people where none is known (these can be animals, who sit at no wheel).
/// Those of the cars that come nearest to the camera first, should the game not make them all. view: where the camera is, ten times a second.
fn drivers(cars: &[Car], view: &View) -> Vec<Driver> {
    let mut looks: Vec<(u64, u32)> = cars.iter().flat_map(|c| &c.seats).filter(|s| s.0 == -1).map(|s| (s.1, s.2)).collect();
    if looks.is_empty() {
        looks = cars.iter().filter(|c| c.kind == Kind::Person).map(|c| (c.model, c.outfit)).collect();
    }
    let mut at: Vec<_> = (0..cars.len()).filter(|&i| !cars[i].seats.is_empty() || !looks.is_empty() && cars[i].drives() && !cars[i].nobody).map(|i| (i, comes_near(&cars[i], view))).filter(|&(i, near)| !cars[i].seats.is_empty() || near < DRIVER_SEEN).collect();
    at.sort_by(|a, b| a.1.total_cmp(&b.1));
    let of = |(n, i): (usize, usize)| match &cars[i].seats[..] {
        [] => vec![(i, -1, looks[n % looks.len()].0, looks[n % looks.len()].1)],
        known => known.iter().map(|k| (i, k.0, k.1, k.2)).collect(),
    };
    at.into_iter().map(|a| a.0).enumerate().flat_map(of).map(|(car, seat, model, outfit)| Driver { car, seat, model, outfit, id: [0, 0], asked: 0, since: 0.0, in_seat: false, tries: 0, next: 0.0 }).collect()
}

/// The nearest a car comes to the camera while it looks towards it, in metres.
fn comes_near(car: &Car, view: &View) -> f32 {
    let off = |(n, c): (usize, &[f32; 4])| {
        let p = car.at(n as f32 / 10.0).0;
        if p[2] < HIDDEN {
            return f32::MAX;
        }
        let (x, y) = (p[0] - c[0], p[1] - c[1]);
        // (behind the camera: only when nothing else is left)
        x.hypot(y) + if x * c[2] + y * c[3] < 0.0 { EVERYWHERE } else { 0.0 }
    };
    view.iter().enumerate().step_by(5).map(off).fold(f32::MAX, f32::min)
}

/// Where the camera is at `t`, and the way it looks.
fn view_at(view: &View, t: f32) -> [f32; 4] {
    view.get((t.max(0.0) * 10.0) as usize).or(view.last()).copied().unwrap_or_default()
}

/// Somebody who comes into sight: from how far away they were drawn at first (m), since when, and whether they came up [`CLOSE`] by.
#[derive(Clone, Copy)]
struct Sight {
    first: f32,
    since: f32,
    close: bool,
}

/// Is a thing at `p` well out of the picture, to the side or behind the camera, and too far away for its lights and its shadow to be in it?
/// The picture is about 40 degrees wide to each side.
fn out_of_picture(v: [f32; 4], p: [f32; 3]) -> bool {
    let (to, way) = ([p[0] - v[0], p[1] - v[1]], v[2].hypot(v[3]));
    let far = to[0].hypot(to[1]);
    far > 80.0 && way > 0.01 && to[0] * v[2] + to[1] * v[3] < 0.5 * far * way
}

/// The route's own cars and people in the game.
pub(super) struct Fleet {
    cars: Vec<Placed>,
    /// The people of the zones before, who have to be gone before these are made.
    old: Vec<(Kind, Entity)>,
    /// The cars of the zones before, until these have taken their places.
    kept: Vec<Placed>,
    /// Whether there was a zone before.
    later: bool,
    /// Whether the cars that come are taken out of the game's count (NOT_COUNTED); not where it can't be done.
    uncounted: bool,
    /// The list of the game's that was full when it was looked at last (`room_now`), and when it is looked at next.
    full: [i32; 4],
    full_at: Option<Instant>,
    /// The zone's camera, to leave out what would stand in another car.
    view: View,
    /// What the game's own are taken away of before ours are made: cars, and people where the route has its own.
    ours: Vec<Kind>,
    /// How the making went: how often a car was asked for again, and how far one had fallen when it was found.
    again: usize,
    /// How often one more was there than was wanted: ordered again, and both came.
    twice: usize,
    /// How many cars came as simple ones that were to be full.
    simple: usize,
    refusals: [usize; 2],
    fell: f32,
    /// How often one that was held came loose all the same, and how far it had fallen at most.
    slipped: usize,
    slip: f32,
    /// Each car is made at a place of its own in the sky over the flight's start, where nothing is in its way, and found there.
    over: [f32; 3],
    until: Instant,
    /// The last tick in which they were made.
    tick: Instant,
    /// So many a second at most, not all at once; the moment of the next, and how many cars were ordered so far.
    gently: Option<f32>,
    /// Each person of a size of their own, the same every run.
    sized: bool,
    /// How often somebody was there, but without the part of them that keeps their height.
    early: usize,
    /// (s) What they do before the place is timed is known for so long: nobody waits for the timing. 0: not at all.
    lead: f32,
    /// Where the water is, whatever the height: who is not there at the moment waits where it is dry. None: not looked up yet.
    dry: Option<Dry>,
    /// So long an order may take before it is given again.
    patience: Duration,
    /// When one of ours came last, of each kind. (Not: anybody new. The game's own that stay are new in every tick.)
    came: [Option<Instant>; 2],
    /// And a driver, in seconds since `born`.
    driver_came: f32,
    next: Instant,
    ordered: usize,
    /// Since when the game has been asked to take its own cars away; none once they are gone, and ours are made.
    emptying: Option<Instant>,
    /// When those left are taken away next, in seconds since then: once a second, for it takes the game some ticks.
    remove_at: f32,
    /// Who was told to go, and when (`group`).
    away: Vec<(Entity, f32)>,
    /// When the engines are looked at next.
    engines_at: f32,
    /// How many of them there are, and since when so many.
    left: (usize, f32),
    /// The looks while it flew, one a second: how many there were, and what they took in all.
    looks: usize,
    looking: Duration,
    /// The game's own cars and people seen at them, and the most of each at one look.
    seen: Vec<(Kind, Entity)>,
    most: [usize; 2],
    /// The game's own that came after ours were made, and when each was taken away last (seconds since `born`).
    taken: Vec<(Kind, Entity, f32)>,
    born: Instant,
    sweeping: Duration,
    sweeps: usize,
    /// All of ours, one after the other, and to look one up.
    known: (Vec<Entity>, std::collections::HashSet<Entity>),
    drivers: Vec<Driver>,
    moving: Moving,
    /// For the cars, and for the birds on the wing.
    quick: [Quick; 2],
    /// When it is written down whether the wheels turn.
    wheels_at: Option<f32>,
    /// So many pairs of people were beside each other in the last frame.
    beside: usize,
    /// Those who were told to pass through each other.
    through: std::collections::HashSet<[Entity; 2]>,
    /// When the poses are written down next.
    poses_at: f32,
    /// Frames with the camera: whose wheels are due ([`wheels::due`]).
    frames: usize,
    /// The Lab looks where all are in every second (our own tests, to prove runs the same).
    pub looks_each: bool,
}

/// Whether a newcomer is to be taken away now: as soon as it is seen, and once more each second it is still there (the game
/// takes some ticks to do it).
fn due(taken: &mut Vec<(Kind, Entity, f32)>, kind: Kind, id: Entity, t: f32) -> bool {
    match taken.iter_mut().find(|x| (x.0, x.1) == (kind, id)) {
        Some(x) if t - x.2 < 1.0 => return false,
        Some(x) => x.2 = t,
        None => taken.push((kind, id, t)),
    }
    true
}

/// Models that are only asked for their size are waited for until so long before the time for making them is up.
const LATE: Duration = Duration::from_secs(75);

/// (model): the game may forget it.
const MODEL_NO_LONGER_NEEDED: u64 = 0xD742_B065_B526_9106;

/// A model's least and most x, y, z.
type Size = [f32; 6];

fn size(model: u64) -> Option<Size> {
    // (the game writes 16 bytes to each, at places it expects to be multiples of 16)
    #[repr(align(16))]
    struct Corner([f32; 4]);
    let (mut least, mut most) = (Corner([0.0; 4]), Corner([0.0; 4]));
    call(GET_MODEL_DIMENSIONS, &[model, (&raw mut least) as u64, (&raw mut most) as u64])?;
    let (a, b) = (least.0, most.0);
    (0..3).all(|i| a[i].is_finite() && b[i].is_finite() && b[i] - a[i] > 0.3 && b[i] - a[i] < 40.0).then_some([a[0], a[1], a[2], b[0], b[1], b[2]])
}

/// Which of the cars there are stands in for each that is wanted (no more than there are): one of its model, or else the one nearest
/// in size of those left. The same in every run, for it goes by the order of both lists alone.
fn stand_ins(want: &[(u64, Option<Size>)], have: &[(u64, Option<Size>)]) -> Vec<usize> {
    let mut free = vec![true; have.len()];
    let mut picks = vec![None; want.len()];
    for (pick, w) in picks.iter_mut().zip(want) {
        *pick = (0..have.len()).find(|&i| free[i] && have[i].0 == w.0);
        if let Some(i) = *pick {
            free[i] = false;
        }
    }
    let apart = |w: Option<Size>, h: Option<Size>| w.zip(h).map_or(f32::MAX, |(w, h)| (0..3).map(|i| ((w[i + 3] - w[i]) - (h[i + 3] - h[i])).abs()).sum());
    for (pick, w) in picks.iter_mut().zip(want).filter(|(pick, _)| pick.is_none()) {
        let i = (0..have.len()).filter(|&i| free[i]).min_by(|&a, &b| apart(w.1, have[a].1).total_cmp(&apart(w.1, have[b].1))).expect("there are enough");
        free[i] = false;
        *pick = Some(i);
    }
    picks.into_iter().flatten().collect()
}

/// Where the camera is over the ground at each tenth of a second of a zone, and which way it looks.
pub(super) type View = Vec<[f32; 4]>;

/// Do two things stand in each other? Each: where it is, which way it is turned (radians), its size. Less than a hand deep is only touching.
fn inside(a: &([f32; 3], f32, Size), b: &([f32; 3], f32, Size)) -> bool {
    const HAND: f32 = 0.1;
    if (a.0[2] + a.2[5]).min(b.0[2] + b.2[5]) - (a.0[2] + a.2[2]).max(b.0[2] + b.2[2]) < HAND {
        return false;
    }
    let corners = |(p, yaw, s): &([f32; 3], f32, Size)| {
        let (sin, cos) = yaw.sin_cos();
        [(0, 1), (3, 1), (3, 4), (0, 4)].map(|(x, y)| [p[0] + s[x] * cos - s[y] * sin, p[1] + s[x] * sin + s[y] * cos])
    };
    let (p, q) = (corners(a), corners(b));
    // (two boxes are apart when they are apart along a side of one of them)
    [a.1, a.1 + std::f32::consts::FRAC_PI_2, b.1, b.1 + std::f32::consts::FRAC_PI_2].iter().all(|way| {
        let (sin, cos) = way.sin_cos();
        let along = |c: &[[f32; 2]; 4]| c.iter().map(|c| c[0] * cos + c[1] * sin).fold((f32::MAX, f32::MIN), |(least, most), d| (least.min(d), most.max(d)));
        let (p, q) = (along(&p), along(&q));
        p.1.min(q.1) - p.0.max(q.0) > HAND
    })
}

/// Which cars are left out: a stand-in (true) that would stand in another car at any moment in front of the camera. Of two stand-ins the
/// later. Two of the recording's own models stay as they were recorded: a lorry and what it carries.
fn left_out(cars: &[(&Car, bool, Option<Size>)], view: &View) -> Vec<usize> {
    // (behind the camera the recording's cars end on one another; so far behind it none is seen)
    const BEHIND: f32 = -20.0;
    let seen = |car: &Car, size: Size, n: usize, v: &[f32; 4]| {
        let (p, r) = car.at(n as f32 / 10.0);
        (p[2] > HIDDEN && (p[0] - v[0]) * v[2] + (p[1] - v[1]) * v[3] > BEHIND).then_some((p, r[2], size))
    };
    let paths: Vec<Vec<_>> = cars.iter().map(|&(car, _, size)| size.map_or(Vec::new(), |size| view.iter().enumerate().map(|(n, v)| seen(car, size, n, v)).collect())).collect();
    let mut out = Vec::new();
    for b in 0..cars.len() {
        for a in 0..b {
            if (cars[a].1 || cars[b].1) && !out.contains(&a) && !out.contains(&b) && paths[a].iter().zip(&paths[b]).any(|x| matches!(x, (Some(a), Some(b)) if inside(a, b))) {
                out.push(if cars[b].1 { b } else { a });
            }
        }
    }
    out
}

/// The models of the route's cars and people asked for while the game still loads: so many less to wait for once the world is shown.
/// Nothing is made before that: the game crashed when its people were cleared while it loaded, for the player was gone.
pub(super) fn models(cars: &[Car]) {
    for c in cars {
        let _ = call(REQUEST_MODEL, &[c.model, 0]);
    }
}

/// How many cars and people of ours, drivers among them, there can be: without the game's simple kind its lists are full at about 190
/// and 150. And a script owns each of our people (without an owner they do nothing and can't be deleted): the game stops when one of
/// its lists of what is owned is full, and of cars at 550. known: what ltl_simple says; parts: what ltl_parts says; ours: so many cars and people of ours are owned now.
fn most(known: i32, parts: Option<[i32; 15]>, ours: [i32; 2]) -> [usize; 2] {
    let room = |lists: &[usize], ours: i32| parts.iter().flat_map(|p| lists.iter().map(|&n| (p[n], p[n + 1]))).filter(|&(taken, size)| 0 < size && size < 1 << 17 && (0..=size).contains(&taken)).map(|(taken, size)| size - (taken - ours).max(0) - 20).min();
    let owned = room(&[2, 5, 7], ours[1]).unwrap_or(380).clamp(0, PEOPLE_AT_ONCE);
    let cars = room(&[9], ours[0]).unwrap_or(500).clamp(0, OWN as i32);
    [if known & 4 == 0 { 180 } else { cars as usize }, if known & 1 == 0 { 140 } else { owned as usize }]
}

/// So many people of ours the game has room for in all: about 600, less some for its own.
const PEOPLE_AT_ONCE: i32 = 560;

/// The driver sits in the car, by the person's own word or by the car's: far away a person has no such part, and says no.
fn sits(d: &Driver, car: Entity) -> bool {
    there(d.id) && (yes(IS_PED_IN_ANY_VEHICLE, &[d.id[0], d.id[1], 0]) || in_seat(d, car) == Some(d.id))
}

fn in_seat(d: &Driver, car: Entity) -> Option<Entity> {
    if !there(car) {
        return None;
    }
    call(GET_PED_IN_VEHICLE_SEAT, &[car[0], car[1], u64::from(d.seat as u32)]).map(|r| [r[0], r[1]]).filter(|&who| who != [0, 0])
}

impl Fleet {
    pub fn new(cars: &[Car], old: Vec<(Kind, Entity)>, kept: Vec<Placed>, view: View, gently: Option<f32>, sized: bool, start: [f32; 3], now: Instant) -> Self {
        let ours = [Kind::Car, Kind::Person].into_iter().filter(|&k| k == Kind::Car || cars.is_empty() || cars.iter().any(|c| c.kind == k)).collect();
        let longer = gently.map_or(Duration::ZERO, |n| Duration::from_secs_f32(cars.len() as f32 / n));
        let owned = [Kind::Car, Kind::Person].map(|k| (old.iter().filter(|(kind, id)| *kind == k && there(*id)).count() + kept.iter().filter(|c| c.car.kind == k && there(c.id)).count()) as i32);
        let most = most(unsafe { ltl_simple(0) }, parts(), owned);
        // (every car of a route comes after this)
        let cured = unsafe { ltl_part_six() };
        if cured != 4 {
            log(&format!("bench route: {cured} of the 4 places where the game uses a part without looking for it are known, nothing was changed at the others"));
        }
        let of = |kind: Kind| cars.iter().filter(move |c| c.kind == kind);
        let drive: Vec<Car> = of(Kind::Car).take(most[0]).cloned().collect();
        let wanted = of(Kind::Car).count();
        if wanted > drive.len() {
            log(&format!("bench route: {} of {wanted} cars are left out: this game's lists have no room for more", wanted - drive.len()));
        }
        // (with the people: a car nobody was written down for gets one who looks like them)
        let whole: Vec<Car> = drive.iter().cloned().chain(of(Kind::Person).cloned()).collect();
        let (walk, seats) = (of(Kind::Person).count(), drivers(&whole, &view).len());
        let room = most[1].saturating_sub(seats);
        if walk > room {
            log(&format!("bench route: {} of {walk} people are left out: with {seats} in the cars there is no room for more", walk - room));
        }
        // (a route has its cars first)
        let cars: Vec<Car> = drive.into_iter().chain(of(Kind::Person).take(room).cloned()).collect();
        let drivers = drivers(&cars, &view);
        let cars: Vec<Placed> = cars.iter().map(|c| Placed { car: c.clone(), step: Step::Load, id: [0, 0], held: None, slipped: false, pose: None, empty: false, rides: c.rides(), rolls: c.drives(), wheels: turning(c), signals: [false; 2], last: 0.0, going: None, alive: false, about: None, busy: false, fade: 0, sight: None, rests: f32::MIN, loose: None, tenth: i32::MIN, second: i32::MIN, ground: false, led: Led::default(), kept: 0, back: 0, wing: None, step_told: None, loads: Vec::new(), point: None, told_does: 0, put_down: 0, again_at: 0.0, asked: false, asks: 0, refused: None, told: None }).collect();
        let later = !old.is_empty() || !kept.is_empty();
        let patience = if later { ASK_AGAIN_LATER } else { ASK_AGAIN };
        let lead = cars.iter().filter_map(|c| c.car.keys.first()).fold(0.0, |lead: f32, k| lead.max(-k[0]));
        Fleet { lead, dry: None, later, patience, came: [None; 2], uncounted: true, full: [0; 4], full_at: None, cars, old, kept, view, ours, again: 0, twice: 0, simple: 0, refusals: [0; 2], fell: 0.0, early: 0, slipped: 0, slip: 0.0, over: [start[0], start[1], start[2] + 120.0], until: now + Duration::from_secs(90) + longer, tick: now, gently, sized, next: now, ordered: 0, emptying: Some(now), remove_at: 0.0, away: Vec::new(), engines_at: 0.0, left: (usize::MAX, 0.0), looks: 0, looking: Duration::ZERO, seen: Vec::new(), most: [0; 2], taken: Vec::new(), born: now, sweeping: Duration::ZERO, sweeps: 0, known: Default::default(), drivers, driver_came: 0.0, moving: Moving::default(), quick: Default::default(), wheels_at: None, poses_at: f32::MIN, beside: 0, through: Default::default(), frames: 0, looks_each: false }
    }

    /// Ours that fly: how many the game calls dead or burning, or that are gone, and how many fell while the picture was black.
    pub fn in_the_air(&self) -> String {
        let ours: Vec<_> = self.cars.iter().enumerate().filter(|(_, c)| c.car.kind == Kind::Car && AIRCRAFT.iter().any(|&is| yes(is, &[c.car.model]))).collect();
        let lost: Vec<String> = ours.iter().filter(|(_, c)| !there(c.id) || WRECK.iter().any(|&is| yes(is, &c.id))).map(|(i, _)| format!("car {}", i + 1)).collect();
        format!("{} aircraft of ours, {} dead, burning or gone{}{}; {} fell while they were made", ours.len(), lost.len(), if lost.is_empty() { "" } else { ": " }, lost.join(", "), ours.iter().filter(|(_, c)| c.slipped).count()) + &self.dead()
    }

    /// Who of our people died, as somebody who drowns does.
    fn dead(&self) -> String {
        let dead: Vec<String> = self.cars.iter().enumerate().filter(|(_, c)| c.car.kind == Kind::Person && there(c.id) && yes(WRECK[0], &c.id)).map(|(i, _)| (i + 1).to_string()).collect();
        format!("; {} of our people are dead{}{}", dead.len(), if dead.is_empty() { "" } else { ": " }, dead.join(", "))
    }

    /// The last timing is over, and the game runs on until it is closed.
    pub fn halt(&mut self) {
        stop(&mut self.cars);
    }

    /// For others to come: its people, taken away, and its cars, which the next ones use again. `new` is told both.
    /// In a game whose books are not known the cars can't go: the next ones use them again.
    pub fn leave(self) -> (Vec<(Kind, Entity)>, Vec<Placed>) {
        let (mut kept, people): (Vec<_>, Vec<_>) = self.cars.into_iter().filter(|c| there(c.id)).partition(|c| c.car.kind == Kind::Car);
        // (nobody puts them in place until the next ones are all there)
        stop(&mut kept);
        let old: Vec<_> = people.iter().map(|c| (c.car.kind, c.id)).collect();
        let old: Vec<_> = old.into_iter().chain(self.drivers.iter().filter(|d| there(d.id)).map(|d| (Kind::Person, d.id))).collect();
        let ids: Vec<Entity> = kept.iter().map(|c| c.id).collect();
        let old = if put_down(&ids, MAY_GO) {
            kept.clear();
            old.into_iter().chain(ids.into_iter().map(|id| (Kind::Car, id))).collect()
        } else {
            old
        };
        // (the cars follow when the people are gone, `Fleet::make`: one that is to be deleted needs a place among the 400 too)
        old.iter().filter(|x| x.0 == Kind::Person).for_each(|&(kind, id)| remove(kind, id));
        (old, kept)
    }

    /// How many cars and people there are once all are made.
    pub fn many(&self) -> usize {
        let cars = self.cars.iter().filter(|c| c.car.kind == Kind::Car).count();
        self.cars.len() - cars + cars.max(self.kept.len())
    }

    /// The kept cars take the places of the route's, each at the height its own wheels need; the others stay where they are, and so do
    /// those that would stand in another one.
    /// False: a model whose size has to be known still loads.
    fn take_over(&mut self, late: bool) -> Result<bool, String> {
        let mine: Vec<usize> = (0..self.cars.len()).filter(|&i| self.cars[i].car.kind == Kind::Car).collect();
        if mine.len() > self.kept.len() {
            return Err(format!("{} cars are needed and only {} are there", mine.len(), self.kept.len()));
        }
        let mut loads = false;
        for &i in &mine {
            let model = self.cars[i].car.model;
            let _ = call(REQUEST_MODEL, &[model, 0]);
            loads |= !yes(HAS_MODEL_LOADED, &[model]);
        }
        if loads && !late {
            return Ok(false);
        }
        let sizes = |model| (model, size(model));
        let want: Vec<_> = mine.iter().map(|&i| sizes(self.cars[i].car.model)).collect();
        let have: Vec<_> = self.kept.iter().map(|c| sizes(c.car.model)).collect();
        let picks = stand_ins(&want, &have);
        let mut kept: Vec<_> = std::mem::take(&mut self.kept).into_iter().map(Some).collect();
        let (mut others, mut unknown, mut most) = (0, 0, 0.0f32);
        let mut before = Vec::new();
        for ((&i, &pick), want) in mine.iter().zip(&picks).zip(&want) {
            let (c, old) = (&mut self.cars[i], kept[pick].take().expect("each is picked once"));
            if have[pick].0 != want.0 {
                others += 1;
                let up = want.1.zip(have[pick].1).map(|(w, h)| w[2] - h[2]);
                unknown += usize::from(up.is_none());
                most = most.max(up.map_or(0.0, f32::abs));
                c.car.keys.iter_mut().for_each(|k| k[3] += up.unwrap_or(0.0));
                let _ = call(MODEL_NO_LONGER_NEEDED, &[want.0]);
            }
            (c.id, c.step, c.car.model) = (old.id, Step::Here, old.car.model);
            before.push(old);
        }
        let now: Vec<_> = mine.iter().zip(&picks).zip(&want).map(|((&i, &pick), want)| (&self.cars[i].car, have[pick].0 != want.0, have[pick].1)).collect();
        let mut out = left_out(&now, &self.view);
        out.sort_unstable();
        log(&format!("bench route: {} cars are used again, {others} of them for one of another model ({unknown} of a size that is not known), put higher or lower by {most:.2} m at most", mine.len()));
        let long = |s: Option<Size>| s.map_or(0.0, |s| s[4] - s[1]);
        let told: Vec<_> = out.iter().map(|&n| format!("{} ({:.1} m for {:.1} m)", n + 1, long(have[picks[n]].1), long(want[n].1))).collect();
        log(&format!("bench route: {} of them would stand in another car and are left out: {}", out.len(), if told.is_empty() { String::from("none") } else { told.join(", ") }));
        self.drivers.retain(|d| !out.iter().any(|&n| mine[n] == d.car));
        let stays = |mut c: Placed| {
            if let Some((p, r)) = c.pose {
                c.car.keys = vec![[0.0, p[0], p[1], p[2], r[0], r[1], r[2]]];
            }
            c
        };
        for (n, old) in before.into_iter().enumerate().filter(|(n, _)| out.contains(n)) {
            self.cars[mine[n]] = stays(old);
        }
        self.cars.extend(kept.into_iter().flatten().map(stays));
        Ok(true)
    }

    /// While people are missing, twice a second: a list of the game's that is full now, or no longer, is told. Orders wait then without a word.
    fn told_full(&mut self, now: Instant) {
        if self.full_at.is_some_and(|at| now < at) {
            return;
        }
        self.full_at = Some(now + Duration::from_millis(500));
        let full = KINDS.map(|(_, kind)| unsafe { ltl_room(kind) });
        if full != self.full {
            self.full = full;
            let people = near(Kind::Person, self.over, EVERYWHERE).map_or(0, |p| p.len());
            log(&format!("bench route: {people} people are there; {}", room_now()));
        }
    }

    /// Whether ours are being made now: the game's own are gone, and not all of ours are there. (Not: not all are asked for. The game made
    /// 47 of 81 drivers, for the others were still in its queue when its maker was stopped.)
    pub fn making(&self) -> bool {
        self.emptying.is_none() && (self.cars.iter().any(|c| !matches!(c.step, Step::Here)) || self.drivers.iter().any(Driver::comes))
    }

    /// Whether a driver is still to come.
    pub fn drivers_to_come(&self) -> bool {
        self.drivers.iter().any(Driver::comes)
    }

    /// A tick of making them: true when all are there and stand at their first places.
    pub fn make(&mut self, now: Instant) -> Result<bool, String> {
        // (a game that hangs makes nothing: ten seconds in ten frames and all were ordered twice)
        let hung = now.saturating_duration_since(self.tick).saturating_sub(LONG_TICK);
        self.tick = now;
        self.until += hung;
        for c in &mut self.cars {
            if let Step::Look(since) = &mut c.step {
                *since += hung;
            }
        }
        self.came.iter_mut().flatten().for_each(|came| *came += hung);
        points_go();
        let points = now.elapsed();
        let made = self.make_some(now);
        if hung > LONG_TICK || now.elapsed() > LONG_TICK {
            log(&format!("bench route: a long tick, {:.0} ms since the one before; ours in this one: {:.0} ms, {:.0} of them for {} places left to go", (hung + LONG_TICK).as_secs_f32() * 1000.0, now.elapsed().as_secs_f32() * 1000.0, points.as_secs_f32() * 1000.0, POINTS_TO_GO.lock().map_or(0, |all| all.len())));
        }
        made
    }

    /// Those that are there already stay up until all are. They are held as they are found, but three helicopters came loose of that two
    /// seconds later, all at once, fell on the beach and exploded. So they are held anew in each tick, and one that slipped goes back up.
    fn hold_up(&mut self) {
        for c in self.cars.iter_mut().filter(|c| c.id != [0, 0]) {
            let (Some(at), id) = (c.held, c.id) else { continue };
            let low = at[2] - place_of(id)[2];
            if low > 1.0 {
                c.slipped = true;
                (self.slipped, self.slip) = (self.slipped + 1, self.slip.max(low));
                let p = v3(at[0], at[1], at[2]);
                let _ = call(SET_ENTITY_VELOCITY, &[id[0], id[1], f(0.0), f(0.0)]);
                let _ = call(SET_ENTITY_COORDS_AND_HEADING_NO_OFFSET, &[id[0], id[1], p[0], p[1], f(0.0), 1, 0, f(0.0)]);
            }
            let _ = call(FREEZE_ENTITY_POSITION, &[id[0], id[1], 1]);
            c.loose = None;
        }
    }

    fn make_some(&mut self, now: Instant) -> Result<bool, String> {
        if let Some(since) = self.emptying {
            let t = now.duration_since(since).as_secs_f32();
            let mut left = Vec::new();
            for &kind in &self.ours {
                left.extend(near(kind, self.over, EVERYWHERE)?.into_iter().filter(|id| self.kept.iter().all(|c| c.id != *id)).map(|id| (kind, id)));
            }
            // (people of ours, where these have none)
            left.extend(self.old.iter().filter(|x| !self.ours.contains(&x.0) && there(x.1)));
            // (those the game never lets go are not waited for; those of the zone before have to go)
            if left.len() != self.left.0 || self.old.iter().any(|x| there(x.1)) {
                self.left = (left.len(), t);
            }
            let later = self.later && !self.old.iter().any(|x| there(x.1));
            match emptying(left.len(), t, self.left.1, later) {
                Empty::Wait => {}
                Empty::Remove if t < self.remove_at => {}
                Empty::Remove => {
                    let people = self.old.iter().any(|x| x.0 == Kind::Person && there(x.1));
                    self.remove_at = t + 0.1;
                    // (their people go first, and a helicopter without its pilot falls and burns on the beach)
                    for (_, id) in left.iter().filter(|x| x.0 == Kind::Car) {
                        let _ = call(FREEZE_ENTITY_POSITION, &[id[0], id[1], 1]);
                    }
                    group(&left, people, &mut self.away, t).into_iter().for_each(|(kind, id)| remove(kind, id));
                }
                Empty::Done => {
                    let stay = self.old.iter().filter(|x| there(x.1)).count();
                    if stay > 0 {
                        return Err(format!("{stay} cars and people of the zones before it are still there after {t:.0} s"));
                    }
                    log(&format!("bench route: {} of the game's cars and people left after {t:.1} s; room for {} more people", left.len(), room()));
                    self.emptying = None;
                    Moving::look();
                    if !self.later {
                        log(if wheels::known() { "bench route: the wheels of our cars turn (version 1)" } else { "bench route: the wheels of our cars can't be turned: this game's way to them is not known" });
                    }
                }
            }
            return Ok(false);
        }
        if !self.kept.is_empty() && !self.take_over(now + LATE >= self.until)? {
            return Ok(false);
        }
        self.told_full(now);
        self.hold_up();
        let mut new = Vec::new();
        if self.cars.iter().any(|c| c.asked && !matches!(c.step, Step::Here)) {
            for &kind in &self.ours {
                for id in near(kind, self.over, EVERYWHERE)? {
                    if self.cars.iter().all(|c| c.id != id)
                        && let (Some(model), Some(p)) = (model_of(id), call(GET_ENTITY_COORDS, &[id[0], id[1], 1]).map(vec))
                    {
                        new.push((kind, id, model, p));
                    }
                }
            }
        }
        // (apart: refused cars must not keep the people from their turn)
        let mut orders = if self.gently.is_some() { gentle(now >= self.next, self.ordered) } else { ORDERS };
        if self.cars.iter().any(|c| c.car.kind == Kind::Car && matches!(c.step, Step::Load)) {
            orders[Kind::Car as usize] = 0;
        }
        // (the game has 150 places for people of the full kind, and gives those that are left to others: the full ones are made first)
        // (one the game dropped is not waited for: a few places are left over)
        let whole_first = self.cars.iter().any(|c| c.car.whole && c.to_come(now));
        let (mut taken, mut found, mut dropped) = (0, Vec::new(), Vec::new());
        let mut seats: Vec<usize> = self.drivers.iter().map(|d| d.car).collect();
        seats.dedup();
        // (only a full one can be opened)
        seats.splice(0..0, (0..self.cars.len()).filter(|&i| !self.cars[i].car.fine.open.is_empty()));
        seats.truncate(FULL_CARS);
        // (the last three of a hundred with a seat were dropped each time they were ordered among 400 others, and then came without a seat)
        let seats_first = seats.iter().any(|&i| self.cars[i].to_come(now));
        let mut places = parts().map_or(FULL_CARS as i32, |p| p[12] - p[11] - SPARE);
        for (i, c) in self.cars.iter_mut().enumerate() {
            let sky = spot(self.over, i);
            let (kind, model) = (c.car.kind, c.car.model);
            let come = if c.asked && !matches!(c.step, Step::Here) { new.iter().position(|&(k, _, m, p)| k == kind && m == model && fell_from(sky, p)) } else { None };
            // (the game closes when one gets a size who is not wholly there yet: they are taken in a later tick)
            let come = come.filter(|&n| {
                let early = kind == Kind::Person && self.sized && unsafe { ltl_person_has_height(&new[n].1) } == 0 && yes(IS_PED_HUMAN, &new[n].1);
                self.early += usize::from(early);
                !early
            });
            if let Some(n) = come {
                let (_, id, _, p) = new.swap_remove(n);
                // (somebody is to sit in it, and it came as a simple one: another in its place)
                if kind == Kind::Car && c.asks < FULL_ORDERS && seats.contains(&i) && made_as(id).is_some_and(|m| m[0] == SIMPLE_CAR) {
                    put_down(&[id], MAY_GO);
                    remove(kind, id);
                    self.simple += 1;
                    c.step = Step::Load;
                    continue;
                }
                self.fell = self.fell.max(sky[2] - p[2]);
                c.id = id;
                c.held = Some(p);
                self.came[kind as usize] = Some(now);
                if kind == Kind::Car {
                    found.push(id);
                }
                c.loaded(0);
                let _ = call(SET_ENTITY_AS_MISSION_ENTITY, &[id[0], id[1], 1, 1]);
                let _ = call(FREEZE_ENTITY_POSITION, &[id[0], id[1], 1]);
                let _ = call(SET_ENTITY_COLLISION, &[id[0], id[1], 0, 0, 0]);
                if kind == Kind::Person {
                    lives_on(id);
                    let _ = call(SET_BLOCKING_OF_NON_TEMPORARY_EVENTS, &[id[0], id[1], 1]);
                    // (a bird made as tall as a person of its number was twice its size)
                    if self.sized && yes(IS_PED_HUMAN, &id) {
                        let tall = || call(GET_PED_HEIGHT, &id).map_or(0.0, |r| f32::from_bits(r[0] as u32));
                        let own = tall();
                        log(&match sized(i, c.car.tall, |n| yes(SET_PED_SIZE, &[id[0], id[1], n]).then(tall)) {
                            Some((n, now)) => format!("bench route: person {}: size {n}, {now:.3} m (the game's: {own:.3} m)", i + 1),
                            None => format!("bench route: person {}: no size of ours, {own:.3} m", i + 1),
                        });
                    }
                }
                if let Some(dirt) = c.car.fine.dirt {
                    let _ = call(SET_VEHICLE_DIRT_LEVEL, &[id[0], id[1], f(dirt)]);
                }
                if let Some(wet) = c.car.fine.wet.filter(|_| yes(IS_PED_READY_TO_RENDER, &id)) {
                    let _ = call(SET_PED_WETNESS, &[id[0], id[1], f(wet)]);
                }
                if c.car.fine.siren {
                    let _ = call(SET_VEHICLE_SIREN, &[id[0], id[1], 1]);
                }
                if !c.car.fine.open.is_empty() {
                    let full = made_as(id).is_some_and(|m| m[0] != SIMPLE_CAR);
                    if full {
                        for &n in &c.car.fine.open {
                            if n == ROOF && unsafe { ltl_vehicle_has_roof(&id) } != 1 {
                                log(&format!("bench route: car {}: it has no part for its roof", i + 1));
                                continue;
                            }
                            let _ = if n == ROOF { call(LOWER_CONVERTIBLE_ROOF, &[id[0], id[1], 1]) } else { call(SET_VEHICLE_DOOR_OPEN, &[id[0], id[1], u64::from(n), 0, 1]) };
                        }
                    }
                    log(&format!("bench route: car {}: {}{:?} (roof: {ROOF})", i + 1, if full { "opened " } else { "came as a simple one, not opened " }, c.car.fine.open));
                }
                c.step = Step::Here;
                continue;
            }
            match c.step {
                Step::Load => {
                    let _ = call(REQUEST_MODEL, &[model, 0]);
                    if yes(HAS_MODEL_LOADED, &[model]) {
                        c.step = Step::Ask(now);
                    }
                }
                Step::Ask(from) if orders[kind as usize] == 0 || now < from => {}
                Step::Ask(_) if whole_first && kind == Kind::Person && !c.car.whole => {}
                Step::Ask(_) if seats_first && kind == Kind::Car && !seats.contains(&i) => {}
                Step::Ask(_) => {
                    orders[kind as usize] -= 1;
                    if let Some(n) = self.gently {
                        self.next = now + Duration::from_secs_f32(1.0 / n);
                    }
                    let p = v3(sky[0], sky[1], sky[2]);
                    let full = c.asks < FULL_ORDERS && places > 0 && seats.contains(&i);
                    places -= i32::from(full);
                    // (a look the game refused once is left out)
                    let mut look = [0u32; LOOK];
                    let known = c.car.look.len() >= 3 && c.refused.is_none();
                    look.iter_mut().zip(&c.car.look).for_each(|(to, from)| *to = *from);
                    let made = match kind {
                        Kind::Car if known => order(CREATE_VEHICLE, &[model, p[0], p[1], f(0.0), u64::from(look[1]), look.as_ptr() as u64], full),
                        Kind::Car => order(CREATE_VEHICLE, &[model, p[0], p[1], f(0.0), i as u64], full),
                        Kind::Person if c.car.stays => {
                            let what = c.car.does.iter().map(|d| d.what).find(|&what| what != 0).unwrap_or(0);
                            c.point = Point::new(what, sky).filter(|point| unsafe { ltl_person_at(what, u32::from(own_number(i)), &point.0) } == 1);
                            let made = order(CREATE_PED, &[model, p[0], p[1], f(0.0), u64::from(c.car.outfit)], false);
                            if c.point.is_some() && unsafe { ltl_person_at_done() } != 1 {
                                c.point = None;
                            }
                            made
                        }
                        Kind::Person => order(CREATE_PED, &[model, p[0], p[1], f(0.0), u64::from(c.car.outfit)], c.car.whole && c.asks < FULL_ORDERS),
                    };
                    match made.map(|r| (r[0] as i32, r[1])) {
                        Some((1, word)) => {
                            if c.car.outfit != 0 && word != 1 {
                                log(&format!("bench route: person {}: model {model} has no outfit {}, so the game picks one", i + 1, c.car.outfit));
                            }
                            (c.step, c.asked, c.asks) = (Step::Look(now), true, c.asks + 1);
                            taken += usize::from(kind == Kind::Car);
                        }
                        // (its list is full: the next tick)
                        Some((0, _)) => orders[kind as usize] = 0,
                        // (it has too many at the moment, or can't make this one: tried until the time is up)
                        Some((_, why)) => {
                            self.refusals[kind as usize] += 1;
                            c.refused = Some(why);
                            c.step = Step::Ask(now + REFUSED);
                        }
                        None => return Err(format!("this build has no way to make a {}", kind.word())),
                    }
                }
                Step::Look(since) => {
                    let patience = if kind == Kind::Car { self.patience.max(ASK_AGAIN_CAR) } else { self.patience };
                    if lost(now, since, self.came[kind as usize], patience * c.asks.min(2)) {
                        self.again += 1;
                        c.step = Step::Load;
                        dropped.push((i, c.asks, kind == Kind::Car && seats.contains(&i)));
                    }
                }
                Step::Here => {}
            }
        }
        if !dropped.is_empty() {
            // (by the kind the game counts them as: scripts get no more than a hundred of 7)
            let mut kinds = std::collections::BTreeMap::new();
            for id in near(Kind::Car, self.over, EVERYWHERE)? {
                *kinds.entry(call(GET_ENTITY_POPULATION_TYPE, &id).map_or(-1, |r| r[0] as i32)).or_insert(0) += 1;
            }
            log(&format!("bench route: {} did not come; {places} places for full cars are left; the cars that are there by kind: {kinds:?}", dropped.len()));
        }
        for (i, asks, seat) in dropped {
            let c = &self.cars[i].car;
            log(&format!("bench route: {} {} did not come and is asked for again: model {}, ordered {asks} times{}; {}", c.kind.word(), i + 1, c.model, if !seat { "" } else if asks <= FULL_ORDERS { ", the last time of the full kind" } else { ", the last time of the simple kind" }, room_now()));
        }
        // (one that was ordered twice and came twice: the second takes the place of somebody else)
        let extra: Vec<(Kind, Entity)> = new.iter().filter(|&&(kind, _, model, p)| {
            self.cars.iter().enumerate().any(|(i, c)| c.asks > 1 && matches!(c.step, Step::Here) && c.car.kind == kind && c.car.model == model && fell_from(spot(self.over, i), p))
        }).map(|x| (x.0, x.1)).collect();
        let extra = group(&extra, false, &mut self.away, now.duration_since(self.born).as_secs_f32());
        let cars: Vec<Entity> = extra.iter().filter(|x| x.0 == Kind::Car).map(|x| x.1).collect();
        put_down(&cars, MAY_GO);
        self.twice += extra.len();
        extra.into_iter().for_each(|(kind, id)| remove(kind, id));
        if self.uncounted && !put_down(&found, NOT_COUNTED) {
            self.uncounted = false;
            log("bench route: the cars stay in the game's count of a hundred: this game's way to change that is not known");
        }
        self.ordered += taken;
        if taken > usize::from(self.gently.is_some()) {
            log(&format!("bench route: {taken} cars ordered in this tick"));
        }
        let waiting = |want: fn(&Step) -> bool| self.cars.iter().filter(|c| want(&c.step)).count();
        let (load, ask, look) = (waiting(|s| matches!(s, Step::Load)), waiting(|s| matches!(s, Step::Ask(_))), waiting(|s| matches!(s, Step::Look(_))));
        let how = format!("{} were asked for again and {} came twice, {} cars came simple that were to be full, {} orders for cars and {} for people were refused, the furthest had fallen {:.0} m when it was found", self.again, self.twice, self.simple, self.refusals[0], self.refusals[1], self.fell);
        let mut gone = 0;
        if load + ask + look == 0 || now >= self.until {
            for (i, c) in self.cars.iter_mut().enumerate().filter(|(_, c)| matches!(c.step, Step::Here) && !there(c.id)) {
                log(&format!("bench route: {} {} was made and is gone again", c.car.kind.word(), i + 1));
                (c.id, c.step) = ([0, 0], Step::Load);
                gone += 1;
            }
        }
        if gone > 0 && now < self.until {
            self.again += gone;
            return Ok(false);
        }
        if load + ask + look + gone == 0 {
            log(&format!("bench route: {} made; {how}; {}", self.cars.len(), room_now()));
            if self.early > 0 {
                log(&format!("bench route: {} times somebody was not wholly there yet and was left for the next tick", self.early));
            }
            log(&format!("bench route: held in the sky until now: {} times one had come loose and was put back, from {:.1} m at most", self.slipped, self.slip));
            self.cars.iter_mut().for_each(|c| c.held = None);
            // (does each car look as the one in the recording?)
            let asked: Vec<_> = self.cars.iter().enumerate().filter(|(_, c)| c.car.look.len() >= 3).collect();
            let other: Vec<String> = asked.iter().map(|(i, c)| (i, c, look_of(c.id))).filter(|(_, c, look)| *look != c.car.look).map(|(i, c, look)| format!("car {} {look:?} for {:?}", i + 1, c.car.look)).collect();
            log(&format!("bench route: {} of {} cars look as recorded{}", asked.len() - other.len(), asked.len(), other.iter().take(20).fold(String::new(), |all, one| all + "; " + one)));
            if self.sized {
                self.number();
            }
            self.drive(0.0, None, 0.0);
            return Ok(true);
        }
        if now >= self.until {
            for (i, c) in self.cars.iter().enumerate().filter(|(_, c)| !matches!(c.step, Step::Here)) {
                let sky = spot(self.over, i);
                let loaded = yes(HAS_MODEL_LOADED, &[c.car.model]);
                log(&format!("bench route: missing: {} {}, model {} (loaded: {loaded}, refused last with: {:?}), its place {:.0} {:.0} {:.0}", c.car.kind.word(), i + 1, c.car.model, c.refused, sky[0], sky[1], sky[2]));
            }
            for (kind, _, model, p) in &new {
                log(&format!("bench route: there, but not one of ours: a {}, model {model}, at {:.0} {:.0} {:.0}", kind.word(), p[0], p[1], p[2]));
            }
            self.drive(0.0, None, 0.0);
            return Err(format!("of {} cars and people {load} did not load, {ask} were not made, {look} were not found, {gone} are gone again; {how}; {}", self.cars.len(), room_now()));
        }
        if self.gently.is_some() {
            // (each to its place on the road as it comes, or they would all appear there in one moment)
            self.drive(0.0, None, 0.0);
        }
        Ok(false)
    }

    /// Each with a number of chance of its own, the same every run, in place of the one the game drew.
    fn number(&self) {
        for kind in [Kind::Car, Kind::Person] {
            let (ids, numbers): (Vec<Entity>, Vec<u16>) = self.cars.iter().enumerate().filter(|(_, c)| c.car.kind == kind).map(|(i, c)| (c.id, own_number(i))).unzip();
            let n = unsafe { ltl_own_numbers(i32::from(kind == Kind::Person), ids.as_ptr(), numbers.as_ptr(), ids.len() as i32) };
            log(&format!("bench route: {n} of {} {} have their own number", ids.len(), kind.all()));
        }
    }

    /// The birds that fly begin to anew, each of them in the same frame: they were told as they were made, at another moment in each run,
    /// and beat their wings from there. How many.
    fn wings_anew(&mut self) -> usize {
        let mut n = 0;
        for c in self.cars.iter_mut().filter(|c| c.wing.is_some() && c.id != [0, 0]) {
            let _ = call(CLEAR_PED_TASKS_IMMEDIATELY, &[c.id[0], c.id[1], 0, 0]);
            c.wing = None;
            n += 1;
        }
        n
    }

    /// Our people leave what they are about and begin to stand anew, all at this moment, each at their place. Not the birds on the
    /// wing: they would stand in the air, and told to fly again they first stand there and spread their wings.
    fn begin_anew(&mut self) {
        for c in self.cars.iter_mut().filter(|c| c.car.kind == Kind::Person && c.point.is_none() && c.wing.is_none() && c.id != [0, 0]) {
            let _ = call(CLEAR_PED_TASKS_IMMEDIATELY, &[c.id[0], c.id[1], 0, 0]);
            (c.pose, c.going, c.about, c.busy) = (None, None, None, false);
            c.loads.clear();
            if c.alive {
                c.live(false);
            }
        }
        for d in self.drivers.iter().filter(|d| d.seat == -1) {
            let c = &mut self.cars[d.car];
            if BIKES.iter().any(|&is| yes(is, &[c.car.model])) && !sits(d, c.id) {
                (c.empty, c.rests) = (true, f32::MIN);
                log(&format!("bench route: bike {} is not shown: its rider is not there (ordered {}, put in {})", d.car + 1, d.asked, d.tries));
            }
        }
    }

    /// Every car where it is at `t`. With the camera, the people near it move by themselves; without, all stay where they are put.
    /// `rest` seconds before the timing the cars stand, and the people near it are at what they are about, or on their way to where they
    /// are as it begins.
    pub fn drive(&mut self, t: f32, camera: Option<[f32; 3]>, rest: f32) {
        let (t, rest) = before(self.lead, t, rest);
        if camera.is_some() && self.dry.is_none() {
            self.dry = Some(Dry::of(self.cars.iter().map(|c| &c.car), |p| water_over(p).is_some()));
            self.cars.iter_mut().for_each(|c| c.rests = f32::MIN);
        }
        let v = view_at(&self.view, t);
        for (i, c) in self.cars.iter_mut().enumerate().filter(|(_, c)| c.id != [0, 0]) {
            // (most are parked or at one activity: to work out anew in each frame that they are took a third of the time)
            if t >= c.last && t < c.rests && c.pose.is_some() && c.sight.is_none() && c.fade == 0 {
                continue;
            }
            c.rests = f32::MIN;
            let mut pose = c.car.at(t);
            if c.empty {
                pose.0[2] = 2.0 * HIDDEN;
            }
            if let (true, Some(dry)) = (pose.0[2] <= HIDDEN, &self.dry) {
                [pose.0[0], pose.0[1]] = dry.near([pose.0[0], pose.0[1]], i);
            }
            let elsewhere = c.car.jump(c.last, t).is_some();
            let last = std::mem::replace(&mut c.last, t);
            // (the game's own come out of nothing slowly too)
            c.fade = fades(c.fade, c.car.kind, elsewhere && camera.is_some() && rest <= 0.0, pose.0[2]);
            if let (Some(camera), Kind::Person) = (camera, c.car.kind) {
                c.come_into_sight(t, apart(camera, pose.0), elsewhere && c.fade > 0, !out_of_picture(v, pose.0));
            }
            if c.fade > 0 && !(c.car.kind == Kind::Car && camera.is_some_and(|camera| not_drawn_yet(apart(camera, pose.0), c.drawn_to(), draws()[0]))) {
                let _ = call(SET_ENTITY_FADE_IN, &[c.id[0], c.id[1], 1]);
            }
            if c.car.flies(t) {
                let pose = c.fly(t, elsewhere);
                self.quick[1].put(c, t, i, pose, elsewhere);
                continue;
            }
            if c.wing.take().is_some() {
                let _ = call(CLEAR_PED_TASKS_IMMEDIATELY, &[c.id[0], c.id[1], 0, 0]);
                c.live(false);
            }
            if c.car.kind == Kind::Person && !c.rides && c.point.is_none() {
                let alive = by_themselves(camera, pose.0);
                let waited = c.pose.is_some_and(|was| was.0[2] <= HIDDEN);
                if c.busy && (elsewhere || !alive && c.car.doing(t).is_none()) {
                    let _ = call(CLEAR_PED_TASKS_IMMEDIATELY, &[c.id[0], c.id[1], 0, 0]);
                    (c.busy, c.about, c.pose) = (false, None, None);
                }
                if alive != c.alive || alive && elsewhere {
                    c.put(if alive { c.car.on_the_way(t, rest) } else { pose });
                    if alive && waited {
                        // (the beach is over the sea there: who waited under it still swam for up to 6 s, and stood)
                        let _ = call(CLEAR_PED_TASKS_IMMEDIATELY, &[c.id[0], c.id[1], 0, 0]);
                    }
                    c.live(alive);
                }
                if alive {
                    c.live_on(t, rest);
                    continue;
                }
            }
            // (who rides in a bus: it is let loose and goes on till the frame is drawn, and they are to be where it is then)
            if c.car.kind == Kind::Person && c.rides && c.point.is_some() && camera.is_some() && pose.0[2] > HIDDEN {
                let ahead = if rest > 0.0 { 0.0 } else { (t - last).clamp(0.0, 0.1) };
                self.quick[1].put(c, t, i, (c.car.soon(t, ahead), [0.0, 0.0, pose.1[2]]), elsewhere);
                continue;
            }
            if camera.is_some() && !c.car.lamps.is_empty() {
                c.lamps(t);
            }
            // (one that waits under the ground, or is parked for this while, is put there once and held, as those that never drive are)
            if c.rolls && camera.is_some() && c.car.parked(t) {
                if c.pose != Some(pose) || c.loose.is_some() {
                    c.put(pose);
                    let _ = call(FREEZE_ENTITY_POSITION, &[c.id[0], c.id[1], 1]);
                    c.loose = None;
                }
                c.rests = c.car.nothing_until(t);
                continue;
            }
            // (to put one in place takes about 18 us, for up to 250 in each frame: one that nobody sees is held, and put there ten times a second.
            // Let loose in between they lost their speed and ran into others. As a second begins all are put there, for the look that compares runs.)
            if c.rolls && camera.is_some() {
                let tenth = (t * 10.0 + (i % 10) as f32 * 0.1).floor() as i32;
                let due = std::mem::replace(&mut c.tenth, tenth) != tenth || self.looks_each && t.floor() != last.floor();
                if out_of_picture(v, pose.0) {
                    if due || elsewhere || c.loose.is_some() {
                        self.quick[0].put(c, t, i, pose, elsewhere || c.loose.is_some());
                    }
                    if c.loose.take().is_some() {
                        let _ = call(FREEZE_ENTITY_POSITION, &[c.id[0], c.id[1], 1]);
                        c.wheels.iter_mut().for_each(wheels::Wheels::rest);
                    }
                    continue;
                }
            }
            // (one that is not frozen would fall where it stands still)
            if c.rolls && camera.is_some() {
                self.quick[0].put(c, t, i, pose, elsewhere);
            } else if c.pose != Some(pose) {
                c.put(pose);
            }
            if c.rolls && camera.is_some() {
                c.roll(t, rest > 0.0);
                if let Some(wheels) = &mut c.wheels {
                    if elsewhere {
                        wheels.rest();
                    }
                    wheels.turn(c.id, &mut c.kept, t, rest > 0.0);
                }
            } else if c.rolls {
                // (without the camera they are put there once and not in each frame: loose, they went on for up to 160 m)
                let _ = call(FREEZE_ENTITY_POSITION, &[c.id[0], c.id[1], 1]);
                c.loose = None;
            }
            // (nobody who waits under the ground either: they are looked at again as they come up)
            if !c.rolls && (c.car.kind == Kind::Car || c.point.is_some() || pose.0[2] <= HIDDEN) {
                c.rests = c.car.nothing_until(t);
            }
        }
        if camera.is_some() && holds(APART) {
            let up = |c: &&Placed| c.car.kind == Kind::Person && c.id != [0, 0] && !c.rides && (c.alive || c.point.is_some());
            let (ids, people): (Vec<_>, Vec<_>) = self.cars.iter().filter(up).filter_map(|c| c.pose.filter(|p| p.0[2] > HIDDEN).map(|p| (c.id, (p.0, c.going.is_some())))).unzip();
            let pairs = close(&people);
            self.beside = pairs.len();
            // (each pair once: the game keeps it, and has some work with every word)
            for (a, b) in pairs.into_iter().filter(|&(a, b)| self.through.insert([ids[a], ids[b]])) {
                let _ = call(SET_ENTITY_NO_COLLISION_ENTITY, &[ids[a][0], ids[a][1], ids[b][0], ids[b][1], 0]);
            }
        }
        if let Some(camera) = camera {
            self.frames += 1;
            for (i, c) in self.cars.iter_mut().enumerate().filter(|(_, c)| c.car.kind == Kind::Car && c.loose.is_none() && c.id != [0, 0]) {
                if c.pose.is_some_and(|pose| wheels::due(apart(camera, pose.0), i, self.frames)) {
                    wheels::settle(c.id, &mut c.kept);
                }
            }
        }
        if camera.is_some() && rest <= 0.0 && t >= *self.wheels_at.get_or_insert(t + WHEELS_AFTER) {
            self.wheels_at = Some(f32::INFINITY);
            log(&self.wheels_line());
            waves(t).inspect(|line| log(line));
        }
        if self.looks_each && camera.is_some() && rest <= 0.0 && t >= self.poses_at {
            self.poses_at = t + POSES_EACH;
            log(&self.poses_line(t));
            waves(t).inspect(|line| log(line));
            log(&self.birds_line(t));
        }
        let step = ((t - rest) * 4.0).floor() as i32;
        if camera.is_some() && self.moving.step != Some(step) {
            // (one that is parked is put there once: something moved a few, one by 15 m for a whole flight)
            for c in self.cars.iter_mut().filter(|c| c.car.kind == Kind::Car && !c.rolls && c.id != [0, 0]) {
                if let Some(pose) = c.pose.filter(|pose| there(c.id) && apart(place_of(c.id), pose.0) > SHOVED) {
                    c.put(pose);
                    let _ = call(FREEZE_ENTITY_POSITION, &[c.id[0], c.id[1], 1]);
                    c.back += 1;
                }
            }
            // (nor does anybody leave who waits under the ground: a bird did after its flight, and flew through the picture where none was recorded. A fast one
            // counts as somebody who rides: only who sits in a bus is where that is. Those of the simple kind too: in one run of five a small animal was
            // fastened to a car that had just come up, and went through the picture with it)
            for c in self.cars.iter_mut().filter(|c| c.car.kind == Kind::Person && c.point.is_none() && c.id != [0, 0]) {
                if let Some(pose) = c.pose.filter(|pose| pose.0[2] <= HIDDEN && there(c.id) && apart(place_of(c.id), pose.0) > astray(0.0)) {
                    if yes(IS_ENTITY_ATTACHED, &[c.id[0], c.id[1]]) {
                        let _ = call(DETACH_ENTITY, &[c.id[0], c.id[1], 0, 0]);
                    }
                    c.put(pose);
                    c.live(false);
                    c.back += 1;
                }
            }
            for c in self.cars.iter_mut().filter(|c| c.id != [0, 0]) {
                let wants = camera.is_some_and(|camera| c.wants_ground(t, camera));
                if wants != c.ground {
                    c.ground = wants;
                    let _ = call(SET_ENTITY_LOAD_COLLISION_FLAG, &[c.id[0], c.id[1], u64::from(wants)]);
                }
            }
            let under_way: Vec<Entity> = self.cars.iter().filter(|c| c.rolls && c.id != [0, 0] && c.car.under_way(t)).map(|c| c.id).collect();
            self.moving = Moving::tell(step, &under_way);
        }
    }

    /// How far the birds on the wing are from their place on the route, and how many of ours go through somebody beside them.
    fn birds_line(&self, t: f32) -> String {
        let off: Vec<f32> = self.cars.iter().filter(|c| c.wing.is_some() && there(c.id)).filter_map(|c| c.pose.map(|p| apart(place_of(c.id), p.0))).collect();
        format!("bench route: birds at {t:.1} s: {} on the wing, at most {:.2} m from their place; {} pairs of people pass through each other, {} were told", off.len(), off.iter().fold(0.0f32, |a, b| a.max(*b)), self.beside, self.through.len())
    }

    /// Which pose each of our people at an activity has, for our own tests: the game picks one of several.
    fn poses_line(&self, t: f32) -> String {
        let pose = |id: &Entity| { let mut name = 0; (unsafe { ltl_person_pose(id, &mut name) } >= 0).then_some(name) };
        let all: Vec<String> = self.cars.iter().enumerate().filter(|(_, c)| c.car.kind == Kind::Person && c.id != [0, 0] && (c.about.is_some() || c.point.is_some()))
            .filter_map(|(i, c)| pose(&c.id).map(|name| format!("p{} {name:08x}", i + 1))).collect();
        let mut told = [0i32; 3 + 6 * 64];
        let n = unsafe { ltl_poses_told(told.as_mut_ptr()) } as usize;
        let who = |own: i32| (0..self.cars.len()).find(|&i| i32::from(own_number(i)) == own).map_or(format!("{own}"), |i| format!("p{}", i + 1));
        let picks: Vec<String> = told[3..][..6 * n].chunks(6).map(|k| format!("{} {:08x} of {} at {} from {:x} by {}", who(k[0]), k[1], k[2], k[3], k[4], k[5])).collect();
        format!("bench route: poses at {t:.1} s, {}: {} ({} ways to a pose led, {} set, {} left to chance); picks: {}", all.len(), all.join(", "), told[0], told[1], told[2], picks.join(", "))
    }

    /// Whether the wheels of ours in the picture turn, as they were drawn and not as they were told to.
    fn wheels_line(&self) -> String {
        let not: Vec<_> = self.cars.iter().enumerate().filter_map(|(i, c)| c.wheels.as_ref()?.turns().map(|turns| (i, turns))).collect();
        let still: Vec<String> = not.iter().filter(|(_, turns)| !turns).map(|(i, _)| format!("car {}", i + 1)).collect();
        format!("bench route: wheels 0: {} of {} driving cars turn them{}{}", not.len() - still.len(), not.len(), if still.is_empty() { "" } else { "; not: " }, still.join(", "))
    }

    /// Each tick: the next driver is made, and those who are there and not in their car yet are put in.
    fn seat(&mut self, t: f32, waiting: bool) {
        for d in self.drivers.iter_mut().filter(|d| d.id != [0, 0] && t >= d.next && d.tries < SEATINGS) {
            d.next = t + 0.5;
            let car = self.cars[d.car].id;
            if !sits(d, car) {
                d.tries += 1;
                let _ = call(SET_PED_INTO_VEHICLE, &[d.id[0], d.id[1], car[0], car[1], u64::from(d.seat as u32)]);
                // (a trailer has no such seat: nobody is to hang in the sky for it)
                if d.tries == SEATINGS {
                    remove(Kind::Person, d.id);
                }
            }
        }
        if !waiting {
            return;
        }
        if self.drivers.iter().any(Driver::comes) {
            self.told_full(Instant::now());
        }
        let came = self.driver_came;
        let missing = |d: &Driver| d.comes() && (d.asked == 0 || t >= d.since.max(came) + DRIVER_LOST);
        if let Some((n, d)) = self.drivers.iter_mut().enumerate().filter(|(_, d)| missing(d)).min_by_key(|(_, d)| d.asked) {
            let _ = call(REQUEST_MODEL, &[d.model, 0]);
            if yes(HAS_MODEL_LOADED, &[d.model]) {
                // Made in the seat, as the game makes its own: the simple kind takes no word on how to sit later on (arms stretched out).
                // One that never came so is made in the sky and put in.
                let car = self.cars[d.car].id;
                let ready = d.asked < IN_SEAT_ORDERS && there(car) && in_seat(d, car).is_none() && unsafe { ltl_person_in(&car, d.seat + 1) } == 1;
                let at = if ready { place_of(car) } else { spot(self.over, THEIR_SKY + n) };
                let p = v3(at[0], at[1], at[2]);
                let made = order(CREATE_PED, &[d.model, p[0], p[1], f(0.0), u64::from(d.outfit)], false).map_or(-1, |r| r[0] as i32);
                if ready {
                    d.in_seat = unsafe { ltl_person_at_done() } == 1;
                }
                if made != 0 {
                    (d.asked, d.since) = (d.asked + 1, t);
                }
                if made < 0 {
                    log(&format!("bench route: the driver of car {} was refused", d.car + 1));
                }
            }
        }
    }

    /// Which cars that drive have nobody at the wheel, and how far each came: ordered so often, there, put in so often.
    fn without_driver(&self) -> String {
        let car = |d: &Driver| self.cars[d.car].id;
        let none: Vec<String> = self.drivers.iter().filter(|d| !sits(d, car(d))).map(|d| format!("car {} seat {} (ordered {}, {}, put in {}; {} in the seat; made as {:?})", d.car + 1, d.seat, d.asked, if there(d.id) { "there" } else if d.id == [0, 0] { "never came" } else { "gone again" }, d.tries, if in_seat(d, car(d)).is_some() { "somebody else" } else { "nobody" }, made_as(car(d)))).collect();
        let seated: Vec<String> = self.drivers.iter().filter(|d| sits(d, car(d))).take(5).map(|d| format!("car {}: {:?}", d.car + 1, made_as(car(d)))).collect();
        let none = if none.is_empty() { none } else { [none, vec![format!("while drivers sit in {}", seated.join(", "))]].concat() };
        let (made, late) = (self.drivers.iter().filter(|d| d.in_seat && d.tries == 0 && sits(d, car(d))).count(), self.drivers.iter().filter(|d| d.tries > 0).count());
        let how = format!("; {made} of {} drivers were made in their seat, {late} were put in later", self.drivers.len());
        (if none.is_empty() { String::from("none") } else { none.join(", ") }) + &how
    }

    /// Somebody new who stands where a driver was made is that driver.
    fn a_driver(&mut self, id: Entity, t: f32) -> bool {
        let (Some(model), over) = (model_of(id), self.over) else { return false };
        let p = place_of(id);
        let cars = &self.cars;
        let Some((_, d)) = self.drivers.iter_mut().enumerate().find(|(n, d)| d.asked > 0 && d.id == [0, 0] && d.model == model && (in_seat(d, cars[d.car].id) == Some(id) || fell_from(spot(over, THEIR_SKY + n), p))) else { return false };
        d.id = id;
        self.driver_came = t;
        let _ = call(SET_ENTITY_AS_MISSION_ENTITY, &[id[0], id[1], 1, 1]);
        let _ = call(SET_BLOCKING_OF_NON_TEMPORARY_EVENTS, &[id[0], id[1], 1]);
        lives_on(id);
        true
    }

    /// Each tick from when ours are there: the game's own that still come (its fixed spots for people have no switch that is
    /// known) are taken away in the frame they are first seen in, so none is there in one run and not in the next.
    /// waiting: the zone is not timed yet, so drivers who are missing are still made.
    pub fn sweep(&mut self, now: Instant, waiting: bool) {
        if waiting {
            points_go();
        }
        let t = now.saturating_duration_since(self.born).as_secs_f32();
        let began = Instant::now();
        let mut go = Vec::new();
        // (each of the game's list is looked for among all of ours, in each frame: they are put in order anew only when one of ours changed)
        let ids = || self.cars.iter().map(|c| c.id).chain(self.drivers.iter().map(|d| d.id));
        if !ids().eq(self.known.0.iter().copied()) {
            self.known = (ids().collect(), ids().collect());
        }
        let new = [Kind::Car, Kind::Person].map(|kind| (kind, newcomers(kind, self.over, EVERYWHERE, |id| self.known.1.contains(id)).unwrap_or_default()));
        for (kind, ids) in new {
            for id in ids {
                if kind == Kind::Person && self.a_driver(id, t) {
                    continue;
                }
                // (in our own tests: who they are and where they come, to find what makes them)
                if cfg!(feature = "watch") && kind == Kind::Person && !self.taken.iter().any(|x| x.1 == id) {
                    let (p, camera) = (place_of(id), call(super::bench::GET_FINAL_RENDERED_CAM_COORD, &[]).map_or([0.0; 3], vec));
                    let sort = if yes(IS_PED_HUMAN, &id) { "person" } else { ANIMAL };
                    log(&format!("bench route: the game made: {t:.2} s, {sort}, model {}, {:.0} m away, at {:.1} {:.1} {:.1}, activity {}, in a vehicle {}", model_of(id).unwrap_or(0), apart(p, camera), p[0], p[1], p[2], seen_doing(id, t, p, 0.0).what, yes(IS_PED_IN_ANY_VEHICLE, &[id[0], id[1], 0])));
                }
                if due(&mut self.taken, kind, id, t) {
                    go.push((kind, id));
                }
            }
        }
        // (one of ours that was ordered twice and comes late can't be deleted before it is let go)
        let cars: Vec<Entity> = go.iter().filter(|x| x.0 == Kind::Car).map(|x| x.1).collect();
        if !cars.is_empty() {
            put_down(&cars, MAY_GO);
        }
        go.into_iter().for_each(|(kind, id)| remove(kind, id));
        if waiting && t >= self.engines_at {
            self.engines_at = t + 0.5;
            engines_on(&self.cars);
        }
        self.seat(t, waiting);
        self.sweeping += began.elapsed();
        self.sweeps += 1;
    }

    /// Once a second: the game's own cars and people near the camera, each written down once.
    /// Gives how many of ours are there, and how many of the game's are to be seen.
    pub fn look(&mut self, camera: [f32; 3]) -> [[usize; 2]; 2] {
        let mut game = [0; 2];
        let began = Instant::now();
        self.looks += 1;
        for what in [Kind::Car, Kind::Person] {
            let mut others = near(what, camera, 2.0 * NEAR).unwrap_or_default();
            others.retain(|id| self.cars.iter().all(|c| c.id != *id) && self.drivers.iter().all(|d| d.id != *id));
            // (one that is not to be seen is on its way out: `sweep` has asked for it)
            game[what as usize] = others.iter().filter(|id| yes(IS_ENTITY_VISIBLE, *id)).count();
            self.most[what as usize] = self.most[what as usize].max(others.len());
            for id in others {
                if self.seen.contains(&(what, id)) {
                    continue;
                }
                self.seen.push((what, id));
                let kind = call(GET_ENTITY_POPULATION_TYPE, &id).map_or(-1, |r| r[0] as i32);
                let p = call(GET_ENTITY_COORDS, &[id[0], id[1], 1]).map_or([0.0; 3], vec);
                log(&format!("bench route: look {}: a {} of the game's, visible {}, model {}, kind {kind}, {:.0} m away at {:.1} {:.1} {:.1}", self.looks, what.word(), yes(IS_ENTITY_VISIBLE, &id), model_of(id).unwrap_or(0), apart(p, camera), p[0], p[1], p[2]));
            }
        }
        let ours = [Kind::Car, Kind::Person].map(|kind| self.cars.iter().filter(|c| c.car.kind == kind && there(c.id)).count());
        self.looking += began.elapsed();
        [ours, game]
    }

    /// With each look, right after `drive`: where ours are, all of them in a zone's first second and then those that moved.
    pub fn places(&mut self, n: usize, t: f32) -> String {
        let began = Instant::now();
        let (mut off, mut cars_off) = (0.0f32, 0.0f32);
        let mut moved = Vec::new();
        for (i, c) in self.cars.iter_mut().enumerate() {
            let p = if there(c.id) { call(GET_ENTITY_COORDS, &[c.id[0], c.id[1], 1]).map(vec) } else { None };
            if let (Some(p), Some(pose)) = (p, c.pose) {
                off = off.max(apart(p, pose.0));
                if c.car.kind == Kind::Car {
                    cars_off = cars_off.max(apart(p, pose.0));
                }
            }
            let now = p.map(|p| p.map(|m| (m * 100.0).round() as i32));
            if n == 0 || now != c.told {
                moved.push((c.car.kind, i, now));
            }
            c.told = now;
        }
        let line = places_line(n, t, [off, cars_off], &moved);
        if n == 0 && !self.drivers.is_empty() {
            log(&format!("bench route: driving without a driver: {}", self.without_driver()));
            let off = engines_off(&self.cars).map(|(i, _)| format!("car {}", i + 1)).collect::<Vec<_>>().join(", ");
            log(&format!("bench route: driving with the engine off: {}", if off.is_empty() { "none" } else { &off }));
        }
        let m = &self.moving;
        if m.step.is_some() && (n == 0 || m.told != m.cars as i32 || m.marked > 0) {
            log(&format!("bench route: under way {n}: {}, the game was told of {} and took {} for standing", m.cars, m.told, m.marked));
        }
        let on_foot: Vec<Entity> = self.cars.iter().filter(|c| c.going.is_some()).map(|c| c.id).collect();
        if !on_foot.is_empty() {
            log(&format!("bench route: on foot {n}: {} are to walk, {} do", on_foot.len(), on_foot.iter().filter(|id| yes(IS_PED_WALKING, *id)).count()));
        }
        let near: Vec<&Placed> = self.cars.iter().filter(|c| c.alive).collect();
        let told = near.iter().filter(|c| c.about.is_some()).count();
        let (to, about) = (near.iter().filter(|c| c.car.doing(t).is_some()).count(), near.iter().filter(|c| c.about.is_some() && yes(IS_PED_USING_ANY_SCENARIO, &c.id)).count());
        let seated = self.drivers.iter().filter(|d| sits(d, self.cars[d.car].id)).count();
        let back: usize = self.cars.iter().map(|c| c.back).sum();
        log(&format!("bench route: alive {n}: {} near the camera, {to} are to be about something, {told} were told, {about} are; {back} times put back on their way; {seated} of {} drivers in their cars", near.len(), self.drivers.len()));
        if n % 15 == 0 {
            let here = view_at(&self.view, t);
            let idle: Vec<String> = self.cars.iter().enumerate().filter(|(_, c)| c.alive && c.car.doing(t).is_some() && !yes(IS_PED_USING_ANY_SCENARIO, &c.id)).map(|(i, c)| {
                let p = c.car.at(t).0;
                format!("{}{}{} {:.0} m", i + 1, if c.car.whole { " whole" } else { "" }, if c.about.is_some() { "" } else { " not told" }, (p[0] - here[0]).hypot(p[1] - here[1]))
            }).collect();
            if !idle.is_empty() {
                log(&format!("bench route: not about anything {n}: {}", idle.join(", ")));
            }
        }
        if n % 15 == 0 && self.cars.iter().any(|c| c.car.stays) {
            // (how many of those who stay at one activity were made at it, and are at it by the game's word)
            let stay: Vec<_> = self.cars.iter().enumerate().filter(|(_, c)| c.car.stays && there(c.id)).collect();
            let made = stay.iter().filter(|(_, c)| c.point.is_some()).count();
            let not: Vec<String> = stay.iter().filter(|(_, c)| c.point.is_none() || !yes(IS_PED_USING_ANY_SCENARIO, &c.id)).map(|(i, c)| format!("{}{} {}", i + 1, if c.point.is_none() { " not made at it" } else { "" }, c.car.doing(t).map_or(0, |d| d.what))).collect();
            log(&format!("bench route: at one activity {n}: {} there, {made} made at it, not at it: {}", stay.len(), if not.is_empty() { String::from("none") } else { not.join(", ") }));
        }
        let wings: Vec<_> = self.cars.iter().filter(|c| c.wing.is_some()).collect();
        if !wings.is_empty() {
            log(&format!("bench route: birds on the wing {n}: {}, {} there", wings.len(), wings.iter().filter(|c| there(c.id)).count()));
        }
        self.looking += began.elapsed();
        line
    }

    /// What there is to say after the flight: an error when a car is gone.
    pub fn check(&self) -> Result<String, String> {
        let gone = self.cars.iter().filter(|c| !there(c.id)).count();
        let said = format!("{} of {} cars and people of our own to the end; a look took {:.3} ms", self.cars.len() - gone, self.cars.len(), self.looking.as_secs_f64() * 1000.0 / self.looks.max(1) as f64);
        for (i, c) in self.cars.iter().enumerate().filter(|(_, c)| c.car.kind == Kind::Person && there(c.id)) {
            let is = |hash| u8::from(yes(hash, &c.id));
            let p = call(GET_ENTITY_COORDS, &[c.id[0], c.id[1], 1]).map_or([0.0; 3], vec);
            let off = c.pose.map_or(0.0, |pose| apart(pose.0, p));
            let outfit = call(GET_EQUIPPED_OUTFIT_FOR_PED, &c.id).map_or(0, |r| r[0] as u32);
            log(&format!("bench route: person {}: {off:.1} m from where it was put, visible {}, ready {}, human {}, outfit {outfit}, asked for {}", i + 1, is(IS_ENTITY_VISIBLE), is(IS_PED_READY_TO_RENDER), is(IS_PED_HUMAN), c.car.outfit));
        }
        for kind in [Kind::Car, Kind::Person] {
            let all = || self.cars.iter().filter(|c| c.car.kind == kind);
            log(&format!("bench route: {}: {} of {} of our own to the end, {} of the game's came, {} at once", kind.all(), all().filter(|c| there(c.id)).count(), all().count(), self.seen.iter().filter(|s| s.0 == kind).count(), self.most[kind as usize]));
        }
        let missed = [0, 1, 2, 3].map(|gap| unsafe { ltl_part_six_missed(gap) });
        log(&format!("bench route: the game used a part that was not there: {} times as it marked a car, {} as it moved one on, {} as somebody came into the world, {} as a car got wet", missed[0], missed[1], missed[2], missed[3]));
        let took = |kind| self.taken.iter().filter(|x| x.0 == kind).count();
        log(&format!("bench route: taken away since ours were there: {} cars and {} people of the game's; {:.3} ms a tick", took(Kind::Car), took(Kind::Person), self.sweeping.as_secs_f64() * 1000.0 / self.sweeps.max(1) as f64));
        if gone > 0 { Err(said) } else { Ok(said) }
    }
}

/// Where somebody is, and the way they look.
pub(super) fn stands_at(id: Entity) -> ([f32; 3], f32) {
    (place_of(id), call(GET_ENTITY_ROTATION, &[id[0], id[1], 2]).map_or(0.0, |r| vec(r)[2]))
}

pub(super) fn place_of(id: Entity) -> [f32; 3] {
    call(GET_ENTITY_COORDS, &[id[0], id[1], 1]).map_or([0.0; 3], vec)
}

/// How many people the game can still have; -1: it does not say.
fn room() -> i32 {
    call(GET_NUM_FREE_SLOTS_IN_PED_POOL, &[]).map_or(-1, |r| r[0] as i32)
}

/// The kinds of people and cars the game has room for by itself: ours are ordered as the simple ones, like its own.
const KINDS: [(&str, i32); 4] = [("people", 5), ("cars", 9), ("full people", 1), ("full cars", 6)];

fn parts() -> Option<[i32; 15]> {
    let mut parts = [0; 15];
    (unsafe { ltl_parts(parts.as_mut_ptr()) } > 0).then_some(parts)
}

/// What the game answers for each of [`KINDS`] when it asks itself whether there is a place in its lists: the first that is full, by its number.
fn room_now() -> String {
    let full: Vec<String> = KINDS.iter().filter_map(|&(what, kind)| match unsafe { ltl_room(kind) } {
        0 => None,
        -1 => Some(format!("for {what} not known")),
        n => Some(format!("for {what} {n}")),
    }).collect();
    let parts = parts().map_or(String::new(), |p| format!("; {} of {} places in list 12 are taken, {} of {} of the scripts' list (the add-on came {} it was made), {} of {} and {} of {} of its two others, {} of {} of the cars' list, {} of {} of the full cars', {} of {} of what scripts want loaded", p[0], p[1], p[2], p[3], if p[4] > 0 { "before" } else { "after" }, p[5], p[6], p[7], p[8], p[9], p[10], p[11], p[12], p[13], p[14]));
    format!("room for {} more people{parts}; the list that is full: {}", room(), if full.is_empty() { String::from("none") } else { full.join(", ") })
}

/// So many cars, those with somebody in them, are of the full kind; the game has room for 200, or for 400 where the add-on came early enough.
const FULL_CARS: usize = 300;
/// The others wait for those of the full kind no longer than this after the last was ordered.
const WHOLE_FIRST: Duration = Duration::from_millis(1500);
const SIMPLE_CAR: i32 = 9;
/// So often one is ordered of the full kind (at first the game drops some orders without a word), then of the simple one.
const FULL_ORDERS: u32 = 3;
/// So many places for full cars are left to the game: it makes a full one of a simple one that comes near.
const SPARE: i32 = 40;

/// An order for a car or a person of ours, of the game's own simple kind (ltl_simple in game_cars.cpp). full: of the kind scripts get;
/// a car of the simple kind has no seats while it is far away, and nobody could be put in.
fn order(hash: u64, args: &[u64], full: bool) -> Option<[u64; 4]> {
    if full {
        return call(hash, args);
    }
    unsafe { ltl_simple(1) };
    let made = call(hash, args);
    unsafe { ltl_simple(0) };
    made
}

/// The game's own traffic near the flight, written down.
#[derive(Default)]
pub(super) struct Tape {
    cars: Vec<(Entity, Car, f32)>,
    next: f32,
    /// The first look, in the same seconds.
    first: Option<f32>,
    /// What sort each model is that was asked about; none: a car.
    sorts: Vec<(u64, Option<&'static str>)>,
    /// What each of `cars` is about beside its way: the last word on it, and all of them as lines.
    states: Vec<(String, String)>,
}

/// Where ours wait while they are not there: each under its own place, and whose place is in the water under another one. (Under the sea
/// people drowned while they waited, cars got wet, and who came up from there began to walk seconds late. In the flight where all of
/// them were moved, also the dry ones, three cars had no driver; that this is why is not proven.)
struct Dry {
    /// Where one of ours is at some moment and there is no water, one place in each 5 m.
    places: Vec<[f32; 2]>,
    /// The square metres in the water that somebody would wait in.
    wet: std::collections::HashSet<[i32; 2]>,
}

impl Dry {
    fn of<'a>(all: impl Iterator<Item = &'a Car> + Clone, wet: impl Fn([f32; 3]) -> bool) -> Dry {
        let mut seen = std::collections::HashSet::new();
        let places = all.clone().flat_map(|c| c.keys.iter().filter(|k| k[3] > HIDDEN).take(1)).filter(|k| seen.insert([k[1], k[2]].map(|x| (x / 5.0).round() as i32)) && !wet([k[1], k[2], -20.0])).map(|k| [k[1], k[2]]).collect();
        let waits: std::collections::HashSet<[i32; 2]> = all.flat_map(|c| c.keys.iter().filter(|k| k[3] <= HIDDEN)).map(|k| Dry::metre([k[1], k[2]])).collect();
        Dry { places, wet: waits.into_iter().filter(|m| wet([m[0] as f32, m[1] as f32, -20.0])).collect() }
    }

    fn metre(at: [f32; 2]) -> [i32; 2] {
        at.map(|x| x.round() as i32)
    }

    /// Where the `i`th of ours waits, whose own place is `at`.
    fn near(&self, at: [f32; 2], i: usize) -> [f32; 2] {
        if self.places.is_empty() || !self.wet.contains(&Dry::metre(at)) {
            return at;
        }
        self.places[i % self.places.len()]
    }
}

/// How high the water is, waves too, under a place or a little over it.
fn water_over(p: [f32; 3]) -> Option<f32> {
    #[repr(align(16))]
    struct High([f32; 4]);
    let (mut high, from) = (High([0.0; 4]), v3(p[0], p[1], p[2] + 20.0));
    (yes(GET_WATER_HEIGHT, &[from[0], from[1], (&raw mut high) as u64]) && high.0[0].is_finite()).then_some(high.0[0])
}

/// As the game says it now, `state <name> <value>` one after the other.
fn state_now(kind: Kind, id: Entity) -> String {
    let ask = |hash: u64| call(hash, &id).map_or(0, |r| r[0]);
    let named = |list: &[(&str, u64)]| list.iter().map(|(name, hash)| format!(" {name} {}", ask(*hash) as u8)).collect::<String>();
    match kind {
        Kind::Car => LIGHTS.iter().fold(named(&CAR_STATES), |text, (name, light)| {
            let of = |hash: u64| call(hash, &[id[0], id[1], *light]).map_or(0, |r| r[0]) as u8;
            text + &format!(" {name} {} {}", of(LIGHT[0]), of(LIGHT[1]))
        }) + &if yes(IS_VEHICLE_A_CONVERTIBLE, &[id[0], id[1], 0]) { format!(" roof {}", ask(GET_CONVERTIBLE_ROOF_STATE) as u32) } else { String::new() }
            + &(0..DOORS).filter(|&door| call(GET_VEHICLE_DOOR_ANGLE_RATIO, &[id[0], id[1], door]).is_some_and(|r| f32::from_bits(r[0] as u32) > 0.3)).map(|door| format!(" door {door}")).collect::<String>()
            + if yes(IS_VEHICLE_SIREN_ON, &id) { " siren 1" } else { "" }
            + &match unsafe { ltl_vehicle_dirt(&id) } {
                dirt if dirt >= 0.0 => format!(" dirt {dirt:.1}"),
                _ => String::new(),
            },
        // (the game stops when one is asked about who is not wholly there yet)
        Kind::Person if yes(IS_PED_READY_TO_RENDER, &id) => named(&PERSON_STATES)
            + &call(GET_PED_WETNESS, &id).map(|r| f32::from_bits(r[0] as u32)).filter(|wet| *wet > 0.05).map_or(String::new(), |wet| format!(" wet {wet:.1}"))
            + &call(GET_HELD, &id).map(|r| [r[0], r[1]]).filter(|&held| held != [0, 0] && there(held)).and_then(model_of).map_or(String::new(), |held| format!(" holds {held}"))
            + &format!(" tall {:.2}", f32::from_bits(ask(GET_PED_HEIGHT) as u32)),
        Kind::Person => String::new(),
    }
}

/// What a person wears; 0: not known, as with most who are not wholly there yet.
fn outfit_of(id: Entity) -> u32 {
    call(GET_EQUIPPED_OUTFIT_FOR_PED, &id).map_or(0, |r| r[0] as u32)
}

impl Tape {
    fn sort(&mut self, model: u64) -> Option<&'static str> {
        if let Some(known) = self.sorts.iter().find(|s| s.0 == model) {
            return known.1;
        }
        let sort = SORTS.iter().find(|s| yes(s.1, &[model])).map(|s| s.0);
        self.sorts.push((model, sort));
        sort
    }

    /// Each tick of the timed flight; five times a second it looks.
    pub fn step(&mut self, t: f32, camera: [f32; 3]) -> Result<(), String> {
        if self.first.is_some() && t < self.next {
            return Ok(());
        }
        self.next = t + 0.2;
        self.first.get_or_insert(t);
        for kind in [Kind::Car, Kind::Person] {
            for id in near(kind, camera, if kind == Kind::Car { FAR } else { RECORDED[1].0 })? {
                // (a driver is not on the street)
                if self.cars.iter().all(|c| c.0 != id)
                    && (kind == Kind::Car || !yes(IS_PED_IN_ANY_VEHICLE, &[id[0], id[1], 0]))
                    && let Some(model) = model_of(id)
                    && (kind == Kind::Person || self.sort(model).is_some() || apart(place_of(id), camera) < RECORDED[0].0)
                {
                    if kind == Kind::Person && !yes(IS_PED_HUMAN, &id) && self.sort_of(model).is_none() {
                        self.sorts.push((model, Some(ANIMAL)));
                    }
                    let outfit = if kind == Kind::Person { outfit_of(id) } else { 0 };
                    self.cars.push((id, Car { kind, model, outfit, look: if kind == Kind::Car { look_of(id) } else { Vec::new() }, keys: Vec::new(), does: Vec::new(), seats: Vec::new(), lamps: Vec::new(), whole: false, stays: false, tall: 0.0, nobody: false, fine: Fine::default() }, f32::MAX));
                    self.states.push(Default::default());
                }
            }
        }
        let boats: Vec<u64> = self.sorts.iter().filter(|s| matches!(s.1, Some("boat" | "jet ski"))).map(|s| s.0).collect();
        for ((id, car, nearest), state) in self.cars.iter_mut().zip(&mut self.states) {
            if !there(*id) {
                *id = [0, 0]; // (gone; the game may give its number to another car)
                continue;
            }
            let (Some(p), Some(r)) = (call(GET_ENTITY_COORDS, &[id[0], id[1], 1]).map(vec), call(GET_ENTITY_ROTATION, &[id[0], id[1], 2]).map(vec)) else { continue };
            *nearest = nearest.min(apart(p, camera));
            car.add([t, p[0], p[1], p[2], r[0], r[1], r[2]]);
            let mut now = state_now(car.kind, *id);
            if boats.contains(&car.model) {
                // (the sea is not the same as in the benchmark: a boat is as high as its water, and so much more)
                now += &water_over(p).map_or(String::from(" water none"), |z| format!(" water {z:.2}"));
            }
            if now != state.0 {
                state.1 += &format!("state {t:.2}{now}\n");
                state.0 = now;
            }
            if car.kind == Kind::Person {
                // (most have no clothes yet when they are first seen)
                if car.outfit == 0 {
                    car.outfit = outfit_of(*id);
                }
                then(&mut car.does, seen_doing(*id, t, p, r[2]));
                continue;
            }
            for seat in -1..SEATS {
                if car.seats.iter().all(|s| s.0 != seat || s.2 == 0)
                    && let Some(who) = call(GET_PED_IN_VEHICLE_SEAT, &[id[0], id[1], u64::from(seat as u32)]).map(|r| [r[0], r[1]])
                    && who != [0, 0]
                    && there(who)
                    && let Some(model) = model_of(who)
                {
                    let one = (seat, model, outfit_of(who));
                    match car.seats.iter_mut().find(|s| s.0 == seat) {
                        // (the same one, whose clothes were not known yet)
                        Some(known) => if known.1 == model { *known = one },
                        None => car.seats.push(one),
                    }
                }
            }
        }
        Ok(())
    }

    fn sort_of(&self, model: u64) -> Option<&'static str> {
        self.sorts.iter().find(|s| s.0 == model).and_then(|s| s.1)
    }

    /// The cars, or the people, that came near, the nearest first and no more than a route takes, as lines of a route file.
    fn kept(&self, kind: Kind) -> (usize, String) {
        let (reach, most) = RECORDED[kind as usize];
        let mut near: Vec<_> = self.cars.iter().zip(&self.states).map(|(c, s)| (c.0, &c.1, c.2, &s.1)).filter(|c| c.1.kind == kind && c.2 <= if self.sort_of(c.1.model).is_some() { FAR } else { reach } && !c.1.keys.is_empty()).collect();
        near.sort_by(|a, b| a.2.total_cmp(&b.2));
        near.truncate(most);
        (near.len(), near.iter().map(|c| c.1.lines() + c.3).collect())
    }

    pub fn lines(&self) -> String {
        self.kept(Kind::Car).1 + &self.kept(Kind::Person).1
    }

    pub fn say(&self) {
        log(&format!("bench route: recorded cars to {:.0} m, people to {:.0} m", RECORDED[0].0, RECORDED[1].0));
        for what in SORTS.iter().map(|s| s.0).chain([ANIMAL]) {
            let models: Vec<String> = self.sorts.iter().filter(|s| s.1 == Some(what)).map(|s| s.0.to_string()).collect();
            let many = self.cars.iter().filter(|c| self.sort_of(c.1.model) == Some(what)).count();
            log(&format!("bench route: recorded sort {}: {many}, of the models {}", what.replace(' ', "-"), models.join(" ")));
        }
        for kind in [Kind::Car, Kind::Person] {
            let seen = self.cars.iter().filter(|c| c.1.kind == kind).count();
            let whole = self.next - 0.2 - self.first.unwrap_or(0.0);
            let stayed = self.cars.iter().filter(|c| c.1.kind == kind && c.1.keys.first().zip(c.1.keys.last()).is_some_and(|(a, b)| b[0] - a[0] > whole * 0.9)).count();
            let busy = self.cars.iter().filter(|c| c.1.does.iter().any(|d| d.what != 0)).count();
            let busy = if kind == Kind::Person { format!(", {busy} were about something") } else { String::new() };
            let nobody = self.cars.iter().filter(|c| c.1.kind == kind && self.sort_of(c.1.model) == Some(ANIMAL)).count();
            log(&format!("bench route: recorded {seen} {} ({nobody} of them animals), {} kept; {stayed} were there nearly all the time{busy}", kind.all(), self.kept(kind).0));
        }
    }
}

#[cfg(test)]
pub(crate) mod tests {
    use super::*;
    use std::f32::consts::PI;

    #[test]
    fn a_person_who_comes_up_is_told_to_fade_in_for_three_frames() {
        let run = |kind| [(true, 1.0), (false, 1.0), (false, 1.0), (false, 1.0)].iter().scan(0, |left, &(comes, z)| { *left = fades(*left, kind, comes, z); Some(*left) }).collect::<Vec<_>>();
        assert_eq!((run(Kind::Person), run(Kind::Car)), (vec![3, 2, 1, 0], vec![1, 0, 0, 0]));
        assert_eq!([fades(3, Kind::Person, true, HIDDEN - 50.0), fades(2, Kind::Person, false, HIDDEN - 50.0)], [0, 0]);
    }

    #[test]
    fn who_walks_beside_their_way_is_led_back_slowly_and_nobody_who_stands() {
        let led = |off: f32, after| leads([10.0, 5.0, 0.0], [10.0 + off, 5.0, 0.0], after)[0];
        assert!((led(1.0, 0.02) - 0.008).abs() < 1e-5 && (led(-0.2, 0.02) + 0.004).abs() < 1e-5);
        assert_eq!([led(0.04, 0.02), led(3.0, 0.02), led(1.0, 0.5), led(1.0, -0.02)], [0.0; 4]);
        let from = [1.0, 1.0, 0.0];
        assert_eq!([walks(from, from, [0.0; 2]), walks(from, [1.3, 1.0, 0.0], [0.0; 2]), walks(from, [1.1, 1.0, 0.0], [0.1, 0.0]), walks([0.0; 3], [600.0, 1.0, 0.0], [0.0; 2])], [false, true, false, false]);
    }

    #[test]
    fn what_the_game_adds_is_taken_back_and_the_way_back_is_as_slow_as_before() {
        let held = |off: f32, was, after| { let (by, left) = held_to([10.0, 5.0, 0.0], [10.0 + off, 5.0, 0.0], was, after); (by[0], left) };
        let is = |(by, left): (f32, f32), want: (f32, f32)| assert!((by - want.0).abs() < 1e-5 && (left - want.1).abs() < 1e-5, "{by} {left}, not {want:?}");
        // (seen for the first time: back to the way at 0.4 m/s, wherever it is)
        is(held(1.0, None, 0.02), (0.008, 0.992));
        is(held(-1.0, None, 0.02), (-0.008, 0.992));
        // (they were on it, and the game led them 2 cm off: on it again)
        is(held(0.02, Some(0.0), 0.02), (0.02, 0.0));
        // (a push of 10 m/s is not taken back at once)
        is(held(0.2, Some(0.0), 0.02), (0.03, 0.17));
        is(held(0.002, Some(0.0), 0.02), (0.0, 0.002));
        is(held(3.0, Some(0.0), 0.02), (0.0, 3.0));
        is(held(1.0, Some(0.5), 0.5), (0.0, 1.0));
        // Two runs with other frames, and pushed otherwise: at the same second they are at the same place.
        let run = |frame: f32, push: f32| {
            let (mut x, mut y, mut off, mut t) = (0.6f32, 0.0f32, None, 0.0f32);
            while t < 3.0 {
                t += frame;
                x += 1.3 * frame;
                y += if (1.0..1.5).contains(&t) { push * frame } else { 0.0 };
                let (by, left) = held_to([x, y, 0.0], [1.4 * t, 0.0, 0.0], off, frame);
                (x, y, off) = (x + by[0], y + by[1], Some(left));
            }
            (x - 1.4 * t).hypot(y)
        };
        assert!(run(0.02, 0.9) < 0.01 && run(0.013, -0.3) < 0.01 && run(0.031, 0.0) < 0.01);
    }

    #[test]
    fn who_comes_up_is_drawn_from_farther_and_farther_away() {
        let first = |away, draws, animal| drawn_at_first(away, draws, animal, away < CLOSE);
        assert_eq!([(120.0, false), (60.0, false), (43.0, false), (10.0, false), (120.0, true), (40.0, true), (24.0, true), (8.0, true)].map(|(away, animal)| first(away, 1.0, animal)), [102.5, 52.5, 25.5, 2.5, 99.5, 20.0, 18.5, 5.0]);
        assert_eq!([0.0, 0.2, 1.0].map(|after| drawn_from(102.5, after, 102.5, 120.0, 1.0)), [(102.5, false), (102.5, false), (117.5, false)]);
        assert_eq!((drawn_from(102.5, 2.0, 102.5, 120.0, 1.0), drawn_from(382.5, 2.0, 382.5, 400.0, 1.0)), ((300.0, true), (412.5, true)));
        // A car: by day from 370 m, at night from 300.
        assert_eq!([(371.0, 1.0), (369.0, 1.0), (310.0, 0.8), (290.0, 0.8), (380.0, -1.0)].map(|(away, draws)| not_drawn_yet(away, 350.0, draws)), [true, false, true, false, true]);
        assert_eq!([(230.0, 200.0), (215.0, 200.0), (380.0, 500.0)].map(|(away, own)| not_drawn_yet(away, own, 1.0)), [true, false, false], "each model from its own distance");
        // Who goes away from the camera faster than that is drawn from as far as one who comes up there.
        assert_eq!(drawn_from(25.5, 1.0, 52.5, 70.0, 1.0), (52.5, false));
        // One who came up 148 m away at night, where the game draws only 0.8 times as far, is seen from 4 s on; twice as far, as by day.
        assert_eq!((first(148.0, 0.8, false), drawn_from(125.5, 4.0, 125.5, 148.0, 0.8), drawn_from(125.5, 6.0, 125.5, 148.0, 0.8)), (125.5, (185.5, false), (300.0, true)));
        assert_eq!(first(220.0, 2.0, false), 102.5);
    }

    #[test]
    fn a_car_is_held_while_it_is_parked_and_loose_while_it_drives() {
        let k = |t: f32, x: f32, z: f32| [t, x, 0.0, z, 0.0, 0.0, 0.0];
        let one = Car { kind: Kind::Car, model: 1, outfit: 0, look: Vec::new(), keys: vec![k(0.0, 0.0, 1.0), k(5.0, 0.1, 1.0), k(5.0, 9.0, 1.0), k(9.0, 90.0, 1.0), k(9.0, 90.0, -150.0), k(20.0, 90.0, -150.0)], does: Vec::new(), seats: Vec::new(), lamps: Vec::new(), whole: false, stays: false, tall: 0.0, nobody: false, fine: Fine::default() };
        assert!(one.drives());
        assert_eq!([-1.0, 0.0, 4.9, 5.0, 8.9, 9.0, 15.0, 30.0].map(|t| one.parked(t)), [true, true, true, false, false, true, true, true]);
    }

    #[test]
    fn what_stays_as_it_is_is_left_alone_until_it_moves() {
        let k = |t: f32, x: f32| [t, x, 0.0, 0.0, 0.0, 0.0, 0.0];
        let one = Car { kind: Kind::Car, model: 1, outfit: 0, look: Vec::new(), keys: vec![k(1.0, 0.0), k(5.0, 0.0), k(5.0, 9.0), k(7.0, 9.0), k(9.0, 90.0)], does: Vec::new(), seats: Vec::new(), lamps: Vec::new(), whole: false, stays: false, tall: 0.0, nobody: false, fine: Fine::default() };
        assert_eq!([0.0, 1.0, 4.0, 5.0, 7.0, 8.0, 9.0].map(|t| one.still_until(t)), [1.0, 5.0, 5.0, 7.0, 7.0, 8.0, f32::INFINITY]);
        // An indicator comes on at 2 and off at 3; it brakes from 5.5 to 6.
        let lit = Car { lamps: vec![(2.0, [false, false, true, false]), (3.0, [false; 4]), (5.5, [false, true, false, false]), (6.0, [false; 4])], ..one };
        assert_eq!([1.0, 2.0, 3.0, 5.6, 6.0, 9.0].map(|t| lit.nothing_until(t)), [2.0, 3.0, 5.0, 5.6, 7.0, f32::INFINITY]);
    }

    #[test]
    fn who_is_not_there_waits_where_it_is_dry() {
        let one = |keys: Vec<[f32; 7]>| Car { kind: Kind::Person, model: 1, outfit: 0, look: Vec::new(), keys, does: Vec::new(), seats: Vec::new(), lamps: Vec::new(), whole: false, stays: false, tall: 0.0, nobody: false, fine: Fine::default() };
        let k = |x: f32, z: f32| [0.0, x, 7.0, z, 0.0, 0.0, 0.0];
        let all = [one(vec![k(10.0, -150.0), k(20.0, 3.0), k(90.0, 3.0)]), one(vec![k(21.0, 3.0)]), one(vec![k(200.0, 3.0)]), one(vec![k(40.0, 3.0)]), one(vec![k(60.0, -150.0)])];
        let dry = Dry::of(all.iter(), |p| p[0] > 100.0 || p[0] < 15.0);
        assert_eq!(dry.places, [[20.0, 7.0], [40.0, 7.0]]);
        // (whose own place is dry stays there; who would be in the water goes elsewhere)
        assert_eq!([dry.near([60.0, 7.0], 0), dry.near([10.0, 7.0], 0), dry.near([10.0, 7.0], 3)], [[60.0, 7.0], [20.0, 7.0], [40.0, 7.0]]);
    }

    #[test]
    fn what_is_beside_or_behind_the_camera_is_out_of_the_picture() {
        let north = [0.0, 0.0, 0.0, 1.0];
        assert_eq!([[0.0, 100.0], [80.0, 100.0], [100.0, 20.0], [0.0, -100.0], [0.0, -70.0]].map(|[x, y]| out_of_picture(north, [x, y, 0.0])), [false, false, true, true, false]);
        assert!(!out_of_picture([0.0; 4], [0.0, -100.0, 0.0]));
    }

    #[test]
    fn what_is_drawn_is_one_line_and_says_what_is_not_known() {
        assert_eq!(draws_line("start", [1.25, 1.0, 8857.0, 22500.0], Some(7000.0), [(540, 63, 412.4), (300, 21, 180.0)]), "bench route: draws at the start: view distance 1.250, the build's setting 1.000; the picture ends at 7000 m; buildings 8857 of 22500; cars 540, 63 in the picture, the farthest 412 m away; people 300, 21 in the picture, the farthest 180 m away");
        assert!(draws_line("end", [-1.0; 4], None, [(0, 0, 0.0); 2]).starts_with("bench route: draws at the end: view distance not known, the build's setting not known; the picture ends at not known m; buildings not known of not known;"));
    }

    #[test]
    fn who_jogs_has_the_time_to_set_off() {
        assert_eq!([0.0, 1.0, 1.4, 2.6].map(astray), [2.5, 2.5, 3.5, 6.5]);
    }

    #[test]
    fn who_waits_under_the_ground_is_held_there() {
        let camera = Some([0.0, 0.0, 20.0]);
        let on = |z| by_themselves(camera, [10.0, 0.0, z]);
        assert_eq!([on(1.0), on(HIDDEN - 50.0), by_themselves(camera, [ALIVE + 1.0, 0.0, 20.0]), by_themselves(None, [0.0; 3])], [true, false, false, false]);
    }

    #[test]
    fn what_was_recorded_before_the_timing_goes_on_into_it() {
        assert_eq!([9.0, 7.0, 2.0, 0.0].map(|rest| before(7.0, 0.0, rest)), [(-7.0, 0.0), (-7.0, 0.0), (-2.0, 0.0), (0.0, 0.0)]);
        assert_eq!([9.0, 2.0].map(|rest| before(0.0, 0.0, rest)), [(0.0, 5.0), (0.0, 2.0)]);
    }

    fn car(keys: &[[f32; 7]]) -> Car {
        Car { kind: Kind::Car, model: 0xDEAD_BEEF_0000_0001, outfit: 0, look: Vec::new(), keys: keys.to_vec(), does: Vec::new(), seats: Vec::new(), lamps: Vec::new(), whole: false, stays: false, tall: 0.0, nobody: false, fine: Fine::default() }
    }

    #[test]
    fn a_slow_game_is_not_asked_twice() {
        let at = |s: u64| Instant::now() + Duration::from_secs(s);
        let (start, two) = (at(0), Duration::from_secs(2));
        assert!(!lost(at(4), start, None, two) && lost(at(6), start, None, two));   // (none has come yet)
        assert!(!lost(at(8), start, Some(at(7)), two) && lost(at(10), start, Some(at(7)), two));
        assert!(!lost(at(8), at(7), Some(at(1)), two));
    }

    #[test]
    fn traffic_lights_are_as_recorded() {
        let mut to = Vec::new();
        moved_on(&mut to, 0.0, &[[7, 100, 60_000], [9, 5_000, 40_000]]);
        moved_on(&mut to, 1.0, &[[7, 59_900, 60_000], [9, 5_010, 40_000]]);   // (round the end of its cycle: the same place)
        moved_on(&mut to, 12.0, &[[7, 8_100, 60_000], [3, 1, 40_000]]);
        assert_eq!(to.iter().map(|j| (j.id, j.from, j.at)).collect::<Vec<_>>(), [(7, 0.0, 100), (9, 0.0, 5_000), (7, 12.0, 8_100), (3, 12.0, 1)]);
        assert_eq!(lights_at(&to, 11.9), [[7, 100], [9, 5_000], [3, 1]]);
        assert_eq!(lights_at(&to, 12.0), [[7, 8_100], [9, 5_000], [3, 1]]);
    }

    /// The game has 4096 holds on tasks and stops when they are used up: ours come round again, and none too soon.
    #[test]
    fn holds_on_tasks_come_round_again() {
        unsafe extern "C" {
            fn ltl_task_holder() -> *mut u64;
        }
        let first: Vec<_> = (0..2048).map(|_| unsafe { ltl_task_holder() }).collect();
        assert_eq!(first.iter().collect::<std::collections::HashSet<_>>().len(), 2048);
        assert!(first.iter().all(|&p| p as usize % 16 == 0 && unsafe { ltl_task_holder() } == p));
    }

    #[test]
    fn people_walk_the_way_they_go() {
        let k = |t: f32, x: f32, y: f32| [t, x, y, 0.0, 0.0, 0.0, 0.0];
        // (stands, goes north at 1.2 m/s, then east, stands)
        let c = car(&[k(1.0, 0.0, 0.0), k(5.0, 0.0, 0.0), k(10.0, 0.0, 6.0), k(15.0, 6.0, 6.0), k(20.0, 6.0, 6.0)]);
        let on = |t: f32| c.going(t, 0.0, c.at(t).0);
        assert_eq!((on(0.0), on(2.0), on(30.0)), ([0.0; 2], [0.0; 2], [0.0; 2]));
        assert!((on(7.0)[1] - 1.2).abs() < 0.001 && (on(12.0)[0] - 1.2).abs() < 0.001);
        // (two seconds before 7.0 they are where they were at 5.0, and go on at their own speed)
        let before = c.on_the_way(7.0, 2.0).0;
        assert!(apart(before, c.at(5.0).0) < 0.001 && (c.going(7.0, 2.0, before)[1] - 1.2).abs() < 0.001 && (c.going(7.0, 5.0, c.on_the_way(7.0, 5.0).0)[1] - 1.2).abs() < 0.001 && c.on_the_way(7.0, 0.0) == c.at(7.0));
        // (a metre behind: faster)
        assert!((c.going(6.0, 0.0, [0.0, 0.2, 0.0])[1] - 1.7).abs() < 0.001);
        let (mut told, mut words) = (None, Vec::new());
        for n in 0..80 {
            if let Some(new) = gait(told, on(n as f32 / 4.0)) {
                told = new;
                words.push(new.is_some());
            }
        }
        assert_eq!((words.first(), words.last(), told), (Some(&true), Some(&false), None));
        assert!(words.len() <= 12, "told again and again: {}", words.len());
        assert!(!c.rides() && car(&[k(0.0, 0.0, 0.0), k(1.0, 8.0, 0.0)]).rides());
        // (a start in the middle of a walk is at full speed)
        assert!((car(&[k(0.0, 0.0, 0.0), k(9.0, 9.0, 0.0)]).going(0.0, 0.0, [0.0; 3])[0] - 1.0).abs() < 0.001);
    }

    #[test]
    fn people_do_what_was_written_down_for_them() {
        let does = |from, what, yaw| Does { from, what, at: [1.0, 2.0, 3.0], yaw };
        let mut seen = Vec::new();
        for new in [does(0.0, 0, 0.0), does(0.2, 7, 1.0), does(0.4, 7, 2.0), does(5.0, 0, 0.0), does(9.0, 8, 0.5)] {
            then(&mut seen, new);
        }
        assert_eq!(seen, [does(0.2, 7, 2.0), does(5.0, 0, 0.0), does(9.0, 8, 0.5)]);
        let person = Car { kind: Kind::Person, does: seen.clone(), ..car(&[[0.0; 7]]) };
        assert_eq!([0.0, 0.2, 4.9, 5.0, 30.0].map(|t| person.doing(t).map_or(0, |d| d.what)), [0, 7, 7, 0, 8]);
        assert_eq!([0.0, 4.0, 5.0, 30.0].map(|t| person.does_soon(t, 8.0)), [vec![7], vec![7, 8], vec![8], vec![8]], "asked for in time, and given back when it is over");
        assert_eq!(crate::bench::cars_of(&(String::from("traffic fixed\n") + &person.lines() + "zone a 1\np 0 0 0 0 0 0\np 1 0 0 0 0 0\n")).unwrap(), [person]);
    }

    #[test]
    fn every_car_that_drives_has_its_own_driver() {
        let k = |t: f32, x: f32| [t, x, 0.0, 0.0, 0.0, 0.0, 0.0];
        let person = |model, outfit| Car { kind: Kind::Person, model, outfit, ..car(&[k(0.0, 0.0)]) };
        let cars = [car(&[k(0.0, 0.0), k(9.0, 90.0)]), car(&[k(0.0, 0.0)]), person(5, 50), car(&[k(0.0, 0.0), k(9.0, 90.0)]), person(6, 60), car(&[k(0.0, 5.0), k(9.0, 90.0)])];
        let view = vec![[4.0, 0.0, 1.0, 0.0]];
        let got: Vec<_> = drivers(&cars, &view).iter().map(|d| (d.car, d.model, d.outfit)).collect();
        let full = [Car { look: vec![7, u32::MAX, 0, 9], seats: vec![(-1, 8, 80), (0, 9, 90)], ..car(&[k(0.0, 0.0)]) }];
        assert_eq!(drivers(&full, &view).iter().map(|d| (d.car, d.seat, d.model, d.outfit)).collect::<Vec<_>>(), [(0, -1, 8, 80), (0, 0, 9, 90)]);
        assert_eq!(crate::bench::cars_of(&(String::from("traffic fixed\n") + &full[0].lines() + "zone a 1\np 0 0 0 0 0 0\np 1 0 0 0 0 0\n")).unwrap(), full);
        assert_eq!(got, [(5, 5, 50)], "one behind the camera has none, as in the game");
        let far = |x: f32| [vec![[x, 0.0, 1.0, 0.0]]].map(|v| drivers(&cars, &v).len())[0];
        assert_eq!([far(-40.0), far(-60.0)], [3, 0]);
        assert!(drivers(&cars[..2], &view).is_empty(), "a route without people has nobody to look like");
    }

    #[test]
    fn a_car_is_under_way_only_while_it_goes_somewhere() {
        let k = |t: f32, x: f32| [t, x, 0.0, 0.0, 0.0, 0.0, 0.0];
        let c = car(&[k(0.0, 0.0), k(5.0, 0.0), k(9.0, 40.0)]);
        assert_eq!([1.0, 6.0, 9.0].map(|t| c.under_way(t)), [false, true, false], "at a red light, on the way, at the end of it");
        assert!(!car(&[k(0.0, 0.0), k(0.2, 0.3), k(0.4, 0.0)]).under_way(0.0), "one that rocks where it stands");
    }

    #[test]
    fn a_speed_becomes_the_games_measure() {
        let speeds = [0.4, 0.8, 1.2, 1.6, 2.4, 3.2, 3.6, 4.0];
        assert!((blend_ratio(&speeds, 1.0) - 0.625).abs() < 0.001 && (blend_ratio(&speeds, 1.6) - 1.0).abs() < 0.001);
        assert_eq!(blend_ratio(&speeds, 9.0), 2.0);
        assert_eq!(blend_ratio(&[0.0; 8], 1.4), 1.0, "a game that has no answer");
    }

    unsafe extern "C" {
        fn ltl_vehicles_walk(pool: *const u64, handle: *const (), near_to: *const f32, radius: f32, out: *mut Entity, most: i32) -> i32;
    }

    // The handle of a made-up vehicle: its number, which stands in its first bytes.
    extern "win64" fn its_number(vehicle: *const u64, out: *mut u64, _kind: u32) {
        unsafe { *out = *vehicle };
    }

    #[test]
    fn the_vehicles_near_a_place_are_found_in_the_games_list() {
        const SIZE: usize = 0x100;
        let mut all = vec![0u8; 5 * SIZE];
        // number, kind of thing, x in the cell, cell: 1 near, 2 in the next cell but near, 3 far, 4 not a vehicle, 5 not in use.
        for (i, (number, kind, x, cell)) in [(1u64, 2u8, 30.0f32, 0i16), (2, 2, 3.0, 1), (3, 2, 3.0, 9), (4, 3, 30.0, 0), (5, 2, 30.0, 0)].into_iter().enumerate() {
            let v = &mut all[i * SIZE..][..SIZE];
            v[..8].copy_from_slice(&number.to_le_bytes());
            v[0x20] = 1;
            v[0x30] = kind;
            v[0x70..0x74].copy_from_slice(&x.to_le_bytes());
            v[0x7C..0x7E].copy_from_slice(&cell.to_le_bytes());
        }
        let flags = [0x1_FFFFu32, 0x1_FFFF, 0x1_FFFF, 0x1_FFFF, 0x1_FFFE];
        let pool = [all.as_ptr() as u64, SIZE as u64 | 5 << 32, 4, 0, 0, flags.as_ptr() as u64, 0x1_FFFF];
        let mut out = [[0u64; 2]; 8];
        let n = unsafe { ltl_vehicles_walk(pool.as_ptr(), its_number as *const (), [32.0f32, 0.0, 0.0].as_ptr(), 10.0, out.as_mut_ptr(), 8) };
        assert_eq!((n, out[0][0], out[1][0]), (2, 1, 2));
    }

    unsafe extern "C" {
        fn ltl_game_at(base: u64);
        #[cfg(target_os = "linux")]
        fn ltl_outfit(model: u64, outfit: u32, out: *mut u32) -> i32;
    }

    /// Where the made-up program keeps pointers that look like generators from afar, in its data.
    const POINTERS: [usize; 3] = [0x218, 0x2C0, 0x2C8];

    /// Where its data has the pointer to the ready-made scenes, and the shore waves (behind them the number they begin at).
    const SCENES: usize = 0x1C0;
    const WAVES: usize = 0x1D0;

    /// A made-up program with the places of `ltl_same` in its code: (it, where its data begins).
    const BORROWS: usize = 0x1900;
    const RAND: usize = BORROWS + 0xA8;

    /// After [`what_the_game_does_by_chance_is_held_and_let_go`] has the made-up program: the picture's grain goes by the frame.
    fn the_noise_of_a_picture_is_the_same_in_the_same_frame(base: usize, data: usize) {
        let slot = || unsafe { ((base + RAND) as *const u64).read_volatile() };
        let frame = |n: u32| unsafe { ((base + data + 0x2A4) as *mut u32).write_volatile(n) };
        let ask = || unsafe { std::mem::transmute::<u64, extern "win64" fn() -> i32>(slot())() };
        chance(5);
        leave("noise");
        assert_eq!((unsafe { ltl_noise(1) }, slot()), (1, 0x1234_5678), "left to the game");
        leave("");
        assert_eq!(unsafe { ltl_noise(1) }, 1);
        assert!(slot() != 0x1234_5678);
        // (two runs whose timing begins at another frame)
        let run = |from: u32| {
            frame(from);
            same_tick(true, false);
            (0..40).map(|n| { frame(from + n); (ask(), ask()) }).collect::<Vec<_>>()
        };
        let (one, other) = (run(6400), run(128));
        assert_eq!(one, other);
        assert!(one.iter().all(|&(a, b)| a != b && (0..=0x7FFF).contains(&a) && (0..=0x7FFF).contains(&b)));
        assert!(one.windows(2).all(|w| w[0] != w[1]), "each frame has its own grain");
        assert_eq!((unsafe { ltl_noise(0) }, slot()), (1, 0x1234_5678));
        assert_eq!(unsafe { ltl_noise(0) }, 1);
        unsafe { ltl_same(0, 0) };
    }

    /// The two known calls that pick somebody's pose, and what they call.
    const PICKS: [usize; 2] = [0x1682, 0x16C0];
    /// One more call of it, with nothing around it that is known.
    const PICKS_TOO: usize = 0x16E6;
    /// Where it asks who is close by, and what it asks then.
    const PICKS_NEAR: usize = 0x1710;
    const NEAR: usize = 0x1740;
    /// Its draw of chance, and the function that draws (this one says 7).
    const PICKS_DRAW: usize = 0x1760;
    const DRAW: usize = 0x1780;
    const PICKER: usize = 0x1700;

    /// The same made-up program: a person's pose is drawn from their own number, wherever the game's generator is.
    #[cfg(target_os = "linux")]
    fn poses_go_by_the_person_and_the_time(base: usize, data: usize) {
        unsafe extern "C" {
            fn mprotect(at: *mut u8, size: usize, how: i32) -> i32;
            fn ltl_poses(on: i32) -> i32;
        }
        assert_eq!(unsafe { mprotect(base as *mut u8, 0x2000, 7) }, 0);
        let calls = [PICKS[0] + 14, PICKS[1] + 10, PICKS_TOO, PICKS_NEAR + 22, PICKS_DRAW + 9].map(|at| base + at);
        let leads = || calls.map(|call| (call as i64 + 5 + i64::from(unsafe { ((call + 1) as *const i32).read_unaligned() })) as usize);
        let draw = |v: u64| unsafe { ((base + data + 8) as *mut u64).write_volatile(v) };
        let clock = |ms: u32| unsafe { ((base + data + 88) as *mut u32).write_volatile(ms) };
        let (names, was) = ([0xAB_CDEFu32; 2], [base + PICKER, base + PICKER, base + PICKER, base + NEAR, base + DRAW]);
        let list = [names.as_ptr() as u64];
        let poses = [0u64, list.as_ptr() as u64, 1];
        chance(5);
        leave("poses");
        assert_eq!((unsafe { ltl_poses(1) }, leads()), (1, was), "left to the game");
        leave("");
        assert_eq!(unsafe { ltl_poses(1) }, 1);
        let ours = leads();
        assert!(ours[0] == ours[1] && ours[1] == ours[2] && ours[3] != was[3]);
        let close_by = |at: usize| unsafe { std::mem::transmute::<usize, extern "win64" fn() -> i32>(at)() };
        assert_eq!((close_by(was[3]), close_by(ours[3])), (4, 0), "nobody's own pose is left out");
        let drawn = |to: f32| unsafe { std::mem::transmute::<usize, extern "win64" fn(f32, f32) -> f32>(ours[4])(0.0, to) };
        let pick = |own: u16| {
            let mut person = [0u8; 0x100];
            person[0x30] = 3;
            person[0xF8..0xFA].copy_from_slice(&own.to_le_bytes());
            let about = [0, 0, 0, 0, person.as_ptr() as u64];
            draw(0x77);
            unsafe { std::mem::transmute::<usize, extern "win64" fn(*const u64, *const u64) -> u64>(ours[0])(about.as_ptr(), poses.as_ptr()) }
        };
        clock(1000);
        same_tick(true, false);
        let waits = pick(20);
        assert!(waits != 0x77 && waits == pick(20) && waits != pick(21));
        let own = |n: u16| { pick(n); draw(0x1234_5678); drawn(4.0) };
        assert!((0.0..4.0).contains(&own(20)) && own(20) == own(20) && own(20) != own(21), "whatever else draws in between");
        assert_eq!(drawn(4.0), 7.0, "each number is for one pick");
        assert_eq!(pick(0x8000), 0x77, "one whose number is not known is left to the game");
        assert_eq!(drawn(4.0), 7.0);
        // (two runs that begin at another time)
        let run = |from: u32| {
            clock(from);
            same_tick(false, false);
            let all = [0, 9_000, 10_000, 25_000].map(|ms| { clock(from + ms); pick(20) });
            same_tick(true, false);
            all
        };
        let one = run(40_000);
        assert_eq!(one, run(123_456));
        assert!(one[0] == one[1] && one[1] != one[2] && one[2] != one[3], "another pose now and then");
        assert_eq!((unsafe { ltl_poses(0) }, leads()), (1, was));
        assert_eq!(unsafe { ltl_poses(0) }, 1);
        unsafe { ltl_same(0, 0) };
    }

    /// Where a script's place is made, what makes it, and the lock.
    const PLACE_MADE: usize = 0x14D0;
    const MAKER: usize = 0x1570;
    const LOCK: usize = 0x2D0;

    /// The same made-up program: a script's place is made while the lock is held, and only then.
    #[cfg(target_os = "linux")]
    fn a_place_is_made_under_the_lock(base: usize, data: usize) {
        let call = base + PLACE_MADE + 10;
        let make = || {
            let to = (call as i64 + 5 + i64::from(unsafe { ((call + 1) as *const i32).read_unaligned() })) as usize;
            unsafe { std::mem::transmute::<usize, extern "win64" fn(u64, u64) -> u64>(to)(0x100, 0x20) }
        };
        let held = || unsafe { ((base + data + LOCK) as *const u32).read_volatile() };
        assert_eq!(make(), 0x120, "the game's own way has no lock");
        assert_eq!((unsafe { ltl_places_guarded(1) }, make(), held()), (1, 0x121, 0));
        assert_eq!((unsafe { ltl_places_guarded(1) }, make(), held()), (1, 0x121, 0));
        assert_eq!((unsafe { ltl_places_guarded(0) }, make()), (1, 0x120));
    }

    #[test]
    fn who_walks_beside_somebody_goes_through_them() {
        let at = |x: f32| [x, 0.0, 0.0];
        let people = [(at(0.0), true), (at(1.0), true), (at(1.9), false), (at(2.2), false), (at(9.0), true)];
        assert_eq!(close(&people), [(0, 1), (1, 2), (1, 3)]);
        assert_eq!(close(&[(at(0.0), false), (at(0.5), true)]), [(1, 0)]);
        assert!(close(&[]).is_empty());
    }

    fn program() -> (&'static mut [u8], usize) {
        const CODE: usize = 0x200;
        const DATA: usize = 0x800;
        // (it begins on a page of its own, as a game does)
        let b = Box::leak(vec![0u8; 0x3000].into_boxed_slice());
        let to_page = (b.as_ptr() as usize).wrapping_neg() % 0x1000;
        let b = &mut b[to_page..][..0x2000];
        let word = |b: &mut [u8], at: usize, v: u32| b[at..at + 4].copy_from_slice(&v.to_le_bytes());
        word(b, 0x3C, 0x40);
        // (three parts, whose headers follow the 24 bytes at once: code, data, more code)
        b[0x46] = 3;
        for (i, (size, at, what)) in [(0x600, CODE, 0x2000_0000), (0x380, DATA, 0xC000_0000), (0x800, 0x1000, 0x2000_0000)].into_iter().enumerate() {
            word(b, 0x58 + i * 40 + 8, size);
            word(b, 0x58 + i * 40 + 12, at as u32);
            word(b, 0x58 + i * 40 + 36, what);
        }
        // The functions it borrows: two lists of them, and the second one's second is rand.
        for (at, v) in [(0, 0x5A4D), (0x40, 0x4550), (0x58, 0x20B), (0x90, 0x2000), (0xD0, BORROWS as u32)] {
            word(b, at, v);
        }
        for (i, (names, slots)) in [(0x40, 0x60), (0x80, 0xA0)].into_iter().enumerate() {
            word(b, BORROWS + i * 20, (BORROWS + names) as u32);
            word(b, BORROWS + i * 20 + 16, (BORROWS + slots) as u32);
        }
        word(b, BORROWS + 0x40, (BORROWS + 0xC0) as u32);
        word(b, BORROWS + 0x80, 7);
        word(b, BORROWS + 0x84, 0x8000_0000);
        word(b, BORROWS + 0x88, (BORROWS + 0xD0) as u32);
        b[BORROWS + 0xC2..][..6].copy_from_slice(b"srand\0");
        b[BORROWS + 0xD2..][..5].copy_from_slice(b"rand\0");
        b[RAND..RAND + 8].copy_from_slice(&0x1234_5678u64.to_le_bytes());
        // Each place: where, its bytes, and what each number in them leads to: (at, the end it counts from, target).
        let seed = 0x700;
        let places: [(usize, &str, &[(usize, usize, usize)]); 37] = [
            (0x200, "80 3D 0 0 0 0 01 0F 85 98 00 00 00 8B 05 0 0 0 0 3B 05 0 0 0 0 0F 8D 86 00 00 00", &[(2, 7, DATA)]),
            (0x280, "80 3D 0 0 0 0 01 75 DA B9 14 00 00 00 31 D2 41 B0 01 41 B1 01 E8 0 0 0 0", &[(2, 7, DATA + 1)]),
            (0x300, "C5 FA 10 05 0 0 0 0 C5 F8 2E 05 0 0 0 0 76 CB 48 8B 0D 0 0 0 0 C5 FA 10 15", &[(12, 16, DATA + 4)]),
            (0x380, "8B 3F 48 8D 0D 0 0 0 0 89 FA E8 0 0 0 0 48 8D 0D 0 0 0 0 89 FA E8 0 0 0 0", &[(5, 9, DATA + 8), (12, 16, seed)]),
            (0x400, "48 83 EC 28 48 8D 0D 0 0 0 0 BA 01 00 00 00 E8 0 0 0 0 48 8D 0D 0 0 0 0 BA 01 00 00 00 E8 0 0 0 0", &[(24, 28, DATA + 16), (34, 38, 0x740)]),
            (0x480, "E8 0 0 0 0 C5 FA 10 3D 0 0 0 0 C5 FA 10 05 0 0 0 0 C5 F8 28 CF E8 0 0 0 0 C5 FA 11 05", &[(17, 21, DATA + 0x100)]),
            (0x500, "C4 E3 71 21 C0 10 C5 F8 13 05 0 0 0 0 C5 F8 28 05", &[(10, 14, DATA + 0x110)]),
            (0x540, "C5 F0 58 CB C5 F0 16 C0 C5 F8 11 05 0 0 0 0 48 81 C4 78 01 00 00", &[(12, 16, DATA + 64)]),
            (0x580, "8B 0D 0 0 0 0 E8 0 0 0 0 3D 10 27 00 00 0F 82", &[(2, 6, DATA + 80)]),
            (0x5C0, "8B 05 0 0 0 0 89 86 20 02 00 00 B8 FF FF FF FF 48 C7 86 10 02 00 00", &[(2, 6, DATA + 88)]),
            (seed, "83 FA 01 89 D0 C4 63 7B F0 C2 10 83 D0 00 41 31 D0 48 69 C0 A7 FA DC 5C 4C 01 C0 48 89 01 C3", &[]),
            (0x600, "C5 FA 10 0D 0 0 0 0 C5 FA 10 05 0 0 0 0 C4 E2 79 18 15 0 0 0 0 C5 FA 10 1D 0 0 0 0 C5 F2 5C C8", &[(4, 8, DATA + 96), (12, 16, DATA + 100)]),
            (0x640, "8B 05 0 0 0 0 3B 05 0 0 0 0 72 23", &[(2, 6, DATA + 104)]),
            (0x660, "C5 CA 59 0D 0 0 0 0 C5 F8 28 05 0 0 0 0 C5 FB 10 3D 0 0 0 0 C5 7A 10 05 0 0 0 0 48 8D 0D 0 0 0 0", &[(35, 39, DATA + 112)]),
            (0x6A0, "C5 CA 59 0D 0 0 0 0 C5 F8 28 05 0 0 0 0 48 8D 0D 0 0 0 0 4C 8D 44 24 20", &[(19, 23, DATA + 128)]),
            (0x6E0, "89 05 0 0 0 0 89 0D 0 0 0 0 48 83 C4 40 5B", &[(8, 12, DATA + 152)]),
            // (where the wind's is set, the one of 16 bytes is too)
            (0x426, "C5 F8 28 05 0 0 0 0", &[(4, 8, DATA + 0x2F0)]),
            (0x440, "C5 F8 29 05 0 0 0 0 48 83 C4 28 C3", &[(4, 8, DATA + 0x200)]),
            (0x1000, "C4 E3 79 08 C2 0B C5 E8 C2 C8 01 C5 E8 5C C0 C5 FB 10 15 0 0 0 0 C5 F0 54 CB C5 F8 58 C1 C4 E2 79 18 0D 0 0 0 0 C5 F8 13 05 0 0 0 0", &[(44, 48, DATA + 0x210)]),
            (0x1085, "48 29 C8 48 89 F1 C4 E1 AA 2A C0 C5 FA 59 3D 0 0 0 0", &[(15, 19, DATA + 0x2E0)]),
            // (its clocks, right behind: the scripts' and two others; the shaders are told the last one's frames)
            (0x1098, "48 8D 0D 0 0 0 0 48 8D 0D 0 0 0 0 48 8D 0D 0 0 0 0 48 8D 0D 0 0 0 0 8B 05 0 0 0 0", &[(3, 7, DATA + 88), (10, 14, DATA + 0x280), (17, 21, DATA + 0x2A0), (24, 28, DATA + 0x280), (30, 34, DATA + 0x2A4)]),
            // (the wind's is set through a function that only calls it, as in the game)
            (0x740, "56 48 83 EC 20 48 89 CE E8 0 0 0 0 48 89 F0 48 83 C4 20 5E C3", &[(9, 13, seed)]),
            (0x760, "84 C0 74 0F 48 8B 05 0 0 0 0 8A 80 50 01 00 00 EB 02 31 C0 48 83 C4 28 C3", &[(7, 11, DATA + SCENES)]),
            (0x780, "74 31 C4 E2 79 18 05 0 0 0 0 C5 F8 11 05 0 0 0 0 E8 0 0 0 0 48 8D 15 0 0 0 0 B9 FD 01 00 00", &[(7, 11, DATA + WAVES + 16), (15, 19, DATA + WAVES)]),
            // (somebody's pose is picked: is it still right, and as they begin; the picker here gives back the main generator)
            (PICKS[0], "45 31 C9 4D 89 E0 41 C7 04 24 FF FF FF FF E8 0 0 0 0 41 8B 2C 24 41 BF FF FF FF FF", &[(15, 19, PICKER)]),
            (PICKS[1], "45 31 C9 41 C7 00 FF FF FF FF E8 0 0 0 0 84 C0 74 3F 48 89 3E 48 8D 0D 0 0 0 0", &[(11, 15, PICKER)]),
            (PICKS_TOO, "E8 0 0 0 0", &[(1, 5, PICKER)]),
            (PICKS_NEAR, "48 89 44 24 28 C6 44 24 38 01 C7 44 24 20 04 00 00 00 C5 F8 29 02 E8 0 0 0 0 85 C0 0F 8F", &[(23, 27, NEAR)]),
            (NEAR, "B8 04 00 00 00 C3", &[]),
            (PICKS_DRAW, "C4 C1 7A 10 8F 04 04 00 00 E8 0 0 0 0 48 8B 44 24 70", &[(10, 14, DRAW)]),
            (DRAW, "B8 00 00 E0 40 C5 F9 6E C0 C3", &[]),
            (PICKER, "48 8B 05 0 0 0 0 C3", &[(3, 7, DATA + 8)]),
            // (a place that a script makes, one that the game adds, and what they call; the lock is 1 while somebody has it, and a place made is what it is then)
            (PLACE_MADE, "44 89 C5 49 89 CE C5 F8 29 02 E8 0 0 0 0 48 85 C0 0F 84", &[(11, 15, MAKER)]),
            (0x1480, "4C 8D 3D 0 0 0 0 4C 8D 74 24 40 4C 89 F9 C4 C1 78 29 0E C4 C1 78 29 46 10 E8 0 0 0 0 48 8B 4B 38 4C 89 F2 49 89 F8 E8 0 0 0 0 4C 89 F9 48 89 C7 E8 0 0 0 0", &[(3, 7, DATA + LOCK), (27, 31, 0x1580), (53, 57, 0x1590)]),
            (MAKER, "48 8B 05 0 0 0 0 48 01 C8 48 01 D0 C3", &[(3, 7, DATA + LOCK)]),
            (0x1580, "C7 01 01 00 00 00 C3", &[]),
            (0x1590, "C7 01 00 00 00 00 C3", &[]),
        ];
        for (at, bytes, numbers) in places {
            for (i, x) in bytes.split(' ').enumerate() {
                b[at + i] = u8::from_str_radix(x, 16).unwrap();
            }
            for &(n, end, to) in numbers {
                word(b, at + n, (to as i32 - (at + end) as i32) as u32);
            }
        }
        let mut put = |at: usize, bytes: &str, numbers: &[(usize, usize)]| {
            for (i, x) in bytes.split(' ').enumerate() {
                b[at + i] = u8::from_str_radix(x, 16).unwrap();
            }
            for &(n, to) in numbers {
                word(b, at + n, (to as i32 - (at + n + 4) as i32) as u32);
            }
        };
        // Nine parts of the game that draw, in two of the ways its code has: each takes a generator, multiplies its lower half and puts
        // the sum back; and one that only takes it.
        for i in 0..10usize {
            let g = DATA + 0x220 + i * 8;
            let (way, put_back) = match i % 2 {
                0 => ("48 8B 05 0 0 0 0 89 C1 48 C1 E8 20 48 69 C9 A7 FA DC 5C 48 01 C1 48 89 0D 0 0 0 0", 26),
                _ => ("4C 8B 05 0 0 0 0 45 89 C1 49 C1 E8 20 4D 69 C9 A7 FA DC 5C 4D 01 C1 4C 89 0D 0 0 0 0", 27),
            };
            if i < 9 { put(0x1100 + i * 0x40, way, &[(3, g), (put_back, g)]) } else { put(0x1100 + i * 0x40, &way[..way.len() - 17], &[(3, g)]) }
        }
        // Three pointers that the game takes and puts back round a multiplication, each as its code has it. A number in one of them stops
        // the game: seen in the first run in a game (24 Dec 2026). What is multiplied there is the main generator, or no generator at all.
        let main = DATA + 8;
        put(0x1400, "4C 8B 05 0 0 0 0 48 8D 54 24 4C 48 89 C1 4C 89 36 89 7E 08 E8 6E 87 10 FF 48 89 05 0 0 0 0 EB 3F 48 81 C4 A0 00 00 00 5B 5D 5F 5E 41 5E E9 A3 DF 7C 00 8B 15 95 07 36 09 48 8D 74 24 58 48 89 F1 E8 E0 F3 86 03 48 8B 06 69 C8 A7 FA DC 5C 48 C1 E8 20 01 C8",
            &[(3, DATA + POINTERS[0]), (29, DATA + POINTERS[0])]);
        put(0x1500, "48 8B 35 0 0 0 0 48 85 F6 74 15 48 89 F1 E8 79 FF FF FF BA 28 00 00 00 48 89 F1 E8 8C 1B D7 01 B9 28 00 00 00 E8 82 CB F6 01 48 85 C0 0F 85 19 02 00 00 48 89 05 0 0 0 0 48 8B 05 0 0 0 0 89 C1 48 C1 E8 20 48 69 D1 A7 FA DC 5C",
            &[(3, DATA + POINTERS[1]), (55, DATA + POINTERS[1]), (62, main)]);
        put(0x1600, "48 8B 0D 0 0 0 0 48 39 C8 0F 94 C0 48 85 C9 0F 95 C1 84 C8 75 43 48 8B 05 0 0 0 0 89 C1 48 C1 E8 20 48 69 C9 A7 FA DC 5C 48 01 C1 48 89 0D 0 0 0 0 81 E1 FF 7F 00 00 E8 35 00 00 00 66 B9 01 00 E8 EC 4A 2E FC 48 83 3D 54 CE E7 01 00 75 07 48 83 C4 28 5F 5E C3 31 C0 48 89 05 0 0 0 0",
            &[(3, DATA + POINTERS[2]), (26, main), (49, main), (95, DATA + POINTERS[2])]);
        b[DATA + WAVES + 16..][..4].copy_from_slice(&2048.0f32.to_le_bytes());
        b[DATA] = 1;
        b[DATA + 1] = 1;
        b[DATA + 4..DATA + 8].copy_from_slice(&77.0f32.to_le_bytes());
        b[DATA + 64..DATA + 80].fill(1);
        b[DATA + 0x100..DATA + 0x1B0].fill(1);
        b[DATA + 96..DATA + 160].fill(1);
        b[DATA + 88..DATA + 92].copy_from_slice(&4321u32.to_le_bytes());
        (b, DATA)
    }

    /// The tests that hold a made-up program take turns: the game is one.
    pub(crate) static ONE_GAME: std::sync::Mutex<()> = std::sync::Mutex::new(());

    #[test]
    fn what_the_game_draws_over_the_picture_is_hidden_and_comes_back() {
        let _turn = ONE_GAME.lock().unwrap_or_else(|e| e.into_inner());
        let (b, data) = program();
        const TREE: usize = 0x2E8;
        for (at, bytes) in [
            (0x1700, "48 8B 05 0 0 0 0 48 85 C0 74 0A 39 88 08 04 00 00 0F 95 C0 C3"),
            (0x1720, "8B 79 08 44 0F B7 71 18 48 89 CE 4D 85 F6"),
            (0x1740, "41 F6 C0 0A 75 4E 8B 56 04 48 89 F1 E8 0 0 0 0 89 C3 44 0F B7 76 28"),
        ] {
            for (i, x) in bytes.split(' ').enumerate() {
                b[at + i] = u8::from_str_radix(x, 16).unwrap();
            }
        }
        b[0x1703..0x1707].copy_from_slice(&((data + TREE) as i32 - 0x1707).to_le_bytes());
        // A part as the game has it: (state, new state), (usual state, which part), its rules, how many, those below, how many.
        let part = |usual: u64| Box::leak(Box::new([0u64, usual, 0x1111, 3 | 4 << 16, 0x2222, 12 | 16 << 16, 0, 0])).as_mut_ptr();
        let see = |p: *mut u64| unsafe { std::array::from_fn::<u64, 8, _>(|i| p.add(i).read_volatile()) };
        let (first, second) = (part(1), part(4));
        let tree = Box::leak(Box::new([0u64; 0x90])).as_mut_ptr();
        let set = |at: *mut u64, v: u64| unsafe { at.write_volatile(v) };
        let the_tree = (b.as_ptr() as usize + data + TREE) as *mut u64;
        unsafe { ltl_game_at(b.as_ptr() as u64) };

        assert_eq!(hide_display(), None, "there is no tree yet");
        set(the_tree, tree as u64);
        assert_eq!(hide_display(), None, "the tree has no root yet");
        set(unsafe { tree.add(4) }, first as u64);
        // (hidden by the game itself, or it was a moment ago: not yet)
        for own in [2, 2 << 32, 8 << 32 | 1] {
            set(first, own);
            assert_eq!((hide_display(), see(first)[1]), (None, 1));
        }
        set(first, 1 << 32 | 1);
        let was = see(first);
        for _ in 0..2 {
            assert_eq!(hide_display(), Some(true));
            let mut hidden = was;
            (hidden[1], hidden[3]) = (2, 4 << 16);
            assert_eq!(see(first), hidden, "usually hidden, no rule, and nothing else touched");
        }
        // (the game loads its display anew: the new root is hidden, and it is the new one that comes back)
        set(unsafe { tree.add(4) }, second as u64);
        let was = see(second);
        assert_eq!(hide_display(), Some(true));
        assert_eq!(see(second)[1], 2);
        unsafe { ltl_display(1) };
        assert_eq!(see(second), was);
        unsafe { ltl_display(1) };
        assert_eq!(see(second), was);
        set(the_tree, 0);
    }

    #[test]
    fn the_sounds_of_hidden_messages_are_silent_and_come_back() {
        let _turn = ONE_GAME.lock().unwrap_or_else(|e| e.into_inner());
        let (b, _) = program();
        let mut put = |at: usize, bytes: &str| {
            for (i, x) in bytes.split(' ').enumerate() {
                b[at + i] = u8::from_str_radix(x, 16).unwrap();
            }
        };
        const ORDER: usize = 0x1700;
        const SHOW: usize = 0x1500;
        const USUAL: usize = 0x15C0;
        const CALL: usize = SHOW + 13 + 23;
        // (the second one is another order of the same form: it stays)
        for (at, number) in [(ORDER, "B2 28 C1 B3 43 AB C3 8E"), (0x1640, "64 61 3E 71 8B DB D2 89")] {
            put(at, "56 48 83 EC 30 83 79 10 00 48 89 CE 0F 88 89 00 00 00");
            put(at + 0x9B, "48 8B 06 48 B9");
            put(at + 0xA0, number);
            put(at + 0xA8, "48 89 08");
        }
        // The game takes a message (rcx) into its list (rdx), and puts the usual sound in where there is none.
        put(SHOW, "56 57 55 48 83 EC 20 48 89 CE 48 89 D7");
        put(SHOW + 13, "B8 01 00 00 00 48 89 F1 F0 0F C1 87 50 14 00 00 FF C0 89 C5 89 46 30 E8 0 0 0 0 48 81 C7 18 14 00 00");
        put(SHOW + 48, "48 83 C4 20 5D 5F 5E C3");
        put(USUAL, "48 83 79 3C 00 75 0E 48 B8 63 86 63 D8 39 E4 A4 C4 48 89 41 3C C3");
        b[CALL + 1..CALL + 5].copy_from_slice(&((USUAL - (CALL + 5)) as i32).to_le_bytes());
        let was = b.to_vec();
        let start = b.as_ptr();
        let now = || (0..was.len()).map(|i| unsafe { start.add(i).read_volatile() }).collect::<Vec<u8>>();
        super::super::tests::may_run(start as *mut u8, was.len());
        unsafe { ltl_game_at(start as u64) };
        let list = Box::leak(Box::new([0u32; 0x600])).as_mut_ptr();
        let show = |sound: [u32; 2]| {
            let mut message = [7u32; 32];
            message[15..17].copy_from_slice(&sound);
            let show: extern "win64" fn(*mut u32, *mut u32) = unsafe { std::mem::transmute(start.add(SHOW)) };
            show(message.as_mut_ptr(), list);
            assert_eq!((message[14], message[17]), (7, 7), "nothing else of it is touched");
            [message[15], message[16]]
        };
        const GIVEN: [u32; 2] = [0xD863_8663, 0xC4A4_E439];
        assert_eq!((show([0, 0]), show([5, 6])), (GIVEN, [5, 6]), "the game as it is");

        for _ in 0..2 {
            assert!(silence_messages());
            let new = now();
            let other: Vec<usize> = (0..was.len()).filter(|&i| new[i] != was[i]).collect();
            assert!(other.iter().all(|i| (ORDER..ORDER + 5).contains(i) || (CALL + 1..CALL + 5).contains(i)), "{other:x?}");
        }
        let before = kept_silent();
        assert_eq!(newly_silent(before, before), None);
        assert_eq!((show([0, 0]), show([5, 6])), ([0, 0], [0, 0]));
        let order: extern "win64" fn(*mut u64) = unsafe { std::mem::transmute(start.add(ORDER)) };
        order(std::ptr::null_mut());
        let after = kept_silent();
        assert_eq!(after, [before[0] + 1, before[1] + 2, 5, 6]);
        assert!(newly_silent(before, after).unwrap().ends_with(": 1 of a script's message sounds, 2 of the messages' own (last 00000005 00000006)"));

        for _ in 0..2 {
            assert_eq!(unsafe { ltl_message_sounds(1) }, 1);
            assert_eq!(now(), was);
        }
        assert_eq!(show([0, 0]), GIVEN);
        assert_eq!(kept_silent(), after);
    }

    #[cfg(target_os = "linux")]
    unsafe extern "C" {
        fn mmap(at: *mut std::ffi::c_void, size: usize, protect: i32, how: i32, file: i32, from: i64) -> *mut u8;
        fn munmap(at: *mut std::ffi::c_void, size: usize) -> i32;
    }

    /// The made-up program in pages of its own (their rights can be changed without touching anything else), and nothing behind them.
    #[cfg(target_os = "linux")]
    fn program_apart() -> &'static mut [u8] {
        let at = unsafe { mmap(std::ptr::null_mut(), 0x3000, 0, 0x22, -1, 0) };   // (private, and no file's)
        assert_eq!(unsafe { munmap(at.add(0x2000).cast(), 0x1000) }, 0);
        super::super::tests::may_run(at, 0x2000);
        let copy = unsafe { std::slice::from_raw_parts_mut(at, 0x2000) };
        copy.copy_from_slice(program().0);
        copy
    }

    /// One that could not be written back stayed ours: the game's own orders were then of our kind for the rest of the run.
    #[test]
    #[cfg(target_os = "linux")]
    fn an_order_that_could_not_be_put_back_is_tried_again() {
        let _turn = ONE_GAME.lock().unwrap_or_else(|e| e.into_inner());
        let b = program_apart();
        const PLAIN: usize = 0x1700;
        for (i, x) in "66 41 C7 06 01 00 41 C7 46 04 07 00 00 00 41 C6 46 08 06".split(' ').enumerate() {
            b[PLAIN + i] = u8::from_str_radix(x, 16).unwrap();
        }
        let start = b.as_mut_ptr();
        let kind = unsafe { start.add(PLAIN + 4) };
        unsafe { ltl_game_at(start as u64) };
        assert_eq!((unsafe { ltl_simple(1) }, unsafe { kind.read_volatile() }), (2, 5));
        // (its page in place of another: first one that refuses to be written to, then one that does not)
        let page = |protect: i32, how: i32| assert_eq!(unsafe { mmap(start.add(0x1000).cast(), 0x1000, protect, how | 0x30, -1, 0) }, unsafe { start.add(0x1000) });
        page(1, 1);
        assert_eq!(unsafe { ltl_simple(0) }, 0);
        page(3, 2);
        unsafe { kind.write_volatile(5) };
        assert_eq!((unsafe { ltl_simple(0) }, unsafe { kind.read_volatile() }), (2, 1));
    }

    /// It closed the game: this is asked outside of a guard.
    #[test]
    #[cfg(target_os = "linux")]
    fn code_that_can_not_be_read_is_not_known() {
        let _turn = ONE_GAME.lock().unwrap_or_else(|e| e.into_inner());
        let b = program_apart();
        // (its second part of code goes on to where there is no memory)
        b[0x58 + 2 * 40 + 8..][..4].copy_from_slice(&0x2000u32.to_le_bytes());
        unsafe { ltl_game_at(b.as_ptr() as u64) };
        assert_eq!(unsafe { ltl_outfit(1, 2, [0u32; 3].as_mut_ptr()) }, 0);
    }

    #[test]
    fn what_the_game_does_by_chance_is_held_and_let_go() {
        let _turn = ONE_GAME.lock().unwrap_or_else(|e| e.into_inner());
        let (b, data) = program();
        // (the times the game keeps of its update and its wait for the drawing, and the code that writes and reads them, where nothing else is)
        let free = |b: &[u8], from: usize, to: usize, n: usize| (from..to - n).rev().find(|&at| at % 16 == 0 && b[at - 16..at + n].iter().all(|&x| x == 0)).expect("no room left");
        let (at, kept) = (free(b, 0x1010, 0x1800, 80), free(b, data + 0x310, data + 0x380, 64));
        for (i, x) in "48 8D 05 0 0 0 0 8B 00 B9 CD CC CC CC 4C 8B 05 0 0 0 0 4C 2B 05 0 0 0 0 48 8D 15 0 0 0 0 48 0F AF C8 48 C1 E9 22 0 0 0 0 48 8B 06 48 8D 0D 0 0 0 0 48 89 04 F9 48 83 C4 28 5F 5E C3".split(' ').enumerate() {
            b[at + i] = u8::from_str_radix(x, 16).unwrap();
        }
        for (from, to) in [(3, 16), (17, 8), (24, 0), (53, 24)] {
            b[at + from..][..4].copy_from_slice(&((kept + to) as i32 - (at + from + 4) as i32).to_le_bytes());
        }
        for (i, x) in [(0, 70), (8, 90), (16, 7), (24, 60), (32, 61), (40, 95), (48, 63), (56, 64)] {
            b[kept + i] = x;
        }
        let base = b.as_ptr() as u64;
        let read = |n: usize| unsafe { ((base as usize + data + n) as *const u64).read_volatile() };
        unsafe { ltl_game_at(base) };
        // (known from the first question on: the wait is made shorter before anything is held)
        assert_eq!(unsafe { ltl_clocks_on(0) }, 0);
        assert_eq!(unknown(chance(5)), Vec::<&str>::new());
        let times = super::super::chain::Times { waited: [70, 90], which: 2, updates: [60, 61, 95, 63, 64] };
        assert_eq!(super::super::chain::times(), Some(times), "the game's own times of its update");
        assert_eq!(read(0) as u16, 0, "the makers of people go on");
        assert_eq!(f32::from_bits((read(0) >> 32) as u32), 1e9);
        // (what the game's own function makes of 5)
        assert_eq!((read(8), read(16)), (5 * 0x5CDC_FAA7 + 0x0005_0005, 5 * 0x5CDC_FAA7 + 0x0005_0005));
        // (the drifts begin at nothing, and what stands behind them is left alone)
        let ones = 0x0101_0101_0101_0101u64;
        // (the clouds' first two and last layer and what follows them; the sea and what follows it)
        const DRIFT: [usize; 7] = [0x100, 0x108, 0x110, 0x198, 0x1A0, 64, 72];
        assert_eq!(DRIFT.map(read), [0, 0, 0, 0, ones, 0, ones]);
        assert_eq!(read(80) as u32, 0);
        // (the game goes on by itself: a maker is started again, and all three drift)
        let write = |n: usize, v: u64| unsafe { ((base as usize + data + n) as *mut u64).write_volatile(v) };
        let drift = || {
            write(0, read(0) | 0x0101);
            DRIFT.into_iter().for_each(|n| write(n, ones));
        };
        drift();
        same_tick(true, false);
        assert_eq!(read(0) as u16, 0, "a maker of people that was started again goes on");
        assert_eq!(DRIFT.map(read), [0, 0, 0, 0, ones, 0, ones], "they drift before the timing");
        drift();
        same_tick(false, true);
        assert_eq!(read(0) as u16, 1, "our own cars are ordered and never made");
        same_tick(false, false);
        assert_eq!(read(0) as u16, 0);
        assert_eq!(DRIFT.map(read), [ones; 7], "they stand still in the timed part");
        assert_eq!(read(96), u64::from(1.0f32.to_bits()) * 0x1_0000_0001, "the wind has not one strength");
        assert_eq!([104, 112, 120, 128, 136, 144].map(read), [ones << 32, 0, 0, 0, 0, ones], "the wind's unrest does not begin at nothing");
        assert_eq!(read(80) as u32, 4321, "the third maker's time runs out");
        assert_eq!(read(152), ones << 32, "the game may place groups of people");
        chance(0x0002_0001);
        assert_eq!(read(8), 0x0002_0001 * 0x5CDC_FAA7 + 0x0003_0003);
        unsafe { ltl_same(0, 0) };
        assert_eq!((read(0) as u16, f32::from_bits((read(0) >> 32) as u32)), (0x0101, 77.0));
        assert_eq!(read(152) as u32, 0x0101_0101, "the game may place no groups after it was let go");
        drift();
        same_tick(true, false);
        assert_eq!((read(0) as u16, read(0x110)), (0x0101, ones), "it goes on after it was let go");

        // ---- all the other generators, each with a number of its own, and the one that is only read left alone
        let others = || (0..10).map(|i| read(0x220 + i * 8)).collect::<Vec<_>>();
        chance(5);
        let first = others();
        assert!(first[..9].iter().all(|&n| n != 0) && first[9] == 0, "{first:?}");
        assert!((0..9).all(|i| (0..i).all(|k| first[i] != first[k])), "two generators give the same numbers");
        assert_eq!(POINTERS.map(read), [0; 3], "a number was written over a pointer: the game stops there");
        let kind16 = [read(0x200), read(0x208)];
        assert!(kind16.iter().all(|&n| n != 0));
        // (in the wait before a zone they are not touched each tick, in the timed part at each whole second)
        let clock = |ms: u32| write(88, (read(88) & !0xFFFF_FFFF) | u64::from(ms));
        let spoil = || (0..9).for_each(|i| write(0x220 + i * 8, 7));
        write(0x210, ones);
        spoil();
        same_tick(true, false);
        assert_eq!((others()[0], read(0x210)), (7, 0), "the sea's second drift goes on before the timing");
        clock(10_400);
        same_tick(false, false);
        clock(11_399);
        same_tick(false, false);
        assert_eq!(others()[0], 7, "begun anew before the second is over");
        clock(11_401);
        same_tick(false, false);
        let second = others();
        assert!(second[0] != 7 && second[..9] != first[..9], "the second second is as the first");
        // (another run, another number of ticks, its timing begun at another clock: the same numbers)
        chance(5);
        same_tick(true, false);
        clock(52_007);
        (0..5).for_each(|_| same_tick(false, false));
        spoil();
        clock(53_030);
        same_tick(false, false);
        assert_eq!(others(), second);

        // ---- the clocks: one 47 s ahead, the other behind; both go forward, and their frames are left alone
        clock(150_000);
        for (at, ms) in [(0x280, 197_000u64), (0x2A0, 149_000)] {
            write(at, 777 << 32 | ms);
            write(at + 8, 0x3C00_0000 << 32 | (ms - 20));
            write(at + 24, ones);
        }
        assert_eq!(unsafe { (ltl_frame_number(), ltl_clocks_together(120_000)) }, (777, 73_000));
        assert_eq!([0x280, 0x288, 0x298].map(read), [777 << 32 | 270_000, 0x3C00_0000 << 32 | 269_980, 0x0101_0101 << 32]);
        assert_eq!([0x2A0, 0x2A8].map(read), [777 << 32 | 150_000, 0x3C00_0000 << 32 | 149_980]);
        assert_eq!(read(88) as u32, 150_000);
        assert_eq!(unsafe { ltl_clocks_together(120_000) }, 0);
        // (before a later zone: a clock some ms past its place stays, one far past it goes on to the next)
        write(0x280, 777 << 32 | 270_003);
        assert_eq!(unsafe { ltl_clocks_together(120_000) }, 0);
        assert_eq!(read(0x280) as u32, 270_003);
        write(0x280, 777 << 32 | 271_000);
        assert_eq!(unsafe { ltl_clocks_together(120_000) }, 119_000);
        // (the wait before a zone made shorter: all of them by the same, with the time before that a frame's length is told from)
        let clocks = || [88, 0x280, 0x2A0].map(|at| [read(at) as u32, read(at + 8) as u32]);
        write(96, read(96) & !0xFFFF_FFFF | 149_990);
        let was = clocks();
        assert_eq!(clocks_on(190_000), Some(40_000));
        assert_eq!(clocks(), was.map(|c| c.map(|ms| ms + 40_000)));
        assert_eq!((clocks()[0][0], clocks_on(190_000), clocks_on(5)), (190_000, None, None));

        // ---- the length of a frame: the game's instruction and back, and ours behind the end of its data
        let was = read(0x1085 + 11 - 0x800);
        assert!(frame_length(Some(0.0125)));
        let now = read(0x1085 + 11 - 0x800).to_le_bytes();
        assert_eq!(now[..4], [0xC5, 0xFA, 0x10, 0x3D]);
        assert_eq!(0x1085 + 19 + i32::from_le_bytes(now[4..].try_into().unwrap()), 0xB80);
        assert_eq!(f32::from_bits(read(0x380) as u32), 0.0125);
        assert!(frame_length(Some(0.02)) && f32::from_bits(read(0x380) as u32) == 0.02);
        assert!(frame_length(None) && read(0x1085 + 11 - 0x800) == was);
        assert!(frame_length(Some(0.02)));
        unsafe { ltl_same(0, 0) };
        assert_eq!(read(0x1085 + 11 - 0x800), was, "every frame stays of one length after it was let go");
        the_ready_made_scenes_stay_out_and_the_shore_waves_begin_at_one_place(base as usize, data);
        the_noise_of_a_picture_is_the_same_in_the_same_frame(base as usize, data);
        #[cfg(target_os = "linux")]
        poses_go_by_the_person_and_the_time(base as usize, data);
        #[cfg(target_os = "linux")]
        a_place_is_made_under_the_lock(base as usize, data);
    }

    /// (part of the test before it: where all of this stands is looked for once, in the first game)
    fn the_ready_made_scenes_stay_out_and_the_shore_waves_begin_at_one_place(base: usize, data: usize) {
        let put = |at: usize, v: u64| unsafe { ((base + data + at) as *mut u64).write_volatile(v) };
        let waves = || [0, 4, 8, 12].map(|i| unsafe { ((base + data + WAVES + i) as *const f32).read_volatile() });
        let on = |makers: &[u8]| makers[0x150];
        let new = || { let mut it = vec![0u8; 0x178]; it[0x150] = 1; it[0x14F] = 7; it[0x151] = 7; it };
        let (mut first, mut second) = (new(), new());
        const BEGIN: [f32; 4] = [2048.0; 4];

        // (the game may have none yet as the flight begins)
        assert_eq!(unknown(chance(5)), Vec::<&str>::new());
        assert_eq!(waves(), BEGIN);
        put(SCENES, first.as_mut_ptr() as u64);
        put(WAVES, 0x4500_1000_4500_2000);
        same_tick(true, false);
        assert_eq!((on(&first), waves()), (0, BEGIN));
        assert_eq!([first[0x14F], first[0x151]], [7, 7], "what stands beside it is touched");
        // (the timed part: no scenes, and the waves run)
        first[0x150] = 1;
        put(WAVES, 0x4500_1000_4500_2000);
        same_tick(false, false);
        assert_eq!(on(&first), 0);
        assert!(waves() != BEGIN, "the shore waves stand still in the timed part");
        // (the game made them anew: those have scenes again after the flight, as it had them)
        put(SCENES, second.as_mut_ptr() as u64);
        same_tick(false, false);
        assert_eq!(on(&second), 0);
        unsafe { ltl_same(0, 0) };
        assert_eq!(on(&second), 1, "the game has no scenes after the flight");

        // Each left to the game on its own.
        for (left, want) in [("scenes", (1, true)), ("waves", (0, false)), ("scenes, waves", (1, false)), ("walkers,birds", (0, true)), ("", (0, true))] {
            leave(left);
            assert_eq!([holds(WALKERS), holds(TOGETHER), holds(APART)], [!left.contains("walkers"), !left.contains("birds"), true]);
            put(WAVES, 0x4500_1000_4500_2000);
            assert_eq!(unknown(chance(5)), Vec::<&str>::new(), "{left}: what is left on purpose is not unknown");
            same_tick(true, false);
            assert_eq!((on(&second), waves() == BEGIN), want, "{left}");
            unsafe { ltl_same(0, 0) };
            assert_eq!(on(&second), 1, "{left}");
        }
        // (they go now, and what comes after this writes where the game says they are)
        put(SCENES, 0);
    }

    #[test]
    fn whole_frames_end_where_the_timing_begins() {
        for rest in [5.0f32, 4.991, 4.976] {
            let step = paced(rest, APPROACH_FRAMES);
            let past = APPROACH_FRAMES as f32 * step - rest;
            assert!(past > 0.0005 && past < 0.0015, "{rest}: {past}");
        }
        // (whatever frame it is at, the last one's number is a multiple, and no frame is much longer than a slow game's own)
        for number in [0i64, 1, 63, 6007, 123_456] {
            for rest in [3.0f32, 2.98, STEPS - APPROACH] {
                let n = lead_frames(rest, number);
                assert_eq!((number + n + APPROACH_FRAMES) % NOISE, 0);
                let step = paced(rest, n);
                assert!(step > 1.0 / 50.0 && step < 1.0 / 14.0, "{number}: {n} of {step}");
            }
        }
    }

    #[test]
    fn each_thing_gets_its_own_number() {
        unsafe extern "C" {
            fn ltl_vehicles_number(pool: *const u64, handle: *const (), ids: *const Entity, numbers: *const u16, n: i32) -> i32;
        }
        const SIZE: usize = 0x100;
        let mut all = vec![0u8; 4 * SIZE];
        // number, kind of thing, its own number: the third is no vehicle, the fourth's is none the game would draw.
        for (i, (number, kind, own)) in [(1u64, 2u8, 100u16), (2, 2, 200), (3, 3, 300), (4, 2, 0xFFFF)].into_iter().enumerate() {
            let v = &mut all[i * SIZE..][..SIZE];
            v[..8].copy_from_slice(&number.to_le_bytes());
            (v[0x20], v[0x30]) = (1, kind);
            v[0xF8..0xFA].copy_from_slice(&own.to_le_bytes());
        }
        let flags = [0x1_FFFFu32; 4];
        let pool = [all.as_mut_ptr() as u64, SIZE as u64 | 4 << 32, 4, 0, 0, flags.as_ptr() as u64, 0x1_FFFF];
        let ids: [Entity; 3] = [[2, 0], [3, 0], [4, 0]];
        let n = unsafe { ltl_vehicles_number(pool.as_ptr(), its_number as *const (), ids.as_ptr(), [22u16, 33, 44].as_ptr(), 3) };
        let own = |i: usize| u16::from_le_bytes([all[i * SIZE + 0xF8], all[i * SIZE + 0xF9]]);
        assert_eq!((n, [0, 1, 2, 3].map(own)), (1, [100, 22, 300, 0xFFFF]));
        let mut numbers: Vec<u16> = (0..260).map(own_number).collect();
        numbers.sort_unstable();
        numbers.dedup();
        assert!(numbers.len() == 260 && numbers[259] <= 0x7FFF);
    }

    #[test]
    fn the_loose_things_near_a_place_are_found() {
        unsafe extern "C" {
            fn ltl_things_in(pool: *const u64, handle: *const (), near: *const f32, radius: f32, out: *mut Thing, most: i32) -> i32;
        }
        const SIZE: usize = 0x100;
        let mut all = vec![0u8; 3 * SIZE];
        // The second is far away, the third still being made.
        for (i, (x, made)) in [(10.0f32, 1u8), (900.0, 1), (11.0, 0)].into_iter().enumerate() {
            let v = &mut all[i * SIZE..][..SIZE];
            v[..8].copy_from_slice(&(i as u64 + 1).to_le_bytes());
            v[0x20] = made;
            v[0x70..0x74].copy_from_slice(&x.to_le_bytes());
            v[0x7C..0x7E].copy_from_slice(&(-1i16).to_le_bytes());
            v[0xB4] = 0x45;
        }
        let flags = [0x1_FFFFu32; 3];
        let pool = [all.as_ptr() as u64, SIZE as u64 | 3 << 32, 3, 0, 0, flags.as_ptr() as u64, 0x1_FFFF];
        let mut out = [Thing::default(); 3];
        let n = unsafe { ltl_things_in(pool.as_ptr(), its_number as *const (), [0.0f32; 3].as_ptr(), 50.0, out.as_mut_ptr(), 3) };
        assert_eq!((n, out[0]), (1, Thing { id: [1, 0], origin: 2, at: [-22.0, 0.0, 0.0] }));
    }

    #[test]
    fn the_line_of_a_second_is_as_the_lab_reads_it() {
        let sky = Sky { hour: 10, minute: 0, from: 7, to: 7, rain: 0.0, puddles: 0.0, wind: 0.9 };
        assert_eq!(second_line(3, 3.0084, Some(153011), [1.0, -2.5, 7.6, 0.0, 170.0], [160, 100], [0, 2], Some(&sky)),
            "bench route: second 3: at 3.008; clock 153011; cam 1.00 -2.50 7.60 0.00 170.00; ours 160 100; game 0 2; time 10:00; weather 7 7; rain 0.000; puddles 0.000; wind 0.900");
        assert!(second_line(0, 0.0, None, [0.0; 5], [0; 2], [0; 2], None).ends_with("; time -; weather -; rain -; puddles -; wind -"));
    }

    #[test]
    fn the_line_of_the_places_is_as_the_lab_reads_it() {
        assert_eq!(places_line(3, 3.0084, [0.0021, 0.001], &[(Kind::Car, 0, Some([-73028, 5, 760])), (Kind::Person, 160, None)]), "bench route: places 3: at 3.008; off 0.002; cars-off 0.001; c1 -730.28 0.05 7.60; p161 -");
    }

    #[test]
    fn what_this_game_has_not_got_is_named() {
        assert_eq!(unknown(0x3F_FFFF - 4), ["the gusts"]);
        assert_eq!(unknown(0).len(), 22);
    }

    #[test]
    fn a_person_has_the_same_sizes_to_try_every_run() {
        assert_eq!(sizes(9).take(3).collect::<Vec<_>>(), [33, 34, 35]);
        assert!(sizes(299).all(|n| n < 300));
        // 33 is not there, 34 is a child's, 35 and 40 are the same grown height, 50 is another.
        let set = |n: u64| [(34, 1.2), (35, 1.7), (40, 1.7), (50, 1.8)].into_iter().find(|s| s.0 == n).map(|s| s.1);
        assert_eq!(sized(9, 0.0, set), Some((50, 1.8)));
        assert_eq!([1.72, 1.79].map(|want| sized(9, want, set).map(|s| s.1)), [Some(1.7), Some(1.8)]);
        assert_eq!(sized(10, 0.0, set), Some((35, 1.7)));
        assert_eq!(sized(9, 0.0, |n| (n == 40).then_some(1.2)), Some((40, 1.2)));
        assert_eq!(sized(9, 0.0, |_| None), None);
    }

    #[test]
    fn a_time_or_weather_that_moves_is_noticed() {
        let sunny = Sky { hour: 10, minute: 0, from: 7, to: 7, rain: 0.0, puddles: 0.0, wind: 3.0 };
        let look = |second: Sky| {
            let mut still = Still::new(10, 7);
            still.look(Some(sunny)).and_then(|_| still.look(Some(second)))
        };
        assert!(look(Sky { wind: 5.0, ..sunny }).is_ok());
        for moved in [Sky { minute: 1, ..sunny }, Sky { hour: 11, ..sunny }, Sky { to: 8, ..sunny }, Sky { from: 8, ..sunny }, Sky { rain: 0.2, ..sunny }] {
            assert!(look(moved).is_err(), "{moved}");
        }
        // Never set in the first place, or not to be read: no better.
        assert!(Still::new(12, 7).look(Some(sunny)).is_err());
        assert!(Still::new(10, 7).look(None).is_err());
        // Half way to another weather at the first look already.
        assert!(Still::new(10, 7).look(Some(Sky { to: 8, ..sunny })).is_err());
    }

    #[test]
    fn a_car_stands_in_for_one_of_its_model_or_of_its_size() {
        let long = |l: f32| Some([-1.0, -l / 2.0, -0.5, 1.0, l / 2.0, 1.0]);
        let have = [(1, long(4.0)), (2, long(9.0)), (3, long(4.5)), (1, long(4.0)), (4, None)];
        assert_eq!(stand_ins(&[(7, long(8.0)), (1, long(4.0)), (8, long(4.4)), (1, long(4.0))], &have), [1, 0, 2, 3]);
        // Its own model goes first, also when another that comes before it would fit as well; one of unknown size gets what is left.
        assert_eq!(stand_ins(&[(9, long(4.5)), (3, long(4.5)), (5, None)], &have), [0, 2, 1]);
        assert_eq!(stand_ins(&[], &have), [0; 0]);
    }

    #[test]
    fn the_games_cars_are_taken_away_when_they_do_not_go_by_themselves() {
        // Right after the game is asked, none in sight proves nothing yet.
        assert_eq!(emptying(0, 0.0, 0.0, false), Empty::Wait);
        assert_eq!(emptying(0, 0.5, 0.0, false), Empty::Done);
        assert_eq!(emptying(30, 0.0, 0.0, false), Empty::Remove);
        assert_eq!(emptying(2, 3.0, 2.0, false), Empty::Remove);
        assert_eq!(emptying(2, 3.6, 2.0, false), Empty::Done, "two that never go");
        assert_eq!(emptying(30, 15.0, 14.9, false), Empty::Done);
        assert_eq!((emptying(30, 0.4, 0.4, true), emptying(30, 0.5, 0.5, true)), (Empty::Remove, Empty::Done), "a beach that sends new ones without end");
    }

    #[test]
    fn a_car_is_found_however_far_it_fell_but_not_in_the_next_ones_place() {
        let sky = spot([0.0, 0.0, 120.0], 30);
        assert!(fell_from(sky, sky));
        assert!(fell_from(sky, [sky[0] + 2.0, sky[1], sky[2] - 100.0]));
        assert!(!fell_from(sky, [sky[0], sky[1], sky[2] + 8.0]));
        let next = spot([0.0, 0.0, 120.0], 31);
        assert!(!fell_from(sky, [next[0], next[1], next[2] - 50.0]));
    }

    #[test]
    fn cars_are_made_apart_and_not_far_up() {
        let all: Vec<_> = (0..160).map(|i| spot([0.0, 0.0, 120.0], i)).collect();
        for (i, a) in all.iter().enumerate() {
            assert!(a[2] < 200.0 && all[..i].iter().all(|b| apart(*a, *b) > 7.9), "{i}: {a:?}");
        }
    }

    #[test]
    fn a_car_is_between_its_two_moments() {
        let c = car(&[[0.0, 0.0, 10.0, 1.0, 0.0, 0.0, 0.0], [2.0, 8.0, 10.0, 3.0, 0.2, 0.0, 1.0]]);
        let (p, r) = c.at(1.0);
        assert_eq!(p, [4.0, 10.0, 2.0]);
        assert!((r[0] - 0.1).abs() < 1e-5 && (r[2] - 0.5).abs() < 1e-5);
    }

    #[test]
    fn a_car_has_the_speed_of_its_way_and_none_where_it_ends() {
        let c = car(&[[0.0; 7], [2.0, 20.0, 10.0, 0.0, 0.0, 0.0, 0.0]]);
        let near = |a: [f32; 3], b: [f32; 3]| a.iter().zip(b).all(|(a, b)| (a - b).abs() < 0.01);
        assert!(near(c.speed(1.0), [10.0, 5.0, 0.0]) && near(c.speed(3.0), [0.0; 3]));
        // One that stands for two, and waits under the ground in between: it never drives there, and it is one that drives only if one of them does.
        let two = car(&[[0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0], [2.0, 20.0, 0.0, 0.0, 0.0, 0.0, 0.0], [2.0, 90.0, 0.0, -150.0, 0.0, 0.0, 0.0], [5.0, 90.0, 0.0, -150.0, 0.0, 0.0, 0.0], [5.0, 90.0, 0.0, 0.0, 0.0, 0.0, 0.0]]);
        assert_eq!((two.at(1.999).0[0].round(), two.at(2.0).0, two.at(4.99).0[2], two.at(5.0).0[2]), (20.0, [90.0, 0.0, -150.0], -150.0, 0.0));
        assert_eq!((two.jump(0.0, 1.9), two.jump(1.0, 2.0), two.jump(2.0, 4.9), two.jump(4.0, 6.0)), (None, Some(2.0), None, Some(5.0)));
        assert!(two.speed(1.95)[0].abs() < 10.1 && two.speed(4.95) == [0.0; 3] && two.drives());
        assert!(!car(&two.keys[2..]).drives());
    }

    #[test]
    fn a_car_waits_at_its_first_place_and_stays_at_its_last() {
        let c = car(&[[5.0, 1.0, 1.0, 1.0, 0.0, 0.0, 0.0], [6.0, 2.0, 1.0, 1.0, 0.0, 0.0, 0.0]]);
        assert_eq!(c.at(0.0).0, [1.0, 1.0, 1.0]);
        assert_eq!(c.at(99.0).0, [2.0, 1.0, 1.0]);
        assert_eq!(car(&[[5.0, 1.0, 1.0, 1.0, 0.0, 0.0, 0.7]]).at(9.0), ([1.0, 1.0, 1.0], [0.0, 0.0, 0.7]));
    }

    #[test]
    fn a_newcomer_is_taken_away_at_once_and_asked_again_a_second_later() {
        let mut taken = Vec::new();
        let ask = [(1, 0.0, true), (1, 0.02, false), (2, 0.02, true), (1, 0.99, false), (1, 1.0, true), (1, 1.5, false), (2, 1.5, true)];
        for (id, t, want) in ask {
            assert_eq!(due(&mut taken, Kind::Person, [id, 7], t), want, "person {id} at {t}");
        }
        assert!(due(&mut taken, Kind::Car, [1, 7], 1.5), "a car is taken for the person of the same number");
        assert_eq!(taken.len(), 3);
    }

    #[test]
    fn gently_one_comes_at_a_time_until_the_game_would_take_no_more() {
        assert_eq!((gentle(false, 0), gentle(true, 89)), ([0, 0], [1, 1]));
        assert_eq!(gentle(false, 90), [usize::MAX, 0]);
    }

    #[test]
    fn a_car_turns_the_short_way_round() {
        let c = car(&[[0.0, 0.0, 0.0, 0.0, 0.0, 0.0, PI - 0.1], [1.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.1 - PI]]);
        assert!((c.at(0.5).1[2].abs() - PI).abs() < 1e-4);
    }

    #[test]
    fn a_stand_in_never_stands_in_another_car() {
        let car = |keys: Vec<[f32; 7]>| Car { kind: Kind::Car, model: 1, outfit: 0, look: Vec::new(), keys, does: Vec::new(), seats: Vec::new(), lamps: Vec::new(), whole: false, stays: false, tall: 0.0, nobody: false, fine: Fine::default() };
        let still = |x: f32, y: f32, yaw: f32| car(vec![[0.0, x, y, 0.0, 0.0, 0.0, yaw]]);
        let size = |long: f32| Some([-1.0, -long / 2.0, -0.5, 1.0, long / 2.0, 1.0]);
        // (the camera looks north from 50 m south)
        let view: View = vec![[0.0, -50.0, 0.0, 1.0]; 101];
        let (first, near, beside) = (still(0.0, 0.0, 0.0), still(0.0, 4.5, 0.0), still(2.1, 0.0, 0.0));
        assert_eq!(left_out(&[(&first, true, size(5.0)), (&near, true, size(5.0)), (&beside, true, size(5.0))], &view), [1]);
        // The recording's own model stays, also when it is the later; two of those stay both, and one whose size isn't known.
        assert_eq!(left_out(&[(&first, true, size(5.0)), (&near, false, size(5.0))], &view), [0]);
        assert!(left_out(&[(&first, false, size(5.0)), (&near, false, size(5.0))], &view).is_empty());
        assert!(left_out(&[(&first, true, None), (&near, true, size(5.0))], &view).is_empty());
        // Across it stands clear in the length, not in the width; and high above it is clear.
        assert!(left_out(&[(&first, true, size(5.0)), (&still(0.0, 3.6, std::f32::consts::FRAC_PI_2), true, size(5.0))], &view).is_empty());
        assert_eq!(left_out(&[(&first, true, size(5.0)), (&still(3.0, 0.0, std::f32::consts::FRAC_PI_2), true, size(5.0))], &view), [1]);
        assert!(left_out(&[(&first, true, size(5.0)), (&car(vec![[0.0, 0.0, 0.0, 6.0, 0.0, 0.0, 0.0]]), true, size(5.0))], &view).is_empty());
        // One that drives into it in the middle of the zone; behind the camera that is not seen.
        let through = car(vec![[0.0, 0.0, 60.0, 0.0, 0.0, 0.0, 0.0], [10.0, 0.0, -60.0, 0.0, 0.0, 0.0, 0.0]]);
        assert_eq!(left_out(&[(&first, true, size(5.0)), (&through, true, size(5.0))], &view), [1]);
        assert!(left_out(&[(&first, true, size(5.0)), (&through, true, size(5.0))], &vec![[0.0, 50.0, 0.0, 1.0]; 101]).is_empty());
    }

    #[test]
    fn a_car_that_stands_still_needs_two_moments_only() {
        let mut c = car(&[]);
        for i in 0..50 {
            c.add([i as f32 * 0.2, 5.0, 5.0, 5.0, 0.0, 0.0, 1.0]);
        }
        assert_eq!(c.keys.len(), 2);
        // It drives off: the moment it starts is kept, so it does not creep before it.
        c.add([10.0, 7.0, 5.0, 5.0, 0.0, 0.0, 1.0]);
        assert_eq!(c.keys.len(), 3);
        assert_eq!(c.at(9.8).0, [5.0, 5.0, 5.0]);
    }

    #[test]
    fn no_more_people_than_the_lists_of_what_is_owned_have_places_for() {
        let parts = |size| Some([150, 150, 10, size, 1, 30, 1000, 5, 0, 510, 550, 60, 200, 0, 0]);
        assert_eq!((most(5, None, [0; 2]), most(5, parts(400), [500, 0]), most(5, parts(2000), [500, 0])), ([500, 380], [520, 370], [520, 560]));
        // (those of the place before go before these come)
        assert_eq!(most(5, parts(400), [510, 10]), [530, 380]);
        assert_eq!(most(0, parts(2000), [0; 2]), [180, 140]);
    }

    #[test]
    fn what_goes_goes_in_small_groups() {
        let left: Vec<_> = (1..=100).map(|n| (Kind::Car, [n, 0])).chain((1..=60).map(|n| (Kind::Person, [n, 1]))).collect();
        // (the people first; one that was told a moment ago is not told again yet)
        let mut told = Vec::new();
        let first = group(&left, true, &mut told, 0.0);
        assert!(first.len() == 60 && first.iter().all(|x| x.0 == Kind::Person));
        let cars = group(&left, false, &mut told, 0.1);
        assert_eq!((cars.len(), cars[0].1), (GROUP, [1, 0]));
        assert_eq!(group(&left, false, &mut told, 0.2)[0].1, [GROUP as u64 + 1, 0]);
        assert_eq!(group(&left[..2], false, &mut told, 0.3).len(), 0);
        assert_eq!(group(&left[..2], false, &mut told, 1.2).len(), 2);
    }

    #[test]
    fn a_car_written_down_is_the_same_car_read_back() {
        let c = car(&[[0.0, -730.25, -555.5, 7.625, 0.0, 0.0, 1.5], [0.2, -730.0, -550.0, 7.5, 0.015, -0.25, 1.25]]);
        let text = format!("route t\ntraffic fixed\nzone a 60\np 0 0 0 0 0 0\np 60 1 1 1 0 0\n{}", c.lines());
        assert_eq!(super::super::bench::cars_of(&text), Ok(vec![c]));
    }
}
