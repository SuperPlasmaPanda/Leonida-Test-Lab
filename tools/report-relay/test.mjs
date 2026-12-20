// node test.mjs : checks the relay's pure parts (scrub, validate, title, body).
import { scrub, validate, title, body, PER_DAY, limitOf } from "./worker.js";
import assert from "node:assert/strict";

const s = scrub("E:\\Games\\GTA 6\\Leonida Test Lab\\Data\\My save\\7952987A\\settings.ini from C:\\Users\\max\\x.dll at 192.168.1.20 mac 00:1A:2B:3C:4D:5E max@example.com /Users/max/a S-1-5-21-1-2-3 build 2.14.16.0 driver 32.0.15.6614 at 05:08:26");
for (const bad of ["Games", "Leonida", "My save", "7952987A", "Users", "max", "192.168", "00:1A", "example.com", "S-1-5"]) assert(!s.includes(bad), `left ${bad}: ${s}`);
assert(s.includes("32.0.15.6614") && s.includes("05:08:26"), "a version or a time was taken for an address: " + s);

const ok = { schema: 1, kind: "settings", fingerprint: "0123456789abcdef", lab_id: "fedcba9876543210", lab_version: "2.0.8", check: "DLSS mode", build: "bandaid-0.0.4", build_name: "bandaid", build_version: "0.0.4", asked: "LARP_UPSCALER_SCALE=0.58", log_says: "mode quality", proof: ["render=1708x960 output=2560x1440 in E:\\Games\\x"] };
const v = validate(ok);
assert.equal(typeof v, "object", v);
assert(!v.proof[0].includes("Games"), "proof not scrubbed");
assert.equal(validate({ ...ok, kind: "x" }), "unknown kind");
assert.equal(validate({ ...ok, fingerprint: "zz" }), "bad fingerprint");
assert.equal(validate({ ...ok, proof: Array(6).fill("a") }), "bad proof");
assert.equal(validate({ ...ok, note: "x".repeat(2000) }), "bad note");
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
assert.equal(validate({ ...u, logs: Array(9).fill({ name: "a", text: "b" }) }), "bad logs");
assert.equal(validate({ ...u, message: "x".repeat(4001) }), "bad message");
// limits: automatic and the person's own counted apart; the person's own more generous
assert.equal(limitOf("settings"), "auto"); assert.equal(limitOf("crash"), "auto"); assert.equal(limitOf("user-bug"), "user"); assert.equal(limitOf("user-request"), "user");
assert(PER_DAY.user >= 30 && PER_DAY.auto >= 5, "limits");
// the card's work the Lab could not name
const cn = { ...ok, kind: "card-names", check: "card names: unnamed work", work: [{ name: "draws 2560x1440, 6 targets and depth", key: "draws the render size, 6 targets and depth", ms: 3.82, pass: "" }, { name: "compute after draws 1280x720, depth only", key: "draws 1/2 of the render size, depth only", ms: 0.63, pass: "Lighting" }] };
const cv = validate(cn);
assert.equal(typeof cv, "object", cv); assert.equal(cv.work.length, 2); assert.equal(limitOf("card-names"), "auto");
assert(body(cv).includes("| 3.82 | draws 2560x1440, 6 targets and depth | draws the render size, 6 targets and depth |  |"), body(cv));
assert.equal(validate({ ...cn, work: Array(61).fill(cn.work[0]) }), "bad work");
assert.equal(validate({ ...cn, work: [{ ...cn.work[0], ms: "x" }] }), "bad work");
assert.equal(validate(ok).work, undefined, "work kept on another kind");
console.log("relay: all ok");
