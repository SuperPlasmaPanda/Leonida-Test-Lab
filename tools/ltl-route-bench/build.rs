use std::path::PathBuf;

fn main() {
    if std::env::var("CARGO_CFG_TARGET_OS").as_deref() == Ok("linux") {
        return linux();
    }
    let manifest = PathBuf::from(std::env::var("CARGO_MANIFEST_DIR").unwrap());
    // (VISE's core itself is built by the crate beside this one, visecore, and only when it changes)
    println!("cargo:rerun-if-env-changed=LTL_VISE_ROOT");
    let vise_root = std::env::var_os("LTL_VISE_ROOT")
        .map(PathBuf::from)
        .unwrap_or_else(|| manifest.join("third-party").join("vise"));
    println!("cargo:rerun-if-changed=other_hook.hpp");
    println!("cargo:rerun-if-changed={}", vise_root.join("include").display());
    game_cars(&manifest, "/std:c++20");

    println!("cargo:rerun-if-changed=xinput_proxy.cpp");
    println!("cargo:rerun-if-changed=xinput1_4.def");
    cc::Build::new()
        .cpp(true)
        .file(manifest.join("xinput_proxy.cpp"))
        .include(vise_root.join("include"))
        .define("WIN32_LEAN_AND_MEAN", None)
        .define("NOMINMAX", None)
        .flag("/std:c++20")
        .flag("/EHsc")
        .flag("/utf-8")
        .warnings(false)
        .compile("xinput_proxy");

    let def_path = manifest.join("xinput1_4.def");
    println!("cargo:rustc-cdylib-link-arg=/DEF:{}", def_path.display());
    println!("cargo:rustc-cdylib-link-arg=/INCLUDE:DllMain");
    for lib in ["windowscodecs", "ole32", "user32", "advapi32", "shell32", "kernel32"] {
        println!("cargo:rustc-link-lib={lib}");
    }
}

// The game's list of vehicles, for both.
fn game_cars(manifest: &std::path::Path, standard: &str) {
    println!("cargo:rerun-if-changed=game_cars.cpp");
    println!("cargo:rerun-if-changed=guard.hpp");
    println!("cargo:rerun-if-changed=watch.hpp");
    println!("cargo:rerun-if-changed=full.hpp");
    println!("cargo:rerun-if-changed=own_memory.hpp");
    println!("cargo:rerun-if-changed=near_memory.hpp");
    println!("cargo:rerun-if-changed=far.hpp");
    println!("cargo:rerun-if-changed=far_show.hpp");
    println!("cargo:rerun-if-changed=wheels.hpp");
    let mut build = cc::Build::new();
    build.cpp(true).file(manifest.join("game_cars.cpp")).flag(standard).warnings(true).cpp_link_stdlib(None);
    if std::env::var("CARGO_CFG_TARGET_OS").as_deref() == Ok("linux") {
        // (the stack pointer stays where it is during calls. Without it g++ 13.3 reads the wrong place on the stack after a call into the
        // game, in a function with a GUARDED in it: found by far_show.rs's check, copies_are_made_moved_and_taken_away)
        build.flag("-maccumulate-outgoing-args");
    }
    if std::env::var_os("CARGO_FEATURE_WATCH").is_some() {
        build.define("LTL_WATCH", None);
    }
    build.compile("ltlcars");
}

// Linux: VISE's core is not built (it is Windows code); linux_host.cpp gives bench.rs the same host, found from the same
// profiles. The C++ library goes into the file, so a game's own C++ library is never mixed up with it.
fn linux() {
    let manifest = PathBuf::from(std::env::var("CARGO_MANIFEST_DIR").unwrap());
    println!("cargo:rerun-if-changed=linux_host.cpp");
    println!("cargo:rerun-if-changed=own_memory.hpp");
    println!("cargo:rerun-if-changed=near_memory.hpp");
    println!("cargo:rerun-if-changed=other_hook.hpp");
    cc::Build::new()
        .cpp(true)
        .file(manifest.join("linux_host.cpp"))
        .flag("-std=gnu++20")
        .flag("-fno-exceptions")
        .flag("-fno-rtti")
        .flag("-fvisibility=hidden")
        .warnings(true)
        .cpp_link_stdlib(None)
        .compile("ltlhost");
    game_cars(&manifest, "-std=gnu++20");
    // (the C++ library goes into the file, as in the card timer: named itself, as the linker is asked for as a C one, which
    // does not know -static-libstdc++. Asked of the system it would have to be newer than Ubuntu 22.04's and Debian 12's.)
    println!("cargo:rustc-link-arg=-l:libstdc++.a");
    println!("cargo:rustc-cdylib-link-arg=-Wl,-z,defs");
}
