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

Every result and stats event says its system (`system`: `windows` or `linux`; none from a Lab before 3.0 means Windows). Linux and Windows results are never on one board: `system` is part of a setup's key (`results.js` SETUP), and the website has a Windows / Linux switch.

## Community results

The same worker also holds the community board (design: `docs/superpowers/specs/2026-12-20-community-board-design.md`):

- `POST /results`: one fair, uncapped timed run shared by a Lab with **Share my benchmark results** on (`src/Ltl.Core/Community.cs`).
  Checked by `results.js` (`validateResult`: only known fields, real-looking numbers), at most 300 a day per address,
  stored in the D1 database `ltl-results` (table: `schema.sql`). The Lab's random id is stored only as a salted hash.
- `GET /board?systems=all&groups=1`: the leaderboard as it is shown (`board.js`, the one place that works it out: which runs make a row,
  the average of every run in it, the rounding, what is newest), and the PC rows with their runs behind it. Public, cached 5 minutes.
  The website (`site/`) and the Lab's COMMUNITY tab show it as it is. `fixtures/board.json` is a made-up board all three are checked against.
- `GET /board?systems=all` (and plain `/board`, the Windows rows alone): one row per PC and setup, that PC's median. For a Lab up to 3.0.2
  and an older website, which average the runs themselves: they get what they always got.

Put the relay online first, then the website, then the Lab. A relay from before 3.2 refuses the benchmark ("unknown test"), and the Lab never
sends a refused result again; a locked deck spin it takes, but stores as one of the older version, for good. (Older Labs and an older website
work with the new relay.) A new website that gets no `groups` from an older relay works the rows out itself, as before (`WorkOut` in Community.cs, `group` in the website: both can go once the new relay is online for good), and an old one never asks for them.
A deck spin's length is part of its setup here (20 s and 44 s are never averaged together); an old Lab or website still puts them in one row.

Set up once: `npx wrangler d1 execute ltl-results --remote --file=schema.sql`, then `npx wrangler deploy`.

## Deploying from scratch

To deploy it once (the owner):

1. Make the labels on the repository: `auto-report`, `build-bug`, `kind-settings`, `kind-crash`, `kind-lab-error`, `user-bug`, `user-request`.
2. Make a fine-grained GitHub token: only this repository, permission **Issues: read and write**, nothing else.
3. In this folder:

       npx wrangler login
       npx wrangler kv namespace create REPORTS_KV      (put the id it prints into wrangler.toml)
       npx wrangler secret put GITHUB_TOKEN             (paste the token)
       npx wrangler secret put SALT                     (any long random text)
       npx wrangler secret put ADMIN_KEY                (any long random text, 16 letters or more: only for the /hide link below)
       npx wrangler deploy

   To take a PC off the board, open `<relay>/hide?pc=<its 8-letter code>&key=<ADMIN_KEY>` (`/unhide` puts it back). The key is in that
   address, and so in the browser's history: never share the link. Hide PCs one at a time, a minute apart: the list is kept in KV, which can
   hand out the list from before the last change for up to a minute, and that change is then lost.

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
