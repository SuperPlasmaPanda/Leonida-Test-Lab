// The camera flight in a build with a Lua console of its own (a pack with flight=<setting for its control folder>).
//
// Other builds fly with the Lab's ltl-route-bench library or with larp's own script host, both made from
// tools\ltl-route-bench\src\bench.rs. This is the same flight said in Lua: the same route file, the same phases (wait for
// the world, hold each zone's first point, fly it), the same camera, clock and weather, and the same "bench route:" lines
// in <run>-route.txt, so everything that reads a flight reads this one.
//
// The build takes a command as a file ctl/<name>.req and answers in ctl/<name>.done ("ok ..." or "refused ..."). What the
// script says comes back in events.jsonl, one JSON line each: "note" lines are the flight's own lines, "section_begin"
// and "section_end" are a zone's start and end, on the same clock as the frame timer's (CLOCK_MONOTONIC).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ltl
{
    sealed class ScriptFlight
    {
        const string Name = "ltl-flight.lua";
        readonly string folder, results, script; readonly Action<string> tell;
        int asked, seen; bool running, over; string refused; DateTime askAgain;
        double sectionAt;

        // Made before the game starts: the control folder, empty, and the script for this route.
        internal ScriptFlight(string folder, string routeFile, string results, Action<string> tell)
        {
            this.folder = folder; this.results = results; this.tell = tell;
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.CreateDirectory(Path.Combine(folder, "ctl"));
            script = Script(File.ReadAllLines(routeFile));
            File.WriteAllText(Path.Combine(folder, Name), script);   // (for reading: the game gets it through the command)
        }

        // Once a second while the game runs: start the script when the game takes it, and write down what it said.
        internal double AgainS = 2;   // (how long after a "not yet" the game is asked again; a check asks sooner)
        internal void Poll()
        {
            if (over) return;
            ReadEvents();
            if (running || over) return;
            var request = Path.Combine(folder, "ctl", $"flight-{asked}.req"); var answer = Path.ChangeExtension(request, ".done");
            if (asked > 0 && File.Exists(answer))
            {
                var said = U.Read(answer).Trim(); if (said == "") return;
                File.Delete(answer);
                if (said.StartsWith("ok")) { running = true; tell("the camera flight's script is running in the game"); return; }
                if (said != refused) tell($"the game does not take the camera flight yet ({said})");   // (once per reason)
                refused = said; askAgain = DateTime.UtcNow.AddSeconds(AgainS); return;
            }
            if (DateTime.UtcNow < askAgain) return;
            // (no answer in 15 s: the build itself answers after 10, so this command was never taken; it is taken back)
            if (asked > 0 && File.Exists(request)) File.Delete(request);
            asked++; askAgain = DateTime.UtcNow.AddSeconds(15);
            request = Path.Combine(folder, "ctl", $"flight-{asked}.req");
            File.WriteAllText(request + ".part", $"script start {Name} alone\n{script}\n"); File.Move(request + ".part", request);
        }

        void ReadEvents()
        {
            var file = Path.Combine(folder, "events.jsonl"); if (!File.Exists(file)) return;
            var text = U.Read(file); var end = text.LastIndexOf('\n'); if (end < 0) return;   // (whole lines only)
            var lines = text.Substring(0, end).Split('\n');
            for (; seen < lines.Length; seen++)
            {
                object e; try { e = Json.Parse(lines[seen]); } catch (Exception x) { tell($"a line of the flight's events could not be read ({x.Message}): {lines[seen]}"); continue; }
                var at = Json.N(e, "t") ?? 0;
                switch (Json.S(e, "kind"))
                {
                    case "note": Write(Json.S(e, "text")); break;
                    case "section_begin": sectionAt = at; Write($"bench route: clock {Zone(e)} start {Ticks(at)}"); break;
                    case "section_end": Write($"bench route: clock {Zone(e)} end {Ticks(at)}"); break;
                    case "dropped": Write("bench route: FAILED: the game lost some of the flight's lines"); over = true; break;
                    case "script_end": Ended(Json.S(e, "reason") ?? "?"); break;
                }
            }
        }

        // The game ends a script when the player or the world changes, so one that started behind the loading screen is
        // started again; one that ended in the middle of the flight has failed.
        void Ended(string reason)
        {
            if (File.Exists(results) && Regex.IsMatch(File.ReadAllText(results), @"bench route: (result-v1\||FAILED: )")) { over = true; return; }   // (flown, or the script said itself why not)
            if (sectionAt == 0 && (reason == "player-change" || reason == "host-change" || reason == "replace")) { if (reason == "replace") return; running = false; refused = null; askAgain = DateTime.UtcNow.AddSeconds(1); tell($"the world was loaded ({reason}): the camera flight starts again"); return; }
            Write("bench route: FAILED: the game ended the flight's script: " + reason); over = true;
        }

        void Write(string line) => File.AppendAllText(results, line + "\n");
        static string Zone(object e) => Regex.Match(Json.S(e, "name") ?? "", @"\d+").Value;
        static string Ticks(double seconds) => ((long)Math.Round(seconds * System.Diagnostics.Stopwatch.Frequency)).ToString(CultureInfo.InvariantCulture);

        // The route file as a Lua table, and the flight. A line that bench.rs would not take is an error here too.
        internal static string Script(IEnumerable<string> route)
        {
            var lua = new StringBuilder("local route = { name = \"route\", start = 20, settle = 8, fov = 50, zones = {} }\nlocal zone\n");
            string N(string s) => U.TryD(s, out var v) ? v.ToString("R", CultureInfo.InvariantCulture) : throw new InvalidDataException("not a number: " + s);
            bool zones = false;   // (a field of view after a zone's line is that zone's own)
            foreach (var raw in route)
            {
                var w = raw.Split('#')[0].Split(new[] { ' ', '\t', '\r' }, StringSplitOptions.RemoveEmptyEntries); if (w.Length == 0) continue;
                try
                {
                    switch (w[0])
                    {
                        case "route": lua.Append($"route.name = \"{Regex.Replace(string.Join(" ", w.Skip(1)), "[^A-Za-z0-9 _.-]", "")}\"\n"); break;
                        case "start": case "settle": lua.Append($"route.{w[0]} = {N(w[1])}\n"); break;
                        case "fov": lua.Append($"{(zones ? "zone" : "route")}.fov = {N(w[1])}\n"); break;
                        case "zone": zones = true; lua.Append($"zone = {{ name = \"{Regex.Replace(w[1], "[^A-Za-z0-9_-]", "")}\", seconds = {N(w[2])}, clock = {{}}, weather = {{}}, points = {{}} }}\nroute.zones[#route.zones + 1] = zone\n"); break;
                        case "hold": if (!zones) throw new InvalidDataException("no zone yet"); lua.Append($"zone.hold = {N(w[1])}\n"); break;
                        case "clock": if (!zones) throw new InvalidDataException("no zone yet"); lua.Append($"zone.clock[#zone.clock + 1] = {{ {N(w[1])}, {int.Parse(w[2], CultureInfo.InvariantCulture)} }}\n"); break;
                        case "weather": if (!zones) throw new InvalidDataException("no zone yet"); lua.Append($"zone.weather[#zone.weather + 1] = {{ {N(w[1])}, {uint.Parse(w[2], CultureInfo.InvariantCulture)} }}\n"); break;
                        // (the player is in this zone's picture: here they always stand where the save left them, on the deck. Only a locked route has them cross their arms)
                        case "player": if (!zones) throw new InvalidDataException("no zone yet"); if (w.Length > 1) N(w[1]); break;
                        case "p": if (!zones) throw new InvalidDataException("no zone yet"); lua.Append($"zone.points[#zone.points + 1] = {{ {string.Join(", ", w.Skip(1).Take(6).Select(N))} }}\n"); if (w.Length < 7) throw new InvalidDataException("a point needs six numbers"); break;
                        default: throw new InvalidDataException("not a route line");
                    }
                }
                catch (Exception x) when (x is InvalidDataException || x is FormatException || x is OverflowException || x is IndexOutOfRangeException) { throw new InvalidDataException($"the route's line \"{raw.Trim()}\" cannot be read: {x.Message}"); }
            }
            return lua + Flight;   // (its clock and weather lines in any order, as bench.rs takes them)
        }

        const string Flight = @"
local function say(...) bench.note('bench route: ' .. string.format(...)) end
local function fail(text) say('FAILED: %s', text); error(text) end
for i, z in ipairs(route.zones) do assert(#z.points >= 2, 'zone ' .. z.name .. ' needs a path of two points or more') end
for _, z in ipairs(route.zones) do for _, lines in ipairs({ z.clock, z.weather }) do table.sort(lines, function(a, b) return a[1] < b[1] end) end end
assert(#route.zones > 0, 'no zones')

-- The game's functions the camera library does not have (the same ones bench.rs calls).
local IS_SCREEN_FADED_IN, REVOKE_SCREEN_FADE_OUT, DISABLE_PENDING_ITEMS = 0x0430B50DC8065BD9, 0x4CEEDCC24AA10604, 0xAEB8E37D5C576D96
local SET_WEATHER_TYPE = 0x01F6A4A5A6E8B0E5
local SET_CAM_ACTIVE, RENDER_SCRIPT_CAMS, SET_FOCUS_POS_AND_VEL = 0x9EC7FF3778D6A435, 0x1B6BD1B0CCD7EE98, 0x99BABF1DDA091077
local missing = {}
local function try(what, id, ...)
  local ok, result = pcall(native, id, ...)
  if not ok and not missing[what] then missing[what] = true; say('note: this build does not let a script %s: %s', what, tostring(result)) end
  return ok, result
end

local total = route.start
for _, z in ipairs(route.zones) do total = total + z.seconds + (z.hold or route.settle) end
say('%s loaded, %d zones, about %.0f s once in the world', route.name, #route.zones, total)

local function turned(a, b) return (b - a + 540) % 360 - 180 end
-- Where the camera is at t seconds of a zone: straight between two points, the yaw turned the short way round.
local function at(points, t)
  local i = 2
  while i < #points and points[i][1] <= t do i = i + 1 end
  local a, b = points[i - 1], points[i]
  local k = b[1] > a[1] and math.max(0, math.min(1, (t - a[1]) / (b[1] - a[1]))) or 1
  local function mix(n) return a[n] + (b[n] - a[n]) * k end
  return vector3(mix(2), mix(3), mix(4)), vector3(mix(5), 0, a[6] + turned(a[6], b[6]) * k)
end
local cam, was, wasAt
local view = route.zones[1].fov or route.fov   -- (the zone's field of view)
local function place(points, t)
  local pos, rot = at(points, t)
  if not cam then
    local made, new = pcall(camera.create, { at = pos, rot = rot, fov = view, focus = false })
    if not made then return new end   -- (the game's cameras are not ready while it still loads)
    cam = new
    cam:show()
    player.freeze(true)
  end
  cam:move(pos); cam:turn(rot)
  -- The view is taken again at every frame, as bench.rs does it: the game's own first shot of the world gives it back to the game when it ends,
  -- and the whole flight was then drawn from the porch. The world is loaded around the camera, not around the player.
  try('keep its camera on', SET_CAM_ACTIVE, cam._handle, true)
  try('keep the view', RENDER_SCRIPT_CAMS, true, false, 0, true, false, 0)
  local now = bench_now(); local dt = wasAt and now - wasAt or 0
  local speed = dt > 0 and dt < 1 and (pos - was) / dt or vector3(0, 0, 0)
  if #speed > 150 then speed = vector3(0, 0, 0) end   -- (a jump between zones is no speed)
  try('load the world around its camera', SET_FOCUS_POS_AND_VEL, pos, speed)
  was, wasAt = pos, now
  try('hold the picture bright', REVOKE_SCREEN_FADE_OUT, 0, false, false)
  try('hide waiting messages', DISABLE_PENDING_ITEMS)
end

-- Is the picture on the screen drawn by the flight's camera? Known by its field of view, which the game tells of whichever camera draws
-- (the game's own were 33 degrees on the porch). While the flight waits it is a little off the route's, so that no camera of the game's has it by chance.
local WAITING = 0.37
local function ours(fov) return math.abs(camera.rendered_fov() - fov) < 0.05 end

-- The clock and weather lines of a zone due by t; next holds how many are done.
local NAMES = { [1632247697] = 'sunny', [916995460] = 'clear', [3976243047] = 'cloudy', [3146353965] = 'overcast', [1420204096] = 'rain', [3592150529] = 'fog' }
local function conditions(z, next, t)
  while z.clock[next.clock] and z.clock[next.clock][1] <= t do world.time(z.clock[next.clock][2], 0); next.clock = next.clock + 1 end
  while z.weather[next.weather] and z.weather[next.weather][1] <= t do
    local hash = z.weather[next.weather][2]
    if NAMES[hash] then world.weather(NAMES[hash]) elseif hash ~= 0 then try('set the weather ' .. hash, SET_WEATHER_TYPE, hash, true, false, true, 0.0, false, false) end
    next.weather = next.weather + 1
  end
end

-- Average, 1% low (the slowest hundredth together), slowest, median and 99th percentile, as bench.rs counts them.
local function numbers(frames)
  if #frames == 0 then return 0, 0, 0, 0, 0, 0 end
  local sorted, sum = {}, 0
  for i, ms in ipairs(frames) do sorted[i] = ms; sum = sum + ms end
  table.sort(sorted, function(a, b) return a > b end)
  local n, slow = (#sorted + 99) // 100, 0
  for i = 1, n do slow = slow + sorted[i] end
  return #frames * 1000 / math.max(sum, 0.001), n * 1000 / math.max(slow, 0.001), sorted[1], sorted[#sorted // 2 + 1], sorted[math.min(#sorted // 100, #sorted - 1) + 1], sum / 1000
end

-- The world: the player exists and the screen has faded in. With start 0 the camera already waits at the first point.
while not pcall(player.position) do Wait(0) end
local pre = false
while true do
  if route.start <= 0 then
    if not place(route.zones[1].points, 0) and not pre then pre = true; say('pre-streaming zone 1 behind loading screen') end
  end
  local ok, shown = try('see whether the screen has faded in', IS_SCREEN_FADED_IN)
  if not ok or shown then break end
  Wait(0)
end
if route.start <= 0 then say('screen faded in; starting zone 1')
else say('the world is shown; the first zone in %.0f s', route.start); Wait(math.floor(route.start * 1000)) end
-- Holds a zone's first point until the picture on the screen has been the flight's for that long without a break. A camera made while the world still loads
-- draws at first, and is lost without a word when the game's own first shot of the world comes (the whole flight was then drawn from the porch): a new one
-- is made then, and the time counts from the start again. So the world has had the whole time to load, as after the fade in on Windows.
local cameras = 1
-- (The game also fades to black and back once more some seconds after the world is first shown, and black pictures are drawn so fast that a flight timed
-- through them reads too high: the picture has to be there as well.)
local function black()
  local ok, shown = try('see whether the screen has faded in', IS_SCREEN_FADED_IN)
  return ok and not shown
end
local function hold(points, seconds)
  seconds = math.max(seconds, 2)
  local since, lost, dark
  while true do
    local now, why = bench_now(), place(points, 0)
    if not why then cam:fov(view + WAITING) end
    if not why and black() then
      if since then since = nil; say('the game took the picture away') end
      lost = nil; dark = dark or now
      if now - dark > 60 then fail('the game\'s picture did not come back in a minute') end
    elseif not why and ours(view + WAITING) then
      lost = nil; dark = nil; if not since then since = now; say('the picture is the flight\'s (camera %d)', cameras) end
      if now - since >= seconds then break end
    else
      if since then since = nil; say('the game took the picture back') end
      if not lost then lost = now
      elseif now - lost > 1 then
        cameras = cameras + 1; if cameras > 60 then fail('the game does not show the flight\'s camera' .. (why and ': ' .. tostring(why) or '')) end
        if cam then pcall(cam.destroy, cam); cam = nil end
        lost = now
      end
    end
    Wait(0)
  end
  -- (the route's own field of view, seen on the screen before the time starts)
  cam:fov(view); local from = bench_now()
  while not ours(view) do if bench_now() - from > 1 then fail('the picture did not take the route\'s field of view') end; place(points, 0); Wait(0) end
end

local all, again = {}, 0
for i, z in ipairs(route.zones) do
  ::begin::
  view = z.fov or route.fov
  local settle, next = z.hold or route.settle, { clock = 1, weather = 1 }
  conditions(z, next, 0)
  say('zone %d %s: loading (%.0f s), then %.0f s', i, z.name, settle, z.seconds)
  hold(z.points, settle)
  conditions(z, { clock = 1, weather = 1 }, 0)   -- (the game sets its own as it starts the world: said again now that it is there)
  say('zone %d %s start', i, z.name)
  local frames, astray, looks, look, went = {}, 0, 0, 0, nil
  -- (nativ64 takes a section's name once: a zone that begins again has the try behind its number, which is what is read of it)
  bench.measure('zone-' .. i .. (again > 0 and '-r' .. again or ''), function()
    local from = bench_now(); local last = from
    while true do
      local now = bench_now(); local t = now - from
      if black() then
        if again >= 3 then fail('the game\'s picture went black again and again during the flight') end
        went = t; return
      end
      if now > last then frames[#frames + 1] = (now - last) * 1000 end
      last = now
      conditions(z, next, t); place(z.points, t)
      if t >= look then   -- (once a second: is the picture the flight's? Every tenth is told with its place, to compare with the route's file)
        look = look + 1; looks = looks + 1; if not ours(view) then astray = astray + 1 end
        if (look - 1) % 10 == 0 then local p, r = cam:position(), cam:rotation(); say('zone %d at %.1f s: camera at %.2f %.2f %.2f, turned %.1f', i, t, p.x, p.y, p.z, r.z) end
      end
      if t >= z.seconds then break end
      Wait(0)
    end
  end)
  if went then   -- (black while it was timed: held and timed from its start again)
    again = again + 1; say('zone %d %s begins again: the picture was black at %.1f s', i, z.name, went)
    goto begin
  end
  for _, ms in ipairs(frames) do all[#all + 1] = ms end
  if astray > 0 then fail(string.format('the picture was not the flight\'s: at %d of %d looks another camera drew it', astray, looks)) end
  say('zone %d %s: the picture was the flight\'s at all %d looks', i, z.name, looks)
  local average, low, worst, median, p99, seconds = numbers(frames)
  say('zone %d %s end: %d frames in %.1f s, %.1f fps average, 1%% low %.1f fps, worst frame %.0f ms, median %.1f ms, 99th percentile %.1f ms', i, z.name, #frames, seconds, average, low, worst, median, p99)
  again = 0   -- (each zone has its own three tries)
end
local average, low, worst, median, p99, seconds = numbers(all)
say('result-v1|%d|%d|%.1f|%.1f|%.1f|%.0f|%.1f|%.1f|end', #route.zones, #all, seconds, average, low, worst, median, p99)
say('finished: %d zones, %d frames in %.1f s, %.1f fps average, 1%% low %.1f fps, worst frame %.0f ms, median %.1f ms, 99th percentile %.1f ms', #route.zones, #all, seconds, average, low, worst, median, p99)
-- The last view stays until the Lab closes the game.
local last = route.zones[#route.zones]
while true do place(last.points, last.seconds); Wait(0) end
";
    }
}
