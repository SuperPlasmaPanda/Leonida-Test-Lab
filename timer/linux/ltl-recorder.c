// The Lab's recorder for Linux: what every thread of the PC did for some seconds, straight from the kernel (perf_event_open).
// It is what Windows' own recorder (WPR) is to the Lab on Windows, and the only part of the Lab on Linux with administrator rights:
// the kernel tells which thread woke or pushed off which, and what the kernel itself did, only to an administrator.
//
// Started by the Lab through the system's own question (pkexec), once a session. It takes lines on its input and answers "ok ..." or "error ...":
//   start <process id of the game> <file>     from now on into that file
//   start 0 <file>                            the same before the game is there, and
//   game <process id>                         then names it
//   stop                                      ends it: "ok <bytes> <records the kernel had to drop>"
// The input closed (the Lab ended): it ends too. It records only a process of the person who allowed it, and writes the file as that
// person, never as the administrator, so it can reach nothing that person cannot.
//
// The file is Linux' own format (perf.data, as `perf record -o -` writes it): perf, Hotspot and Firefox' profiler open it.
// The Lab's lists are read from it by PerfData.cs. What is in it:
//   cpu-clock            every millisecond on every CPU: which thread, where in its code, with the call stack
//   sched_switch         a CPU goes from one thread to another, with the call stack of the thread that stops
//   sched_waking         a thread (or a device, or a timer) wakes another
//   sys_enter, sys_exit  only the calls that read files, and that take memory or give it back, with the call stack
//   mm_filemap_add...    a page of a file that came from the disk
// and the names of threads and loaded files. Open files of the game stand in it as "data" mappings whose page offset is the file's number.
#include <dirent.h>
#include <errno.h>
#include <fcntl.h>
#include <linux/perf_event.h>
#include <poll.h>
#include <pthread.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/ioctl.h>
#include <sys/mman.h>
#include <sys/stat.h>
#include <sys/syscall.h>
#include <sys/sysmacros.h>
#include <time.h>
#include <unistd.h>

#define SAMPLE (PERF_SAMPLE_IDENTIFIER | PERF_SAMPLE_IP | PERF_SAMPLE_TID | PERF_SAMPLE_TIME | PERF_SAMPLE_CPU)
enum { RING = 8 << 20, OUT = 4 << 20, CPUS = 1024 };
enum { CLOCK, SWITCH, WAKING, ENTER, EXIT, PAGE, NAMES, KINDS };
// (the calls that read files: read, pread64, readv, preadv, preadv2; and that take or give back memory: mmap, mprotect, munmap, brk, mremap)
#define CALLS "id == 0 || id == 17 || id == 19 || id == 295 || id == 327 || (id >= 9 && id <= 12) || id == 25"
static const struct { const char *name, *filter, *fields[3]; int at[3], stack; } kinds[KINDS] = {
    [CLOCK] = { "cpu-clock", 0, { 0 }, { 0 }, 1 },
    [SWITCH] = { "sched:sched_switch", 0, { "prev_pid", "prev_state", "next_pid" }, { 24, 32, 56 }, 1 },
    [WAKING] = { "sched:sched_waking", 0, { "pid" }, { 24 }, 0 },
    [ENTER] = { "raw_syscalls:sys_enter", CALLS, { "id", "args[6]" }, { 8, 16 }, 1 },
    [EXIT] = { "raw_syscalls:sys_exit", CALLS, { "id", "ret" }, { 8, 16 }, 0 },
    [PAGE] = { "filemap:mm_filemap_add_to_page_cache", 0, { "i_ino", "s_dev", "order" }, { 8, 32, 36 }, 0 },
    [NAMES] = { "dummy", 0, { 0 }, { 0 }, 0 },
};

static int cpus, fds[KINDS][CPUS], out = -1, failed; static struct perf_event_mmap_page *ring[CPUS];
static uint64_t written, lost, ids[KINDS][CPUS]; static char *buffer; static size_t held;
static pthread_t drainer; static volatile int going, named, game; static uid_t person; static gid_t group;
static char why[300];

static void flush(void)
{
    for (size_t at = 0; at < held && !failed;) { ssize_t n = write(out, buffer + at, held - at); if (n < 0) { if (errno == EINTR) continue; failed = errno; } else at += n; }
    written += held; held = 0;
}
static void put(const void *p, size_t n) { if (held + n > OUT) flush(); memcpy(buffer + held, p, n); held += n; }

// ---- records the kernel does not write itself: what was there before the recording began
struct tail { uint32_t pid, tid; uint64_t time; uint32_t cpu, zero; uint64_t id; };
static uint64_t now(void) { struct timespec t; clock_gettime(CLOCK_MONOTONIC, &t); return t.tv_sec * 1000000000ull + t.tv_nsec; }
static uint64_t stamp;   // (their time: 0, before everything, for what was there at the start)
static void record(uint32_t type, uint16_t misc, const void *body, size_t n, const char *text, int pid, int tid)
{
    size_t words = text ? (strlen(text) + 8) & ~7ul : 0; struct tail t = { pid, tid, stamp, 0, 0, ids[NAMES][0] };
    struct perf_event_header h = { type, misc, sizeof h + n + words + sizeof t }; char pad[4104] = { 0 };
    if (words > sizeof pad) return;
    if (text) memcpy(pad, text, strlen(text));
    put(&h, sizeof h); put(body, n); put(pad, words); put(&t, sizeof t);
}
static void mapping(int pid, uint64_t at, uint64_t len, uint64_t off, unsigned maj, unsigned min, uint64_t inode, int data, const char *file)
{
    struct { uint32_t pid, tid; uint64_t at, len, off; uint32_t maj, min; uint64_t inode, generation; uint32_t prot, flags; } m = { pid, pid, at, len, off, maj, min, inode, 0, data ? PROT_READ : PROT_READ | PROT_EXEC, MAP_PRIVATE };
    record(PERF_RECORD_MMAP2, (pid == -1 ? PERF_RECORD_MISC_KERNEL : PERF_RECORD_MISC_USER) | (data ? PERF_RECORD_MISC_MMAP_DATA : 0), &m, sizeof m, file, pid, pid);
}
static int readsmall(const char *path, char *into, size_t n) { int f = open(path, O_RDONLY | O_CLOEXEC); if (f < 0) return 0; ssize_t r = read(f, into, n - 1); close(f); if (r <= 0) return 0; into[r] = 0; return 1; }
static void threads(void)
{
    DIR *all = opendir("/proc"); struct dirent *p; char path[300], name[64];
    while (all && (p = readdir(all)))
    {
        int pid = atoi(p->d_name); if (pid <= 0) continue; snprintf(path, sizeof path, "/proc/%d/exe", pid); int own = readlink(path, name, sizeof name) < 0 && errno == ENOENT;   // (the kernel's own threads have no program file)
        snprintf(path, sizeof path, "/proc/%d/task", pid); DIR *in = opendir(path); struct dirent *t;
        while (in && (t = readdir(in)))
        {
            int tid = atoi(t->d_name); if (tid <= 0) continue; snprintf(path, sizeof path, "/proc/%d/task/%d/comm", pid, tid);
            if (readsmall(path, name, sizeof name)) { name[strcspn(name, "\n")] = 0; uint32_t who[2] = { pid, tid }; record(PERF_RECORD_COMM, own ? PERF_RECORD_MISC_KERNEL : PERF_RECORD_MISC_USER, who, sizeof who, name, pid, tid); }
        }
        if (in) closedir(in);
    }
    if (all) closedir(all);
}
static void maps(void)
{
    mapping(game, 0, 4096, 0, 0, 0, 0, 1, "ltl-game");   // (says which process the recording is about)
    char path[64], line[4400], file[4100]; snprintf(path, sizeof path, "/proc/%d/maps", game); FILE *f = fopen(path, "re");
    while (f && fgets(line, sizeof line, f))
    {
        uint64_t a, b, off, inode; unsigned maj, min; char prot[8]; file[0] = 0;
        if (sscanf(line, "%lx-%lx %7s %lx %x:%x %lu %4095[^\n]", &a, &b, prot, &off, &maj, &min, &inode, file) < 7) continue;
        if (prot[2] == 'x' || inode) mapping(game, a, b - a, off, maj, min, inode, prot[2] != 'x', file[0] ? file : "//anon");
    }
    if (f) fclose(f);
}
// The kernel and its loaded parts, such as the graphics driver.
static void kernelparts(void)
{
    char line[4400]; uint64_t text = 0, end = 0; FILE *f = fopen("/proc/kallsyms", "re"); while (f && fgets(line, sizeof line, f) && !(text && end)) { uint64_t a; char k, n[200]; if (sscanf(line, "%lx %c %199s", &a, &k, n) != 3) continue; if (!strcmp(n, "_stext")) text = a; else if (!strcmp(n, "_etext")) end = a; } if (f) fclose(f);
    if (text && end > text) mapping(-1, text, end - text, text, 0, 0, 0, 0, "[kernel.kallsyms]_stext");
    f = fopen("/proc/modules", "re"); while (f && fgets(line, sizeof line, f)) { char n[100], in[110]; uint64_t size, a; if (sscanf(line, "%99s %lu %*s %*s %*s %lx", n, &size, &a) == 3 && a) { snprintf(in, sizeof in, "[%s]", n); mapping(-1, a, size, 0, 0, 0, 0, 0, in); } } if (f) fclose(f);
}
static void openfiles(void)
{
    char dir[64], path[400], file[4100]; snprintf(dir, sizeof dir, "/proc/%d/fd", game); DIR *d = opendir(dir); struct dirent *e; struct stat s;
    while (d && (e = readdir(d)))
    {
        if (e->d_name[0] == '.') continue; snprintf(path, sizeof path, "%s/%s", dir, e->d_name); if (stat(path, &s) || !S_ISREG(s.st_mode)) continue;
        ssize_t n = readlink(path, file, sizeof file - 1); if (n <= 0) continue; file[n] = 0; mapping(game, 0, 4096, (uint64_t)atoi(e->d_name) << 12, major(s.st_dev), minor(s.st_dev), s.st_ino, 1, file);
    }
    if (d) closedir(d);
}

// ---- the kernel's events
static int tracepoint(int k, uint64_t *id)
{
    char path[300], text[8192], sys[100]; snprintf(sys, sizeof sys, "%s", kinds[k].name); char *c = strchr(sys, ':'); *c = '/';
    const char *roots[] = { "/sys/kernel/tracing", "/sys/kernel/debug/tracing" };
    for (int r = 0; r < 2; r++)
    {
        snprintf(path, sizeof path, "%s/events/%s/id", roots[r], sys); if (!readsmall(path, text, sizeof text)) continue; *id = strtoull(text, 0, 10);
        snprintf(path, sizeof path, "%s/events/%s/format", roots[r], sys); if (!readsmall(path, text, sizeof text)) continue;
        for (int i = 0; i < 3 && kinds[k].fields[i]; i++)
        {
            char want[100]; snprintf(want, sizeof want, " %s;\toffset:%d;", kinds[k].fields[i], kinds[k].at[i]);
            if (!strstr(text, want)) { snprintf(why, sizeof why, "this kernel lays %s out differently (%s is not at %d)", kinds[k].name, kinds[k].fields[i], kinds[k].at[i]); return 0; }
        }
        return 1;
    }
    snprintf(why, sizeof why, "this kernel does not offer %s", kinds[k].name); return 0;
}
static void done(void)
{
    for (int c = 0; c < cpus; c++) { if (ring[c]) munmap(ring[c], RING + 4096); ring[c] = 0; for (int k = 0; k < KINDS; k++) { if (fds[k][c] >= 0) close(fds[k][c]); fds[k][c] = -1; } }
    if (out >= 0) close(out);
    out = -1;
}
static int begin(void)
{
    struct perf_event_attr attr[KINDS]; cpus = sysconf(_SC_NPROCESSORS_CONF); if (cpus > CPUS) cpus = CPUS;
    for (int k = 0; k < KINDS; k++) for (int c = 0; c < CPUS; c++) fds[k][c] = -1;
    written = lost = held = failed = 0;
    for (int k = 0; k < KINDS; k++)
    {
        struct perf_event_attr a = { .size = sizeof a, .sample_type = SAMPLE | (kinds[k].stack ? PERF_SAMPLE_CALLCHAIN : 0), .disabled = 1, .sample_id_all = 1, .use_clockid = 1, .clockid = CLOCK_MONOTONIC, .exclude_callchain_kernel = k != CLOCK, .watermark = 1, .wakeup_watermark = RING / 8 };
        uint64_t id = 0;
        if (k == CLOCK) { a.type = PERF_TYPE_SOFTWARE; a.config = PERF_COUNT_SW_CPU_CLOCK; a.sample_period = 1000000; }
        else if (k == NAMES) { a.type = PERF_TYPE_SOFTWARE; a.config = PERF_COUNT_SW_DUMMY; a.sample_period = 1; a.mmap = a.mmap2 = a.comm = a.comm_exec = a.task = 1; }
        else { if (!tracepoint(k, &id)) return 0; a.type = PERF_TYPE_TRACEPOINT; a.config = id; a.sample_period = 1; a.sample_type |= PERF_SAMPLE_RAW; if (kinds[k].stack) { a.sample_type |= PERF_SAMPLE_STACK_USER; a.sample_stack_user = 8; } }
        // (the stack's top word: a call stack goes from frame to frame, and the C library's shortest functions, such as mprotect and
        //  syscall, make none; the top word is then the place that called them, which the call stack leaves out)
        attr[k] = a;
    }
    int up = 0;
    for (int c = 0; c < cpus; c++)
    {
        int first = -1;
        for (int k = 0; k < KINDS; k++)
        {
            int f = syscall(SYS_perf_event_open, &attr[k], -1, c, -1, PERF_FLAG_FD_CLOEXEC);
            if (f < 0) { if (errno == ENODEV || errno == ENXIO) break; snprintf(why, sizeof why, "the kernel refused %s: %s", kinds[k].name, strerror(errno)); return 0; }   // (a CPU that is switched off)
            fds[k][c] = f; ioctl(f, PERF_EVENT_IOC_ID, &ids[k][c]);
            if (kinds[k].filter && ioctl(f, PERF_EVENT_IOC_SET_FILTER, kinds[k].filter)) { snprintf(why, sizeof why, "the kernel refused the filter of %s: %s", kinds[k].name, strerror(errno)); return 0; }
            if (first < 0)
            {
                void *m = mmap(0, RING + 4096, PROT_READ | PROT_WRITE, MAP_SHARED, f, 0); if (m == MAP_FAILED) { snprintf(why, sizeof why, "no memory for the recording: %s", strerror(errno)); return 0; }
                ring[c] = m; first = f; up++;
            }
            else if (ioctl(f, PERF_EVENT_IOC_SET_OUTPUT, first)) { snprintf(why, sizeof why, "the kernel refused to join its events: %s", strerror(errno)); return 0; }
        }
    }
    if (!up) { snprintf(why, sizeof why, "no CPU could be recorded"); return 0; }
    // the file's beginning: one record for each kind of event with its numbers, and its name
    uint64_t head[2] = { 0x32454c4946524550ull, 16 }; put(head, sizeof head);
    for (int k = 0; k < KINDS; k++)
    {
        int n = 0; uint64_t of[CPUS]; for (int c = 0; c < cpus; c++) if (fds[k][c] >= 0) of[n++] = ids[k][c];
        struct perf_event_header h = { 64, 0, sizeof h + sizeof attr[k] + n * 8 }; put(&h, sizeof h); put(&attr[k], sizeof attr[k]); put(of, n * 8);
        char name[64] = { 0 }; snprintf(name, sizeof name, "%s", kinds[k].name); uint64_t up2[2] = { 2, of[0] }; h = (struct perf_event_header){ 78, 0, sizeof h + sizeof up2 + sizeof name }; put(&h, sizeof h); put(up2, sizeof up2); put(name, sizeof name);
    }
    for (int c = 0; c < cpus; c++) for (int k = KINDS - 1; k >= 0; k--) if (fds[k][c] >= 0) ioctl(fds[k][c], PERF_EVENT_IOC_ENABLE, 0);
    stamp = 0; threads(); kernelparts(); if (game) maps(), openfiles(); return 1;
}
static void drain(void)
{
    for (int c = 0; c < cpus; c++)
    {
        if (!ring[c]) continue; uint64_t head = __atomic_load_n(&ring[c]->data_head, __ATOMIC_ACQUIRE), tail = ring[c]->data_tail; char *data = (char *)ring[c] + 4096;
        for (uint64_t at = tail; at < head;)
        {
            struct perf_event_header *h = (void *)(data + (at & (RING - 1))); if (h->type == PERF_RECORD_LOST) lost += *(uint64_t *)(data + ((at + 16) & (RING - 1)));
            if (!h->size) break;
            at += h->size;
        }
        while (tail < head) { size_t from = tail & (RING - 1), n = head - tail; if (n > RING - from) n = RING - from; if (n > OUT) n = OUT; put(data + from, n); tail += n; }
        __atomic_store_n(&ring[c]->data_tail, tail, __ATOMIC_RELEASE);
    }
}
static void *draining(void *_)
{
    struct pollfd p[CPUS]; int n = 0; for (int c = 0; c < cpus; c++) if (ring[c]) p[n++] = (struct pollfd){ fds[CLOCK][c], POLLIN, 0 };
    for (int turn = 1; going; turn++) { poll(p, n, 100); drain(); if (turn % 5 == 0) { stamp = now(); if (named) { named = 0; maps(); } if (game) openfiles(); } }
    for (int c = 0; c < cpus; c++) for (int k = 0; k < KINDS; k++) if (fds[k][c] >= 0) ioctl(fds[k][c], PERF_EVENT_IOC_DISABLE, 0);
    drain(); flush(); return _;
}

static const char *theirs(int pid)
{
    struct stat s; char path[64]; snprintf(path, sizeof path, "/proc/%d", pid); if (pid <= 0 || stat(path, &s)) return "that game is not running";
    return person && s.st_uid != person ? "that program is not yours" : 0;
}
static const char *start(int pid, const char *file)
{
    if (going) return "a recording is already going on";
    const char *no = pid ? theirs(pid) : 0; if (no) return no;
    // (the file is made with the person's own rights)
    if (setegid(group) || seteuid(person)) return "the person's rights could not be taken";
    out = open(file, O_WRONLY | O_CREAT | O_TRUNC | O_CLOEXEC, 0644); int e = errno; if (seteuid(0) || setegid(0)) { if (geteuid()) { if (out >= 0) close(out); out = -1; return "it has no administrator rights"; } }
    if (out < 0) { snprintf(why, sizeof why, "the file could not be made: %s", strerror(e)); return why; }
    game = pid; if (!begin()) { done(); return why; }
    going = 1; if (pthread_create(&drainer, 0, draining, 0)) { going = 0; done(); return "no thread for the recording"; }
    return 0;
}
static const char *stop(void)
{
    if (!going) return "no recording is going on";
    going = 0; pthread_join(drainer, 0); done(); if (failed) { snprintf(why, sizeof why, "the file could not be written: %s", strerror(failed)); return why; }
    return 0;
}

int main(void)
{
    const char *u = getenv("PKEXEC_UID"); if (!u) u = getenv("SUDO_UID"); person = u ? (uid_t)strtoul(u, 0, 10) : getuid();
    char path[64]; struct stat s; group = getgid(); snprintf(path, sizeof path, "/proc/%d", getppid()); if (!stat(path, &s) && s.st_uid == person) group = s.st_gid;
    if (!(buffer = malloc(OUT))) return 1;
    setvbuf(stdout, 0, _IOLBF, 0); puts("ok ready"); char line[4400], file[4100]; int pid;
    while (fgets(line, sizeof line, stdin))
    {
        const char *e; line[strcspn(line, "\n")] = 0;
        if (sscanf(line, "start %d %4099[^\n]", &pid, file) == 2) { e = start(pid, file); if (e) printf("error %s\n", e); else puts("ok recording"); }
        else if (sscanf(line, "game %d", &pid) == 1) { e = !going ? "no recording is going on" : theirs(pid); if (e) printf("error %s\n", e); else { game = pid; named = 1; puts("ok"); } }
        else if (!strcmp(line, "stop")) { e = stop(); if (e) printf("error %s\n", e); else printf("ok %lu %lu\n", written, lost); }
        else puts("error not a job of the recorder");
    }
    if (going) stop();
    return 0;
}
