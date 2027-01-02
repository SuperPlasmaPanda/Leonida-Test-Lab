// The program of a made-up build: it says and does what one report tells of the real one. It reads <itself>.does: "say <a line of the log>", "after <seconds>", "exit <code>", "signal <number>" (ends as a crash does).
// Only a start of the game (run ... or --execute) does that; asked anything else (shaders to prepare, a version), it does nothing and is fine.
#include <signal.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>
int main(int n, char **a)
{
    char at[4200]; long l = readlink("/proc/self/exe", at, 4096); if (l < 0) return 9; strcpy(at + l, ".does");
    FILE *f = fopen(at, "r"); char line[8192]; int code = 0, sig = 0; double wait = 0; int start = 0; for (int i = 1; i < n; i++) start |= !strcmp(a[i], "run") || !strcmp(a[i], "--execute");
    if (!f || !start) return 0;
    while (fgets(line, sizeof line, f)) { if (!strncmp(line, "say ", 4)) fputs(line + 4, stdout); else if (!strncmp(line, "exit ", 5)) code = atoi(line + 5); else if (!strncmp(line, "signal ", 7)) sig = atoi(line + 7); else if (!strncmp(line, "after ", 6)) wait = atof(line + 6); }
    fflush(stdout); usleep(wait * 1e6); if (sig) { signal(sig, SIG_DFL); raise(sig); } return code;
}
