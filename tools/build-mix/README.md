# Many builds in one Lab

`mix.py` adds 35 made-up builds to one Lab, by zip, by folder and by program, in different orders. Their folders look like those of real
builds, and some are made to clash: same folder names, two versions of one build, "fork 2" beside "fork\2". It then checks that every build is
still there, under its own name, with its own cache and results. `python3 tests/reported-bugs.py` runs it, 3 orders, before every release.

    dotnet build src/Ltl.Cli
    python3 tools/build-mix/mix.py src/Ltl.Cli/bin/Debug/net10.0/linux-x64/ltl --seeds 8

With `--from <older ltl>` the builds are added by that version first and the Lab is then updated. Build the last versions for it:

    git worktree add /tmp/old-4.0.1 v4.0.1 && dotnet build /tmp/old-4.0.1/src/Ltl.Cli

`--seeds` is the number of orders for each. Each round prints "ok" or "BAD" with what is wrong. One takes about a minute.

Each round also moves and renames build folders afterwards: a build keeps its name, settings and results by its own ID.
