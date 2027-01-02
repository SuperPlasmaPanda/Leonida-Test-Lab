// The leaderboard, worked out here and nowhere else: which runs make a row, the average of every run in it, the rounding, what
// is newest. The website (site/index.html) and the Lab (src/Ltl.Core/Community.cs) show what GET /board?systems=all&groups=1
// sends (with &locked=1) and work out nothing:
//   rows     one per PC and setup: the average of that PC's runs (its newest 20), and each of those runs in `all`
//   groups   the leaderboard: one per setup, `rows` says which PC rows are in it (their places in the list above)
// A setup is SETUP (results.js) with the settings changed from the build's defaults, and:
//   spin     how long a deck spin was timed. One turn of the camera takes 22 s and fps changes with the direction, so spins of
//            different lengths saw different views: 20 s (a Lab up to 3.0.2) and 44 s (two whole turns) are never averaged together
//   timing   the locked tests of Lab 3.2, the same tests unlocked but without motion blur, the older version of them, and a flight that may read high (results.js versionOf) are never averaged together
// Pure functions (tested by test.mjs). fixtures/board.json holds a made-up board that the relay, the website and the Lab must
// all give the same numbers for: test.mjs checks the first two, the Lab's selftest its own.
import { pcRuns, pcRow, partNames, vet, keyOf, limitedBy, median, r2 } from "./results.js";

// The whole seconds a deck spin was set to; null for a flight, whose route says how long it is.
// (its frames add up to a little less than that, or one frame more)
export const spinOf = r => r.test === "deck-spin" && r.seconds != null ? Math.round(r.seconds + 0.1) : null;

// The average of some numbers, each to its tenth as it is shown, to its tenth; a half goes up. Counted in whole tenths: 32.85 has
// no exact binary form, and added up in another order it came out as 32.8 or 32.9. null: none has the number.
const tenths = xs => xs.filter(x => x != null).map(x => Math.round(x * 10));
const mean = xs => { const v = tenths(xs); return v.length ? v.reduce((a, x) => a + x, 0) / v.length / 10 : null; };
export const average = xs => { const v = tenths(xs), sum = v.reduce((a, x) => a + x, 0); return v.length ? Math.floor((2 * sum + v.length) / (2 * v.length)) / 10 : null; };

// The benchmark's parts over some runs, each part's numbers averaged as the run's own are; {}: a test of one part.
const parts = runs => !runs[0].parts ? {} : { parts: runs[0].parts.map((p, i) => ({ name: p.name, ...Object.fromEntries(["fps_median", "low_1", "low_01"].map(k => [k, average(runs.map(x => x.parts[i][k]))])) })) };

const NUMBERS = ["fps_median", "low_1", "low_01", "cpu_busy_ms", "gpu_busy_ms"];
const order = new Intl.Collator("en", { numeric: true }), newestFirst = (a, b) => order.compare(b, a);   // (made once: localeCompare makes one for each comparison)

// rows as stored, newest first; hidden: short codes of PCs the owner hid; ours: which systems (or all) the client asked for
export function board(stored, hidden = [], ours = () => true) {
  // (a PC much faster than the others is judged by its middle run, as before: one odd run says nothing about it)
  const rows = vet(pcRuns(stored, r => spinOf(r) ?? "").map(g => ({ ...pcRow(g), spin: spinOf(g[0]), names: partNames(g[0]), ...Object.fromEntries(["fps_median", "cpu_busy_ms", "gpu_busy_ms"].map(k => [k, r2(median(g.map(x => x[k])))])) })), hidden).filter(ours);
  const by = new Map();
  rows.forEach((r, i) => {
    for (const k of NUMBERS) r[k] = average(r.all.map(x => x[k]));
    r.fps_exact = mean(r.all.map(x => x.fps_median));   // (what a change in % is worked out from)
    if (r.unconfirmed) return;   // (shown apart, never counted)
    Object.assign(r, parts(r.all));
    const k = keyOf(r) + "\u0001" + (r.spin ?? "") + "\u0001" + r.names; (by.get(k) || by.set(k, []).get(k)).push(i);
  });
  const groups = [...by.values()].map(at => {
    const pcs = at.map(i => rows[i]), runs = pcs.flatMap(r => r.all), of = k => runs.map(x => x[k]), fps = of("fps_median");
    return { rows: at, pcs: pcs.length, runs: runs.length, fps: average(fps), low_1: average(of("low_1")), low_01: average(of("low_01")), fps_min: Math.min(...fps), fps_max: Math.max(...fps),
      limited_by: limitedBy(mean(fps), mean(of("cpu_busy_ms")), mean(of("gpu_busy_ms"))), ram_gb: median(pcs.map(r => r.ram_gb)), last: pcs.map(r => r.last).sort().pop(),
      ...parts(runs), lab_versions: [...new Set(pcs.map(r => r.lab_version))].sort(newestFirst) };
  });
  for (const r of rows) delete r.names;
  return { groups, rows };
}
