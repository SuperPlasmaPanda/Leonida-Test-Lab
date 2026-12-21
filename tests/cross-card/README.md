# The cost of drawing on one card and showing on another

The test game (`tests/linux-game`), full screen at 2560x1440 on the NVIDIA card, at three loads, three times each.

- **Linux:** `all.sh <name>` runs all nine and writes `<name>.txt`. It expects the test game in `g/` beside it, in `~/ltl-3.0-lab/crosscard`.
- **Windows:** `cross-card-test.cmd`, beside `testgame.exe` (`tests/linux-game/build.sh --windows <folder>`). `windows.py <results folder>` prints its files in the same words as Linux.

The PC must be unlocked, with no other window over the game.
