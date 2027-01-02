# How to use the Leonida Test Lab

This guide is for version 4.0, on Windows and Linux. You don't need to know how to code.

The Test Lab does two things:

- It plays GTA VI builds. Every build you add is a card, and Play starts it. A "build" is a program that runs the game on your PC.
- It tests builds. One button plays the same scenes in every build, measures the fps, and shows which build runs best on your PC.

There are no game files in it. You need your own copy of the game.

What is in this guide:

1. What you need
2. Install it
3. The first start
4. Add a build
5. Your first test
6. Test more builds
7. Read the leaderboard
8. Compare two builds
9. Play
10. Share your results
11. See why a build is slow
12. Settings
13. Update the Test Lab
14. Let an AI use the Test Lab
15. When something goes wrong
16. Where everything is on your PC


## 1. What you need

- Windows 10 or 11 (64-bit), or 64-bit Linux.
- Your own copy of the game's Xbox Series files. The folder has `game_scarlett_master.exe` in it.
- Any graphics card from NVIDIA, AMD or Intel.
- Free space on the drive the Test Lab is on. 50 GB is a good start. A build takes about 1.5 GB, and its shaders 5 GB or more. Shaders are small programs for your graphics card, and each build has to make its own.

On Linux, only builds made for Linux work, such as nativ64. Windows builds don't run there.


## 2. Install it

Get the download from https://github.com/SuperPlasmaPanda/Leonida-Test-Lab/releases and take the newest version.

On Windows:

1. Download the file that ends in `.zip`.
2. Right-click it, pick "Extract All", and choose a folder on a drive with enough space.
3. Open `Leonida Test Lab.exe`.

On Linux:

1. Download the file that ends in `linux-x64.tar.gz`.
2. Unpack it in a folder on a drive with enough space.
3. Start `leonida-test-lab`.

Nothing gets installed. Everything stays in the Test Lab's own folder. To remove it, delete that folder. Your save and your results are in it too, so copy those first if you want to keep them.


## 3. The first start

1. The Test Lab asks "Where is your GTA VI game?". Press "Pick the game folder" and choose the folder that has `game_scarlett_master.exe` in it.
2. It shows your graphics card, your memory and your free space. A warning sign at the space means you have less than 50 GB free.
3. Press "Next".

You can change the game folder later in Settings (the gear at the top) > General.


## 4. Add a build

1. Press "Add build".
2. Do one of these:
   - Paste the link to the build's release page, or to its .zip file. GitHub, GTA Hub, Codeberg and some builds' own sites work.
   - Press "File..." and pick the .zip you downloaded, or the build's own program.
   - Press "Folder..." and pick a folder with a build in it.
3. Press "Add it". The download runs in the background, and the build shows up when it is ready.

You can also drop a folder, a .zip or a link on the window.

Good to know:

- Only add builds from people you trust. The Test Lab does not check a build for viruses.
- A build needs a folder of its own. The Test Lab doesn't take one that lies loose in Downloads or on the desktop.
- If you copy a build into `Data\Builds` yourself, it shows up about 20 seconds later. The round arrow beside "Add build" looks right away.
- "It is source code" is only for a build that has no finished download. The Test Lab then makes the program itself. It downloads the tools for that once (about 1.2 GB on Windows, 620 MB on Linux).
- Builds made with Hustler (Windows) make their program from your copy of the game. The Test Lab does that for you. If a part is missing, it says which one and where to put it.
- For some kinds of build the Test Lab first needs a small file that says how to start them. It asks you before it downloads that.

Put a build back that is gone from the internet: the Test Lab keeps the file each new build came as. Press "Add build" and pick it under "Or put a build back". These files take 20 GB at most. You can turn this off in Settings > Advanced. Builds you added before version 4.0 have no kept file.


## 5. Your first test

1. Open "Benchmark" at the top.
2. Click the build you want to test.
3. Press the big "Test" button.
4. On Windows, say yes when it asks for permission. This happens once each time you use the Test Lab. It is for the part that measures the fps.
5. Leave the mouse, keyboard and controller alone while the game is open. One key or click by accident is fine. If you go on using the game, the test doesn't count.

The rest happens by itself:

- The build makes its shaders. This takes minutes to hours, but only the first time. You see each step and, if the build tells it, the time left. "Stop" keeps what is done.
- The game runs the test once as a warm-up. That run is not counted.
- The game runs the test again, and this one counts. Both runs together take about 11 minutes.

The test has five parts: a city street by day, the same street at night, the deck of Jason's house, a road and the coast. Your fps is the average of the five.

Then you see your result:

- The big number is your fps. Higher is better.
- "In the slowest moments" shows how low the fps goes when the game has a hard time. If this is far below your fps, the game feels less smooth.
- Below that are pictures of the test, the fps in each part, what held the build back, and how other builds did on the same graphics card.

The buttons there let you test another build, test this one again, play it, or share the result. Your own save is never used in a test.


## 6. Test more builds

After your first test the leaderboard is there, and the page shows more as you test more builds. To see everything at once, go to Settings > General and set "Benchmark page" to "Full".

1. Open "Benchmark" and press "Run a test".
2. Pick the build.
3. Pick the number of runs. 1 is fine for a first look. Use 3 if two builds are close. One run takes about 5 minutes, and a warm-up comes first.
4. Leave "Community test" ticked if the result may go on the results website. Chapter 10 explains it.
5. Press "Queue it".

You can queue several tests, and they run one after another. "Pause" stops the next one from starting. "Skip" ends the one that is running. If you play a game, the tests wait until you close it. With only one screen, the game covers the Lab: hold Esc for 2 seconds. That stops the test, pauses the waiting ones and brings the Lab back. Don't just tap Esc: in some builds that opens the game's menu, and an open menu ends the test. If holding Esc does nothing (on many Linux desktops the Lab can't see the key), click the Lab in the taskbar, then press "Stop".

"More options" has the rest: a name for the test, Series X or Series S, saved presets and extra settings. You don't need it for a normal test.

For numbers you can trust:

- Close your browser and other heavy programs first.
- Compare builds on the same PC only.
- A difference of 2 to 3% between two runs is normal.

What is the same in every run: the cars, people, traffic lights, wind, clouds, time, weather and camera. Motion blur is always off, and there is no fps limit.

- This works in every build the Lab supports, on Windows and Linux. If a run can't show that all cars and people were there, it isn't counted and the Lab says why. PengVIn needs one small file of ours first: put "pengvin-run" from the folder tools/pengvin of our GitHub page beside its program, make it executable (chmod +x pengvin-run), then add its folder.
- Some builds can't run the whole test. Those are tested on the deck only, and the window says so.


## 7. Read the leaderboard

There is one row for each build, with the fastest at the top. The best number of a column is orange. A build you tested on both Windows and Linux has a row for each.

- FPS: the average of all counted runs of that build at its newest picture settings. Runs at another size stand below it, marked.
- 1% low (called "Slowest" at first): 99 of 100 frames were at least this fast.
- Stutters: how often a frame suddenly took much longer than the ones before it.
- CPU total (on a test's own page and in Compare): the CPU work for one frame, all threads of the game added up. Lower means the build needs less CPU. Compare it only between tests on the same PC.
- Game update (same places, new benchmarks only): how long the game's own update of a frame takes. When it is nearly as long as the whole frame, a faster graphics card won't help.
- Runs: how many runs were counted. "See every run" (in advanced mode the arrow) shows each run and its five parts.

Click a build to see more of it. The graph shows its fps through the benchmark in orange, and another build's in gray. Each line down is where the next part starts, with the part's name and fps at the top. A white dot is a stutter.

Press "Open page" to see everything about that build on one page: its newest film, its fps, the fps of each version you tested with the same settings, and its fps through the benchmark with a picture of each part. Click a stutter on the graph and the film plays from a second before it. Click anywhere else on the graph to see that place. The film is there if you ticked "Film one more run" in the Benchmark window. "Back" or Esc takes you back to the leaderboard.

What you can do here:

- Hold the mouse over something to see what it means.
- Tick "Show older versions" above the list to see the older versions you tested too. Without it, only the newest version of each build is there.
- Click a column's name to sort by it.
- Right-click a row to play the build, test it again, write a note, or put it away with "Archive".
- Press "Share" above the leaderboard for a picture of it. It is copied, so you can paste it into a chat.

Results from before version 4.0 stay on your PC, but they aren't on the leaderboard. The old test was different, so the numbers can't be compared.

A run doesn't count when something in the test went wrong, for example when cars or people are missing or the wheels of the cars stand still. The Test Lab says why, and the numbers stay off the leaderboard.


## 8. Compare two builds

1. Click a build on the leaderboard and press "Compare". It becomes A.
2. Pick another one from the list. It becomes B.
3. Read the numbers side by side. The Test Lab also says if the difference is real or too small to tell.

In advanced mode, click one build and then another instead. "Clear" takes both out. Below the numbers:

- "Fair A/B test" is the best way to be sure. It runs both builds in turns (A, B, B, A), three times each. That takes about half an hour.
- "Pictures" puts both pictures over each other with a line to drag. A faster build that looks wrong isn't better.
- "Make a video" makes one video of both builds side by side, with their fps and a graph. Both need a filmed run first: tick "Film one more run" when you test them. Windows only.
- For a closer look at the picture, press "..." at the top of the Benchmark page, then "Picture quality". The game goes to fixed spots and takes a 4K picture of each, with the same cars, people, hour and weather in every build. Nothing is timed there.
- "Share" makes a picture of the comparison.
- "Copy" copies the numbers as text.
- "Export" saves every number in a file.


## 9. Play

1. Open "Play" at the top.
2. Click a build.
3. Press the big "Play" button.

You play with your own save and controller. The game skips the videos and start screens. The first time, your save starts as a copy of the test's save. After that it is yours, and tests never touch it.

- "Warm up" makes a build's shaders before you play, so the game stutters less at first. It can take minutes to hours. You can stop it and go on later. Not every build can do this.
- When you add another version of a build you have, press "Copy from ..." on its Play page. It gets a copy of the shaders, Play settings and note, so fewer shaders have to be made. Once it works, "Remove ..." takes the old version away if you want that. You are asked first, and your results and saves stay.
- "Saves" goes back to an older version of your save. The Test Lab copies your save before a game starts and after it closes, and keeps the last 10 copies and one a day for the 7 days before. Close the game, press "Saves", then "Go back" beside the version you want. The save you have at that moment is kept too, so you can return to it. Your builds share one save, so going back changes it for all of them.
- A build without shaders in the Lab first gets a copy of those your PC already has, from when you started it without the Lab or from another version of it. That happens by itself when you press Play, Warm up or start a test. The copy takes a moment. If the Lab finds none, it asks whether you want to select a folder or start from scratch. To pick a folder later, click "Shaders" on the Play page, then "Use shaders from another folder…", and pick the folder of the other copy.
- The settings are below the Play button: picture size, upscaler, frame generation, HDR, motion blur and more. You only see what the build has. "Reset all" puts everything back.
- "Settings of all builds" shows the settings of every build side by side. Pick one there, and every build that has it gets the same.
- "Picture shape" offers 4:3 and wider in builds that can really draw it. Tests always stay at 16:9.
- Live numbers in the game: press the ~ key. It switches between a small strip, a full panel and off. You can pick another key in Settings > Overlay.
- After a crash, press the "..." button of the build and pick "Last session". It shows the last two minutes.
- Right-click a build to pin it, rename it, hide it, make a desktop shortcut or delete it.


## 10. Share your results

The results website shows how builds run on other people's PCs: https://leonidatestlab.online

- "Community test" is ticked for new tests. After your first one the Test Lab asks if it may share them. Nothing is sent by itself before you say yes.
- What is sent: the build and its settings, the numbers, your graphics card, processor, memory, driver and system version, and a random number for your Test Lab. "See what is sent" shows it exactly.
- What is not sent: your name, folders, saves, pictures and logs.
- To keep one test to yourself, untick "Community test" before you queue it.
- To change your answer, go to Settings > Sharing.

A Community test records less about your graphics card. Untick it when you want to find out why a build stutters.


## 11. See why a build is slow

1. Go to Settings > General and set "Benchmark page" to "Advanced".
2. Right-click a build on the leaderboard and pick "Analysis...".
3. Start with "Summary". It says in words what held the build back.

"CPU total" is the processor's work for one frame, added up over all threads of the game. Lower means the build needs less of it. Compare it only between tests on the same PC.

The other pages show the frames, processor, memory, graphics card and problems of that run. Hold the mouse over a chart for the exact numbers.

You can also give the results to an AI. On the Benchmark page, press "..." at the top, then "Results..." > "Copy the report", and paste it into a chat.


## 12. Settings

Press the gear at the top. Every choice is saved right away. The "?" beside a setting says what it does.

- General: your game folder, how much the Benchmark page shows, a sound when tests are done, updates.
- Benchmarks: the number of runs, the warm-up, the rounds of a Fair A/B test.
- Playing: go straight into the city, and minimize the Test Lab while you play.
- Overlay: the live numbers over the game, and their key.
- Sharing: your results, bug reports and anonymous stats. All of these are off until you say yes.
- Advanced: kept downloads, AI programs and extra tools.


## 13. Update the Test Lab

Go to Settings > General and press "Check for updates". The Test Lab also looks once a day by itself, and shows "Update" at the top when there is a new version. Your builds, results and settings stay.

If you come from 2.0, it restarts twice. That is normal.

You can also do it by hand: close the Test Lab and unzip the new version over the old folder.

Don't open the same folder with version 3.1 or older after that. Old and new results would get mixed.

### Go back to the version before

From version 4.1 on, the Test Lab keeps the version it replaces. Your builds, settings and results stay when you go back.

- The new version doesn't open: wait a moment. The Test Lab asks if you want to go back. Press "Yes".
- No question comes: open the file with "go back to" in its name. It is in the Test Lab's folder, beside the program.
- The new version opens, but you don't like it: press "..." at the top right, then "Go back to ...".

The kept version takes about 100 MB. The next update replaces it with a newer one.

Version 4.0.2 and older kept nothing. If you updated from one of those, the Test Lab downloads the old version again when you go back. If the new version can't start at all, download the old one from https://github.com/SuperPlasmaPanda/Leonida-Test-Lab/releases and unzip it over the Test Lab's folder.


## 14. Let an AI use the Test Lab

An AI app can run tests for you, read the results and explain them. You type what you want in normal words. The app has to support "MCP", which is the way AI apps use other programs.

- Google Antigravity: free plan with a weekly limit. The easiest free choice. Needs a Google account.
- LM Studio: free, no limit. The AI runs on your own PC, so it needs a strong graphics card. It makes more mistakes than the big ones.
- ChatGPT desktop app (Codex): OpenAI lists MCP for its paid plans (Plus and higher), not for the free one.
- Claude Code: needs a paid plan. This is the one the Test Lab has been used with so far.

The steps for Antigravity, LM Studio and ChatGPT come from their makers' websites (December 2026). We haven't tried the Test Lab with those apps yet.

### Before you start

1. Open the Test Lab and leave it open. Tests only run while its window is open.
2. Go to Settings > Advanced and press "Copy" beside "Setup for AI programs". This copies a few lines with the right folder of your PC already in them.

If you move the Test Lab to another folder later, copy the lines again.

### Google Antigravity (free)

1. Install Antigravity from https://antigravity.google and sign in with your Google account.
2. Open Plugins > Installed and find "MCP Servers".
3. Press "Copy Config File Path". This opens a file called `mcp_config.json`.
4. If the file is empty, paste the lines from the Test Lab into it and save. If there is already something in it, ask Antigravity: "Add this MCP server to my mcp_config.json and keep what is there", and paste the lines below that.
5. Close Antigravity and open it again.

If you don't see "MCP Servers", go to Settings > General > Interface Layout and pick "Software Engineering".

### LM Studio (free, runs on your own PC)

1. Install LM Studio, version 0.3.17 or newer, from https://lmstudio.ai
2. Download a model that has a hammer sign. That means it can use tools.
3. When you load the model, set "Context Length" to 32,000 or more. The Test Lab's list of tools alone fills about 15,000.
4. Open the "Program" tab on the right, then Install > Edit mcp.json.
5. If the file has no servers in it yet, replace everything in it with the lines from the Test Lab, and save.

The model uses your graphics card, and that lowers the fps in a test. So let it queue the test, then eject the model in LM Studio. Load it again when the test is done, and ask for the result.

Write this in your first message to a small model: "Don't open lab_guide, it is too long for you."

### ChatGPT desktop app (paid)

1. Open Settings > MCP servers and press "Add server".
2. Name it `leonida-test-lab` and choose "STDIO".
3. As the command, give the full path of the Test Lab's program, for example `C:\Games\Leonida Test Lab\Leonida Test Lab.exe`. As arguments, give `agent` and `mcp`.
4. Save it and press "Restart".

### Claude Code, Cursor and VS Code

Open the Test Lab's folder in the app. It finds the Test Lab by itself, and may ask if you trust it.

### Claude Desktop and other apps

Open the app's MCP settings and paste the lines from the Test Lab. In Claude Desktop that is Settings > Developer > Edit Config. Then close the app fully and open it again.

### Check that it works

Type this:

    Use the Leonida Test Lab. Is its window open, and which builds do I have?

The AI should name your builds. If it asks whether it may use a tool, say yes.

### Things you can ask

    Use the Leonida Test Lab. Read lab_guide first. Test my newest build with 3 runs and tell me
    if it is faster than the best one on my leaderboard. Wait 50 seconds at a time.

    Why does this build stutter? Look at its last test and explain it in simple words.

    Which of my builds uses the least memory?

    Test all my builds, one after another, and make a list from fastest to slowest.

"Wait 50 seconds at a time" is there because some apps give up when one step takes too long. The test itself goes on.

### Good to know

- On Windows, you still have to say yes to the permission question at the first test.
- The AI can start games and tests, and change the Test Lab's settings. Ask it to tell you first if you don't want that.
- "Let AI agents test while I'm away" in Settings > Advanced makes the AI's tests wait until nobody has touched the PC for 10 minutes. They stop when you come back, and run again later.
- An AI can send results to the website only while "Share my benchmark results" is on in Settings > Sharing. Its guide tells it to ask you first.
- `AGENTS.md`, in the Test Lab's folder, is the full guide for the AI itself. You don't have to read it.


## 15. When something goes wrong

- The first start of a build takes very long. It is making its shaders. That can take hours, but only once.
- A test "didn't count". The window says why. Most often the game closed, or someone touched the mouse or keyboard. Press "Try again".
- A test failed and you don't know why. Press "Send this report" below the reason. It sends the report about that one test, and nothing is sent until you press it. The short code beside the reason, such as E11, is all we need if you would rather just tell us.
- Tests don't start. Look for a Windows permission question, close any game that is running, and see if the tests are paused.
- The game closes with "device removed". The graphics card's driver stopped the game, often because the card's memory was full. Pick a lower resolution, or close other programs.
- The game closes while loading. The PC may be out of memory. Close your browser and other big programs.
- The disk is nearly full. No test starts with less than 5 GB free. On the Benchmark page, press "..." at the top, then "Results..." > "Clean up space...".
- A build doesn't show up. Press the round arrow beside "Add build". On the Play page, "Show hidden builds" brings back the ones you hid.
- An AI app doesn't find the Test Lab. Copy the lines again from Settings > Advanced, then close the app fully and open it again.
- Something else is wrong with the Test Lab. Press the bug button at the top and write what happened. Reports are public on GitHub. They hold your PC's parts, the last lines of the Test Lab's and the game's logs, and after a crash also what led up to it. Your name and folders are taken out, and your saves and pictures are never in them.


## 16. Where everything is on your PC

All of it is in the Test Lab's folder. On Linux it is the same, with `/` instead of `\`.

- `Settings.txt`: your settings.
- `README.txt`: this guide.
- `AGENTS.md`: the guide for AI apps.
- `Data\Builds`: your builds.
- `Data\My save`: your own save.
- `Data\Save backups`: the last versions of your save, one .zip each. They are on the same drive as the save, so copy them somewhere else too if you want to be safe when the drive breaks.
- `Data\Results`: every test, with its numbers, pictures and logs. `Report.md` has all of it in one file, and `results.csv` opens as a table.
- `Data\Cache`: the shaders of your builds.
- `Data\Kept downloads`: the files your builds came as.
- `Data\Benchmark save`: the save every test starts from. Don't change it.

The Test Lab goes online only to get builds and updates, to show the results website, and to send what you said yes to.
