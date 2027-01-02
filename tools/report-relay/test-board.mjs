// The leaderboard's checks (part of `node test.mjs`): board.js against a plain count of a big made-up board and against special
// cases worked out by hand; the website's own code (site/index.html) with the new relay's answer and an old one's; and
// fixtures/board.json, which the Lab's selftest reads too: the relay, the website and the Lab then show the same numbers.
//     node test-board.mjs --write     makes fixtures/board.json again (after a change of the rules that is meant)
import assert from "node:assert/strict";
import { readFileSync, writeFileSync, existsSync } from "node:fs";
import vm from "node:vm";
import { board, average, spinOf } from "./board.js";
import { pcRows, vet, forClient, wants, low01Of } from "./results.js";
import worker from "./worker.js";

// ---------- a made-up board, as the database holds it (newest first), the same every time ----------
const RUN = { lab_version: "3.0.2", test: "deck-spin", save_fingerprint: "bbbbbbbbbbbbbbbb", width: 2560, height: 1440, dlss_mode: "quality", rr: 1, upscaler: "dlss", build_name: "VODKA", build_version: "0.9.1",
  gpu: "NVIDIA GeForce RTX 5070 Ti", gpu_vram_gb: 16, cpu: "AMD Ryzen 7 7800X3D", ram_gb: 32, driver: "617.14", system: "windows", changes: null, timing: null, seconds: 44, cpu_busy_ms: 20, gpu_busy_ms: 26 };
const stored = list => list.map((r, i) => ({ ...RUN, fps_average: r.fps_median, low_1: r.fps_median - 10, low_01: r.fps_median - 20, received: new Date(1766400000000 - i * 60000).toISOString(), ...r, pc: r.pc.repeat(16).slice(0, 16) }));
const CHANGED = why => JSON.stringify([{ setting: "BEER_PRESENT_QUEUE", value: "0", why }]);
const FLIGHT = { test: "camera-flight", seconds: 60 };
const BOTH = { test: "benchmark", seconds: 104, timing: "locked", lab_version: "3.2.0" }, PARTS = l => JSON.stringify(l.map(([name, fps, low_01 = fps - 20]) => ({ name, seconds: 52, fps_median: fps, low_1: fps - 10, low_01 })));
const special = stored([
  // one PC with three runs and one with one: four runs, each once. 33.7 + 32.0 is a half: 32.85 is shown as 32.9
  { pc: "a1", fps_median: 36.3 }, { pc: "a1", fps_median: 36.1 }, { pc: "a1", fps_median: 36.8 }, { pc: "b2", fps_median: 30, ram_gb: 64, lab_version: "2.0.13" },
  { pc: "c3", fps_median: 33.7, cpu: "AMD Ryzen 5 5600" }, { pc: "c3", fps_median: 32, cpu: "AMD Ryzen 5 5600" },
  // the same PC's 20 s and 30 s spins (one timed for 19.6 s), and 4K
  { pc: "a1", fps_median: 45.1, seconds: 19.6 }, { pc: "a1", fps_median: 45.5, seconds: 20 }, { pc: "a1", fps_median: 40, seconds: 29.9 }, { pc: "a1", fps_median: 24.2, width: 3840, height: 2160 },
  // under 1,000 frames: its 0.1% low is one frame (22 fps x 44 s; 990 at most with every tenth its way)
  { pc: "d4", fps_median: 30, build_name: "Lmb", build_version: "0.7.0 · hotfix2" }, { pc: "d4", fps_median: 22, build_name: "LMB", build_version: "0.7.0-hotfix2" }, { pc: "e5", fps_median: 21, build_name: "LMB", build_version: "0.7.0-hotfix2" },
  // one build written in several ways, and its release candidate, which is another
  { pc: "a1", fps_median: 50, build_version: "v0.9.2" }, { pc: "a1", fps_median: 51, build_version: "0.9.2" }, { pc: "b2", fps_median: 52, build_name: "Vodka", build_version: "V 0.9.2" }, { pc: "b2", fps_median: 40, build_version: "0.9.2-rc.1" },
  // the benchmark: a PC's two runs and another's one, each part averaged as the whole is; and one with a third part, which is another test
  { pc: "a1", fps_median: 45, ...BOTH, parts: PARTS([["downtown", 41.2], ["deck", 48.8]]) }, { pc: "a1", fps_median: 44, ...BOTH, parts: PARTS([["downtown", 40.1], ["deck", 47.9]]) },
  { pc: "b2", fps_median: 40, ...BOTH, low_01: null, parts: PARTS([["downtown", 38, null], ["deck", 42]]) }, { pc: "b2", fps_median: 45.6, ...BOTH, parts: PARTS([["downtown", 41], ["deck", 48], ["coast", 47.8]]) },
  // Linux, flights, a flight put right, one that may read high, changed settings (a note splits nothing)
  { pc: "f6", fps_median: 55, system: "linux" }, { pc: "a1", fps_median: 47.9, ...FLIGHT }, { pc: "a1", fps_median: 46.1, ...FLIGHT, timing: "adjusted", cpu_busy_ms: null, gpu_busy_ms: null, lab_version: "3.0.0" },
  { pc: "a1", fps_median: 52.5, ...FLIGHT, timing: "old", lab_version: "2.0.13" }, { pc: "b2", fps_median: 60, ...FLIGHT, timing: "locked", lab_version: "3.2.0" }, { pc: "a1", fps_median: 62, ...FLIGHT, timing: "locked", lab_version: "3.2.0" },
  // (Linux without motion blur: never with the 55 above, which does not say)
  { pc: "f6", fps_median: 58, system: "linux", timing: "blur-off", lab_version: "3.2.0" },
  { pc: "a1", fps_median: 39, changes: CHANGED("crashes when on") }, { pc: "b2", fps_median: 38, changes: CHANGED("another note") },
  // far faster than two others: it waits, and counts for nothing
  { pc: "a7", fps_median: 30, build_name: "Beer" }, { pc: "b7", fps_median: 31, build_name: "Beer" }, { pc: "c7", fps_median: 80, build_name: "Beer" },
  // 23 runs of one PC: its newest 20 count
  ...Array(23).fill(0).map((_, i) => ({ pc: "a8", fps_median: i < 20 ? 40 + i / 10 : 99, build_name: "Many", cpu_busy_ms: 24, gpu_busy_ms: 18 })),
]);
function many(n) {
  let seed = 7; const r = () => { seed = seed + 0x6D2B79F5 | 0; let t = Math.imul(seed ^ seed >>> 15, 1 | seed); t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t; return ((t ^ t >>> 14) >>> 0) / 4294967296; };
  const pick = a => a[Math.floor(r() * a.length)], tenth = v => Math.round(v * 10) / 10;
  const pcs = Array.from({ length: 60 }, (_, i) => ({ pc: (i + 16).toString(16) + "f", cpu: pick(["AMD Ryzen 7 7800X3D", "Intel Core i9-14900K"]), system: pick(["windows", "windows", "linux"]), speed: 24 + r() * 50, lab_version: pick(["2.0.13", "3.0.0", "3.0.2", "3.1.0", "3.2.0"]) }));
  return stored(Array.from({ length: n }, () => {
    const { speed, ...p } = pick(pcs), fps = tenth(speed * (0.95 + r() * 0.1) * (r() < 0.01 ? 2 : 1)), test = pick(["deck-spin", "deck-spin", "camera-flight", "camera-flight"]);
    return { ...p, test, fps_median: fps, seconds: test !== "deck-spin" ? 60 : pick([19.9, 20, 44]), low_1: tenth(fps * 0.7), low_01: r() < 0.05 ? null : tenth(fps * 0.4), cpu_busy_ms: tenth(900 / fps), gpu_busy_ms: r() < 0.1 ? null : tenth(pick([600, 850, 990]) / fps),
      timing: test === "camera-flight" && p.lab_version < "3.0.1" ? pick(["old", "adjusted"]) : p.lab_version === "3.2.0" ? pick(["locked", "locked", "blur-off", null]) : null, changes: r() < 0.1 ? CHANGED(pick(["crashes", "a note"])) : null, width: pick([2560, 3840]), height: 1440,
      build_name: pick(["VODKA", "Vodka", "LMB"]), build_version: pick(["0.9.1", "v0.9.1", "0.9.1-rc.1", "0.9.1 · rc.1"]) };
  }));
}

// ---------- the rules ----------
assert.equal(average([33.7, 32]), 32.9, "a half goes up"); assert.equal(average([32, 33.7]), 32.9, "the order changed an average"); assert.equal(average([32.1, 32.2]), 32.2); assert.equal(average([null, 30]), 30); assert.equal(average([null]), null);
assert.equal(low01Of({ low_01: 9, fps_median: 22, seconds: 44 }), null, "the slowest of 968 frames was called the 0.1% low"); assert.equal(low01Of({ low_01: 9, fps_median: 23, seconds: 44 }), 9);
assert.equal(low01Of({ low_01: 9, fps_median: 30, fps_average: 22, seconds: 44 }), null, "the frames are the average fps x the seconds"); assert.equal(low01Of({ low_01: 9, fps_median: 22 }), 9);
for (const [seconds, spin] of [[19.5, 20], [19.9, 20], [20, 20], [20.1, 20], [29.7, 30], [43.6, 44], [44, 44], [44.1, 44]]) assert.equal(spinOf({ test: "deck-spin", seconds }), spin, seconds + " s");
assert.equal(spinOf({ test: "camera-flight", seconds: 60 }), null);

const made = board(special), of = f => made.groups.filter(g => f(made.rows[g.rows[0]], g)), one = f => { const g = of(f); assert.equal(g.length, 1, "not one row: " + f); return g[0]; };
{ const plain = r => r.build_name === "VODKA" && r.build_version === "0.9.1" && r.test === "deck-spin" && r.system === "windows" && !r.changes.length && r.cpu.includes("7800X3D");
  const g = one(r => plain(r) && r.width === 2560 && r.spin === 44);
  assert.deepEqual([g.pcs, g.runs, g.fps, g.low_1, g.low_01, g.fps_min, g.fps_max, g.limited_by, g.ram_gb, g.lab_versions], [2, 4, 34.8, 24.8, 14.8, 30, 36.8, "GPU", 48, ["3.0.2", "2.0.13"]]);
  // (a 44 s spin and a 20 s one are the same setup and never one average: both are there, each with its length)
  assert.deepEqual(of(r => plain(r) && r.width === 2560).map(x => [made.rows[x.rows[0]].spin, x.runs, x.fps]), [[44, 4, 34.8], [20, 2, 45.3], [30, 1, 40]]);
  assert.equal(one(r => plain(r) && r.width === 3840).fps, 24.2);
  assert.equal(one(r => r.cpu.includes("5600")).fps, 32.9);
  const lmb = one(r => r.build_name === "Lmb"); assert.deepEqual([lmb.pcs, lmb.runs, lmb.fps, lmb.low_01], [2, 3, 24.3, 10], "the 0.1% low of a run under 1,000 frames was counted");
  assert.equal(one((r, x) => r.build_version === "0.9.2").runs, 3, "0.9.2 written in three ways is not one version"); assert.equal(of(r => r.build_version === "0.9.2-rc.1").length, 1);
  assert.deepEqual(of(r => r.system === "linux").map(x => [x.fps, made.rows[x.rows[0]].timing]), [[55, undefined], [58, "blur-off"]]);
  assert.deepEqual(of(r => r.test === "camera-flight").map(x => [x.runs, x.fps, made.rows[x.rows[0]].timing]), [[2, 47, undefined], [1, 52.5, "old"], [2, 61, "locked"]]);
  assert.equal(of(r => r.test === "camera-flight")[0].limited_by, "GPU", "a run with no busy times took the others' away");
  assert.deepEqual([one(r => r.changes.length).pcs, one(r => r.changes.length).fps], [2, 38.5]);
  { const b = of(r => r.test === "benchmark"); assert.deepEqual(b.map(x => [x.runs, x.pcs, x.fps, x.parts.map(p => [p.name, p.fps_median, p.low_1, p.low_01])]),
    [[3, 2, 43, [["downtown", 39.8, 29.8, 20.7], ["deck", 46.2, 36.2, 26.2]]], [1, 1, 45.6, [["downtown", 41, 31, 21], ["deck", 48, 38, 28], ["coast", 47.8, 37.8, 27.8]]]]);
    assert.equal(made.rows.some(r => "names" in r) || made.rows.some(r => r.test !== "benchmark" && r.parts), false); assert.equal(made.rows.find(r => r.test === "benchmark").all[0].parts.length, 2); }
  const beer = one(r => r.build_name === "Beer"); assert.deepEqual([beer.pcs, beer.fps], [2, 30.5], "an outlier that waits was counted"); assert.equal(made.rows.filter(r => r.unconfirmed).length, 1);
  const lot = one(r => r.build_name === "Many"); assert.deepEqual([lot.runs, lot.fps, lot.limited_by], [20, 41, "both"].map((x, i) => i === 2 ? "CPU" : x), "not the newest 20 runs");
  assert.equal(board(special, ["b2b2b2b2"]).rows.some(r => r.pc === "b2b2b2b2"), false, "a hidden PC stayed"); }

// a build's two programs, and each with path tracing, whole or lite: five lines, never one average (BuildProgram.cs puts it in the build's name)
{ const kinds = ["0.8.1", "0.8.1 · native", "0.8.1 · path tracing", "0.8.1 · native, path tracing", "0.8.1 · native, path tracing lite"], b = board(stored(kinds.flatMap((v, i) => ["a1", "b2"].map(pc => ({ pc, fps_median: 60 - i * 10, build_name: "Tequila", build_version: v })))));
  assert.deepEqual(b.groups.map(g => [b.rows[g.rows[0]].build_version, g.runs, g.fps]), kinds.map((v, i) => [v, 2, 60 - i * 10])); }

// a plain count of a big board, run by run, gives the same (every special case mixed; no rule shared but the names' and the 20 runs)
{ const all = many(4000), b = board(all), key = r => [r.system, r.test, r.width, r.cpu, r.build_name.toLowerCase(), r.build_version.replace(/^v/, "").replace(" · ", "-"), !!(typeof r.changes === "string" ? r.changes : r.changes?.length), ["old", "locked", "blur-off"].includes(r.timing) ? r.timing : "", r.test === "deck-spin" && (r.spin ?? (r.seconds < 40 ? 20 : 44))].join("|");
  const waits = new Set(b.rows.filter(r => r.unconfirmed).map(r => key(r) + r.pc)), seen = {}, count = {};
  for (const r of all) { const k = key(r), pc = k + r.pc.slice(0, 8); if (waits.has(pc) || (seen[pc] = (seen[pc] || 0) + 1) > 20) continue; const c = count[k] ||= { n: 0, fps: 0, l: 0, ln: 0, pcs: new Set() }; c.n++; c.pcs.add(r.pc); c.fps += Math.round(r.fps_median * 10); if (r.low_01 != null && (r.fps_average + 0.05) * (r.seconds + 0.05) >= 1000) { c.l += Math.round(r.low_01 * 10); c.ln++; } }
  assert.equal(b.groups.length, Object.keys(count).length); assert(waits.size > 5 && b.groups.length > 60, "the made-up board tests too little");
  for (const g of b.groups) { const c = count[key(b.rows[g.rows[0]])]; assert.equal(g.runs, c.n); assert.equal(g.pcs, c.pcs.size); assert.equal(g.fps, Math.floor(c.fps / c.n + 0.5 + 1e-9) / 10); assert.equal(g.low_01, c.ln ? Math.floor(c.l / c.ln + 0.5 + 1e-9) / 10 : null); }
}

// ---------- who gets what: only a client that asks for it gets the leaderboard; an old Lab and an old website get what they got ----------
{ const env = { RESULTS_DB: { prepare: () => ({ all: async () => ({ results: special }) }) } }, get = async q => (await worker.fetch(new Request("https://relay.test/board" + q), env)).json();
  for (const q of ["", "?systems=all"]) { const j = await get(q); assert.deepEqual(Object.keys(j), ["ok", "made", "rows"]); assert.deepEqual(j.rows, JSON.parse(JSON.stringify(forClient(vet(pcRows(special)), "https://x/" + q)))); assert(!("spin" in j.rows[0])); }
  const j = await get("?systems=all&groups=1&locked=1"); assert.deepEqual({ groups: j.groups, rows: j.rows }, JSON.parse(JSON.stringify(made)));
  const w = await get("?groups=1"); assert(w.rows.length < j.rows.length && w.rows.every(r => r.system === "windows")); assert.deepEqual(w.groups.flatMap(g => g.rows).sort((a, b) => a - b), w.rows.flatMap((r, i) => r.unconfirmed ? [] : [i]), "a group names rows that were not sent"); }

// ---------- the made-up board the Lab reads ----------
const FILE = new URL("./fixtures/board.json", import.meta.url), lines = { rows: made.rows, groups: made.groups };
if (process.argv.includes("--write")) writeFileSync(FILE, `{\n${Object.entries(lines).map(([k, v]) => `"${k}": [\n${v.map(x => JSON.stringify(x)).join(",\n")}\n]`).join(",\n")}\n}\n`);
assert.deepEqual(JSON.parse(readFileSync(FILE, "utf8")), JSON.parse(JSON.stringify(lines)), "fixtures/board.json is not what the relay makes: node test-board.mjs --write, if the rules changed on purpose");

// ---------- the website ----------
const PAGE = new URL("../../site/index.html", import.meta.url);
if (!existsSync(PAGE)) console.log("website: left out (site/index.html is not here)");
else {
  const code = /<script>([^]*)<\/script>/.exec(readFileSync(PAGE, "utf8"))[1].replace(/ALL = ALL\.filter\(shown\);/, "");   // (every test's numbers are compared here, also of those the page leaves out)
  // (the page's code with nothing to draw on: what it was sent, then the rows of its leaderboard)
  const page = async feed => {
    const none = () => new Proxy(function () { }, { get: (_, k) => k === Symbol.toPrimitive ? () => "" : none(), set: () => true, apply: none, construct: none });
    const around = { document: none(), Node: Object, window: { addEventListener() { }, scrollTo() { } }, location: { hash: "" }, history: { replaceState() { } }, localStorage: { getItem: () => null, setItem() { } }, URLSearchParams, Intl, AbortSignal, console,
      fetch: async url => { around.asked = url; return { json: async () => JSON.parse(JSON.stringify(feed)) }; } };
    vm.createContext(around); vm.runInContext(code + "\n;this.rowsOf = () => boardRows(ALL).map(g => ({ ...g, text: [f1(g.fps), f1(g.low_1), f1(g.low_01), f1(g.min), f1(g.max)].join(' ') })); this.took = () => ALL.length;", around);
    for (let i = 0; i < 20 && !around.took(); i++) await new Promise(r => setTimeout(r, 1));
    return around;
  };
  const t = x => x == null ? "–" : x.toFixed(1), shown = g => [g.fps, g.low_1, g.low_01, g.fps_min, g.fps_max].map(t).join(" ");
  for (const runs of [special, many(4000)]) {
    const feed = board(runs), now = await page({ ok: true, made: "2026-12-24T00:00:00Z", ...feed }), rows = now.rowsOf();
    assert.match(now.asked, /\?systems=all&groups=1&locked=1$/); assert.equal(rows.length, feed.groups.length); const own = rows.filter(r => r.test === "benchmark"); assert.equal(new Set(own.map(r => r.key)).size, own.length, "two rows open and close together");
    rows.forEach((r, i) => { const g = feed.groups[i]; assert.equal(r.text, shown(g), "the website shows another number than the relay sent"); assert.deepEqual([r.runs, r.pcs, r.limited, r.ram], [g.runs, g.pcs, g.limited_by, g.ram_gb]); });
    // a relay from before: the website works its rows out as it did, by the same rules (spins of all lengths together: it is not told)
    const was = (await page({ ok: true, made: "2026-12-24T00:00:00Z", rows: vet(pcRows(runs)) })).rowsOf(), alone = new Map(feed.groups.map(g => { const r = feed.rows[g.rows[0]]; return [[r.system, r.test, r.width, r.cpu, r.build_name, r.build_version, r.changes.length, r.timing].join(), g]; }));
    let same = 0; for (const r of was) { const g = alone.get([r.system, r.test, r.width, r.cpu, r.build_name, r.build_version, r.changes.length, r.timing].join()); if (r.test === "deck-spin" || g?.runs !== r.runs) continue; same++; assert(Math.abs(r.fps - g.fps) <= 0.0501, `an old relay's board: ${r.fps}, not ${g.fps}`); }
    assert(was.length > 5 && same > 0, "the old relay's board was not shown");
  }
  console.log("website: all good");
}
console.log("board: all good");
