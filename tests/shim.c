// Stands in for kernel32.dll on Linux so the real erase/verify loop can run against an image file
#define _GNU_SOURCE
#include <fcntl.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>
#include <unistd.h>
#include <stdint.h>
intptr_t CreateFile(const void *name, unsigned a, unsigned s, void *p, unsigned d, unsigned f, void *t) { return open(getenv("DB_IMAGE"), O_RDWR); }
int ReadFile(intptr_t h, void *b, int len, int *done, void *o) { *done = read((int)h, b, len); return *done >= 0; }
int WriteFile(intptr_t h, void *b, int len, int *done, void *o) { *done = write((int)h, b, len); return *done >= 0; }
int FlushFileBuffers(intptr_t h) { return fsync((int)h) == 0; }
int DeviceIoControl(intptr_t h, unsigned code, void *i, int il, long long *out, int ol, int *ret, void *ov) { struct stat st; if (code != 0x7405C || fstat((int)h, &st)) return 0; *out = st.st_size; *ret = 8; return 1; }
void *VirtualAlloc(void *a, size_t n, unsigned t, unsigned p) { void *m = aligned_alloc(4096, n); if (m) memset(m, 0, n); return m; }
int VirtualFree(void *a, size_t n, unsigned t) { free(a); return 1; }
