-- Community results (one row per shared timed run). Make once: npx wrangler d1 execute ltl-results --remote --file=schema.sql
CREATE TABLE IF NOT EXISTS results (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  received TEXT NOT NULL,
  pc TEXT NOT NULL,              -- salted hash of the Lab's random id: counts PCs, says nothing about them
  lab_version TEXT NOT NULL,
  test TEXT NOT NULL,            -- benchmark | deck-spin | camera-flight
  save_fingerprint TEXT NOT NULL DEFAULT '',  -- hash of the save the test started from
  width INTEGER NOT NULL, height INTEGER NOT NULL,
  dlss_mode TEXT NOT NULL, rr INTEGER NOT NULL,
  upscaler TEXT NOT NULL DEFAULT 'dlss',   -- dlss | xess | fsr: what made the picture (dlss_mode is that upscaler's mode)
  build_name TEXT NOT NULL, build_version TEXT NOT NULL, build_fingerprint TEXT,
  gpu TEXT NOT NULL, gpu_vram_gb REAL, cpu TEXT NOT NULL, ram_gb REAL, driver TEXT, windows_build TEXT,
  fps_median REAL NOT NULL, fps_average REAL, low_1 REAL NOT NULL, low_01 REAL, stutters INTEGER, frametime_p99_ms REAL, seconds REAL,
  cpu_busy_ms REAL, gpu_busy_ms REAL,
  changes TEXT,                  -- what the run changed from its build's defaults, JSON [{setting, value, why}] (the board's *); NULL: none
  system TEXT NOT NULL DEFAULT 'windows',  -- windows | linux: never on one board (results.js SYSTEMS)
  timing TEXT,                   -- locked: everything in the test the same in every run (Lab 3.2); blur-off: not locked, motion blur off (Lab 3.2); else the older version of the test, and of a
                                 -- camera flight from a Lab before 3.0.1 (flights.js): adjusted | old (may read high); NULL: nothing more to say
  original TEXT,                 -- adjusted: the numbers as they were sent, JSON
  parts TEXT                     -- benchmark: its parts' own numbers, JSON [{name, seconds, fps_median, low_1, low_01}]; NULL: another test
);
CREATE INDEX IF NOT EXISTS results_received ON results(received);
CREATE INDEX IF NOT EXISTS results_pc ON results(pc);   -- (finds a run that is sent a second time)

-- How much each address sent today (worker.js tooMany): only a salted hash of the address and the day, gone the next day.
CREATE TABLE IF NOT EXISTS sent (day TEXT NOT NULL, who TEXT NOT NULL, what TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, who, what));

-- Anonymous stats (POST /stats, src/Ltl.Core/Stats.cs): one row per event. Add to an existing database the same way (IF NOT EXISTS).
CREATE TABLE IF NOT EXISTS stats (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  received TEXT NOT NULL,
  pc TEXT NOT NULL,              -- salted hash of the Lab's random id, as in results
  kind TEXT NOT NULL,            -- crash | warmup | play | run | lab
  lab_version TEXT NOT NULL,
  build_name TEXT, build_version TEXT,
  gpu TEXT, gpu_maker TEXT, vram_gb REAL, driver TEXT, cpu TEXT, cpu_threads INTEGER, ram_gb REAL,
  data TEXT NOT NULL,            -- the event's own numbers and short words, as JSON
  system TEXT NOT NULL DEFAULT 'windows'   -- windows | linux
);
CREATE INDEX IF NOT EXISTS stats_kind ON stats(kind, received);
