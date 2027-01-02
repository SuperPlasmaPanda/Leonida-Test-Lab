# Saved bug reports (regression tests)

Each file here is a bug report as the Lab sends it (`kind`, `check`, `build`, `asked`, `proof`: the log lines that
proved it) plus what the settings check must say about it once the bug is fixed:

    "expect": { "<check name>": true | false | null, ... }     true: took effect, false: did not, null: can't tell
    "expect_said": "<text>"                                    optional: words the check's reading must contain

`asked` is the report's comma-separated `KEY=value` list; `proof` is read as the game's log. To keep a fixed report
from coming back: copy its JSON from the GitHub issue (or `Results\Internal\reports\sent`) into this folder, add
`expect`, and build, then name the file at its report in `tests/reported-bugs.txt`. The files are built into the program; `tests\regression.ps1` runs them all (step "saved bug
reports"), with the scrubber's and the start-up self-test's checks.
