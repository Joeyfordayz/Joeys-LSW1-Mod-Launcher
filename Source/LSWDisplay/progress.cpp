// The Progress Tracker mod: lets the launcher see how far the current save is. It only reads, nothing in the game changes.
//
// The game keeps the save it's playing in one block of 0x210 bytes. What's in it, by offset:
//   0x002  byte     super-kit pieces
//   0x110  8 bytes  for each of 22 levels: unlocked, completed, super-kit piece, minikit built, minikit pieces (goes up as
//                   soon as one is picked up), 3 unused
//   0x1C0  64 bits  hints bought          0x1C8  64 bits  characters bought        0x1D0  16 bits  extras bought
//   0x204  dword    studs
// It isn't at the same address in every release, so it's found through the developers' "Collect All Super-Kit Pieces"
// command, which writes to it:  mov eax, levels+2 / mov byte [eax],1 / add eax,8 / cmp eax,end / jl / mov al,[total] / mov [pieces],al
#include "shared.h"
#include <algorithm>
using std::min; using std::max;

struct Progress { int found, level, pieces; BYTE save[0x210]; };   // level: being played, -1 unknown. pieces: super-kit pieces there are
#define PROGRESS_SHARED "Local\\JoeysLSW1Launcher.Progress"

static Progress* shared;

static bool Readable(DWORD at, DWORD n)
{
    MEMORY_BASIC_INFORMATION m;
    if (!VirtualQuery((void*)at, &m, sizeof m) || m.State != MEM_COMMIT || (m.Protect & (PAGE_NOACCESS | PAGE_GUARD))) return false;
    return at + n <= (DWORD)m.BaseAddress + m.RegionSize;
}

static bool Matches(const BYTE* p, const short* what, int n) { for (int i = 0; i < n; i++) if (what[i] >= 0 && p[i] != what[i]) return false; return true; }
static DWORD At(const BYTE* p) { return *(const DWORD*)p; }

static DWORD WINAPI ProgressThread(void*)
{
    enum { FROM = 0x401000, TO = 0x650000 };                      // the game's code
    static const short collect[] = { 0xB8,-1,-1,-1,-1, 0xC6,0,1, 0x83,0xC0,8, 0x3D,-1,-1,-1,-1, 0x7C,0xF3, 0xA0,-1,-1,-1,-1, 0xA2,-1,-1,-1,-1, 0xC3 };
    DWORD save = 0, total = 0, level = 0;
    for (; !save; Sleep(save ? 0 : 500))                          // the code only appears once the game has unpacked itself
    {
        for (DWORD at = FROM; at < TO && !save; )
        {
            MEMORY_BASIC_INFORMATION m;
            if (!VirtualQuery((void*)at, &m, sizeof m)) break;
            const DWORD end = min((DWORD)m.BaseAddress + (DWORD)m.RegionSize, (DWORD)TO);
            if (Readable(at, 64)) for (const BYTE* p = (BYTE*)at; (DWORD)p + 64 < end; p++)
            {
                if (*p != 0xB8 || !Matches(p, collect, sizeof collect / sizeof *collect)) continue;
                const DWORD base = At(p + 1) - 0x112;
                if (At(p + 12) != At(p + 1) + 22 * 8 || At(p + 24) != base + 2 || !Readable(base, 0x210) || !Readable(At(p + 19), 4)) continue;
                save = base; total = At(p + 19);
                break;
            }
            at = end;
        }
    }
    // the level being played, from picking up a minikit:  mov eax,[level] / fadd / mov cl,[eax*8 + pieces]
    for (DWORD at = FROM; at < TO && !level; )
    {
        MEMORY_BASIC_INFORMATION m;
        if (!VirtualQuery((void*)at, &m, sizeof m)) break;
        const DWORD end = min((DWORD)m.BaseAddress + (DWORD)m.RegionSize, (DWORD)TO);
        if (Readable(at, 64)) for (const BYTE* p = (BYTE*)at; (DWORD)p + 64 < end; p++)
            if (p[0] == 0xA1 && p[5] == 0xD8 && p[6] == 0x05 && p[11] == 0x8A && p[12] == 0x0C && p[13] == 0xC5 && At(p + 14) == save + 0x114 && Readable(At(p + 1), 4)) { level = At(p + 1); break; }
        at = end;
    }
    Log("progress: found at %08lX, level at %08lX", save, level);
    for (;; Sleep(50))
    {
        memcpy(shared->save, (void*)save, sizeof shared->save);
        shared->pieces = *(int*)total;
        shared->level = level ? *(int*)level : -1;
        shared->found = 1;
    }
}

void ProgressStart()
{
    char on[4] = "";
    GetEnvironmentVariableA("LSW_PROGRESS", on, sizeof on);
    if (on[0] != '1' || !(shared = (Progress*)ShareMemory(PROGRESS_SHARED, sizeof(Progress)))) return;
    if (HANDLE t = CreateThread(NULL, 0, ProgressThread, NULL, 0, NULL)) CloseHandle(t);
}
