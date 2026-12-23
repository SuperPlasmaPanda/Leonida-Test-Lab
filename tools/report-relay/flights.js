// Camera flights from a Lab before 3.0.1. The game goes black for 2 to 4 seconds after loading, and those Labs timed that
// too: a few hundred quick frames, so the flight read up to 5 fps too high. They show in frame_hist as a small peak of
// their own, well below the flight's frame times. It is taken out and the numbers are worked out again.
// Tried on 15 real flights with their recordings (fixtures/old-flights.json, test.mjs).

const ms = b => b / 2 + 0.25;
export const isOldFlight = r => { const [a, b, c] = r.lab_version.split(".").map(Number); return r.test === "camera-flight" && (a < 3 || (a === 3 && b === 0 && c < 1)); };

// What counts (frames per half millisecond) say. Inside a bucket the frames count as evenly spread.
function numbers(c) {
  const n = c.reduce((a, k) => a + k, 0), seconds = c.reduce((a, k, b) => a + ms(b) * k, 0) / 1000;
  const fps = q => { let sum = 0; for (let b = 0; b < c.length; b++) { if (c[b] > 0 && sum + c[b] > n * q) return 1000 / (b / 2 + 0.5 * (n * q - sum) / c[b]); sum += c[b]; } };
  return { fps_median: fps(0.5), fps_average: n / seconds, low_1: fps(0.99), low_01: fps(0.999), seconds };
}

// The counts without the black screen's frames, or null when it can't be told from the flight.
function withoutBlack(hist) {
  const c = new Array(Math.max(...hist.map(p => p[0])) + 1).fill(0); for (const [b, k] of hist) c[b] += k;
  const mean = (b, w) => { let t = 0; for (let i = b - w; i <= b + w; i++) t += c[i] || 0; return t / (2 * w + 1); };
  // the flight's own peak (by time, so that quick frames don't outweigh it), then the highest one well below it
  let main = 0, peak = 0, valley;
  for (let b = 0; b < c.length; b++) if (mean(b, 1) * ms(b) > mean(main, 1) * ms(main)) main = b;
  for (let b = 0; b < main * 0.72; b++) if (mean(b, 1) > mean(peak, 1)) peak = b;
  valley = peak; for (let b = peak; b <= main; b++) if (mean(b, 2) < mean(valley, 2)) valley = b;
  const own = mean(valley, 2);   // how many of the flight's own frames each bucket has between the two peaks
  if (mean(peak, 1) < 2.2 * Math.max(own, 1)) return null;
  let end = peak; while (end < valley && mean(end, 1) > own * 1.3 + 0.5) end++;
  let seconds = 0;
  for (let b = 0; b <= end; b++) { const cut = Math.max(0, c[b] - own * b / Math.max(end, 1)); c[b] -= cut; seconds += cut * ms(b) / 1000; }
  return seconds >= 1.2 && seconds <= 4.6 ? c : null;   // (the recordings: 1.8 to 3.9 s)
}

// The numbers as sent, changed by as much as the frame times say, or null when the flight can't be put right.
export function adjustFlight(hist, sent) {
  const rest = withoutBlack(hist); if (!rest) return null;
  const all = []; for (const [b, k] of hist) all[b] = (all[b] || 0) + k;
  const was = numbers(Array.from(all, k => k || 0)), is = numbers(rest), out = { seconds: is.seconds };
  for (const k of ["fps_median", "fps_average", "low_1", "low_01"]) out[k] = sent[k] == null ? null : Math.round(sent[k] * is[k] / was[k] * 10) / 10;
  return out;
}

// A checked result (results.js validateResult) as it is stored: timing says "adjusted", or "old" for a flight that may read
// high. original keeps what was sent.
const SENT = ["fps_median", "fps_average", "low_1", "low_01", "stutters", "frametime_p99_ms", "seconds", "cpu_busy_ms", "gpu_busy_ms"];
export function settle(out, hist) {
  out.timing = out.original = null;
  if (!isOldFlight(out)) return out;
  // (nobody has checked whether the Linux flights have the black screen)
  const a = out.system === "windows" ? adjustFlight(hist, out) : null;
  if (!a) { out.timing = "old"; return out; }
  out.original = JSON.stringify(Object.fromEntries(SENT.map(k => [k, out[k]])));
  // (stutters and busy times can't be worked out from frame counts: left out)
  Object.assign(out, a, { timing: "adjusted", frametime_p99_ms: null, stutters: null, cpu_busy_ms: null, gpu_busy_ms: null });
  return out;
}
