//! In a copy of a build's folder, a copy of this program lies where the game's program was: when the build's launcher
//! starts "the game", this writes down how it was started (folder, arguments, environment) and ends at once with 0.
//! So the Test Lab learns a build's own start settings with no game started and nothing of the player's changed
//! (src/Ltl.Core/LauncherCopy.cs).
//!
//! It is a stand-in only when `<its own file>.stand-in` lies beside it: line 1 the folder for the notes, line 2 the
//! program it stands for. A launcher that asks that program its version or its help gets the program's own answer.

use std::{env, ffi::OsString, fs, hint::black_box, path::Path, process::Command, time::SystemTime};

/// How a note begins. The Test Lab looks for these very bytes in this program to know that it can be a stand-in
/// (LauncherCopy.Missing), so they must lie in it in one piece: a short text only used in place is cut up by the compiler
/// into the instructions that write it.
#[used]
static MARK: &str = "LTL-CALL 1";

/// The exit code when this is a stand-in; None: it is not, and the program goes on as capture-window.
pub fn answer() -> Option<i32> {
    let me = env::current_exe().ok()?;
    let mut beside = me.into_os_string();
    beside.push(".stand-in");
    let told = fs::read_to_string(beside).ok()?;
    let mut lines = told.lines();
    let (notes, real) = (lines.next()?, lines.next()?);
    let args: Vec<OsString> = env::args_os().skip(1).collect();
    if args.iter().any(|a| ["--version", "-V", "--help", "-h"].iter().any(|w| a == w)) {
        return Some(Command::new(real).args(&args).status().ok().and_then(|s| s.code()).unwrap_or(1));
    }
    Some(match write(Path::new(notes), real, &args) {
        Ok(()) => 0,
        Err(e) => {
            eprintln!("stand-in: {e}");
            1
        }
    })
}

/// Every part ended by a zero: the mark, the program, the folder, how many arguments, the arguments, NAME=value...
fn write(notes: &Path, real: &str, args: &[OsString]) -> std::io::Result<()> {
    let mut parts = vec![black_box(MARK).to_owned(), real.to_owned()];
    parts.push(env::current_dir()?.to_string_lossy().into_owned());
    parts.push(args.len().to_string());
    parts.extend(args.iter().map(|a| a.to_string_lossy().into_owned()));
    parts.extend(env::vars_os().map(|(k, v)| format!("{}={}", k.to_string_lossy(), v.to_string_lossy())));
    let mut text = parts.join("\0");
    text.push('\0');
    let now = SystemTime::now().duration_since(SystemTime::UNIX_EPOCH).map_or(0, |d| d.as_nanos());
    let name = format!("{now:020}-{}", std::process::id());
    // (renamed when whole: the Test Lab reads every *.call it sees)
    fs::write(notes.join(format!("{name}.part")), text)?;
    fs::rename(notes.join(format!("{name}.part")), notes.join(format!("{name}.call")))
}
