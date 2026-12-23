# Changes

## 3.0.3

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
