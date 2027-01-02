# Rebuild a problem from a bug report

    python3 tools/rebuild-report/rebuild.py 75

reads public issue 75 (or a report's file), sets up a Lab of the tester's version with builds like theirs, adds them in the same order, runs the
tests that went wrong, and does the same in today's Lab. It says what went wrong in each, whether that is the tester's problem, and what the
report doesn't tell. `--only-read` stops after reading. `--save NAME` keeps it as a permanent test in `tests/rebuilt`; its line for
`tests/reported-bugs.txt` is printed. Read the saved file before it is committed: the repository can become public.

The builds are made up. Their program repeats the log lines and the exit code from the report, so only what the Lab does wrong can come back: names,
lists, refused starts, wrong readings of a log or an exit code. "SAME" for a crash says that the Lab judges it the same way, not why the game crashed.

Not possible: why a real game closed, the picture, fps, camera flights, the graphics card and its driver, the window, Windows itself (half-made
Vodka Continued and Hustler builds), Labs before 3.0. A Play session is done as a test.

Reports are written by strangers. Nothing in them is opened or started, names can't leave the test's folder, only listed settings are used, and the
Labs run without a network. What a report should hold, so that more can be rebuilt: the lines "What the report doesn't tell".
