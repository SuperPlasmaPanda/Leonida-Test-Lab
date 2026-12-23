use std::path::PathBuf;

fn main() {
    if std::env::var("CARGO_CFG_TARGET_OS").as_deref() == Ok("linux") {
        return linux();
    }
    let manifest = PathBuf::from(std::env::var("CARGO_MANIFEST_DIR").unwrap());
    println!("cargo:rerun-if-env-changed=LTL_VISE_ROOT");
    // VISE (letilav0, MIT): core and SDK, kept in third-party/vise at the commit its SOURCE.txt names.
    // LTL_VISE_ROOT points the build at another copy.
    let vise_root = std::env::var_os("LTL_VISE_ROOT")
        .map(PathBuf::from)
        .unwrap_or_else(|| manifest.join("third-party").join("vise"));
    let src = vise_root.join("src");
    assert!(src.join("offline_core.cpp").is_file(), "Set LTL_VISE_ROOT to the VISE source directory");
    println!("cargo:rerun-if-changed=xinput1_4.def");
    println!("cargo:rerun-if-changed=xinput_proxy.cpp");
    println!("cargo:rerun-if-changed={}", vise_root.display());
    let files = [
        "code_locator.cpp", "core_config.cpp", "fault_guard.cpp", "fiber_scheduler.cpp", "game_ui.cpp",
        "game_watchdog.cpp", "hud_hint.cpp", "interaction_text.cpp", "outfit_collections.cpp", "vehicle_create.cpp",
        "inline_hook.cpp", "near_hook.cpp", "objective_text.cpp", "native_registry.cpp", "offline_core.cpp",
        "pattern_scanner.cpp", "ped_spawn.cpp", "process_scanner.cpp", "profile.cpp", "text_labels.cpp",
        "text_messages.cpp", "core_dll.cpp",
    ];
    cc::Build::new()
        .cpp(true)
        .files(files.iter().map(|f| src.join(f)))
        .include(vise_root.join("include"))
        .include(vise_root.join("sdk/include"))
        .include(vise_root.join("hosts"))
        .include(vise_root.join("luau-include"))
        .define("WIN32_LEAN_AND_MEAN", None)
        .define("NOMINMAX", None)
        .define("_CRT_SECURE_NO_WARNINGS", None)
        .define("VISE_BUILDING_CORE_DLL", None)
        .define("VISE_CORE_HAS_DX12_OVERLAY", "0")
        .define("DllMain", Some("vise_core_unused_DllMain"))
        .flag("/std:c++20")
        .flag("/EHsc")
        .flag("/permissive-")
        .flag("/utf-8")
        .warnings(false)
        .compile("visecore");

    println!("cargo:rerun-if-changed=xinput_proxy.cpp");
    println!("cargo:rerun-if-changed=xinput1_4.def");
    cc::Build::new()
        .cpp(true)
        .file(manifest.join("xinput_proxy.cpp"))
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

// Linux: VISE's core is not built (it is Windows code); linux_host.cpp gives bench.rs the same host, found from the same
// profiles. The C++ library goes into the file, so a game's own C++ library is never mixed up with it.
fn linux() {
    let manifest = PathBuf::from(std::env::var("CARGO_MANIFEST_DIR").unwrap());
    println!("cargo:rerun-if-changed=linux_host.cpp");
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
    // (the C++ library goes into the file, as in the card timer: named itself, as the linker is asked for as a C one, which
    // does not know -static-libstdc++. Asked of the system it would have to be newer than Ubuntu 22.04's and Debian 12's.)
    println!("cargo:rustc-link-arg=-l:libstdc++.a");
    println!("cargo:rustc-cdylib-link-arg=-Wl,-z,defs");
}
