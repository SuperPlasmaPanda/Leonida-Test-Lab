> **The only relay folder: deploy from here.** Merged 20 Dec 2026: the repo's relay (camera flights need frame_hist, the upscaler field from the Intel Arc work; no card-names kind: the owner had it taken out), the live one (sameNames, stats.js and /stats), and the board's `changes` (*). Run `node test.mjs` before `npx wrangler deploy`; the database needs `migrate-changes.sql` once.

# Bug-report relay

A small Cloudflare Worker between the Test Lab and GitHub. A Lab with **Settings > Send bug reports** on posts each
report here (`src/Ltl.Core/BugReport.cs`); the relay files it as a GitHub issue on `SuperPlasmaPanda/Leonida-Test-Lab`, so no
PC holds a GitHub key.

What it does with a report:

1. Refuses anything that is not a report: wrong shape, unknown kind, over 256 KB, more than 5 log lines or 12 logs. A text that is only too long is cut.
2. Scrubs it again (paths, emails, network and MAC addresses, Windows account ids), whatever the Lab already did.
3. Limits one address to 20 automatic reports and 30 written with the bug button a day, counted apart. Only a salted hash of the address and the day is kept, for a day.
4. Looks for an open issue labelled `auto-report` whose body holds the report's fingerprint
   (Lab version + check + build name and version). Found: adds a "seen again" comment the first time a new PC sends it,
   with how many PCs have seen it (PCs are counted by a hash of the Lab's random id). Not found: opens a new issue
   titled `[auto] <build>: <check>`, labelled `auto-report` and `kind-<settings|crash|lab-error>`.

The Lab reads the issues back (public API, no token): a closed issue tells the person who reported it that it was
fixed (label `fixed-in-<version>`, or the milestone, says in which version), and an open issue labelled `build-bug`
puts a "Known bug" tag on that build's Play card.

## Linux Labs (3.0)

**To put the 3.0 relay online: `sh put-online.sh` in this folder** (after `npx wrangler login` once). It runs the tests, adds the tables and columns the database does not have yet, and deploys. The new relay needs them: without them it stores no result.

Every result and stats event says its system (`system`: `windows` or `linux`; none from a Lab before 3.0 means Windows). Linux and Windows results are never on one board: `system` is part of a setup's key (`results.js` SETUP), and the website has a Windows / Linux switch. Made 21 Dec 2026 on the Linux side copy (`~/ltl-3.0`) and tested with `node test.mjs`; **not deployed**. To put it online (the owner's step): copy `results.js`, `stats.js`, `schema.sql`, `test.mjs` and `migrate-3.0-system.sql` into the deploy folder above, run the migration once (`npx wrangler d1 execute ltl-results --remote --file=migrate-3.0-system.sql`), then deploy the worker and the site.

## Community results

The same worker also holds the community board (design: `docs/superpowers/specs/2026-12-20-community-board-design.md`):

- `POST /results`: one fair, uncapped timed run shared by a Lab with **Share my benchmark results** on (`src/Ltl.Core/Community.cs`).
  Checked by `results.js` (`validateResult`: only known fields, real-looking numbers), at most 60 a day per address,
  stored in the D1 database `ltl-results` (table: `schema.sql`). The Lab's random id is stored only as a salted hash.
- `GET /board`: one row per PC and setup (that PC's median), public, cached 5 minutes. The website (`site/`) and the
  Lab's COMMUNITY tab both read it and show the middle of the PCs (`groupBoard`).

Set up once: `npx wrangler d1 execute ltl-results --remote --file=schema.sql`, then `npx wrangler deploy`.

## Deploying from scratch

To deploy it once (the owner):

1. Make the labels on the repository: `auto-report`, `build-bug`, `kind-settings`, `kind-crash`, `kind-lab-error`.
2. Make a fine-grained GitHub token: only this repository, permission **Issues: read and write**, nothing else.
3. In this folder:

       npx wrangler login
       npx wrangler kv namespace create REPORTS_KV      (put the id it prints into wrangler.toml)
       npx wrangler secret put GITHUB_TOKEN             (paste the token)
       npx wrangler secret put SALT                     (any long random text)
       npx wrangler deploy

4. Put the address it prints into the Lab's `Settings.txt` as `ReportRelay=https://ltl-report-relay.<you>.workers.dev`
   (or ship it as the default in a release).

## Test

    node test.mjs

checks the scrubber, the shape check and the issue's title and body.

## Anonymous stats (POST /stats)

A Lab whose person said yes to **Share anonymous stats** (asked once beside the bug reports, or Settings) posts small
events in batches of up to 50 (`src/Ltl.Core/Stats.cs`, `stats.js`): crashes, shader warm-ups, Play sessions with their settings,
stutter causes and most video memory per run, and Lab steps that went wrong. Every text is scrubbed again; only a salted
hash of the Lab's random id is kept. They go into the `stats` table of the same D1 database as the community results.

To turn it on (the owner, once): add the table, then deploy.

    npx wrangler d1 execute ltl-results --remote --file=schema.sql
    npx wrangler deploy

To read them, for example crashes by build and card:

    npx wrangler d1 execute ltl-results --remote --command "SELECT build_name, build_version, gpu, driver, json_extract(data,'$.cause') cause, COUNT(*) n, COUNT(DISTINCT pc) pcs FROM stats WHERE kind='crash' GROUP BY 1,2,3,4,5 ORDER BY n DESC"
