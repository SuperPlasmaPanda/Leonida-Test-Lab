// Anonymous stats (POST /stats): a batch of small events from a Lab whose person turned "Share anonymous stats" on
// (src/Ltl.Core/Stats.cs). Only known kinds and fields are kept, every text is scrubbed again and short, numbers stay numbers.
// Pure: tested by test.mjs.

import { scrubVersion } from "./results.js";

export const STAT_KINDS = ["crash", "warmup", "play", "run", "lab"];
export const STATS_PER_DAY = 400;   // events a day from one address (the Lab itself sends at most 200)
const TOP = { build_name: 120, build_version: 60, gpu: 200, gpu_maker: 40, driver: 60, cpu: 200 };

// One event as stored, or an error string.
export function validateStat(e, scrub) {
  if (!e || typeof e !== "object" || Array.isArray(e)) return "not an object";
  if (!STAT_KINDS.includes(e.kind)) return "unknown kind";
  if (!/^[0-9a-f]{16}$/.test(e.lab_id || "")) return "bad lab_id";
  if (!/^\d{1,4}\.\d{1,4}\.\d{1,4}$/.test(e.lab_version || "")) return "bad lab_version";
  // (the system the Lab ran on; none from a Lab before 3.0, which ran on Windows)
  if (e.system != null && !["windows", "linux"].includes(e.system)) return "unknown system";
  const out = { kind: e.kind, lab_id: e.lab_id, lab_version: e.lab_version, system: e.system ?? "windows" };
  for (const [k, max] of Object.entries(TOP)) {
    const v = e[k] == null ? "" : e[k];
    if (typeof v !== "string" || v.length > max) return "bad " + k;
    out[k] = k === "build_version" ? scrubVersion(v, scrub) : scrub(v);
  }
  for (const k of ["vram_gb", "cpu_threads", "ram_gb"]) {
    if (e[k] != null && (typeof e[k] !== "number" || !isFinite(e[k]) || e[k] < 0 || e[k] > 4096)) return "bad " + k;
    out[k] = e[k] == null ? null : e[k];
  }
  const d = e.data == null ? {} : e.data;
  if (typeof d !== "object" || Array.isArray(d)) return "bad data";
  const keys = Object.keys(d);
  if (keys.length > 30) return "too much data";
  const data = {};
  for (const k of keys) {
    if (!/^[\w .-]{1,50}$/.test(k)) return "bad data key";
    const v = d[k];
    if (typeof v === "number") { if (!isFinite(v)) return "bad " + k; data[k] = v; }
    else if (typeof v === "boolean") data[k] = v;
    else if (typeof v === "string" && v.length <= 200) data[k] = scrub(v);
    else return "bad " + k;
  }
  out.data = JSON.stringify(data);
  return out;
}

// The batch: { schema: 1, events: [...] } -> stored events, or an error string. A bad event is left out alone: the Lab drops a
// refused batch for good, and the good events in it went with the bad one.
export function validateStats(b, scrub) {
  if (!b || b.schema !== 1 || !Array.isArray(b.events)) return "not a stats batch";
  if (b.events.length === 0 || b.events.length > 50) return "1 to 50 events";
  const all = b.events.map(e => validateStat(e, scrub)), good = all.filter(v => typeof v !== "string");
  return good.length ? good : all[0];
}
