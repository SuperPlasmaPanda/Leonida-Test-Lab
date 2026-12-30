#!/bin/sh
# Puts the relay online in one go: the community board, anonymous stats and bug reports for Windows and Linux.
# Run from this folder, by the relay's owner, on a PC signed in to Cloudflare (npx wrangler login, once):
#     sh put-online.sh
# What it does, in order, and it stops at the first thing that goes wrong:
#   1. node test.mjs                    the relay's own tests
#   2. the database                     makes the tables and columns that are not there yet (so running this twice is safe)
#   3. npx wrangler deploy              the new relay goes live
# The website (site/) is not part of this: it is on Cloudflare Pages.
set -e
cd "$(dirname "$0")"
command -v node >/dev/null || { echo "Node.js is needed (on Pop!_OS: sudo apt install nodejs npm)."; exit 1; }
echo "1/3  The relay's tests"; node test.mjs
echo "2/3  The database"
# (columns before schema.sql: every CREATE in it is IF NOT EXISTS, so it leaves an older table as it is. A new database has no columns to add.)
names() { npx wrangler d1 execute ltl-results --remote --json --command "SELECT name FROM pragma_table_info('$1')"; }
has=$(names results); stats=$(names stats)
# (whether a table that is there lacks a column)
lacks() {
  case "$1" in *'"name"'*) ;; *) return 1 ;; esac
  case "$1" in *"\"$2\""*) return 1 ;; esac
}
column() {
  lacks "$has" "$1" || return 0
  echo "     adding: $1"; npx wrangler d1 execute ltl-results --remote --file="$2"
}
column changes migrate-changes.sql
column upscaler migrate-2.0.13-upscaler.sql
# (this one is in two tables, and either may have it already: each is asked for itself, not by migrate-3.0-system.sql)
system() { echo "     adding: system ($1)"; npx wrangler d1 execute ltl-results --remote --command "ALTER TABLE $1 ADD COLUMN system TEXT NOT NULL DEFAULT 'windows'"; }
if lacks "$has" system; then system results; fi
if lacks "$stats" system; then system stats; fi
column timing migrate-3.0.1-flights.sql
column parts migrate-3.2-parts.sql
npx wrangler d1 execute ltl-results --remote --file=schema.sql
echo "3/3  Going live"; npx wrangler deploy
echo "Done. The Labs' Share and stats switches now reach it; nothing is sent from a Lab where they are off."
