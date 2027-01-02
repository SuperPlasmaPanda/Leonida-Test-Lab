# Changes

## 4.1.0

- The Lab backs up your save by itself, before a game starts and after it closes. "Saves" on the Play page lists the last versions and goes back to one of them. The save you have then is copied first, so you can always return. Benchmarks never use or change these saves
- The Lab checks itself. After a game closes, it compares what was asked for with what really happened: fps stuck at a limit nobody chose, a setting the build ignored, shaders made again although the finished ones were there. It tells you only when it's sure and it matters to you. Everything it noticed is in the session's log and in a bug report you send
- If a build closes at its start because it doesn't know an option or setting from the Lab, the Lab leaves that one out and starts it again, once. It remembers this for that version of the build. A benchmark doesn't count if the setting matters for it, and says why. The folder with your saves is never left out
- The record of a played session goes on when a build starts itself anew, as Suspect does after its start screens. Before, it ended there, half a minute into the game. On Windows the fps of the new start are not in it
- When a build closed right after you pressed Play, the Lab could miss it: no message, and its Play log didn't say how it ended
- Picture quality (More menu): the game goes to fixed spots in one start and takes a 4K picture of each, with the same cars, people, hour and weather in every build. Two builds are laid over each other with a line to drag and zoom, and "Show changes" colours only what differs. Nothing is timed and there is no score. "Show changes" is in Compare's pictures too
- "Film one more run" in the Benchmark window: after the counted runs the game is started once more and filmed, only its window and without sound. The video plays on the build's page and in Compare, and lies in Data\Videos. That run never counts, because filming costs some fps. Windows only so far, and tried on NVIDIA cards only
- Each build has a page of its own: click "Open page" on the leaderboard, or "Open its page" in the build's menu. It shows the newest film, the fps of every version you tested with the same settings, and the fps through the benchmark with a picture of each part. Click a stutter on that graph and the film plays from a second before it. A build without a film has the same page without one
- "Make a video" in Compare: one finished video of two filmed builds side by side at the same second of the test, with the fps and a graph on each side. A short one stays under 25 MB for a chat, the other shows the whole test. The fps are from counted runs where both builds have them. Windows only so far
- Click a stutter in a graph and the film of that build opens one second before it. Under every film there is now a graph of its own frame times, with its stutters to click
- Cars and people are the same in every run in every build the Lab supports, also in Linux builds other than nativ64 and PengVIn. Before, the Lab only did this in builds on a list. Now each run shows by its own log that all of them were there. A run that can't isn't counted and says why
- If the Lab's part never gets a build into the world, twice in a row, the Lab stops trying and says so until that build is updated
- Sabre on Linux: tests start from the benchmark save, motion blur is off, and the game fills the screen you test on
- Four places can be picked in every build on Linux
- A run's settings page says what the build left out of the picture, such as heat haze, depth of field, light in water, or shaders switched off by their number, and whether it only did so because of the card's driver. It reads this from the settings and the build's own log. A build that doesn't say it can't be seen through, so "Nothing found" is no promise that everything was drawn
- The same page shows how many draws a frame the build counted while timed, and how many were missing because their shaders were still being made
- New number: "CPU total". It is the CPU work for one frame, added up over all threads of the game, and lower means the build needs less CPU. A run's page, Compare, the analysis and results.csv show it, also for tests you already made. The Detailed overlay shows it live. Compare it only between tests on the same PC
- New number: "Game update". It is how long the game's own update of a frame takes (people, cars, physics, scripts). When it is nearly as long as the whole frame, it holds the fps back, and a faster graphics card won't help. New benchmarks show it on a run's page, in Compare, the analysis and results.csv. It stays away where a build changed the game so much that the number could be wrong
- While nothing is running, the Lab needs less of the processor to look for an open game: it reads the list of running programs once, not once for every game program it knows
- What holds the fps back is worked out the same way on every page of the Lab, in the overlay and on the website: by how much of each frame the graphics card is busy. Before, the leaderboard could say "GPU" and the website "Both" for the same runs
- The overlay no longer moves up and down while you play. The line under its graph that names what caused a stutter has a fixed room now
- The leaderboard in the Lab ranks a build only against builds with the same resolution, upscaler mode and Ray Reconstruction setting. If yours differ, each setting has its own heading and its own places. The shared picture shows them the same way
- Website: the leaderboard only ranks results with the same resolution, upscaler mode and Ray Reconstruction setting. "Picture settings" above it picks which, or shows a table for each. Before, a 1440p result could stand above a 4K one. The pages of a graphics card and a processor have a table for each setting too
- Holding Esc for 2 seconds now stops a test from inside the game. On Linux it works in games that draw with X11 only; for the others there is "Stop" in the Lab
- Picture shape in Play offers 4:3 and wider in more builds. The Lab reads from the build's own program which sizes the game really draws in that shape, and shows only those. Before, only builds with the ultrawide add-on had the choice, and builds that draw such sizes themselves said "16:9 only". Builds that can't still say so. Benchmarks stay at 16:9
- On a 4:3 screen, Resolution in Play lists the game's 16:9 sizes. Before, it listed 4:3 sizes there for every build, also where the picture was then stretched or got black bars
- A build that comes without NVIDIA's DLSS file, like Suspect Native, now uses the one from another build in the Lab. The file is only used if NVIDIA signed it, and nothing is copied or downloaded. If no build has one, the Lab says so before you play or test. A build that keeps the file in another folder than its program, like VOID, is told where it is
- Engine Hook Enhanced no longer stays on its account page in a test while you use another window. It takes keys only while its own window is in front, so the Lab now hands it the key presses in a file it reads
- When a build can't prepare its shaders before a test because its DirectX file is missing or of the wrong version, the test now says so and what to do. Before, it only gave a code
- Motion blur off, and other options for the game's settings file, now reach VOID's Native engine too. It reads another file than other builds (settings-native.ini), so blur stayed on in it in Play and in tests
- A test that asked for DLSS and ran without it now shows the build's own reason, also for builds that say it as "not to be had"
- EngineHook Revamped with DLSS is shown as DLSS in results. Before, the Lab took it for FSR, because the build's own log calls that part "fsr4"
- A flight whose frame timer lost more than 1% of the frames doesn't count any more when it happens in its second run too. It was kept with a 1% low that was far too low. The Lab now says so, and that other open programs may be the reason
- Xiaohu Native 4.3.0 starts in tests and Play. It wants its saves apart from those of its older engine, and the Lab gave both the same folder. The camera flight also gets in, its file was left out as a mod tool
- Engine Hook Enhanced gets its settings from the Lab. The Lab took the mod loader inside it for the game itself, so its tests ran with the 60 fps cap and without DLSS
- A test no longer closes a build after 5 minutes while a second program of that build is still preparing its shaders
- An AI agent can give a benchmark any setting of a build's own, also one whose name the Lab doesn't know, such as SHADDER_NATIVE_ONLY
- Suspect 3.3.0's tests no longer stop because a third of the cars has no room. In some starts the Lab was a moment too late to make the game's own lists longer, now it does that first
- With the mouse resting on the lower edge of a build's card, the card jumped up and down without an end. That kept two processor cores busy, and the Lab stopped updating its window. Fixed
- With Windows set to 125% or 175% size, the Lab's window could keep redrawing its title bar without an end. It looked normal but kept two processor cores busy, and tests could fail to start. Fixed
- An update can be taken back. The Lab keeps the version before it in its own folder. If the new one doesn't open, the Lab asks whether to go back, even when the new program can't start at all. "Go back to ..." in the "..." menu does it any other time. Builds, settings and results stay. After an update from 4.0.2 or older that version is downloaded again instead, because those kept nothing
- When you add another version of a build you already have, newer or older, the Lab offers to copy the shaders from the one you have, so only the missing ones have to be made. How many can be used again depends on the build. Your common Play settings and your note come along if the new one has none. The other version keeps all of its own, and shaders are still only made when you press Warm up, play or test. Once the new version has worked, the Lab asks whether the other one can go
- Shaders a build already has in another part of its own folder in the Lab's cache are used too. Before, Tequila could make all of them again although a full set was there
- If the Lab finds no shaders for a build when you press Play, Warm up or start a test, it asks: select the folder they are in, such as another copy of the build, or start from scratch. "Use shaders from another folder…" in the Shaders menu does the same later. The Lab also finds the shader folder you picked in Darner's own menu
- "Clean up space" (before: "Free up space") lists each build with what its folder, shaders, videos and kept download take, also shaders of builds that are no longer in the Lab. You pick what goes. Results and saves always stay, and so does a build in a folder of yours
- "Clear shader cache" and "Free up space" no longer delete saves, settings or screenshots that a build keeps beside its shaders
- A fix for one build no longer needs a new version of the Lab. When it opens, the Lab reads a small text file with settings for single builds from its own GitHub page, such as how a build's fps cap is lifted. The file can't hold or start a program, and nothing about you is sent. Results say which of these settings they used, and runs from before and after a change are not averaged together. You can turn it off in Settings, Advanced
- Renaming a build or moving its folder no longer loses its results, settings and shaders. Every build has an ID of its own that never changes
- Two builds can't end up with the same name any more. A name that is taken is refused when you rename a build
- A Windows build that lacks a file it needs to start says which one, before a test
- Every way a test can fail has a short code, such as E11. It's shown with the reason and in the bug report, so you can just tell us the code
- When a test fails, "Send this report" sends the report about that one test. It also works with automatic reports turned off, and nothing is sent until you press it
- After an update, the Lab tells you if a problem you reported is fixed in it
- When a full drive keeps the Lab from saving something, it says so. Before, a note or setting was lost without a word
- The window fits on the screen again after you change to a smaller one. Before, its right side with the close button could be out of reach
- A test with a warm-up asks once whether something may be downloaded. Before, a No was followed by the same question for the test behind it
- Going straight into the city could stop at the start screens in a game with more than one window. The key now goes to the window that has the keyboard, and the Play log says when one could not be pressed and why
- Linux: if the graphics card's driver never answers for one frame, only that frame has no card times. Before, every later frame of the test was without them too
- Builds that let DLSS smooth the picture first and enlarge it afterwards, such as Water, are no longer reported as "DLAA" or as showing a smaller picture than you picked
- CNF works in the Lab: it's recognized, gets past its start screens by itself and runs every test. Press Play once first and go through its first screens. Tests use a folder of their own inside the Lab, so your CNF saves and settings are never touched. CNF always has an fps limit, so tests use its highest, 120
- The box "The Test Lab is open. Close it first" of the version kept to go back to kept the Lab from opening as long as it was up
- VCRR 0.7 has two engines in one folder. The Lab now takes the one its launcher made ready, before it always took the old one
- Vodka Continued's tests said the DLSS preset didn't apply although it did: the Lab read the one of ray reconstruction, which was off
- Frame cap "Off" in Play means off in LarpSandwich 0.2.3 too. It kept a second limit of its own, just below the refresh rate of the screen
- A stutter caused by a slow drive was called "CPU spike", and files the game read were called "memory paged in" with plenty of RAM free. Both are told right now
- "Top findings" in Analysis named sums over many frames, such as 45635 ms of a 18.4 ms frame. Only the steps of one frame count now

## 4.0.7

- Benchmarks of Mandy and LarpCity are no longer held at 30 fps. They refused the word the Lab used for no fps cap. The Lab now asks every build with a number, 1000, which all builds we know take. "Off" for the frame cap on the Play page does the same

## 4.0.6

- The warm-up before a benchmark runs without a frame cap, as the timed run does. Before, builds with a cap of their own, such as Vodka Continued and Coroq, stayed at 60 fps in it. The overlay now says "Warm-up"
- EngineHook: a benchmark opens in full screen, shows only the Lab's overlay, has motion blur off, and uses the resolution, upscaler, render scale and HDR you picked for all builds where EngineHook has them. The game's opening videos are left out
- A build that makes its shaders in a window of its own before the game opens, such as EngineHook, is waited for in a benchmark of the deck. Before, the timing could start while the game wasn't open yet
- When you stop a benchmark from inside the game, the Lab says that the build is still in your list
- A benchmark of Warp 0.1.6 is no longer refused for "drawn at another size than it was set to". Its log names the size before DLSS first, and the Lab took that for the picture's
- A build that fetches its NVIDIA and Microsoft files with its own script gets them when the script only takes the names it knows, as Tequila 1.0.0's does. Before, the script refused the Lab's list and the build couldn't start
- "No fps cap" works in builds that refuse the word "unlimited", such as Cobalt and NEAT, also when a test or a launcher asks for it with that word. Before, they stayed at 30 fps

## 4.0.5

- Vodka Continued could still stand at 60 fps when another build had left a cap in the Lab's save. What you picked in its own launcher now goes first, and the Play page goes over both
- EngineHook made all its shaders again in the Lab. The Lab now uses the ones it already has, for Play, warm-ups and tests
- A build without shaders in the Lab begins with a copy of those already on your PC: the ones made before you used the Lab, or those of another version of it, newer or older, also one that is no longer in the Lab. If the Lab's own set is only partly there and yours is fuller, yours is used. Play, Warm up and a test look for them by themselves, and only what is missing is made. What they copy from is only read, and saves and settings are never copied. How many can be used again depends on the build. EngineHook keeps its shaders in its own folder instead

## 4.0.4

- Vodka Continued stood at 60 fps in the Lab, whatever was picked in its own launcher. Play now takes over the frame cap, resolution, upscaler and a few more settings from the launcher's settings file. That file is only read
- The Play page offers the frame cap for every build that has one, also before its first test. "Off" works in builds that take a number for it
- Vodka Continued made all its shaders a second time in the Lab. If its own launcher has finished them, Play now uses those, and tests and warm-ups use a copy of them. That also goes for a build the Lab had already begun to make shaders for
- Coroq takes its frame cap only from its own settings file, and stayed at 60 fps with a cap from the Lab. The Lab now gives it a copy of that file with the cap you pick on the Play page, and without any cap in tests. Your own file is only read
- Tests of EngineHook run without its frame cap. It takes that only from its settings file and was held at 60 fps

## 4.0.3

- EngineHook closed right away when started from the Lab, because the Lab gave it a start option and a save folder setting it doesn't know. The Lab now asks a build which options it knows. EngineHook keeps its own saves when you play, and tests use a copy of the benchmark save

## 4.0.2

- A build the whole Benchmark worked in once keeps it, whatever fails later. Before, one crash at the start, which the Lab tries again by itself, could be enough to leave only the deck. Closing the game yourself doesn't count as a failed start any more either. Builds that lost it that way have it back
- Builds with their program in a folder called "native", such as Coroq and Vodka Continued, are named after their own folder. Before, all of them were "native": adding one gave its name to the others, and their results came under one name. Results saved that way go back to the build they are from
- A Lab that already mixed up such builds puts itself right when it opens: each gets its own name, and one that had vanished is back in the list. Build folders and results are not touched, and the Lab's own lists are copied to Data\Results\Internal\before-repair first
- A downloaded build and one in a folder of yours no longer share a name, results and shaders when they are called alike: the second one gets a name of its own. Two builds in folders such as "fork 2" and "fork\2" no longer push each other off the list
- EngineHook's shader preparation is called the way it wants to be. If a build's shader command refuses to start, the benchmark still runs and says so
- A bug report you send from the Lab says enough to find such problems without asking you for files: the builds in the Lab and their names, how the last tests and games of every build ended, what the Lab put right or updated, how the last shader preparation, warm-up and setup of a build went, a build's own crash log and a few of the Lab's settings. Folders and your name are still taken out, and "Show what gets sent" shows all of it first
- Vodka Continued runs with its Native renderer. The Lab lets the build's own tool make the parts that were missing and asks before anything is downloaded. Its first start no longer waits for a click, and its launcher's helper is no longer started as if it were the game
- The Lab needs far less memory to look into a build's program. It took up to nine times the program's size, so Windows could note the Lab as leaking memory and its window could stand still for a moment (#75)
- A game's last words before it closed could be missing from its Play log, and a build's Play page showed no settings of the last Play while that game was still running (#75)
- Linux: a second copy of the Lab no longer takes the first one's place in the start menu and removes it when it closes

## 4.0.1

- nativ64: the upscaler list on the Play page offers DLSS
- Linux: adding PengVIn without pengvin-run says which file is missing and where to get it. A program that isn't allowed to run says that, with what to do, instead of only "Permission denied"
- Deleting a build that you added from a folder of your own put that folder into the recycle bin. The Lab now only takes such a build off its list ("Remove build...") and never touches the folder. Adding it again, or "Show hidden builds", brings it back. "Delete build..." is only for builds in the Lab's own Builds folder
- A test uses the picture you set on the build's Play page: size, upscaler, render scale, Ray Reconstruction and HDR. Before, only "Settings of all builds" counted, and the build ran at its own size. The Benchmark window says the size it was given
- Runs at different picture sizes or upscaler settings are no longer averaged together. A build's number is that of its newest settings, the other runs stand below it, marked. When the builds on the leaderboard have different sizes, each shows its own
- A build you renamed was refused by the results website for having no version. It keeps its version now, and a version in the name you type counts too
- "Share result" on a test's page, and "Share its newest result..." with a right-click on the leaderboard, send a finished result by hand
- One key, click or touch of the mouse no longer throws the whole benchmark away: its camera doesn't follow them. Only more than 5 seconds with one end the run, and an opened menu still does
- Compare: open a build's runs and tick the ones to compare. Without a pick it takes the build's fastest test, with all its counted runs
- Builds from source with C++ or shaders of their own, such as RYUKI, couldn't be compiled on a PC without Visual Studio. The Lab now gets Microsoft's whole compiler into its own folder when one needs it (about 1 GB, once)
- No build could be compiled where the Lab had to get Microsoft's compiler files first: Microsoft publishes a wrong checksum for its own list of them, and the Lab took that for a bad download and said "Rust could not be installed"
- A fork with a name of its own (RYUKI, whose program is larp) couldn't be compiled from its source: the Lab asked for a program called victory. It now reads the name from the source
- When a build can't be compiled, the Lab says the compiler's own reason. When a folder has no game in it, it says what is there instead, such as a download that is still packed, or a build whose own launcher has to set it up first (Bloody)
- The Lab remembers how much memory a program's shader warm-up really took, and uses more threads the next time if they fit
- A build that asks for a file before it starts (Beer: texpack.bin) and isn't given one ends itself. The Lab called that a crash and sent it as one. It now shows the build's own words for why it didn't start (#69)
- Play says beforehand when a build asks NVIDIA's driver for more shader memory than it has, and where to set it. The Lab only sets it for tests, yet sent a bug report when it was missing in Play. A test that had it is no longer marked as one without because of a second setting named in the same line (Tequila) (#49, #71, #72)
- A build without its own DirectX file (D3D12\D3D12Core.dll) is named as that before Play and after it closes, instead of an unexplained crash that is sent as a report (#70)
- The pictures of a benchmark's parts were lost when its report couldn't be finished the first time, or was made a second time. They are kept now
- An update that failed left some of the new version's files behind. It now puts everything back
- A build's settings file wasn't copied for a test when its folder's name has a space, so the test wrote into your own one
- Adding a release that only has files for another system or processor says so, instead of failing later
- Motion blur chosen for one build could end up with the build shown before it
- Starting a Lab from a second folder while another is open says so, instead of bringing up the other one without a word
- Runs recorded with WPR or RGP can't be shared: recording makes them slower
- PengVIn's tests run full screen, also when you didn't set that. Its small window's results can't be compared with those
- Several builds in one folder of yours, each in a folder with the name of its program (GTAVI\beer, GTAVI\tequila), were all taken for one build with that folder's name, and a new one took the name of the one before. Each has its own name now. One that went wrong: add it again (#68)
- Results of builds that say "DLSS made in 144 ms: 1712x960 to 2560x1440" (skodar's Hustler 2.1) couldn't be shared, because the Lab didn't read the DLSS mode from it. It does now
- Results of a build whose own launcher sets a very long value (Visix 1.0.4) couldn't be shared either. Only values you changed yourself are held to the length the results website takes
- Very old tests that don't say which day they were made stood at the top of Recent tests, some without a name. They stand at their own place again, with the test's name
- A build whose program only starts the game as a second one and stays open beside it (Tequila 0.8.2's native game) couldn't be tested on Windows: the Lab watched the small starter, saw no frames and ended the run. It follows the game now, also when the build isn't in the Lab's Builds folder, and its camera flight starts there. A test whose camera flight can't start in a game ends after 10 minutes with the reason, instead of waiting on
- A graphics level chosen in a build's own launcher (nativ64 on "high") is marked as changed on the results website, so such a result is no longer averaged there with those at the build's normal level
- A shader warm-up that ended because the disk was full said "Shaders warmed". It now says that the disk is full and how many shaders are made
- The "shaders ready" sound no longer plays when the warm-up failed
- A build whose program lies in a folder "files" was named "files". It gets the name of the folder above
- A build that already made its own game program (Bloody) no longer has a second one made when it is added
- Pictures you share of older results no longer name the parts this PC has now
- The analysis shows both screenshots of a comparison, and one run that was only partly recorded no longer stops the whole analysis
- Compare (A/B) summaries read both of a run's log files, and the lines for power and temperature stand at the right second
- The Benchmark window fits on low screens: its options scroll and the buttons stay in reach
- A test that was refused because the disk is full gives its name back, so you can queue it again under it
- The place of the keyboard is visible on more buttons
- The Lab uses less memory after it has read a build's program
- Linux: a full disk while a run is timed no longer closes the Lab, and a comma in the name of the game's file no longer mixes up the readings

## 4.0.0

One benchmark
- "Run a test" now times the game in five parts after each other, in one start of it: a city street by day, the same street at night, the deck of Jason's house, a road and the coast. About 5 minutes a run
- You get one result: the average of the five parts, each counting the same. The fps and 1% low of each part are shown below it, on the leaderboard, in Analysis and when you compare two builds
- It has its own leaderboard here and on the results website. Your earlier results aren't on it
- "Share" above the leaderboard copies a picture of it, ready to paste into a chat: each build's fps, also in each of the five parts, your PC's parts and the settings
- Results made on Linux stand on the same leaderboard as those from Windows, with the mark of their system. A build tested on both has a line for each, never averaged together
- A build that comes with two versions of its game (Tequila 0.7.2: classic and native) has a line for each on the leaderboard, never averaged together. The same in Compare, in the shared picture and on the results website
- A run with path tracing has a line of its own too, with "path tracing" beside the build's name. The settings check says so when a build was asked for path tracing and left it out
- Versions, programs and systems of one build are told apart on every benchmark page, also in Compare's menu, "Fast or smooth" and Recent tests. Rows of the leaderboard work with the keyboard, and making a share picture no longer stops the window
- A new look: a short list of your builds, and beside it the build you click, with its fps through the five parts of the benchmark next to the fastest build's, each of its runs, and Play, Test again and Compare. In a small window it opens under its row. The best number of each column is orange, the running test stands beside the title, and the picture of the beach, the same for every build, is gone. Advanced mode keeps its wide table
- "Show older versions" above the leaderboard: the older versions of a build you tested stand beside the newest, each in its own place. Off by default
- A build whose version has four numbers (Golden Hour 0.7.1.3) lost it in bug reports and shared results, where it was taken for a network address. It stays now
- Compare shows each build's version, and a setting that two builds only call by another first word (BEER_UPSCALER, LARP_UPSCALER) counts as one. The picture of two builds has their names as titles, no longer the names of the tests
- "Fast or smooth": each name stands beside its own dot, and two versions of a build are told apart. Recent tests are in the order they were made, also those copied over from another system
- Builds that choose their own version of Direct3D 12 as they start (Visix 1.0.3) crashed after 2 seconds when started by the Lab, in tests and in Play. They start now
- Some builds start themselves a second time at the start screens and close the first game (LMB 0.8.1, VIctory Suspect 2.4.0). The Lab took that for a crash. Now a test of such a build goes on or is run again in a way that avoids it, and in Play the overlay stays with the new game
- A new build of that kind (LMB 0.8.1) couldn't be tested at all in a Lab that had no shaders of it yet: its first start left an empty shader folder, and its shader command stopped at that. The game now starts without the command until its list of shaders is there
- A download whose name has no version (vodka-win64.zip): Add a build says so while you can still type it in, and the first test's page no longer offers to share a result the results website would refuse
- Results made with Ray Reconstruction in builds of the newest kind (Tequila, Darner) couldn't be shared, because the Lab didn't find the DLSS mode in their log. It reads it now
- Some builds open a small window of their own before the game, with a "Play now" button, to make their shaders. The overlay no longer lies over it: it waits until the game itself draws. And the Lab presses no key there, which used to press "Play now" and cut the shaders short, nor does it take such a build for stuck, also where the shaders come so slowly that the PC looks idle (Nerr 7.2)
- The benchmark could end in the middle, once in a great many runs: it gave a person their height before the game had wholly made them (seen in LarpSandwich 0.2.0). It waits for them now
- While it runs, the overlay names each part with its own time, and counts down to the next one in the pauses. Its average and lows are of that part only; the pauses count nowhere
- It is the only test now, also your very first one, so every result can be compared with the others. Deck spin and Camera flight can no longer be picked by themselves. A build that can't run the whole Benchmark is timed on the deck alone, and you are told

The same test every time
- A run counts only when its log shows that the fixed cars and people were there and at work in every part. Before, a log that said nothing of it was let pass
- A run says when the game opened on another screen than it was asked to, and when a build could not hold something still, such as the wind
- Deck spin and camera flight: cars, people, traffic lights, wind, clouds, time, weather, the camera and the starting moment are now the same in every run. Before, they differed from run to run, and the fps with them
- The camera flight writes down where each of its cars and people is, once a second, so two runs can be compared car by car
- Builds that make shaders in a window of their own before the game (Golden Hour, Nerr, skodar's Hustler) had room for only about 400 to 450 of the test's 640 cars after such a start, so the run wasn't counted. Now all of them fit
- What the game does by chance now goes the same way too: all its random numbers, every cloud layer, the waves and its clocks begin at the same point before each test, and people start to stand at the same moment
- No more standstill before a test. The cars and people are put in place as soon as the city appears, which takes about 5 seconds, and the timing starts about 5 seconds later. The other parts of the benchmark start the same way
- Each run keeps one full-size picture of each of the five parts, taken at the same moment of the game in every build, just before that part is timed. Compare > Pictures lays two builds over each other, part by part, with a line to drag and zoom. The pictures stay on your PC, and the oldest go once they take up 2 GB
- Between two parts the picture goes softly dark and comes back at the next place, with everything in it
- The people in a test walk by themselves where they used to glide along stiffly, and do what people do there (lie, sit, stand around with something), the same in every run. Every car that drives has a driver
- The money, the mini map, help and text messages are hidden while a test runs, their sounds are silent, and Jason says nothing. They came at another moment in each run
- nativ64 on Linux: motion blur stayed on in tests. It is off now, like everywhere else
- Linux: a build that starts its game as a second program is timed now. The Lab used to refuse it, because it looked for the frames in the first program
- Linux: with a space in the path of the Lab's folder ("GTA 6/Lab") the test never began and the game just stood there. It works now
- Motion blur is off in every test now. Before, a test had it on unless you turned it off yourself. The Lab checks in the game that it really was off, and a locked test where it stayed on isn't counted
- Your earlier results stay on your PC, but the leaderboard doesn't show them. They are never averaged or ranked with new ones, here or on the results website. The streets are now about as full as in the game itself, so new numbers can't be compared with old ones
- That also works in builds that bring a script host, a loader or a console of their own: the Lab's part goes in beside it and the build's files stay as they are. If a build never gets into the world with it, twice in a row, the older version runs from then on, and the Lab says so. The whole Benchmark isn't run in such a build then, only its deck
- On Linux this works in nativ64 and PengVIn so far. In other Linux builds the older version still runs
- In the benchmark the wheels of the cars turn and steer as they drive, and cars stand on the road with their wheels
- A test where people stand stiff with their arms out, drivers sit stiff or most wheels stand still is stopped as it begins, isn't counted, and says why
- Before a test starts in a build where that doesn't work yet, the Lab asks you first: it says the cars and people would be different in every run. A test from an AI agent or a script is refused there with the reason, unless it asks for the older version (`LOCKED=0`). Before, the older version ran and only the Lab's log said so

An easier start
- One setup window at the first start: it asks for your game folder and checks the PC. The question about advanced mode is gone from there
- Your first test is one button. Pick a build, press Test, and see what it reached. Each build says if it is ready or compiles first. The test is the Benchmark, after a warm-up, with no frame cap: about 11 minutes in all, once the shaders are made. You see which of the five parts it is in
- After it: your fps, the slowest moments, pictures of the run, how steady it was, the fps over time and in each of the five parts, what limited it and the memory it used, and how other builds did on the same graphics card with the same settings. From there you can play the build, test another one or share the result
- If a test goes wrong, you see the likely reason in plain words and a "Try again" button. The question about bug reports comes then, not at the first start
- The Benchmark page shows more as you go: the leaderboard after one build, fair A/B tests, more columns and the results website after two. "Results website" is also on a first test's result and in the "..." menu. Settings > Benchmark page > Full skips that. If you already have results, you have the full page
- "Benchmark a build" is short: the build and the number of runs. "More options" has everything else, and stays open if you leave it open
- The tutorial now shows the first time you turn on advanced mode, and is about what that adds
- The Lab's texts no longer suggest that PS5 files work, and no longer name XCL and AnyXboxX, whose projects are gone. Nothing was removed: a build of that kind you already have stays in your list

A calmer Settings window
- Six short pages instead of one long one: General, Benchmarks, Playing, Overlay, Sharing and Advanced. Each setting is one line, and the "?" beside it says what it does
- "Advanced mode" and "Show everything" are one choice now: the Benchmark page starts small, is full, or is advanced
- The Done button is gone. Every choice was already saved as you made it, so just close the window

Compiling
- While a build makes its shaders, you see each step with its own count, the time left in that step, the speed, the processor and the disk space. In tests too, where it only said how many minutes had passed
- Many builds make most of their shaders only once the game is open. That is shown too, with its count and time left, and a build is called ready only once a test of it ran to its end
- A build that doesn't say how far it is shows the time so far and that it is still working
- While a test is timed, the seconds are shown instead of the flight's log lines
- "Tell me when it's ready" sends a message when it is done
- Warm-ups look at your PC's free memory and use as many processor threads as it can hold, up to all of them (at most 28, or 16 on Intel). Builds that hold themselves back while the game is open no longer do so in a warm-up. Playing and timed tests keep the build's own number
- NVIDIA cards: the shader memory a build asks the driver for (2 GB) is now set for many more builds: Fidelity Hustler, Nerr, skodar's Hustler, LarpSandwich, Darner, Suspect, Beer and VCRR. Without it they ran with the driver's 512 MB, and some makers warn of crashes. Each result says how much it had. The setting stays in the driver, so test these builds again before you compare them with older results (undo: the build's menu in Play)

Straight into the city
- Play skips the intro videos and gets you past the account choice and "press to start" by itself. Your save loads as always
- The "press" screen is left out, in Play and in tests. The city comes in once: it no longer goes black again right after it first shows. In Play that means a few seconds more of black, and no street sign before it
- Loading takes as long as before. The Lab only presses while the game's window is in front
- The videos are also left out in builds without a switch of their own for it, such as VODKA, in Play and in tests
- On from the start. To see the videos and screens again, untick "Go straight into the city" in Settings

New builds show by themselves
- A build you put in the Builds folder shows about 20 seconds after it is copied, without closing the Lab. That now also works for kinds of builds the Lab learns from a build pack: before, those needed a restart
- A build that is still being copied or unpacked is not shown half finished
- A round arrow beside "Add build" looks for new builds right away
- The Lab doesn't look for builds while a test is timed

Builds made with Hustler
- They work like any other build now: add one, press Play, run a test. Nothing to set up by hand
- Such a build makes its game program from your own copy of the game. The Lab does that when you add it
- While its shaders are made you see how many are done and a bar, on the Play page and in tests, and near the end the time left. No empty black window
- If a part is missing that comes from another download, the Lab says which one and where to put it
- Windows only. Add a release, not source code
- A test uses the shaders Play made, wherever your Play settings keep them, and tells the build where its DLSS files are. A settings file beside the game (env.ini) can no longer put another save or other settings into a test, in Beer too

Builds you can put back
- Builds disappear from the internet. When you add one from a link or a .zip, the Lab keeps that file, and "Add build" can put the build back from it
- The files stay in the Lab's own folder on your PC and are never sent anywhere. Together they take at most 20 GB, and none is kept that would leave under 10 GB free on the drive. The Lab never deletes one by itself: when there is no room, new ones are not kept, and Settings says so
- Settings shows the space they take and turns it off. "Free up space" can delete them
- Builds you added before this version have no kept file

Sharing results
- "Community test" is ticked for new tests now, so more people's results can be compared. After your first one the Lab asks if it may share them on the results website. Nothing goes there by itself before you answer, and you can look at exactly what is sent
- If you had turned sharing off yourself, it stays off, and the tick stays off with it. Bug reports and anonymous stats are still off until you say yes to them
- The tick is beside the build and the test now, with a line that says what it does. The Lab takes it off by itself where the website can't take the test, such as Series S
- A Community test leaves the card timer out: no graphics card times or stutter causes in Analysis. Untick it to keep them. If such a test crashes, the Lab offers to run it once more with the crash trail, and that run isn't shared
- Repeats an AI agent starts are never shared by themselves

Before and after a test
- A camera flight or deck spin that went wrong (it started late, or the city wasn't loaded in time) is stopped there and run once more by itself
- Before a Community test runs, you are told if something keeps it off the board: Series S, no version in the build's name, another flight, or under 20 seconds
- "Test it again" beside your result
- A report says why the card timer has no times, instead of leaving that part out. While you play, the overlay says so when its fps comes from the card timer or the build itself
- The Lab costs fewer fps while it times the graphics card: about 2% instead of 6% in Hustler. The notes it keeps in case the card crashes are now written only where the kind of work changes
- Hustler and its relatives now get graphics card times and the crash trail too. Before, the card timer found nothing to time in them

The window
- A build you just added is the one picked for your first test. Before, the page stayed on the build picked earlier
- "Add a build" has a "File..." button that also takes the .zip you downloaded. Before, you had to paste its path or drop it on the window
- "Add a build" says what you pasted before you add it: a release and its version, source code or a folder, and whether it is on this PC already
- Events has a heading for each day, and every table in Analysis can be copied for a spreadsheet
- A newer Test Lab is looked for once a day while the Lab stays open. "Check for updates" in Settings installs it, and a finished download is kept if a game was in the way

New in tests
- Stutters are counted against the frames just before them, so a slow part of the city is no longer one long stutter and a hitch in a fast part is no longer missed. Older results show the new count too
- A second low number: the average of the slowest 1% of frames. A rare long freeze pulls it down, and the 1% low can't show it. Frames over 50, 100 and 250 ms are counted too
- A fair A/B test runs A, B, B, A and is judged by its own runs only, on the 1% low as well as the fps
- An A/B test needs 3 runs of each build before it can call a gap real. Two could agree by luck
- The 0.1% low is a dash when a test has under 1,000 frames: it was one single frame then
- A build whose game file was replaced under the same name is noticed: its runs before and after are not mixed up in a verdict
- "Where on the flight it stutters": which places stutter in every run, and which only did in the first one (most likely shaders)
- The settings the game itself holds are read from its memory at the start and end of the timing, where the build lets it. They can confirm motion blur and picture size when a build's log says nothing, and every comparison lists what differed in the game itself, or says it wasn't read
- A result shows the picture size also for builds whose log never names it: the size the game itself held
- A comparison can be copied as text for a chat
- A flight whose frame timer lost more than 1% of the frames is run once more: a lost frame looks like a stutter that never was
- A flight whose camera stood still for a moment while the game went on doesn't count, and is run once more
- Shaders another program saves while a test is timed are no longer taken for the game's
- A game that crashes before its test is started once more, as before. The log of the crash is now kept (first-try in the run's folder); the second try used to write over it
- A test in which a few shaders were still being made while it was timed is run again by itself. Before, only a lot of them was noticed
- A test is stopped at once when it can't count any more: the keyboard or mouse reached the game, or a flight's own cars are gone. It used to run to its end first
- A comparison says so when one side had many more cars or people on the street
- The game's memory is written down from the moment it starts, not only while it is timed
- A comparison shows when the Test Lab itself did something else on one side, such as its card timer (about 2% fps), and after a fair A/B test all its numbers come from that test's own runs
- A touched keyboard or mouse no longer uses up the one repeat a test gets for shaders
- The 1% low is worked out the same way in every result. A camera flight without the frame timer's file showed the average of the slowest 1% under that name, which is lower. Earlier flights like that are put right when they are shown
- nativ64 on Linux: a camera flight goes on after the game's picture went black for a moment. The part that was flown again made the game end the flight, and the test failed
- A test file (for AI agents and scripts) with a value the Lab doesn't know for CAP, WHEN, LOCKED, TIMER, HOOK, GUARD, PRESS or OWNWAY, such as TIMER=off, is refused and told what it may say. Before, that line did nothing and nobody was told

Opening the Lab
- With many results the Lab no longer opens thousands of small files at every start. It keeps their text together in one file and opens only those that changed. The first start after this update still reads them all once

New in Play
- While you play, the Test Lab writes down the fps, the longest frame, memory and the card once a second. After a crash, "Last session" (the … button) shows the last two minutes
- Crashes for the time played, for each build

Tests and results
- A deck spin is timed for 44 seconds, two full turns of the camera, instead of 20. One turn takes 22, so a run could miss part of the view. If Settings still has the old 20 seconds, it becomes 44 once, because only the 44-second spin is the same every time. You can pick 20 again. Other lengths you saved, saved presets and queued tests keep theirs. **New 44 s tests are not averaged with your older ones:** once a build has a new test, its row shows the new length only, and the older runs stand under it, marked. Builds you don't test again stay as they are
- A test whose game froze before the timing ended is not counted, and says so
- "Slower than before" only compares tests at the same settings
- Community board: deck spins of different lengths have rows of their own
- Older PresentMon recordings made with --qpc_time_ms keep their real length. A two-minute one was read as many hours (thanks to timorjay)
- The settings check no longer says DLSS didn't apply when the log's first lines only tell the largest sizes it could make. It reads the line in which the game really made DLSS, also in a log with terminal colours (thanks to timorjay)
- On NVIDIA cards the Test Lab raises one driver setting before a test, the memory a game may use for its shaders (shader heap). It missed Hustler and builds made from it, Nerr, Darner, LarpSandwich, Suspect, Beer and VCRR, which ran at the driver's 512 MB. They get 2048 MB now, and the result says how much it was. "Undo the NVIDIA fix" in a build's menu on the Play page puts it back; a test raises it again

Play and builds
- A build that lies loose in Downloads, on the desktop or at the top of a drive is no longer added: the Test Lab asks you to put it in a folder of its own first. A folder inside Downloads is fine, and builds you added before keep working
- "Delete build" asks before a build is gone for good. Windows deletes a folder that is too big for the Recycle Bin, or on a drive without one, without a word. No leaves the build untouched
- A build is tested with the settings its own launcher gives it. The Test Lab tries the launcher out in a copy of the build, so nothing in your folder changes. Before, options for other cards or that you never turned on could slip in (HDR on a new Sauce)
- A launcher that can tell its settings is asked for them (VODKA and builds made from it). Where the Test Lab can't read a launcher, it says so
- LarpMoreBetter and builds like it run with your settings file (lmb.toml)
- The Series X start file is used, also when the build has one for Series S first, and the program made for your processor when the build has one
- Shaders are prepared before the first test for Sauce and KittyGasm too
- A build is no longer said to have frame generation on because of a preset you didn't pick
- A build's launcher is no longer taken for the game (Arc VI, VIBox, Fortuna)
- New on the Play page: "Settings of all builds" shows every build's resolution, upscaler, Ray Reconstruction, HDR, frame cap and more side by side. Pick one there and every build that has it gets the same, and new benchmarks can start with them too (request 48)
- "No cap" is no longer marked as not applied because of another setting with CAP in its name, and a setting asked off that is off anyway no longer counts as a change on the results board
- A build you hide on the Play page stays hidden. "Show hidden builds" brings it back
- Links to a build's own site work, such as LarpCity's, now that its GitHub page is gone. Before, only GitHub, GTA Hub and Codeberg did
- A build is no longer lost when the Test Lab is closed in the middle of downloading it again: the one before is put back at the next start
- An AI agent that tests a link it tested before no longer replaces that build's folder, with whatever you changed in it
- Kelvaroq's source code can be compiled again: the part of it that GitHub took down comes from GTA Hub, and is checked to be the very same code
- From a release with files for several cards, an Intel Arc card gets the one for Arc, other cards no longer can, and a whole build is taken before an update

The Test Lab itself
- The Test Lab is completely portable: it writes only in its own folder. Its libraries and temporary files used to go to Windows' temporary folder (on Linux to hidden folders in your home folder). What older versions left there is removed at the first start
- Windows: the choice of the fast graphics card that the Test Lab makes for a game is taken back when it closes
- Linux: the menu entry is there while the Test Lab is open, and goes when it closes. Make a shortcut on the Play page if you want to keep it
- The window no longer stands still while it reads your results and builds. When it does stand still for over 2 seconds, it writes down how long and what it was doing
- The window no longer waits for Windows to say whether a game is running, or for the overlay's frame timer to end. After a test or a game it could stand still for a few seconds
- Play, its cards, the search and the leaderboard now show the same fps for a build: the average of all its counted runs. Play used to show its best setup's
- Looking at a build no longer leaves an empty shader folder, and settings of programs you deleted leave Settings.txt
- Errors the Test Lab goes on after are written down too, in skipped-errors.txt, and go along with a report from the bug button
- An AI agent can go on asking the Test Lab other things while it waits for tests to finish
- When AI agents share your PC, a bar at the top says who does what, until when, and whether you can use the PC meanwhile
- New for AI agents: try a new camera flight without touching the Test Lab's files, check whether two runs were really the same, get everything about a crash in one answer, and try a new Test Lab version beside this one
- New in Settings, off unless you turn it on: AI agents test only while you're away. Their tests start once nobody has touched the PC for 10 minutes and no game or film is open. Touch the mouse or keyboard and the test stops; it doesn't count and runs again later. "Turn off" is in the bar at the top
- AI agents can use the Test Lab's window without it jumping in front of what you're doing
- AI agents can make the shaders of several builds one after another. It uses the processor at low priority, pauses when you play and goes on afterwards
- AI agents can check a whole new Test Lab version with one command, and get one list of what passed, what failed and what it could not check
- Community board: a run with a whole preset can be shared (up to 60 changed settings, 10 before), and the preset's name is shown
- When the graphics card crashes on Windows, the crash record says what the card was doing. That was written down before, but in a file of its own that no report took along

Removed
- The daily look for a newer release of a build, with its "Update available" tag and "Update" button. If somebody else took over a build's page, the Test Lab would have offered you their file. "Add a build" with a link works as before, and so does the Test Lab's own update

Bug reports
- A crash report now says what led up to the crash: how far the game got, the first errors in its whole log, whether the settings you asked for were applied, and the last 30 seconds of a benchmark (memory, video memory, fps, the card's temperature)
- It also says when the build last worked on your PC and what changed since: the Test Lab, the driver, the system, the build or a setting
- It names your free space, the kind of drive, and which of a few known overlays are open (such as Discord or RivaTuner). No other program is looked for
- If you had bug reports on, you are asked once whether they may hold this. Until you say yes, they stay as they were
- Shared pictures, copied reports and results, comparisons and a run's zip leave out names, gamertags, passwords, e-mail addresses and whose folder it is

Tests that don't count
- A benchmark that starts with fewer cars or people than it should, or loses them on the way, doesn't count. It would be easier for your PC than everybody else's
- If the game gives no camera for the next place, the benchmark asks again for five seconds. Before, the whole run was lost

Fixed, after reading all of the code a fifth time
- The settings check took an upscaler named in a settings file for one at work, called FSR applied where the build says DLSS made the picture, and read motion blur turned off twice as asked on
- Compare says when a test was not the same every time. A test's second try is told as one
- A report no longer shows freezes that never were when its timing was stopped half-way
- Export in Compare, and the files made to share a run, no longer hold your gamertag, nor a folder with your name
- When an AI agent's Play can't start, the Lab says why and carries on
- Screenshots and reading a build's launcher also work on a PC without Microsoft's Visual C++ download
- A Windows recording made during a test is always ended, also when the Lab closes in the middle
- Linux: a game whose start script ends at once still gets a crash dump, and after an update the licences of new parts are there too
- Website: a link to a comparison always opens the builds you picked, a board without results says so, and path tracing or a second program is no newer version of a build

Fixed, after reading all of the code a second time
- Only one Test Lab at a time runs the tests of a folder. A second window or "ltl run" could take the same tests
- Names in bug reports: an account called Victor or Ray no longer spoils words like VICTORY_RT in the report
- The community board refuses a setting or reason that is too long: the Test Lab now says so before it sends the run. The same for more than 60 changed settings. A setting given twice no longer gets a run refused
- "Logs zipped" no longer shows when a build failed to zip its logs
- The graphics card's times are right in slow games too, and ray tracing has rows of its own
- A camera flight that starts late because the picture was gone is no longer taken for one that is the same as the others
- AI agents: under "ltl run", ending a test works and the rest says that it needs the window. A request nobody read in time is dropped, where it could start a game hours later. Taking out half of an A/B set takes out its other half too
- The guide names the window's buttons as they are now
- Settings: each choice is saved as you make it. All of them were written when the window closed, which put back what an AI agent or another window had changed meanwhile
- AI agents: a build's best result is of deck spins only, where a camera flight could be shown as its best
- Linux: a folder with a named pipe in it no longer stops the Test Lab for good when it looks for a build's program there
- When the overlay stays on "Waiting for frames", the Test Lab writes down in its events how late the numbers came. That shows where they got stuck
- A report no longer says that shaders were still being compiled when the game only saved other files of its own
- Linux: the deck spin leaderboard opened empty, with "No tests yet", while there were results
- The analysis page no longer takes a game's regular report of its frames for shader work. It called a warmed-up test "not fully warmed up", and shaders the cause of stutters
- A test with a frame cap in its settings, which the Test Lab takes off, is no longer called "a menu" for running faster than that cap
- Asking how big a build's shader cache is no longer leaves an empty folder behind

Fixed, after reading all of the code a third time
- AMD cards on Windows: the readings (power, temperatures, clocks, fan, what holds the card back) come from the driver's own log now, which works on RX 9000 cards too. The call used before lost their power reading with newer drivers. It is still asked for what the log doesn't have
- AMD cards on Windows: after a driver update or a driver crash the readings come back by themselves within a few seconds to a minute, while the Lab stays open
- AMD cards on Linux: the Lab tells what holds the card back (power, current, heat), and says that the power is the chip's, not the whole card's. A second card that sleeps is no longer asked for readings, which could wake it
- Graphics inside a Ryzen processor: their power is marked as the whole processor's and never compared with a card's. Games no longer start on them because they were lent more memory than the real card has
- Impossible readings, which some AMD drivers give after the PC slept, are left out and noted for the bug report, which now also has every number the AMD driver gives
- The warning that the video memory is nearly full goes by the card the game draws on, also on a PC with two cards
- When a build can't be added, the window says so at once, with the reason. Before, it said "Test failed" half a minute later without one, also after a build that was added well
- Linux: the Play page no longer says "driver changed" after every test on a PC with an AMD or Intel card
- AMD cards: a build whose launcher asks for DLSS is tested with AMD's FSR instead, if the build has it. Before, the result said its settings didn't apply and it couldn't go on the Community board. What you pick yourself is never changed: the Lab tells you before the test if it needs an NVIDIA card
- Each result says which upscaler made its picture and in which mode, by the game's own log: DLSS, FSR or XeSS, or none if it did not start. On the leaderboard, a test's page, Compare and the shared picture. Before, the leaderboard showed what was asked for
- Compare says when the two tests ran on different graphics cards or with different upscalers
- FSR or XeSS that the driver refused no longer counts as working because the game's log names it
- Linux: a wrong address in the Lab's camera flight ends that one look at the game's cars and people, as on Windows. It would have ended the game
- Linux: the Test Lab finds your screens also where the program xrandr is not installed. There it knew neither their size nor which one the game was on
- Linux: a test says which screen it asks the game to open on
- Linux: the videos of runs play without installing anything. The Test Lab brings a small FFmpeg of its own for them
- Linux: an AMD card is named exactly, as on Windows (Radeon RX 7800 XT). Before, some were called by two names at once (RX 7700 XT / 7800 XT), so their results stood apart from the same card's. The driver's version is also told on a PC without vulkaninfo
- The first nativ64, Sabre or Vilocity build in a fresh Test Lab could not be added: right after you agreed to its build pack it said no game was there. It worked the second time
- The benchmark: shaders made or a window lying over the game between two parts no longer spoil the run. Nothing is timed there
- The benchmark's stutters, slowest moments, frame times and "what limited it" are worked out for each part. Before, a slow part looked like one long stutter
- The game's busiest threads are those of the timed seconds. The loading before a flight used to count too
- Graphics card times in short or slow tests came out too low when a reading held no timed frame, on Linux also too high
- A game that closes while the Test Lab is being closed is no longer written down as a crash
- A shared result that could not be sent is sent at the next start. A name in a build's name or version is taken out before it goes
- The question whether to update can no longer be answered by a key you pressed for something else
- A video that is open closes when you press Play, so it costs the game no fps
- The window no longer waits for Windows while a first test runs or shaders are made
- Analysis says "Reading" while it reads, not that there is nothing
- Two builds with the same name, added right after each other, no longer replace each other
- "Video memory full" is only said when the card really was full
- A comparison says which side is better only from 3 runs of each on
- A warm-up is no longer repeated because of shaders the game made during the test
- A download of Microsoft's compiler that broke off halfway is finished the next time, not used as it is
- Results website: "Find my PC" shows one set of picture settings, named above the bars. It used to mix them
- Linux: a fresh Test Lab had no benchmark save, so it refused every test. The download holds it now
- The benchmark's parts begin exactly where the camera does. Each one was cut a moment too late
- A benchmark in which one part froze nearly the whole time is not counted. It got an average of the other parts
- A frame cap is also found when only some parts of a benchmark reach it
- Pause also holds a test that has to be done again. It went back into the queue and started at once
- The PC stays awake while shaders are made or tests run, also when nobody is there
- Tests set aside while you play come back, also after a crash or a freeze
- "Skip" skips the test you were asked about, not the next one if yours ended meanwhile
- Settings, notes and the archive: two windows or an AI agent writing at the same moment no longer lose anything
- The bug button also sends what your graphics card and its driver can do and what they refused, how the last game's readings went, and what the game's own log says about the card, from its first line on. So a fault on a card we don't have can be found from one report
- Darner's newest version is no longer held at 30 fps in tests: it wants the number 1000 for "no limit", not the word
- LarpMoreBetter 0.8.1 no longer fails with "closed by itself": it starts itself anew when the Test Lab skips its start screens. The Test Lab notices that once and uses keys from then on
- A name in the game's log is taken out of a bug report when it is the value of a private setting or the account that is signed in
- Clean-up works when the Test Lab's folder lies behind a link
- The stand-in that keeps a controller out of a test was in no download. Every download has it now
- "Warm up shaders" says when it is waiting for other shaders. It said the build has no warm-up
- The window no longer stands still while a build is asked how it makes its shaders
- The overlay counts stutters as the result does. With the card timer on it left out every one of 40 ms or less
- The overlay no longer counts what happens in menus and before the city is there, in builds that tell it
- Linux: the overlay fits the screen at 125% and 150%, and its key keeps working while an AI agent uses the Test Lab
- The overlay's key being taken by another program is written in the Test Lab's events
- A benchmark whose build had no room for all its cars is done once more, and not counted when it happens again
- A game or build on a drive's root (E:\), or in a folder with accents, starts as it should
- A name with a space in it is taken whole out of a bug report, also from the logs behind the bug button
- "Run more to tell them apart" says when two builds are too close for that
- For AI agents: builds are only compared by runs of the same test
- Results website: a click while the results load no longer says there are none

## 3.1.0

A read of all the Test Lab's code from start to end, and the bugs it turned up. The ones you may have met:

Tests and results
- Every test counts on the leaderboard. Only a build's best 40 setups did, so a build could show more fps than it really averages
- While a queue runs, each finished test shows at once, and a good test is no longer called "Test failed"
- A test that freezes the PC no longer starts again at every start of the Test Lab. After two cut-offs in a row it waits for Resume
- A build downloaded again is really compiled again. The old game could be tested as the new one
- One failed camera flight no longer pauses all other tests
- A camera flight whose picture goes black is not counted. It starts again, up to three times
- A clock change, a locked queue file, a hanging helper program or a full disk no longer stops the queue or loses a result
- Stutters are blamed on what the PC did in that second, and a freeze shows as 0 fps in frames.md
- Numbers and crash causes are right on a PC in any language. They are written the same everywhere now (3.0, not 3,0)
- The Analysis page no longer marks right settings red, and no longer says "Warm-up done" or "Valid" when it can't know

Play and builds
- "Delete build" takes that build only. It could take a whole folder with other things in it, such as Downloads
- Motion blur can be turned on in Play, a number you typed is kept, and an emptied box gives the game the value it shows
- Play pressed again during a download no longer starts two games or a half-ready one
- Your save for Play is never half a copy
- A build you unpack into the Builds folder shows up within seconds. It could take 5 minutes
- The window no longer stops every 20 seconds on a PC with an NVIDIA card

- "Warm up shaders" works for LMB, Nerr and other builds that keep their list in a cache folder. It stopped with "unexpected argument"
- A build you add gets the name you type, also when its program lies in a deeper folder (Nerr 6.0 was added as "runtime")
- The settings check no longer takes a memory setting with CAP in its name for a frame cap, and a missing upscaler that isn't DLSS is no longer called DLSS
- NVIDIA: Tequila's shader memory setting is written with the value it asks for

Bug reports
- A crash report now holds the whole crash record, the settings the game was started with, the last 60 lines of the game's log, and your processor and memory, so a build's crash can be traced. Reports are public, so names and folders are taken out first. The last words of a folder with spaces in its name ("Jane Doe") could stay in a report before
- If you had bug reports on, you are asked once whether they may hold this. Until you say yes, they stay as short as before
- The bug button sends the crash record and the settings of the last Play and the last benchmark too

Your private details
- Folder names, gamertags, Steam and Xbox account numbers and tokens no longer slip into public bug reports or onto the results board
- A bug report goes out exactly as "Show what gets sent" showed it, and one that is refused no longer holds up the ones behind it

The Test Lab itself
- An update that fails half-way leaves the Test Lab as it was
- The overlay shows 60 fps no longer over a frozen game, and old stutters no longer as new
- In a benchmark the overlay counts stutters from the start of the test. Before, it also counted the uneven frames of the loading screens, hundreds of them
- The card timer no longer crashes a game now and then as it starts or records its lists
- AMD, Intel and two-card PCs: compute work, video memory and Intel's memory clock are read right

Linux
- Clicking a test in Events, a menu or a drop-down no longer freezes the Test Lab
- A game or helper left running no longer stops the tests or runs into the next one
- Games start on Intel Arc and on NVIDIA cards with the free driver, and tests no longer fail on KDE when nobody touches the PC
- A game no longer crashes at its end with the card timer, and one that starts a copy of itself keeps its frame times
- nativ64 is recognised when it is added, and the camera flight's library no longer needs newer system files than Ubuntu 22.04 and Debian 12 have

## 3.0.2

- "Community test" in the Run a test window can be queued again. "Queue it" refused the test with "Unsupported benchmark setting TIMER=0", and Save preset did the same

## 3.0.1

- The first time you press "Run a test", a short tutorial shows how, in three steps. Skip closes it for good; the "?" button there brings it back. It is not shown when this PC has test results already
- Archived results stay archived. Runs named by hand ("name-a", "name-b") that became one row in 3.0.0 came back to the leaderboard and lost their notes. Both are back as you left them
- A shader warm-up that was cut off by closing the Test Lab no longer starts by itself at the next start. It waits, with the tests behind it, until you press Resume
- The list of builds goes by name, with the newest version of a build first. A build is in it once, and folders whose name starts with "_" are not offered as builds
- Benchmark page: an empty leaderboard and an empty Recent tests no longer have a "Run a test" button each. The one at the top is enough
- Windows: "Community test" in the Run a test window turns on with one click (it took one click for each line it writes, four for most builds)
- Camera flight: a test that a mouse or keyboard touched while it was timed is run again, and no longer counted as well. It was both, and the second try removed the first one's files, so its row had an fps and no stutters, RAM, video memory or frame time graph
- AMD and Intel cards: a run whose game log doesn't say which upscaler it used is no longer sent to the community board as DLSS. It is not sent, and the Lab says why
- AMD and Intel cards: the Analysis page no longer says the card was never held back by heat or power when the card doesn't tell
- AMD cards: when the driver doesn't answer the first time (it was restarting), the card's readings no longer stay empty until the Test Lab is restarted
- Builds that download their own parts: when the download stopped before the card's upscaler (FSR, DLSS or XeSS), or the PC got another maker's card since, the missing upscaler is downloaded at the next start. Only DirectX was looked for, so it stayed missing. If only the upscaler can't be downloaded, the game still starts
- Play: a download that ends without DirectX's file now says so. Play started it again and again
- Crash messages: a crash inside FSR, DLSS or XeSS names the upscaler. FSR and DLSS were called the graphics driver, and XeSS the build's own code
- Benchmark page: a run's stutters, RAM, video memory and frame time graph no longer stay empty until the Test Lab is restarted when the next test started just as they were being read
- A test done again under its name shows its new frames, memory and settings check. The window kept the earlier try's until the Test Lab was restarted
- Benchmark again and the fair A/B test: when the run they copy had itself been a repeat, the new test was marked as one too. It was then not run again after a touched mouse, and one crash set the build aside
- Community board: on a PC with two graphics cards, a run on the other card is sent with that card's memory and driver, not the main one's. A run the board refused is no longer logged as sent
- Compare export: it says its numbers are the average of each test's runs, as they are (it said median)
- Camera flight: a flight is timed only once the game's picture has stayed on screen for 2 seconds. The game fades to black once more after loading, and those black pictures counted as very fast frames. **New flights read about 0.2 to 5 fps lower on average than in 3.0.0, so they have a leaderboard of their own.** Your older flights stay on theirs, marked "(older runs)", and are no longer sent to the community board
- Camera flight: the PC's and the card's readings start with the flight. They began some seconds before it, so stutter causes and average RAM, video memory and temperature were a little off
- A build whose launcher is a window with a start button (Thanos, issue #36) no longer opens that window before each test and waits for you to press it. Its settings are read from its file instead. A launcher that opens a window the Test Lab could not foresee is closed after 5 seconds, once
- A finished test is never played again because the Test Lab could not write its result. The runner stopped on that error, started again and played the same test again, without end. The result is now saved another way, or the test ends with a line that says why
- Events say so when a test is run again because the Test Lab was closed or stopped in the middle, and when the test runner itself stopped on an error
- Automatic bug reports (only if you turned them on) are also sent when a test ends without a result for a reason that is not yours, with why each try was run again, and when the test runner stops on an error
- The bug button also attaches the Test Lab's own errors, the list of tests that were not counted and the end of the game's log from the last benchmark
- Tests keep frame generation off in any build that has a switch for it, also when the build's own launcher turns it on. Before, the test ran with the launcher's choice and was thrown out at the end. A test that asks for frame generation itself still gets it
- A build's settings are read as soon as it is added, also when you put it into the Builds folder yourself, and again when it is updated. The events say whether it comes with frame generation on, and Play shows a note when it does
- As a game starts, the events say which settings the build itself reports (frame generation, upscaler, resolution, frame cap...) and what set each one, and say at once when frame generation is on. The settings check of a run or a Play session keeps the whole list
- Frame generation by AMD FSR and Intel XeSS is read from the game's log too, as NVIDIA's was. A line that says generating failed no longer counts as on
- For agents: `build_settings_study` shows how a build handles its settings without running it: the switch its program has for each, and what its own files choose
- Run a test: the name the Test Lab fills in is always free. A second test of a build in the same minute got the same name, and "Queue it" refused it. A name you type yourself that was used before is still refused

## 3.0.0

The Test Lab now runs on Linux as well as Windows, with the same window, tests and results on both. Everything new and fixed since 2.0.12:

- Linux: a benchmark's game is on the screen its test names. The desktop opened it beside the Test Lab's window, and only Play moved it
- Leaderboard: a build's row shows the average of every run in it, each run counted once, and opens to show each run. One run shows its own numbers. A setup run more than once is its runs' average in Recent tests, comparisons and exports too (it was the middle run)
- Leaderboard: a row's number of runs opens the row to every run, as its arrow does
- Community board: a row is the average of every run in it, as on the website
- Benchmark page: "Community results" opens the community leaderboard on the web
- Share picture: a camera flight is said to be timed on a camera flight, not on the deck, and several runs are called their average
- Update from any 2.0 version with one press: it installs 2.0.13 first, which goes on to 3.0 by itself. The Update button now finds the newest version by its number among all releases. An update that was cut off is finished at the next start
- The download has no empty Settings.txt any more: unzipped over an older version by hand, that one replaced your settings
- The first-start question about bug reports and stats is answered only by the button you pick: Enter, pressed for something else as the window came up, was a yes
- Benchmark page: the arrow of the sorted column is no longer cut off in a narrow column. On Linux, Deck spin | Camera flight shows which one you are on again
- The download an update came from (about 150 MB) is deleted once the new version runs
- Play: a build you picked that has no benchmark yet is still the picked one after a restart
- Reading a card recording with a long stretch of missing times is a little faster (request #32); every reading keeps its time
- Leaderboard: repeats of one setup named by hand ("name-a", "name-b", "name-c") are one row with the average of their runs, where everything they ran with is the same. Each was a row of its own, so a build's best row was its luckiest run
- After an update, "What's new" shows the notes of the versions in between: a number in a section's text (a file's name) was taken for its version
- Analysis, "Settings that took effect": the frame cap of LMB 0.8.0 is read from its log, and a log that names no cap or no motion blur no longer counts as a setting that failed
- Performance overlay: the blue CPU line in the graph is drawn over the frame time's line, in dashes, so it shows also when the CPU takes the whole frame (it lay hidden under the orange line)
- A frame cap of 1000 or more is called Uncapped wherever a run's settings are shown or compared (it is how a build without "unlimited" is run with no cap). Lower caps keep their number
- Runs of LMB, VODKA and Beer are no longer marked "Not at standard settings" or "?" for frame generation or the picture shape: frame generation off is read from the build's own settings line, and the ultrawide add-on asked off is confirmed by a log without its line
- A build put into the Builds folder by hand shows in Play on a new Test Lab at once, not only after the first run
- "What's new in this version" always opens: a version before its release shows the newest notes, and it says so when there are none
- The bug form names the build a test ran, not the test
- The version beside a build's name on the big Play picture can be read on a bright picture
- Play's Picture shape (4:3 and wider) is offered for any build with the VI-Ultrawide add-on built in, such as Beer, without a build pack: the Test Lab reads it from the build's program
- The Lab looks the same on Windows and Linux: its window, overlay, charts and saved pictures are written in one font that comes with it (LTL Sans, made from Microsoft's open Selawik). Nothing to install
- At 4:3 the performance overlay starts below the health and stamina bars also in builds that leave the bars where a 16:9 picture has them. At 16:9 it is where it was.
- Bug reports take out every kind of short IPv6 network address (one kind was left in). A file name with spaces is now taken out whole.
- The screens stay on while a game started by the Test Lab is open, also when you only use a controller.
- A test is not counted when the screen showed next to none of the game's frames for 3 seconds or more (it was off, or the game was hidden).
- A bug report names the build you last played or tested, not the one picked in the window.
- The performance overlay no longer counts frames as shown when the desktop did not confirm them in time, and marks the number red when fewer than half of the frames reach the screen.
- The performance overlay keeps its size while it is open: rows stay in place, with a dash while they have no number, instead of coming and going. It opens with its numbers in it.
- The performance overlay no longer says frame generation is on after a stutter, lists the causes of stutters one per row in plain words, leaves out rows that say 0.0 ms, and always fits the picture. On Linux its letters are smoothed as on Windows
- nativ64 on Linux opens full screen on the main screen from Play
- Play settings say how to show the performance overlay in a game, with the key you use. What the key chose is for that game alone: the next one starts as Settings says (off, unless you changed it)
- The icons are the same on Windows and Linux too: drawn from Microsoft's open Fluent icons, and carried in the program
- Linux: the game's own share of the card's drawing, compute and copying, and its card memory in PC RAM, are measured on NVIDIA cards too, in every timed run and without costing fps
- Linux: a recording opens in Firefox' profiler in the browser in one click; the page reads it from this PC and sends it nowhere
- Linux: text is laid out in whole pixels as on Windows. The overlay's key works on KDE and GNOME through the desktop's own shortcuts service. On COSMIC a notification says when the tests are done
- Linux: what threads wait for is sorted into Windows' groups (drivers, other programs, empty queues); the NVIDIA driver fix for Windows builds is not offered
- A run that is no benchmark result is never counted, ranked, compared or shared, and says why: a deck test whose camera stood still, a camera flight that never left its start, a picture drawn at another size than it was set to, a test of the Test Lab's own tools (HOOK=2, DEEP, CARDTIMES, FLIGHT=lab), a run whose purpose says "not ranked". Runs saved before are judged by the same rule when they are read; their files are not changed
- The deck test turns the camera again unless a test says otherwise (EXTERNAL=world:30). EXTERNAL=deck keeps the camera still and is only for looking at one view
- Community board: the benchmark's own settings are no longer marked as changes for builds that name them with a second prefix (NATIV64_VKX_UPSCALER), nor is a setting given at the build's own default (a pack's own= lines)
- Settings check: a frame cap and frame generation are confirmed from the run's own frames when the log says nothing of them. What neither shows is called not confirmed
- Median fps and average fps are named as such in the window, the reports and the A/B table. Leaderboards, comparisons and the community board use the median, on Windows and Linux, for deck tests and flights
- Linux: the camera flight in builds with no console of their own, as on Windows: the Lab's own flight add-on (libltl-flight.so) is put into the game, finds its script loop by VISE's profiles and flies the same route, clock and weather with the same result lines, checking once a second that its camera draws the picture. `FLIGHT=lab` uses it even in a build that has a console (nativ64: 31.7 fps against 32.2 by its console).
- Overlay: a wrong value of Overlay or BenchOverlay in Settings.txt means the default panel, not a bare fps number
- SCREEN=<name> in a queue file shows a test on that screen, at the size the test asks for with black bars; the run says which screen and card showed it. A run that another window lay over is not counted
- Linux: the Test Lab's own logo in the taskbar for every copy of it, also one started on another Lab folder, in seven sizes. Such a copy never takes the place of the person's own Lab in the menus
- Relay: anonymous stats keep the system they came from
- Linux: input latency from the key, click or mouse movement itself, as PresentMon counts it, for games under X11 (only the time is kept, never which key)
- Linux: a Lab folder that cannot be written is told in a window, as on Windows, not only in a terminal
- Linux: start times of programs and of the PC are right after the PC has slept
- Linux: moving the mouse along a window's edge no longer uses up a little memory each time
- Leaderboard: the heading "Median fps" and its sort arrow are shown whole; columns that do not fit go one at a time, and the row's tip tells what is left out
- Leaderboard: in a small window "Fair" and the arrow that shows a build's runs are no longer cut off
- Linux: a screen plugged in or switched on while the Lab is open is known for games that draw with Wayland
- Linux: another program's crash (a name ending in .exe) is no longer taken for a graphics driver fault; a PC without journalctl still gets its crash record
- Linux: a controller the Lab may not open is noted once, not every three seconds, and one works again after leaving Play and coming back at once
- Linux: saved charts have the letters of the Lab's window
- Linux: the Lab no longer gathers unread window notices in memory; a recorder that ended by itself is told in words
- Linux: pictures the Lab saves have even gaps between their letters
- Linux: buttons and menu entries that are turned off are dimmed once, as on Windows, not twice
- Linux: This PC no longer says GameMode is in use when its state could not be asked
- Linux: when the NVIDIA driver does not answer once, the Lab asks again and no longer starts games on another, weaker card
- Linux: folders in messages, reports and tool descriptions are written with /, and a Windows run's program is named without its whole path in Analysis
- A game that never opens a window is told as that, not as stuck on a menu; the note on tests set aside says "1 test is"
- Linux card timer: says when the game is making shaders (the hook's "pipelines being made"), as a build with the Lab hook does
- Linux: the Lab hook's other half with nothing in the build. The Lab's add-on goes into every game beside the card timer and, while the Lab reads in detail, times the title's recording of each render phase ("title records phase 35: g-buffer") and splits the card's time by the phase its work was recorded in, counts the game's own frames and tells menu from world, in the same block. Cost in nativ64: about 2%, inside the change from run to run. `PHASES=0` leaves it out.

- Every run shows the system it ran on: a small Windows or Linux mark beside its build on the leaderboards, the Benchmark page, Compare, Recent tests, the Community tab and the website's board. Play sessions keep their system too (old ones count as Windows)
- The relay of the 3.0 Labs goes online with one command: tools/report-relay/put-online.sh (tests, the database's 3.0 column if missing, deploy)
- Linux: how busy an Intel Arc card on the xe driver is, from its cycle counters
- Linux: a recording opens with nothing installed. Without Hotspot, the Lab writes the game's samples beside it as text in perf script's layout (0.4 million samples at most) and opens Firefox' profiler, a web page that reads the file in the browser and sends nothing
- Linux card timer: in runs that read the card in detail, the game's own names for its work (Vulkan debug labels) name the card's time, with no hook in the build. Checked in nativ64: its DLSS work is named by NVIDIA's own label; nativ64 does not label its own passes yet
- Linux, AMD and Intel cards: the game's memory in the PC's RAM through the card (Windows' "shared") is read and recorded as on Windows
- Linux: This PC shows whether the kernel's CPU guards (Spectre and its kin) are on, Linux' nearest to Windows' virtualization security
- Linux: the memory record keeps how long programs waited for memory (the kernel's pressure figure); 10% or more is pointed out as a RAM shortage
- Analysis: a run timed by the Lab's own card timer says so, instead of saying the build carries the Lab hook
- A warm-up is no longer ended by a time limit while the game is still making shaders, whoever queued it. Before, one that had not reached the deck or the world after 4 minutes was timed on its loading screen and ended.
- Loading pictures that take turns on the screen are no longer taken for the game's world: the graphics card has to be drawing too. A warm-up of nativ64 was ended while the game was still loading.
- A build that keeps saves in its own layout gets the benchmark save and your own save turned into it, by the build's own converter (in its pack: `saves_convert`).
- The Linux recorder also records the memory a game takes and gives back, by the place in its code; the analysis lists it. Waits in the shortest system calls now name the right place in the program.
- Before a benchmark the Lab also names an open recorder (OBS). On Linux it warns when NVIDIA's driver has said that it is damaged, when a build's driver cache nears 4 GB, and lets games open as many files as the system allows. A run says so when the game drew on another card than the PC's main one.
- On a PC with two graphics cards the Lab records which card draws the desktop, and the report says how many pictures a second reached the screen and how late, when the game draws on the other one (Linux).
- On Linux the frames of a game with NVIDIA Reflex say which pictures are its own and which a frame generator made, when each began, and how long after its input it was seen, as PresentMon tells on Windows.
- The Linux program carries the pictures the deck is known by, the camera turn, the camera flight's route and the names of the card's work, and writes them into its folder. A camera flight's frame times are cut to the flight on Linux too.
- A build pack can give a test a setting that follows another one of the run (`test=NAME={OTHER}`): nativ64's window is now as large as the picture that was asked for (it was drawn at 1280x720).
- nativ64's store of unpacked game data is no longer taken for shaders being made (a camera flight was "not counted" for it), and is off in tests: it fills up from run to run, so no two were alike.
- On Linux a test no longer makes the game stop for a moment: the first moment of timing cost nativ64 a frame of 175 ms, and a picture taken by the Lab 60 to 130 ms. The timer now gets ready while the game loads, and pictures come out of the game's own frames.
- nativ64 now really flies the camera flight. Its own opening shot of the world took the picture back from the flight, which was then timed on the porch: every camera flight of nativ64 before this one is wrong. The flight looks once a second whether its own camera draws the picture, and is FAILED when it does not.
- A run timed for under 20 s is not shared to the community board (the board refuses it): its reason says so.
- ENTERFROM also holds back the Enter presses in a game's window, not only a VIctory build's own key list. CARDTIMES=1 asked of a build without a pass timer is left out with a line in the events and keeps the run off the Card times list.
- A disk is never filled by a game's shaders: shader preparation, a preload, a warm-up or a run is not started with less than 5 GB free where its shaders or results go, and is stopped, saying which disk, when that falls under 2 GB.
- The settings check reads nativ64's own log lines (its DLSS status, Ray Reconstruction and picture size), and a setting given twice (by the build's launcher and by the test) is judged on the value the game really got, not on both.
- PIX is taken out of the Test Lab, on Windows and Linux: under PIX a build compiles its shaders again, which took hours, and its graphics capture often failed to save. Queue files with `PIX=1` or `PIXGPU=1` are refused with a note, saved presets drop those lines, and old runs keep their numbers and boards. Where the card's time goes still comes from `CARDTIMES=1`.
- On Linux, compiling a build uses the system's own Rust installer when it has one (Pop!_OS and Ubuntu do) instead of downloading another; the compilers it gets still go into the Tools folder.
- Build packs you agreed to get their newer copy from GitHub by themselves (checked at most every 6 hours), on Windows and Linux. The events say what changed, line by line; the copy before is kept in `packs\old`. A copy that does not read as the same pack is not taken, and a pack you edited yourself is never replaced.
- A game you close yourself on Linux is no longer counted as a crash on its Play card (it ended with "exit code 143"). Its Play log also names Linux crashes in plain words, as on Windows.
- PRELOAD=1 on a build that is not a VIctory one is left out with a line in the events, instead of starting that build's program with VIctory's preload words.
- Play's Picture shape also works for a build that draws any shape itself (a pack's shape_size=<its size setting>): nativ64 gets 4:3 and wider.
- Community board and stats say the system (Windows or Linux) of every result; Linux and Windows results are never on one board: the Lab shows its own system's, the website has a Windows / Linux switch. The relay needs a migration (migrate-3.0-system.sql) before it goes online.
- Linux, COSMIC: the overlay's key works in games that draw with Wayland too, as a COSMIC keyboard shortcut the Test Lab adds while the game has the keyboard and takes out after (the person's own shortcuts are kept, a key they use is not taken).
- A crash record now quotes the crash report a game writes itself (nativ64: "fatal SIGSEGV ... at address", the thread) and names the cause from it; on Linux the exit code of a big game that took seconds to end is no longer missed.
- The build pack's settings for every test (nativ64: adaptive resolution off, its pad off) are written beside the run (<run>-pack-settings.txt and in the export): the settings file showed only its launcher's choice of the same.
- The analysis says when the card was fully busy at low power: waiting on memory over the PCIe bus, as when video memory overflowed into the PC's RAM.
- A run says once when the game holds 92% or more of the card's video memory, before it gets slow or (some NVIDIA drivers on Linux) the desktop stops.
- One burst of memory going to the page file is no longer called "short of RAM": it has to go on for some seconds.
- The update mark of a build reads releases on Forgejo sites (git.gtahub.st, codeberg.org) as well as on GitHub.

### Intel Arc cards

Intel graphics cards get the same treatment as NVIDIA and AMD cards. Built and checked without an Intel card (see the self test); the card readings still need a run on a real Arc card.

- Card readings on Intel cards come from Intel's own graphics control library (part of every Intel driver), the way Intel's PresentMon reads them: power in watts, clocks, temperatures, fan, how busy the card is, and why it held its clock back (power, heat, current). Before, an Intel card had only Windows' basic readings.
- Intel's shader cache is found where its driver really keeps it (AppData\LocalLow\Intel\ShaderCache, and the shared one in ProgramData). The Lab looked in AppData\Local, so shader compiling and warm-ups went unseen on Intel cards.
- Builds that download their own runtimes (VODKA, Tequila) get Intel XeSS on an Intel card, as they get DLSS on NVIDIA and FSR on AMD.
- The settings check knows XeSS and FSR: a run that asked for XeSS passes only when the game's log shows XeSS made the picture, and fails when the log says XeSS is missing. A run that asked for DLSS no longer passes when another upscaler made the picture. "DLSS mode" is now "Upscaler mode".
- A "DLSS not there" line about DLSS frame generation, or a line under the game's "dlss" heading about XeSS or FSR, no longer counts as DLSS itself being missing.
- The community board keeps XeSS and FSR runs apart from DLSS ones (the picture column says XeSS or FSR). The relay needs its database column added once before it groups them (tools/report-relay/migrate-2.0.13-upscaler.sql); until then it stores every run as DLSS, as before.

## 2.0.12 (hotfix)

Fixes for two bug reports (issues #27 and #28). No new features.

- Frames per second second by second are exact for frame times written to the microsecond. A frame exactly one second after the first could be counted in the second before (51 and 49 frames instead of 50 and 50), depending on when the capture started.
- The deep view no longer puts a graphics card reading with a blank timestamp at the wrong time (row 25 of a ten-a-second file went to 25 s instead of 2.5 s), which could move a clock drop or power limit onto the wrong stutter. A blank timestamp is filled in only when the readings around it are evenly spaced; otherwise that reading is left out.

## 2.0.11 (hotfix)

Fixes for four bug reports (issues #17 to #20). No new features.

- Compare's Export, the agent's compare and What Differs take the middle of each test's runs the same way as the leaderboard. With two runs each, they could name the wrong winner. They no longer say which is better for two tests that are not like for like, and a winner is named only when the median and the mean of the runs agree.
- The guard compares only runs that are like for like (same timed seconds, route, input, console mode, timer and capture tools), and a number a run did not record is no longer read as 0. ab_summary gives no verdict across console modes, timers, or runs whose measured work was not recorded.
- Frames per second no longer depend on the moment the capture started. A second with no frame at all now shows as the worst second (the game froze) instead of being skipped, and a PresentMon file without times has no second-by-second timeline.
- The deep view ties the graphics card's readings to the right second, so a clock drop is shown on the right stutter. Real fps is given only when every frame's type is known.

## 2.0.10 (hotfix)

Fixes for four crash reports sent by 2.0.9 (issues #12 to #15). No new features.

- A game that ends on a DirectX error gets that error as its cause. "Device removed" (the graphics card dropped the game, 0x887a0005), "hung" and "reset" read the same as when Windows reports them. Before, 2.0.9 called such a code "the game's own exit code".
- A game that ends with a normal exit code (0, 1 or -1, the same rule Play uses) is no longer sent as a crash report. That is what happens when someone closes the game's window or a build quits by itself. The record is still kept with the run.
- When Windows gives no reading of the game's video memory, a crash record says "not known" instead of "-1 MB (0%)".

## 2.0.9 (hotfix)

Fixes for four bug reports (issues #4 to #7). No new features.

### Crash reports (issue #4)
- A crash record now keeps the game's exit code, the one sign every program leaves when it closes. When nothing else points to a cause, the record says what that code means: a Windows crash code, 0 (the game quit by itself), or the build's own code.
- A crash with no sign at all says "not known" in plain words. Before, such a report was sent with an empty cause.

### A/B summary (issue #5)
- A run listed twice (or with its name in other capital letters) counts once. Before, two runs listed twice could look like four and give a "REAL" result.
- A run listed as both a test and a reference is left out and flagged.
- A run whose saved result says it is not counted stays out of the means.
- Runs that measured different work (route, timing or input) or used different capture tools get "NOT COMPARABLE" instead of REAL or NOISE. The table is still shown.

### Frame generation, latency and comparisons (issue #6)
- One reading of PresentMon's frame types for the frame-generation check, the analysis and the run details. They now agree, the order of the rows no longer changes the answer, and frames of an unknown type are not called generated.
- Latency without input timing shows "present to screen" alone. Before, two overlapping times were added, so it read too high.
- The Compare table takes the middle of the runs the same way as the leaderboard, so the two can no longer disagree on which setup is faster.
- The shared A-vs-B picture names a winner only when the comparison's own verdict says the gap is real. Otherwise it says "no clear winner" or "not comparable".

### Frame times (issue #7)
- When PresentMon misses a frame's time, it is filled in between the frames on each side, so frames never go backwards in time. Stutters and PC readings stay in the right second on the charts.
- A second with no frames at all (a freeze) keeps its place on the per-second charts.
- Card-time reports cut off mid-line no longer count, and a report without queue times is no longer taken as 0.
- The card-time section says when it used the whole log because no report fell in the timed seconds.

## 2.0.8

### New look for Play
- Build cards have a new face: the build's picture with its name over it, a smaller rank, tags (RR, DualSense, New, Stutters, Needs warm-up, Update available), how it changed against its previous version, when you last played it, a pin star and the Play button. RAM and VRAM have their own place.
- Play settings come in cards (Display, Picture, Controller, Overlay and effects), each with its own Reset. Every on/off is a switch, a changed row has a stripe, and "Default" is one grey label. Each card folds open and shut from its heading and remembers it; a folded card says how many settings it has and how many you changed. Hints sit under a name only where the name does not say it all; the rest are in the tooltip.
- A Picture card for every build that has them: extra ray tracing, Ray Reconstruction (its own switch, with its preset when on), DLSS presets, frame generation and HDR. All start off.
- Motion blur works for every build: a build without its own switch gets the game's own motion blur, written into the save's settings when Play starts. It starts off.
- View, sort, search and Add build moved into the title bar, which now has one shape in both modes: search, the mode's switch and tools, More (Analysis, Results, Events, This PC, the runs count, updates, what's new) and settings. Update shows only when a newer Test Lab is out.
- One 8 px spacing everywhere on the Play page: window edges, under the title bar, beside the scrollbars and between cards. Add build sits at the same spot in Play and Benchmark, and is a card-sized tile that says so when a search matches nothing.
- Play starts a build's game program, not its launcher window.
- The leaderboard's "newest version" is the one released last, not the highest number (bandaid started again at 0.0.x).

### Camera flight, picked in two clicks
- Run a test has a Test choice: Deck spin or Camera flight. Camera flight lists the routes on this PC (Virage downtown 60s comes with the Test Lab); no more typing ROUTE= into Extra settings.
- The Benchmark table has a Deck spin | Camera flight switch at the top. The two never share a leaderboard. The picker beside it chooses the capture tools for a deck spin and the route for a camera flight. Queueing a camera flight switches the table to its route once its first run is in, and Run a test opened from the camera flight side starts on Camera flight.
- The camera flight runs on every build. It hooks into the game once the game's window is up, after a build has finished preparing the game's code (bandaid rewrote that code after the flight had hooked in, so the camera stayed on the deck), and it finds where a build keeps the game's script data instead of assuming one place. When it cannot start, its log says why.
- A build's helper script whose name only contains "play" (LMB's display.ps1) is no longer taken for the build's launcher, which had left its runs with none of its settings.

### Report a bug from the Test Lab
- A bug button in the title bar (both modes) opens a short form: Bug or Request, a title, what happened, and which logs go with it. It shows exactly what will be sent before you send it. Personal things (your user name, folders, PC name) are taken out first. Each one becomes its own issue on the Test Lab's GitHub page. There is no daily limit on these: you only send one when you mean to.
- Automatic bug reports, if you want them. The first time the Test Lab starts it asks once, in a small window: "Help fix bugs?" (Yes / No thanks / Example). You can change it any time in Settings, where See reports lists every report made on this PC. They are off unless you say yes.
- With them on, the Test Lab sends a scrubbed report when a setting did not apply in the game (for example DLSS Quality asked but Balanced used), when a game crashed or froze, or when the window hit an error. At most 5 automatic reports go out a day, so a build that crashes over and over can't flood the issues page; the same problem from the same PC is sent once, and a problem already reported shows as "Known bug" or "fixed" from the GitHub issues.

- A report's sections (log lines, logs, everything as sent) are shown in full in a taller window that scrolls as one page, instead of in small boxes cut off at a few lines.

### Better logs
- After every benchmark run and Play session the Test Lab checks what the game really used against what it was asked for (DLSS mode read from the sizes it draws and shows, preset, Ray Reconstruction, HDR, DLSS missing, a mode changed in the game, an NVIDIA profile setting refused). The result is saved beside the run or the Play log.
- Play sessions keep a small record: the settings handed to the game, that check, a crash note when the game did not close normally, the shader cache before and after, and the PC's state (driver, Windows, free space). The last 5 are kept per build.
- The Test Lab checks itself at start-up and keeps a trail of the last clicks, so a report can say what led up to an error. Logs are capped at 5 MB each.

### Benchmark: no more "player was moved" when nobody touched anything (issue #1)
- A run is no longer thrown away because a screenshot taken while timed did not match the reference pictures of the porch. The benchmark's camera script turns the camera and the player idles, so most timed pictures match none of the few reference views even when nobody touches anything: runs were redone twice and discarded (seen at 4K windowed with DLSS Balanced, and on 1440p runs). Now a run counts as moved only when Windows sees a person's keyboard or mouse while the game's window is in front during the timing (controllers are already kept from the game). Such a run is still done again, up to twice.
- When the porch is not recognised in the pictures (another window size or mode, other lighting, or the camera already turning when the game reaches its world), a run is no longer timed from a fixed 240 s and then not counted: it is timed once the game is in its world with nothing being compiled, the same signal `EXTERNAL=world` uses, and counted. While the Test Lab looks for the porch in the world it takes a picture every 2 s instead of every 5 s.

### Warm-ups
- Warm-ups no longer override a build's own memory limit for making shaders. They now lift only the in-world limit (IN_WORLD_PIPELINE_WORKERS, every thread but two) and leave PIPELINE_WORKERS to the build, which sizes it by the PC's installed and free RAM. Before, a warm-up made shaders on 10 threads even on a 16 GB PC, where VODKA allows 4, and the PC could run out of memory and swap to disk. On a 32 GB PC with 12 threads, VODKA warm-ups now use 8 threads, not 10.

### Screenshots
- The pictures taken during runs come from Windows' own window capture again (`Data\App\Capture\capture-window.exe`, now built from `tools/ltl-capture` with every release and the GitHub build). The program the Test Lab looked for had never been shipped, so it fell back to other ways that fail when another window covers the game: runs lost pictures. When no picture can be taken, the error now says why.

### Closing games
- Ending a run no longer logs "Access is denied" every time. Windows answers that for a game that is already closing; the Test Lab now waits up to 3 s for it to be gone and logs only a game that is really still there.

### Play
- While you play, the Test Lab warns (a toast, and a line in the events) when the PC is short of memory: under 2 GB of RAM free, or Windows over 90% of its memory limit. Then builds make their shaders more slowly and the game can stutter; closing other programs helps.

### Title bar
- The runs counter ("420 runs", "tests waiting", "playing ...") sits on the right beside Update and is never cut off. The left part of the title bar fits by the widths it really needs, not by the window's width: on a narrower window the search box narrows first, then the tool names go (their icons stay), then the name "Leonida Test Lab" (the logo stays), and the window can't be made narrower than the title bar at its smallest. Both modes are fitted the same way, so the name and the Play/Benchmark switch stay in place when the mode changes. The search box narrows only as far as its "Find a build" hint still fits (it used to go down to a fixed 90 px, which cut the hint off). The Lab button's monitor icon is now a 4:3 screen, as tall as the other tools' icons.

## 2.0.7

### Camera-flight benchmark included
- The camera-flight benchmark (`ROUTE=<name>`) now comes with the Test Lab: `Data\App\RouteBench` holds `ltl-route-bench.dll`, the downtown route, the menu-only input script and VISE's game profiles. Nothing to build; the Update button brings it too.
- It is built from this repository on every GitHub build (`tools/ltl-route-bench`, with VISE's core by letilav0, MIT, kept at a fixed version in `third-party/vise`; its licence is in `Data\App\RouteBench\VISE-LICENSE.txt`).
- Routes of your own in `Data\Tools\RouteBench` still win over the ones that come with the Test Lab; the DLL that comes with the Test Lab is used first, so it always matches the version.
- The benchmark stands in for `xinput1_4.dll` beside the game's program for the run only (put back afterwards), which some antivirus programs look at twice.

## 2.0.6

### Warm-ups
- A warm-up queued by an agent is no longer stopped while the game is still making shaders. Past its time limit it goes on until nothing has been written in its shader caches (the build's own and the graphics driver's; not the DirectStorage cache or logs kept beside them) for 5 min. Before, a build compiling on its start screen with a few threads (VODKA 0.7.3: 2 of 12) and writing in bursts was often taken for a waiting start screen, and was stopped after 99 min while still compiling.
- "Compiling" in the events is told by the CPU threads the game keeps busy (1.5 or more), not its share of the whole PC, so it means the same on a 6-core and a 32-thread PC. <run>-state.csv has two more columns: the threads kept busy and the files written in the shader caches so far.
- Warm-ups of builds that have PIPELINE_WORKERS and IN_WORLD_PIPELINE_WORKERS (found in the build's program) make shaders on every thread but two, unless the test sets them. The events say so. Timed runs and Play keep the build's own numbers. VODKA 0.7.3 compiled 2.5x faster this way.

### Added
- **NVIDIA shader heap, set by the Test Lab itself:** before a run on an NVIDIA card, the Test Lab's helper writes the build's shader-heap setting (0x001ABC0F) into the driver's profile for its program, at the value the build asks for (2048 MiB for Popstar, Darner and Frontier; VODKA's own bit). The build's program is read to tell which, never run, so no build gets administrator rights. Nothing is written when the setting is already there; any other outcome is an event. The Play menu's "Fix NVIDIA crash" and its undo work the same way.
- **Universal Camera-Flight Route Benchmarks (`ROUTE=<name|path>`):** Works on **all** builds (`Popstar`, `VODKA`, `Frontier`, `Bandaid`, `popstar-best`, etc.) without requiring VISE installed — auto-stages standalone `Data\Tools\RouteBench\ltl-route-bench.dll` as an `xinput1_4.dll` proxy (embedding VISE's offline core + fixed radians `SET_CAM_ROT` flight engine + LTL gamepad guard), uses a menu-only key script (no camera spin), locks time-of-day to the save's 10:00 AM light, cleans up after the run, and logs per-zone FPS / 1% lows in `run.md`.
- **GTA Hub & Codeberg (`Forgejo`/`Gitea`) fetch support:** Add/update builds directly from `git.gtahub.st` and `codeberg.org` release pages and branches alongside GitHub.
- **Play / Driving Scorecard (`get_play_log`):** Auto-summarizes in-world driving FPS range, 99th-percentile frametime, VRAM/RAM peak, dropped draws, slow first-visit compiles, DLSS config, and shader-replace status.
- **Shader-replace & low-RAM diagnostics:** Surfaces `shader-replace` usable/refused counts in `run.md` and `ab_summary`, and displays `Low RAM (1 worker)` in Play shader warm-up progress when Windows/DXCache memory pressure throttles compilation.

### Runs and results
- Each run is journalled (prepare, launch, capture, validate, publish): an interrupted run is cleaned up from its own records after a restart, its staged files are checked before they are removed, and publishing picks up where it stopped without running the game again.
- Results are saved with a versioned record per run (what triggered the timing, how long, hashes of the route and input scripts). Comparisons flag runs whose workload differs or is unknown, and give a 95% range once each side has three runs.
- Benchmark presets (Data\Benchmark presets): console, timing, route or deck, game settings and capture tools saved under a name; queue_ab takes `benchmark_preset`.
- A check before each run: files, save layout, route, path lengths, tools and space for recordings.
- Baseline watch (opt-in, leaderboard menu): a warning when a build's new result falls below its own baseline on like-for-like runs.
- Diagnostic bundles show the exact text that goes into the zip, with paths and credential-like lines filtered out by default.
- Deck runs default to menu-only input (the camera spin could move the view off the deck).
- WPR: on or off per run in Benchmark, ETL only by default; `WPR_CSV=1` adds the text export. PIX captures are offered only once PIX has finished and saved a non-empty file.
- Route benchmarks record their tick statistics (median, 99th percentile, worst) and have a leaderboard of their own. Their 1% low is the mean of the slowest ticks, not PresentMon's percentile: compare it only with other route runs. Route benchmarks need `ltl-route-bench.dll` (built from `tools/ltl-route-bench`), which is not in the zip.
- Cleanup keeps route files and save backups, skips linked folders, and a `.ltl-keep` file protects a build. Old report archives can be cleared by age.

### Fixed
- The run report and ab_summary warn when a run went without the build's NVIDIA shader-heap setting. They looked for a message no build writes; they now read Popstar's and VODKA's own lines.
- Play presets (`Data\Presets\*.txt`) now resolve subfolder builds (e.g. `popstar-best\Larp`) cleanly, and Play respects `options.ini` defaults (`frame_rate`, `upscaler`, `resolution`, `rr_model`, `stream_budget`) for Larp/Popstar builds when not overridden.
- AMD cards without a monitor plugged in are no longer skipped by AMD's display library, so secondary AMD cards report full sensors.
- AMD shader-cache watching and size tracking now also include `AppData\LocalLow\AMD\DxCache` and `DxcCache`.
- Analysis "like for like" picture checks now detect AMD FSR and Intel XeSS upscaling alongside DLSS.
- Shader-cache watching creates a new build's cache folder first, ignores `.err` logs and null paths safely, and always disposes watchers and counters on exit.

## 2.0.5

### Updates
- When a newer version is out, a box says so when the Test Lab starts, with Update now (the Update button's own steps: download, check, install, restart) and Not now. It waits while a test, a warm-up or a game runs, and the Update button keeps its dot.

### AMD cards
- Runs read the card the game draws on, whatever its maker. On an AMD card: power (whole card, or the graphics chip alone on older cards, labelled as such), temperature, clocks, fan, how busy it is and why it held its clock back, from AMD's own display library and Windows. Every page reads the same card file, and labels say "Graphics card".
- On a PC with two cards, every reading, the PC counters and the driver check follow the card the game actually draws on.
- fps per watt is compared only between runs whose power means the same thing.
- AMD Radeon GPU Profiler captures (RGP=1): one frame after the timed seconds, offered only with an AMD card (RX 5000 and newer). AMD's tools are a "Get it" in the Tools window, checked for AMD's signature.
- Play: AMD Anti-Lag and FSR settings get plain names, and the upscaler list marks DLSS as NVIDIA-only on other cards.
- Release downloads pick the file for the game's card ("amd64" in a name is no longer taken for an AMD build).
- Each run records how much the driver's own shader cache grew.

### Fixed
- Updates are copied and checked before they replace the program, so a failed update never leaves a broken Test Lab. Downloads without a published checksum are refused.
- Reading program files, deck pictures and the graphics driver no longer happens on the window's thread.
- The "driver changed" warning compares like with like.
- Play page: warm-up Stop and shader sizes use the build's own name, a note being typed is kept, and a desktop shortcut's Play waits for a running test.
- A Bluetooth DualSense is read right, and the controller ring stays on the picked card.
- A leaderboard row whose files were moved no longer says "checking" forever.
- A card's memory size is read in every form drivers store it.

## 2.0.4

### Fixed
- After an update, the Test Lab's admin helper (it runs PresentMon) now closes with the old window, and the new version starts its own helper with its first test. Before, the old helper kept running the replaced program until a reboot, so helper fixes in an update did not take effect and the old program file could not be deleted.

## 2.0.3

### Fixed
- The window no longer stops refreshing when the pointer rests on a build card as the Test Lab opens. A tooltip's timer stopped every other timer in the window (the queue, toasts, the controller and agent requests too).
- A frozen game can no longer hang the test runner.
- The run time limit never cuts a run while it is being timed.
- Runs timed from the world at 30 fps are no longer thrown out as start screens.
- A run done again never reuses the files of its earlier try.
- A download that breaks leaves the build that was there whole.
- Benchmarking from a link never replaces a different build that has the same folder name.
- One bad queue file never stops the queue.
- One bad deck picture no longer turns deck recognition off.
- A failed restart leaves the Test Lab working as it was.
- Only one Play at a time. Closing the Test Lab during Play gives the queue back.
- Notes stay with their build when you switch builds while typing.
- Shader caches can't be cleared during a warm-up.
- Benchmark again and the fair A/B test buttons no longer stay off after a run finishes.
- The Newest sort works, and the settings check reads the run's own game log.
- The fair check badge is never stuck on Checking.
- Controller moves no longer lose every other press.
- Cleanup never deletes files under a running test.
- Runs that are skipped before their game starts get a final status.
- Missing values show a dash instead of NaN, and charts with no data no longer break.
- The name you type in Add build is the name shown for a folder or exe you add.

### Faster
- The Benchmark view, its dashboard and run pages read run files in the background, so the window never waits on them.
- The Analysis and Events windows load in the background.
- Queuing a benchmark no longer freezes the window for half a second while it checks what else is busy.

## 2.0.2

### Fixed
- Play shows every build you added, also the ones not benchmarked yet (a "new" card each). Before, a new install showed "0 builds" after adding some.
- A build that had its shaders in the old shared cache folder keeps using it after an update, so it does not compile them again.
- Play passes the Series X or S you pick to every fork, not only to VIctory itself.
- Play passes the intro-skip key presses and other settings under a fork's own names (LARP_, VCRR_...), as benchmarks already did.
- A launcher that sets a fork's own settings (LARP_..., VCRR_...) is read in full when a build is added.
- A launcher at the top of a release (play-x.cmd beside bin\) is found when the game is in bin\.
- A release with several downloads (NVIDIA and AMD, or the source) gets the one for this PC. A .7z or .rar build says it has to be unpacked by hand instead of downloading the source code.
- A direct link to a fork's exe keeps its name (vodka.exe), so it is recognised.
- Two versions of one fork added from their release links get two names (funk-larp-v1.5.2, funk-larp-v1.5.3) instead of the second replacing the first.
- Picking a launcher (vodka-launcher.exe) instead of the game adds its folder, and the game in it.
- A folder of yours named "builds" holding several releases no longer gives them all one name.
- A build being unpacked or compiled while the Test Lab is open shows once it is ready, without a restart.
- Settings.txt can no longer be emptied when two parts of the Test Lab save an option at the same moment.
- A Play start that fails says why and leaves queued tests as they were.
- No "Test finished" pop-ups for old runs when the Test Lab starts.
- A shader warm-up that ends at once is reported as failed, not "warmed".
- The update check reads any version tag, and says so when it cannot.
- A Test Lab unzipped where it cannot write says so instead of closing.

### Faster
- The build list loads about 7 times faster when the Test Lab starts.
- An update removes the old version of the app once the new one runs.
- Play opens in about a second instead of up to 20: pictures and memory lines fill in after the cards, on a worker.
- The window opens with its builds already in it. Each run's picture and what each build's program offers are remembered, so a start reads no screenshots or programs.

### Play
- Warm up sits beside Play (a dot: never done for this build). While it runs it turns into Stop, and the step it is on (finding shaders, translating, making pipelines) shows with its numbers and a bar.
- A warm-up runs only when you press Warm up. Closing the Test Lab asks first and stops it; an update's restart stops it too. What it made is kept, so the next Warm up goes on from there.
- Update in the top bar: gets the newest Test Lab from GitHub and puts it in place, showing each step (checking, downloading with MB and %, verifying, installing, restarting) and which one failed if one does. A dot shows when a newer version is out.
- The buttons under Play are one quiet row: Shaders, Helpers, What's new, Notes and a ... menu (pin, desktop shortcut, its folder), with the controller at the end.
- Helpers shows tick boxes for its switches, the start-up choice as three options, and the keys in game as a list.
- What's new opens as a page to read (headings, lists) instead of a log.
- Menus, tooltips and progress bars use the window's own dark look everywhere.
- Warm up uses each build's own command (prepare-shaders, preload or precompile) with its Play settings and saved settings, so Play uses what it made. A build with none says so.
- No warm-up starts while a benchmark or a game runs, and queued tests wait for a warm-up to end.
- The Test Lab shows its own patch notes on the first start after an update (right-click Update any time).
- Notes, Update and log windows have the Test Lab's own frame, and every window has slim dark scroll bars.

### Benchmarks and analysis
- Screenshots keep only the game's picture (no title bar, borders or black bars) on every way they are taken; the reference pictures of the deck match.
- Tests also use the shader cache a build keeps in its own folder (copied into its test cache, new files only).
- Analysis: busiest locks (where the game's working threads wait), shortcuts the build took (dropped draws, skipped speed-ups, fallbacks), slowest shaders to build.
## 2.0.1

### Fixed
- Builds added from their own folder now show in the build menu. A build that starts through a PowerShell launcher (funk-larp, vcrr and others) was saved without its game program, so it never appeared.
- Builds that ship as `<release>\Larp\bin\larp.exe` (LarpCity, Popstar and others) each get their own name instead of all becoming "Larp".
- An added build is named after its release folder, not "bin".
- Each build keeps its own shader cache. Builds that ship as `<release>\Larp\bin\larp.exe` used to share one cache folder (`Data\Cache\Larp` or `Data\Cache\bin`), which mixed their shaders. Such a build warms up once more after the update; the old shared folder can be deleted.
- A link to a GitHub `/releases` page now gets the newest release. A link to a web page that is not a build says so and leaves nothing behind.

### Safer
- When a build is added, the Test Lab briefly starts the game to see how its launcher runs it. That start now gets its own copy of the benchmark save, so it can never touch your own saves.
## 2.0

### A new window
- Two modes: Play (a launcher for every build you add) and Benchmark (the leaderboards).
- A new leaderboard: each row shows its own run's picture from the deck, the build's version, its upscaler, frame cap and resolution, and whether the run was fair.
- Only the newest version of each build is on the main list. A/B experiments, runs with generated frames and runs with capture tools each go on lists of their own, so they never mix with plain runs.
- Head to head: mark any two builds A and B to see every number side by side, the frame times of both, and the settings that differ.
- Compare pictures: both deck screenshots with a divider you drag.
- A share card for Discord, with the result, your PC and the settings.
- New windows: Events (what the runner did and why), This PC (hardware, Windows settings, folders, disk space), Analysis, and Tools.
- Before your first benchmark, a short note explains what happens: the warm-up, the start screens, the camera turning on the deck of Jason's house while PresentMon times it. The ? in the Benchmark window shows it again.

### More reliable runs
- The runner reads what the game is doing (compiling, on a menu, loading, in the world, frozen, crashed) and acts on it instead of waiting fixed times.
- It presses Enter through the start screens until the world, closes a game stuck on a menu and runs it once more, and keeps the PC awake.
- A game still compiling its shaders is never cut off.
- Only one Test Lab runs at a time, and it can update itself (Settings > Check for updates).

### Fairer tests
- Frame generation is detected; those runs go on a list of their own.
- Checks before a run (preflight), and after it the Analysis shows whether each setting really took effect in the game's log.
- A 44-second option: two full turns of the camera, so every run sees the same views.
- `INI=` for builds that read some options only from their settings file.
- Unknown settings one or two letters from a real one are refused as typos.

### Analysis (Advanced mode)
- Pages by category: Summary, Frames, CPU, Memory and disk, Graphics card, Inside the frame, Picture, Problems, Setup.
- Where each frame's time goes, how frames were delivered, stutters with their causes and rhythm, how hungry the graphics card was, upload traffic, a loading breakdown, the card's time pass by pass (`CARDTIMES=1`), a crash catcher, and the top findings first.
- From Windows' own recording: whose code used the CPU, what threads waited for, which programs took the CPU, which files were read, and function names.

### Between builds
- Why one build is faster than another, the best of each build, what changed in an update, the builds inside a build, a queue of what other builds do faster, a hook comparison, and a guard that warns when your build's newest result is worse than a reference.

### Also
- A storage limit for raw recordings, shown in This PC; the oldest go first.
- Every tool it downloads asks first, and Rust and Microsoft's files are checked against their makers' checksums.
- Play: sessions, the builds' own helpers, a shader cache panel, a desktop shortcut.
- Agents: preflight, checked calls, and the code map and rules in AGENTS.md.

### Fixed
- Release candidates count as older than their release; a variant is not a newer version.
- Two builds whose game sits in a folder of the same name no longer share one Play shader cache.
- A game standing still in the world is not taken for one stuck on a menu.
- The PIX capture key is pressed only when the game is really in front.

### Removed
- Tracy captures. Windows' own recording now shows what they did, so Advanced mode downloads nothing any more. Runs that had a Tracy capture still show it in Analysis.

### Known issues
- The PIX graphics capture (`PIXGPU=1`) is experimental: expect it not to work correctly. PIX takes the capture but often fails to save it.

## 1.2

New
- The first time it opens, the Test Lab asks whether to turn on Advanced mode and download its tools (Tracy from
  its GitHub release; Microsoft's C++ compiler and Windows SDK from Microsoft; nothing installed).
- Settings > All tools: every tool the Test Lab uses or works beside (PresentMon, Tracy, Microsoft's compiler, Windows
  Performance Recorder, nvidia-smi, Windows Performance Analyzer, PIX), where each comes from and whether it is on
  this PC. "Get it" downloads PIX straight from Microsoft's servers (the newest installer, found on Microsoft's own
  download page), checks the signature, and installs it; Windows Performance Analyzer comes from the Microsoft Store
  through winget. Agents: `list_tools`, `get_tool`, `open_tool_page`.
- Tools in every run: Settings > Tools in every run and the Tools window's "Use in every run" (Settings.txt
  `ToolOn.<id>`; agents: `set_tool`, `list_tools` `on_in_runs`). After "Get it" installs a tool, a box asks whether
  to use it in every run. A queue file's own key wins (`TRACY=0`, `WPR=0`, `PIX=0`, `NVSMI=0`); `TOOLS=0`
  keeps Settings out of a run (for speed tests). Each run records its tools in `<run>-tools.txt`, run.json and run.md.
- PIX timing captures of the timed seconds (`PIX=1`, `<run>.wpix`, pixtool attaches to the game); the Analysis
  window opens them in PIX, and WPR traces in Windows Performance Analyzer. Captures are big (a PIX capture of 30 s
  was about 1 GB) and cost frames, which is why they get their own leaderboard.
- A leaderboard per set of capture tools (Tracy, WPR, PIX): runs with captures are no longer left
  off, they go on their own board ("Series X · Tracy + PIX"), picked on the leaderboard's header. Compare, the fair
  A/B test, `compare` and `ab_summary` say so when two setups ran with different tools; Report.md has a table per set;
  `leaderboard` takes `tools`.
- Fair A/B tests for agents: `queue_ab` queues a change and its reference in turns; `ab_summary` puts the set in one
  table (fps, lows, stutters, RAM, VRAM, commit, the build's memory lines, the picture) with flags for runs not to trust.
- Deep runs: `DEEP=1` (Tracy with big heap blocks and GPU zones, the diagnostics build, nvidia-smi's every useful
  field ten times a second), or `TRACY_ALLOC=1` / `TRACY_GPU=1` alone. Finer Tracy sections on the submitting thread.
- `WPR=<profiles>`: a Windows Performance Recorder trace of a run (wpr.exe comes with Windows), with a CSV beside it.
- Presets (`Data\Presets\<name>.txt`): play a tested build with settings of its own.
- `PRELOAD=1`: the build's own shader and pipeline preload before the run; `PRELOAD_SETTINGS=1` passes the run's
  settings to it.
- Launcher releases (VIctoryLauncher) run with the player's own victory folder (warmed shaders, F1 settings);
  `HOME=user|lab` chooses.
- Queue files are checked when they come in; a file that cannot run as meant is set aside with the reason.

Changed
- While you play, queued tests wait; the Test Lab only ever closes games it started itself.
- Queue files are written as `.tmp` and renamed; a file that cannot be read is passed over and tried again later;
  a queued file is never deleted or written over; finished runs' names are never handed out again.
- One `--console` only (the test's own wins over its launcher's).

## 1.1

New
- Advanced mode (Settings): an Analysis window for every run with ten categories, hover charts,
  per-thread wait breakdown, memory through the run, and why the run closed. Also written as
  analysis.md / analysis.json. Agents read it with `get_analysis`.
- Run log per build, the stage each run reached, and loading times per stage.
- Memory is sampled during every run; a warning is logged when Windows is nearly out of it.
- Play sessions are logged (`get_play_log` for agents).
- Right-click menus on the leaderboards and on Recent tests, with Analysis first.
- Panels are resizable (columns and the bottom panel); sizes are remembered.
- Test keys: `ENTERFROM`, `RUN` for a build's own commands (for example a shader precompile).
- Every VIctory build compiled by the Test Lab gets Tracy timing markers, including named sections for the main
  work (submit, heap pass, translate, present, pipelines, waits). They cost nothing in normal runs; any such build
  can take a Tracy capture. The "Tracy capture" box on the + window is gone. Settings has a switch to turn the markers off; a build
  that does not compile with them gets its original files back and is compiled again without them.
- A game that closes by itself before it was timed (often a crash while loading) is run once more.

Changed
- Smaller top bars and Compare panel.
- Advanced mode no longer ticks "Tracy capture" by default: Tracy runs are slower and stay off the
  leaderboard, so they are a choice per run.
- The Analysis button opens the build or test clicked last; one Analysis window at a time.
- Tracy captures are opened from the Analysis window ("Open in the Tracy profiler"), not the Results menu.
- Runs that stayed on a start screen (a steady 30 fps, few draws) are not counted.
- Runs timed away from the benchmark spot stay off the leaderboards.
- CPU use is read from Windows' "% Processor Time" (the old counter could read 100% wrongly).
- A build's cache inside its own folder is moved to Data\Cache.

Fixed
- Launcher picking: helper scripts (download, build, install) are no longer taken for the launcher;
  a .cmd that only hands over to a .ps1 is read through.
- PowerShell launchers: options that are off by default are left out; settings are read again on
  every run.
- A wrapped PresentMon start time no longer breaks the charts.
- Restarting the Test Lab no longer closes a game started with Play.
- Lines that only search for a setting name are no longer read as setting it.
- Tracy builds pin tracy-client 0.19.0 / tracy-client-sys 0.30.1: a newer client speaks a protocol the bundled
  Tracy 0.14.1 tools cannot read, and the capture came out empty.
- Checkbox text in the + and Free up space windows wraps instead of running off the edge.
- The Compare panel's pictures shrink with the panel, so the build names under them are never cut off.
- An older run's leftover loading line is replaced by its real result in the Analysis window.
- The deck pictures in the repository now match the ones the release uses.
- Analysis on a setup whose runs are older than the Analysis window says so, instead of "benchmark it first".

## 1.0

First release.
