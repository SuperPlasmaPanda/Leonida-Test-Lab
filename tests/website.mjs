// Clicks through the results website (site/index.html) in a real browser, with the made-up board of
// tools/report-relay/fixtures/board.json: every page a link leads to, every button, list and row, on a wide window and a phone's.
// It fails on an error in the page, a page left empty, a word like "undefined" or "NaN", or a page wider than its window.
//     node tests/website.mjs [folder for pictures]      (needs Playwright with Chromium; nothing goes over the network)
import assert from "node:assert/strict";
import { readFileSync, mkdirSync, existsSync } from "node:fs";
import { createRequire } from "node:module";
import { execFileSync } from "node:child_process";
import path from "node:path";

const load = createRequire(import.meta.url), here = f => new URL(f, import.meta.url);
let chromium;
try { ({ chromium } = load("playwright")); } catch { ({ chromium } = load(path.join(execFileSync(process.platform === "win32" ? "npm.cmd" : "npm", ["root", "-g"], { encoding: "utf8", shell: process.platform === "win32" }).trim(), "playwright"))); }
const page_ = readFileSync(here("../site/index.html"), "utf8"), made = JSON.parse(readFileSync(here("../tools/report-relay/fixtures/board.json"), "utf8"));
// (the site shows the benchmark alone: the made-up results are taken as such, for a page with much on it, except one build's. That one must be on no page)
const LEFT_OUT = "Many"; for (const r of made.rows) if (r.build_name === LEFT_OUT) assert.notEqual(r.test, "benchmark"); else if (r.test === "deck-spin" && r.spin === 44) r.test = "benchmark";
const feed = JSON.stringify({ ok: true, made: "2026-12-24T00:00:00Z", ...made });
const pictures = process.argv[2]; if (pictures) mkdirSync(pictures, { recursive: true });
// (the page's own files, sent whole as Cloudflare may: never in pieces)
const own = u => { const name = new URL(u).pathname.slice(1); return !name ? { contentType: "text/html; charset=utf-8", body: page_ } : existsSync(here("../site/" + name)) ? { contentType: name.endsWith(".mp4") ? "video/mp4" : name.endsWith(".jpg") ? "image/jpeg" : "image/png", body: readFileSync(here("../site/" + name)) } : { status: 404, body: "" }; };
const SITE = "https://website.test/", MOST = 150;   // (pages a window; the board has fewer)

const browser = await chromium.launch(); let clicks = 0;
try {
  for (const [name, size] of [["wide", { width: 1280, height: 900 }], ["phone", { width: 390, height: 844 }]]) {
    const context = await browser.newContext({ viewport: size }), page = await context.newPage(), wrong = []; let where = ""; page.setDefaultTimeout(8000);
    page.on("pageerror", e => wrong.push(`${where}: ${e.message}`)); page.on("console", m => { if (m.type() === "error") wrong.push(`${where}: ${m.text()}`); });
    await context.route("**/*", r => { const u = r.request().url();
      return u.startsWith(SITE) ? r.fulfill(own(u)) : /\/board\?/.test(u) ? r.fulfill({ contentType: "application/json", headers: { "Access-Control-Allow-Origin": "*" }, body: feed }) : r.abort(); });
    const look = async () => {
      const { text, wide } = await page.evaluate(() => ({ text: document.body.innerText, wide: document.documentElement.scrollWidth - document.documentElement.clientWidth }));
      const odd = /\b(undefined|NaN|null|Infinity)\b|\[object |can't be reached|Reading the board/.exec(text); if (odd) wrong.push(`${where}: the page says "${odd[0]}"`);
      if (new RegExp(`\\b${LEFT_OUT}\\b`).test(text)) wrong.push(`${where}: shows a test that is not the benchmark`);
      if (wide > 1) wrong.push(`${where}: ${wide} pixels wider than the window`);
      if ((await page.locator("#view").innerText()).trim().length < 20) wrong.push(`${where}: an empty page`);
    };
    const open = async hash => { where = `${name} ${hash}`; await page.goto("about:blank"); await page.goto(SITE + hash); await page.waitForFunction(() => !document.querySelector("#view .empty")?.textContent.startsWith("Reading")); };
    const seen = new Set(["#/"]), todo = ["#/"], tried = new Set();
    while (todo.length) {
      const hash = todo.shift(); await open(hash); await look();
      if (pictures && hash.split("/").length < 3) await page.screenshot({ path: path.join(pictures, `${name}-${hash.slice(2).replace(/\W+/g, "-") || "start"}.png`), fullPage: true });
      // everything that can be pressed, once for each kind of page
      const kind = hash.split(/[?/]/)[1] || "start";
      if (!tried.has(kind)) {
        tried.add(kind);
        for (const what of ["#view button", "#view th[aria-sort]", "#view tr.grp", "#view summary"]) for (let i = 0; i < Math.min(await page.locator(what).count(), 25); i++) {
          const it = page.locator(what).nth(i); if (!await it.isVisible() || !await it.isEnabled()) continue;
          where = `${name} ${hash}, ${what} ${i + 1}`; await it.click({ position: { x: 4, y: 4 } }); clicks++; await look();
        }
        for (let i = 0; i < await page.locator("#view select").count(); i++) for (let n = 0; ; n++) {
          const it = page.locator("#view select").nth(i); if (!await it.count() || n >= Math.min(await it.locator("option").count(), 6)) break; if (!await it.isVisible()) break;
          where = `${name} ${hash}, list ${i + 1}, choice ${n + 1}`; await it.selectOption({ index: n }); clicks++; await look();
        }
        await open(hash);
      }
      for (const to of await page.locator("a[href^='#/']").evaluateAll(l => l.map(a => a.getAttribute("href")))) if (!seen.has(to)) { seen.add(to); todo.push(to); }
      assert(seen.size <= MOST, "the pages never end: " + [...seen].slice(-3));
    }
    // an open row keeps its lines when the list is sorted: the benchmark's parts were lost there once (a phone shows no headings to sort by)
    if (name === "wide") {
      await page.evaluate(() => localStorage.clear()); await open("#/board");   // (the lists' choices are remembered from the clicks above)
      for (const row of await page.locator("#view tr.grp").all()) await row.click({ position: { x: 4, y: 4 } });
      const lines = async () => (await page.locator("#view tr.run").allInnerTexts()).sort(), before = await lines();
      assert(before.some(l => /city/i.test(l) && /night|deck/i.test(l)), "no run on the board shows its parts");
      await page.locator("#view th button").first().click(); assert.deepEqual(await lines(), before, "an open row lost lines when its list was sorted");
    }
    // the trailer: nothing of it is loaded before its button is pressed, then it plays; when it can't, the page says so and the button is back
    { await open("#/"); where = `${name}, the trailer`; const asked = [], button = page.locator(".trailer button"), sent = r => { if (r.url().endsWith(".mp4")) asked.push(r.url()); }; page.on("request", sent);
      await page.waitForTimeout(300); assert.deepEqual(asked, [], "the trailer is loaded before anyone asks for it"); assert(await page.locator(".trailer img").evaluate(i => i.decode().then(() => i.naturalWidth === 1280)), "the trailer's picture is missing");
      if (await page.evaluate(() => document.createElement("video").canPlayType('video/mp4; codecs="avc1.640028"'))) {
        await button.click(); await page.waitForFunction(() => document.querySelector(".trailer video")?.currentTime > 0.5); const v = await page.locator(".trailer video").evaluate(v => ({ long: v.duration, wide: v.videoWidth, src: v.src, inline: v.hasAttribute("playsinline"), muted: v.muted }));
        assert(v.long > 72 && v.long < 76 && v.wide === 1920 && v.src.startsWith("blob:") && v.inline && v.muted, "the trailer plays wrongly: " + JSON.stringify(v)); if (pictures) await page.locator(".trailer").screenshot({ path: path.join(pictures, `${name}-trailer.png`) });
        await page.locator("nav.main a[href='#/board']").click(); await page.locator("nav.main a[href='#/']").click(); await button.click(); await page.waitForFunction(() => document.querySelector(".trailer video")?.currentTime > 0.2); assert.equal(asked.length, 1, "the trailer is loaded a second time"); }
      page.off("request", sent); const before = wrong.length; for (const gone of [{ status: 404, body: "" }, { contentType: "video/mp4", body: "not a video" }]) { await context.route("**/*.mp4", r => r.fulfill(gone)); await open("#/"); await button.click(); await page.getByText("The video couldn't be played here.").waitFor(); assert(await button.locator("svg").isVisible(), "the play button is not back"); assert(await button.isEnabled()); await context.unroute("**/*.mp4"); }
      wrong.splice(before, wrong.length, ...wrong.slice(before).filter(w => !/404/.test(w))); }   // (the browser's own word about the missing file)
    assert.deepEqual([...new Set(wrong)], [], `${name}: ${wrong.length} wrong`); assert(seen.size > 8, "hardly a page was found: " + [...seen]);
    console.log(`${name}: ${seen.size} pages, all good`); await context.close();
  }
  // boards that are not usual: none, one result, one on Linux alone, a build with a comma in its name; and addresses that mean nothing
  { const { board } = await import("../tools/report-relay/board.js"), context = await browser.newContext({ viewport: { width: 390, height: 844 } }), page = await context.newPage(), wrong = []; let rows = []; page.setDefaultTimeout(8000); page.on("pageerror", e => wrong.push(e.message));
    const run = (pc, fps, more) => ({ received: "2026-12-24T00:00:00Z", pc: pc.repeat(8), lab_version: "3.2.0", test: "benchmark", save_fingerprint: "", width: 2560, height: 1440, dlss_mode: "quality", rr: 1, upscaler: "dlss", build_name: "Tequila", build_version: "0.8.1", gpu: "RTX 5070", cpu: "Ryzen 7", ram_gb: 32, system: "windows", timing: "locked", seconds: 200, fps_median: fps, low_1: fps / 2, low_01: fps / 4, parts: JSON.stringify([{ name: "downtown", fps_median: fps, low_1: fps / 2, low_01: null }, { name: "deck", fps_median: fps, low_1: fps / 2, low_01: null }]), ...more });
    await context.route("**/*", r => /\/board\?/.test(r.request().url()) ? r.fulfill({ contentType: "application/json", headers: { "Access-Control-Allow-Origin": "*" }, body: JSON.stringify({ ok: true, made: "2026-12-24T00:00:00Z", ...board(rows) }) }) : r.fulfill({ contentType: "text/html; charset=utf-8", body: page_ }));
    const says = async hash => { await page.goto("about:blank"); await page.goto(SITE + hash); await page.waitForFunction(() => MADE || FAILED); return (await page.locator("#view").innerText()).replace(/\s+/g, " "); };
    assert.match(await says("#/"), /No results on .* yet\. Be the first/); assert.match(await says("#/board"), /No results on Windows yet\./); assert.match(await says("#/builds"), /No results yet\./); assert.match(await says("#/compare"), /No builds on the Windows board/);
    rows = [run("a1", 40, { test: "deck-spin", spin: 44 })]; for (const at of ["#/", "#/builds", "#/build/VODKA"]) assert.match(await says(at), /Results from older versions can't be compared/, at + " does not say where the older results are");
    rows = [run("a1", 40, { system: "linux", timing: "blur-off" })]; assert.match(await says("#/"), /There are results on Linux: pick it above/);
    rows = [run("a1", 40)]; assert.match(await says("#/"), /1 PC 1 timed run 1 build version /);
    for (const odd of ["#/constructor", "#/toString", "#/?sys=toString"]) assert.match(await says(odd), /I have RTX 5070/, odd + " is an empty page");
    await page.evaluate(() => localStorage.setItem("ltl-pc", "null")); assert.match(await says("#/"), /I have RTX 5070/, "one bad word in the browser's memory took the page away"); assert.match(await says("#/board"), /Tequila/); assert.match(await page.title(), /^Leaderboard · /);
    rows = ["0.8.1", "0.8.1 · native", "0.8.1 · native, path tracing"].map((v, i) => run("a1", 60 - i * 20, { build_version: v })); await says("#/compare");
    const picked = () => page.locator(".picks select").evaluateAll(l => l.map(e => e.value)), want = ["Tequila 0.8.1 · native, path tracing", "Tequila 0.8.1", ""];
    await page.locator(".picks select").first().selectOption(want[0]); await page.locator(".picks select").nth(1).selectOption(want[1]); await page.reload(); await page.waitForFunction(() => MADE); assert.deepEqual(await picked(), want, "a link to a comparison opens another one");
    await says("#/compare?b=" + encodeURIComponent("Tequila 0.8.1 · native,Tequila 0.8.1")); assert.deepEqual(await picked(), ["Tequila 0.8.1 · native", "Tequila 0.8.1", ""], "a link from before opens another comparison");
    // a build's speed over its versions: one PC's line, in the right order, and nothing in it that differs in more than the version
    { const line = async () => (await page.locator(".hist li").allInnerTexts()).map(t => t.split(/\s*\n\s*/).join(" ")), v = (build_version, fps, more) => run("a1", fps, { build_version, ...more }), thrice = (...a) => [run(...a), run(...a), run(...a)];
      rows = [v("0.10", 44), v("0.9 · rc1", 36), v("0.9", 40), v("0.9 · hotfix2", 41), v("0.11", 90, { height: 1080, width: 1920 }), v("0.12 · native", 80), v("d8c720d", 70), run("b2", 99, { build_version: "0.12", cpu: "Ryzen 5" })];
      assert.match(await says("#/build/Tequila"), /0\.10 is 22\.2% faster than 0\.9 · rc1 on this PC\..*fewer than 3 runs.*Not in this line: .*0\.11/); assert.deepEqual(await line(), ["36.0 0.9 · rc1 1 run", "40.0 0.9 1 run", "41.0 0.9 · hotfix2 1 run", "44.0 0.10 1 run"]);
      const changed = (k, v) => ({ changes: JSON.stringify([{ setting: k, value: v }]) });
      rows = [v("1.0", 40), v("1.1", 50, { gpu: "RTX 5090" }), v("1.2", 50, { rr: 0 }), v("1.3", 50, { timing: "blur-off" }), v("1.4", 50, changed("LARP_HDR", "1"))]; assert.match(await says("#/build/Tequila"), /Too few results for a line/); assert.equal(await page.locator(".hist").count(), 0);
      rows = [...thrice("a1", 40, { build_version: "1.0 · Native" }), ...thrice("a1", 40.4, { build_version: "1.1 · native" }), ...thrice("b2", 40, { build_version: "1.0" }), ...thrice("b2", 30, { build_version: "1.1" })];
      await says("#/build/Tequila"); assert.equal(await page.locator(".histpick option").count(), 2); const both = []; for (const n of [0, 1]) { await page.locator(".histpick select").selectOption({ index: n }); both.push((await page.locator("#view").innerText()).replace(/\s+/g, " ")); }
      assert(both.some(t => /1\.1 is 25\.0% slower than 1\.0 on this PC/.test(t)) && both.some(t => /1\.1 · native is about as fast as 1\.0 · Native on this PC \(\+1\.0%/.test(t)), both.join("\n")); assert(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), "the speed line makes a phone's page too wide"); assert(!both.some(t => /fewer than 3/.test(t)));
      rows = [v("1.0", 40)]; assert.match(await says("#/build/Tequila"), /Only one version so far/); }
    // only results with the same resolution, upscaler mode and Ray Reconstruction setting are ranked together
    { const v = (build_version, fps, more) => run("a1", fps, { build_version, rr: 0, ...more }), uhd = { width: 3840, height: 2160 }, list = () => page.locator(".choices .wide select"), named = async () => (await list().locator("option:checked").innerText()).trim();
      const tables = () => page.locator("#view").evaluate(e => [...e.querySelectorAll("table.board")].map(t => [t.previousElementSibling?.tagName === "H3" ? t.previousElementSibling.textContent : "", ...[...t.querySelectorAll("tr.grp")].map(r => r.querySelector("td.b a").textContent + " " + r.querySelector("td.fps").textContent)].join(" | ")));
      const cpu = "Another processor", q = "1440p, DLSS Quality", four = "4K, DLSS Quality", each = [`${q} | Tequila 1.1 70.0 | Tequila 1.0 60.0`, `${four} | Tequila 1.0 30.0`, `${four}, Ray Reconstruction on | Tequila 1.2 25.0`, "1440p, DLAA | Tequila 1.0 45.0"];
      rows = [v("1.0", 60), v("1.0", 60), v("1.1", 70), v("1.0", 30, uhd), v("1.0", 30, uhd), v("1.2", 25, { ...uhd, rr: 1, cpu }), v("1.0", 45, { dlss_mode: "dlaa" })];
      await says("#/board"); assert.equal(await named(), q, "it does not open with the picture most runs have"); assert.deepEqual(await tables(), [each[0].slice(q.length)]);
      await list().selectOption({ label: "All of them, a table for each" }); assert.deepEqual((await tables()).sort(), [...each].sort()); await page.reload(); await page.waitForFunction(() => MADE); assert.equal((await tables()).length, 4, "a reload lost the choice");
      await says("#/board?pic=2160p%20DLSS%20quality"); assert.equal(await named(), four, "a link from before"); assert.deepEqual(await tables(), [" | Tequila 1.0 30.0"]);
      const cpus = page.locator(".choices label", { hasText: /^Processor/ }).locator("select"); await cpus.selectOption(cpu); assert.equal(await named(), four + ", Ray Reconstruction on", "an empty board for a processor without that picture"); assert.deepEqual(await tables(), [" | Tequila 1.2 25.0"]);
      await cpus.selectOption(""); assert.equal(await named(), four, "the picked picture was forgotten");
      await says("#/gpu/" + encodeURIComponent(rows[0].gpu)); assert.deepEqual((await tables()).sort(), [...each].sort(), "a card's page"); }
    rows = ["0.8.1", "0.8.1 · native"].map((v, i) => run("a1", 60 - i * 20, { build_version: v }));
    await says("#/builds"); await page.locator("#view td a").first().press("Enter"); await page.waitForFunction(() => location.hash.startsWith("#/build/") && document.activeElement.tagName === "MAIN");   // (else the keyboard starts at the top of the site again after each link)
    assert.deepEqual(wrong, []); await context.close(); console.log("odd boards: all good"); }
  // the page with the films (site/video): nothing is picked or loaded before the visitor picks both sides, and its bar is the same as the main page's
  for (const [name, size] of [["wide", { width: 1280, height: 900 }], ["phone", { width: 390, height: 844 }], ["narrow", { width: 825, height: 800 }], ["small phone", { width: 320, height: 640 }]]) {
    const context = await browser.newContext({ viewport: size }), page = await context.newPage(), wrong = [], films = []; page.setDefaultTimeout(8000); page.on("pageerror", e => wrong.push(e.message));
    const builds = [["b", "Zeta", "2"], ["a", "Alpha", "1.10"], ["c", "Alpha", "1.9"]].map(([id, name, version]) => ({ id, name, version })), sent = (r, body) => r.fulfill({ contentType: "application/json", headers: { "Access-Control-Allow-Origin": "*" }, body: JSON.stringify(body) });
    await context.route("**/*", r => { const u = new URL(r.request().url()), f = u.pathname.slice(1);
      if (u.href.startsWith(SITE)) return f === "video/" ? r.fulfill({ contentType: "text/html; charset=utf-8", body: readFileSync(here("../site/video/index.html"), "utf8") }) : r.fulfill({ contentType: "text/javascript", body: readFileSync(here("../site/" + f)) });
      if (f === "builds.json") return sent(r, { builds }); if (f.endsWith("/build.json")) return sent(r, { ...builds.find(b => f.startsWith(b.id + "/")), ...(f[0] === "c" ? {} : { fps: 50, low: 40, ms: [[200], [200], [200], [200], [200]] }), dlss: "Quality", filter: "16x", note: "", date: "1 Jan 2027" });
      films.push(f); return r.abort(); });
    await page.goto(SITE + "video/"); await page.waitForFunction(() => document.querySelectorAll("#pickB option").length === 4);
    assert.deepEqual(await page.locator("#pickA option").allInnerTexts(), ["Pick a build", "Alpha 1.9", "Alpha 1.10", "Zeta 2"]); assert(await page.locator("#pick").isVisible() && !await page.locator("#bar").isVisible() && !await page.locator("#start").isVisible());
    await page.keyboard.press("Space"); await page.selectOption("#pickA", "a"); assert(await page.locator("#pickB option[value=a]").evaluate(o => o.disabled) && !await page.locator("#bar").isVisible());
    await page.selectOption("#pickB", "c"); await page.locator("#start").waitFor(); assert.deepEqual(await page.locator(".tag").allInnerTexts(), ["Alpha 1.10", "Alpha 1.9"]); await page.waitForFunction(() => /50\.0Not measured.*40\.0 fpsNot measured/.test(document.querySelector("#rows").textContent)); assert.equal(await page.locator("#fpsB").innerText(), "–"); await page.selectOption("#pickB", "b"); assert.deepEqual(await page.locator(".tag").allInnerTexts(), ["Alpha", "Zeta"]);
    await page.click("#swap"); assert.deepEqual(await page.locator(".tag").allInnerTexts(), ["Zeta", "Alpha"]); await page.waitForFunction(() => document.querySelectorAll("#rows td").length === 10 && !document.querySelector("#rows").textContent.includes("…"));
    assert.deepEqual(films.filter(f => !f.endsWith("poster.jpg")), [], "a film is loaded before anyone plays it"); assert(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), name + ": wider than the window");
    const bar = s => [...s.replace(/<\/?span[^>]*>/g, "").matchAll(/<a href="([^"]+)"[^>]*>([^<]+)<\/a>/g)].map(m => m[1].replace(/^#/, "/#") + " " + m[2]), nav = s => bar(/<nav class="main"[^]*?<\/nav>/.exec(s)[0]); assert.deepEqual(nav(await page.content()), nav(page_), "the two bars differ");
    const tops = await page.locator("nav.main a").evaluateAll(l => l.map(a => a.getBoundingClientRect()).map(r => [r.top, r.right])); assert(new Set(tops.map(t => t[0])).size === 1 && tops.at(-1)[1] <= size.width, name + ": the bar doesn't fit");
    if (pictures) await page.screenshot({ path: path.join(pictures, `${name}-video.png`), fullPage: true }); await page.selectOption("#pickA", "a"); assert.deepEqual(await page.locator(".tag").allInnerTexts(), ["Alpha", "Zeta"]); assert.deepEqual(wrong, []); await context.close(); }
  console.log("video page: all good");
  assert(clicks > 40, `only ${clicks} things to press were found`); console.log(`website: all good (${clicks} clicks)`);
} finally { await browser.close(); }
