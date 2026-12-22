# Community results board: design

Approved by the owner, 20 Dec 2026 (thread "Build community results website and app tab").

## Why
People who run the Lab want to know: "is my PC doing as well as it should, and which build is fastest on my card?"
One shared, opt-in pool of fair benchmark results answers both, on a public website and inside the Lab.

## Goals
- Opt-in switch (off by default): "Share my benchmark results".
- Only fair runs are sent and stored: the Lab counted the run (not rejected, not a warm-up, no frame generation),
  every settings check that could be read agreed, it started from the shared benchmark save, and it ran **uncapped**.
- Nothing personal: PC parts, Windows/driver version, build name + version + file fingerprint, settings, numbers.
  The Lab's random id is hashed again at the relay; no IP is stored.
- Website (GitHub Pages) with a table filterable by graphics card, CPU and build.
- "Community" tab on the Lab's Benchmark page: your PC against others with your card, and the fastest build on your card.
- Show the **middle** result (median), never the best: first the median of each PC's own runs, then the median across PCs.

## Non-goals / anti-goals
- No accounts, names, screenshots, logs or file paths.
- Never rank a frame-gen run, a capped run, or a run whose settings check failed.
- No per-build hacks: fairness comes from the Lab's existing universal checks.
- A board that one fake upload can move is a failure: medians across PCs + relay sanity limits.

## Comparing like with like
A result belongs to a group: test (deck spin / camera flight), shown resolution, DLSS mode, ray reconstruction on/off.
The board and the tab only compare within a group.

## Uncapped
Community tests ask the build for no cap (the Lab's existing "unlimited" cap choice). Because a build may ignore it,
or V-sync may hold it, the Lab also refuses to share a run whose frame times sit pinned at one rate
(most frames within a hair of 1000/60, 1000/120, the monitor's refresh, ...). The owner's own private tests keep the 60 cap.

## Approaches considered
1. **Relay + Cloudflare D1 database, page on GitHub Pages** (picked). Reuses the relay that already runs on the owner's
   Cloudflare account; free tier; the website and the Lab read the same JSON from the relay.
2. Results as a JSON file committed to the repo by the relay: needs a GitHub token with write access to code, and
   every upload becomes a commit. Rejected.
3. GitHub issues per result: messy, rate limited, not a table. Rejected.

## How (decided)
- Relay: `POST /results` validates + scrubs + rate-limits (per hashed address per day) + stores in D1 table `results`.
  `GET /board` returns accepted rows (no ids beyond a short PC hash) for the page and the Lab; cached ~5 minutes.
  Existing bug-report `POST /` stays as is.
- Sanity limits at the relay: fps 1-500, lows <= average, known test names, Lab version >= the release that adds this.
- Lab: `src/Community.cs` (no window code) builds the upload from run.json + settings-check.json, decides if a run may be
  shared, posts it, and reads the board; `src/Ui/CommunityTab.cs` draws the tab.
- Website: `site/index.html` (single static page, no build step) published by GitHub Pages from `site/` via a workflow.

## Left to the builder
Exact column order and wording on the page and tab; cache timings; how many newest rows `/board` returns (start 5000).
