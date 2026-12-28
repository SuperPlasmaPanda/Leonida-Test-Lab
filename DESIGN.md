# Leonida Test Lab: design rules

Two modes, two depths. **Play** is simple: pick a build, change a few settings, play.
**Benchmark** is deep but readable: one table of builds, head to head, a page per test.

## Colour

| role | value | use |
|---|---|---|
| background | `#0F0D14` | the window |
| surface | `#17141E` | only where something is grouped: library cards, head to head, menus |
| raised | `#1F1B28` | chips, buttons, hovered rows |
| border | `#2A2533` | hairlines between areas, never around every panel |
| text | `#EEE8F2` | names, numbers |
| text 2 | `#B5ACC4` | secondary text |
| text 3 | `#7E7590` | meta, labels, axes |
| accent | `#FFA45C` | the one primary action, and "best". Nothing else |
| A / B | `#F2709C` / `#4FD1C5` | the two sides of a comparison, everywhere |
| good / warn / bad | `#4FD1A5` / `#FFB36B` / `#FF7A7A` | fair, a setting that did not take, worse |

## Type (Segoe UI)

| step | size | weight | use |
|---|---|---|---|
| display | 32 | SemiBold | the one big number of a view (fps of A and B, a test's fps) |
| title | 20 | SemiBold | a view's or a panel's title, the verdict |
| body | 13 | Normal / SemiBold for names | everything else |
| meta | 11 | Normal, text 3 | times, run names, units, axes |
| label | 11 | SemiBold, CAPS, text 3 | column heads and section labels |

No other sizes. Numbers use tabular figures and sit right-aligned in their column.

## Space, not boxes

- Areas are set apart by space (20 px between columns, 16 px between sections) and alignment.
- A surface (background and rounded corners, no border) only where it groups: a library card, head to head.
- A hairline (`border`) only under the summary line and between table rows.

## Motion

120 to 200 ms, ease-out. Fade and slide 8 px on a mode switch, a 2 to 3 px lift with a soft shadow on a hovered
card, numbers counting up when they first show. Off when Windows turns animations off
(`SystemParameters.ClientAreaAnimation`).

## Words

Short. A label says what it is; no description under things the person already knows.
Defaults read as the value followed by "(Default)". Empty states: one short line and one action.

## One step at a time

Someone new sees one page with one button (FirstTest.cs), not the whole tool. More of the Benchmark page shows
when it has a use: the leaderboard with a first result, A/B tests and more columns with a second build. Nobody is
locked out: "More options" and Settings > Benchmark page > Full are always there, and whoever has results sees the full page.

## What other launchers do (studied for Play, Dec 2026)

| Launcher | Idea worth taking | Taken? |
|---|---|---|
| Steam | Last played and total playtime on every game; "Continue" shelf; launch options per game; desktop shortcut that starts through the launcher; shader pre-caching with its own size and a clear button | Playtime, Continue, shortcut, shader cache panel |
| Playnite | Per-game "when the game starts": minimize or keep the launcher, restore after; per-game notes; favourites float to the top; sessions kept for stats | Minimize and restore toggles, notes, pin |
| Heroic | A clear "update available" badge with one click to update, keeping the old install as a fallback when asked; a per-game log button | Update badge that adds the new version as a new build (old one kept); log already in the menu |
| GOG Galaxy | One feed of what you played and for how long; health/verify of the game files | Session history and a toast after each session; game-folder check before Play |
| Lutris | Pre-launch checks (missing files, wrong runner) shown as warnings, never blocking | Pre-launch check: RAM, disk, heavy programs, driver change, missing exe |
| RPCS3 / Ryujinx | Shader cache size per game, "build cache" and "purge cache" with a confirm; controller status in the status bar; release notes for each build | Shader cache panel (warm up through the benchmark's preload step, clear with a confirm), controller chip, changelog |
| Xenia Manager | Per-game config, patches and a crash hint from the last log | Health badge from the last play log ("crashed after 12:40") |

Skipped on purpose: anything needing accounts, cloud saves, achievements or telemetry.

## What the GTA builds' own launchers offer (read from their files, Dec 2026)

Read only: their READMEs, options.ini files, launch scripts and the strings in their programs. Nothing was run.

| Option or helper | Builds that have it | In the Test Lab |
|---|---|---|
| `nv-profile --mb 1024/2048`, `--remove` (admin): NVIDIA shader heap (driver setting 0x001ABC0F) against the 0x887A0005 / -2005270523 device-lost crash | larp family (LarpCity, Popstar, Popstar RR, LarpCeption, dilih), Darner (also `--status`, and an F1 row) | **Play › Helpers**: apply or undo, after a confirm, through Windows' admin prompt; a pre-launch warning to re-apply after a driver change |
| Pipeline warm-up `LARP_WARM=used/all` (bandaid's `warm_up`) | bandaid, larp family builds whose program has it | **Play › Warm-up** selector (off/used/all), passed as a Play setting |
| `preload` / `prepare-shaders` / dilih's "Precompile shaders" / Darner `preload --all/--used`, `clear-shaders` | VIctory, Darner, vodka, dilih launcher | Shaders menu: warm up (`preload`), clear (asks first), open folder |
| `LARP_D3D12_DRED` / `DARNER_D3D12_DRED`: crash breadcrumbs | all larp family, Darner | Helpers › Crash breadcrumbs (on/off) |
| `LARP_KEEP_GRAPHICS_PIPELINES` (`keep_graphics_pipelines`) | LarpCity, Popstar, Popstar RR, LarpCeption | Helpers › Keep graphics pipelines |
| `zip-logs`: logs in one zip for a bug report | larp family, Darner | Helpers › Logs for a bug report |
| In-game keys: F10 settings, F9 perf panel, F7 first person (larp/bandaid/vodka); F1 menu, F2 fps limits (Darner); F1 menu, F3 stats (VIctory) | per family | Helpers tooltip and menu list the keys |
| `LARP_DLSS_PRESET`, `LARP_DLSS_RR_PRESET` (d/e/f, Popstar RR `rr_model`), `LARP_PIPELINE_WAIT_MS`, `DARNER_ASPECT`, frame rate, stream budget, upscaler, frame generation, HDR, display mode, monitor | per build | Main settings and Advanced (read from each build's own settings when its source is here; otherwise "Add a setting") |
| options.ini as the build's own settings file (bandaid, LarpCity, Popstar, dilih) | those | Not edited: Play passes the same switches as environment settings, which the launch scripts also do. To do: write options.ini for builds that only read it |
| Update check: vodka (GitHub releases, SHA-256), VIctoryLauncher (`launcher-v*` every 6 h), Darner | those | Not done, on purpose: a build's page that somebody else took over could hand out malware |
| Darner `rig --apply` (auto-detect settings), `play-defaults`; VIctoryLauncher "Detect best settings" | Darner, VIctory | Not yet: candidates for a "Suggested settings" button |
| Leads not found: `LARP_FRAME_PACING`, dilih `rt_ultra=raw`, Popstar's Create+Options combo | none | Skipped |
