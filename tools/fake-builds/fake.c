// A stand-in for a GTA VI build: at its start it does what the real one does with its arguments, its settings, its fps cap and its
// shaders, and draws nothing. Which build it is comes from sheet.h, which make.py writes from tools/build-sheets/<build>.json.
// It holds no part of any build and of no game. It writes beside itself (fake-report.json) and into the folders it is given, or the
// ones the real build would take without: so it is for the cloud and for test PCs.
//   FAKE_SECONDS=n   ends by itself after n seconds (else when its window is closed, or by SIGTERM), with exit code 0
//   FAKE_SELF=path   the program it stands for, on Linux where a Windows program can't start: its place and folder count then
#define _GNU_SOURCE
#include <stdarg.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <dirent.h>
#include <sys/stat.h>
#ifdef _WIN32
#include <direct.h>
#include <windows.h>
#define SLASH '\\'
#define make_dir(p) _mkdir(p)
#else
#include <fcntl.h>
#include <signal.h>
#include <sys/mman.h>
#include <time.h>
#include <unistd.h>
#define SLASH '/'
#define make_dir(p) mkdir(p, 0755)
#endif
#include "sheet.h"

#define PATH_ROOM 4096
#define FREE_FPS 90   // (what nothing holds back)
// shortcut: paths are taken as the system's 8-bit text, wide ones when a test needs a folder with other letters

static char self[PATH_ROOM], beside[PATH_ROOM], home[PATH_ROOM], data[PATH_ROOM], cache[PATH_ROOM], refused[1024], ignored[1024];
static int cap = CAP_DEFAULT, made, ready, asks_first, asks_admin, saves_there, sounds_made, own_save;
static char shaders[PATH_ROOM];

static const char *set(const char *name) { const char *v = name[0] ? getenv(name) : NULL; return v && v[0] ? v : NULL; }
static int set_to(const char *line) { char n[128]; const char *e = strchr(line, '='); if (!e) return 0; snprintf(n, sizeof n, "%.*s", (int)(e - line), line); const char *v = set(n); return v && !strcmp(v, e + 1); }
static void say(const char *f, ...) { va_list a; va_start(a, f); vprintf(f, a); va_end(a); putchar('\n'); fflush(stdout); }

// "{local}/Larp" -> a path here
static void place(char *to, const char *how) {
    char o[PATH_ROOM] = ""; size_t n = 0;
    while (*how && n + 1 < sizeof o) {
        const char *in = NULL; int len = 0;
        struct { const char *word, *is; } words[] = { { "{beside}", beside }, { "{home}", home }, { "{data}", data }, { "{cache}", cache },
            // (the folder Windows itself gives for a person: it goes by USERPROFILE, never by LOCALAPPDATA)
            { "{profile}", set("USERPROFILE") ? set("USERPROFILE") : set("HOME") },
#ifdef _WIN32
            { "{local}", set("LOCALAPPDATA") }, { "{roaming}", set("APPDATA") } };
#else
            { "{local}", set("LOCALAPPDATA") ? set("LOCALAPPDATA") : set("HOME") }, { "{roaming}", set("APPDATA") ? set("APPDATA") : set("HOME") } };
#endif
        for (size_t i = 0; i < sizeof words / sizeof *words; i++) if (!strncmp(how, words[i].word, strlen(words[i].word))) { in = words[i].is ? words[i].is : "."; len = (int)strlen(words[i].word); }
        if (in) { n += (size_t)snprintf(o + n, sizeof o - n, "%s", in); if (n >= sizeof o) n = sizeof o - 1; how += len; }
        else { o[n++] = *how == '/' ? SLASH : *how; o[n] = 0; how++; }
    }
    snprintf(to, PATH_ROOM, "%s", o);
}
static void folder(char *to, const char *name, const char *otherwise) { if (set(name)) snprintf(to, PATH_ROOM, "%s", set(name)); else place(to, otherwise); }
static void make_dirs(const char *path) { char p[PATH_ROOM]; snprintf(p, sizeof p, "%s", path); for (char *c = p + 1; *c; c++) if (*c == '/' || *c == '\\') { char k = *c; *c = 0; make_dir(p); *c = k; } make_dir(p); }
static long size_of(const char *path) { struct stat s; return stat(path, &s) ? -1 : (long)s.st_size; }
static void join(char *to, const char *dir, const char *name) { char o[PATH_ROOM]; snprintf(o, sizeof o, "%s%c%s", dir, SLASH, name); memcpy(to, o, sizeof o); }

// ---------------- the report ----------------
static void quoted(FILE *f, const char *s) { fputc('"', f); for (; *s; s++) if (*s == '"' || *s == '\\') fprintf(f, "\\%c", *s); else if ((unsigned char)*s < 32) fprintf(f, "\\u%04x", *s); else fputc(*s, f); fputc('"', f); }
#ifdef _WIN32
#define environ _environ
#else
extern char **environ;
#endif
static void report(int argc, char **argv) {
    char at[PATH_ROOM]; join(at, beside, "fake-report.json"); FILE *f = fopen(at, "r+b"); int first = !f; if (first) f = fopen(at, "w+b"); if (!f) return;
    if (first) fputs("[", f); else { fseek(f, -2, SEEK_END); fputs(",", f); }   // (over the "]\n" at its end)
    fputs("\n{\"build\":", f); quoted(f, BUILD); fputs(",\"version\":", f); quoted(f, VERSION); fputs(",\"args\":[", f);
    for (int i = 1; i < argc; i++) { if (i > 1) fputc(',', f); quoted(f, argv[i]); }
    fputs("],\"variables\":{", f); int n = 0;
    for (char **e = environ; e && *e; e++) if (!strncmp(*e, PREFIX, strlen(PREFIX))) { const char *v = strchr(*e, '='); if (!v) continue; char k[256]; snprintf(k, sizeof k, "%.*s", (int)(v - *e), *e); if (n++) fputc(',', f); quoted(f, k); fputc(':', f); quoted(f, v + 1); }
    fputs("},\"refused\":", f); if (refused[0]) quoted(f, refused); else fputs("null", f);
    fputs(",\"ignored\":", f); if (ignored[0]) quoted(f, ignored); else fputs("null", f);
    fprintf(f, ",\"cap\":%d,\"shader_dir\":", cap); quoted(f, shaders); fprintf(f, ",\"shaders_there\":%d,\"shaders_made\":%d,\"data_dir\":", ready, made); quoted(f, data);
    fprintf(f, ",\"save_there\":%s,\"asks_first\":%s,\"asks_admin\":%s,\"sounds_made\":%s,\"own_save\":%s}]\n", saves_there ? "true" : "false", asks_first ? "true" : "false", asks_admin ? "true" : "false", sounds_made ? "true" : "false", own_save ? "true" : "false"); fclose(f);
}
static int refuse(int argc, char **argv, int code, const char *f, ...) {
    va_list a; va_start(a, f); vsnprintf(refused, sizeof refused, f, a); va_end(a); fprintf(stderr, "%s\n", refused); fflush(stderr); report(argc, argv); return code;
}

// ---------------- the cap ----------------
// The value as the build reads it: one of its words, or a whole number it takes. -1: it isn't one.
static int cap_of(const char *text, const struct word *words) {
    char t[64]; while (*text == ' ') text++; snprintf(t, sizeof t, "%s", text); for (char *e = t + strlen(t); e > t && strchr(" \r\n\t", e[-1]); ) *--e = 0;
    for (; words->text; words++) if (!strcmp(t, words->text)) return words->is;
    char *end; long n = strtol(t, &end, 10); return end == t || *end || n < CAP_LEAST || n > CAP_MOST ? -1 : (int)n;
}
static int one_of_them(int n) { for (const int *k = CAP_ONLY; *k; k++) if (*k == n) return 1; return 0; }
// The key's last value in its settings file, "key = 60" or "key": 60
static int cap_in_file(void) {
    char at[PATH_ROOM], line[1024]; int got = -1; if (!CAP_FILE[0]) return -1; folder(at, CAP_FILE_VARIABLE, CAP_FILE); FILE *f = fopen(at, "rb"); if (!f) return -1;
    while (fgets(line, sizeof line, f)) {
        char *k = strstr(line, CAP_KEY); if (!k || line[strspn(line, " \t")] == ';' || line[strspn(line, " \t")] == '#') continue; if (k > line && !strchr(" \t\"{,", k[-1])) continue;
        k += strlen(CAP_KEY); size_t skip = strspn(k, "\" \t"); if (k[skip] != '=' && k[skip] != ':') continue;
        k += skip + 1; k += strspn(k, "\" \t"); k[strcspn(k, "\",};# \t\r\n")] = 0; int n = cap_of(k, FILE_WORDS); if (n >= 0 && (!FILE_ONLY || one_of_them(n))) got = n;
    }
    fclose(f); return got;
}
static void the_cap(void) {
    int file = cap_in_file(), was; if (file >= 0) cap = file; was = cap; const char *v = set(CAP_VARIABLE);
    if (v) {
        int n = cap_of(v, CAP_WORDS); if (n < 0) { snprintf(ignored, sizeof ignored, CAP_IGNORED, CAP_VARIABLE, v); say(" WARN %s", ignored); return; }
        cap = n; for (const int *k = CAP_ONLY; *k; k++) { if (*k == n) break; if (!k[1]) cap = CAP_ELSE; }
        say("  INFO settings: frame_rate = %d (it had %d)", n, was);   // (what it says, also where that isn't what happens)
    }
}
// Some hold the frames below what the screen shows, whatever the cap: a second setting of theirs.
static void the_screen(void) {
    if (!SCREEN_HOLDS) return; const char *v = set(SCREEN_VARIABLE); if (v && (!strcmp(v, "off") || !strcmp(v, "0"))) return;
    say("  INFO frames: as many as a screen can follow: %d", SCREEN_HOLDS); if (!cap || cap > SCREEN_HOLDS) cap = SCREEN_HOLDS;
}
// And one holds them at a rate of its own whatever is asked for above it, and says nothing of it.
static void the_ceiling(void) { if (CAP_CEILING && (!cap || cap > CAP_CEILING)) cap = CAP_CEILING; }

// ---------------- the shaders ----------------
// 16 bytes for each finished one, as Hustler writes them down.
static void the_shaders(void) {
    if (!SHADERS) return; char at[PATH_ROOM]; place(shaders, SHADER_DIR); join(at, shaders, SHADER_FILE); long there = size_of(at); ready = there > 0 ? (int)(there / 16) : 0;
    if (ASKS_FIRST[0] && !set_to(ASKS_FIRST)) { char list[PATH_ROOM]; join(list, shaders, "collected.txt"); if (size_of(list) < 0) { asks_first = 1; say("  INFO a window of its own first: waits for a click"); return; } }
    if (ready >= SHADERS) { say("  INFO %d of %d were there", ready, SHADERS); return; }
    say("  INFO PC renderer: %d of the engine's pipelines are not finished for this driver, these programs and this place: that is done before play", SHADERS - ready);
    make_dirs(shaders); FILE *f = fopen(at, "wb"); if (!f) { say("ERROR the shaders can't be written to %s", shaders); return; }
    static char some[1600]; for (int n = SHADERS; n > 0; n -= 100) fwrite(some, 16, n < 100 ? (size_t)n : 100, f); fclose(f);
    char list[PATH_ROOM]; join(list, shaders, "collected.txt"); if ((f = fopen(list, "ab"))) fclose(f);
    made = SHADERS - ready; say("  INFO %d of %d compiled, %d of %d were there", made, SHADERS, ready, SHADERS);
}

// ---------------- what it does before the game and keeps for itself ----------------
// Its sounds, got ready once in a small window whose only button is Cancel: Enter there ends the program. And its own save, which its menu
// goes on with once it is newer than the one it was given.
static int given_save(const char *dir) { DIR *d = opendir(dir); int n = 0; if (!d) return 0; for (struct dirent *e; (e = readdir(d)); ) n += e->d_name[0] != '.' && strcmp(e->d_name, "autosave"); closedir(d); return n > 0; }
static void the_first_start(void) {
    char at[PATH_ROOM]; if (!SOUNDS[0]) return; place(at, SOUNDS); if (size_of(at) < 0) { sounds_made = 1; say("  INFO a small window first, with Cancel alone: the sounds are got ready"); make_dirs(at); }
    join(at, data, SAVES_IN); char mine[PATH_ROOM]; join(mine, at, "autosave"); own_save = size_of(mine) >= 0; make_dirs(at); FILE *f = fopen(mine, "wb"); if (f) { fputs("its own", f); fclose(f); }
}

// ---------------- the Lab hook (hook/SPEC.md) ----------------
static unsigned char *block; static uint32_t shown; static int done;
#ifdef _WIN32
static uint64_t ms(void) { return GetTickCount64(); }
static void nap(int n) { Sleep((DWORD)n); }
static unsigned pid(void) { return GetCurrentProcessId(); }
static unsigned char *shared(void) { char n[64]; snprintf(n, sizeof n, "Local\\LTL-hook-%u", pid()); HANDLE h = CreateFileMappingA(INVALID_HANDLE_VALUE, NULL, PAGE_READWRITE, 0, 131072, n); return h ? MapViewOfFile(h, FILE_MAP_ALL_ACCESS, 0, 0, 0) : NULL; }
static LRESULT CALLBACK on(HWND w, UINT m, WPARAM a, LPARAM b) { if (m == WM_DESTROY) { PostQuitMessage(0); return 0; } return DefWindowProcA(w, m, a, b); }
static void window(void) {
    WNDCLASSA c = { 0 }; c.lpfnWndProc = on; c.hInstance = GetModuleHandleA(NULL); c.lpszClassName = "fake-build"; c.hbrBackground = (HBRUSH)GetStockObject(BLACK_BRUSH); RegisterClassA(&c);
    CreateWindowExA(0, "fake-build", BUILD " " VERSION " (a stand-in, not the game)", WS_OVERLAPPEDWINDOW | WS_VISIBLE, 40, 40, 640, 360, NULL, NULL, c.hInstance, NULL);
}
static void pump(void) { MSG m; while (PeekMessageA(&m, NULL, 0, 0, PM_REMOVE)) if (m.message == WM_QUIT) done = 1; else { TranslateMessage(&m); DispatchMessageA(&m); } }
static void unshare(void) {}
#else
static uint64_t ms(void) { struct timespec t; clock_gettime(CLOCK_MONOTONIC, &t); return (uint64_t)t.tv_sec * 1000 + (uint64_t)t.tv_nsec / 1000000; }
static void nap(int n) { struct timespec t = { n / 1000, n % 1000 * 1000000L }; nanosleep(&t, NULL); }
static unsigned pid(void) { return (unsigned)getpid(); }
static char hook_name[64];
static unsigned char *shared(void) { snprintf(hook_name, sizeof hook_name, "/LTL-hook-%u", pid()); int f = shm_open(hook_name, O_CREAT | O_RDWR, 0600); if (f < 0 || ftruncate(f, 131072)) return NULL; void *m = mmap(NULL, 131072, PROT_READ | PROT_WRITE, MAP_SHARED, f, 0); close(f); return m == MAP_FAILED ? NULL : m; }
static void ended(int s) { (void)s; done = 1; }
static void window(void) { signal(SIGTERM, ended); signal(SIGINT, ended); }
static void pump(void) {}
static void unshare(void) { if (block) shm_unlink(hook_name); }
#endif
static void put32(int at, uint32_t v) { memcpy(block + at, &v, 4); }
static void put64(int at, uint64_t v) { memcpy(block + at, &v, 8); }
static void putf(int at, float v) { memcpy(block + at, &v, 4); }
static void hook(void) {
    if (!set_to("LTL_HOOK=1") || !(block = shared())) return; memset(block, 0, 131072); put32(8, 1); put32(12, pid());
    const char *n = strrchr(self, SLASH); snprintf((char *)block + 40, 64, "%s", n ? n + 1 : self); __sync_synchronize(); memcpy(block, "LTLHOOK1", 8);
}
static void publish(int period, uint32_t frames) {
    if (!block) return; uint64_t reader, seq, now = ms(); memcpy(&reader, block + 24, 8); if (now - reader >= 1000 && reader <= now) return; memcpy(&seq, block + 32, 8);
    put64(32, seq + 1); __sync_synchronize(); putf(4096, (float)period); put32(4100, frames); put32(4104, frames); putf(4108, frames ? (float)period / (float)frames : 0); putf(4112, frames ? (float)period / (float)frames : 0);
    put32(4116, 0); put32(4120, 0); put32(4124, 0); put64(16, now); __sync_synchronize(); put64(32, seq + 2);
}

// ---------------- the start ----------------
static const struct option *option(const char *a) { for (const struct option *o = OPTIONS; o->name; o++) { size_t n = strlen(o->name); if (!strncmp(a, o->name, n) && (!a[n] || a[n] == '=')) return o; } return NULL; }
static const char *file_name(void) { const char *n = strrchr(self, SLASH); return n ? n + 1 : self; }
static void help(void) {
    printf("Runs a title\n\nUsage: %s run [OPTIONS] <EXE> [-- <TITLE_ARGS>...]\n\nArguments:\n  <EXE>\n  [TITLE_ARGS]...\n\nOptions:\n", file_name());
    for (const struct option *o = OPTIONS; o->name; o++) if (!o->hidden) printf("      %s%s\n", o->name, o->value ? " <VALUE>" : "");
    puts("  -h, --help  Print help");
}

int main(int argc, char **argv) {
    if (set("FAKE_SELF")) snprintf(self, sizeof self, "%s", set("FAKE_SELF"));
#ifdef _WIN32
    else GetModuleFileNameA(NULL, self, sizeof self);
#else
    else if (readlink("/proc/self/exe", self, sizeof self - 1) < 0) return 3;
#endif
    snprintf(beside, sizeof beside, "%s", self); char *cut = strrchr(beside, SLASH); if (cut) *cut = 0;

    const char *game = NULL; char there[PATH_ROOM];
    if (PACK_VARIABLE[0]) {   // (its shader pack: where that setting says, else beside it)
        const char *v = set(PACK_VARIABLE); if (v) snprintf(there, sizeof there, "%s", v); else join(there, beside, "render.pack");
        if (size_of(there) < 0) return refuse(argc, argv, 1, "render.pack is not there: %s", there);
    }
    if (RUN) {
        // (as clap reads them: whatever stands behind "--" is the game's, and nothing it doesn't know is let through)
        if (argc < 2 || strcmp(argv[1], "run")) return refuse(argc, argv, 2, argc < 2 ? "Usage: %s <COMMAND>" : "error: unrecognized subcommand '%s'", argc < 2 ? file_name() : argv[1]);
        for (int i = 2; i < argc && strcmp(argv[i], "--"); i++) {
            const char *a = argv[i]; if (!strcmp(a, "--help") || !strcmp(a, "-h")) { help(); return 0; }
            if (a[0] == '-' && a[1]) {
                const struct option *o = option(a); if (!o) return refuse(argc, argv, 2, "error: unexpected argument '%.*s' found", (int)strcspn(a, "="), a);
                if (o->value && !strchr(a, '=')) { if (i + 1 >= argc || argv[i + 1][0] == '-') return refuse(argc, argv, 2, "error: a value is required for '%s <VALUE>' but none was supplied", o->name); i++; }
            }
            else if (!game) game = a; else return refuse(argc, argv, 2, "error: unexpected argument '%s' found", a);
        }
        if (!game) return refuse(argc, argv, 2, "error: the following required arguments were not provided:\n  <EXE>");
    }
    if (GAME_ALONE) { if (argc < 2) return refuse(argc, argv, 1, "%s", GAME_ALONE_USAGE); game = argv[1]; }
    for (const struct refusal *r = REFUSES; r->variable; r++) if (set(r->variable)) return refuse(argc, argv, r->code, "%s", r->says);
    folder(home, HOME_VARIABLE, HOME_ELSE); folder(data, DATA_VARIABLE, DATA_ELSE); folder(cache, CACHE_VARIABLE, CACHE_ELSE);
    if (!RUN && !GAME_ALONE) { const char *dir = set(PREFIX "GAME_DIR"); join(there, dir ? dir : beside, "game_scarlett_master.exe"); game = there; }
    if (size_of(game) < 0) return refuse(argc, argv, 1, RUN ? "Error: the title is not there: %s" : "the game cannot start: the game's files are not in %s (" PREFIX "GAME_DIR names their folder)", game);
    { char at[PATH_ROOM]; join(at, data, SAVES_IN); saves_there = SOUNDS[0] ? given_save(at) : size_of(at) >= 0; }
    asks_admin = ASKS_ADMIN[0] && !set_to(ASKS_ADMIN);
    say("  INFO " BUILD " " VERSION ", a stand-in"); the_cap(); the_screen(); the_ceiling(); the_shaders(); the_first_start(); report(argc, argv);
    if (set(WARM_UP)) return 0;

    window(); hook(); const char *seconds = set("FAKE_SECONDS"); uint64_t from = ms(), last = from; double fps = asks_first ? 0 : cap > 0 && cap < FREE_FPS ? cap : FREE_FPS, all = 0;
    while (!done) {
        nap(10); pump(); uint64_t now = ms(); if (now - last >= 250) {
            // (free frames rise and fall as a game's do, or they look held at 90: the Lab said so, 30 Dec 2026)
            uint64_t n = (now - from) / 250; double wave = fps < FREE_FPS ? 1 : (0.92 + 0.04 * (double)(n / 4 * 3 % 5)) * (n % 2 ? 1.15 : 0.85);
            all += (double)(now - last) * fps * wave / 1000; publish((int)(now - last), (uint32_t)all - shown); shown = (uint32_t)all; last = now;
        }
        if (seconds && now - from >= (uint64_t)(atof(seconds) * 1000)) break;
    }
    unshare(); return 0;
}
