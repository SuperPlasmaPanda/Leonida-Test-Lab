// Compares the films of any two builds. Each side is its own video. Both are drawn together, and only pictures with the same number, so the two sides show the same moment.
"use strict";
// The films and builds.json, the list of them, are in the storage and not on the website. A new film shows up by itself.
const FILMS = "https://films.leonidatestlab.online/";
const $ = id => document.getElementById(id), FPS = 60, BEST = "best", SHARP = "sharp", LIGHT = "light";
const PARTS = [["City", 67], ["Night", 30], ["Deck", 44], ["Road", 30], ["Coast", 30]].map(([name, seconds]) => ({ name, seconds })), STILLS = [20, 83, 110, 155, 185], LENGTH = PARTS.reduce((s, p) => s + p.seconds, 0);
const view = $("view"), g = view.getContext("2d", { alpha: false }), stage = $("stage"), player = $("player"), clamp = (v, a, b) => Math.min(b, Math.max(a, v));
const S = { line: .5, z: 1, x: .5, y: .5, mode: "slider", speed: 1, loop: false, quality: null, place: 0, still: null, playing: false };
const films = ["A", "B"].map((side, i) => ({ side, i, video: $("video" + side), hls: null, build: null, data: null, queue: [], poster: new Image(), frames: [], stills: {}, took: 0, held: 0, best: { video: $("best" + side), hls: null, url: null } })), [A, B] = films;
let BUILDS = [], dirty = true, loaded = false, wanted = 0, shown = null;   // shown: the pair of pictures on the page now, and their number
const starts = []; PARTS.reduce((s, p) => (starts.push(s), s + p.seconds), 0);
const placeAt = t => { let k = starts.length - 1; while (k > 0 && t < starts[k] - .001) k--; return k; };
const at = () => S.playing && A.ready ? A.video.currentTime : wanted;
const both = () => films.every(f => f.build);   // nothing is picked at the start: which builds are compared is the visitor's choice alone
const folder = f => FILMS + f.build.id + "/";

// ---- the two videos
function load(f) {
  const v = f.video; loaded = true; $("start").hidden = true; f.ready = false; f.failed = false; f.took = f.held = 0; forget(f); if (f.hls) { f.hls.destroy(); f.hls = null; } v.pause();
  const url = folder(f) + S.quality + "/index.m3u8";
  v.addEventListener("loadedmetadata", () => { f.ready = true; v.currentTime = wanted; rate(); }, { once: true });
  if (window.Hls && Hls.isSupported()) {
    f.hls = new Hls({ maxBufferLength: 8, maxMaxBufferLength: 12, maxBufferSize: 90e6, backBufferLength: 3, startPosition: wanted, fLoader: Loader });
    f.hls.on(Hls.Events.ERROR, (e, d) => { if (!d.fatal) return; if (d.type === Hls.ErrorTypes.MEDIA_ERROR && !f.failed) { f.failed = true; f.hls.recoverMediaError(); } else trouble(); });
    f.hls.on(Hls.Events.FRAG_LOADED, (e, d) => loadedPiece(f, d.frag)); f.hls.loadSource(url); f.hls.attachMedia(v);
  } else if (v.canPlayType("application/vnd.apple.mpegurl")) { v.src = url; v.load(); } else trouble();
}
function loadAll() { wanted = clamp(at(), 0, LENGTH - .02); films.forEach(load); }
// Pieces that are loaded ahead: a promise for each. The player takes them from here, so nothing is loaded twice.
const pieces = new Map(), whole = url => new URL(url, location.href).href;
class Loader extends Hls.DefaultConfig.loader {
  async load(context, config, callbacks) {
    const begun = performance.now(), data = await pieces.get(context.url); if (this.gone) return; if (!data) return super.load(context, config, callbacks);
    const now = performance.now(); Object.assign(this.stats, { loaded: data.byteLength, total: data.byteLength }); Object.assign(this.stats.loading, { start: begun, first: now, end: now }); this.context = context;
    callbacks.onSuccess({ url: context.url, data: data.slice(0), code: 200 }, this.stats, context, null);
  }
  abort() { this.gone = true; super.abort(); }
  destroy() { this.gone = true; super.destroy(); }
}
// While the videos stand still, the same picture in the best quality comes from a second player for each side. So playing needs only the lighter one.
const av1 = !!(window.ManagedMediaSource || window.MediaSource)?.isTypeSupported('video/mp4; codecs="av01.0.16H.10"');   // Best is AV1, the other two play everywhere
const canBest = av1 && Hls.isSupported() && !matchMedia("(pointer:coarse)").matches && !navigator.connection?.saveData; let bestT = 0;
const bestThere = () => !S.playing && S.quality !== BEST && films.every(f => f.best.url && f.best.video.readyState >= 2 && !f.best.video.seeking && Math.abs(f.best.video.currentTime - wanted) < .4 / FPS);
let onlyBest = false; const goOn = () => { if (onlyBest) { onlyBest = false; if (!$("wait").dataset.stuck) films.forEach(f => f.hls?.startLoad(at())); } };
function bestPicture() {   // after every stop or jump
  clearTimeout(bestT); if (!canBest) return; if (S.playing || S.quality === BEST) { films.forEach(f => f.best.hls?.stopLoad()); goOn(); return; }
  bestT = setTimeout(() => {
    if (S.playing || S.still !== null || !loaded) return; if (films.some(f => !f.ready || f.video.seeking)) return bestPicture(); if (!onlyBest) { onlyBest = true; films.forEach(f => f.hls?.stopLoad()); }   // (the whole line for this one picture)
    for (const f of films) {
      const b = f.best, url = folder(f) + BEST + "/index.m3u8"; if (b.url === url) { b.hls.startLoad(wanted); b.video.currentTime = wanted; continue; }
      b.hls?.destroy(); b.url = url; b.hls = new Hls({ maxBufferLength: 1, maxMaxBufferLength: 1, backBufferLength: 2, startPosition: wanted }); b.hls.loadSource(url); b.hls.attachMedia(b.video); b.video.addEventListener("loadedmetadata", () => b.video.currentTime = wanted, { once: true });
    }
  }, 400);
}
function trouble() { const w = $("wait"); w.hidden = false; w.textContent = S.quality !== LIGHT ? "This device can't play this quality. Try a lighter one." : "The video didn't load. Please reload the page."; w.dataset.stuck = 1; }
function rate() { for (const f of films) f.video.defaultPlaybackRate = f.video.playbackRate = S.speed; }
function playing(yes) {
  if (yes === S.playing) return; if (!yes) { wanted = (shown && !jumping ? shown.n + .5 : Math.floor(at() * FPS) + .5) / FPS; } S.playing = yes; dirty = true;
  $("playicon").setAttribute("d", yes ? "M7 5h4v14H7zM13 5h4v14h-4z" : "M8 5v14l11-7z"); $("play").setAttribute("aria-label", yes ? "Pause" : "Play");
  if (!yes) { films.forEach(f => f.video.pause()); jump(); } else bestPicture();   // (so that both stand on the same picture)
}
let jumping = false;   // until the first picture of the new moment is there
function jump() { goOn(); jumping = true; S.place = placeAt(wanted); delete $("places").dataset.ok;   // (ok: the right place is marked)
  for (const f of films) if (f.ready) { forget(f); f.video.currentTime = wanted; } bestPicture(); }
function noStill() { run++; S.still = null; mark("stills", "none"); }
function toggle() { noStill(); if (!both()) return; if (!loaded) loadAll(); if (!S.playing && at() > LENGTH - .05) seek(0); playing(!S.playing); }
function seek(t) { noStill(); wanted = clamp(t, 0, LENGTH - .02); dirty = true; if (!both()) return; if (!loaded) loadAll(); else jump(); }
function step(n) { playing(false); seek((Math.floor(at() * FPS + .01) + n + .5) / FPS); }

// Every picture a video shows is kept for a moment, with its number, until the other video has the same one.
const canKeep = "requestVideoFrameCallback" in HTMLVideoElement.prototype && "VideoFrame" in window;
function forget(f) { f.queue.forEach(q => q.pic.close()); f.queue = []; }
function keep(f) {
  f.video.requestVideoFrameCallback((now, m) => {
    keep(f); let pic; try { pic = new VideoFrame(f.video); } catch { return; }
    f.queue.push({ n: Math.round(m.mediaTime * FPS), pic }); while (f.queue.length > 4) f.queue.shift().pic.close(); dirty = true;
  });
}
if (canKeep) films.forEach(keep);
function pair() {
  let best = null, near = null;
  for (const a of A.queue) for (const b of B.queue) { const d = Math.abs(a.n - b.n); if (!d && (!best || a.n > best[0].n)) best = [a, b]; if (d === 1 && (!near || a.n > near[0].n)) near = [a, b]; }
  const now = performance.now(); if (!best && near && shown && now - shown.when > 150) best = near;   // (a device that can't show every picture: one apart is better than standing still)
  if (!best) return; if (shown && shown.pics[0] === best[0].pic) return;
  if (shown) shown.pics.forEach(p => p.close()); if (Math.abs(best[0].n / FPS - wanted) < 1) jumping = false; shown = { n: best[0].n, pics: best.map(q => q.pic), when: now, apart: best[1].n - best[0].n };
  films.forEach((f, i) => { const k = f.queue.indexOf(best[i]); f.queue.splice(0, k).forEach(q => q.pic.close()); f.queue.shift(); });
}
function together() {   // starts, holds and steers both, so that they stay at the same moment
  const [a, b] = [A.video, B.video]; if (!loaded) return;
  const ahead = v => { for (let i = 0; i < v.buffered.length; i++) if (v.buffered.start(i) <= v.currentTime + .05 && v.buffered.end(i) > v.currentTime) return v.buffered.end(i) - v.currentTime; return 0; };
  const fine = f => f.ready && !f.video.seeking && f.video.readyState >= 3, go = S.playing && films.every(f => fine(f) && (!f.video.paused || f.video.readyState > 3 || ahead(f.video) > Math.min(.6, LENGTH - f.video.currentTime - .1)));
  if (S.playing && !S.loop && a.currentTime > LENGTH - .05) return playing(false);
  if (go) {
    const d = b.currentTime - a.currentTime; if (a.paused || b.paused) { if (Math.abs(d) > .002) b.currentTime = a.currentTime; else films.forEach(f => f.video.play().catch(() => { })); }
    else if (Math.abs(d) > .3) b.currentTime = a.currentTime; else { const r = Math.abs(d) < .003 ? S.speed : S.speed * clamp(1 - d * 3, .85, 1.15); if (Math.abs(r - b.playbackRate) > .004 * S.speed) b.playbackRate = Math.max(.07, r); }
  } else if (S.playing) films.forEach(f => f.video.pause());
  const w = $("wait"), slow = loaded && !films.every(f => f.ready && f.video.readyState >= 2 && !f.video.seeking) || S.playing && !go; if (!slow) together.since = 0; else together.since ||= performance.now();
  if (!w.dataset.stuck) w.hidden = !slow || performance.now() - together.since < 250;
}

// ---- drawing
function source() {
  const s = S.still !== null && films.map(f => f.stills[S.still]); if (s && s.every(i => i && i.complete && i.naturalWidth)) return s;
  if (loaded && !canKeep && films.every(f => f.video.readyState >= 2)) return films.map(f => f.video); if (loaded && bestThere()) return films.map(f => f.best.video); if (shown) return shown.pics;
  const p = films.map(f => f.poster); return p.every(i => i.complete && i.naturalWidth) ? p : null;
}
const wide = s => s.displayWidth || s.videoWidth || s.naturalWidth, tall = s => s.displayHeight || s.videoHeight || s.naturalHeight;
function box() { const W = view.width, H = view.height, w = Math.min(W, H * 16 / 9), h = w * 9 / 16; return { x: (W - w) / 2, y: (H - h) / 2, w, h }; }   // where the picture is, when the stage isn't 16:9
function limit() { const half = .5 / S.z, side = S.mode === "side" ? half / 2 : half; S.x = clamp(S.x, side, 1 - side); S.y = clamp(S.y, half, 1 - half); }
function part(src, i, sx, sy, sw, sh, dx, dy, dw, dh) {   // sx.. in shares of one film
  if (dw < .5) return; const v = src[i], W = wide(v), H = tall(v); g.imageSmoothingEnabled = box().w * S.z / W < 4; g.drawImage(v, sx * W, sy * H, sw * W, sh * H, dx, dy, dw, dh);   // (far in: the film's own pixels)
}
function draw() {
  const r = stage.getBoundingClientRect(), k = Math.min(window.devicePixelRatio || 1, 3840 / Math.max(1, r.width)), W = Math.round(r.width * k), H = Math.round(r.height * k);
  if (view.width !== W || view.height !== H) { view.width = W; view.height = H; }
  const src = source(); if (!src) return; 
  limit(); g.imageSmoothingQuality = "high"; const b = box(), s = 1 / S.z;
  if (b.w < W - 1 || b.h < H - 1) { g.fillStyle = "#000"; g.fillRect(0, 0, W, H); }
  if (S.mode === "side") {
    const sw = s / 2, x = S.x - sw / 2, y = S.y - s / 2; part(src, 0, x, y, sw, s, b.x, b.y, b.w / 2, b.h); part(src, 1, x, y, sw, s, b.x + b.w / 2, b.y, b.w / 2, b.h);
    g.fillStyle = "#fff"; g.fillRect(b.x + b.w / 2 - k, b.y, 2 * k, b.h);
  } else {
    const l = S.mode === "a" ? 1 : S.mode === "b" ? 0 : S.line, x = S.x - s / 2, y = S.y - s / 2;
    part(src, 0, x, y, s * l, s, b.x, b.y, b.w * l, b.h); part(src, 1, x + s * l, y, s * (1 - l), s, b.x + b.w * l, b.y, b.w * (1 - l), b.h);
  }
  const line = $("line"); line.hidden = S.mode !== "slider"; line.style.left = (b.x + b.w * S.line) / k + "px"; line.setAttribute("aria-valuenow", Math.round(S.line * 100));
  const mid = (b.x + b.w * S.line) / k, tag = (id, off, room) => { const e = $(id); e.hidden = off; e.style.visibility = S.mode === "slider" && e.offsetWidth + 14 > room ? "hidden" : ""; }; tag("tagA", S.mode === "b", mid); tag("tagB", S.mode === "a", r.width - mid);
  $("isbest").hidden = src[0] !== A.best.video; $("zoomed").hidden = S.z < 1.01; $("zoomed").textContent = S.z.toFixed(1) + "×"; stage.classList.toggle("zoom1", S.z < 1.01);
}

// ---- fps and the graph (from runs that were not filmed)
function readFrames(f) { f.frames = f.data.ms.map((ms, k) => { const at = [], end = PARTS[k].seconds; let t = 0; for (const m of ms) { t += m / 1e4; if (t > end) break; at.push(t); } return { at, ms }; }); }
function numbers(t) {
  const k = placeAt(t), here = t - starts[k];
  films.forEach((f, i) => {
    const p = f.frames[k]; if (!p) return; let lo = 0, hi = p.at.length; while (lo < hi) { const m = lo + hi >> 1; if (p.at[m] <= Math.max(here, .25)) lo = m + 1; else hi = m; } let n = 0, sum = 0; for (let j = lo - 1; j >= 0 && sum < 1000; j--) { sum += p.ms[j] / 10; n++; }
    $("fps" + "AB"[i]).textContent = n ? Math.round(1000 * n / sum) : "–"; $("ms" + "AB"[i]).textContent = n ? (p.ms[lo - 1] / 10).toFixed(1) + " ms" : "";
  });
  const clock = s => Math.floor(s / 60) + ":" + (s % 60 < 10 ? "0" : "") + (s % 60).toFixed(2); $("clock").textContent = clock(Math.floor(t * 100) / 100) + " / " + clock(LENGTH).slice(0, -3);
  if (k !== S.place || !$("places").dataset.ok) { S.place = k; $("places").dataset.ok = 1;[...$("places").children].forEach((b, i) => b.setAttribute("aria-pressed", i === k)); }
}
let back = null;
function graph(t) {
  const c = $("graph"), r = c.getBoundingClientRect(), k = window.devicePixelRatio || 1, W = Math.round(r.width * k), H = Math.round(r.height * k); if (!W || !H) return; const q = c.getContext("2d");
  if (!back || back.width !== W || back.height !== H) {
    c.width = W; c.height = H; back = document.createElement("canvas"); back.width = W; back.height = H; const p = back.getContext("2d"), top = 40;
    films.forEach(({ frames: f }, i) => {
      const most = new Float32Array(W), sum = new Float32Array(W), n = new Uint16Array(W); f.forEach((x, a) => x.at.forEach((s, j) => { const w = Math.min(W - 1, Math.floor((starts[a] + s) / LENGTH * W)), m = x.ms[j] / 10; most[w] = Math.max(most[w], m); sum[w] += m; n[w]++; }));
      p.strokeStyle = ["#F2709C", "#4FD1C5"][i]; p.globalAlpha = .9; p.lineWidth = k; p.beginPath(); for (let w = 0; w < W; w++) if (n[w]) p.lineTo(w, H - Math.min(1, (sum[w] / n[w] * .5 + most[w] * .5) / top) * (H - 2 * k)); p.stroke();
    });
    p.globalAlpha = 1; p.fillStyle = "#5A5070"; starts.slice(1).forEach(s => p.fillRect(s / LENGTH * W, 0, k, H));
  }
  q.clearRect(0, 0, W, H); q.drawImage(back, 0, 0); q.fillStyle = "#fff"; q.fillRect(clamp(t / LENGTH * W - k, 0, W - 2 * k), 0, 2 * k, H);
}
let lastT = -1;
function tick() {
  together(); pair(); const t = jumping || !canKeep ? (jumping ? wanted : at()) : S.playing && shown ? shown.n / FPS : at();
  if (S.loop && S.playing && films.every(f => !f.video.seeking)) { const k = S.place, end = starts[k] + PARTS[k].seconds; if (films.every(f => f.ready) && (A.video.currentTime >= end - .06 || A.video.currentTime < starts[k] - .5)) { wanted = starts[k] + .005; jump(); } }
  if (dirty || t !== lastT) { dirty = false; lastT = t; draw(); numbers(t); graph(t); if (document.activeElement !== $("seek") || S.playing) $("seek").value = t; }
  requestAnimationFrame(tick);
}

// ---- dragging, zooming
function zoom(z, px, py) {   // px, py: the point (0..1 of the picture) that stays where it is
  z = clamp(z, 1, 12); const w = S.mode === "side" ? .5 : 1, u = S.mode === "side" ? (px % .5) * 2 : px; S.x += (u - .5) * w * (1 / S.z - 1 / z); S.y += (py - .5) * (1 / S.z - 1 / z); S.z = z; dirty = true;
}
const point = e => { const r = stage.getBoundingClientRect(), k = view.width / r.width, b = box(); return { x: ((e.clientX - r.left) * k - b.x) / b.w, y: ((e.clientY - r.top) * k - b.y) / b.h }; };
const fingers = new Map(); let hold = null, moved = false;
stage.addEventListener("pointerdown", e => {
  if (e.target.closest("button") || e.button > 0) return; stage.setPointerCapture(e.pointerId); fingers.set(e.pointerId, point(e)); const p = point(e), onLine = S.mode === "slider" && (e.target.closest("#line") || S.z < 1.01);
  moved = false; hold = fingers.size > 1 ? "pinch" : onLine ? "line" : "pan"; if (hold === "line" && e.pointerType === "mouse") { S.line = clamp(p.x, 0, 1); dirty = true; }
});
stage.addEventListener("pointermove", e => {
  const old = fingers.get(e.pointerId); if (!old) return; const p = point(e);
  if (hold === "pinch" && fingers.size === 2) {
    const o = [...fingers.entries()].find(([id]) => id !== e.pointerId)[1], a = innerWidth / innerHeight || 1, d = q => Math.hypot(q.x - o.x, (q.y - o.y) * 9 / 16), mid = { x: (p.x + o.x) / 2, y: (p.y + o.y) / 2 }, was = { x: (old.x + o.x) / 2, y: (old.y + o.y) / 2 };
    zoom(S.z * d(p) / Math.max(.01, d(old)), mid.x, mid.y); S.x -= (mid.x - was.x) / S.z; S.y -= (mid.y - was.y) / S.z; moved = true;
  } else if (hold === "line") { S.line = clamp(e.pointerType === "mouse" ? p.x : S.line + p.x - old.x, 0, 1); if (Math.abs(p.x - old.x) > .002) moved = true; }
  else if (hold === "pan") { S.x -= (p.x - old.x) / S.z; S.y -= (p.y - old.y) / S.z; if (Math.hypot(p.x - old.x, p.y - old.y) > .002) moved = true; limit(); }
  fingers.set(e.pointerId, p); dirty = true;
});
const up = e => { fingers.delete(e.pointerId); if (!fingers.size) hold = null; else hold = "done"; }; stage.addEventListener("pointerup", up); stage.addEventListener("pointercancel", up);
let tap = 0; stage.addEventListener("click", e => { if (e.target.closest("button") || moved) { tap = 0; return; } const now = Date.now(); if (now - tap < 320) { const p = point(e); S.z > 1.01 ? zoom(1, .5, .5) : zoom(3, p.x, p.y); tap = 0; } else tap = now; });
stage.addEventListener("wheel", e => { e.preventDefault(); const p = point(e); zoom(S.z * Math.exp(-clamp(e.deltaY * (e.deltaMode ? 30 : 1), -240, 240) * (e.ctrlKey ? .01 : .002)), clamp(p.x, 0, 1), clamp(p.y, 0, 1)); }, { passive: false });

// ---- buttons
function choice(id, list, now, pick) { const el = $(id); for (const [v, text, tip] of list) { const b = document.createElement("button"); b.textContent = text; if (tip) b.title = tip; b.dataset.v = v; b.onclick = () => { pick(v); mark(id, v); dirty = true; }; el.append(b); } mark(id, now); }
function mark(id, v) { for (const b of $(id).children) b.setAttribute("aria-pressed", b.dataset.v === String(v)); }
const MODES = ["slider", "side", "a", "b"]; function mode(m) { S.mode = m; mark("modes", m); dirty = true; }
function quality(q) { if (q === S.quality) return; S.quality = q; delete $("wait").dataset.stuck; mark("qualities", q); if (loaded) loadAll(); }
function speed(v) { S.speed = +v; rate(); mark("speeds", v); }
function loop() { S.loop = !S.loop; $("loop").setAttribute("aria-pressed", S.loop); }
function still(k) {   // the same moment of both films as lossless pictures
  playing(false); seek(STILLS[k] + .5 / FPS); S.still = k; mark("stills", k); for (const f of films) f.stills[k] ??= picture(folder(f) + `stills/${k}.png`);
  Promise.all(films.map(f => f.stills[k].decode())).then(() => dirty = true, () => { films.forEach(f => delete f.stills[k]); if (S.still === k) { S.still = null; mark("stills", "none"); } });
}
function picture(url) { const i = new Image(); i.crossOrigin = "anonymous"; i.onload = () => dirty = true; i.src = url; return i; }
function link() { const h = new URLSearchParams(); films.forEach(f => h.set(f.side.toLowerCase(), f.build.id)); h.set("t", at().toFixed(2)); if (S.mode !== "slider") h.set("view", S.mode); else h.set("line", S.line.toFixed(3)); if (S.z > 1.01) { h.set("zoom", S.z.toFixed(2)); h.set("x", S.x.toFixed(4)); h.set("y", S.y.toFixed(4)); } if (S.speed !== 1) h.set("speed", S.speed); if (S.still !== null) h.set("still", S.still); return location.origin + location.pathname + "#" + h; }
function said(b, text) { const old = b.dataset.old ?? (b.dataset.old = b.textContent); b.textContent = text; clearTimeout(b.t); b.t = setTimeout(() => b.textContent = old, 1600); }
async function copy() { const u = link(); history.replaceState(null, "", u); try { await navigator.clipboard.writeText(u); said($("copy"), "Copied"); } catch { said($("copy"), "It's in the address bar"); } }
function save() {
  draw(); const c = document.createElement("canvas"); c.width = view.width; c.height = view.height; const q = c.getContext("2d"), f = Math.max(14, c.width / 70); q.drawImage(view, 0, 0); q.font = `600 ${f}px "Segoe UI",system-ui,sans-serif`; q.textBaseline = "top"; q.shadowColor = "#000"; q.shadowBlur = f / 3;
  if (S.mode !== "b") { q.fillStyle = "#F2709C"; q.fillText(title(A.build), f, f); } if (S.mode !== "a") { q.fillStyle = "#4FD1C5"; const t = title(B.build); q.fillText(t, c.width - f - q.measureText(t).width, f); }
  if (S.mode === "slider") { q.shadowBlur = 0; q.fillStyle = "#fff"; const b = box(); q.fillRect(b.x + b.w * S.line - 1, b.y, 2, b.h); }
  c.toBlob(b => { const a = document.createElement("a"); a.href = URL.createObjectURL(b); a.download = `${title(A.build)} vs ${title(B.build)} ${at().toFixed(2)}s.png`; a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 5000); }, "image/png");
}
function full() {
  const big = player.classList.contains("big"), el = document.fullscreenElement || document.webkitFullscreenElement;
  if (big) { player.classList.remove("big"); if (el) (document.exitFullscreen || document.webkitExitFullscreen).call(document); }
  else { player.classList.add("big"); const f = player.requestFullscreen || player.webkitRequestFullscreen; if (f) { const p = f.call(player); if (p && p.then) p.then(() => screen.orientation?.lock?.("landscape").catch(() => { }), () => { }); } }
  $("leave").hidden = big; $("full").textContent = big ? "Full screen" : "Leave full screen"; document.body.style.overflow = big ? "" : "hidden"; dirty = true;
}
document.addEventListener("fullscreenchange", () => { if (!document.fullscreenElement && player.classList.contains("big")) full(); });
choice("speeds", [[.1, "0.1×"], [.25, "0.25×"], [.5, "0.5×"], [1, "1×"]], 1, speed);
choice("modes", [["slider", "Slider"], ["side", "Side by side"], ["a", "Left"], ["b", "Right"]], "slider", mode);
choice("qualities", [[LIGHT, "Light", "720p each, for phones"], [SHARP, "Sharp", "1152p each while playing." + (canBest ? " Pause, and you see the 1440p picture with almost no loss." : "")], [BEST, "Best", "1440p each with almost no loss. Needs about 120 Mbit/s to play, on a slower line it loads ahead first."]], "", quality);
if (!av1) { const b = $("qualities").children[2]; b.disabled = true; b.title = "This browser can't play the best quality (AV1). Chrome, Edge and Firefox can."; }
PARTS.forEach((p, k) => { const b = document.createElement("button"); b.textContent = p.name; b.title = `Go to ${p.name} (${k + 1})`; b.onclick = () => place(k); $("places").append(b); });
choice("stills", PARTS.map((p, k) => [k, p.name, `${p.name} as a picture without loss, both builds at the same moment`]), "none", still);
function place(k) { S.place = k;[...$("places").children].forEach((b, i) => b.setAttribute("aria-pressed", i === k)); seek(starts[k] + .01); }
$("start").onclick = $("play").onclick = toggle; $("back").onclick = () => step(-1); $("next").onclick = () => step(1); $("loop").onclick = loop; $("full").onclick = $("leave").onclick = full; $("copy").onclick = copy; $("save").onclick = save;
$("in").onclick = () => zoom(S.z * 1.5, .5, .5); $("out").onclick = () => zoom(S.z / 1.5, .5, .5); $("fit").onclick = () => { zoom(1, .5, .5); S.x = S.y = .5; };
$("seek").max = LENGTH; $("seek").oninput = e => seek(+e.target.value);
document.addEventListener("keydown", e => {
  if (!both() || e.target.closest?.("select") || e.ctrlKey || e.metaKey || e.altKey) return; const k = e.key, btn = e.target.closest?.("button"); if (k === " " && btn) return;
  if (e.target === $("line") && (k === "ArrowLeft" || k === "ArrowRight")) { S.line = clamp(S.line + (k === "ArrowLeft" ? -.02 : .02), 0, 1); dirty = true; e.preventDefault(); return; }
  const does = { " ": toggle, ArrowLeft: () => e.shiftKey ? seek(at() - 5) : step(-1), ArrowRight: () => e.shiftKey ? seek(at() + 5) : step(1), f: full, v: () => mode(MODES[(MODES.indexOf(S.mode) + 1) % 4]), l: loop, "+": $("in").onclick, "=": $("in").onclick, "-": $("out").onclick, 0: $("fit").onclick, Escape: () => { if (player.classList.contains("big") && !document.fullscreenElement) full(); } }[k.length === 1 ? k.toLowerCase() : k] ?? (k >= "1" && k <= "5" ? () => place(k - 1) : null);
  if (does) { does(); e.preventDefault(); }
});
for (const f of films) for (const e of ["seeked", "loadeddata"]) f.best.video.addEventListener(e, () => { dirty = true; if (bestThere()) goOn(); });
new ResizeObserver(() => { back = null; dirty = true; }).observe(player); 

// A line too slow for the quality: one step lighter, or, if the viewer chose the quality, load ahead (into the browser's cache) until it plays through to the end of the place.
let chosen = false, run = 0; $("qualities").addEventListener("click", () => { chosen = true; run++; });
function loadedPiece(f, frag) {
  if (pieces.has(frag.url)) return; const l = frag.stats.loading; f.took += (l.end - l.start) / 1000; f.held += frag.duration; if (f.held < (S.quality === BEST ? 1 : 4) || !S.playing) return;
  const slow = f.took * S.speed > f.held * .85; f.took = f.held = 0; if (!slow) return; if (!chosen && S.quality !== LIGHT) quality(S.quality === BEST ? SHARP : LIGHT); else if (chosen) ahead();
}
let cut = null;
async function ahead() {   // at most 30 s at a time, they are kept in memory
  const my = ++run, w = $("wait"), now = at(), p = placeAt(now), to = Math.min(Math.floor(now) + 30, Math.ceil(starts[p] + PARTS[p].seconds)); cut?.abort(); cut = new AbortController(); const signal = cut.signal;
  playing(false); films.forEach(f => f.hls?.stopLoad()); const from = films.map(f => { let n = Math.floor(now); const b = f.video.buffered; for (let i = 0; i < b.length; i++) if (b.start(i) <= now + .05 && b.end(i) > now) n = Math.max(n, Math.floor(b.end(i) + .1)); return n; });
  const old = new Map(pieces), give = [], t0 = performance.now(); let waiting = true; pieces.clear(); w.dataset.stuck = 1; w.hidden = false;
  for (let k = Math.min(...from); k < to; k++) films.forEach((f, i) => { if (k < from[i]) return; const u = whole(`${folder(f)}${S.quality}/${String(k).padStart(3, "0")}.${S.quality === BEST ? "m4s" : "ts"}`); if (old.get(u)?.here) pieces.set(u, old.get(u)); else { const q = new Promise(ok => give.push([u, x => { q.here = !!x; ok(x); }])); pieces.set(u, q); } });
  const all = give.length, done = () => { if (waiting) { waiting = false; delete w.dataset.stuck; w.hidden = true; w.textContent = "Loading…"; films.forEach(f => f.hls?.startLoad(at())); } };
  for (let n = 0; n < all; n++) {
    if (my !== run) break; if (waiting) w.textContent = `Loading ahead, ${Math.round(100 * n / all)}%`; let a = null; try { const r = await fetch(give[n][0], { signal }); if (r.ok) a = await r.arrayBuffer(); } catch { } give[n][1](a); if (!a) break;
    const each = (performance.now() - t0) / 1000 / (n + 1); if (my === run && waiting && (all - n - 1) * each * 1.15 < (to - now) / S.speed) { done(); playing(true); }
  }
  for (const g of give) g[1](null); const stays = my === run; done(); if (stays && !S.playing && !all) playing(true);
}

// ---- what the link says
quality(matchMedia("(pointer:coarse)").matches || navigator.connection?.saveData ? LIGHT : SHARP);
function fromLink() {
  const h = new URLSearchParams(location.hash.slice(1)), n = (k, a, b, d) => { const v = parseFloat(h.get(k)); return isFinite(v) ? clamp(v, a, b) : d; }; if (![...h].length) return;
  const two = films.map(f => BUILDS.find(b => b.id === h.get(f.side.toLowerCase()))); films.forEach((f, i) => { if (two[i] && two[0] !== two[1]) choose(f, two[i]); });
  S.line = n("line", 0, 1, .5); S.z = n("zoom", 1, 12, 1); S.x = n("x", 0, 1, .5); S.y = n("y", 0, 1, .5); if (MODES.includes(h.get("view"))) mode(h.get("view")); if ([.1, .25, .5, 1].includes(+h.get("speed"))) speed(h.get("speed"));
  if (h.has("t")) seek(n("t", 0, LENGTH, 0)); const k = parseInt(h.get("still")); if (STILLS[k] !== undefined) still(k);
}

// ---- which build on which side
function names() {   // (two versions of one build: with the version, or both sides would read the same)
  const same = A.build?.name === B.build?.name; films.forEach(f => { if (f.build) $("tag" + f.side).textContent = $("modes").children[2 + f.i].textContent = same ? title(f.build) : f.build.name; for (const o of $("pick" + f.side).options) o.disabled = !o.value || !f.build && o.value === films[1 - f.i].build?.id; });
  player.classList.toggle("empty", !both()); $("swap").disabled = !both();
}
const title = b => `${b.name} ${b.version}`.trim();
async function choose(f, build) {
  const other = films[1 - f.i]; if (f.build === build) return; const was = f.build, go = S.playing; if (other.build === build && was) { f.build = null; choose(other, was); }   // (the other side's build: they change places)
  noStill(); playing(false); wanted = at(); f.build = build; f.data = null; f.frames = []; f.stills = {}; back = null; dirty = true; $("pick" + f.side).value = build.id; names();
  $("fps" + f.side).textContent = "–"; $("ms" + f.side).textContent = ""; if (shown) { shown.pics.forEach(p => p.close()); shown = null; } f.poster = picture(folder(f) + "poster.jpg"); if (loaded) { load(f); jump(); playing(go); } document.title = both() ? `${title(A.build)} vs ${title(B.build)} · Leonida Test Lab` : document.title;
  try { const d = await (await fetch(folder(f) + "build.json")).json(); if (f.build !== build) return; f.data = d; if (d.ms) readFrames(f); back = null; dirty = true; table(); } catch { if (f.build === build) trouble(); }
}
function table() {
  const row = (name, of) => { const tr = document.createElement("tr"); for (const [tag, text] of [["th", name], ...films.map(f => ["td", f.data ? of(f.data) ?? "–" : "…"])]) { const c = document.createElement(tag); c.textContent = text; tr.append(c); } return tr; };
  films.forEach(f => $("head" + f.side).textContent = f.build ? title(f.build) : ""); $("rows").replaceChildren(row("Fps, whole test", d => d.fps?.toFixed(1) ?? "Not measured"), row("Slowest 1%", d => d.low ? d.low.toFixed(1) + " fps" : "Not measured"), row("DLSS", d => d.dlss), row("Texture filtering", d => d.filter), row("Filmed", d => d.date));
  $("notes").textContent = films.map(f => f.data?.note).filter(Boolean).join(" ");
}
async function begin() {
  BUILDS = (await (await fetch(FILMS + "builds.json", { cache: "no-cache" })).json()).builds.sort((a, b) => title(a).localeCompare(title(b), "en", { numeric: true }));
  for (const f of films) { const s = $("pick" + f.side); s.replaceChildren(new Option("Pick a build", ""), ...BUILDS.map(b => new Option(title(b), b.id))); s.onchange = () => choose(f, BUILDS.find(b => b.id === s.value)); }
  $("swap").onclick = () => choose(A, B.build); names(); fromLink();
}
addEventListener("hashchange", fromLink); requestAnimationFrame(tick); begin().catch(() => { $("wait").hidden = false; $("wait").textContent = "The list of builds didn't load. Please reload the page."; $("wait").dataset.stuck = 1; });
