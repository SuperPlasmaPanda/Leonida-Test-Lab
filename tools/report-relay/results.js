// Community results: the relay's half of the community board (design: docs/superpowers/specs/2026-12-20-community-board-design.md).
//   validateResult  one shared run as the Lab sends it -> a clean row, or an error string
//   pcRows          stored rows -> one row per PC and setup (that PC's median), what GET /board hands out
//   groupBoard      PC rows -> one row per setup: the MIDDLE of the PCs' medians (so one PC, or one fake, can't move it)
// Pure functions (tested by test.mjs); the routes are in worker.js.

export const TESTS = ["deck-spin", "camera-flight"];
export const MODES = ["dlaa", "quality", "balanced", "performance", "ultra-performance", "native", "other"];
export const RESULTS_PER_DAY = 60;

// text from a PC: no control characters, no markup, trimmed and cut to max
const clean = (s, max) => String(s).replace(/[\u0000-\u001f\u007f<>]/g, " ").replace(/\s+/g, " ").trim().slice(0, max);
const num = (v, lo, hi) => typeof v === "number" && Number.isFinite(v) && v >= lo && v <= hi;

export function validateResult(r, scrub = s => s) {
  if (!r || typeof r !== "object" || Array.isArray(r)) return "not a JSON object";
  if (r.schema !== 1) return "unknown schema";
  if (!/^[0-9a-f]{16}$/.test(r.lab_id || "")) return "bad lab_id";
  if (!/^\d+\.\d+\.\d+$/.test(r.lab_version || "")) return "bad lab_version";
  if (!TESTS.includes(r.test)) return "unknown test";
  if (!MODES.includes(r.dlss_mode)) return "unknown dlss_mode";
  if (typeof r.rr !== "boolean") return "bad rr";
  if (!Number.isInteger(r.width) || !Number.isInteger(r.height) || !num(r.width, 320, 8192) || !num(r.height, 240, 8192)) return "bad size";
  const out = { lab_version: r.lab_version, test: r.test, width: r.width, height: r.height, dlss_mode: r.dlss_mode, rr: r.rr ? 1 : 0 };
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
  if (!num(r.seconds, 20, 3600)) return "bad seconds";
  if (r.gpu_vram_gb != null && !num(r.gpu_vram_gb, 0, 256)) return "bad gpu_vram_gb";
  // how long the CPU and the card were busy per frame (medians, PresentMon): what held this PC back
  for (const k of ["cpu_busy_ms", "gpu_busy_ms"]) if (r[k] != null && !num(r[k], 0, 2000)) return "bad " + k;
  if (r.ram_gb != null && !num(r.ram_gb, 0, 4096)) return "bad ram_gb";
  for (const k of ["fps_median", "fps_average", "low_1", "low_01", "stutters", "frametime_p99_ms", "seconds", "gpu_vram_gb", "ram_gb", "cpu_busy_ms", "gpu_busy_ms"]) out[k] = r[k] ?? null;
  return out;
}

export function median(xs) {
  const v = xs.filter(x => typeof x === "number" && Number.isFinite(x)).sort((a, b) => a - b);
  if (!v.length) return null;
  const m = v.length >> 1;
  return v.length % 2 ? v[m] : (v[m - 1] + v[m]) / 2;
}
const r2 = x => x == null ? null : Math.round(x * 10) / 10;

// what makes two results comparable (the same setup: build, test, picture and PC parts)
export const SETUP = ["test", "save_fingerprint", "width", "height", "dlss_mode", "rr", "gpu", "cpu", "build_name", "build_version"];
// what held it back, from the busy times: the one busy over 15% longer, else both (as the Lab's own boards say)
export const limitedBy = (c, g) => c == null || g == null ? null : c > g * 1.15 ? "CPU" : g > c * 1.15 ? "GPU" : "both";
const keyOf = (r, extra = []) => [...SETUP, ...extra].map(k => r[k]).join("\u0001");

// rows (newest first, as stored) -> one row per PC and setup: that PC's median of its newest 20 runs
export function pcRows(rows) {
  const by = new Map();
  for (const r of rows) {
    const k = keyOf(r, ["pc"]);
    const g = by.get(k) || by.set(k, []).get(k);
    if (g.length < 20) g.push(r);
  }
  return [...by.values()].map(g => {
    const f = g[0];
    const row = { pc: f.pc.slice(0, 8), ram_gb: f.ram_gb, gpu_vram_gb: f.gpu_vram_gb, driver: f.driver, lab_version: f.lab_version, last: f.received, runs: g.length };
    for (const k of SETUP) row[k] = k === "rr" ? !!f[k] : f[k];
    for (const k of ["fps_median", "low_1", "low_01", "stutters", "cpu_busy_ms", "gpu_busy_ms"]) row[k] = r2(median(g.map(x => x[k])));
    return row;
  });
}

// PC rows -> one row per setup: the middle of the PCs' medians, the spread across PCs, and how many PCs
export function groupBoard(rows) {
  const by = new Map();
  for (const r of rows) { const k = keyOf(r); (by.get(k) || by.set(k, []).get(k)).push(r); }
  return [...by.values()].map(g => {
    const out = {}; for (const k of SETUP) out[k] = g[0][k];
    out.pcs = g.length; out.runs = g.reduce((a, r) => a + r.runs, 0);
    for (const k of ["fps_median", "low_1", "low_01", "stutters", "cpu_busy_ms", "gpu_busy_ms", "ram_gb"]) out[k] = r2(median(g.map(x => x[k])));
    out.limited_by = limitedBy(out.cpu_busy_ms, out.gpu_busy_ms);
    const f = g.map(x => x.fps_median); out.fps_min = Math.min(...f); out.fps_max = Math.max(...f);
    return out;
  }).sort((a, b) => b.fps_median - a.fps_median);
}
