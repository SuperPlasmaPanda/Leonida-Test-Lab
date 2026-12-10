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
