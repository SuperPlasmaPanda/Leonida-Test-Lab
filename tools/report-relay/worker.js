// Leonida Test Lab bug-report relay (a Cloudflare Worker).
// The Lab POSTs a scrubbed report (src/Ltl.Core/BugReport.cs); this checks its shape and size, scrubs it again, limits how often
// one address may send (only a salted hash of the address is kept, for a day), then on GitHub either adds a
// "seen again" comment to the open issue with the same fingerprint (once per PC) or opens a new issue labelled
// auto-report. A bug or request the person wrote (kinds user-bug, user-request: the Lab's bug button) is always an issue
// of its own, labelled user-bug or user-request, with their recent logs folded under it.
// The GitHub token is a Worker secret (GITHUB_TOKEN); nobody's PC holds it.

import { validateResult, scrubVersion, pcRows, SETUP, vet, forClient, wants, RESULTS_PER_DAY } from "./results.js";
import { board } from "./board.js";
import { validateStats, STATS_PER_DAY } from "./stats.js";

const MAX_BYTES = 64 * 1024, MAX_REPORT = 256 * 1024;   // (a report: 8 logs of 6000 letters, each up to 3 bytes or written as two)
const AUTO = ["settings", "crash", "lab-error"], USER = ["user-bug", "user-request"];
const KINDS = [...AUTO, ...USER];
// reports a day from one address, counted apart: automatic ones (the Lab itself sends at most 5) and the person's own
// (the bug button: no cap in the Lab, so only this generous one against abuse)
export const PER_DAY = { auto: 20, user: 30 };
export const limitOf = kind => USER.includes(kind) ? "user" : "auto";

// ---------------- pure parts (tested by test.mjs) ----------------
// The Lab's own rules, the same words in the same order (src/Ltl.Core/BugReport.cs Scrub): change both together.
// fixtures/scrub.json holds texts that both have to clean alike: test.mjs runs them through this one, the Lab's selftest through its own.
// TAIL: a file name with spaces at the end of a path. PAIR: a pair of brackets in a folder's name. IN, WORD: what a path goes on with.
// COMMA: a comma and a space inside a folder's name, before one or two words with a capital and more of the path. END: a file name's end after brackets.
const TAIL = String.raw`(?:(?<!\.[A-Za-z0-9]{0,8})(?:[ ](?:[^\s"'<>|,;:=\\/]|'(?=\w))+){0,5}?[ ](?:[^\s"'<>|,;:=\\/]|'(?=\w))*\.[A-Za-z][A-Za-z0-9]{0,7}(?!\w))?`;
const PAIR = String.raw`[(\[][^\s"'<>|,;:()\[\]\\/]*(?:[ ][^\s"'<>|,;:()\[\]\\/]+)*[)\]]`;
const COMMA = String.raw`(?<!\.[A-Za-z0-9]{1,8}),[ ](?=[A-ZÀ-Þ][^\s"'<>|,;:=()\[\]\\/]*(?:[ ][A-ZÀ-Þ][^\s"'<>|,;:=()\[\]\\/]*)?[\\/])`;
const END = String.raw`\.[A-Za-z][A-Za-z0-9]{0,7}(?!\w)`;
const IN = String.raw`(?:[^\s"'<>|,;:()\[\]]|'(?=\w)|,(?=\w[^\s"'<>|,;:]*[\\/])|${PAIR}(?=[^"'<>|,;:\r\n]*[\\/]|${END})|${COMMA})`;
const WORD = String.raw`(?:[^\s"'<>|,;()\[\]\\/:=]|'(?=\w)|${PAIR}|${COMMA})`;
// REST: after a path that ended with no file extension, the words with a capital that go on with its last folder's name ("D:\\Games\\Jane Doe").
const REST = String.raw`(?:(?<!\.[A-Za-z0-9]{0,8})(?:[ ][A-ZÀ-Þ][^\s"'<>|,;:=()\[\]\\/]*(?=[\s"',;)]|$))+)?`;
// WHOLE: a path that is all there is between two quotes, or after KEY= to the end of its line: every word of it, with a capital or without.
const whole = start => [
  rule(String.raw`(?<=")${start}(?![^"\r\n]*[ ]-)[^"\r\n:;|<>=*?]*?(?=\\?")|(?<=(?<!\w)')${start}(?![^"\r\n]*[ ]-)[^"\r\n:;|<>=*?]*?(?='(?!\w))`),
  rule(String.raw`(?<=^[ \t]*[\w.-]+[ \t]*=[ \t]*)${start}[^"\r\n:;|<>=*?]*?(?=[ \t]*(?:[\r\n;|]|$)|[ \t]{2})`, "gm"),
];
const WIN = String.raw`(?:[A-Za-z]:|\\[^\\\s"']+)[\\/]`, UNIX = String.raw`(?:/(?!/)${WORD}+|~|\$\{?HOME\}?)/`;
// JavaScript's \w and \b know English letters only, the Lab's know all: without this "jürgen@site.com" left "jü" and D'Élan's folders stayed.
const LETTERS = String.raw`\p{L}\p{Mn}\p{Nd}\p{Pc}`;
function rule(text, flags = "g") {
  let inside = false;
  const all = text.replace(/\\[^]|[[\]]/g, m => {
    if (m === "[") inside = true; else if (m === "]") inside = false;
    else if (m === "\\w") return inside ? LETTERS : `[${LETTERS}]`;
    else if (m === "\\b") return `(?:(?<=[${LETTERS}])(?![${LETTERS}])|(?<![${LETTERS}])(?=[${LETTERS}]))`;
    return m;
  });
  return new RegExp(all, flags + "u");
}
const RULES = [
  [rule(String.raw`(?<=://)[^\s/@"'<>]+@`), "<user>@"],
  [rule(String.raw`((?:authorization|cookie)\\?["']?\s*[:=]\s*\\?["']?)[^\r\n"\\]+|((?:password|passwd|passphrase|token|secret|api[_-]?key)\\?["']?\s*[:=]\s*\\?["']?|\bbearer\s+(?=\S{12})|[?&](?:[\w-]*(?:sig|signature|credential|auth|key)|hm)=)[^\s"'\\,;&]+`, "gi"), "$1$2<secret>"],
  [rule(String.raw`\b(?:gh[pousr]_\w{20,}|github_pat_\w{20,}|eyJ[\w-]{10,}\.[\w-]+(?:\.[\w-]+)?)`), "<secret>"],
  [rule(String.raw`\b7656119\d{10}\b|\bSTEAM_[0-5]:[01]:\d+\b|\[U:1:\d+\]|\b253[35]\d{12}\b`), "<id>"],
  [rule(String.raw`\\{2,4}[?.]\\{1,2}(?=[A-Za-z]:)`), ""],   // (\\?\C:\a is C:\a: its start was taken for a network path, and the rest stayed)
  ...[...whole(WIN), ...whole(UNIX)].map(r => [r, "<path>"]),
  [rule(String.raw`(?:(?:(?<![A-Za-z0-9])|(?<=\\[nrt]))[A-Za-z]:|\\\\[^\\\s"']+)[\\/]${IN}*(?:(?:[ ]${WORD}+)+[\\/]${IN}*)*${TAIL}${REST}`), "<path>"],
  // (Linux: whatever disk or folder a path starts at. The Lab asks this on Linux only; here it is not known which system a text is from)
  [rule(String.raw`(?:(?<![\w/.<>~}-])|(?<=file://)|(?<![\w/])(?:~|\$\{?HOME\}?))/(?!/)${WORD}+/${IN}*(?:(?:[ ]${WORD}+)+/${IN}*)*${TAIL}${REST}`), "<path>"],
  [rule(String.raw`\bcore\._[^\s"'/]+`), "<path>"],   // (a dump kept by apport is named after its program's whole path)
  [rule(String.raw`/(?:Users|home)/[^\s"'/]+[^\s"']*`), "<path>"],
  // (names after the paths: a name goes to the line's end, and took the C: of a path with it, whose rest then stayed)
  [rule(String.raw`((?:gamertag|player[ _]?name|user[ _]?name|xuid)\\?["']?\s*[:=]\s*\\?["']?)[^\s\\"',;}\]][^\r\n\\"',;}\]]*?(?=\s+\w+=|\s*(?:[\r\n\\"',;}\]]|$))`, "gi"), "$1<name>"],
  // (as a game's log says it in words: signed in as Max Power99, Xbox profile: Max Power99)
  [rule(String.raw`\b((?:(?:signed in|logged in) (?:as|user)|(?<!not )signed in(?=[ \t]*[:=])|(?:xbox profile|gamertag)(?=[ \t]*[:=]|[ \t]+["']))[ \t]*[:=]?[ \t]*["']?)(?!is\b|not\b|was\b|set\b|from\b|error\b|failed\b|offline\b|(?:yes|no|true|false|\d)(?=\s*(?:[\r\n,;)\]]|$))|<)[^\s\\"',;:=}\]][^\r\n\\"',;}\]]*?(?=\s+\w+=|\s*(?:[\r\n\\"',;}\]]|$))`, "gi"), "$1<name>"],
  [rule(String.raw`\b((?:signed in (?:as|user)|logged in as|xbox profile|gamertag)[ \t]*[:=]?[ \t]+["']?)(?!is\b|not\b|was\b|set\b|from\b|error\b|failed\b|offline\b|loaded\b|loading\b|found\b|changed\b|<)[^\s"',;:=][^\s"',;]*`, "gi"), "$1<name>"],
  [rule(String.raw`\b[\w.+-]+@[\w-]+(\.[\w-]+)+\b`), "<email>"],
  [rule(String.raw`\b(?:[0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}\b`), "<mac>"],
  [rule(String.raw`(?<![\w:])(?:(?:[0-9a-fA-F]{1,4}:){1,6}:|::)(?:[0-9a-fA-F]{1,4}:){0,5}(?:\d{1,3}\.){3}\d{1,3}(?![\w.])`), "<ip>"],
  [rule(String.raw`(?<![\w:])(?:[0-9a-fA-F]{1,4}:){3,7}[0-9a-fA-F]{1,4}(?![\w:])`), "<ip>"],
  [rule(String.raw`(?<![\w:])(?:[0-9a-fA-F]{1,4}:){1,6}(?::[0-9a-fA-F]{1,4}){1,6}(?![\w:])`), "<ip>"],
  [rule(String.raw`(?<![\w:])::(?:[0-9a-fA-F]{1,4}:){0,6}[0-9a-fA-F]{1,4}(?![\w:])`), "<ip>"],
  [rule(String.raw`(?<![\w:])(?:[0-9a-fA-F]{1,4}:){1,7}:(?![\w:])`), "<ip>"],
  [rule(String.raw`(?<![\w.])(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)(?![\w.])`), "<ip>"],
  [rule(String.raw`\bS-1-\d+(-\d+){2,}\b`), "<sid>"],
];
export function scrub(s) {
  if (typeof s !== "string") return s;
  for (const [from, to] of RULES) s = s.replace(from, to);
  return s;
}

// The report as the Lab sends it, or an error string. Only the known fields are kept.
export function validate(r) {
  if (!r || typeof r !== "object" || Array.isArray(r)) return "not a JSON object";
  if (r.schema !== 1) return "unknown schema";
  if (!KINDS.includes(r.kind)) return "unknown kind";
  if (!/^[0-9a-f]{16}$/.test(r.fingerprint || "")) return "bad fingerprint";
  if (!/^[0-9a-f]{16}$/.test(r.lab_id || "")) return "bad lab_id";
  if (!/^\d{1,4}\.\d{1,4}\.\d{1,4}$/.test(r.lab_version || "")) return "bad lab_version";
  // (a text that is too long is cut, never refused: the Lab tries a refused report again and again, and those behind it wait)
  const str = (k, max) => (r[k] == null ? "" : typeof r[k] === "string" ? (k === "build_version" ? scrubVersion(r[k].trim(), scrub) : scrub(r[k].trim())).slice(0, max) : null);
  const out = { schema: 1, kind: r.kind, fingerprint: r.fingerprint, lab_id: r.lab_id, lab_version: r.lab_version };
  for (const [k, max] of [["created", 40], ["build", 120], ["build_name", 120], ["build_version", 60], ["build_fingerprint", 16], ["check", 200], ["asked", 1000], ["log_says", 1000], ["gpu", 200], ["driver", 60], ["windows", 200], ["cpu", 200], ["ram", 40], ["self_test", 500], ["note", 1000]]) {
    const v = str(k, max); if (v === null) return "bad " + k; out[k] = v;
  }
  if (!out.check) return "no check";
  if (USER.includes(r.kind)) {
    const t = str("title", 120), m = str("message", 4000);
    if (t === null) return "bad title"; if (m === null) return "bad message";
    if (!t) return "no title"; if (!m) return "no message";
    out.title = t; out.message = m;
  }
  const logs = r.logs == null ? [] : r.logs;
  if (!Array.isArray(logs) || logs.length > 12 || logs.some(l => !l || typeof l.name !== "string" || typeof l.text !== "string")) return "bad logs";
  out.logs = logs.map(l => ({ name: scrub(l.name).slice(0, 80), text: scrub(l.text).slice(-LOG_MAX) }));
  const proof = r.proof == null ? [] : r.proof;
  if (!Array.isArray(proof) || proof.length > 5 || proof.some(p => typeof p !== "string")) return "bad proof";
  out.proof = proof.map(p => scrub(p).slice(0, 400));
  return out;
}

export function title(r) {
  const t = USER.includes(r.kind) ? `[${r.kind === "user-bug" ? "bug" : "request"}] ${r.title}` : `[auto] ${r.build ? r.build : "Lab " + r.lab_version}: ${r.check}`;
  return t.replace(/\s+/g, " ").slice(0, 200).toWellFormed();
}

// (text from a PC: no @name that would notify someone on GitHub, no fence that would end the code block)
const quiet = s => String(s || "").replace(/[\u0000-\u0008\u000b\u000c\u000e-\u001f]/g, "").replace(/@(?=[\w-])/g, "@\u200b").replace(/`{3,}/g, "``");
// (outside a code block GitHub takes <path> for a tag and shows nothing, and &#64;name for @name, which notifies them)
const words = s => quiet(s).replace(/&/g, "&amp;").replace(/</g, "&lt;");
// (nor is it anything but text there: no picture, no link under other words, and "crash #3" says nothing to issue 3)
const plain = s => words(s).replace(/\[/g, "\\[").replace(/#(?=\d)/g, "#\u200b");
const cell = s => plain(s).replace(/\|/g, "/").replace(/\r\n?|\n/g, " ");
const LOG_MAX = 20000, BODY_MAX = 65000;   // (GitHub takes 65536 letters)
const lastOf = (s, n) => n > 0 ? s.slice(-n) : "";
const pcFacts = r => [
  `| PC | ${cell(r.gpu)}, driver ${cell(r.driver)}, ${cell(r.windows)} |`,
  ...(r.cpu || r.ram ? [`| Processor and memory | ${[r.cpu, r.ram].filter(Boolean).map(cell).join(", ")} |`] : []),
];
const folded = (r, keep) => (r.logs || []).flatMap(l => [`<details><summary>${words(l.name).replace(/\s+/g, " ")}</summary>`, "", "```", lastOf(quiet(l.text), keep), "```", "</details>", ""]);
const userBody = (r, keep) => [
  `${r.kind === "user-bug" ? "A bug" : "A request"} sent from the Leonida Test Lab's bug button.`, "",
  ...plain(r.message).split(/\r\n?|\n/).map(l => "> " + l), "",
  "| | |", "|---|---|",
  ...(r.build ? [`| Build | ${cell(r.build_name)} ${cell(r.build_version)}${r.build_fingerprint ? ` (files ${cell(r.build_fingerprint)})` : ""} |`] : []),
  `| Lab | ${cell(r.lab_version)} (self-test: ${cell(r.self_test)}) |`,
  ...pcFacts(r), "",
  ...folded(r, keep),
  `fingerprint: ${r.fingerprint}`,
  ].join("\n");
const autoBody = (r, keep) => [
  `Automatic ${r.kind} report from the Leonida Test Lab.`, "",
  "| | |", "|---|---|",
  `| Check | ${cell(r.check)} |`, `| Asked | ${cell(r.asked)} |`, `| The log says | ${cell(r.log_says)} |`,
  `| Build | ${cell(r.build_name)} ${cell(r.build_version)}${r.build_fingerprint ? ` (files ${cell(r.build_fingerprint)})` : ""} |`,
  `| Lab | ${cell(r.lab_version)} (self-test: ${cell(r.self_test)}) |`,
  ...pcFacts(r),
  ...(r.note ? [`| Note | ${cell(r.note)} |`] : []), "",
  "Log lines:", "```", ...r.proof.map(quiet), "```", "",
  ...folded(r, keep),
  `fingerprint: ${r.fingerprint}`,
  ].join("\n");

// (toWellFormed: a cut can go through the middle of an emoji, and half of one is no text to GitHub)
export function body(r) { return bodyOf(r).toWellFormed(); }
function bodyOf(r) {
  const make = USER.includes(r.kind) ? userBody : autoBody, whole = make(r, LOG_MAX); if (whole.length <= BODY_MAX) return whole;
  // (too long: the longest logs give way first, each keeps its newest part. fits: letters a log may keep, over: one too many)
  let fits = 0, over = LOG_MAX;
  while (over - fits > 1) { const n = (fits + over) >> 1; if (make(r, n).length <= BODY_MAX) fits = n; else over = n; }
  return make(r, fits);
}

async function sha(s) {
  const d = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(s));
  return [...new Uint8Array(d)].map(b => b.toString(16).padStart(2, "0")).join("").slice(0, 16);
}

// ---------------- how much one address may send a day ----------------
// Counted in the database, one row per address, day and kind: KV hands out counts up to a minute old and takes one write a second
// for a name, so many posts at once all passed, and a Lab sending a few saved results in a row got an error. Only a salted hash of
// the address and the day is kept, until the next day. An IPv6 connection owns a whole /64, so that is its address here.
export function network(ip) {
  if (!ip.includes(":")) return ip;
  const [a, b] = ip.toLowerCase().split("::").map(x => x ? x.split(":") : []);
  const all = b ? [...a, ...Array(Math.max(0, 8 - a.length - b.length)).fill("0"), ...b] : a;
  return all.slice(0, 4).map(x => x.replace(/^0+(?=.)/, "")).join(":");
}
// (the table as schema.sql makes it. It is newer than the others: where it is missing it is made here, or every report, result and stats batch would fail)
export const SENT = "CREATE TABLE IF NOT EXISTS sent (day TEXT NOT NULL, who TEXT NOT NULL, what TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, who, what))";
async function tooMany(req, env, what, add, max) {
  if (!env.RESULTS_DB) return false;
  const day = new Date().toISOString().slice(0, 10);
  const who = await sha((env.SALT || "ltl") + "|" + network(req.headers.get("CF-Connecting-IP") || "") + "|" + day);
  const count = async () => env.RESULTS_DB.prepare("INSERT INTO sent (day, who, what, n) VALUES (?, ?, ?, ?) ON CONFLICT (day, who, what) DO UPDATE SET n = n + excluded.n WHERE n + excluded.n <= ? RETURNING n").bind(day, who, what, add, max).first();
  const row = await count().catch(async e => { if (!/no such table/i.test(e)) throw e; await env.RESULTS_DB.prepare(SENT).run(); return count(); });
  if (row && row.n === add) await env.RESULTS_DB.prepare("DELETE FROM sent WHERE day < ?").bind(day).run();
  return !row;
}

// ---------------- GitHub ----------------
async function gh(env, path, init = {}) {
  const res = await fetch("https://api.github.com" + path, {
    ...init,
    headers: { "Authorization": "Bearer " + env.GITHUB_TOKEN, "Accept": "application/vnd.github+json", "User-Agent": "ltl-report-relay", "X-GitHub-Api-Version": "2022-11-28", ...(init.body ? { "Content-Type": "application/json" } : {}) },
  });
  if (!res.ok) throw new Error(`GitHub ${res.status} on ${path}: ${(await res.text()).slice(0, 200)}`);
  return res.json();
}

const json = (o, status = 200, extra = {}) => new Response(JSON.stringify(o), { status, headers: { "Content-Type": "application/json", ...extra } });
const OPEN = { "Access-Control-Allow-Origin": "*" };   // (the board is public: the website reads it from another address)

// ---------------- community results (results.js) ----------------
// POST /results: one shared run. Same size and per-address limits as reports, its own day count.
async function postResult(req, env) {
  if (!env.RESULTS_DB) return json({ ok: false, error: "results are not set up" }, 503);
  const text = await req.text();
  if (text.length > 64 * 1024) return json({ ok: false, error: "too big" }, 413);
  let r; try { r = JSON.parse(text); } catch { return json({ ok: false, error: "not JSON" }, 400); }
  const v = validateResult(r, scrub); if (typeof v === "string") return json({ ok: false, error: v }, 400);
  if (await tooMany(req, env, "results", 1, RESULTS_PER_DAY)) return json({ ok: false, error: "too many results today" }, 429);
  const row = { received: new Date().toISOString(), pc: await sha("pc|" + (env.SALT || "ltl") + "|" + r.lab_id), ...v };
  const cols = Object.keys(row);
  // (the same run once more is kept once: a Lab that lost the answer on the way sends its result again)
  const same = cols.filter(k => k !== "received");
  await env.RESULTS_DB.prepare(`INSERT INTO results (${cols.join(",")}) SELECT ${cols.map(() => "?").join(",")} WHERE NOT EXISTS (SELECT 1 FROM results WHERE ${same.map(k => k + " IS ?").join(" AND ")})`).bind(...cols.map(k => row[k]), ...same.map(k => row[k])).run();
  return json({ ok: true });
}

// POST /stats: a batch of anonymous events (stats.js) into the stats table. Counted per address per day like results.
async function postStats(req, env) {
  if (!env.RESULTS_DB) return json({ ok: false, error: "stats are not set up" }, 503);
  const text = await req.text();
  if (text.length > MAX_BYTES) return json({ ok: false, error: "too big" }, 413);
  let b; try { b = JSON.parse(text); } catch { return json({ ok: false, error: "not JSON" }, 400); }
  const v = validateStats(b, scrub); if (typeof v === "string") return json({ ok: false, error: v }, 400);
  if (await tooMany(req, env, "stats", v.length, STATS_PER_DAY)) return json({ ok: false, error: "too many stats today" }, 429);
  const received = new Date().toISOString(), cols = ["received", "pc", "kind", "lab_version", "build_name", "build_version", "gpu", "gpu_maker", "vram_gb", "driver", "cpu", "cpu_threads", "ram_gb", "system", "data"];
  const stmt = env.RESULTS_DB.prepare(`INSERT INTO stats (${cols.join(",")}) VALUES (${cols.map(() => "?").join(",")})`);
  const rows = [];
  for (const e of v) { const row = { received, pc: await sha("pc|" + (env.SALT || "ltl") + "|" + e.lab_id), ...e }; rows.push(stmt.bind(...cols.map(k => row[k]))); }
  await env.RESULTS_DB.batch(rows);
  return json({ ok: true, stored: v.length });
}

// The runs the board is made of: each PC's newest 40 of each setup (results.js pcRuns takes its newest 20, and tells a few more
// setups apart than this does), so that one busy PC or an old build's thousands push nobody off it.
export const BOARD_RUNS = `SELECT * FROM results WHERE id IN (SELECT id FROM (SELECT id, ROW_NUMBER() OVER (
  PARTITION BY pc, ${SETUP.join(", ")}, changes, timing, CASE WHEN test = 'deck-spin' THEN ROUND(seconds + 0.1) END ORDER BY id DESC) AS nth FROM results) WHERE nth <= 40) ORDER BY id DESC LIMIT 50000`;

// GET /board: those runs, cached 5 minutes. With ?groups=1 the leaderboard ready to show (board.js); without it one
// row per PC and setup (results.js pcRows), which a Lab up to 3.0.2 and a website of its time average themselves.
async function getBoard(req, env, ctx) {
  if (!env.RESULTS_DB) return json({ ok: false, error: "results are not set up" }, 503, OPEN);
  const cache = typeof caches !== "undefined" ? caches.default : null;
  // (kept under one of its eight names, whatever else the address says: each other spelling read the whole table again)
  const { origin, searchParams: q } = new URL(req.url), groups = q.get("groups") === "1";
  const said = [q.get("systems") === "all" && "systems=all", groups && "groups=1", q.get("locked") === "1" && "locked=1"].filter(Boolean).join("&"), name = origin + "/board" + (said && "?" + said);
  const hit = cache && await cache.match(name); if (hit) return hit;
  const { results } = await env.RESULTS_DB.prepare(BOARD_RUNS).all();
  const hidden = env.REPORTS_KV ? JSON.parse(await env.REPORTS_KV.get("hidden-pcs") || "[]") : [];
  const rows = groups ? board(results || [], hidden, wants(req.url)) : { rows: forClient(vet(pcRows(results || []), hidden), req.url) };
  const res = json({ ok: true, made: new Date().toISOString(), ...rows }, 200, { ...OPEN, "Cache-Control": "public, max-age=300" });
  if (cache && ctx) ctx.waitUntil(cache.put(name, res.clone()));
  return res;
}

// GET /hide?pc=<8-letter code from the board>&key=<ADMIN_KEY> (or /unhide): the owner's private link to take one PC off the board.
// ADMIN_KEY is a Worker secret; without it these links do nothing.
async function hide(req, env, on) {
  const u = new URL(req.url), pc = u.searchParams.get("pc") || "", key = u.searchParams.get("key") || "";
  if (!env.ADMIN_KEY || key.length < 16 || await sha(key) !== await sha(env.ADMIN_KEY)) return json({ ok: false, error: "not allowed" }, 403);
  if (!/^[0-9a-f]{8}$/.test(pc) || !env.REPORTS_KV) return json({ ok: false, error: "bad pc" }, 400);
  const list = new Set(JSON.parse(await env.REPORTS_KV.get("hidden-pcs") || "[]"));
  if (on) list.add(pc); else list.delete(pc);
  await env.REPORTS_KV.put("hidden-pcs", JSON.stringify([...list]));
  return json({ ok: true, hidden: [...list], note: "The board shows this within 5 minutes." }, 200, { "Cache-Control": "no-store" });
}

export default {
  // (the database or GitHub can fail: the Lab is told so, keeps what it sent and tries again later)
  async fetch(req, env, ctx) {
    try { return await answer(req, env, ctx); }
    catch (e) { console.error(e); return json({ ok: false, error: `not taken now, ${/^GitHub /.test(e?.message) ? "GitHub" : "the relay's database"} did not answer as it should: it is tried again later` }, 503, OPEN); }
  },
};

async function answer(req, env, ctx) {
  const path = new URL(req.url).pathname.replace(/\/+$/, "");
  if (path === "/hide" || path === "/unhide") return req.method === "GET" ? hide(req, env, path === "/hide") : json({ ok: false, error: "GET" }, 405);
  if (path === "/board") return req.method === "GET" ? getBoard(req, env, ctx) : json({ ok: false, error: "GET the board" }, 405, OPEN);
  if (path === "/stats") return req.method === "POST" ? postStats(req, env) : json({ ok: false, error: "POST stats" }, 405);
  if (path === "/results") return req.method === "POST" ? postResult(req, env) : json({ ok: false, error: "POST a result" }, 405);
  if (req.method !== "POST") return json({ ok: false, error: "POST a report" }, 405);
  const len = Number(req.headers.get("Content-Length") || 0);
  if (len > MAX_REPORT) return json({ ok: false, error: "too big" }, 413);
  const text = await req.text();
  if (text.length > MAX_REPORT) return json({ ok: false, error: "too big" }, 413);
  let r; try { r = JSON.parse(text); } catch { return json({ ok: false, error: "not JSON" }, 400); }
  const v = validate(r); if (typeof v === "string") return json({ ok: false, error: v }, 400);

  const lim = limitOf(v.kind);
  if (await tooMany(req, env, lim, 1, PER_DAY[lim])) return json({ ok: false, error: "too many reports today" }, 429);

  const repo = env.REPO || "SuperPlasmaPanda/Leonida-Test-Lab";
  // (kept after the issue or the comment is there: an error here must not make the Lab send it once more, which would say "seen on another PC" of the same one)
  const keep = async (name, value, how) => { if (env.REPORTS_KV) try { await env.REPORTS_KV.put(name, value, how); } catch (e) { console.error(e); } };
  if (USER.includes(v.kind)) {   // (the person's own: always an issue of its own, but one only: a Lab that lost the answer on the way sends it again)
    const kept = "user:" + v.fingerprint, before = env.REPORTS_KV && Number(await env.REPORTS_KV.get(kept)); if (before) return json({ ok: true, action: "known", issue: before });
    const made = await gh(env, `/repos/${repo}/issues`, { method: "POST", body: JSON.stringify({ title: title(v), body: body(v), labels: ["auto-report", v.kind] }) });
    await keep(kept, String(made.number), { expirationTtl: 30 * 86400 });
    return json({ ok: true, action: "new", issue: made.number });
  }
  const q = encodeURIComponent(`repo:${repo} is:issue is:open label:auto-report "${v.fingerprint}" in:body`);
  const found = await gh(env, `/search/issues?q=${q}&per_page=1`);
  const pc = await sha("pc|" + v.lab_id);
  if (found.total_count > 0) {
    const issue = found.items[0];
    // distinct PCs per fingerprint: hashed Lab ids in KV (a comment only when a new PC sees it)
    let pcs = [];
    if (env.REPORTS_KV) { pcs = JSON.parse(await env.REPORTS_KV.get("pcs:" + v.fingerprint) || "[]"); }
    if (pcs.includes(pc)) return json({ ok: true, action: "known", issue: issue.number });
    pcs.push(pc);
    await gh(env, `/repos/${repo}/issues/${issue.number}/comments`, { method: "POST", body: JSON.stringify({ body: `Seen again on another PC (${Math.max(pcs.length, 2)} PCs so far): Lab ${cell(v.lab_version)}, ${cell(v.gpu)}, driver ${cell(v.driver)}, ${cell(v.windows)}${[v.cpu, v.ram].filter(Boolean).map(t => ", " + cell(t)).join("")}.` + (v.note ? `\n\nNote: ${cell(v.note)}` : "") }) });
    await keep("pcs:" + v.fingerprint, JSON.stringify(pcs.slice(-1000)));   // (after the comment: one that failed is tried again)
    return json({ ok: true, action: "seen-again", issue: issue.number, pcs: pcs.length });
  }
  const made = await gh(env, `/repos/${repo}/issues`, { method: "POST", body: JSON.stringify({ title: title(v), body: body(v), labels: ["auto-report", "kind-" + v.kind] }) });
  await keep("pcs:" + v.fingerprint, JSON.stringify([pc]));
  return json({ ok: true, action: "new", issue: made.number });
}
