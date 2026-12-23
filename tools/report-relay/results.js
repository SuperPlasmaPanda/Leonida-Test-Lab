// Community results: the relay's half of the community board (design: docs/superpowers/specs/2026-12-20-community-board-design.md).
//   validateResult  one shared run as the Lab sends it -> a clean row, or an error string
//   pcRows          stored rows -> one row per PC and setup (that PC's median), what GET /board hands out
//   groupBoard      PC rows -> one row per setup: the MIDDLE of the PCs' medians (so one PC, or one fake, can't move it)
// Pure functions (tested by test.mjs); the routes are in worker.js.

import { settle } from "./flights.js";

export const TESTS = ["deck-spin", "camera-flight"];
export const MODES = ["dlaa", "quality", "balanced", "performance", "ultra-performance", "native", "other"];
// the upscaler that made the picture (a Lab before 2.0.13 sends none: those runs were DLSS)
export const UPSCALERS = ["dlss", "xess", "fsr"];
export const RESULTS_PER_DAY = 60;
// the system the Lab ran on (a Lab before 3.0 sends none: it ran on Windows). Linux and Windows results are never on one
// board: Windows measures with PresentMon, Linux with the Lab's own Vulkan layer, so they are setups of their own.
export const SYSTEMS = ["windows", "linux"];

// text from a PC: no control characters, none that is invisible or turns the text around, no markup, trimmed and cut to max
const clean = (s, max) => String(s).replace(/[\u0000-\u001f\u007f-\u009f\u200b-\u200f\u2028-\u202e\u2060-\u206f\ufeff<>]/g, " ").replace(/\s+/g, " ").trim().slice(0, max);
const num = (v, lo, hi) => typeof v === "number" && Number.isFinite(v) && v >= lo && v <= hi;

export function validateResult(r, scrub = s => s) {
  if (!r || typeof r !== "object" || Array.isArray(r)) return "not a JSON object";
  if (r.schema !== 1) return "unknown schema";
  if (!/^[0-9a-f]{16}$/.test(r.lab_id || "")) return "bad lab_id";
  if (!/^\d{1,4}\.\d{1,4}\.\d{1,4}$/.test(r.lab_version || "")) return "bad lab_version";
  if (!TESTS.includes(r.test)) return "unknown test";
  if (!MODES.includes(r.dlss_mode)) return "unknown dlss_mode";
  if (typeof r.rr !== "boolean") return "bad rr";
  if (r.upscaler != null && !UPSCALERS.includes(r.upscaler)) return "unknown upscaler";
  if (r.system != null && !SYSTEMS.includes(r.system)) return "unknown system";
  if (!Number.isInteger(r.width) || !Number.isInteger(r.height) || !num(r.width, 320, 8192) || !num(r.height, 240, 8192)) return "bad size";
  const out = { lab_version: r.lab_version, test: r.test, width: r.width, height: r.height, dlss_mode: r.dlss_mode, upscaler: r.upscaler ?? "dlss", rr: r.rr ? 1 : 0, system: r.system ?? "windows" };
  for (const [k, max, need] of [["build_name", 60, true], ["build_version", 40, true], ["gpu", 80, true], ["cpu", 80, true], ["driver", 40, false], ["windows_build", 40, false]]) {
    const v = r[k];
    if (v == null || v === "") { if (need) return "no " + k; out[k] = null; continue; }
    if (typeof v !== "string" || v.length > 400) return "bad " + k;
    out[k] = clean(scrub(v), max); if (need && !out[k]) return "no " + k;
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
  // Every test carries its frame times (PresentMon, every frame; a camera flight's cut to the flight itself), and
  // checkHist works the summary out again from them.
  if (r.frame_hist == null) return (r.test === "deck-spin" ? "a deck spin" : "a camera flight") + " needs its frame_hist";
  if (r.cpu_busy_ms != null && r.gpu_busy_ms != null) {
    // (busy can't be much longer than a frame; uncapped, the part that holds it back is busy for most of each frame)
    if (Math.max(r.cpu_busy_ms, r.gpu_busy_ms) > ft * 1.3) return "busy times longer than a frame";
    if (Math.max(r.cpu_busy_ms, r.gpu_busy_ms) < ft * 0.4) return "busy times too short for an uncapped run";
  }
  // the frame times themselves (PresentMon, every frame), as counts per half millisecond: the summary is worked out again from them
  if (r.frame_hist != null) { const why = checkHist(r); if (why) return why; }
  for (const k of ["fps_median", "fps_average", "low_1", "low_01", "stutters", "frametime_p99_ms", "seconds", "gpu_vram_gb", "ram_gb", "cpu_busy_ms", "gpu_busy_ms"]) out[k] = r[k] ?? null;
  // what the run changed from its build's defaults (the Lab works it out: Community.Changes): the board's *. None: null
  const ch = checkChanges(r.changes, scrub); if (typeof ch === "string") return ch;
  out.changes = ch ? JSON.stringify(ch) : null;
  return settle(out, r.frame_hist);
}

// changes: [{setting, value, why?}, ...] (at most 10): a setting name in capitals, its value and why, plain short text.
// Answers the clean list sorted by setting, null for none, or an error string.
export const MAX_CHANGES = 10;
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
const r2 = x => x == null ? null : Math.round(x * 10) / 10;

// what makes two results comparable (the same setup: build, test, picture and PC parts)
export const SETUP = ["system", "test", "save_fingerprint", "width", "height", "upscaler", "dlss_mode", "rr", "gpu", "cpu", "build_name", "build_version"];
// what held it back, from the busy times: the one busy over 15% longer, else both (as the Lab's own boards say)
export const limitedBy = (c, g) => c == null || g == null ? null : c > g * 1.15 ? "CPU" : g > c * 1.15 ? "GPU" : "both";
const keyOf = (r, extra = []) => [...SETUP, ...extra].map(k => r[k]).concat([changeKey(r), r.timing === "old" ? "old" : ""]).join("\u0001");   // (a flight that may read high is never mixed with the others)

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

// rows (newest first, as stored) -> one row per PC and setup: that PC's median of its newest 20 runs
export function pcRows(rows) {
  const by = new Map();
  for (const r of sameNames(rows)) {
    const k = keyOf(r, ["pc"]);
    const g = by.get(k) || by.set(k, []).get(k);
    if (g.length < 20) g.push(r);
  }
  return [...by.values()].map(g => {
    const f = g[0];
    const row = { pc: f.pc.slice(0, 8), ram_gb: f.ram_gb, gpu_vram_gb: f.gpu_vram_gb, driver: f.driver, lab_version: f.lab_version, last: f.received, runs: g.length };
    for (const k of SETUP) row[k] = k === "rr" ? !!f[k] : k === "upscaler" ? f[k] ?? "dlss" : k === "system" ? f[k] ?? "windows" : f[k];
    if (f.timing === "old") row.timing = "old";
    row.changes = changesOf(f);   // (the same for every run of the row: they are part of its key)
    for (const k of ["fps_median", "low_1", "low_01", "stutters", "cpu_busy_ms", "gpu_busy_ms"]) row[k] = r2(median(g.map(x => x[k])));
    // every one of those runs, newest first: the website opens a row to show them (numbers only, nothing more about the PC)
    row.all = g.map(x => ({ at: x.received, lab_version: x.lab_version, fps_median: r2(x.fps_median), low_1: r2(x.low_1), low_01: r2(x.low_01), cpu_busy_ms: r2(x.cpu_busy_ms), gpu_busy_ms: r2(x.gpu_busy_ms), ...(x.timing ? { timing: x.timing } : {}) }));
    return row;
  });
}

// Hidden PCs (hidden: short pc codes the owner hid) leave the board; a new outlier waits: a PC much faster (over 35%) than the
// other PCs with the same card, build and picture setting, with no other PC near it (within 10%), is "unconfirmed" until one is.
// The website and the Lab show unconfirmed rows apart and never count them.
export const OUTLIER = 1.35;
// What a client is sent of the board: a Lab before 3.0, and any client that does not ask for every system, knows no Linux
// rows and would put them on its Windows board, so it gets the Windows ones alone. A 3.0 Lab and the website ask with ?systems=all.
export function forClient(rows, url) {
  return new URL(url).searchParams.get("systems") === "all" ? rows : rows.filter(r => (r.system ?? "windows") === "windows");
}

export function vet(rows, hidden = []) {
  const shown = rows.filter(r => !hidden.includes(r.pc));
  const peerKey = r => ["system", "test", "save_fingerprint", "width", "height", "upscaler", "dlss_mode", "rr", "gpu", "build_name", "build_version"].map(k => r[k]).concat([changeKey(r), r.timing === "old" ? "old" : ""]).join("\u0001");
  const by = new Map(); for (const r of shown) (by.get(peerKey(r)) || by.set(peerKey(r), []).get(peerKey(r))).push(r);
  for (const r of shown) {
    const others = by.get(peerKey(r)).filter(x => x.pc !== r.pc);
    const mid = median(others.map(x => x.fps_median));
    r.unconfirmed = others.length > 0 && r.fps_median > mid * OUTLIER && !others.some(x => Math.abs(x.fps_median - r.fps_median) <= r.fps_median * 0.1);
  }
  return shown;
}

// PC rows -> one row per setup: the middle of the PCs' medians, the spread across PCs, and how many PCs
export function groupBoard(rows) {
  const by = new Map();
  for (const r of rows.filter(x => !x.unconfirmed)) { const k = keyOf(r); (by.get(k) || by.set(k, []).get(k)).push(r); }
  return [...by.values()].map(g => {
    const out = {}; for (const k of SETUP) out[k] = g[0][k];
    out.changes = changesOf(g[0]);
    out.pcs = g.length; out.runs = g.reduce((a, r) => a + r.runs, 0);
    for (const k of ["fps_median", "low_1", "low_01", "stutters", "cpu_busy_ms", "gpu_busy_ms", "ram_gb"]) out[k] = r2(median(g.map(x => x[k])));
    out.limited_by = limitedBy(out.cpu_busy_ms, out.gpu_busy_ms);
    const f = g.map(x => x.fps_median); out.fps_min = Math.min(...f); out.fps_max = Math.max(...f);
    return out;
  }).sort((a, b) => b.fps_median - a.fps_median);
}
