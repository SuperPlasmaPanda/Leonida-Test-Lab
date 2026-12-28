// The wheels of our cars. The game turns a wheel by how fast the car drives and whether it touches the ground, but a car that is put in place
// in every frame does not drive: its wheels stood still. Here they get the angle that belongs to the way driven, so it is the same in every run.
// And as our cars run into nothing, their wheels touch nothing either: near the camera, where the game works out the springs, each wheel hung down
// as far as it goes, 13 cm into the road.
//
// Read in the game file (GTA VI 1.0.2.1); in any other game a wheel that does not name its own car is left alone.
// Part of game_cars.cpp, whose list, handles and KEEPER it uses.

namespace {
// The table of the vehicles' parts: how many columns a row has, the rows, and each column's first part and size.
constexpr size_t COLUMNS = 0x14, ROWS = 0x20, STORES = 0x30; constexpr uint32_t WHEELS_COLUMN = 50;
// The part with the wheels: how many, and the list of them.
constexpr size_t WHEELS = 0x94, WHEEL_LIST = 0x98; constexpr int32_t MOST_WHEELS = 22;
// A wheel: whether it touches something, its car, its spring, its forces (none while no physics run), its marks, how far it is turned (radians, forward
// is less), its radius, how far it is steered (left is more) and the same once more, from where the game goes on.
constexpr size_t TOUCHES = 0xA0, CAR_OF = 0x1160, SPRING = 0x1180, FORCES = 0x1188, WHEEL_MARKS = 0x1198, TURNED = 0x1280, RADIUS = 0x1290, STEERED = 0x12BC, STEERS_ON = 0x12C4;
// (the car's model has a number the steering is drawn times)
constexpr size_t MODEL = 0x20, STEERED_TIMES = 0x218;
constexpr size_t TURNS_AT = 0x14, PRESSED = 0x64, PRESSED_FROM = 0x3C; constexpr uint8_t STEERS = 8;

// (the first wheel's; as Wheels in src/scene/wheels.rs has it)
struct WheelsSeen {
    float turned, radius, speed, steered;   // (before anything is written; steered: the first wheel that steers)
    float pressed, pressed_from, times;     // (the wheel is drawn as much higher as pressed is more than pressed_from; times: STEERED_TIMES)
    int32_t touching, forces;               // (how many of the wheels)
    uint32_t marks;
};

const uint8_t* g_vehicle_parts = nullptr; bool g_wheels_looked = false;

bool wheels_ready()
{
    if (!g_wheels_looked && g_base) {
        g_wheels_looked = true; const uint8_t* part = nullptr;
        if (places(KEEPER, &part) != 1) return false;
        // (imul ecx,[the columns]; mov rax,[the rows])
        const uint8_t* table = target(part + 23) - COLUMNS;
        if (target(part + 30) == table + ROWS) g_vehicle_parts = table;
    }
    return g_vehicle_parts != nullptr;
}

const uint8_t* wheels_part(const uint8_t* v, const uint8_t* table)
{
    const uint32_t number = at<uint32_t>(v, PART_ID), columns = at<uint32_t>(table, COLUMNS);
    const auto* rows = at<const uint8_t*>(table, ROWS); const auto* stores = at<const uint8_t*>(table, STORES);
    if ((number >> 17 & 31) != 2 || columns <= WHEELS_COLUMN || columns >= 0x200 || !rows || !stores) return nullptr;
    const uint16_t which = at<uint16_t>(rows, (size_t(number & 0x1FFFF) * columns + WHEELS_COLUMN) * 2);
    const auto* first = at<const uint8_t*>(stores, WHEELS_COLUMN * 16);
    return which == 0xFFFF || !first ? nullptr : first + which * at<uint64_t>(stores, WHEELS_COLUMN * 16 + 8);
}

// So many wheels of the car at v were read, put on the road if settle, and turned to where they belong if way is given: metres driven,
// m/s, and how far it is steered.
int32_t wheels(uint8_t* v, const uint8_t* table, bool settle, const float* way, WheelsSeen* seen)
{
    const uint8_t* part = wheels_part(v, table); if (!part) return 0;
    const int32_t n = at<int32_t>(part, WHEELS); auto* const* list = at<uint8_t* const*>(part, WHEEL_LIST);
    if (n < 1 || n > MOST_WHEELS || !list) return 0;
    int32_t done = 0; bool steered = false;
    for (int32_t i = 0; i < n; ++i) {
        uint8_t* wheel = list[i]; if (!wheel || at<const uint8_t*>(wheel, CAR_OF) != v) continue;
        const float radius = at<float>(wheel, RADIUS); if (!(radius > 0.05f && radius < 3.0f)) continue;
        uint8_t *forces = at<uint8_t*>(wheel, FORCES), *spring = at<uint8_t*>(wheel, SPRING); const bool steers = wheel[WHEEL_MARKS] & STEERS;
        if (!done++) {
            const uint8_t* model = at<const uint8_t*>(v, MODEL);
            *seen = {at<float>(wheel, TURNED), radius, forces ? at<float>(forces, TURNS_AT) : 0.0f, 0.0f, spring ? at<float>(spring, PRESSED) : 0.0f, spring ? at<float>(spring, PRESSED_FROM) : 0.0f,
                model ? at<float>(model, STEERED_TIMES) : 0.0f, 0, 0, at<uint32_t>(wheel, WHEEL_MARKS)};
        }
        if (steers && !steered) { steered = true; seen->steered = at<float>(wheel, STEERED); }
        seen->touching += at<uint64_t>(wheel, TOUCHES) != 0; seen->forces += forces != nullptr;
        // (the game lets the spring go in each frame; what it is measured from it writes once only, as the car is made)
        if (settle && spring) memcpy(spring + PRESSED_FROM, spring + PRESSED, sizeof(float));
        if (!way) continue;
        // (the rest of whole turns. Not by remainder(): built on a new Linux, it asks for a newer C library than older systems have)
        const double angle = -double(way[0]) / radius, turn = 6.283185307179586;
        const float turned = float(angle - turn * floor(angle / turn + 0.5)), speed = way[1] / radius;
        memcpy(wheel + TURNED, &turned, sizeof turned);
        if (forces) memcpy(forces + TURNS_AT, &speed, sizeof speed);   // (it draws a fast wheel blurred by this)
        if (steers) { memcpy(wheel + STEERED, &way[2], sizeof(float)); memcpy(wheel + STEERS_ON, &way[2], sizeof(float)); }
    }
    return done;
}

int32_t wheels_of(const uint64_t (*id)[2], uint8_t** kept, bool settle, const float* way, WheelsSeen* seen)
{
    if (!ready() || !wheels_ready()) return -1;
    if (!still(false, *kept, id) && places_of(id, 1, kept) != 1) { *kept = nullptr; return 0; }
    return wheels(*kept, g_vehicle_parts, settle, way, seen);
}
}

// A car's wheels read, put on the road if settle, and turned as `way` says (null: not). So many wheels; 0: it has none, or is not there; -1: this game's way to them is not known.
// kept: as with ltl_thing_place.
extern "C" int32_t ltl_wheels(const uint64_t (*id)[2], uint8_t** kept, int32_t settle, const float* way, void* seen)
{
    GUARDED { return wheels_of(id, kept, settle != 0, way, static_cast<WheelsSeen*>(seen)); }
    ON_FAULT { return 0; }
}

// For the check in wheels.rs: a made-up car.
extern "C" int32_t ltl_wheels_in(uint8_t* car, const uint8_t* table, int32_t settle, const float* way, void* seen)
{
    return wheels(car, table, settle != 0, way, static_cast<WheelsSeen*>(seen));
}
