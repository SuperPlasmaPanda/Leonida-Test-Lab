// Clicks through the results website (site/index.html) in a real browser, with the made-up board of
// tools/report-relay/fixtures/board.json: every page a link leads to, every button, list and row, on a wide window and a phone's.
// It fails on an error in the page, a page left empty, a word like "undefined" or "NaN", or a page wider than its window.
//     node tests/website.mjs [folder for pictures]      (needs Playwright with Chromium; nothing goes over the network)
import assert from "node:assert/strict";
import { readFileSync, mkdirSync } from "node:fs";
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
const SITE = "https://website.test/", MOST = 150;   // (pages a window; the board has fewer)

const browser = await chromium.launch(); let clicks = 0;
try {
  for (const [name, size] of [["wide", { width: 1280, height: 900 }], ["phone", { width: 390, height: 844 }]]) {
    const context = await browser.newContext({ viewport: size }), page = await context.newPage(), wrong = []; let where = ""; page.setDefaultTimeout(8000);
    page.on("pageerror", e => wrong.push(`${where}: ${e.message}`)); page.on("console", m => { if (m.type() === "error") wrong.push(`${where}: ${m.text()}`); });
    await context.route("**/*", r => { const u = r.request().url();
      return u.startsWith(SITE) ? r.fulfill({ contentType: "text/html; charset=utf-8", body: page_ }) : /\/board\?/.test(u) ? r.fulfill({ contentType: "application/json", headers: { "Access-Control-Allow-Origin": "*" }, body: feed }) : r.abort(); });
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
    await says("#/builds"); await page.locator("#view td a").first().press("Enter"); await page.waitForFunction(() => location.hash.startsWith("#/build/") && document.activeElement.tagName === "MAIN");   // (else the keyboard starts at the top of the site again after each link)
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
    assert.deepEqual(wrong, []); await context.close(); console.log("odd boards: all good"); }
  assert(clicks > 40, `only ${clicks} things to press were found`); console.log(`website: all good (${clicks} clicks)`);
} finally { await browser.close(); }
