//! The Leonida Test Lab's reader of this layer's zones (the "Lab hook").
//!
//! Without the `tracy` feature this is what [`crate::connected`] and the
//! zones, card rows, frame marks, plots and messages go to. It does
//! nothing unless the program starts with `LTL_HOOK=1`. Then it makes a
//! block of shared memory, `Local\LTL-hook-<pid>`, and a thread that
//! keeps it, and gathers only while the Lab says it reads the block: the
//! Lab writes the time (`GetTickCount64`) into it at least every second,
//! and how much to gather: level 1 frames and plots only (costs nothing
//! measurable), level 2 also messages, the zones and the card's rows (what
//! [`crate::connected`] answers; the build's own timing costs a few
//! percent of fps).
//! Four times a second, while read, the thread puts there what was
//! gathered since the last time: frames presented and the title's own,
//! the card's time by the title's render phase and by kind of work in it,
//! the time of each named zone of the layer's, each plot's last value, and
//! the last messages. The layout is the Lab's `hook/SPEC.md` (v1); every
//! number is little-endian. The file is the same in every larp-family
//! build, so one reader fits all of them.

use std::borrow::Cow;
use std::collections::{HashMap, VecDeque};
use std::sync::atomic::{AtomicBool, AtomicU64, AtomicU8, Ordering};
use std::sync::{Mutex, OnceLock};
use std::time::Instant;

/// The block's first bytes; also how the Lab tells a build has the hook.
pub const MAGIC: &[u8; 8] = b"LTLHOOK1";
/// The layout's version.
pub const VERSION: u32 = 1;
/// The block's size in bytes.
pub const SIZE: usize = 131_072;
const PID_AT: usize = 12;
const WRITER_AT: usize = 16;
const READER_AT: usize = 24;
const SEQ_AT: usize = 32;
const BUILD_AT: usize = 40;
const LEVEL_AT: usize = 104;
const SNAP_AT: usize = 4096;
const ENTRIES_AT: usize = SNAP_AT + 64;
const ENTRY: usize = 80;
const NAME: usize = 64;
/// Entries a snapshot holds at most.
pub const MAX_ENTRIES: usize = 1024;
const MSGS_AT: usize = ENTRIES_AT + ENTRY * MAX_ENTRIES;
const MSG: usize = 128;
/// Messages a snapshot holds (the newest).
pub const MAX_MSGS: usize = 64;
/// The Lab counts as reading while its time in the block is younger than this.
pub const STALE_MS: u64 = 1000;
/// How often the block is published while read.
const PUBLISH_MS: u64 = 250;

/// Kinds of entry.
pub const PHASE: u16 = 1;
pub const WORK: u16 = 2;
pub const CPU: u16 = 3;
pub const PLOT: u16 = 4;
/// `extra` of a kind of work outside every phase.
pub const NO_PHASE: u16 = 0xFFFF;

/// State bits.
pub const COMPILING: u32 = 1;
pub const MENU: u32 = 2;
pub const WORLD: u32 = 4;

/// Levels of gathering: what the Lab asks for.
pub const FRAMES: u8 = 1;
pub const DETAIL: u8 = 2;

/// 0: not looked at yet; 1: off (no `LTL_HOOK=1`, or the block could not be made); 2: on.
static STARTED: AtomicU8 = AtomicU8::new(0);
/// How much the Lab reads now: 0 not at all, [`FRAMES`] or [`DETAIL`] (kept by the block's thread).
static LEVEL: AtomicU8 = AtomicU8::new(0);

#[inline(always)]
fn level() -> u8 {
    match STARTED.load(Ordering::Relaxed) {
        2 => LEVEL.load(Ordering::Relaxed),
        1 => 0,
        _ => start(),
    }
}

/// Whether the Lab reads the block now: whether to count frames, plots and messages.
#[inline(always)]
pub fn reading() -> bool {
    level() >= FRAMES
}

/// Whether the program started with the hook on (`LTL_HOOK=1` and its block made): whether the
/// Lab may read it at all this run.
pub fn started() -> bool {
    level();
    STARTED.load(Ordering::Relaxed) == 2
}

/// Whether the Lab reads the block in detail: whether the build's own profiling runs (what
/// [`crate::on`] answers).
#[inline(always)]
pub fn detailed() -> bool {
    level() == DETAIL
}

/// In detail, one frame in this many is timed (zones and the card's marks), and the sums are
/// scaled to all frames: the timing's cost is paid that much less often.
pub const SAMPLE_EVERY: u64 = 4;
/// Whether the frame going on now is timed (kept by [`frame`]).
static SAMPLED: AtomicBool = AtomicBool::new(true);
/// Every present so far. (Not the count of one reading, which starts again four times a second: a game under 16 fps never
/// had a fourth frame in one, so no more of its frames were timed.)
static PRESENTS: AtomicU64 = AtomicU64::new(0);

/// Whether to time now: in detail, on a sampled frame (what [`crate::connected`] answers).
#[inline(always)]
pub fn timing() -> bool {
    detailed() && SAMPLED.load(Ordering::Relaxed)
}

#[cold]
#[inline(never)]
fn start() -> u8 {
    static ONCE: OnceLock<bool> = OnceLock::new();
    let on = *ONCE.get_or_init(|| {
        if std::env::var("LTL_HOOK").map_or(true, |v| v.trim() != "1") {
            return false;
        }
        match block::open() {
            Some(view) => {
                let _ = std::thread::Builder::new().name("ltl-hook".into()).spawn(move || keep(view));
                true
            }
            None => false,
        }
    });
    STARTED.store(if on { 2 } else { 1 }, Ordering::Relaxed);
    0
}

/// What was gathered since the last publish.
#[derive(Default)]
struct Sums {
    presents: u64,
    /// Presents that ended a timed frame (in detail: one in [`SAMPLE_EVERY`]).
    sampled: u64,
    game_frames: u64,
    frame_ms_sum: f64,
    intervals: u64,
    frame_ms_max: f64,
    last_present: Option<Instant>,
    cpu: HashMap<Cow<'static, str>, Acc>,
    /// By (queue, phase name).
    phases: HashMap<(u8, String), Acc>,
    /// By (queue, phase name or "", kind of work).
    works: HashMap<(u8, String, String), Acc>,
    plots: HashMap<&'static str, f64>,
}

#[derive(Default, Clone, Copy, Debug, PartialEq)]
struct Acc {
    ms: f64,
    n: u64,
    longest: f64,
}

impl Acc {
    fn add(&mut self, ms: f64) {
        self.ms += ms;
        self.n += 1;
        self.longest = self.longest.max(ms);
    }
}

static SUMS: Mutex<Option<Sums>> = Mutex::new(None);
static MESSAGES: Mutex<VecDeque<(u64, String)>> = Mutex::new(VecDeque::new());

fn with<R>(f: impl FnOnce(&mut Sums) -> R) -> R {
    let mut held = SUMS.lock().unwrap_or_else(|e| e.into_inner());
    f(held.get_or_insert_with(Default::default))
}

/// A zone of the layer's being timed; added to the sums when dropped.
pub struct Open {
    name: Cow<'static, str>,
    at: Instant,
}

impl Drop for Open {
    fn drop(&mut self) {
        let ms = self.at.elapsed().as_secs_f64() * 1e3;
        let name = std::mem::replace(&mut self.name, Cow::Borrowed(""));
        with(|s| match s.cpu.get_mut(name.as_ref()) {
            Some(acc) => acc.add(ms),
            None => s.cpu.entry(name).or_default().add(ms),
        });
    }
}

/// A zone named `name`, timed until dropped.
#[inline]
pub fn zone(name: &'static str) -> Option<Open> {
    Some(Open { name: Cow::Borrowed(name), at: Instant::now() })
}

/// A zone whose name is made at run time.
#[inline]
pub fn zone_named(name: &str) -> Option<Open> {
    Some(Open { name: Cow::Owned(name.to_owned()), at: Instant::now() })
}

/// A frame presented.
pub fn frame() {
    let now = Instant::now();
    with(|s| {
        if let Some(last) = s.last_present {
            let ms = now.duration_since(last).as_secs_f64() * 1e3;
            s.frame_ms_sum += ms;
            s.intervals += 1;
            s.frame_ms_max = s.frame_ms_max.max(ms);
        }
        s.last_present = Some(now);
        s.presents += 1;
        if detailed() {
            s.sampled += u64::from(SAMPLED.load(Ordering::Relaxed));
            SAMPLED.store((PRESENTS.fetch_add(1, Ordering::Relaxed) + 1) % SAMPLE_EVERY == 0, Ordering::Relaxed);
        } else {
            SAMPLED.store(true, Ordering::Relaxed);
        }
    });
}

/// The end of one round of other periodic work: the title's own frames.
pub fn frame_named(name: &'static str) {
    if name.starts_with("title frame") {
        with(|s| s.game_frames += 1);
    }
}

/// A plot's value.
pub fn plot(name: &'static str, value: f64) {
    with(|s| {
        s.plots.insert(name, value);
    });
}

/// A line for the Lab, kept with its time; the newest [`MAX_MSGS`].
pub fn message(text: &str) {
    let mut held = MESSAGES.lock().unwrap_or_else(|e| e.into_inner());
    if held.len() == MAX_MSGS {
        held.pop_front();
    }
    held.push_back((block::ticks(), text.to_owned()));
}

/// A queue of the graphics card's zones, by its clock.
pub struct CardRow {
    queue: u8,
    tick_ns: f32,
    open: Mutex<Vec<(String, i64)>>,
}

impl CardRow {
    /// The row named `name` ("card: compute queue" is queue 1, any other 0).
    pub fn new(name: &str, tick_ns: f32) -> CardRow {
        CardRow { queue: u8::from(name.contains("compute")), tick_ns, open: Mutex::new(Vec::new()) }
    }

    pub fn begin(&self, name: &str, at: i64) {
        self.open.lock().unwrap_or_else(|e| e.into_inner()).push((name.to_owned(), at));
    }

    pub fn end(&self, at: i64) {
        let mut open = self.open.lock().unwrap_or_else(|e| e.into_inner());
        let Some((name, began)) = open.pop() else {
            return;
        };
        let ms = (at - began).max(0) as f64 * self.tick_ns as f64 / 1e6;
        let parent = open.last().map(|(p, _)| p.clone());
        drop(open);
        card(self.queue, name, parent, ms);
    }
}

/// A zone of the card's ended: a phase when its name is one (`phase <n>...`) and it is outermost,
/// else a kind of work inside `parent` (or none).
fn card(queue: u8, name: String, parent: Option<String>, ms: f64) {
    with(|s| match parent {
        None if name.starts_with("phase ") => s.phases.entry((queue, name)).or_default().add(ms),
        parent => s.works.entry((queue, parent.unwrap_or_default(), name)).or_default().add(ms),
    });
}

/// One published reading, as the block holds it.
#[derive(Default, Debug, PartialEq)]
pub struct Snapshot {
    pub period_ms: f32,
    pub presents: u32,
    pub game_frames: u32,
    pub frame_ms_avg: f32,
    pub frame_ms_max: f32,
    pub state: u32,
    pub entries: Vec<Entry>,
    pub messages: Vec<(u64, String)>,
}

#[derive(Debug, PartialEq, Clone)]
pub struct Entry {
    pub name: String,
    pub a: f32,
    pub b: f32,
    pub c: f32,
    pub kind: u16,
    pub extra: u16,
}

/// What `sums` gathered over `period_ms` makes: times a frame are over the title's own frames
/// where it gave any, else over those presented.
fn snapshot(sums: Sums, period_ms: f64, messages: Vec<(u64, String)>) -> Snapshot {
    let frames = if sums.game_frames > 0 { sums.game_frames } else { sums.presents }.max(1) as f64;
    // Timed on some frames only: their sums stand for that share of the frames.
    // At few frames a second a reading holds one timed frame or none: each then stands for SAMPLE_EVERY frames, so the
    // mean over the readings is right.
    let timed = match (sums.sampled, sums.presents) {
        (_, 0) => frames,
        (sampled, presents) if sampled > 0 && presents >= 2 * SAMPLE_EVERY => frames * sampled as f64 / presents as f64,
        _ => frames / SAMPLE_EVERY as f64,
    };
    let mut snap = Snapshot {
        period_ms: period_ms as f32,
        presents: sums.presents as u32,
        game_frames: sums.game_frames as u32,
        frame_ms_avg: if sums.intervals > 0 { (sums.frame_ms_sum / sums.intervals as f64) as f32 } else { 0.0 },
        frame_ms_max: sums.frame_ms_max as f32,
        messages,
        ..Default::default()
    };
    if sums.plots.get("pipelines being made").is_some_and(|&v| v > 0.0) {
        snap.state |= COMPILING;
    }
    let per = |acc: &Acc, kind: u16, extra: u16, name: &str| Entry {
        name: name.to_owned(),
        a: (acc.ms / timed) as f32,
        b: (acc.n as f64 / timed) as f32,
        c: acc.longest as f32,
        kind,
        extra,
    };
    let mut phases: Vec<_> = sums.phases.into_iter().collect();
    phases.sort_by(|a, b| b.1.ms.total_cmp(&a.1.ms));
    for ((queue, name), acc) in &phases {
        if name.ends_with(": front end") {
            snap.state |= MENU;
        }
        if name.contains("g-buffer") {
            snap.state |= WORLD;
        }
        snap.entries.push(per(acc, PHASE, u16::from(*queue), name));
    }
    let mut works: Vec<_> = sums.works.into_iter().collect();
    works.sort_by(|a, b| b.1.ms.total_cmp(&a.1.ms));
    for ((queue, parent, name), acc) in works.iter().take(512) {
        let extra = phases.iter().position(|((q, p), _)| q == queue && p == parent).map_or(NO_PHASE, |i| i as u16);
        snap.entries.push(per(acc, WORK, extra, name));
    }
    let mut cpu: Vec<_> = sums.cpu.into_iter().collect();
    cpu.sort_by(|a, b| b.1.ms.total_cmp(&a.1.ms));
    // A build that records the title's lists later on other threads (deferred) times few phases on the card; the
    // title's recording of each phase ("title records phase 35: g-buffer") is a zone on the CPU all the same.
    for (name, _) in &cpu {
        if name.starts_with("title records phase") && name.ends_with(": front end") {
            snap.state |= MENU;
        }
        if name.starts_with("title records phase") && name.contains("g-buffer") {
            snap.state |= WORLD;
        }
    }
    for (name, acc) in cpu.iter().take(256) {
        snap.entries.push(per(acc, CPU, 0, name));
    }
    let mut plots: Vec<_> = sums.plots.into_iter().collect();
    plots.sort_by_key(|(name, _)| *name);
    for (name, value) in plots {
        snap.entries.push(Entry { name: name.to_owned(), a: value as f32, b: 0.0, c: 0.0, kind: PLOT, extra: 0 });
    }
    snap.entries.truncate(MAX_ENTRIES);
    snap
}

fn put(buf: &mut [u8], at: usize, bytes: &[u8]) {
    buf[at..at + bytes.len()].copy_from_slice(bytes);
}

fn put_text(buf: &mut [u8], at: usize, room: usize, text: &str) {
    let mut take = text.len().min(room - 1);
    while !text.is_char_boundary(take) {
        take -= 1;
    }
    buf[at..at + room].fill(0);
    put(buf, at, &text.as_bytes()[..take]);
}

/// Writes the header's fixed part into a fresh block.
fn header(buf: &mut [u8], pid: u32, build: &str) {
    put(buf, 0, MAGIC);
    put(buf, 8, &VERSION.to_le_bytes());
    put(buf, PID_AT, &pid.to_le_bytes());
    put_text(buf, BUILD_AT, 64, build);
}

/// Writes `snap` into the snapshot part (the caller holds the sequence odd meanwhile).
fn write_snapshot(buf: &mut [u8], snap: &Snapshot) {
    let s = SNAP_AT;
    put(buf, s, &snap.period_ms.to_le_bytes());
    put(buf, s + 4, &snap.presents.to_le_bytes());
    put(buf, s + 8, &snap.game_frames.to_le_bytes());
    put(buf, s + 12, &snap.frame_ms_avg.to_le_bytes());
    put(buf, s + 16, &snap.frame_ms_max.to_le_bytes());
    put(buf, s + 20, &snap.state.to_le_bytes());
    put(buf, s + 24, &(snap.entries.len() as u32).to_le_bytes());
    put(buf, s + 28, &(snap.messages.len() as u32).to_le_bytes());
    for (i, e) in snap.entries.iter().enumerate() {
        let at = ENTRIES_AT + i * ENTRY;
        put_text(buf, at, NAME, &e.name);
        put(buf, at + 64, &e.a.to_le_bytes());
        put(buf, at + 68, &e.b.to_le_bytes());
        put(buf, at + 72, &e.c.to_le_bytes());
        put(buf, at + 76, &e.kind.to_le_bytes());
        put(buf, at + 78, &e.extra.to_le_bytes());
    }
    for (i, (tick, text)) in snap.messages.iter().enumerate() {
        let at = MSGS_AT + i * MSG;
        put(buf, at, &tick.to_le_bytes());
        put_text(buf, at + 8, MSG - 8, text);
    }
}

fn u32_at(buf: &[u8], at: usize) -> u32 {
    u32::from_le_bytes(buf[at..at + 4].try_into().unwrap())
}
fn f32_at(buf: &[u8], at: usize) -> f32 {
    f32::from_le_bytes(buf[at..at + 4].try_into().unwrap())
}
fn text_at(buf: &[u8], at: usize, room: usize) -> String {
    let b = &buf[at..at + room];
    String::from_utf8_lossy(&b[..b.iter().position(|&c| c == 0).unwrap_or(room)]).into_owned()
}

/// Reads the snapshot part back (as the Lab does; for the tests).
pub fn read_snapshot(buf: &[u8]) -> Snapshot {
    let s = SNAP_AT;
    let n = (u32_at(buf, s + 24) as usize).min(MAX_ENTRIES);
    let m = (u32_at(buf, s + 28) as usize).min(MAX_MSGS);
    Snapshot {
        period_ms: f32_at(buf, s),
        presents: u32_at(buf, s + 4),
        game_frames: u32_at(buf, s + 8),
        frame_ms_avg: f32_at(buf, s + 12),
        frame_ms_max: f32_at(buf, s + 16),
        state: u32_at(buf, s + 20),
        entries: (0..n)
            .map(|i| {
                let at = ENTRIES_AT + i * ENTRY;
                Entry {
                    name: text_at(buf, at, NAME),
                    a: f32_at(buf, at + 64),
                    b: f32_at(buf, at + 68),
                    c: f32_at(buf, at + 72),
                    kind: u16::from_le_bytes([buf[at + 76], buf[at + 77]]),
                    extra: u16::from_le_bytes([buf[at + 78], buf[at + 79]]),
                }
            })
            .collect(),
        messages: (0..m)
            .map(|i| {
                let at = MSGS_AT + i * MSG;
                (u64::from_le_bytes(buf[at..at + 8].try_into().unwrap()), text_at(buf, at + 8, MSG - 8))
            })
            .collect(),
    }
}

/// Whether a reader's time `reader` (0: never) is fresh at `now`.
fn fresh(reader: u64, now: u64) -> bool {
    reader != 0 && now.saturating_sub(reader) < STALE_MS
}

/// The level gathered for a reader's time and asked level (0, or above [`DETAIL`]: [`FRAMES`]).
fn level_for(reader: u64, asked: u32, now: u64) -> u8 {
    match (fresh(reader, now), asked) {
        (false, _) => 0,
        (true, 2) => DETAIL,
        (true, _) => FRAMES,
    }
}

/// The block's thread: keeps [`LEVEL`] and publishes while read.
fn keep(view: block::View) {
    let mut since = Instant::now();
    let mut was = 0;
    loop {
        std::thread::sleep(std::time::Duration::from_millis(50));
        let now = block::ticks();
        let reader = view.atomic(READER_AT).load(Ordering::Acquire);
        let asked = view.level().load(Ordering::Relaxed);
        let is = level_for(reader, asked, now);
        if is != was {
            // A new reading starts from nothing.
            *SUMS.lock().unwrap_or_else(|e| e.into_inner()) = None;
            since = Instant::now();
            LEVEL.store(is, Ordering::Relaxed);
            was = is;
        }
        if is == 0 || since.elapsed().as_millis() < u128::from(PUBLISH_MS) {
            continue;
        }
        let period = since.elapsed().as_secs_f64() * 1e3;
        since = Instant::now();
        let mut sums = SUMS.lock().unwrap_or_else(|e| e.into_inner()).take().unwrap_or_default();
        // The present after the gap is timed from the last one before it.
        let last = sums.last_present;
        with(|s| s.last_present = last);
        sums.last_present = None;
        let messages: Vec<_> = MESSAGES.lock().unwrap_or_else(|e| e.into_inner()).iter().cloned().collect();
        let snap = snapshot(sums, period, messages);
        let seq = view.atomic(SEQ_AT);
        let s = seq.load(Ordering::Relaxed);
        seq.store(s + 1, Ordering::Relaxed);
        std::sync::atomic::fence(Ordering::Release);
        // SAFETY: the mapped block, SIZE bytes, written only by this thread.
        write_snapshot(unsafe { view.bytes() }, &snap);
        view.atomic(WRITER_AT).store(now, Ordering::Relaxed);
        seq.store(s + 2, Ordering::Release);
    }
}

mod block {
    use std::sync::atomic::{AtomicU32, AtomicU64};
    use windows_sys::Win32::Foundation::INVALID_HANDLE_VALUE;
    use windows_sys::Win32::System::Memory::{CreateFileMappingW, FILE_MAP_ALL_ACCESS, MapViewOfFile, PAGE_READWRITE};
    use windows_sys::Win32::System::SystemInformation::GetTickCount64;

    pub fn ticks() -> u64 {
        // SAFETY: no arguments.
        unsafe { GetTickCount64() }
    }

    /// The mapped block, for the life of the process.
    pub struct View(*mut u8);
    // SAFETY: the view is never unmapped; its writer is one thread, its words read through atomics.
    unsafe impl Send for View {}

    impl View {
        pub fn atomic(&self, at: usize) -> &AtomicU64 {
            // SAFETY: 8-aligned offsets inside the mapped block, which lives as long as the process.
            unsafe { &*(self.0.add(at) as *const AtomicU64) }
        }
        /// The level the reader asks for (it writes it before its time).
        pub fn level(&self) -> &AtomicU32 {
            // SAFETY: a 4-aligned offset inside the mapped block, which lives as long as the process.
            unsafe { &*(self.0.add(super::LEVEL_AT) as *const AtomicU32) }
        }
        /// # Safety
        /// Only the block's thread writes the bytes.
        #[allow(clippy::mut_from_ref)]
        pub unsafe fn bytes(&self) -> &mut [u8] {
            // SAFETY: the caller's word.
            unsafe { std::slice::from_raw_parts_mut(self.0, super::SIZE) }
        }
    }

    pub fn open() -> Option<View> {
        let pid = std::process::id();
        let name: Vec<u16> = format!("Local\\LTL-hook-{pid}").encode_utf16().chain([0]).collect();
        // SAFETY: a paging-file mapping of SIZE bytes under a NUL-ended name; it and its view are kept.
        let view = unsafe {
            let mapping = CreateFileMappingW(INVALID_HANDLE_VALUE, std::ptr::null(), PAGE_READWRITE, 0, super::SIZE as u32, name.as_ptr());
            if mapping.is_null() {
                return None;
            }
            MapViewOfFile(mapping, FILE_MAP_ALL_ACCESS, 0, 0, super::SIZE).Value as *mut u8
        };
        if view.is_null() {
            return None;
        }
        let build = std::env::current_exe()
            .ok()
            .and_then(|p| p.file_name().map(|n| n.to_string_lossy().into_owned()))
            .unwrap_or_default();
        let v = View(view);
        // SAFETY: fresh block; no reader can see half a header that matters (the sequence is 0).
        super::header(unsafe { v.bytes() }, pid, &build);
        Some(v)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn sums_nested_card_zones() {
        let row = CardRow::new("card: graphics queue", 1000.0); // 1 tick = 1 µs
        *SUMS.lock().unwrap() = None;
        row.begin("phase 22: cascade shadows", 0);
        row.begin("draws into shadow map", 0);
        row.end(6000);
        row.begin("dispatches", 6000);
        row.end(10000);
        row.end(10000);
        let sums = SUMS.lock().unwrap().take().unwrap();
        assert_eq!(sums.phases[&(0, "phase 22: cascade shadows".to_owned())].ms, 10.0);
        let snap = snapshot(sums, 250.0, vec![]);
        let phase = snap.entries.iter().position(|e| e.kind == PHASE).unwrap();
        let works: Vec<_> = snap.entries.iter().filter(|e| e.kind == WORK).collect();
        assert_eq!(works.len(), 2);
        assert_eq!(works[0].a, 6.0);
        assert_eq!(works[1].a, 4.0);
        assert!(works.iter().all(|w| w.extra as usize == phase));
    }

    #[test]
    fn snapshot_roundtrip() {
        let mut buf = vec![0u8; SIZE];
        header(&mut buf, 42, "vodka.exe");
        let snap = Snapshot {
            period_ms: 250.0,
            presents: 15,
            game_frames: 15,
            frame_ms_avg: 16.6,
            frame_ms_max: 40.0,
            state: WORLD,
            entries: vec![Entry { name: "phase 35: g-buffer".into(), a: 3.5, b: 1.0, c: 4.0, kind: PHASE, extra: 0 }],
            messages: vec![(7, "pipeline made".into())],
        };
        write_snapshot(&mut buf, &snap);
        assert_eq!(&buf[..8], MAGIC);
        assert_eq!(u32_at(&buf, PID_AT), 42);
        assert_eq!(text_at(&buf, BUILD_AT, 64), "vodka.exe");
        assert_eq!(read_snapshot(&buf), snap);
    }

    #[test]
    fn stops_when_reader_stale() {
        assert!(fresh(10_000, 10_500));
        assert!(!fresh(10_000, 11_500));
        assert!(!fresh(0, 500));
    }

    #[test]
    fn sampled_sums_stand_for_all_frames() {
        let mut sums = Sums { presents: 40, sampled: 10, ..Default::default() };
        sums.phases.insert((0, "phase 22: cascade shadows".into()), Acc { ms: 20.0, n: 10, longest: 2.5 });
        let snap = snapshot(sums, 250.0, vec![]);
        assert_eq!(snap.entries[0].a, 2.0);
        assert_eq!(snap.entries[0].b, 1.0);
    }

    /// Ten seconds of a pass of 10 ms a frame, published four times a second: told as 10 ms at any frame rate.
    #[test]
    fn few_frames_a_second_are_timed_too() {
        for fps in [5, 12, 20, 60] {
            let (mut told, mut readings, mut sums) = (0.0, 0, Sums::default());
            let mut timed = true;
            for frame in 1..=fps * 10u64 {
                if timed {
                    sums.phases.entry((0, "phase 22: cascade shadows".into())).or_default().add(10.0);
                }
                sums.presents += 1;
                sums.sampled += u64::from(timed);
                timed = frame % SAMPLE_EVERY == 0;
                if frame * 4 / fps != (frame - 1) * 4 / fps {
                    told += snapshot(std::mem::take(&mut sums), 250.0, vec![]).entries.first().map_or(0.0, |e| e.a);
                    readings += 1;
                }
            }
            let mean = told / readings as f32;
            assert!((9.0..=11.0).contains(&mean), "{fps} fps: {mean} ms");
        }
    }

    #[test]
    fn levels() {
        assert_eq!(level_for(10_000, 2, 10_500), DETAIL);
        assert_eq!(level_for(10_000, 1, 10_500), FRAMES);
        // A reader that writes no level gets the cheap one.
        assert_eq!(level_for(10_000, 0, 10_500), FRAMES);
        assert_eq!(level_for(10_000, 2, 11_500), 0);
    }

    #[test]
    fn state_bits() {
        let mut sums = Sums::default();
        sums.plots.insert("pipelines being made", 3.0);
        sums.phases.insert((0, "phase 31: front end".into()), Acc { ms: 1.0, n: 1, longest: 1.0 });
        let snap = snapshot(sums, 250.0, vec![]);
        assert_eq!(snap.state, COMPILING | MENU);
    }

    #[test]
    fn state_from_recorded_phases() {
        let mut sums = Sums::default();
        sums.cpu.insert(Cow::Borrowed("title records phase 65: g-buffer, depth prepass"), Acc { ms: 6.0, n: 1, longest: 6.0 });
        assert_eq!(snapshot(sums, 250.0, vec![]).state, WORLD);
    }

    #[test]
    fn long_names_cut_whole() {
        let mut buf = vec![0u8; 200];
        put_text(&mut buf, 0, 64, &"é".repeat(40));
        assert_eq!(text_at(&buf, 0, 64), "é".repeat(31));
    }
}
