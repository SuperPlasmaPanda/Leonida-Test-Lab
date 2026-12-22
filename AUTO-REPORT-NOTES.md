# Auto bug reports + extra logging: resume note (19 Dec 2026)

Branch `auto-report` (worktree `ltl-redesign-preview\src-autoreport`, cut from `c8f6729`). Local commits only:
not pushed, not released, the installed Lab untouched. Plan: https://claude.ai/artifact/HuszGuwAyDHSiKwgatYDN1

## Commits
- c59593a settings check moved to `src/Ltl.Core/SettingsCheck.cs`; runs after every run and Play (settings-check.json)
- c15d476 Play session record (`src/Ltl.Core/PlayRecord.cs`, `src/Ltl.Core/PcState.cs`): settings.txt, check, crash.txt, session.json; 5 per build
- cf0a951 more logging: upscaler read by shape (DLSS mode from render/output size, preset, RR, HDR, DLSS missing,
  mode changed in game), NVIDIA profile refused, two false readings fixed, dated events, 5 MB log cap (`U.Log`),
  click trail + error warning (`Ui/Trail.cs`), lab-updates / cleanup-log / builds-found / rejected-runs logs,
  `BuildPrint.cs`, `StartupCheck.cs`
- 4997a6e `src/Ltl.Core/BugReport.cs`: opt-in switch, scrubber, outbox, 5/day, relay POST, GitHub issues read (fixed toast, Known bug tag)
- 2c6857c `tools/report-relay` Cloudflare Worker + `node test.mjs` (NOT deployed; README has the steps for the owner)
- 41f1b7c `tests/reports/*.json` saved reports run by `tests/regression.ps1`
- b76ac73, 28b45a6 fixes from the end-to-end test

## Tested
- `tests/regression.ps1`: ALL OK (new steps: saved bug reports, scrubber, play session record, start-up self-test).
  Run it with TEMP pointed at E: (it copies the exe to %TEMP%).
- `node tools/report-relay/test.mjs`: ok.
- End to end, no game launched: two Lab copies in `ltl-redesign-preview\autoreport-e2e` and `autoreport-e2e2`
  (own Data, reports on), the real worker.js run locally by `autoreport-tmp\relay-local.mjs` with GitHub and KV faked.
  Fake mismatch (bandaid log at Quality, Balanced 0.58 asked) -> report -> new issue `[auto] bandaid-0.0.4: DLSS mode`;
  same PC again: not resent; second PC: "seen again (2 PCs)"; 7 reports in a day: 5 sent, 2 wait; relay down: they wait.
  No private words reached the relay.
- Window (e2e copy, LTL_PREVIEW=.autoreport, closed by its pid): Settings shows BUG REPORTS with the switch and
  Show me; Show me opens; startup-check.txt "ok 4/4"; issues.json read from GitHub (empty list today).

## Not done, and why
- fps summary for Play: needs PresentMon, which only the admin helper runs; Play does not start it (a prompt on other PCs).
- NVIDIA NGX's own log files: NGX writes them only with a system-wide NVIDIA registry switch on; the Lab reads the
  game's log by shape instead (works on bandaid/vodka logs).
- HDR at the Windows display level, page open times, build-update log, launch-to-menu times for Play, warm-up end
  reason: not added (benchmarks already record stage times and the warm-up in their events).
- Lab version not bumped (still 2.0.7); `fixed-in-<version>` labels need a release to mean something.
- The scheduled "Claude reads new auto-report issues and opens a PR" job is not set up.

## Later (19 Dec, after the relay went live)
- Relay live: https://ltl-report-relay.leonida-test-lab.workers.dev (worker ltl-report-relay, KV REPORTS_KV, secrets
  GITHUB_TOKEN (the owner) and SALT). Redeploy: `npx --yes wrangler@4 deploy` in tools/report-relay (npm cache on E:).
  The Lab sends there by default (`BugReport.DefaultRelay`); `ReportRelay=` in Settings.txt overrides it.
- Branch rebased onto the redesign (claude/project-thread-kic68o, 8844252).
- First-start question "Help fix bugs?" (ReportsAsked=1 once answered; closing it asks again next start).
- Bug button in the title bar (Ui/ReportWindows.cs, hooked by one line in MainWindow.cs): Bug | Request form, sent even
  with automatic reports off, its own issue labelled user-bug / user-request. Test issues: #2 (automatic), #3 (form).
- Report windows redone in the Lab's look; pictures at 1x in screens/.
- Test copies: `dotnet build -c Release -p:TestCopy=true` puts "LTL TEST COPY" in the title. Copy in
  `ltl-redesign-preview\autoreport-test`; scripts in `autoreport-tmp` (req-shots.ps1 pictures windows by window
  request, form-send.ps1 sends a report through the form, ask-check.ps1 the first-start question).
