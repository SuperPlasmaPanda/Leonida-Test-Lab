# Every popular build started before a release

`check.py` unpacks the zip of a release into a Lab of its own on Max's PC, starts each build of `builds.json` with Play and in one short benchmark,
closes it again and says OK, LOOK or BROKEN with the reason. The top of the script has the commands and what is never touched.

It asks four things, and takes the answer from what the game did:

- **Does it open?** A picture comes, and it stays open until it is asked to close.
- **Is the cap the chosen one?** The frame rate itself, in Play at 40 and Off, and in the benchmark. A log can say "unlocked" while 60 holds it (Coroq 1.6.1), and a free build can run near 60 by itself: held frames are all alike.
- **Did the settings apply?** The Lab's look at the game's log, and a picture size no build has by itself.
- **Are finished shaders reused?** The shader folder must hardly grow.

A build is never started where it lies, because the Lab writes into a build's folder during a test: it is copied to `check-builds\builds` first and that copy is
deleted afterwards. The check refuses to start anything outside its own folder.

One line of `builds.json`: `name`, `folder`, `prefix` of its settings, `shaders` (its finished ones, only read). If needed: `add` "exe" with `exe`, `shaders_to` (the Lab's
name for its shader folder), `launcher_settings` (the settings.ini of the build's own launcher, in a copy of the build: best with an odd cap such as 50),
`ceiling` (a limit of the build's own that no setting lifts), `settings` (more for the benchmark), `minutes`, `stand_in` (a fake from tools/fake-builds: it can't fly, so only its starts are judged; `launcher_settings` is then its own fake launcher's).

# Does the new Lab measure the same?

`check.py --zip NEW.zip --old OLD.zip --out FOLDER` also compares the two Labs (`same.py`, its top says how sure the answer is). If the files that measure and
everything the game is started with are the same, there are no long runs. Else one benchmark in each Lab decides, and two more pairs if they differ. Those runs are timed:
line 2 of pc-turn.txt says so, and nothing else may run on the PC.

Only the comparison, with one build: `check.py --zip NEW.zip --old OLD.zip --out FOLDER --same-only "Nerr 7.3"`. With `--earlier` and a first pair that is already flown, two more pairs
follow (new, old, old, new). Same means then: all three pairs within 1.4 % average and 4.2 % slowest 1 %, and the two new ones alone within 1.7 % and 5.1 %.
