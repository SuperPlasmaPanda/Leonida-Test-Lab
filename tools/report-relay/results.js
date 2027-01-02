// Community results: the relay's half of the community board (design: docs/superpowers/specs/2026-12-20-community-board-design.md).
//   validateResult  one shared run as the Lab sends it -> a clean row, or an error string
//   pcRows          stored rows -> one row per PC and setup (that PC's median), what GET /board hands out to a Lab up to
//                   3.0.2 and a website of its time, which work out their averages themselves
//   (board.js: the leaderboard itself, its averages worked out, for every newer client)
// Pure functions (tested by test.mjs); the routes are in worker.js.

import { settle } from "./flights.js";

// benchmark: the camera flight and then the deck spin in one start of the game (Lab 3.2). Its numbers are the average of its parts', each counting the same.
export const TESTS = ["benchmark", "deck-spin", "camera-flight"];
export const MODES = ["dlaa", "quality", "balanced", "performance", "ultra-performance", "native", "other"];
// the upscaler that made the picture (a Lab before 2.0.13 sends none: those runs were DLSS)
export const UPSCALERS = ["dlss", "xess", "fsr"];
export const RESULTS_PER_DAY = 300;
// the system the Lab ran on (a Lab before 3.0 sends none: it ran on Windows). Linux and Windows results are never on one
// board: Windows measures with PresentMon, Linux with the Lab's own Vulkan layer, so they are setups of their own.
export const SYSTEMS = ["windows", "linux"];

// text from a PC: no control characters, none that is invisible or turns the text around, no markup, trimmed and cut to max
// (and no half of an emoji, sent so or cut so: the website can't make a link of it, and one such name left every visitor with no board at all)
const clean = (s, max) => String(s).replace(/[\u0000-\u001f\u007f-\u009f\u061c\u200b-\u200f\u2028-\u202e\u2060-\u206f\ufeff<>]/g, " ").replace(/\s+/g, " ").trim().slice(0, max).replace(/\p{Cs}/gu, "").trim();
const num = (v, lo, hi) => typeof v === "number" && Number.isFinite(v) && v >= lo && v <= hi;

// A build's version ("0.7.1.3", "0.7.1.3 · native"): four numbers there are no network address. (the Lab's rule: BugReport.ScrubVersion)
export function scrubVersion(s, scrub) { const number = (/^v?\d+(\.\d+)+(?=$| · )/i.exec(s) || [""])[0]; return number + scrub(s.slice(number.length)); }

export function validateResult(r, scrub = s => s) {
  if (!r || typeof r !== "object" || Array.isArray(r)) return "not a JSON object";
  if (r.schema !== 1) return "unknown schema";
  if (!/^[0-9a-f]{16}$/.test(r.lab_id || "")) return "bad lab_id";
  if (!/^\d{1,4}\.\d{1,4}\.\d{1,4}$/.test(r.lab_version || "")) return "bad lab_version";
  if (!TESTS.includes(r.test)) return "unknown test";
  if (!MODES.includes(r.dlss_mode)) return "unknown dlss_mode";
  if (typeof r.rr !== "boolean") return "bad rr";
  if (r.locked != null && typeof r.locked !== "boolean") return "bad locked";
  if (r.motion_blur != null && r.motion_blur !== "off") return "bad motion_blur";
  if ((r.locked || r.test === "benchmark") && r.motion_blur !== "off") return "a locked test has motion blur off";
  if (r.upscaler != null && !UPSCALERS.includes(r.upscaler)) return "unknown upscaler";
  if (r.system != null && !SYSTEMS.includes(r.system)) return "unknown system";
  if (!Number.isInteger(r.width) || !Number.isInteger(r.height) || !num(r.width, 320, 8192) || !num(r.height, 240, 8192)) return "bad size";
  const out = { lab_version: r.lab_version, test: r.test, width: r.width, height: r.height, dlss_mode: r.dlss_mode, upscaler: r.upscaler ?? "dlss", rr: r.rr ? 1 : 0, system: r.system ?? "windows" };
  for (const [k, max, need] of [["build_name", 60, true], ["build_version", 100, true], ["gpu", 80, true], ["cpu", 80, true], ["driver", 40, false], ["windows_build", 40, false]]) {
    const v = r[k];
    if (v == null || v === "") { if (need) return "no " + k; out[k] = null; continue; }
    if (typeof v !== "string" || v.length > 400) return "bad " + k;
    out[k] = clean(k === "build_version" ? scrubVersion(v, scrub) : scrub(v), max); if (need && !out[k]) return "no " + k;
  }
  // the saved game the test started from (a hash of its files): results from different saves are never compared
  if (r.save_fingerprint != null && !/^[0-9a-f]{16}$/.test(r.save_fingerprint)) return "bad save_fingerprint";
  out.save_fingerprint = r.save_fingerprint ?? "";
  out.build_fingerprint = r.build_fingerprint == null ? null : /^[0-9a-f]{16}$/.test(r.build_fingerprint) ? r.build_fingerprint : "bad";
  if (out.build_fingerprint === "bad") return "bad build_fingerprint";
  // the numbers: anything a real run can't give is refused
  if (!num(r.fps_median, 1, 500)) return "bad fps_median";
  if (r.fps_average != null && !num(r.fps_average, 1, 500)) return "bad fps_average";
  if (!num(r.low_1, 0.1, r.fps_median * 1.05)) return "bad low_1";
  if (r.low_01 != null && !num(r.low_01, 0.01, r.low_1 * 1.05)) return "bad low_01";
  if (r.stutters != null && !(Number.isInteger(r.stutters) && num(r.stutters, 0, 100000))) return "bad stutters";
  if (r.frametime_p99_ms != null && !num(r.frametime_p99_ms, 1, 2000)) return "bad frametime_p99_ms";
  if (!num(r.seconds, 19.5, 3600)) return "bad seconds";   // (a test of 20 s, the shortest, less what its start and end cost: the Lab's limit too, Community.MinSeconds)
  if (r.gpu_vram_gb != null && !num(r.gpu_vram_gb, 0, 256)) return "bad gpu_vram_gb";
  // how long the CPU and the card were busy per frame (medians, PresentMon): what held this PC back
  for (const k of ["cpu_busy_ms", "gpu_busy_ms"]) if (r[k] != null && !num(r[k], 0, 2000)) return "bad " + k;
  if (r.ram_gb != null && !num(r.ram_gb, 0, 4096)) return "bad ram_gb";
  // the numbers must agree with each other (a hand-typed fake rarely gets them all to line up)
  const ft = 1000 / r.fps_median;
  if (r.fps_average != null && (r.fps_average > r.fps_median * 1.3 || r.fps_average < r.fps_median * 0.6)) return "fps_average doesn't fit fps_median";
  const parts = r.test === "benchmark" ? checkParts(r) : null; if (typeof parts === "string") return parts;
  const hist = parts ? parts.flatMap(p => p.frame_hist) : r.frame_hist;
  // Every test carries its frame times (PresentMon, every frame; a camera flight's cut to the flight itself), and
  // checkHist works the summary out again from them.
  if (hist == null) return (r.test === "deck-spin" ? "a deck spin" : "a camera flight") + " needs its frame_hist";
  if (r.cpu_busy_ms != null && r.gpu_busy_ms != null) {
    // (busy can't be much longer than a frame; uncapped, the part that holds it back is busy for most of each frame)
    // (the benchmark's busy times are the average of its parts': held against the average of the parts' frames, or very different parts look wrong)
    const usual = parts ? parts.reduce((sum, p) => sum + 1000 / p.fps_median, 0) / parts.length : ft;
    if (Math.max(r.cpu_busy_ms, r.gpu_busy_ms) > usual * 1.3) return "busy times longer than a frame";
    if (Math.max(r.cpu_busy_ms, r.gpu_busy_ms) < usual * 0.4) return "busy times too short for an uncapped run";
  }
  // the frame times themselves (PresentMon, every frame), as counts per half millisecond: the summary is worked out again from them
  if (!parts) { const why = checkHist(r); if (why) return why; }
  for (const k of ["fps_median", "fps_average", "low_1", "low_01", "stutters", "frametime_p99_ms", "seconds", "gpu_vram_gb", "ram_gb", "cpu_busy_ms", "gpu_busy_ms"]) out[k] = r[k] ?? null;
  // what the run changed from its build's defaults (the Lab works it out: Community.Changes): the board's *. None: null
  const ch = checkChanges(r.changes, scrub); if (typeof ch === "string") return ch;
  out.changes = ch ? JSON.stringify(ch) : null;
  out.parts = parts ? JSON.stringify(parts.map(({ frame_hist, ...p }) => p)) : null;
  settle(out, hist); if (r.motion_blur === "off") out.timing = r.locked ? "locked" : "blur-off";
  if ((parts ? parts.map(p => p.frame_hist) : [hist]).some(h => framesOf(h) < LOW01_FRAMES)) out.low_01 = null;
  return out;
}

const framesOf = h => h.reduce((a, p) => a + p[1], 0);

// The benchmark's parts: [{name, seconds, fps_median, low_1, low_01, frame_hist}], in the order they were run. Each is checked against its own
// frame times as a test by itself is, and the run's numbers must be their average. Answers the clean list, or an error string.
export const MAX_PARTS = 12;
export function checkParts(r) {
  if (!Array.isArray(r.parts) || r.parts.length < 2 || r.parts.length > MAX_PARTS) return "the benchmark needs its parts";
  const out = [];
  for (const p of r.parts) {
    if (!p || typeof p !== "object" || !/^[a-z0-9][a-z0-9 -]{0,29}$/.test(p.name || "") || out.some(o => o.name === p.name)) return "bad parts: name";
    if (!num(p.fps_median, 1, 500) || !num(p.low_1, 0.1, p.fps_median * 1.05) || !num(p.seconds, 19.5, 600) || (p.low_01 != null && !num(p.low_01, 0.01, p.low_1 * 1.05))) return "bad parts: numbers of " + p.name;
    const why = checkHist(p); if (why) return why + " (" + p.name + ")";
    out.push({ name: p.name, seconds: p.seconds, fps_median: p.fps_median, low_1: p.low_1, low_01: framesOf(p.frame_hist) < LOW01_FRAMES ? null : p.low_01 ?? null, frame_hist: p.frame_hist });
  }
  // (each number is kept to a tenth, so the average of the parts can be a tenth off)
  for (const k of ["fps_median", "low_1"]) if (Math.abs(out.reduce((a, p) => a + p[k], 0) / out.length - r[k]) > 0.11) return k + " isn't the average of the parts";
  if (r.low_01 != null && out.every(p => framesOf(p.frame_hist) >= LOW01_FRAMES) && (out.some(p => p.low_01 == null) || Math.abs(out.reduce((a, p) => a + p.low_01, 0) / out.length - r.low_01) > 0.11)) return "low_01 isn't the average of the parts";
  if (Math.abs(out.reduce((a, p) => a + p.seconds, 0) - r.seconds) > 1 + out.length * 0.1) return "seconds aren't those of the parts";
  return out;
}
// a stored row's parts, as a list (another test, or none: [])
export const partsOf = r => { try { const v = JSON.parse(r.parts ?? "[]"); return Array.isArray(v) ? v : []; } catch { return []; } };
// Which parts a benchmark was made of: one with more of them (more places, later) is another test.
export const partNames = r => partsOf(r).map(p => p.name).join("+");

// The 0.1% low of fewer frames than this is one single frame, whatever a Lab sends for it: such a run has none.
export const LOW01_FRAMES = 1000;
// A stored run's 0.1% low, or null. New runs were counted as they came in (validateResult); how many frames an older one had is
// its fps x its seconds, both kept to a tenth: only one that cannot have had enough loses its number.
export function low01Of(r) {
  if (r.test === "benchmark") return r.low_01 ?? null;   // (each part was counted as it came in)
  const fps = r.fps_average ?? r.fps_median;
  return r.low_01 == null || (r.seconds != null && (fps + 0.05) * (r.seconds + 0.05) < LOW01_FRAMES) ? null : r.low_01;
}

// changes: [{setting, value, why?}, ...] (at most 60, a whole preset; its settings say "preset <name>" as why): a setting name in capitals, its value and why, plain short text.
// Answers the clean list sorted by setting, null for none, or an error string.
export const MAX_CHANGES = 60;
export function checkChanges(c, scrub = s => s) {
  const own = s => scrub("v=" + s).slice(2).replace(/<(\w+)>/g, "($1)");   // (a value can be a file or a folder of the person's: "(path)")
  if (c == null) return null;
  if (!Array.isArray(c) || c.length > MAX_CHANGES) return "bad changes";
  const out = [];
  for (const x of c) {
    if (!x || typeof x !== "object" || Array.isArray(x)) return "bad changes";
    if (typeof x.setting !== "string" || !/^[A-Z][A-Z0-9_]{1,59}$/.test(x.setting)) return "bad changes: setting";
    if (typeof x.value !== "string" || x.value.length > 60 || clean(x.value, 60) !== x.value) return "bad changes: value";
    if (x.why != null && (typeof x.why !== "string" || x.why.length > 60 || !clean(x.why, 60))) return "bad changes: why";
    const value = own(x.value);
    if (out.some(o => o.setting === x.setting)) return "bad changes: a setting twice";
    out.push(x.why == null ? { setting: x.setting, value } : { setting: x.setting, value, why: clean(own(x.why), 60) });
  }
  out.sort((a, b) => a.setting < b.setting ? -1 : a.setting > b.setting ? 1 : 0);
  return out.length ? out : null;
}
// a stored row's changes, as a list (bad or none: [])
export const changesOf = r => { try { const v = typeof r.changes === "string" ? JSON.parse(r.changes) : r.changes; return Array.isArray(v) ? v : []; } catch { return []; } };
// Which version of the test a run is of. "locked": cars, people, wind, clouds, time and starting moment were the same as in every other run
// (a Lab from 3.2, where its add-on could do that), and motion blur was off. "blur-off": a Lab from 3.2 where they still differed (Linux), with
// motion blur off. Any other result is of the older version, which had motion blur unless a person turned it off, and does not say; "old": one
// that may read high as well. They are never averaged, ranked or compared with each other.
export const versionOf = r => ["locked", "blur-off", "old"].includes(r.timing) ? r.timing : "";
// what the changes add to a setup's key: the settings and their values, sorted ("" for a run that changed nothing).
// The reasons are left out: the same change with another note is the same setup.
export const changeKey = r => changesOf(r).map(x => x.setting + "=" + x.value).sort().join(" ");

// frame_hist: [[half-ms bucket, frames], ...] (bucket b = frame times from b/2 to b/2 + 0.5 ms)
export function checkHist(r) {
  const h = r.frame_hist;
  if (!Array.isArray(h) || h.length > 4000 || h.some(p => !Array.isArray(p) || p.length !== 2 || !Number.isInteger(p[0]) || !Number.isInteger(p[1]) || p[0] < 0 || p[0] > 20000 || p[1] < 1)) return "bad frame_hist";
  const sorted = [...h].sort((a, b) => a[0] - b[0]), n = sorted.reduce((a, p) => a + p[1], 0);
  if (n < 19.5 * 10) return "too few frames";   // (20 s, the shortest test, at 10 fps: a slow PC's run counts too)
  const at = q => { let c = 0; for (const [b, k] of sorted) { c += k; if (c > n * q) return b / 2 + 0.25; } return sorted[sorted.length - 1][0] / 2 + 0.25; };
  const med = at(0.5), p99 = at(0.99), secs = sorted.reduce((a, [b, k]) => a + (b / 2 + 0.25) * k, 0) / 1000;
  // (a bucket is half a millisecond wide, its middle up to 0.25 ms off: at 200 fps that alone is 10 fps)
  const off = fps => fps * fps * 0.25 / 1000;
  if (Math.abs(1000 / med - r.fps_median) > r.fps_median * 0.04 + 0.3 + off(r.fps_median)) return "fps_median doesn't fit the frame times";
  if (Math.abs(1000 / p99 - r.low_1) > r.low_1 * 0.06 + 0.3 + off(r.low_1)) return "low_1 doesn't fit the frame times";
  if (Math.abs(secs - r.seconds) > r.seconds * 0.1 + 1) return "seconds don't fit the frame times";
  return null;
}

export function median(xs) {
  const v = xs.filter(x => typeof x === "number" && Number.isFinite(x)).sort((a, b) => a - b);
  if (!v.length) return null;
  const m = v.length >> 1;
  return v.length % 2 ? v[m] : (v[m - 1] + v[m]) / 2;
}
export const r2 = x => x == null ? null : Math.round(x * 10) / 10;

// what makes two results comparable (the same setup: build, test, picture and PC parts)
export const SETUP = ["system", "test", "save_fingerprint", "width", "height", "upscaler", "dlss_mode", "rr", "gpu", "cpu", "build_name", "build_version"];
// what held it back, by how much of each frame the card is busy: the Lab's own rule (Frames.Limit in src/Ltl.Core/Frames.cs says why; the
// website has the same). 95% or more: the card; 80% or more: both (the card, where the processor has time left); under it the processor, or a frame limit where that has time left too
export const limitedBy = (fps, c, g) => !(fps > 0) || c == null || g == null ? null : g * fps >= 950 || g * fps >= 800 && c * fps < 800 ? "GPU" : g * fps >= 800 ? "both" : c * fps >= 800 ? "CPU" : "cap";
export const keyOf = (r, extra = []) => [...SETUP, ...extra].map(k => r[k]).concat([changeKey(r), versionOf(r), partNames(r)]).join("\u0001");

// One spelling per build: the same build and version sent by different Lab versions ("Lmb" / "LMB", "0.7.0-hotfix2" /
// "0.7.0 · hotfix2") would split into rows of their own. Names that match once case, spaces and punctuation are ignored
// take the newest spelling (rows come newest first).
// (letters of every alphabet: two names in Chinese or Cyrillic are not one name)
export const nameKey = s => String(s ?? "").toLowerCase().replace(/[^\p{L}\p{N}]+/gu, " ").trim();
// ("v0.9.1" is "0.9.1": some builds name themselves with the v; the same rule as the website's. What was sent stays stored.)
export const plainVersion = s => String(s ?? "").trim().replace(/^v\.?\s*(?=\d)/i, "");
export function sameNames(rows) {
  const spell = { build_name: new Map(), build_version: new Map() };
  return rows.map(r => {
    const o = { ...r, build_version: plainVersion(r.build_version) };
    for (const k of ["build_name", "build_version"]) { const m = spell[k], n = nameKey(o[k]); if (!m.has(n)) m.set(n, o[k]); o[k] = m.get(n); }
    return o;
  });
}

// rows (newest first, as stored) -> each PC's newest 20 runs of each setup, newest first (extra: what else keeps two runs apart)
export function pcRuns(rows, extra = () => "") {
  const by = new Map();
  for (const r of sameNames(rows)) {
    const k = keyOf(r, ["pc"]) + "\u0001" + extra(r);
    const g = by.get(k) || by.set(k, []).get(k);
    if (g.length < 20) g.push(r);
  }
  return [...by.values()];
}
// what a PC's row says beside its numbers, and every one of its runs, newest first: the website and the Lab open a row to show
// them (numbers only, nothing more about the PC)
export function pcRow(g) {
  const f = g[0];
  const row = { pc: f.pc.slice(0, 8), ram_gb: f.ram_gb, gpu_vram_gb: f.gpu_vram_gb, driver: f.driver, lab_version: f.lab_version, last: f.received, runs: g.length };
  for (const k of SETUP) row[k] = k === "rr" ? !!f[k] : k === "upscaler" ? f[k] ?? "dlss" : k === "system" ? f[k] ?? "windows" : f[k];
  if (versionOf(f)) row.timing = versionOf(f);
  row.changes = changesOf(f);   // (the same for every run of the row: they are part of its key)
  row.all = g.map(x => ({ at: x.received, lab_version: x.lab_version, fps_median: r2(x.fps_median), low_1: r2(x.low_1), low_01: r2(low01Of(x)), cpu_busy_ms: r2(x.cpu_busy_ms), gpu_busy_ms: r2(x.gpu_busy_ms), ...(partsOf(x).length ? { parts: partsOf(x) } : {}), ...(x.timing && x.timing !== "locked" && x.timing !== "blur-off" ? { timing: x.timing } : {}) }));
  return row;
}
// rows (newest first, as stored) -> one row per PC and setup: that PC's median of its newest 20 runs
export function pcRows(rows) {
  return pcRuns(rows).map(g => {
    const { all, ...row } = pcRow(g);
    for (const k of ["fps_median", "low_1", "low_01", "stutters", "cpu_busy_ms", "gpu_busy_ms"]) row[k] = r2(median(g.map(x => k === "low_01" ? low01Of(x) : x[k])));
    row.all = all;
    return row;
  });
}

// Hidden PCs (hidden: short pc codes the owner hid) leave the board; a new outlier waits: a PC much faster (over 35%) than the
// other PCs with the same card, build and picture setting, with no other PC near it (within 10%), is "unconfirmed" until one is.
// PCs with another processor say what is usual only where their card was the limit: a faster processor explains the rest.
// The website and the Lab show unconfirmed rows apart and never count them.
export const OUTLIER = 1.35;
// What a client is sent of the board: a Lab before 3.0, and any client that does not ask for every system, knows no Linux
// rows and would put them on its Windows board, so it gets the Windows ones alone. A 3.0 Lab and the website ask with ?systems=all.
// The same for the tests of 3.2 (locked, and without motion blur): a Lab before 3.2 would rank them with the older version, which is what it runs itself. A newer one asks with ?locked=1.
export const wants = url => { const q = new URL(url).searchParams, all = q.get("systems") === "all", locked = q.get("locked") === "1"; return r => (all || (r.system ?? "windows") === "windows") && (locked || r.timing !== "locked" && r.timing !== "blur-off"); };
export const forClient = (rows, url) => rows.filter(wants(url));

export function vet(rows, hidden = []) {
  const shown = rows.filter(r => !hidden.includes(r.pc));
  const peerKey = r => ["system", "test", "save_fingerprint", "width", "height", "upscaler", "dlss_mode", "rr", "gpu", "build_name", "build_version"].map(k => r[k]).concat([changeKey(r), versionOf(r), r.spin ?? "", r.names ?? ""]).join("\u0001");
  const by = new Map(); for (const r of shown) { const k = peerKey(r); (by.get(k) || by.set(k, []).get(k)).push(r); }
  for (const like of by.values()) { const least = Math.min(...like.map(x => x.fps_median)); for (const r of like) {
    if (!(r.fps_median > least * OUTLIER)) { r.unconfirmed = false; continue; }   // (the middle of the others is no lower than the lowest: no need to look)
    const others = like.filter(x => x.pc !== r.pc), usual = others.filter(x => x.cpu === r.cpu || ["GPU", null].includes(limitedBy(x.fps_median, x.cpu_busy_ms, x.gpu_busy_ms)));
    const mid = median(usual.map(x => x.fps_median));
    r.unconfirmed = usual.length > 0 && r.fps_median > mid * OUTLIER && !others.some(x => Math.abs(x.fps_median - r.fps_median) <= r.fps_median * 0.1);
  } }
  return shown;
}
