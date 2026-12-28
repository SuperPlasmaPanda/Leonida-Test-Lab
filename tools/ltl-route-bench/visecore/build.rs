use std::path::PathBuf;

fn main() {
    // (Windows code: on Linux linux_host.cpp takes its place)
    if std::env::var("CARGO_CFG_TARGET_OS").as_deref() == Ok("linux") {
        return println!("cargo:rerun-if-changed=build.rs");
    }
    let flight = PathBuf::from(std::env::var("CARGO_MANIFEST_DIR").unwrap()).parent().unwrap().to_path_buf();
    println!("cargo:rerun-if-env-changed=LTL_VISE_ROOT");
    // VISE (letilav0, MIT): core and SDK, kept in third-party/vise at the commit its SOURCE.txt names.
    // LTL_VISE_ROOT points the build at another copy.
    let vise_root = std::env::var_os("LTL_VISE_ROOT")
        .map(PathBuf::from)
        .unwrap_or_else(|| flight.join("third-party").join("vise"));
    let src = vise_root.join("src");
    assert!(src.join("offline_core.cpp").is_file(), "Set LTL_VISE_ROOT to the VISE source directory");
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
        .include(&flight)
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
}
