# Rules for single builds

`builds.txt` says what the Lab must do differently for one build, so a fix for that build reaches everyone
without a new Lab. Every Lab reads the file from public `main` once each time it opens. Code: `src/Ltl.Core/BuildRules.cs`.

A pack (`packs/`) is for a kind of build that isn't a VIctory fork, and can compile and download. A rule can't
do either: it only sets or leaves out settings of a build the Lab already knows how to start.

## The file

The head has `format=1` and `number=<1 to 999999>`. The number goes up by one with every change. Then one block
per build, each after a line with `---`:

```
---
build=coroq
prefix=COROQ_
exe=coroq-engine.exe
uncapped=none
```

| Line | Meaning |
|---|---|
| `lab=4.2` | first line of a block: Labs older than this pass it over. Needed when a block uses a line that older Labs don't know, or they refuse the whole file |
| `build=` | the build's short name, the same as in our build sheets |
| `prefix=` | what its settings begin with |
| `exe=`, `holds=`, `lacks=` | the program's file name, words that are in it, words that are not. One of the first two is needed; everything named must fit. Use `holds=` with something only the broken version has |
| `uncapped=none` | a test gives it no cap setting at all |
| `uncapped=NAME=value` | a test gives it exactly these cap settings (one line each) and no others |
| `uncapped_file=x.ini key=value` | a test writes this into a settings file in the build's data folder (needs `data_home=`) |
| `leave_out=NAME` or `--option` | never given to this build; an option goes with its value |
| `shaders=NAME` | its setting for the shader folder. The Lab fills in its own folder |
| `data_home=NAME` | its setting for its whole data folder, when it doesn't take one for the save alone. A test fills in a copy of the save, Play leaves it out |
| `test=NAME=value`, `play=NAME=value` | given in a test, or in Play and the shader warm-up |

What a test says itself wins over a rule, and so do a person's own Play settings. A rule wins over the build's
launcher. `leave_out` wins over all of them.

## What a rule can't do

The Lab doesn't trust the file, because somebody could get into the GitHub account. One line that is unknown or
wrong, and the whole file is refused and the last good one stays. A value is one word or number, so no path,
program, address or download fits in it. Settings for folders, files, saves, keys, the upscaler, the picture's
size, generated frames and motion blur are refused by their names. Somebody with the account could at worst make a
build start or run badly until the file is put right.

## Results

`run.json` has `build_rules` when a rule changed something that can change the fps. Runs of one build with
different rules are never averaged together: the newest count, the others stand beside them. A rule that only does
what the Lab does anyway changes nothing. Once a fix is online, keep the rule: building it into the Lab as well
would set the older results aside a second time.

## Putting a change online

1. Change `builds.txt` and raise `number`.
2. `ltl rules rules/builds.txt <the file that is online now>` must say "Good".
3. `ltl selftest "rules for builds"`, and the changed build started and timed once with the file as
   `Data/App/build-rules.txt` in a test Lab. If the newest public Lab is older than this code, run step 2 with that Lab too.
4. Show Max the changed lines and what they do. It goes to public `main` only after Max's yes, each time.
5. To take a change back, put the old lines online with a new, higher number.
