//! VISE's core (letilav0, MIT) as a crate of its own, so that it is built once: a change to the flight's own code (src/, game_cars.cpp)
//! no longer builds VISE's 22 files again, which was most of the wait. Nothing for Rust in it: the flight calls it by its C names.
#![no_std]
