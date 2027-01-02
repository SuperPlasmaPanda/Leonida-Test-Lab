// node test.mjs : checks the relay's pure parts (scrub, validate, title, body).
import { scrub, validate, title, body, PER_DAY, limitOf } from "./worker.js";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";

const s = scrub("E:\\Games\\GTA 6\\Leonida Test Lab\\Data\\My save\\7952987A\\settings.ini from C:\\Users\\max\\x.dll at 192.168.1.20 and fe80::1ff:fe23:4567:890a mac 00:1A:2B:3C:4D:5E max@example.com /Users/max/a S-1-5-21-1-2-3 build 2.14.16.0 driver 32.0.15.6614 at 05:08:26");
for (const bad of ["Games", "Leonida", "My save", "7952987A", "Users", "max", "192.168", "fe80", "00:1A", "example.com", "S-1-5"]) assert(!s.includes(bad), `left ${bad}: ${s}`);
assert(s.includes("32.0.15.6614") && s.includes("05:08:26"), "a version or a time was taken for an address: " + s);

// whole file names with spaces go, also under a folder with a space; a file name with no path stays
for (const [from, to] of [
  ["saved C:\\Users\\max\\My secret plan.txt at 3 s", "saved <path> at 3 s"],
  ["/home/max/Sam's secret plan (1).txt, next", "<path>, next"],
  ["C:\\a\\b.log then foo.txt", "<path> then foo.txt"],
  ["opened C:\\Users\\Some Name\\My Save File.txt at 3 s", "opened <path> at 3 s"],
  ["read C:\\Users\\Some Name\\My Save File.txt: failed", "read <path>: failed"],
  ["\\\\server\\share\\Some Name\\My file.txt x", "<path> x"],
  ["/home/some name/My Save File.txt was read", "<path> was read"],
  ["/Users/somebody/Documents/My Save File.sav, next", "<path>, next"],
  ["C:\\Program Files\\Game\\game.exe crashed in d3d12.dll", "<path> crashed in d3d12.dll"],
  ["E:\\Games\\Some Game\\Data loaded 3 files", "<path> loaded 3 files"],
]) assert.equal(scrub(from), to);
// (the same cases as the Lab's scrubber has to pass: src/Ltl.Core/BugReport.cs)
for (const [from, to] of [
  ["read \\\\?\\C:\\Users\\max\\My games\\a.log ok", "read <path> ok"],
  ['{"exe":"\\\\\\\\?\\\\C:\\\\Users\\\\max smith\\\\x.exe"}', '{"exe":"<path>"}'],
  ["from C:\\Program Files (x86)\\Some Name\\save\\a.txt loaded", "from <path> loaded"],
  ["C:\\Users\\O'Brien\\Documents\\x.txt", "<path>"],
  ["C:\\a\\plan (Some Name).txt x", "<path> x"],
  ["/home/max/My Games (old)/Secret/x.log y", "<path> y"],
  ["E:\\src\\a.cpp(12): error 5", "<path>(12): error 5"],
  ["C:\\Games\\Smith, John\\save gone", "<path> gone"],
  ["C:\\My games\\Old Smith, John Paul\\save\\a.txt x", "<path> x"],
  ["/home/max/Smith, John/save gone", "<path> gone"],
  ["C:\\a\\plan(Some Name).txt x", "<path> x"],
  ["C:\\a\\b.dll, Bin\\c failed", "<path>, Bin\\c failed"],
  ["C:\\a\\b, then more", "<path>, then more"],
  ["(C:\\Users\\max\\x)", "(<path>)"],
  ["C:\\a\\b.exe failed (see logs\\run.txt)", "<path> failed (see logs\\run.txt)"],
  ["C:\\a\\b.dll, C:\\c\\d e\\f.dll, done", "<path>, <path>, done"],
  ["'C:\\Games\\X' and 'bin\\y'", "'<path>' and 'bin\\y'"],
  ["id 76561198012345678 [U:1:52079950] STEAM_0:1:26039975", "id <id> <id> <id>"],
  ["Authorization: Bearer abcDEF12345xyz", "Authorization: <secret>"], ["token=9f8e7d6c5b4a, gamertag = Some Name", "token=<secret>, gamertag = <name>"],
  ["ghp_abcdefghijklmnopqrstuvwxyz0123456789", "<secret>"],
  ["frame 1234567890123456 at C:/Users/Some Name/a b/c.txt", "frame 1234567890123456 at <path>"],
]) assert.equal(scrub(from), to);
// (texts the Lab's own scrubber has to clean alike: its selftest runs the same file. What is clean stays as it is, sent through again)
{ const both = JSON.parse(readFileSync(new URL("./fixtures/scrub.json", import.meta.url))); for (const [from, to] of [...both.both, ...both.linux]) { assert.equal(scrub(from), to); assert.equal(scrub(to), to); } }
// every short form of an IPv6 address goes; times, versions, ratios and C++ names stay
for (const [from, to] of [
  ["listening on ::1 port 80", "listening on <ip> port 80"],
  ["[::1]:8080", "[<ip>]:8080"],
  ["addr fe80::1 ok", "addr <ip> ok"],
  ["dns 2001:db8::5.", "dns <ip>."],
  ["prefix 2001:db8::/32", "prefix <ip>/32"],
  ["::ffff:192.168.1.20 x", "<ip> x"],
  ["64:ff9b::10.1.2.3", "<ip>"],
  ["2a02:8109::1 at 05:08:26", "<ip> at 05:08:26"],
  ["at 12:30:45 lab 3.0.1 driver 32.0.15.6614", "at 12:30:45 lab 3.0.1 driver 32.0.15.6614"],
  ["std::vector and rage::fwEntity, Foo::Bar() and ::Baz", "std::vector and rage::fwEntity, Foo::Bar() and ::Baz"],
  ["ratio 16:9 and 4:3, time 1:05, 0:00:12.5, frame 12: 3 ms", "ratio 16:9 and 4:3, time 1:05, 0:00:12.5, frame 12: 3 ms"],
]) assert.equal(scrub(from), to);
const ok = { schema: 1, kind: "settings", fingerprint: "0123456789abcdef", lab_id: "fedcba9876543210", lab_version: "2.0.8", check: "DLSS mode", build: "bandaid-0.0.4", build_name: "bandaid", build_version: "0.0.4", asked: "LARP_UPSCALER_SCALE=0.58", log_says: "mode quality", proof: ["render=1708x960 output=2560x1440 in E:\\Games\\x"] };
const v = validate(ok);
assert.equal(typeof v, "object", v);
assert(!v.proof[0].includes("Games"), "proof not scrubbed");
assert.equal(validate({ ...ok, kind: "x" }), "unknown kind");
assert.equal(validate({ ...ok, build_version: "0.7.1.3 · native" }).build_version, "0.7.1.3 · native", "a version of four numbers was taken for an address"); assert.equal(validate({ ...ok, build_version: "from 10.1.2.3" }).build_version, "from <ip>");
assert.equal(validate({ ...ok, fingerprint: "zz" }), "bad fingerprint");
assert.equal(validate({ ...ok, proof: Array(6).fill("a") }), "bad proof");
// (too long is cut, never refused: a refused report stays in the Lab's outbox and stops those behind it)
assert.equal(validate({ ...ok, note: "x".repeat(2000) }).note.length, 1000);
assert.equal(validate({ ...ok, check: "lab error: " + "x".repeat(300) }).check.length, 200);
assert.equal(validate({ ...ok, note: 5 }), "bad note");
assert.equal(title(v), "[auto] bandaid-0.0.4: DLSS mode");
assert(body(v).includes("fingerprint: 0123456789abcdef"));
// the person's own bug or request
const u = { ...ok, kind: "user-bug", check: "Play button does nothing", title: "Play button does nothing", message: "Clicked Play @someone\n```\nnothing in C:\\Users\\max\\x", logs: [{ name: "Lab events", text: "started E:\\Games\\GTA 6\\x.exe" }] };
const uv = validate(u);
assert.equal(typeof uv, "object", uv);
assert(!uv.message.includes("max") && !uv.logs[0].text.includes("Games"), "user text not scrubbed");
assert.equal(title(uv), "[bug] Play button does nothing");
assert.equal(title({ ...uv, kind: "user-request" }), "[request] Play button does nothing");
const ub = body(uv);
assert(!ub.includes("@someone") && ub.includes("<details>") && ub.includes("> Clicked Play"), ub);
assert.equal(ub.split("```").length - 1, 2, "a fence in the message was not defused: " + ub);
assert.equal(validate({ ...u, title: "" }), "no title");
assert.equal(validate({ ...u, message: " " }), "no message");
assert.equal(validate({ ...u, logs: Array(13).fill({ name: "a", text: "b" }) }), "bad logs");
assert.equal(validate({ ...u, message: "x".repeat(4001) }).message.length, 4000);
// what is scrubbed out is seen on GitHub, which takes <path> for a tag and shows nothing
assert(ub.includes("nothing in &lt;path>"), ub);
assert(body(validate({ ...ok, log_says: "no C:\\a\\b.dll" })).includes("| The log says | no &lt;path> |"));
// GitHub takes 65536 letters: longer logs keep their newest part, and the fingerprint is always there
{ const long = body(validate({ ...u, message: "a\n".repeat(2000), logs: Array(8).fill({ name: "log", text: "old " + "x".repeat(7000) + " new" }) }));
  assert(long.length <= 65000 && long.length > 60000, "length " + long.length); assert.equal(long.split(" new\n```").length - 1, 8, "a log lost its end"); assert(long.endsWith("fingerprint: 0123456789abcdef")); }
// a crash report: the record, the settings and the end of the game's log folded in, scrubbed; the processor and memory shown
{ const crash = validate({ ...ok, kind: "crash", cpu: "AMD Ryzen 7", ram: "32 GB", logs: [{ name: "End of the game's log (60 lines)", text: "ERROR lost C:\\Users\\max\\x @someone\n```" }] }); const b = body(crash);
  assert(b.includes("| Processor and memory | AMD Ryzen 7, 32 GB |") && b.includes("<summary>End of the game's log (60 lines)</summary>") && b.includes("ERROR lost <path>") && !b.includes("max") && !b.includes("@someone"), b);
  assert(!body(v).includes("Processor") && !body(v).includes("<details>"), "an older Lab's report shows empty parts");
  const long = body(validate({ ...ok, kind: "crash", logs: Array(12).fill({ name: "log", text: "x".repeat(7000) }) })); assert(long.length <= 65000 && long.endsWith("fingerprint: 0123456789abcdef"));
  // (only the longest gives way: the short ones stay whole)
  const uneven = body(validate({ ...ok, kind: "crash", logs: [...Array(4).fill({ name: "long", text: "x".repeat(20000) }), { name: "short", text: "first " + "y".repeat(6000) }] })); assert(uneven.includes("first y") && uneven.length > 64900 && uneven.length <= 65000, "a short log was cut"); }
// an issue is public and the relay's own account opens it: a person's words stay words. No &#64;name that notifies someone after all, no picture, no link
// under other words, no "#3" that files a mention at issue 3, no control characters, and no half of an emoji, which GitHub may refuse for ever
{ const said = body(validate({ ...u, message: "&#64;someone ![x](https://a.b/c.png) [safe](https://a.b) crash #3\rend\u0000", logs: [{ name: "a [log]", text: "\u001b[31mx" }] }));
  assert(said.includes("> &amp;#\u200b64;someone !\\[x](https://a.b/c.png) \\[safe](https://a.b) crash #\u200b3\n> end\n"), said); assert(said.includes("<summary>a [log]</summary>") && said.includes("\n[31mx\n"), said);
  const cutAt = validate({ ...u, title: "x".repeat(119) + "😀", message: "x".repeat(3999) + "😀" }); assert(title(cutAt).isWellFormed() && body(cutAt).isWellFormed(), "half an emoji was sent to GitHub");
  assert.equal(title({ ...uv, title: "two\nlines" }), "[bug] two lines"); assert.equal(validate({ ...ok, lab_version: "3.0." + "1".repeat(9000) }), "bad lab_version"); }
// limits: automatic and the person's own counted apart; the person's own more generous
assert.equal(limitOf("settings"), "auto"); assert.equal(limitOf("crash"), "auto"); assert.equal(limitOf("user-bug"), "user"); assert.equal(limitOf("user-request"), "user");
assert(PER_DAY.user >= 30 && PER_DAY.auto >= 5, "limits");
console.log("relay: all ok");

// ---------------- community results (results.js) ----------------
import { validateResult, pcRows, median, limitedBy, RESULTS_PER_DAY } from "./results.js";
import { board } from "./board.js";   // (its own checks: test-board.mjs, run at the end)
const groups = stored => { const b = board(stored); return b.groups.map(g => ({ ...b.rows[g.rows[0]], ...g })); };   // (each row of the leaderboard with its setup)
const hist = (med, slow, n) => { const m = new Map(); for (let i = 0; i < n; i++) { const ms = i % 100 === 0 ? slow : med; const b = Math.floor(ms * 2); m.set(b, (m.get(b) || 0) + 1); } return [...m]; };
const res = { schema: 1, lab_id: "fedcba9876543210", lab_version: "2.1.0", test: "deck-spin", width: 2560, height: 1440, dlss_mode: "quality", rr: true,
  build_name: "VODKA", build_version: "0.8.1", build_fingerprint: "0123456789abcdef", gpu: "NVIDIA GeForce RTX 5070 Ti", gpu_vram_gb: 16, cpu: "AMD Ryzen 7 7800X3D", ram_gb: 32,
  driver: "617.14", windows_build: "26100", fps_median: 41.2, fps_average: 40.8, low_1: 29.5, low_01: 20.1, stutters: 3, frametime_p99_ms: 33.9, seconds: 44, cpu_busy_ms: 20.1, gpu_busy_ms: 26.0, frame_hist: hist(24.27, 33.9, 1800) };
const rv = validateResult(res, scrub);
assert.equal(typeof rv, "object", rv);
assert.equal(rv.rr, 1); assert(!("lab_id" in rv), "the Lab id itself must not be stored");
// The Lab's own example uploads (made and checked by its selftest, src/Ltl.Core/Checks/UploadChecks.cs): what the Lab shares is taken, and what
// it holds back for a limit both have is refused here too.
{ const cases = JSON.parse(readFileSync(new URL("./fixtures/uploads.json", import.meta.url))); assert(cases.length > 10, "no example uploads");
  for (const c of cases) { const got = validateResult(c.upload, scrub);
    if (c.lab_says == null) assert.equal(typeof got, "object", `the Lab shares "${c.name}", the relay says: ${got}`); else assert.equal(typeof got, "string", `the Lab holds "${c.name}" back (${c.lab_says}), the relay takes it`); } }
// the benchmark: its five parts checked by themselves, and the run's numbers are their average
{ const it = JSON.parse(readFileSync(new URL("./fixtures/uploads.json", import.meta.url))).find(c => c.name === "the benchmark").upload, with_ = (i, p) => ({ ...it, parts: it.parts.map((x, n) => n === i ? { ...x, ...p } : x) });
  const kept = validateResult(it, scrub); assert.equal(kept.timing, "locked"); assert.deepEqual(JSON.parse(kept.parts).map(p => [p.name, Object.keys(p).join()]), ["downtown", "night", "deck", "road", "coast"].map(n => [n, "name,seconds,fps_median,low_1,low_01"]));
  assert.equal(validateResult({ ...res }).parts, null); assert.equal(validateResult({ ...it, parts: undefined }), "the benchmark needs its parts"); assert.equal(validateResult({ ...it, parts: it.parts.slice(4) }), "the benchmark needs its parts");
  assert.equal(validateResult({ ...it, fps_median: it.fps_median + 1 }), "fps_median isn't the average of the parts"); assert.equal(validateResult({ ...it, low_1: it.low_1 - 1, low_01: null }), "low_1 isn't the average of the parts");
  assert.equal(validateResult(with_(0, { fps_median: 80 })), "fps_median doesn't fit the frame times (downtown)"); assert.equal(validateResult(with_(1, { name: "downtown" })), "bad parts: name"); assert.equal(validateResult(with_(1, { name: "<b>" })), "bad parts: name");
  assert.equal(validateResult(with_(1, { seconds: 10 })), "bad parts: numbers of night"); assert.equal(validateResult({ ...it, motion_blur: undefined, locked: undefined }), "a locked test has motion blur off"); assert.equal(validateResult({ ...it, seconds: 150 }), "seconds aren't those of the parts"); }
assert.equal(validateResult({ ...res, fps_median: 900 }), "bad fps_median");
assert.equal(validateResult({ ...res, low_1: 60 }), "bad low_1");
assert.equal(validateResult({ ...res, low_01: 40 }), "bad low_01");
assert.equal(validateResult({ ...res, test: "drive" }), "unknown test");
assert.equal(validateResult({ ...res, dlss_mode: "x" }), "unknown dlss_mode");
assert.equal(validateResult({ ...res, upscaler: "taa" }), "unknown upscaler");
assert.equal(rv.upscaler, "dlss", "a Lab that sends no upscaler made a DLSS run");
const xv = validateResult({ ...res, upscaler: "xess" }, scrub); assert.equal(xv.upscaler, "xess");
assert.equal(groups([{ ...rv, pc: "p1", received: "" }, { ...xv, pc: "p2", received: "" }]).length, 2, "XeSS and DLSS runs were mixed");
// (Linux and Windows results are never on one board; a Lab before 3.0 sends no system: Windows)
assert.equal(rv.system, "windows", "an old Lab's run was not Windows");
const lv = validateResult({ ...res, system: "linux" }, scrub); assert.equal(lv.system, "linux");
assert.equal(validateResult({ ...res, system: "mac" }), "unknown system");
const lw = groups([{ ...rv, pc: "p1", received: "" }, { ...lv, pc: "p2", received: "" }]);
assert.equal(lw.length, 2, "Linux and Windows runs were mixed"); assert.deepEqual(lw.map(r => r.system).sort(), ["linux", "windows"]);
assert.equal(pcRows([{ ...rv, system: undefined, pc: "p1", received: "" }])[0].system, "windows", "a stored row from before 3.0 was not Windows");
assert.equal(validateResult({ ...res, seconds: 5 }), "bad seconds"); assert.equal(validateResult({ ...res, seconds: 19.4 }), "bad seconds");
assert.equal(validateResult({ ...res, gpu: "" }), "no gpu");
assert.equal(validateResult({ ...res, rr: "yes" }), "bad rr");
assert.equal(validateResult({ ...res, width: 2560.5 }), "bad size");
assert.equal(validateResult({ ...res, save_fingerprint: "x" }), "bad save_fingerprint");
assert.equal(validateResult({ ...res, cpu_busy_ms: -1 }), "bad cpu_busy_ms");
assert.equal(groups([{ ...rv, pc: "p1", received: "", save_fingerprint: "aaaaaaaaaaaaaaaa" }, { ...rv, pc: "p2", received: "", save_fingerprint: "bbbbbbbbbbbbbbbb" }]).length, 2, "different saves were mixed");
const odd = validateResult({ ...res, build_name: "<b>VODKA</b>\n" + "x".repeat(200), cpu: "CPU in C:\\Users\\max\\x" }, scrub);
assert(!odd.build_name.includes("<") && odd.build_name.length <= 60, "build name not cleaned: " + odd.build_name);
assert(!odd.cpu.includes("max"), "cpu not scrubbed: " + odd.cpu);
assert.equal(median([3, 1, 2]), 2); assert.equal(median([1, 2, 3, 4]), 2.5); assert.equal(median([]), null);
// one row per PC, its newest 20 runs; the board shows the average of every run
const row = (pc, fps) => ({ ...rv, pc, fps_median: fps, low_1: fps * 0.7, low_01: fps * 0.5, received: "2026-12-20T00:00:00Z" });
const many = [...Array(50)].map(() => row("aaaaaaaaaaaaaaaa", 90));
const pcs = pcRows([...many, row("bbbbbbbbbbbbbbbb", 30), row("cccccccccccccccc", 31)]);
assert.equal(pcs.length, 3, "one row per PC");
assert.equal(pcs.find(p => p.pc === "aaaaaaaa").runs, 20, "a PC's newest 20 runs only");
// (a row carries each of its runs for the website to open: numbers only, as many as it counts)
{ const a = pcs.find(p => p.pc === "aaaaaaaa"); assert.equal(a.all.length, a.runs, "a row's run list is not its runs"); assert.deepEqual(Object.keys(a.all[0]).sort(), ["at", "cpu_busy_ms", "fps_median", "gpu_busy_ms", "lab_version", "low_01", "low_1"], "a run in the list tells more than its numbers"); }
assert.equal(pcs.find(p => p.pc === "aaaaaaaa").all.length, 20, "every run of the PC's row is listed");
assert.deepEqual(Object.keys(pcs[1].all[0]).sort(), ["at", "cpu_busy_ms", "fps_median", "gpu_busy_ms", "lab_version", "low_01", "low_1"], "a listed run carries its numbers only");
const all = groups([...many, row("bbbbbbbbbbbbbbbb", 30), row("cccccccccccccccc", 31), row("dddddddddddddddd", 88)]);   // (a second fast PC: 90 fps alone would wait for one)
assert.equal(all.length, 1); assert.equal(all[0].pcs, 4); assert.equal(all[0].fps, 84.7, "the average of every run, each once: (20 x 90 + 30 + 31 + 88) / 23");
assert.equal(all[0].fps_min, 30); assert.equal(all[0].fps_max, 90);
assert.equal(all[0].limited_by, "GPU", "26 ms card against 20 ms CPU is the card");
// (real runs: Nerr 7.2's processor time is close to the card's, but the card is busy 98% of the frame)
assert.deepEqual([limitedBy(51.6, 17.78, 18.99), limitedBy(46.8, 20.35, 19.53), limitedBy(34.7, 28.11, 22.04), limitedBy(60, 5, 6), limitedBy(60, null, 6)], ["GPU", "both", "CPU", "cap", null]);
// different processors are different rows: a CPU-bound build's number is about the CPU
assert.equal(groups([row("c1", 30), { ...row("c2", 40), cpu: "Intel Core i9-14900K" }]).length, 2);
// different setups are never mixed
assert.equal(groups([row("a1", 30), { ...row("a2", 50), dlss_mode: "balanced" }]).length, 2);
console.log("results: all good");

// routes, with a stand-in database
import worker from "./worker.js";
const stored = [];
const db = { prepare: sql => ({ bind: (...a) => ({ first: async () => ({ n: 2 }), run: async () => { stored.unshift(Object.fromEntries(sql.match(/\(([^)]*)\)/)[1].split(",").map((k, i) => [k, a[i]]))); } }),
  all: async () => ({ results: stored }) }) };   // (first: how much the address sent today)
const post = (path, o, env) => worker.fetch(new Request("https://relay.test" + path, { method: "POST", body: JSON.stringify(o) }), env);
assert.equal((await post("/results", res, {})).status, 503, "no database: 503");
assert.equal((await post("/results", { ...res, fps_median: 0 }, { RESULTS_DB: db })).status, 400);
assert.equal((await post("/results", res, { RESULTS_DB: db, SALT: "s" })).status, 200);
assert.equal(stored.length, 1); assert(!JSON.stringify(stored).includes(res.lab_id), "the Lab id was stored");
const b = await worker.fetch(new Request("https://relay.test/board"), { RESULTS_DB: db });
assert.equal(b.headers.get("Access-Control-Allow-Origin"), "*");
const bj = await b.json(); assert.equal(bj.rows.length, 1); assert.equal(bj.rows[0].fps_median, 41.2);
// one spelling per build, whichever Lab version sent it (newest spelling wins)
{ const { pcRows: pr2 } = await import("./results.js");
  const a = { ...rv, pc: "p1", received: "2", build_name: "LMB", build_version: "0.7.0 · hotfix2" }, b = { ...rv, pc: "p1", received: "1", build_name: "Lmb", build_version: "0.7.0-hotfix2" };
  const out = pr2([a, b]); assert.equal(out.length, 1, "Lmb and LMB split into two rows"); assert.equal(out[0].build_name, "LMB"); assert.equal(out[0].runs, 2); }
// "v0.9.1" and "0.9.1" are one version, shown without the v; a release candidate is not its release
{ const { pcRows: pr3, vet: vet3 } = await import("./results.js");
  const at = (pc, n, v, fps = 40) => ({ ...rv, pc, received: String(n), build_name: "VODKA", build_version: v, fps_median: fps });
  const out = pr3([at("p1", 3, "v0.9.1"), at("p1", 2, "0.9.1"), at("p1", 1, "V 0.9.1")]); assert.equal(out.length, 1, "v0.9.1 and 0.9.1 split into two rows"); assert.equal(out[0].build_version, "0.9.1"); assert.equal(out[0].runs, 3);
  assert.equal(pr3([at("p1", 4, "v0.9.0 · rc.2"), at("p1", 3, "0.9.0-rc.2"), at("p1", 2, "0.9.0"), at("p1", 1, "0.9.0 · rc.1")]).length, 3, "release candidates were mixed");
  assert.equal(pr3([at("p1", 2, "vanilla"), at("p1", 1, "anilla")]).length, 2, "a word lost its v");
  const odd = vet3(pr3([at("p1", 3, "v0.9.1", 90), at("p2", 2, "0.9.1"), at("p3", 1, "0.9.1", 41)])); assert.equal(odd.find(r => r.pc === "p1").unconfirmed, true, "a result far above the others passed because its version was written with a v"); }
console.log("routes: all good");

// ---------- tampering ----------
import { checkHist, vet } from "./results.js";
import { forClient } from "./results.js";
// (an old Lab asks for /board alone: it gets the Windows rows only; ?systems=all gets both)
{ const both = [{ system: "windows" }, { system: "linux" }, {}]; assert.equal(forClient(both, "https://x/board").length, 2, "an old Lab was sent Linux rows"); assert.equal(forClient(both, "https://x/board?systems=all").length, 3); }
assert.equal(validateResult({ ...res, fps_average: 80 }), "fps_average doesn't fit fps_median");
assert.equal(validateResult({ ...res, frame_hist: null }), "a deck spin needs its frame_hist");
// a camera flight is timed by PresentMon too: it needs its frame times, and they must give its summary
assert.equal(validateResult({ ...res, test: "camera-flight-same-traffic" }), "unknown test");
// the locked tests say so; any other result is of the older version, and a Lab that does not know the locked ones is not sent them
assert.equal(validateResult({ ...res, locked: true, motion_blur: "off" }).timing, "locked"); assert.equal(validateResult({ ...res, locked: true }), "a locked test has motion blur off");
assert.equal(validateResult({ ...res, motion_blur: "off" }).timing, "blur-off"); assert.equal(validateResult({ ...res, motion_blur: "on" }), "bad motion_blur"); assert.equal(validateResult({ ...res, locked: false }).timing, null); assert.equal(validateResult({ ...res, locked: "yes" }), "bad locked");
{ const both = [{ timing: "locked" }, { timing: "blur-off" }, {}, { timing: "old", system: "linux" }]; assert.equal(forClient(both, "https://x/board?systems=all").length, 2, "an older Lab was sent locked results"); assert.equal(forClient(both, "https://x/board?systems=all&locked=1").length, 4); }
assert.equal(validateResult({ ...res, test: "camera-flight", lab_version: "3.0.1", frame_hist: null }), "a camera flight needs its frame_hist");
assert.equal(typeof validateResult({ ...res, test: "camera-flight", lab_version: "3.0.1" }), "object", "a camera flight with its frame times was refused");
// a Lab before 3.0.1 timed its flights through a black screen, so they read too high: none is refused, each is put right
// from its frame times, or marked when that can't be done
{ const { adjustFlight } = await import("./flights.js");
  // real flights: what the Lab sent, and what the recording gives without the black screen ([median, average, 1% low, 0.1% low, ...])
  const flights = JSON.parse(readFileSync(new URL("./fixtures/old-flights.json", import.meta.url)));
  const KEYS = ["fps_median", "fps_average", "low_1", "low_01"], OFF = [0.3, 0.6, 0.3, 0.2]; let done = 0;
  const up = (f, version = "3.0.0") => ({ ...res, test: "camera-flight", lab_version: version, ...Object.fromEntries(KEYS.map((k, i) => [k, f.sent[i]])), frametime_p99_ms: f.sent[4], stutters: f.sent[5], seconds: f.sent[6], cpu_busy_ms: 1000 / f.sent[0], gpu_busy_ms: 900 / f.sent[0], frame_hist: f.hist });
  for (const f of flights) {
    const a = adjustFlight(f.hist, Object.fromEntries(KEYS.map((k, i) => [k, f.sent[i]])));
    if (/64 cars|normal|CNF/.test(f.flight)) { assert.equal(a, null, f.flight + ": frames of the flight itself were taken out"); continue; }
    assert(a, f.flight + ": the black screen was not found"); done++;
    KEYS.forEach((k, i) => assert(Math.abs(a[k] - f.true[i]) <= OFF[i], `${f.flight}: ${k} ${a[k].toFixed(2)}, really ${f.true[i]}`));
  }
  assert.equal(done, 14);
  const vodka = flights.find(f => f.flight === "VODKA 0.9.1 (50)"), cnf = flights.find(f => f.flight.startsWith("CNF"));
  const v = validateResult(up(vodka)); assert.equal(typeof v, "object", v);
  assert.equal(v.timing, "adjusted"); assert(Math.abs(v.fps_median - 35.1) < 0.3); assert.equal(JSON.parse(v.original).fps_median, 36.6, "what was sent is not kept"); assert.equal(JSON.parse(v.original).stutters, 9);
  assert.equal(v.stutters, null, "a number that can't be put right was kept"); assert.equal(v.cpu_busy_ms, null);
  const c = validateResult(up(cnf, "2.0.13")); assert.equal(c.timing, "old"); assert.equal(c.fps_median, 29.2); assert.equal(c.original, null);
  // only a Windows flight from a Lab before 3.0.1 is touched
  for (const n of ["3.0.1", "3.0.10", "3.1.0", "10.0.0"]) { const w = validateResult(up(vodka, n)); assert.equal(w.timing, null, n); assert.equal(w.fps_median, 36.6); }
  assert.equal(validateResult({ ...res, lab_version: "3.0.0" }).timing, null, "a deck spin was touched");
  const x = validateResult({ ...up(vodka), system: "linux" }); assert.equal(x.timing, "old", "nobody has checked the Linux flights"); assert.equal(x.fps_median, 36.6);
  // on the board: an adjusted flight joins the setup's other flights and says so; one that may read high has a row of its own
  const at = (r, i) => ({ ...r, pc: "p1", received: String(i) });
  const three = [at(validateResult(up(vodka, "3.0.1")), 3), at(v, 2), at({ ...v, timing: "old", original: null }, 1)], rows = pcRows(three);
  assert.equal(rows.length, 2); assert.equal(rows[0].runs, 2); assert.deepEqual(rows[0].all.map(r => r.timing), [undefined, "adjusted"]); assert.equal(rows[1].timing, "old"); assert.equal(groups(three).length, 2);
  assert(!JSON.stringify(rows).includes("original"));
}
assert.notEqual(typeof validateResult({ ...res, test: "camera-flight", lab_version: "3.0.1", low_1: 20.4, frametime_p99_ms: 70 }), "object", "a camera flight whose 1% low doesn't fit its frame times was taken");
assert.equal(validateResult({ ...res, cpu_busy_ms: 2, gpu_busy_ms: 3 }), "busy times too short for an uncapped run");
assert.equal(validateResult({ ...res, gpu_busy_ms: 90 }), "busy times longer than a frame");
// frame times that give the summary: ~44 s at ~41 fps, 1% of frames at 33.9 ms
const good = { ...res, frame_hist: hist(24.27, 33.9, 1800) };
assert.equal(typeof validateResult(good), "object", validateResult(good));
assert.equal(validateResult({ ...good, fps_median: 50, low_1: 29.5, frametime_p99_ms: 33.9, cpu_busy_ms: 18, gpu_busy_ms: 19, fps_average: 49 }), "fps_median doesn't fit the frame times");
assert.equal(validateResult({ ...good, frame_hist: hist(24.27, 33.9, 150) }), "too few frames");
// a slow PC's shortest test (20 s, the Lab's own setting) counts, and so does a very fast one
{ const at = (ms, slow, secs) => { const n = Math.round(secs * 1000 / ms), f = 1000 / ms, l = 1000 / slow; return validateResult({ ...res, fps_median: f, fps_average: f, low_1: l, low_01: l, frametime_p99_ms: slow, seconds: secs, cpu_busy_ms: ms * 0.9, gpu_busy_ms: ms * 0.5, frame_hist: hist(ms, slow, n) }); };
  assert.equal(typeof at(40, 60, 20), "object", "25 fps for 20 s was refused: " + at(40, 60, 20)); assert.equal(typeof at(100, 100, 19.9), "object", "10 fps for 20 s was refused: " + at(100, 100, 19.9)); assert.equal(typeof at(5, 7, 44), "object", "200 fps was refused: " + at(5, 7, 44)); }
// the 0.1% low of under 1,000 frames is one frame: it is not kept, whatever the Lab sent; the run counts
{ const of = n => validateResult({ ...res, seconds: n * 24.4 / 1000, frame_hist: hist(24.27, 33.9, n) }); assert.equal(of(999).low_01, null); assert.equal(of(999).fps_median, 41.2); assert.equal(of(1000).low_01, 20.1); }
assert.equal(validateResult({ ...res, lab_version: "3.0." + "1".repeat(9000) }), "bad lab_version");
assert.equal(validateResult({ ...res, build_name: "\u202eADKOV\u200b" }).build_name, "ADKOV", "a name can turn the board's text around");
// (a cut through an emoji: with half of one in a name the website could make no link, and showed nobody anything)
assert(validateResult({ ...res, build_name: "x".repeat(59) + "\u{1F600}" }).build_name.isWellFormed() && validateResult({ ...res, gpu: "RTX \ud83d 1" }).gpu.isWellFormed(), "half an emoji is on the board");
// two names without a Latin letter are two builds
assert.equal(pcRows([{ ...rv, pc: "p1", received: "2", build_name: "\u041b\u0438\u0441\u0430" }, { ...rv, pc: "p1", received: "1", build_name: "\u0412\u043e\u043b\u043a" }]).length, 2);
assert.equal(validateResult({ ...good, frame_hist: [[1, -5]] }), "bad frame_hist");
// a new outlier waits; a second PC near it confirms it; hidden PCs leave
const pr = (pc, fps) => ({ ...rv, pc, fps_median: fps, low_1: fps * 0.7, runs: 1 });
let vt = vet([pr("aaaaaaaa", 30), pr("bbbbbbbb", 31), pr("cccccccc", 80)]);
assert.equal(vt.find(r => r.pc === "cccccccc").unconfirmed, true, "an 80 fps outlier among 30s was counted");
assert.equal(vt.find(r => r.pc === "aaaaaaaa").unconfirmed, false);
assert.equal(groups([pr("aaaaaaaa", 30), pr("bbbbbbbb", 31), pr("cccccccc", 80)])[0].fps, 30.5, "the outlier moved the board");
vt = vet([pr("aaaaaaaa", 30), pr("cccccccc", 80), pr("dddddddd", 78)]);
assert.equal(vt.find(r => r.pc === "cccccccc").unconfirmed, false, "a confirmed fast result stayed held");
// a faster processor is no outlier where the others were held back by theirs; where the card was the limit it still waits
{ const on = (pc, fps, cpu, c, g) => ({ ...pr(pc, fps), cpu, cpu_busy_ms: c, gpu_busy_ms: g }), last = l => vet(l).find(r => r.pc === "cccccccc").unconfirmed;
  assert.equal(last([on("aaaaaaaa", 30, "slow", 33, 15), on("bbbbbbbb", 31, "slow", 32, 15), on("cccccccc", 60, "fast", 16, 15)]), false, "a fast processor was held back");
  assert.equal(last([on("aaaaaaaa", 30, "slow", 15, 33), on("bbbbbbbb", 31, "slow", 15, 32), on("cccccccc", 60, "fast", 12, 16)]), true, "a card twice as fast as the same card was counted");
  assert.equal(last([on("aaaaaaaa", 30, "same", 33, 15), on("cccccccc", 60, "same", 16, 15)]), true, "the same processor twice as fast was counted"); }
assert.equal(vet([pr("aaaaaaaa", 30)])[0].unconfirmed, false, "the first PC with a setup must count");
assert.equal(vet([pr("aaaaaaaa", 30), pr("bbbbbbbb", 31)], ["bbbbbbbb"]).length, 1, "a hidden PC stayed");
// hide links need the secret
const kv = new Map(); const KV = { get: async k => kv.get(k) ?? null, put: async (k, val) => { kv.set(k, val); } };
const hideReq = q => worker.fetch(new Request("https://relay.test/hide?" + q), { REPORTS_KV: KV, ADMIN_KEY: "0123456789abcdef0123" });
assert.equal((await hideReq("pc=aaaaaaaa&key=wrong")).status, 403);
assert.equal((await worker.fetch(new Request("https://relay.test/hide?pc=aaaaaaaa&key="), { REPORTS_KV: KV })).status, 403, "no ADMIN_KEY must refuse");
assert.equal((await hideReq("pc=aaaaaaaa&key=0123456789abcdef0123")).status, 200);
assert.deepEqual(JSON.parse(kv.get("hidden-pcs")), ["aaaaaaaa"]);
console.log("tampering: all good");
// changes from the build's defaults (the board's *): checked, stored as JSON, part of the setup's key
import { checkChanges, changesOf } from "./results.js";
{
  const ch = [{ setting: "BEER_PRESENT_QUEUE", value: "0", why: "crashes when on (Beer bug)" }];
  const withCh = validateResult({ ...res, frame_hist: hist(24.27, 33.9, 1800), fps_median: 41.2, changes: ch }, scrub);
  assert.equal(typeof withCh, "object", withCh);
  assert.deepEqual(JSON.parse(withCh.changes), ch);
  assert.equal(validateResult({ ...res, frame_hist: hist(24.27, 33.9, 1800), fps_median: 41.2 }, scrub).changes ?? null, null, "a base run got changes");
  assert.equal(checkChanges([]), null);
  assert.equal(checkChanges(Array(61).fill(0).map((_, i) => ({ setting: "X_" + i, value: "1" }))), "bad changes");
  assert.equal(checkChanges(Array(60).fill(0).map((_, i) => ({ setting: "X_" + i, value: "1", why: "preset PS5 Pro V2" }))).length, 60);
  assert.equal(checkChanges([{ setting: "beer_x", value: "1" }]), "bad changes: setting");
  assert.equal(checkChanges([{ setting: "BEER_X", value: "<b>1</b>" }]), "bad changes: value");
  assert.equal(checkChanges([{ setting: "BEER_X", value: "1", why: "x".repeat(61) }]), "bad changes: why");
  assert.equal(checkChanges([{ setting: "BEER_X", value: "1" }, { setting: "BEER_X", value: "2" }]), "bad changes: a setting twice");
  assert.equal(checkChanges("BEER_X=1"), "bad changes");
  assert.deepEqual(checkChanges([{ setting: "B_Y", value: "2" }, { setting: "A_X", value: "1" }]).map(x => x.setting), ["A_X", "B_Y"], "not sorted");
  // (a changed setting can hold a folder of the person's: the board is public)
  const own = validateResult({ ...res, changes: [{ setting: "BEER_MOD", value: "C:\\Users\\Some Name\\mods\\a.lua", why: "asked by a@b.co" }] }, scrub);
  assert.deepEqual(JSON.parse(own.changes), [{ setting: "BEER_MOD", value: "(path)", why: "asked by (email)" }]);
  // a run with changes is a setup of its own (never mixed with base runs), whatever its note says
  const base = { ...rv, pc: "p1", received: "" }, edited = { ...rv, pc: "p2", received: "", changes: JSON.stringify(ch) };
  const other = { ...rv, pc: "p3", received: "", changes: JSON.stringify([{ ...ch[0], why: "another note" }]) };
  const g = groups([base, edited, other]);
  assert.equal(g.length, 2, "edited runs mixed with base runs, or a note split a setup");
  const e = g.find(x => x.changes.length); assert.equal(e.pcs, 2); assert.equal(e.changes[0].setting, "BEER_PRESENT_QUEUE");
  assert.deepEqual(g.find(x => !x.changes.length).changes, []);
  assert.deepEqual(changesOf({ changes: "not json" }), []);
  console.log("changes ok");
}

// anonymous stats
import { validateStats } from "./stats.js";
const st = { kind: "play", lab_id: "fedcba9876543210", lab_version: "2.0.12", build_name: "vodka", build_version: "0.8.1", gpu: "NVIDIA GeForce RTX 4070", vram_gb: 12, cpu: "AMD Ryzen 7 7800X3D", cpu_threads: 16, ram_gb: 32, driver: "32.0.15.6614", data: { seconds: 1820, end: "normal", "set VICTORY_FRAME_RATE": "60", "cause": "C:\\Users\\max\\x" } };
const sv = validateStats({ schema: 1, events: [st] }, scrub);
assert(Array.isArray(sv) && sv.length === 1, sv);
assert(!sv[0].data.includes("max"), "stat data not scrubbed: " + sv[0].data);
assert.equal(validateStats({ schema: 1, events: [{ ...st, kind: "x" }] }, scrub), "unknown kind");
assert.equal(validateStats({ schema: 1, events: [{ ...st, build_version: "0.7.1.3" }] }, scrub)[0].build_version, "0.7.1.3");
assert.equal(validateStats({ schema: 1, events: [st, { ...st, kind: "x" }, st] }, scrub).length, 2, "a bad event took the good ones with it");
assert.equal(sv[0].system, "windows"); assert.equal(validateStats({ schema: 1, events: [{ ...st, system: "linux" }] }, scrub)[0].system, "linux");
assert.equal(validateStats({ schema: 1, events: [{ ...st, system: "beos" }] }, scrub), "unknown system");
assert.equal(validateStats({ schema: 1, events: [{ ...st, data: { "a/b": 1 } }] }, scrub), "bad data key");
assert.equal(validateStats({ schema: 1, events: [{ ...st, data: { x: { y: 1 } } }] }, scrub), "bad x");
assert.equal(validateStats({ schema: 1, events: Array(51).fill(st) }, scrub), "1 to 50 events");
// (the row that is stored says the system too: without it the database files a Linux Lab's stats under Windows)
{ let sql = "", put; const sdb = { prepare: q => { if (!q.includes("INTO sent")) sql = q; return { bind: (...v) => q.includes("INTO sent") ? { first: async () => ({ n: 2 }) } : (put = v) }; }, batch: async () => {} };
  assert.equal((await post("/stats", { schema: 1, events: [{ ...st, system: "linux" }] }, { RESULTS_DB: sdb })).status, 200);
  assert.equal(put[sql.match(/\(([^)]*)\)/)[1].split(",").indexOf("system")], "linux", "the system of a stats event was not stored"); }
console.log("stats ok");

// ---------- the routes against a real database (Node's own SQLite, from Node 22.5: left out on an older one) ----------
import { network, SENT, BOARD_RUNS } from "./worker.js";
assert.equal(network("203.0.113.9"), "203.0.113.9");
assert.equal(network("2001:0db8:1:2:aaaa::1"), network("2001:db8:1:2:bbbb:1:2:3")); assert.notEqual(network("2001:db8:1:2::1"), network("2001:db8:1:3::1")); assert.equal(network("2001:db8::1"), "2001:db8:0:0");
const sqlite = await import("node:sqlite").catch(() => null);
if (!sqlite) console.log("database: left out (this Node has no SQLite)");
else {
  const d1 = new sqlite.DatabaseSync(":memory:"); d1.exec(readFileSync(new URL("./schema.sql", import.meta.url), "utf8"));
  let reads = 0;
  const DB = { prepare: q => { const s = d1.prepare(q), on = (...a) => ({ run: async () => s.run(...a), first: async () => s.get(...a) ?? null, all: async () => { reads++; return { results: s.all(...a) }; } }); return { ...on(), bind: on }; }, batch: async l => { for (const x of l) await x.run(); } };
  const env = { RESULTS_DB: DB, REPORTS_KV: KV, SALT: "s" }, count = t => d1.prepare("SELECT COUNT(*) n FROM " + t).get().n;
  const send = (path, o, ip = "203.0.113.9") => worker.fetch(new Request("https://relay.test" + path, { method: "POST", headers: { "CF-Connecting-IP": ip }, body: JSON.stringify(o) }), env);
  d1.exec("INSERT INTO sent VALUES ('2020-01-01', 'x', 'results', 9)");
  assert.equal((await send("/results", res)).status, 200); assert.equal((await send("/results", res)).status, 200); assert.equal(count("results"), 1, "a run sent twice was kept twice");
  assert.equal(count("sent"), 1, "yesterday's counts stay");
  assert.equal((await send("/results", { ...res, fps_average: 40.9 })).status, 200); assert.equal((await send("/results", { ...res, changes: [{ setting: "A_B", value: "1" }] })).status, 200); assert.equal(count("results"), 3, "another run was taken for the same one");
  // many at once, and from many addresses of one IPv6 connection: the limit holds
  const flood = await Promise.all([...Array(RESULTS_PER_DAY + 40)].map((_, i) => send("/results", { ...res, stutters: 100 + i }, "2001:db8:1:2::" + i.toString(16))));
  assert.equal(flood.filter(r => r.status === 200).length, RESULTS_PER_DAY, "a flood got through"); assert.equal(flood.filter(r => r.status === 429).length, 40);
  assert.equal((await send("/results", { ...res, stutters: 999 }, "2001:db8:1:3::1")).status, 200, "a neighbour was held too");
  for (const n of [...Array(8).fill(50), 50, 1]) await send("/stats", { schema: 1, events: Array(n).fill(st) }); assert.equal(count("stats"), 400);
  // the board is read from the database once, whatever is added to its address
  const kept = new Map(); globalThis.caches = { default: { match: async k => kept.get(k)?.clone(), put: async (k, r) => { kept.set(k, r); } } };
  const read = q => worker.fetch(new Request("https://relay.test/board" + q), env, { waitUntil() {} }); reads = 0;
  for (const q of ["", "?x=1", "?x=2", "?groups=2", "?systems=all", "?systems=all&x=3", "?systems=all&groups=1", "?groups=1&systems=all&x=4", "?systems=all&groups=1&locked=1", "?locked=1&groups=1&systems=all"]) assert.equal((await read(q)).status, 200); assert.equal(reads, 4, "another spelling of the address read the whole table again"); delete globalThis.caches;
  // a PC that sends far more than the others pushes nobody off the board
  { const many = d1.prepare("INSERT INTO results (received, pc, lab_version, test, width, height, dlss_mode, rr, build_name, build_version, gpu, cpu, fps_median, low_1, seconds) VALUES (?, ?, '4.0.0', 'camera-flight', 1, 1, 'quality', 0, 'Busy', '1', 'g', 'c', 30, 20, 60)");
    d1.exec("BEGIN"); many.run("2026-01-01", "quietpc0"); for (let i = 0; i < 25000; i++) many.run("2026-01-02", "busypc00"); d1.exec("COMMIT");
    const got = d1.prepare(BOARD_RUNS).all().filter(r => r.build_name === "Busy"); assert.equal(got.filter(r => r.pc === "quietpc0").length, 1, "a quiet PC fell off the board"); assert.equal(got.filter(r => r.pc === "busypc00").length, 40); d1.exec("DELETE FROM results WHERE build_name = 'Busy'"); }
  // a report's comment that failed is made the next time
  const really = globalThis.fetch; let fail = true, comments = 0;
  globalThis.fetch = async url => String(url).includes("/search/") ? Response.json({ total_count: 1, items: [{ number: 7 }] }) : fail ? new Response("no", { status: 502 }) : (comments++, Response.json({ number: 7 }));
  { const no = await send("/", ok); assert.equal(no.status, 503); assert.match((await no.json()).error, /GitHub/); } fail = false; assert.equal((await (await send("/", ok)).json()).action, "seen-again"); assert.equal((await (await send("/", ok)).json()).action, "known"); assert.equal(comments, 1);
  // an issue or a comment that is there is done, also when what is kept about it could not be written: tried again, the same PC was "another PC"
  { let made = 0; const full = { ...env, REPORTS_KV: { get: async () => null, put: async () => { throw new Error("no more writes today"); } } }, sendFull = o => worker.fetch(new Request("https://relay.test/", { method: "POST", headers: { "CF-Connecting-IP": "203.0.113.77" }, body: JSON.stringify(o) }), full);
    globalThis.fetch = async url => String(url).includes("/search/") ? Response.json({ total_count: made, items: made ? [{ number: 8 }] : [] }) : (made++, Response.json({ number: 8 }));
    for (const [o, did] of [[ok, "new"], [ok, "seen-again"], [u, "new"]]) { const r = await sendFull(o); assert.equal(r.status, 200, "a report that was filed is asked for again"); assert.equal((await r.json()).action, did); } }
  globalThis.fetch = really;
  // a database that has no `sent` table yet gets it at the first post; one that fails is said to
  assert(readFileSync(new URL("./schema.sql", import.meta.url), "utf8").includes(SENT + ";"), "the sent table is not schema.sql's");
  d1.exec("DROP TABLE sent"); assert.equal((await send("/results", { ...res, stutters: 777 })).status, 200, "a result was refused without the sent table"); assert.equal(count("sent"), 1);
  d1.exec("DROP TABLE results"); { const no = await send("/results", res); assert.equal(no.status, 503); assert.match((await no.json()).error, /database/); }
  console.log("database: all good");
}

// ---------- the leaderboard: its rules, the website and what the Lab reads ----------
await import("./test-board.mjs");
