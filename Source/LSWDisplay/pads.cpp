// Controller support for LEGO Star Wars: The Video Game (PC)
//
// WHAT WAS WRONG IN THE GAME
//   * It takes at most two DirectInput devices, only of type joystick or gamepad, and only looks at startup.
//   * Movement strength is max(|x|,|y|): under 0.2 stand, under 0.5 tiptoe, under 0.8 walk, above that run
//     (0x00414C67-0x00414DC8). A round stick pushed fully diagonal gives 0.71, so it walks.
//   * It reads X, Y, Z and Rz only. An axis below 12000 counts as "up" or "left", so a trigger that rests at
//     0 on Z is a direction held forever.
//   * It ignores the stick until it's a third of the way out, so extra deadzone is rarely needed.
//   * If a bound controller can't be read, its axes count as 0, which is full up and left (0x00502540).
//   * The default bindings are all keyboard keys.
//
// WHAT THIS DOES
//   A thread reads every controller itself: Xbox and compatible ones through XInput, everything else through
//   DirectInput with the layouts in controllers.txt (the community SDL_GameControllerDB), and Nintendo's
//   GameCube adapter through WinUSB. The game only ever sees two well-behaved pads that are always there.
//   The first controller is player 1, unless another one is used first. Player 2 joins by pressing a button.
//
//   Automatic layout: the pad is added to the game's own controller record right after the game fills it from
//   the keyboard (0x005023F0), so nothing needs binding and the keyboard keeps working.
//   Otherwise: the pads appear in the game's Controller Options as J1 and J2. The d-pad can still be added the
//   automatic way (dpad = 1), and then the game's options don't see it. With dpad = 0 it shows up there as Z.
#include "shared.h"
#include <mmsystem.h>
#include <initguid.h>
#include <setupapi.h>
#include <winusb.h>
#include <dbt.h>
#include <sddl.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <algorithm>
using std::min; using std::max;

PadSettings padCfg;
extern const GUID padGuid[2] = {
    { 0x4c535750, 0x0001, 0x4a6f, { 0x65, 0x79, 0x4c, 0x53, 0x57, 0x31, 0x00, 0x01 } },
    { 0x4c535750, 0x0002, 0x4a6f, { 0x65, 0x79, 0x4c, 0x53, 0x57, 0x31, 0x00, 0x02 } } };

// A = bottom button, B = right, X = left, Y = top, whatever is printed on them. First ten match an Xbox pad's order.
enum { A = 1, B = 2, X = 4, Y = 8, LB = 16, RB = 32, BACK = 64, START = 128, LS = 256, RS = 512, LT = 1024, RT = 2048,
       UP = 1 << 16, DOWN = 1 << 17, LEFT = 1 << 18, RIGHT = 1 << 19 };

struct State { float lx, ly, rx, ry; DWORD buttons; float lt, rt; };   // sticks -1..1, y down, untouched by any correction; triggers 0..1
struct Source
{
    bool here, wasIdle, wasCentered, used;
    DWORD since, lastButtons, lastAt;                           // held since when; the last buttons seen and when
    char name[64];
    State now;
    float nx, ny;                                               // left stick with the resting point and reach taken out
    float reach;                                                // how far this stick physically travels (1 = full range)
    float cx, cy; bool centered;                                // resting position
    float rcx, rcy, rreach;                                     // the same for the right stick, only used for input displays
    int kind;                                                   // 0 Xbox, 1 PlayStation, 2 GameCube
};
enum { XPADS = 0, DPADS = 4, GPADS = 12, SOURCES = 16 };
static Source src[SOURCES];
static int player[2] = { -1, -1 };
static CRITICAL_SECTION lock;
static HMODULE me;

// ------------------------------------------------------------------ sticks

static float Clamp1(float v) { return max(-1.0f, min(1.0f, v)); }

// Learns where the stick rests and how far it goes, so worn, drifting and short-throw sticks still reach full.
static void Normalize(Source& s)
{
    float x = s.now.lx, y = s.now.ly;
    if (!s.centered) { s.centered = true; s.cx = fabsf(x) < 0.25f ? x : 0; s.cy = fabsf(y) < 0.25f ? y : 0;
                       s.rcx = fabsf(s.now.rx) < 0.25f ? s.now.rx : 0; s.rcy = fabsf(s.now.ry) < 0.25f ? s.now.ry : 0; }
    x -= s.cx; y -= s.cy;
    float r = sqrtf(x * x + y * y);
    s.reach = min(1.0f, max(s.reach, r));
    s.nx = x / s.reach; s.ny = y / s.reach;
    r = sqrtf((s.now.rx - s.rcx) * (s.now.rx - s.rcx) + (s.now.ry - s.rcy) * (s.now.ry - s.rcy));
    s.rreach = min(1.0f, max(s.rreach, r));
}

// Round stick in, what the game wants out. The angle is kept exactly; the larger axis becomes the real distance
// pushed, so tiptoe, walk and run happen at the same push in every direction.
void PadStick(float& x, float& y, int style, float dead)
{
    float r = sqrtf(x * x + y * y);
    if (r <= dead || r == 0) { x = y = 0; return; }
    if (style == 2) { x = Clamp1(x); y = Clamp1(y); return; }
    if (style == 1) { x = Clamp1(x * 1.41421f); y = Clamp1(y * 1.41421f); return; }   // DXTweak2: 9598 to 55938
    float push = min(1.0f, (r - dead) / (0.96f - dead));        // the last 4% is slack for sticks that fall short
    float k = push / max(fabsf(x), fabsf(y));
    x = Clamp1(x * k); y = Clamp1(y * k);
}

// -------------------------------------------------- layouts for DirectInput pads

struct Bind { char kind; signed char half; bool flip; BYTE index, mask; };   // kind: b button, a axis, h hat, 0 none
enum { oLX, oLY, oRX, oRY, oLT, oRT, oButtons };                // then one per button name below
static const struct { const char* name; DWORD bit; } buttonNames[] = {
    { "a", A }, { "b", B }, { "x", X }, { "y", Y }, { "leftshoulder", LB }, { "rightshoulder", RB }, { "back", BACK }, { "start", START },
    { "leftstick", LS }, { "rightstick", RS }, { "dpup", UP }, { "dpdown", DOWN }, { "dpleft", LEFT }, { "dpright", RIGHT } };
enum { BUTTONS = sizeof buttonNames / sizeof *buttonNames };
struct Layout { char name[64]; Bind in[oButtons + BUTTONS]; };

static Bind ParseBind(const char* v)
{
    Bind b = {};
    if (*v == '+') { b.half = 1; v++; } else if (*v == '-') { b.half = -1; v++; }
    b.kind = *v; b.index = (BYTE)atoi(v + 1);
    if (b.kind == 'h') { const char* dot = strchr(v, '.'); b.mask = dot ? (BYTE)atoi(dot + 1) : 0; }
    b.flip = strchr(v, '~') != NULL;
    if (b.kind != 'a' && b.kind != 'b' && b.kind != 'h') b.kind = 0;
    return b;
}

// One line: guid,name,key:value,...
static bool ParseLayout(char* line, WORD vid, WORD pid, Layout& out)
{
    char want[5], *p = line;
    if (strlen(line) < 34 || line[32] != ',' || !strstr(line, "platform:Windows")) return false;
    sprintf(want, "%02x%02x", vid & 255, vid >> 8); if (memcmp(line + 8, want, 4)) return false;
    sprintf(want, "%02x%02x", pid & 255, pid >> 8); if (memcmp(line + 16, want, 4)) return false;
    memset(&out, 0, sizeof out);
    p = strtok(line + 33, ",\r\n"); if (!p) return false;
    strncpy(out.name, p, sizeof out.name - 1);
    static const char* axes[] = { "leftx", "lefty", "rightx", "righty", "lefttrigger", "righttrigger" };
    while ((p = strtok(NULL, ",\r\n")))
    {
        char* v = strchr(p, ':'); if (!v) continue; *v++ = 0;
        // Controllers with no stick list the d-pad as half axes
        if (!strcmp(p, "-leftx")) p = (char*)"dpleft"; else if (!strcmp(p, "+leftx")) p = (char*)"dpright";
        else if (!strcmp(p, "-lefty")) p = (char*)"dpup"; else if (!strcmp(p, "+lefty")) p = (char*)"dpdown";
        for (int i = 0; i < 6; i++) if (!strcmp(p, axes[i])) out.in[i] = ParseBind(v);
        for (int i = 0; i < BUTTONS; i++) if (!strcmp(p, buttonNames[i].name)) out.in[oButtons + i] = ParseBind(v);
    }
    return true;
}

static bool FindLayout(const char* file, WORD vid, WORD pid, Layout& out)
{
    FILE* f = fopen(file, "r"); if (!f) return false;
    static char line[2048]; bool ok = false;
    while (!ok && fgets(line, sizeof line, f)) if (line[0] != '#') ok = ParseLayout(line, vid, pid, out);
    fclose(f);
    // These two list B on the right and X on the left. The other GameCube entries have them where they really are.
    if (ok && vid == 0x0079 && (pid == 0x1843 || pid == 0x1844)) std::swap(out.in[oButtons + 1], out.in[oButtons + 2]);
    return ok;
}

// Not listed: the arrangement most plain USB pads use (left, bottom, right, top, L1, R1, L2, R2, select, start).
static void PlainLayout(Layout& out)
{
    char line[] = "03000000000000000000000000000000,Unlisted controller,a:b1,b:b2,x:b0,y:b3,leftshoulder:b4,rightshoulder:b5,lefttrigger:b6,righttrigger:b7,"
                  "back:b8,start:b9,leftstick:b10,rightstick:b11,dpup:h0.1,dpright:h0.2,dpdown:h0.4,dpleft:h0.8,leftx:a0,lefty:a1,platform:Windows,";
    ParseLayout(line, 0, 0, out);
}

// axis[] holds the device's own axes in order, -1..1; hats are DirectInput angles.
static float Read(const Bind& b, const float* axis, int axes, const BYTE* button, const DWORD* hat, bool trigger)
{
    float v = 0;
    if (b.kind == 'b') return b.index < 128 && (button[b.index] & 0x80) ? 1.0f : 0;
    if (b.kind == 'h')
    {
        if (b.index >= 4 || LOWORD(hat[b.index]) == 0xFFFF) return 0;
        int d = ((hat[b.index] + 2250) / 4500) % 8;             // 0 up, 2 right, 4 down, 6 left
        static const BYTE dirs[8] = { 1, 3, 2, 6, 4, 12, 8, 9 };
        return dirs[d] & b.mask ? 1.0f : 0;
    }
    if (b.kind != 'a' || b.index >= axes) return 0;
    v = b.flip ? -axis[b.index] : axis[b.index];
    if (b.half) return max(0.0f, v * b.half);
    return trigger ? (v + 1) / 2 : v;
}

void PadTranslate(const Layout& l, const float* axis, int axes, const BYTE* button, const DWORD* hat, State& out)
{
    out.lx = Read(l.in[oLX], axis, axes, button, hat, false); out.ly = Read(l.in[oLY], axis, axes, button, hat, false);
    out.rx = Read(l.in[oRX], axis, axes, button, hat, false); out.ry = Read(l.in[oRY], axis, axes, button, hat, false);
    out.buttons = 0;
    out.lt = Read(l.in[oLT], axis, axes, button, hat, true); if (out.lt > 0.6f) out.buttons |= LT;
    out.rt = Read(l.in[oRT], axis, axes, button, hat, true); if (out.rt > 0.6f) out.buttons |= RT;
    for (int i = 0; i < BUTTONS; i++) if (Read(l.in[oButtons + i], axis, axes, button, hat, false) > 0.5f) out.buttons |= buttonNames[i].bit;
}

// ------------------------------------------------------------- who is playing

// Called with the lock held after a source has fresh input.
static int Kind(const char* name)
{
    static const char* ps[] = { "PS1", "PS2", "PS3", "PS4", "PS5", "PSX", "PlayStation", "Playstation", "DualShock", "Dualshock", "DualSense", "Sony" };
    for (auto n : ps) if (strstr(name, n)) return 1;
    return strstr(name, "GameCube") || strstr(name, "Gamecube") || !strncmp(name, "GC ", 3) ? 2 : 0;
}

static void Update(int i, const State& st, const char* name, float reach)
{
    Source& s = src[i];
    if (!s.here)
    {
        memset(&s, 0, sizeof s); s.here = true; s.reach = s.rreach = reach; s.kind = Kind(name);
        strncpy(s.name, name, sizeof s.name - 1);
        Log("controller connected: %s", name);
    }
    DWORD t = GetTickCount();
    if (st.buttons && !s.now.buttons) s.since = t;
    s.now = st;
    Normalize(s);
    const float push = sqrtf(s.nx * s.nx + s.ny * s.ny);
    if (!st.buttons) s.wasIdle = true; else { s.lastButtons = st.buttons; s.lastAt = t; }
    if (push < 0.3f) s.wasCentered = true;
    // Only counts if it was seen at rest first, so stuck buttons and odd devices never join.
    const bool button = st.buttons && s.wasIdle, active = button || (push > 0.5f && s.wasCentered);
    if (player[0] == i || player[1] == i) { if (active) s.used = true; return; }
    // The first controller is player 1 straight away. Until it's touched, any other one that is used takes its place.
    if (player[0] < 0 && player[1] < 0 && s.wasIdle && s.wasCentered) { player[0] = i; s.used = active; Log("player 1: %s", s.name); return; }
    if (active && (player[0] < 0 ? player[1] < 0 : !src[player[0]].used)) { player[0] = i; s.used = true; Log("player 1: %s", s.name); return; }
    // Player 2 joins with a button. Tools like DS4Windows show one real pad twice, a few milliseconds apart: if a pad
    // that's playing has just had the same buttons down, this is its copy.
    if (!button || t - s.since < 50) return;
    for (int p = 0; p < 2; p++) if (player[p] >= 0)
    {
        Source& o = src[player[p]];
        if (o.lastButtons == st.buttons && t - o.lastAt < 250) return;
    }
    for (int p = 0; p < 2; p++) if (player[p] < 0) { player[p] = i; s.used = true; Log("player %d: %s", p + 1, s.name); return; }
}

static void Gone(int i)
{
    if (!src[i].here) return;
    Log("controller disconnected: %s", src[i].name);
    src[i].here = false;
    for (int p = 0; p < 2; p++) if (player[p] == i) player[p] = -1;
}

// What the player is doing right now, sticks corrected. False if nobody is on that slot.
static bool PlayerState(int p, State& out)
{
    EnterCriticalSection(&lock);
    bool ok = player[p] >= 0;
    if (ok) { Source& s = src[player[p]]; out = s.now; if (!padCfg.stick) { out.lx = s.nx; out.ly = s.ny; } }
    else memset(&out, 0, sizeof out);
    LeaveCriticalSection(&lock);
    PadStick(out.lx, out.ly, padCfg.stick, padCfg.deadzone / 100.0f);
    PadStick(out.rx, out.ry, 0, 0.15f);
    return ok;
}

// ------------------------------------------------------------------- XInput

struct XState { DWORD packet; WORD buttons; BYTE lt, rt; SHORT lx, ly, rx, ry; };
typedef DWORD (WINAPI* XGet_t)(DWORD, XState*);
static XGet_t xget;

static void ReadXInput(bool rescan)
{
    if (!xget) return;
    static const struct { WORD x; DWORD bit; } map[] = { { 0x1000, A }, { 0x2000, B }, { 0x4000, X }, { 0x8000, Y }, { 0x100, LB }, { 0x200, RB },
        { 0x20, BACK }, { 0x10, START }, { 0x40, LS }, { 0x80, RS }, { 1, UP }, { 2, DOWN }, { 4, LEFT }, { 8, RIGHT } };
    for (int i = 0; i < 4; i++)
    {
        if (!src[XPADS + i].here && !rescan) continue;          // asking about empty slots is slow
        XState x = {};
        bool ok = xget(i, &x) == 0;
        State s = { x.lx / 32767.0f, -x.ly / 32767.0f, x.rx / 32767.0f, -x.ry / 32767.0f, 0, x.lt / 255.0f, x.rt / 255.0f };
        for (auto& m : map) if (x.buttons & m.x) s.buttons |= m.bit;
        if (x.lt > 100) s.buttons |= LT;
        if (x.rt > 100) s.buttons |= RT;
        EnterCriticalSection(&lock);
        if (ok) Update(XPADS + i, s, "Xbox-style controller", 0.9f); else Gone(XPADS + i);
        LeaveCriticalSection(&lock);
    }
}

// ------------------------------------------------------------- DirectInput

struct DPad { IDirectInputDevice8W* dev; GUID id; Layout layout; int axes; int offset[8]; LONG lo[8], hi[8]; float reach; };
static DPad dpad[GPADS - DPADS];
static IDirectInput8W* di;
static HWND ownWnd;

static BOOL CALLBACK AddAxis(LPCDIDEVICEOBJECTINSTANCEW o, void* ref)
{
    DPad& d = *(DPad*)ref;
    static const struct { const GUID* g; int off; } kinds[] = { { &GUID_XAxis, DIJOFS_X }, { &GUID_YAxis, DIJOFS_Y }, { &GUID_ZAxis, DIJOFS_Z },
        { &GUID_RxAxis, DIJOFS_RX }, { &GUID_RyAxis, DIJOFS_RY }, { &GUID_RzAxis, DIJOFS_RZ } };
    int off = -1;
    for (auto& k : kinds) if (IsEqualGUID(o->guidType, *k.g)) off = k.off;
    if (IsEqualGUID(o->guidType, GUID_Slider)) { off = DIJOFS_SLIDER(0); for (int i = 0; i < d.axes; i++) if (d.offset[i] == off) off = DIJOFS_SLIDER(1); }
    for (int i = 0; i < d.axes; i++) if (d.offset[i] == off) off = -1;
    if (off >= 0 && d.axes < 8) d.offset[d.axes++] = off;
    return DIENUM_CONTINUE;
}

static BOOL CALLBACK FoundDevice(LPCDIDEVICEINSTANCEW inst, void*)
{
    int slot = -1;
    for (int i = 0; i < GPADS - DPADS; i++)
    {
        if (dpad[i].dev && IsEqualGUID(dpad[i].id, inst->guidInstance)) return DIENUM_CONTINUE;
        if (!dpad[i].dev && slot < 0) slot = i;
    }
    if (slot < 0) return DIENUM_STOP;
    DPad d = {}; d.id = inst->guidInstance;
    if (FAILED(di->CreateDevice(inst->guidInstance, &d.dev, NULL))) return DIENUM_CONTINUE;

    // Xbox pads also show up here, worse. Their device path has "IG_" in it.
    DIPROPGUIDANDPATH path = {}; path.diph.dwSize = sizeof path; path.diph.dwHeaderSize = sizeof(DIPROPHEADER); path.diph.dwHow = DIPH_DEVICE;
    bool skip = SUCCEEDED(d.dev->GetProperty(DIPROP_GUIDANDPATH, &path.diph)) && (wcsstr(path.wszPath, L"IG_") || wcsstr(path.wszPath, L"ig_"));
    if (skip && xget) { d.dev->Release(); return DIENUM_CONTINUE; }

    WORD vid = LOWORD(inst->guidProduct.Data1), pid = HIWORD(inst->guidProduct.Data1);
    char file[MAX_PATH]; GetModuleFileNameA(me, file, MAX_PATH); strcpy(strrchr(file, '\\') + 1, "my controllers.txt");   // the player's own, if any
    bool known = FindLayout(file, vid, pid, d.layout);
    if (!known) { strcpy(strrchr(file, '\\') + 1, "controllers.txt"); known = FindLayout(file, vid, pid, d.layout); }
    if (!known) PlainLayout(d.layout);

    d.dev->SetDataFormat(&c_dfDIJoystick2);
    d.dev->SetCooperativeLevel(ownWnd, DISCL_BACKGROUND | DISCL_NONEXCLUSIVE);
    d.dev->EnumObjects(AddAxis, &d, DIDFT_AXIS);
    std::sort(d.offset, d.offset + d.axes);                     // the numbering controllers.txt uses
    // Raw values: skips Windows calibration, which is where DXTweak2 keeps its changes.
    DIPROPDWORD raw = { { sizeof raw, sizeof(DIPROPHEADER), 0, DIPH_DEVICE }, DIPROPCALIBRATIONMODE_RAW };
    bool isRaw = SUCCEEDED(d.dev->SetProperty(DIPROP_CALIBRATIONMODE, &raw.diph));
    for (int i = 0; i < d.axes; i++)
    {
        DIPROPRANGE r = { { sizeof r, sizeof(DIPROPHEADER), (DWORD)d.offset[i], DIPH_BYOFFSET }, 0, 65535 };
        if (FAILED(d.dev->GetProperty(isRaw ? DIPROP_LOGICALRANGE : DIPROP_RANGE, &r.diph)) || r.lMax <= r.lMin) { r.lMin = 0; r.lMax = 65535; }
        d.lo[i] = r.lMin; d.hi[i] = r.lMax;
    }
    d.dev->Acquire();
    d.reach = strstr(d.layout.name, "GameCube") || strstr(d.layout.name, "GC ") ? 0.70f : 0.9f;   // GameCube sticks use about 70% of the range
    Log("found %04x:%04x %s, %d axes%s", vid, pid, d.layout.name, d.axes, known ? "" : " (not in controllers.txt, using a common layout)");
    dpad[slot] = d;
    return DIENUM_CONTINUE;
}

static void ReadDirectInput(bool rescan)
{
    if (!di) return;
    if (rescan) di->EnumDevices(DI8DEVCLASS_GAMECTRL, FoundDevice, NULL, DIEDFL_ATTACHEDONLY);
    for (int i = 0; i < GPADS - DPADS; i++)
    {
        DPad& d = dpad[i]; if (!d.dev) continue;
        DIJOYSTATE2 js;
        HRESULT hr = d.dev->Poll();
        if (FAILED(hr)) { d.dev->Acquire(); d.dev->Poll(); }
        hr = d.dev->GetDeviceState(sizeof js, &js);
        if (hr == (HRESULT)DIERR_UNPLUGGED || (FAILED(hr) && rescan))    // really gone; a passing error just keeps the last state
        {
            EnterCriticalSection(&lock); Gone(DPADS + i); LeaveCriticalSection(&lock);
            d.dev->Unacquire(); d.dev->Release(); memset(&d, 0, sizeof d);
            continue;
        }
        if (FAILED(hr)) continue;
        float axis[8];
        for (int a = 0; a < d.axes; a++) axis[a] = Clamp1((*(LONG*)((BYTE*)&js + d.offset[a]) - d.lo[a]) * 2.0f / (d.hi[a] - d.lo[a]) - 1);
        State s; PadTranslate(d.layout, axis, d.axes, js.rgbButtons, js.rgdwPOV, s);
        EnterCriticalSection(&lock); Update(DPADS + i, s, d.layout.name, d.reach); LeaveCriticalSection(&lock);
    }
}

// ---------------------------------- Nintendo's GameCube adapter (and copies in "Wii U" mode)
// Only reachable when it has the WinUSB driver, the same setup Dolphin asks for.

static volatile bool gcSearch, paused;                         // paused: only ever in the launcher

static HANDLE OpenAdapter()
{
    HANDLE file = INVALID_HANDLE_VALUE;
    HDEVINFO all = SetupDiGetClassDevsA(NULL, "USB", NULL, DIGCF_PRESENT | DIGCF_ALLCLASSES);
    if (all == INVALID_HANDLE_VALUE) return file;
    SP_DEVINFO_DATA dev = { sizeof dev };
    for (DWORD i = 0; file == INVALID_HANDLE_VALUE && SetupDiEnumDeviceInfo(all, i, &dev); i++)
    {
        char id[256] = "";
        if (!SetupDiGetDeviceInstanceIdA(all, &dev, id, sizeof id, NULL) || !strstr(strupr(id), "VID_057E&PID_0337")) continue;
        HKEY key = SetupDiOpenDevRegKey(all, &dev, DICS_FLAG_GLOBAL, 0, DIREG_DEV, KEY_READ);
        if (key == INVALID_HANDLE_VALUE) continue;
        char text[256] = ""; DWORD n = sizeof text - 2;
        if (RegQueryValueExA(key, "DeviceInterfaceGUIDs", NULL, NULL, (BYTE*)text, &n)) { n = sizeof text - 2; RegQueryValueExA(key, "DeviceInterfaceGUID", NULL, NULL, (BYTE*)text, &n); }
        RegCloseKey(key);
        unsigned v[11]; GUID g;
        if (sscanf(text, "{%8x-%4x-%4x-%2x%2x-%2x%2x%2x%2x%2x%2x}", v, v + 1, v + 2, v + 3, v + 4, v + 5, v + 6, v + 7, v + 8, v + 9, v + 10) != 11) continue;
        g.Data1 = v[0]; g.Data2 = (WORD)v[1]; g.Data3 = (WORD)v[2]; for (int k = 0; k < 8; k++) g.Data4[k] = (BYTE)v[3 + k];
        HDEVINFO faces = SetupDiGetClassDevsA(&g, NULL, NULL, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (faces == INVALID_HANDLE_VALUE) continue;
        SP_DEVICE_INTERFACE_DATA face = { sizeof face };
        for (DWORD k = 0; file == INVALID_HANDLE_VALUE && SetupDiEnumDeviceInterfaces(faces, NULL, &g, k, &face); k++)
        {
            union { SP_DEVICE_INTERFACE_DETAIL_DATA_A d; char room[600]; } u; u.d.cbSize = sizeof(SP_DEVICE_INTERFACE_DETAIL_DATA_A);
            if (SetupDiGetDeviceInterfaceDetailA(faces, &face, &u.d, sizeof u, NULL, NULL))
                file = CreateFileA(u.d.DevicePath, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, NULL, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, NULL);
        }
        SetupDiDestroyDeviceInfoList(faces);
    }
    SetupDiDestroyDeviceInfoList(all);
    return file;
}

void PadGameCube(const BYTE* p, State& s)                       // one port's 9 bytes
{
    s.lx = (p[3] - 128) / 127.0f; s.ly = -(p[4] - 128) / 127.0f; s.rx = (p[5] - 128) / 127.0f; s.ry = -(p[6] - 128) / 127.0f;
    static const DWORD first[8] = { A, X, B, Y, LEFT, RIGHT, DOWN, UP };   // big A jumps, B is on the left, X on the right
    s.buttons = 0;
    for (int b = 0; b < 8; b++) if (p[1] >> b & 1) s.buttons |= first[b];
    if (p[2] & 1) s.buttons |= START;
    if (p[2] & 2) s.buttons |= RB;                               // Z
    if ((p[2] & 4) || p[8] > 110) s.buttons |= RT;
    if ((p[2] & 8) || p[7] > 110) s.buttons |= LT;
    s.lt = p[2] & 8 ? 1 : Clamp1(max(0, p[7] - 40) / 170.0f);    // triggers rest around 20 to 40
    s.rt = p[2] & 4 ? 1 : Clamp1(max(0, p[8] - 40) / 170.0f);
}

static DWORD WINAPI AdapterThread(void*)
{
    HMODULE w = LoadLibraryA("winusb.dll"); if (!w) return 0;
    auto init = (BOOL (WINAPI*)(HANDLE, WINUSB_INTERFACE_HANDLE*))(void*)GetProcAddress(w, "WinUsb_Initialize");
    auto done = (BOOL (WINAPI*)(WINUSB_INTERFACE_HANDLE))(void*)GetProcAddress(w, "WinUsb_Free");
    auto policy = (BOOL (WINAPI*)(WINUSB_INTERFACE_HANDLE, UCHAR, ULONG, ULONG, void*))(void*)GetProcAddress(w, "WinUsb_SetPipePolicy");
    auto write = (BOOL (WINAPI*)(WINUSB_INTERFACE_HANDLE, UCHAR, UCHAR*, ULONG, ULONG*, OVERLAPPED*))(void*)GetProcAddress(w, "WinUsb_WritePipe");
    auto read = (BOOL (WINAPI*)(WINUSB_INTERFACE_HANDLE, UCHAR, UCHAR*, ULONG, ULONG*, OVERLAPPED*))(void*)GetProcAddress(w, "WinUsb_ReadPipe");
    if (!init || !done || !policy || !write || !read) return 0;
    for (;;)
    {
        while (!gcSearch || paused) Sleep(200);
        gcSearch = false;
        HANDLE f = OpenAdapter(); if (f == INVALID_HANDLE_VALUE) continue;
        WINUSB_INTERFACE_HANDLE u;
        if (!init(f, &u)) { Log("GameCube adapter is there but can't be opened (is Dolphin using it?)"); CloseHandle(f); Sleep(2000); gcSearch = true; continue; }
        Log("GameCube adapter connected");
        ULONG wait = 500, n; BYTE hello = 0x13, d[37];
        policy(u, 0x81, PIPE_TRANSFER_TIMEOUT, sizeof wait, &wait); policy(u, 0x02, PIPE_TRANSFER_TIMEOUT, sizeof wait, &wait);
        write(u, 0x02, &hello, 1, &n, NULL);
        for (int misses = 0; misses < 4 && !paused; )
        {
            if (!read(u, 0x81, d, sizeof d, &n, NULL) || n < sizeof d || d[0] != 0x21) { misses++; continue; }
            misses = 0;
            EnterCriticalSection(&lock);
            for (int i = 0; i < 4; i++)
            {
                const BYTE* p = d + 1 + i * 9;
                if (!(p[0] & 0x30)) { Gone(GPADS + i); continue; }
                State s; PadGameCube(p, s); Update(GPADS + i, s, "GameCube controller", 0.70f);
            }
            LeaveCriticalSection(&lock);
        }
        EnterCriticalSection(&lock); for (int i = 0; i < 4; i++) Gone(GPADS + i); LeaveCriticalSection(&lock);
        done(u); CloseHandle(f); gcSearch = true; Sleep(1000);
    }
}

// ------------------------------------------------------------ input displays

static PadView* shared;

// The launcher may not be running as administrator when the game is, so anyone may read it.
void PadsShare()
{
    SECURITY_ATTRIBUTES sa = { sizeof sa };
    if (!ConvertStringSecurityDescriptorToSecurityDescriptorA("D:(A;;GA;;;OW)(A;;GA;;;SY)(A;;GR;;;WD)", SDDL_REVISION_1, &sa.lpSecurityDescriptor, NULL)) sa.lpSecurityDescriptor = NULL;
    HANDLE h = CreateFileMappingA(INVALID_HANDLE_VALUE, sa.lpSecurityDescriptor ? &sa : NULL, PAGE_READWRITE, 0, 2 * sizeof(PadView), PADS_SHARED);
    if (sa.lpSecurityDescriptor) LocalFree(sa.lpSecurityDescriptor);
    if (h) shared = (PadView*)MapViewOfFile(h, FILE_MAP_WRITE, 0, 0, 2 * sizeof(PadView));   // stays until the game closes
}

static void View(PadView* out)
{
    EnterCriticalSection(&lock);
    for (int p = 0; p < 2; p++)
    {
        PadView v = {};
        if (player[p] >= 0)
        {
            const Source& s = src[player[p]];
            v = { 1, s.kind, s.nx, s.ny, (s.now.rx - s.rcx) / s.rreach, (s.now.ry - s.rcy) / s.rreach, s.now.lt, s.now.rt, s.now.buttons };
            if (sqrtf(v.lx * v.lx + v.ly * v.ly) < 0.05f) v.lx = v.ly = 0;      // no jitter at rest
            if (sqrtf(v.rx * v.rx + v.ry * v.ry) < 0.08f) v.rx = v.ry = 0;
        }
        out[p] = v;
    }
    LeaveCriticalSection(&lock);
}

// ------------------------------------------------------------- reader thread

static volatile bool changed = true;                            // something was plugged in or out

static LRESULT CALLBACK OwnProc(HWND h, UINT m, WPARAM w, LPARAM l)
{
    if (m == WM_DEVICECHANGE) { changed = true; return TRUE; }
    return DefWindowProcA(h, m, w, l);
}

static DWORD WINAPI ReaderThread(void*)
{
    WNDCLASSA c = {}; c.lpfnWndProc = OwnProc; c.hInstance = me; c.lpszClassName = "LSWPads"; RegisterClassA(&c);
    ownWnd = CreateWindowExA(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, "LSWPads", "", WS_POPUP, 0, 0, 1, 1, NULL, NULL, me, NULL);   // never shown
    DEV_BROADCAST_DEVICEINTERFACE_A want = {}; want.dbcc_size = sizeof want; want.dbcc_devicetype = DBT_DEVTYP_DEVICEINTERFACE;
    RegisterDeviceNotificationA(ownWnd, &want, DEVICE_NOTIFY_ALL_INTERFACE_CLASSES);

    if (!realInputCreate) if (HMODULE d = LoadLibraryA("dinput8.dll")) realInputCreate = (InputCreate_t)(void*)GetProcAddress(d, "DirectInput8Create");
    for (const char* n : { "xinput1_4.dll", "xinput1_3.dll", "xinput9_1_0.dll" })
        if (HMODULE x = LoadLibraryA(n)) if ((xget = (XGet_t)(void*)GetProcAddress(x, "XInputGetState"))) break;
    if (realInputCreate) realInputCreate(GetModuleHandleA(NULL), DIRECTINPUT_VERSION, IID_IDirectInput8W, (void**)&di, NULL);
    CreateThread(NULL, 0, AdapterThread, NULL, 0, NULL);
    timeBeginPeriod(1);

    DWORD lastX = 0, lastD = 0, settle = 0; bool first = true;
    for (;;)
    {
        MSG m; while (PeekMessageA(&m, NULL, 0, 0, PM_REMOVE)) DispatchMessageA(&m);
        if (paused) { Sleep(50); continue; }
        DWORD now = GetTickCount();
        if (changed) { changed = false; settle = now ? now : 1; } // a new device takes a moment to be ready
        bool scan = first || (settle && now - settle > 700 && now - lastD > 700);
        if (scan) { settle = first ? now | 1 : 0; first = false; lastD = now; gcSearch = true; }
        bool scanX = scan || now - lastX > 2000;                  // Xbox wireless receivers don't announce pads
        if (scanX) lastX = now;
        ReadXInput(scanX);
        ReadDirectInput(scan);
        if (shared) View(shared);
        Sleep(2);
    }
}

void PadsStart(HINSTANCE self)
{
    if (me) return;
    me = self;
    InitializeCriticalSection(&lock);
    CreateThread(NULL, 0, ReaderThread, NULL, 0, NULL);
    Log("controllers: %s layout, stick style %d, deadzone %d%%, d-pad movement %s", padCfg.automatic ? "automatic" : "game's own", padCfg.stick, padCfg.deadzone, padCfg.dpad ? "on" : "off");
}

// For the launcher's Controller tab. v gets the stick as it is and as the game would get it.
// Returns 0 nothing connected, 1 connected but no button pressed yet, 2 playing. on = 0 lets go of everything.
extern "C" __declspec(dllexport) int WINAPI PadPreview(HINSTANCE self, int on, int stick, int dead, char* name, int size, float* v, DWORD* buttons)
{
    paused = !on;
    if (!on) return 0;
    padCfg.stick = stick; padCfg.deadzone = dead;
    PadsStart(self);
    State s; int result = 0;
    memset(v, 0, 4 * sizeof *v); name[0] = 0;
    bool playing = PlayerState(0, s);
    EnterCriticalSection(&lock);
    if (playing && player[0] >= 0)
    {
        Source& o = src[player[0]]; result = 2;
        v[0] = stick ? o.now.lx : o.nx; v[1] = stick ? o.now.ly : o.ny; v[2] = s.lx; v[3] = s.ly;
        strncpy(name, o.name, size - 1); name[size - 1] = 0;
    }
    else for (auto& o : src) if (o.here) { result = 1; strncpy(name, o.name, size - 1); name[size - 1] = 0; break; }
    LeaveCriticalSection(&lock);
    *buttons = s.buttons;
    return result;
}

// For the launcher's input displays: both players. While the game is running with controller support it's the one reading
// them, and this returns 2. Otherwise this copy reads them itself and returns 1. Follow up with PadPreview(on = 0) to let go.
extern "C" __declspec(dllexport) int WINAPI PadViews(HINSTANCE self, PadView* out)
{
    memset(out, 0, 2 * sizeof *out);
    if (HANDLE h = OpenFileMappingA(FILE_MAP_READ, FALSE, PADS_SHARED))
    {
        if (void* p = MapViewOfFile(h, FILE_MAP_READ, 0, 0, 2 * sizeof *out)) { memcpy(out, p, 2 * sizeof *out); UnmapViewOfFile(p); }
        CloseHandle(h);
        paused = true;                                           // the game needs the GameCube adapter
        return 2;
    }
    paused = false;
    PadsStart(self);
    View(out);
    return 1;
}

// ----------------------------------------------- automatic layout (EU release)

typedef int (__cdecl* FillPad_t)(BYTE*);
static FillPad_t realFillPad;
static bool automaticWorks, dpadWorks;
// The parts of the game's pad record that get changed: offset, size
static const BYTE parts[][2] = { { 0x10, 8 }, { 0x20, 8 }, { 0x5C, 12 }, { 0x7E, 12 } };
static void CopyParts(BYTE* to, const BYTE* from) { for (auto& p : parts) memcpy(to + p[0], from + p[0], p[1]); }

static int __cdecl MyFillPad(BYTE* pad)
{
    static struct { BYTE clean[0x90]; BYTE* pad; DWORD held; } mem[2];
    int port = *(int*)(pad + 4);
    if (port != 0 && port != 1) return realFillPad(pad);
    auto& r = mem[port];
    if (r.pad == pad) CopyParts(pad, r.clean);                   // take last frame's controller input back out
    int result = realFillPad(pad);
    CopyParts(r.clean, pad); r.pad = pad;

    State s; PlayerState(port, s);
    if (!padCfg.automatic) { s.lx = s.ly = 0; s.buttons &= UP | DOWN | LEFT | RIGHT; }   // the game's bindings do the rest
    if (!padCfg.dpad) s.buttons &= ~(UP | DOWN | LEFT | RIGHT);
    DWORD bits = 0;
    // the game's own buttons:  triangle, circle, cross, square, L1, R1, start, then the d-pad
    static const struct { DWORD from, to; BYTE at; } map[] = { { Y, 0x10, 0x84 }, { B, 0x20, 0x85 }, { A, 0x40, 0x86 }, { X, 0x80, 0x87 },
        { LB | LT, 0x4, 0x88 }, { RB | RT, 0x8, 0x89 }, { START, 0x800, 0 },          // Select isn't sent: the PC version has no key for it
        { UP, 0x1000, 0x82 }, { DOWN, 0x4000, 0x83 }, { LEFT, 0x8000, 0x81 }, { RIGHT, 0x2000, 0x80 } };
    for (auto& m : map) if (s.buttons & m.from) { bits |= m.to; if (m.at) pad[m.at] = 0xFF; }
    if (s.lx != 0 || s.ly != 0)
    {
        int x = max(0, min(255, (int)floorf(128 + s.lx * 127.5f))), y = max(0, min(255, (int)floorf(128 + s.ly * 127.5f)));
        pad[0x7E] = (BYTE)x; pad[0x7F] = (BYTE)y;
        *(int*)(pad + 0x10) = x - 128; *(int*)(pad + 0x14) = y - 128;
        *(float*)(pad + 0x20) = (x - 128) / 128.0f; *(float*)(pad + 0x24) = -(y - 128) / 128.0f;
    }
    DWORD held = *(DWORD*)(pad + 0x5C) | bits;
    *(DWORD*)(pad + 0x5C) = *(DWORD*)(pad + 0x60) = held;
    *(DWORD*)(pad + 0x64) = held & ~r.held;                      // pressed this frame
    r.held = held;
    return result;
}

void PadsHookGame()
{
    if (!padCfg.on || !(padCfg.automatic || padCfg.dpad) || realFillPad) return;
    static const BYTE expect[] = { 0x55, 0x8B, 0xEC, 0x83, 0xEC, 0x44, 0x53, 0x56, 0x57, 0xC7, 0x45, 0xFC, 0, 0, 0, 0, 0x8B, 0x45, 0x08, 0xC6, 0x80, 0x96, 0, 0, 0, 0 };
    BYTE* at = (BYTE*)0x005023F0;
    MEMORY_BASIC_INFORMATION mi;
    if (VirtualQuery(at, &mi, sizeof mi) && mi.State == MEM_COMMIT && !(mi.Protect & (PAGE_NOACCESS | PAGE_GUARD)) && !memcmp(at, expect, sizeof expect))
        Hook(at, (void*)MyFillPad, (void**)&realFillPad);
    automaticWorks = realFillPad && padCfg.automatic; dpadWorks = realFillPad && padCfg.dpad;
    Log(realFillPad ? "controllers: automatic input ready" : "controllers: this version of the game isn't recognised, so set the buttons in its Controller Options");
}

// ------------------------------------------- the two controllers the game sees

struct FakePad : IDirectInputDevice8A
{
    int player;
    STDMETHOD(QueryInterface)(REFIID, void** o) { *o = this; return S_OK; }
    STDMETHOD_(ULONG, AddRef)() { return 1; }
    STDMETHOD_(ULONG, Release)() { return 1; }                  // lives as long as the game
    STDMETHOD(GetCapabilities)(LPDIDEVCAPS c)
    {
        DWORD size = c->dwSize; if (size < 24) return DIERR_INVALIDPARAM;
        memset(c, 0, size); c->dwSize = size;
        c->dwFlags = DIDC_ATTACHED; c->dwDevType = DI8DEVTYPE_GAMEPAD; c->dwAxes = 4; c->dwButtons = 12; c->dwPOVs = 1;
        return DI_OK;
    }
    STDMETHOD(EnumObjects)(LPDIENUMDEVICEOBJECTSCALLBACKA, void*, DWORD) { return DI_OK; }
    STDMETHOD(GetProperty)(REFGUID, LPDIPROPHEADER) { return DIERR_UNSUPPORTED; }
    STDMETHOD(SetProperty)(REFGUID, LPCDIPROPHEADER) { return DI_OK; }
    STDMETHOD(Acquire)() { return S_FALSE; }                    // "already acquired"
    STDMETHOD(Unacquire)() { return DI_OK; }
    STDMETHOD(GetDeviceState)(DWORD size, void* data)
    {
        if (!data || size < sizeof(DIJOYSTATE)) return DIERR_INVALIDPARAM;
        memset(data, 0, size);
        DIJOYSTATE* j = (DIJOYSTATE*)data;
        State s = {};
        if (!automaticWorks) PlayerState(player, s);            // with the automatic layout, bindings must not add to it
        if (dpadWorks) s.buttons &= ~(UP | DOWN | LEFT | RIGHT);
        // The game has names for a bound d-pad, but its options never notice one being pressed. They do notice Z.
        if (s.buttons & (LEFT | RIGHT)) s.rx = s.buttons & LEFT ? -1.0f : 1.0f;
        if (s.buttons & (UP | DOWN)) s.ry = s.buttons & UP ? -1.0f : 1.0f;
        auto axis = [](float v) { return (LONG)max(0.0f, min(65535.0f, 32768 + v * 32767)); };
        j->lX = axis(s.lx); j->lY = axis(s.ly); j->lZ = axis(s.rx); j->lRz = axis(s.ry);
        j->lRx = j->lRy = j->rglSlider[0] = j->rglSlider[1] = 32768;
        int h = !!(s.buttons & RIGHT) - !!(s.buttons & LEFT), v = !!(s.buttons & DOWN) - !!(s.buttons & UP);
        static const DWORD pov[3][3] = { { 31500, 0, 4500 }, { 27000, 0xFFFFFFFF, 9000 }, { 22500, 18000, 13500 } };
        j->rgdwPOV[0] = pov[v + 1][h + 1];
        for (int i = 1; i < 4; i++) j->rgdwPOV[i] = 0xFFFFFFFF;
        for (int i = 0; i < 12; i++) j->rgbButtons[i] = s.buttons >> i & 1 ? 0x80 : 0;
        return DI_OK;
    }
    STDMETHOD(GetDeviceData)(DWORD, LPDIDEVICEOBJECTDATA, LPDWORD n, DWORD) { if (n) *n = 0; return DI_OK; }
    STDMETHOD(SetDataFormat)(LPCDIDATAFORMAT) { return DI_OK; }
    STDMETHOD(SetEventNotification)(HANDLE) { return DI_OK; }
    STDMETHOD(SetCooperativeLevel)(HWND, DWORD) { return DI_OK; }
    STDMETHOD(GetObjectInfo)(LPDIDEVICEOBJECTINSTANCEA, DWORD, DWORD) { return DIERR_OBJECTNOTFOUND; }
    STDMETHOD(GetDeviceInfo)(LPDIDEVICEINSTANCEA) { return DIERR_UNSUPPORTED; }
    STDMETHOD(RunControlPanel)(HWND, DWORD) { return DI_OK; }
    STDMETHOD(Initialize)(HINSTANCE, DWORD, REFGUID) { return DI_OK; }
    STDMETHOD(CreateEffect)(REFGUID, LPCDIEFFECT, LPDIRECTINPUTEFFECT*, LPUNKNOWN) { return DIERR_UNSUPPORTED; }
    STDMETHOD(EnumEffects)(LPDIENUMEFFECTSCALLBACKA, void*, DWORD) { return DI_OK; }
    STDMETHOD(GetEffectInfo)(LPDIEFFECTINFOA, REFGUID) { return DIERR_UNSUPPORTED; }
    STDMETHOD(GetForceFeedbackState)(LPDWORD) { return DIERR_UNSUPPORTED; }
    STDMETHOD(SendForceFeedbackCommand)(DWORD) { return DIERR_UNSUPPORTED; }
    STDMETHOD(EnumCreatedEffectObjects)(LPDIENUMCREATEDEFFECTOBJECTSCALLBACK, void*, DWORD) { return DI_OK; }
    STDMETHOD(Escape)(LPDIEFFESCAPE) { return DIERR_UNSUPPORTED; }
    STDMETHOD(Poll)() { return DI_OK; }
    STDMETHOD(SendDeviceData)(DWORD, LPCDIDEVICEOBJECTDATA, LPDWORD, DWORD) { return DIERR_UNSUPPORTED; }
    STDMETHOD(EnumEffectsInFile)(LPCSTR, LPDIENUMEFFECTSINFILECALLBACK, void*, DWORD) { return DIERR_UNSUPPORTED; }
    STDMETHOD(WriteEffectToFile)(LPCSTR, DWORD, LPDIFILEEFFECT, DWORD) { return DIERR_UNSUPPORTED; }
    STDMETHOD(BuildActionMap)(LPDIACTIONFORMATA, LPCSTR, DWORD) { return DIERR_UNSUPPORTED; }
    STDMETHOD(SetActionMap)(LPDIACTIONFORMATA, LPCSTR, DWORD) { return DIERR_UNSUPPORTED; }
    STDMETHOD(GetImageInfo)(LPDIDEVICEIMAGEINFOHEADERA) { return DIERR_UNSUPPORTED; }
};

IDirectInputDevice8A* PadsDevice(int p) { static FakePad pads[2]; pads[p].player = p; return &pads[p]; }

bool PadsEnumerate(LPDIENUMDEVICESCALLBACKA cb, void* ref)
{
    for (int p = 0; p < 2; p++)
    {
        DIDEVICEINSTANCEA d = {}; d.dwSize = sizeof d; d.guidInstance = d.guidProduct = padGuid[p];
        d.dwDevType = DI8DEVTYPE_GAMEPAD | (DI8DEVTYPEGAMEPAD_STANDARD << 8);
        sprintf(d.tszInstanceName, "Controller %d", p + 1); strcpy(d.tszProductName, d.tszInstanceName);
        if (cb(&d, ref) == DIENUM_STOP) break;
    }
    return true;
}
