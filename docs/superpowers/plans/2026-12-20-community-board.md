# Community board Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Opt-in sharing of fair, uncapped benchmark results to one store that feeds a public website and a COMMUNITY tab in the Lab.

**Architecture:** The existing Cloudflare relay gains `POST /results` and `GET /board`, backed by a D1 table. The Lab gets a
non-UI `Community` class (decide/build/send/read) and a COMMUNITY tab. A static page in `site/` reads `GET /board`.

**Tech Stack:** Cloudflare Workers + D1 (JS, tests with `node test.mjs`), C# net48 WPF Lab (tests: `src/ReportTests`
run through SelfTest regression checks), static HTML/JS page.

**Spec:** `docs/superpowers/specs/2026-12-20-community-board-design.md`

## Global Constraints
- Switch `ShareResults=1` in Settings.txt, default off.
- Only runs with run.json `counted` = true, no settings-check item Ok=false, cap asked = unlimited/0, not pinned.
- Fields sent: schema, lab_version, lab_id, test (`deck-spin`|`camera-flight`), width, height, dlss_mode, rr,
  build_name, build_version, build_fingerprint, gpu, gpu_vram_gb, cpu, ram_gb, driver, windows_build,
  fps_median, fps_average, low_1, low_01, stutters, frametime_p99_ms, seconds. Nothing else.
- Board value = median over PCs of each PC's median.
- Relay sanity: 1 <= fps <= 500, lows <= median*1.05, seconds >= 20, 60 uploads/day per hashed address.

## Review Focus
- Same PC uploads 50 runs of one build: must count as one PC in the board median.
- A capped run (V-sync on, 60 Hz monitor): pinned check must refuse it.
- Build names with odd characters / very long names: relay scrubs + truncates; page escapes text.
- D1 missing (binding not set): `/results` answers 503, bug reports keep working.
- Older Lab without this feature: board GET works without any upload.

---

### Task 1: Relay results store
**Files:** Create `tools/report-relay/results.js`, `tools/report-relay/schema.sql`; Modify `worker.js` (route by path), `wrangler.toml` (d1 binding RESULTS_DB), `test.mjs`, `README.md`.
**Produces:** `validateResult(obj) -> row|string`, `boardOf(rows) -> groups[]` (key: test,width,height,dlss_mode,rr,gpu,build_name,build_version; n_pcs, fps, low_1, low_01, min, max, cpus[]).
- [ ] tests in test.mjs: valid row passes; fps 900 rejected; low_1 > fps rejected; unknown test rejected; one PC with 5 runs counts once; median of PCs [30,31,50] = 31.
- [ ] implement, `node test.mjs` passes, commit.

### Task 2: Lab Community (no UI)
**Files:** Create `src/Community.cs`, `src/ReportTests/Report25.cs`; Modify `src/Ui/SelfTest.cs` (hook), share step after a run is saved.
**Produces:** `Community.Why(object run, object check, double[] frameMs) -> string` (null = may share), `Community.Pinned(double[] ms) -> double?`, `Community.Make(...) -> Dictionary`, `Community.Send()`, `Community.Board() -> object`.
- [ ] tests: counted=false refused; frame gen refused; check item false refused; 60-cap asked refused; frames 90% within 0.25 ms of 16.67 -> pinned; spread frames -> not pinned.
- [ ] implement, build + regression harness passes, commit.

### Task 3: COMMUNITY tab + switch
**Files:** Modify `src/Ui/MainWindow.xaml` (TabItem COMMUNITY), create `src/Ui/CommunityTab.cs`; Settings switch + Run-a-test "Community test" (deck spin, no cap).
- [ ] builds; screenshot on PC.

### Task 4: Website
**Files:** Create `site/index.html`, `.github/workflows/pages.yml`.
- [ ] page renders sample JSON locally with filters (card, CPU, build, test); escapes text; commit.

### Task 5: Deploy (the owner's account) and verify end to end, then ask the owner before push/release.
