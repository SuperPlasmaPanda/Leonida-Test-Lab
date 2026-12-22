#!/bin/sh
# Puts the relay of the 3.0 Labs online in one go: the community board, anonymous stats and bug reports for Windows and Linux.
# Run from this folder, by the relay's owner, on a PC signed in to Cloudflare (npx wrangler login, once):
#     sh put-online.sh
# What it does, in order, and it stops at the first thing that goes wrong:
#   1. node test.mjs                    the relay's own tests
#   2. the 3.0 change of the database   adds the "system" column, only if it is not there yet (so running this twice is safe)
#   3. npx wrangler deploy              the new relay goes live
# The website (site/) goes online by itself when it reaches GitHub's main branch (.github/workflows/pages.yml).
set -e
cd "$(dirname "$0")"
command -v node >/dev/null || { echo "Node.js is needed (on Pop!_OS: sudo apt install nodejs npm)."; exit 1; }
echo "1/3  The relay's tests"; node test.mjs
echo "2/3  The database"
if npx wrangler d1 execute ltl-results --remote --json --command "SELECT name FROM pragma_table_info('results') WHERE name='system'" | grep -q '"system"'
then echo "     already has the 3.0 change"
else npx wrangler d1 execute ltl-results --remote --file=migrate-3.0-system.sql
fi
echo "3/3  Going live"; npx wrangler deploy
echo "Done. The Labs' Share and stats switches now reach it; nothing is sent from a Lab where they are off."
