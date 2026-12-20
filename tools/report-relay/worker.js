// Leonida Test Lab bug-report relay (a Cloudflare Worker).
// The Lab POSTs a scrubbed report (src/BugReport.cs); this checks its shape and size, scrubs it again, limits how often
// one address may send (only a salted hash of the address is kept, for a day), then on GitHub either adds a
// "seen again" comment to the open issue with the same fingerprint (once per PC) or opens a new issue labelled
// auto-report. A bug or request the person wrote (kinds user-bug, user-request: the Lab's bug button) is always an issue
// of its own, labelled user-bug or user-request, with their recent logs folded under it.
// The GitHub token is a Worker secret (GITHUB_TOKEN); nobody's PC holds it.

const MAX_BYTES = 64 * 1024;
const AUTO = ["settings", "crash", "lab-error", "card-names"], USER = ["user-bug", "user-request"];
const KINDS = [...AUTO, ...USER];
// reports a day from one address, counted apart: automatic ones (the Lab itself sends at most 5) and the person's own
// (the bug button: no cap in the Lab, so only this generous one against abuse)
export const PER_DAY = { auto: 20, user: 30 };
export const limitOf = kind => USER.includes(kind) ? "user" : "auto";

// ---------------- pure parts (tested by test.mjs) ----------------
export function scrub(s) {
  if (typeof s !== "string") return s;
  return s
    .replace(/(?:\b[A-Za-z]:|\\\\[^\\\s"']+)[\\/][^\s"'<>|,;:()\[\]]*(?:(?:[ ][^\s"'<>|,;()\[\]\\/:=]+)+[\\/][^\s"'<>|,;:()\[\]]*)*/g, "<path>")
    .replace(/\/(?:Users|home)\/[^\s"'/]+[^\s"']*/g, "<path>")
    .replace(/\b[\w.+-]+@[\w-]+(\.[\w-]+)+\b/g, "<email>")
    .replace(/\b(?:[0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}\b/g, "<mac>")
    .replace(/(?<![\w:])(?:[0-9a-fA-F]{1,4}:){3,7}[0-9a-fA-F]{1,4}(?![\w:])/g, "<ip>")
    .replace(/(?<![\w.])(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)(?![\w.])/g, "<ip>")
    .replace(/\bS-1-\d+(-\d+){2,}\b/g, "<sid>");
}

// The report as the Lab sends it, or an error string. Only the known fields are kept.
export function validate(r) {
  if (!r || typeof r !== "object" || Array.isArray(r)) return "not a JSON object";
  if (r.schema !== 1) return "unknown schema";
  if (!KINDS.includes(r.kind)) return "unknown kind";
  if (!/^[0-9a-f]{16}$/.test(r.fingerprint || "")) return "bad fingerprint";
  if (!/^[0-9a-f]{16}$/.test(r.lab_id || "")) return "bad lab_id";
  if (!/^\d+\.\d+\.\d+$/.test(r.lab_version || "")) return "bad lab_version";
  const str = (k, max) => (r[k] == null ? "" : typeof r[k] === "string" && r[k].length <= max ? r[k] : null);
  const out = { schema: 1, kind: r.kind, fingerprint: r.fingerprint, lab_id: r.lab_id, lab_version: r.lab_version };
  for (const [k, max] of [["created", 40], ["build", 120], ["build_name", 120], ["build_version", 60], ["build_fingerprint", 16], ["check", 200], ["asked", 1000], ["log_says", 1000], ["gpu", 200], ["driver", 60], ["windows", 200], ["self_test", 500], ["note", 1000]]) {
    const v = str(k, max); if (v === null) return "bad " + k; out[k] = scrub(v);
  }
  if (!out.check) return "no check";
  if (USER.includes(r.kind)) {
    const t = str("title", 120), m = str("message", 4000);
    if (t === null) return "bad title"; if (m === null) return "bad message";
    if (!t.trim()) return "no title"; if (!m.trim()) return "no message";
    out.title = scrub(t.trim()); out.message = scrub(m);
    const logs = r.logs == null ? [] : r.logs;
    if (!Array.isArray(logs) || logs.length > 8 || logs.some(l => !l || typeof l.name !== "string" || l.name.length > 80 || typeof l.text !== "string" || l.text.length > 7000)) return "bad logs";
    out.logs = logs.map(l => ({ name: scrub(l.name), text: scrub(l.text) }));
  }
  const proof = r.proof == null ? [] : r.proof;
  if (!Array.isArray(proof) || proof.length > 5 || proof.some(p => typeof p !== "string" || p.length > 400)) return "bad proof";
  out.proof = proof.map(scrub);
  if (r.kind === "card-names") {   // (the card's work the Lab could not name: what it drew into and how long it took)
    const work = r.work == null ? [] : r.work;
    if (!Array.isArray(work) || work.length > 60 || work.some(w => !w || typeof w.name !== "string" || w.name.length > 120 || typeof w.key !== "string" || w.key.length > 120
      || typeof w.ms !== "number" || !(w.ms >= 0 && w.ms < 1000) || (w.pass != null && (typeof w.pass !== "string" || w.pass.length > 80)))) return "bad work";
    out.work = work.map(w => ({ name: scrub(w.name), key: scrub(w.key), ms: w.ms, pass: scrub(w.pass || "") }));
  }
  return out;
}

export function title(r) {
  if (USER.includes(r.kind)) return `[${r.kind === "user-bug" ? "bug" : "request"}] ${r.title}`.slice(0, 200);
  const who = r.build ? r.build : "Lab " + r.lab_version;
  return `[auto] ${who}: ${r.check}`.slice(0, 200);
}

// (text from a PC: no @name that would notify someone on GitHub, no fence that would end the code block)
const quiet = s => String(s || "").replace(/@(?=[\w-])/g, "@\u200b").replace(/`{3,}/g, "``");
const cell = s => quiet(s).replace(/\|/g, "/").replace(/\r?\n/g, " ");
export function body(r) {
  if (USER.includes(r.kind)) return [
    `${r.kind === "user-bug" ? "A bug" : "A request"} sent from the Leonida Test Lab's bug button.`, "",
    ...quiet(r.message).split(/\r?\n/).map(l => "> " + l), "",
    "| | |", "|---|---|",
    ...(r.build ? [`| Build | ${cell(r.build_name)} ${cell(r.build_version)} (files ${cell(r.build_fingerprint)}) |`] : []),
    `| Lab | ${cell(r.lab_version)} (self-test: ${cell(r.self_test)}) |`,
    `| PC | ${cell(r.gpu)}, driver ${cell(r.driver)}, ${cell(r.windows)} |`, "",
    ...(r.logs || []).flatMap(l => [`<details><summary>${cell(l.name).replace(/</g, "&lt;")}</summary>`, "", "```", quiet(l.text), "```", "</details>", ""]),
    `fingerprint: ${r.fingerprint}`,
  ].join("\n");
  return [
    `Automatic ${r.kind} report from the Leonida Test Lab.`, "",
    "| | |", "|---|---|",
    `| Check | ${cell(r.check)} |`, `| Asked | ${cell(r.asked)} |`, `| The log says | ${cell(r.log_says)} |`,
    `| Build | ${cell(r.build_name)} ${cell(r.build_version)} (files ${cell(r.build_fingerprint)}) |`,
    `| Lab | ${cell(r.lab_version)} (self-test: ${cell(r.self_test)}) |`,
    `| PC | ${cell(r.gpu)}, driver ${cell(r.driver)}, ${cell(r.windows)} |`,
    ...(r.note ? [`| Note | ${cell(r.note)} |`] : []), "",
    "Log lines:", "```", ...r.proof.map(quiet), "```", "",
    ...(r.work && r.work.length ? ["The card's work (ms a frame), as the Lab saw it:", "", "| ms | Work | Key | Named as |", "|---:|---|---|---|",
      ...r.work.map(w => `| ${w.ms.toFixed(2)} | ${cell(w.name)} | ${cell(w.key)} | ${cell(w.pass)} |`), ""] : []),
    `fingerprint: ${r.fingerprint}`,
  ].join("\n");
}

async function sha(s) {
  const d = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(s));
  return [...new Uint8Array(d)].map(b => b.toString(16).padStart(2, "0")).join("").slice(0, 16);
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

const json = (o, status = 200) => new Response(JSON.stringify(o), { status, headers: { "Content-Type": "application/json" } });

export default {
  async fetch(req, env) {
    if (req.method !== "POST") return json({ ok: false, error: "POST a report" }, 405);
    const len = Number(req.headers.get("Content-Length") || 0);
    if (len > MAX_BYTES) return json({ ok: false, error: "too big" }, 413);
    const text = await req.text();
    if (text.length > MAX_BYTES) return json({ ok: false, error: "too big" }, 413);
    let r; try { r = JSON.parse(text); } catch { return json({ ok: false, error: "not JSON" }, 400); }
    const v = validate(r); if (typeof v === "string") return json({ ok: false, error: v }, 400);

    // rate limit: a salted hash of the address and the day; the address itself is never stored
    const day = new Date().toISOString().slice(0, 10);
    const who = await sha((env.SALT || "ltl") + "|" + (req.headers.get("CF-Connecting-IP") || "") + "|" + day);
    if (env.REPORTS_KV) {
      const lim = limitOf(v.kind), key = "rate:" + lim + ":" + who;
      const n = Number(await env.REPORTS_KV.get(key) || 0);
      if (n >= PER_DAY[lim]) return json({ ok: false, error: "too many reports today" }, 429);
      await env.REPORTS_KV.put(key, String(n + 1), { expirationTtl: 86400 });
    }

    const repo = env.REPO || "SuperPlasmaPanda/Leonida-Test-Lab";
    if (USER.includes(v.kind)) {   // (the person's own: always an issue of its own)
      const made = await gh(env, `/repos/${repo}/issues`, { method: "POST", body: JSON.stringify({ title: title(v), body: body(v), labels: ["auto-report", v.kind] }) });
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
      pcs.push(pc); if (env.REPORTS_KV) await env.REPORTS_KV.put("pcs:" + v.fingerprint, JSON.stringify(pcs.slice(-1000)));
      await gh(env, `/repos/${repo}/issues/${issue.number}/comments`, { method: "POST", body: JSON.stringify({ body: `Seen again on another PC (${Math.max(pcs.length, 2)} PCs so far): Lab ${v.lab_version}, ${v.gpu}, driver ${v.driver}, ${v.windows}.` + (v.note ? `\n\nNote: ${quiet(v.note)}` : "") }) });
      return json({ ok: true, action: "seen-again", issue: issue.number, pcs: pcs.length });
    }
    const made = await gh(env, `/repos/${repo}/issues`, { method: "POST", body: JSON.stringify({ title: title(v), body: body(v), labels: ["auto-report", "kind-" + v.kind] }) });
    if (env.REPORTS_KV) await env.REPORTS_KV.put("pcs:" + v.fingerprint, JSON.stringify([pc]));
    return json({ ok: true, action: "new", issue: made.number });
  },
};
