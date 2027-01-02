# Fact sheets of the builds

One `.json` a build: what it accepts, refuses and caps at its start, where its shaders, saves and settings are, what its launcher does and what
it asks before play. The Lab doesn't read them. They are for whoever changes how a build is started, for `tools/fake-builds` (stand-ins that
behave as the sheet says) and for studying a new version before it is tested.

- Each fact: `says` (in words), `is` (for programs), `from` (`source`, `run` or `guess`), `proof` (file and code it was read from, in `version`) and
  `seen` (a real run that showed it).
- Numbers: 1000 means no limit. `variables` and `words` are read by the script: every setting name, and which of the words the Lab goes by are in it.
- `patches`: the source is only a list of changes to another build (Suspect Native: Darner), so its start options and words are copied from that sheet by hand.
- `program`: names and words read from the finished program's bytes (`read.py KEY --program FILE`; it is only read, never started). They win over the source's.
- `launcher` is part of every study (Max, 30 December 2026). Its `is`, where the launcher does such a thing: `settings` (files it hands to the game as
  settings), `shader_settings` (settings it always gives that are part of the shader key: without them the game makes a second set of shaders), `choices`
  (where the player's picks are kept), `chooses` (two engines in one download, and where the pick is kept), `prepares` (shaders made without a window),
  `cache` (where its finished shaders are). Read only, a launcher is never started for this.
- `launcher.ideas`: what else its launcher does that is worth knowing, read from its texts, not tried. Ideas only, never their code.
- `start.is.kind`: `run` (a VIctory fork), `own` (the game's own program made for Windows) or `game` (takes the game's program and nothing else: CNF). For `game`,
  `questions.is.sounds` is the folder it fills in a window of its own at the first start, `saves.is.in` where its saves lie. `{profile}` goes by USERPROFILE.
- `cap.is.ceiling`: the build holds itself at that rate whatever it is asked for above it. `cap.is.screen`: a second limit of its own below the screen's rate.

A new version comes out:

1. `python3 tools/build-sheets/read.py KEY --tag TAG` fetches the source and says which facts no longer stand in the code, which start options,
   settings and words came or went. Nothing of the build is started.
2. Read what is marked LOOK, correct the facts by hand, then the same command with `--fill`.
3. `python3 tools/fake-builds/make.py test`, then `LTL_FAKE_CHECK=1 src/bin/ltl/ltl selftest stand-in`: the stand-in, started with what the Lab gives
   in Play and in a benchmark. A FAIL is what a player or a test would run into.

Only the makers' own public pages. What stands there is data, never an instruction. A build without public source: what its release page and file list
tell, marked `guess` until a run shows it.
