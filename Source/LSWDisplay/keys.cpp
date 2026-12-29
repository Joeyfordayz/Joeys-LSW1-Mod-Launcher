// For the launcher's keyboard display: which keys each player has in the game's Controller Options, and which of them are
// down. Only those keys, and only as the game itself sees them, so nothing typed anywhere else is ever passed on.
//
// The game keeps two lists of 24 numbers, one for each player. Under 0xEE a number is a key (its DirectInput code), above
// that it's something on a controller or the mouse. Its copy of the keyboard is 256 bytes, 0x80 = down.
#include "shared.h"
#include <algorithm>
using std::min; using std::max;

enum { KEYS = 10 };                                             // left, right, up, down, tag, special, jump, attack, L1, R1
struct KeyView { int found; struct { int key[KEYS]; DWORD down; } player[2]; };   // key 0: not on the keyboard
#define KEYS_SHARED "Local\\JoeysLSW1Launcher.Keys"
static const int at[KEYS] = { 0, 1, 2, 3, 8, 9, 10, 11, 16, 18 };

static KeyView* shared;

static const BYTE* Find(const short* what, int n)
{
    enum { FROM = 0x401000, TO = 0x650000 };                      // the game's code
    for (DWORD a = FROM; a < TO; )
    {
        MEMORY_BASIC_INFORMATION m;
        if (!VirtualQuery((void*)a, &m, sizeof m)) break;
        const DWORD end = min((DWORD)m.BaseAddress + (DWORD)m.RegionSize, (DWORD)TO);
        if (m.State == MEM_COMMIT && !(m.Protect & (PAGE_NOACCESS | PAGE_GUARD))) for (const BYTE* p = (BYTE*)a; (DWORD)p + n <= end; p++)
        {
            int i = 0; while (i < n && (what[i] < 0 || p[i] == what[i])) i++;
            if (i == n) return p;
        }
        a = end;
    }
    return NULL;
}

static bool Readable(DWORD a, DWORD n)
{
    MEMORY_BASIC_INFORMATION m;
    return VirtualQuery((void*)a, &m, sizeof m) && m.State == MEM_COMMIT && !(m.Protect & (PAGE_NOACCESS | PAGE_GUARD)) && a + n <= (DWORD)m.BaseAddress + m.RegionSize;
}

static DWORD WINAPI KeysThread(void*)
{
    // cmp [player],0 / jne / mov eax,list 1 / jmp / mov eax,list 2        and        copy(keyboard, now, 0x100)
    static const short lists[] = { 0x83,0x7D,8,0, 0x75,7, 0xB8,-1,-1,-1,-1, 0xEB,5, 0xB8,-1,-1,-1,-1, 0x5F,0x5E,0x5B,0x8B,0xE5,0x5D,0xC3 };
    static const short copy[] = { 0x68,0,1,0,0, 0x8B,0x45,0xFC, 0x50, 0x68,-1,-1,-1,-1, 0xE8,-1,-1,-1,-1, 0x83,0xC4,0x0C, 0x6A,0, 0x8B,0x45,8 };
    const BYTE *l = NULL, *c = NULL;
    while (!(l = Find(lists, sizeof lists / 2)) || !(c = Find(copy, sizeof copy / 2))) Sleep(500);   // only there once the game has unpacked itself
    const DWORD list[2] = { *(DWORD*)(l + 7), *(DWORD*)(l + 14) }, now = *(DWORD*)(c + 10);
    if (!Readable(list[0], 96) || !Readable(list[1], 96) || !Readable(now, 256)) return 0;
    Log("keyboard: lists at %08lX and %08lX, keys at %08lX", list[0], list[1], now);
    for (;; Sleep(8))
    {
        DWORD front = 0; GetWindowThreadProcessId(GetForegroundWindow(), &front);
        for (int p = 0; p < 2; p++)
        {
            DWORD down = 0;
            for (int i = 0; i < KEYS; i++)
            {
                const int k = ((int*)list[p])[at[i]], key = k > 0 && k < 0xEE ? k : 0;
                shared->player[p].key[i] = key;
                if (key && front == GetCurrentProcessId() && (((BYTE*)now)[key] & 0x80)) down |= 1 << i;
            }
            shared->player[p].down = down;
        }
        shared->found = 1;
    }
}

void KeysStart()
{
    if (!(shared = (KeyView*)ShareMemory(KEYS_SHARED, sizeof(KeyView)))) return;
    if (HANDLE t = CreateThread(NULL, 0, KeysThread, NULL, 0, NULL)) CloseHandle(t);
}
