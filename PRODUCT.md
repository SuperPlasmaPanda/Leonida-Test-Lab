# Product

<!-- impeccable:product-schema 1 -->

## Platform

Desktop app for Windows (WPF) and Linux (Avalonia), both on .NET 10 and the same shared code. Not web, not mobile. Closest Impeccable mode: Operate.

## Users

The owner (the maker) and other people in the GTA VI PC modding scene who run VIctory builds and their forks. They are players and tinkerers, mostly not programmers. Typical situation: a new fork drops, they add it, press Benchmark, walk away, and come back to see whether it beats their current best. AI agents also drive the same program through its MCP server (`agent mcp`).

## Product Purpose

Benchmark, compare and launch GTA VI builds on Windows with numbers people can trust: same save, same spot, timed with PresentMon, with run-to-run noise shown. Also a launcher: every build sits in one menu, and Play starts it with your own save and controller. Success: someone can tell in seconds which build is fastest on their PC and whether the difference is real.

## Positioning

Fair, repeatable measurement instead of reading an overlay counter: fixed benchmark save and spot, automatic warm-up, Fair A/B in turns, noise band per setup, picture compare so a faster build that renders wrong is caught.

## Operating Context

Runs next to the game on a gaming PC (tested on Ryzen 5 5600X3D + RTX 5070 Ti, 1440p). Long unattended runs; users glance back at the window. Results get shared into Discord through the Share picture card. Admin prompt once per session for the helper.

## Capabilities and Constraints

- Main window: two pages, Play (every build as a card) and Benchmark, Fair A/B test, leaderboards (with search, archive, and per-tools boards), run going on and queue, Compare (pictures with a drag divider, What differs), Share picture, notes per setup, run log, Events and This PC tabs.
- Advanced mode: Analysis window (Summary, Frames, CPU, Memory and disk, Graphics card, Inside the frame, Picture, Problems, Setup) with hoverable charts.
- Settings, All tools window, first-run question, Add build dialog.
- Plain WPF in `src/Ltl.App.Wpf/Ui` (XAML + code-behind); the Linux window (`src/Ltl.App.Avalonia`) uses the same files. Background deck pictures in `app/Deck`.
- The owner's direction (10 Dec 2026): no direct complaints; wants a fresh set of eyes and better ideas. Do not remove much; reshuffling is fine; ask him how specific parts should be done.

## Brand Commitments

Name "Leonida Test Lab". Plain, friendly English in the UI and docs (short sentences, no jargon, explain terms). GTA VI deck pictures in `app/Deck` used in the window.

## Evidence on Hand

Screenshots in `docs/img` (main, analysis, differs, settings, tools, first-run, share-pair, slider). Real results only; never invent benchmark numbers.

## Product Principles

1. Trustworthy numbers first: never let a pretty layout hide noise, failed runs or settings that did not apply.
2. Glanceable: the answer (which build is best, is it real) readable from across the room.
3. Simple by default, deep on demand (Simple vs Advanced mode).
4. Everything a person can do, an agent can do too.
