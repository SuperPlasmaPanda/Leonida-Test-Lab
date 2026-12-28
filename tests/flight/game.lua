-- A stand-in for a game with a Lua console, for the camera flight's own check (src/Ltl.Core/Checks/FlightTwinChecks.cs):
--     lua game.lua <the flight's script> <what happens in the game> <folder for what came of it>
-- It has the few things the script asks of the game, a clock that goes on by one picture at a time (nothing waits in real time),
-- and it writes events.jsonl as such a build does and pictures.txt: what each picture of the flight was drawn from.
-- twin.rs is the same game round tools/ltl-route-bench/src/bench.rs: what is said here of the game holds there too.
local script, happens, folder = arg[1], arg[2], arg[3]
local clock, zone, began, tries, picture = 100, 0, 0, {}, 0   -- (zone: the one being timed, 0: none; picture: which of its pictures this is)

-- What happens in the game, a line each, times in seconds: of the game's clock (it starts at 0), or of a zone from its start.
--   frame <s>                        how long a picture takes, each a little different: STEPS of it in turn
--   player <t>, shown <t>            the player exists, the world is shown
--   black <from> <to>                the picture is black
--   dark <zone> <at> <long> <times>  the same in a zone's flight, the first <times> it is flown
--   steal <zone> <at> <long>         another camera draws the picture
--   lose <t>                         a camera made before this no longer draws after it
--   camera <t>                       no camera can be made before
--   slow <zone> <picture> <s>        this one picture takes so long
local on = { frame = { { 0.02 } }, player = {}, shown = {}, black = {}, dark = {}, steal = {}, lose = {}, camera = {}, slow = {} }
for line in io.lines(happens) do
  local what, rest = line:match('^(%a+)%s+(.*)$')
  if what then local n = {}; for x in rest:gmatch('%S+') do n[#n + 1] = tonumber(x) end; if what == 'frame' then on.frame = {} end; table.insert(on[what], n) end
end
local STEPS = { 1, 1.3, 0.8, 1.1, 0.9 }
local start, ends = clock, clock + 3000
local function time() return clock - start end
local function flown() return clock - began end
local function past(what) return not on[what][1] or time() >= on[what][1][1] end

local blackTo, done = -1, {}
local function black()
  if not past('shown') then return true end
  for _, b in ipairs(on.black) do if time() >= b[1] and time() < b[2] then return true end end
  for i, d in ipairs(on.dark) do
    local key = i .. '/' .. (tries[zone] or 0)
    if zone == d[1] and flown() >= d[2] and tries[zone] <= d[4] and not done[key] then done[key] = true; blackTo = clock + d[3] end
  end
  return clock < blackTo
end
local function stolen()
  for _, s in ipairs(on.steal) do if zone == s[1] and flown() >= s[2] and flown() < s[2] + s[3] then return true end end
  return false
end

local V = {}
V.__index = V
function vector3(x, y, z) return setmetatable({ x = x, y = y, z = z }, V) end
V.__sub = function(a, b) return vector3(a.x - b.x, a.y - b.y, a.z - b.z) end
V.__div = function(a, k) return vector3(a.x / k, a.y / k, a.z / k) end
V.__len = function(a) return math.sqrt(a.x * a.x + a.y * a.y + a.z * a.z) end

local out, events = assert(io.open(folder .. '/pictures.txt', 'w')), assert(io.open(folder .. '/events.jsonl', 'w'))
local over
local function event(kind, key, text)
  events:write(string.format('{"t":%.9f,"kind":"%s","%s":"%s"}\n', clock, kind, key, (text:gsub('[\\"]', '\\%0'):gsub('%c', ' '))))
  if text:find('^bench route: finished') then over = true end
end

-- the picture on the screen: the last camera's, unless the game took it away; what it was drawn from is written down
local cam, drawnFov = nil, 33
local focus, speed, hour, weather = vector3(0, 0, 0), vector3(0, 0, 0), -1, 0
local function draw()
  local lost = cam and on.lose[1] and time() >= on.lose[1][1] and cam.made < on.lose[1][1]
  local ours = cam and cam.shown and not cam.gone and not lost and not stolen()
  drawnFov = ours and cam.f or 33
  if zone > 0 then
    out:write(string.format('%d %d %.4f %.4f %.4f %.4f %.4f %.4f %.3f %.4f %.4f %.4f %.4f %.4f %.4f %d %d\n', zone, tries[zone], flown(), cam.p.x, cam.p.y, cam.p.z, cam.r.x, cam.r.z, cam.f,
      focus.x, focus.y, focus.z, speed.x, speed.y, speed.z, hour, weather))
  end
  local long = on.frame[1][1] * STEPS[picture % #STEPS + 1]
  for _, s in ipairs(on.slow) do if zone == s[1] and picture == s[2] then long = s[3] end end
  clock = clock + long; picture = picture + 1
end

-- ---------- what the script asks of the game ----------
function bench_now() return clock end
function Wait(ms) local till = clock + ms / 1000; repeat coroutine.yield() until clock >= till end
player = { position = function() if not past('player') then error('no player') end; return vector3(1, 2, 3) end, freeze = function() end }
camera = { rendered_fov = function() return drawnFov end }
function camera.create(o)
  if not past('camera') then error('the cameras are not there yet') end
  local c = { _handle = 7, p = o.at, r = o.rot, f = o.fov, made = time() }
  function c:show() self.shown = true end
  function c:move(p) self.p = p end
  function c:turn(r) self.r = r end
  function c:fov(f) self.f = f end
  function c:position() return self.p end
  function c:rotation() return self.r end
  function c:destroy() self.gone = true end
  cam = c
  return c
end
-- (the game knows a weather by the hash of its name, as the route file writes it)
local function hash(name)
  local h = 0
  for i = 1, #name do h = h + name:byte(i) & 0xffffffff; h = h + (h << 10) & 0xffffffff; h = h ~ h >> 6 end
  h = h + (h << 3) & 0xffffffff; h = h ~ h >> 11
  return h + (h << 15) & 0xffffffff
end
world = { time = function(h, m) hour = h end, weather = function(name) weather = hash(name) end }
local NATIVES = {
  [0x0430B50DC8065BD9] = function() return not black() end,
  [0x99BABF1DDA091077] = function(p, v) focus, speed = p, v end,
  [0x01F6A4A5A6E8B0E5] = function(h) weather = h end,
  [0x9EC7FF3778D6A435] = function(handle, is) assert(handle == 7 and is == true) end,
  [0x1B6BD1B0CCD7EE98] = function(is) assert(is == true) end,
  [0x4CEEDCC24AA10604] = function() end,
  [0xAEB8E37D5C576D96] = function() end,
}
function native(id, ...) return (NATIVES[id] or error(string.format('the stand-in game has no function 0x%016X', id)))(...) end
bench = { note = function(text) event('note', 'text', text) end }
local measured = {}   -- (nativ64 takes a name of 1 to 40 letters, digits, - or _, and takes it once: a second time ends the script)
function bench.measure(name, fly)
  if #name > 40 or not name:find('^[%w_-]+$') then error('bench.measure: a name has 1 to 40 letters, digits, - or _', 2) end
  if measured[name] then error('bench.measure: the section "' .. name .. '" ran already: use a new name', 2) end
  measured[name] = true
  event('section_begin', 'name', name)
  zone, began, picture = tonumber(name:match('%d+')), clock, 0; tries[zone] = (tries[zone] or 0) + 1
  fly()
  zone = 0; event('section_end', 'name', name)
end

local flight = coroutine.create(assert(loadfile(script)))
while not over do
  local ok, why = coroutine.resume(flight)
  if not ok then event('script_end', 'reason', 'error'); io.stderr:write(tostring(why), '\n'); break end
  if clock > ends then io.stderr:write('the flight never ended\n'); os.exit(3) end
  draw()
end
out:close(); events:close()
