# Bug-report relay

A small Cloudflare Worker between the Test Lab and GitHub. A Lab with **Settings > Send bug reports** on posts each
report here (`src/BugReport.cs`); the relay files it as a GitHub issue on `SuperPlasmaPanda/Leonida-Test-Lab`, so no
PC holds a GitHub key.

What it does with a report:

1. Refuses anything that is not a report: wrong shape, unknown kind, over 16 KB, more than 5 log lines.
2. Scrubs it again (paths, emails, network and MAC addresses, Windows account ids), whatever the Lab already did.
3. Limits one address to 20 automatic reports and 30 written with the bug button a day, counted apart. Only a salted hash of the address and the day is kept, for a day.
4. Looks for an open issue labelled `auto-report` whose body holds the report's fingerprint
   (Lab version + check + build name and version). Found: adds a "seen again" comment the first time a new PC sends it,
   with how many PCs have seen it (PCs are counted by a hash of the Lab's random id). Not found: opens a new issue
   titled `[auto] <build>: <check>`, labelled `auto-report` and `kind-<settings|crash|lab-error>`.

The Lab reads the issues back (public API, no token): a closed issue tells the person who reported it that it was
fixed (label `fixed-in-<version>`, or the milestone, says in which version), and an open issue labelled `build-bug`
puts a "Known bug" tag on that build's Play card.

## Not deployed yet

To deploy it once (Max):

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
