// LSWDisplay.dll - resolution, window, widescreen, frame limiter, FPS counter and clock
// for LEGO Star Wars: The Video Game (PC)
//
// Loaded by the launcher before the game runs any code. Settings arrive in the LSW_DISPLAY
// environment variable:
//   custom;width;height;mode;black;fill;wide;limit;showfps;background;top;center;x;y;fpssize;clock;clocksize;fpscolor;clockcolor
//   custom   1 = change the display, 0 = leave the game's own display alone (only limit, showfps and clock are used)
//   mode     0 borderless, 1 window, 2 fullscreen
//   limit    frames per second, 0 = no limit
//   background  1 = keep running while another window is in use (not in fullscreen)
//   top      0 normal, 1 above everything only while playing, 2 always above everything
//   center   1 = borderless picture centered, 0 = its top left corner goes at x,y on the desktop
//   fpssize  size of the FPS counter in percent, 50 = normal
//   clock    0 = off, 1 = hours and minutes, 2 = seconds too; clocksize is like fpssize
//   fpscolor, clockcolor  0xRRGGBB as a decimal number
// Controller settings arrive in LSW_PAD and are handled in pads.cpp.
// LSW_AA is the amount of anti-aliasing (2, 4, 8 or 16), handled in graphics.cpp.
// LSW_PROGRESS = 1 shares the save's progress, see progress.cpp.
// LSW_VOLUME is the game's volume, handled in volume.cpp.
// LSW_NODXDIAG = 1 skips the hardware check.
//
// HOW IT WORKS
//   The game describes its screen to Direct3D in a D3DPRESENT_PARAMETERS block that is also its own
//   record of the resolution (0x03053A40 in the EU exe). It re-reads width and height from there right
//   after creating the device. So changing that block on its way into CreateDevice/Reset is enough:
//   viewport, depth buffer, render targets and 2D scaling all follow, with nothing to patch.
//
// FRAME RATE
//   The game never counts a frame as shorter than 1/60 s (clamp at 0x0052A700), so above 60 FPS it plays
//   faster than normal. It asks for no vsync and no limiter of its own was found. The limit here is
//   whatever the player chose, including none.
//   Timing is done in whole ticks on purpose: Direct3D 9 drops the x87 unit to 24-bit precision, which is
//   too coarse for clock values and made an early version of this file hold 61 FPS when asked for 60.
//
// RUNNING IN THE BACKGROUND
//   The game stops when it gets WM_ACTIVATE saying it lost focus, so it isn't told. Its sounds are made
//   "global" so Windows doesn't mute them, and keyboard and mouse read as idle while it isn't in front.
//   Controllers keep working, as the game itself asks for.
//
// WIDESCREEN
//   The 3D view's shape is one number, height/width (0.75 = 4:3), kept in the current camera. The game sets it once at
//   the start, but cutscenes, menus and parts of the HUD bring cameras of their own with 0.75 in them. So it's set
//   again every time a camera is put to use, right before the game reads it. HUD items are then
//   moved so each keeps its original distance from the screen edge. With s = how many times wider
//   than 4:3 the screen is:
//        items placed in view space:    x' = x + (s - 1)
//        items placed in screen space:  x' = 1 - (1 - x) / s
//   Every location is checked for its original contents first and skipped if it doesn't match.
//   Thanks to AuToMaNiAk005, whose widescreen tool showed which HUD values matter.
//
// HARDWARE CHECK
//   Every time it starts, the game asks DxDiag about the graphics card, which can take seconds. It carries
//   on fine without an answer, so with LSW_NODXDIAG it's told that DxDiag isn't installed.
#include "shared.h"
#include <d3d9.h>
#include <mmsystem.h>
#include <dsound.h>
#include <stdio.h>
#include <stdlib.h>
#include <stdarg.h>
#include <math.h>
#include <algorithm>
#include "MinHook.h"
using std::min; using std::max;

enum { BORDERLESS = 0, WINDOWED = 1, FULLSCREEN = 2 };
static struct { UINT w, h; int custom, mode, black, fill, wide, limit, showFps, background, top, center, x, y, clock; } cfg;

static HWND  gameWnd, picture;      // picture: child window used when the rest of the screen is blacked out
static WNDPROC gameProc;
static RECT  wndRect, picRect;      // where the window goes; where the picture goes inside it
static bool  ownWindow, vsyncLimits;   // vsyncLimits: a fullscreen mode already runs at exactly the chosen limit
static char  logPath[MAX_PATH * 2];

void Log(const char* f, ...)
{
    if (!logPath[0]) return;
    FILE* o = fopen(logPath, "a");
    if (!o) return;
    va_list a; va_start(a, f); vfprintf(o, f, a); va_end(a);
    fputc('\n', o); fclose(o);
}

// ------------------------------------------------------------------ window

static LRESULT CALLBACK PictureProc(HWND h, UINT m, WPARAM w, LPARAM l)
{
    if (m == WM_NCHITTEST) return HTTRANSPARENT;   // clicks belong to the game's window
    if (m == WM_ERASEBKGND) return 1;
    return DefWindowProcA(h, m, w, l);
}

static bool InFront() { return GetForegroundWindow() == gameWnd; }

static void Restack(HWND after) { SetWindowPos(gameWnd, after, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER); }

// Shortly after losing focus, once Windows has settled on the new front window: step down so the
// taskbar shows again, and go behind that window rather than on top of it.
static void CALLBACK StepDown(HWND h, UINT, UINT_PTR id, DWORD)
{
    KillTimer(h, id);
    HWND front = GetForegroundWindow();
    if (front == gameWnd) return;
    bool ordinary = front && !(GetWindowLongA(front, GWL_EXSTYLE) & WS_EX_TOPMOST);
    Restack(HWND_NOTOPMOST);
    if (ordinary) Restack(front);
}

static LRESULT CALLBACK WindowProc(HWND h, UINT m, WPARAM w, LPARAM l)
{
    if (ownWindow) switch (m)
    {
    case WM_SETCURSOR:
        // The game hides the cursor everywhere, even over its own title bar. Only hide it over the
        // picture, and only while playing.
        if (LOWORD(l) == HTCLIENT && InFront()) { SetCursor(NULL); return TRUE; }
        return DefWindowProcA(h, m, w, l);
    case WM_ACTIVATE:
        if (LOWORD(w) != WA_INACTIVE) { if (cfg.top == 1) Restack(HWND_TOPMOST); }
        else
        {
            if (cfg.top == 1) SetTimer(h, 0x4C53, 60, StepDown);
            if (cfg.background) return DefWindowProcA(h, m, w, l);
        }
        break;
    case WM_ERASEBKGND:
    {
        RECT r; GetClientRect(h, &r);
        FillRect((HDC)w, &r, (HBRUSH)GetStockObject(BLACK_BRUSH));
        return 1;
    }
    case WM_WINDOWPOSCHANGING:                     // nothing else may move or resize the borderless window
        if (cfg.mode == BORDERLESS && !IsIconic(h))
        {
            WINDOWPOS* p = (WINDOWPOS*)l;
            if (!(p->flags & SWP_NOMOVE) && p->x > -30000) { p->x = wndRect.left; p->y = wndRect.top; }
            if (!(p->flags & SWP_NOSIZE) && p->x > -30000) { p->cx = wndRect.right - wndRect.left; p->cy = wndRect.bottom - wndRect.top; }
        }
        break;
    case WM_SYSCOMMAND:                            // no screensaver or monitor sleep mid-game
        if ((w & 0xFFF0) == SC_SCREENSAVE || (w & 0xFFF0) == SC_MONITORPOWER) return 0;
        break;
    }
    return CallWindowProcA(gameProc, h, m, w, l);
}

// Largest w x h of the picture's shape that fits; only grows past 1:1 when asked to.
static void FitPicture(int areaW, int areaH, bool grow, int* w, int* h)
{
    double k = min((double)areaW / cfg.w, (double)areaH / cfg.h);
    if (k > 1 && !grow) k = 1;
    *w = max(1, (int)(cfg.w * k + 0.5)); *h = max(1, (int)(cfg.h * k + 0.5));
}

static HWND SetUpWindow()
{
    if (!gameProc) gameProc = (WNDPROC)SetWindowLongA(gameWnd, GWL_WNDPROC, (LONG)WindowProc);
    ownWindow = false;                             // let our own moves through

    MONITORINFO mi = { sizeof mi };
    const bool placed = cfg.mode == BORDERLESS && !cfg.center;
    POINT corner = { cfg.x, cfg.y };
    GetMonitorInfoA(placed ? MonitorFromPoint(corner, MONITOR_DEFAULTTONEAREST) : MonitorFromWindow(gameWnd, MONITOR_DEFAULTTOPRIMARY), &mi);
    int w, h;
    DWORD style = WS_POPUP | WS_VISIBLE | WS_CLIPCHILDREN;

    if (cfg.mode == WINDOWED)
    {
        style = WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX | WS_VISIBLE | WS_CLIPCHILDREN;
        RECT frame = { 0, 0, 0, 0 };
        AdjustWindowRect(&frame, style, FALSE);
        int fw = frame.right - frame.left, fh = frame.bottom - frame.top;
        int aw = mi.rcWork.right - mi.rcWork.left, ah = mi.rcWork.bottom - mi.rcWork.top;
        FitPicture(aw - fw, ah - fh, false, &w, &h);
        wndRect.left = mi.rcWork.left + (aw - w - fw) / 2; wndRect.top = mi.rcWork.top + (ah - h - fh) / 2;
        wndRect.right = wndRect.left + w + fw; wndRect.bottom = wndRect.top + h + fh;
    }
    else
    {
        RECT m = mi.rcMonitor;
        int mw = m.right - m.left, mh = m.bottom - m.top;
        FitPicture(mw, mh, cfg.fill != 0, &w, &h);
        int x = (mw - w) / 2, y = (mh - h) / 2;
        if (placed)                                // where asked, but always fully on the screen
        {
            x = max(0, min(cfg.x - (int)m.left, mw - w));
            y = max(0, min(cfg.y - (int)m.top, mh - h));
        }
        if (cfg.black) { wndRect = m; SetRect(&picRect, x, y, x + w, y + h); }
        else SetRect(&wndRect, m.left + x, m.top + y, m.left + x + w, m.top + y + h);
    }

    SetWindowLongA(gameWnd, GWL_STYLE, style);
    SetWindowLongA(gameWnd, GWL_EXSTYLE, 0);
    HWND level = cfg.top == 2 || (cfg.top == 1 && InFront()) ? HWND_TOPMOST : HWND_NOTOPMOST;
    SetWindowPos(gameWnd, level, wndRect.left, wndRect.top, wndRect.right - wndRect.left, wndRect.bottom - wndRect.top, SWP_FRAMECHANGED | SWP_SHOWWINDOW);

    HWND target = gameWnd;
    if (cfg.mode == BORDERLESS && cfg.black)
    {
        if (!picture)
        {
            WNDCLASSA c = {}; c.lpfnWndProc = PictureProc; c.hInstance = GetModuleHandleA(NULL); c.lpszClassName = "LSWPicture";
            RegisterClassA(&c);
            picture = CreateWindowExA(WS_EX_NOPARENTNOTIFY, "LSWPicture", "", WS_CHILD | WS_VISIBLE, 0, 0, 1, 1, gameWnd, NULL, c.hInstance, NULL);
        }
        SetWindowPos(picture, HWND_TOP, picRect.left, picRect.top, picRect.right - picRect.left, picRect.bottom - picRect.top, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        target = picture;
    }
    ownWindow = true;
    InvalidateRect(gameWnd, NULL, TRUE);
    Log("window %ld,%ld %ldx%ld, picture %dx%d%s", wndRect.left, wndRect.top, wndRect.right - wndRect.left, wndRect.bottom - wndRect.top, w, h, target == picture ? " on black" : "");
    return target;
}

// -------------------------------------------------------------- widescreen

static bool Readable(const void* p, SIZE_T n)
{
    MEMORY_BASIC_INFORMATION m;
    if (!VirtualQuery(p, &m, sizeof m) || m.State != MEM_COMMIT || (m.Protect & (PAGE_NOACCESS | PAGE_GUARD))) return false;
    return (BYTE*)p + n <= (BYTE*)m.BaseAddress + m.RegionSize;
}

static bool Poke(DWORD at, const void* data, SIZE_T n)
{
    DWORD old;
    if (!VirtualProtect((void*)at, n, PAGE_EXECUTE_READWRITE, &old)) return false;
    memcpy((void*)at, data, n);
    VirtualProtect((void*)at, n, old, &old);
    FlushInstructionCache(GetCurrentProcess(), (void*)at, n);
    return true;
}

static float hudText;       // screen-space x for the stud counter text
static int   textWidth;     // virtual width text is laid out in (640 on a 4:3 screen)

struct Release
{
    const char* name;
    DWORD aspect;                       // operand of: mov [aspect], 0.75
    struct { DWORD at; float was; bool view; } hud[5];
    DWORD counterText, textDivisor;     // operands of: fld [hud x], fidiv [640]
    DWORD camera;                       // mov ecx, [aspect], after a camera has been copied in and before it's used
};
static const Release releases[] = {
    { "EU", 0x0052A839, { { 0x772A78, 0.685f, false }, { 0x772A80, 0.65f, true }, { 0x772A88, 0.61f, false }, { 0x772A94, 0.65f, true }, { 0x772AB0, 0.775f, true } }, 0x004807FF, 0x00535EBF, 0x004B37C8 },
    { "US", 0x00529DB9, { { 0x770A60, 0.685f, false }, { 0x770A68, 0.65f, true }, { 0x770A70, 0.61f, false }, { 0x770A7C, 0.65f, true }, { 0x770A98, 0.775f, true } }, 0x03B3C9EC, 0x03B3C0FB, 0x004B3168 },
};

// Replaces "mov ecx, [aspect]" with a call that sets it first.
static bool FixCameras(DWORD at, DWORD aspect, float shape)
{
    BYTE was[6] = { 0x8B, 0x0D };
    memcpy(was + 2, &aspect, 4);
    if (!Readable((void*)at, 6) || memcmp((void*)at, was, 6)) return false;
    BYTE* c = (BYTE*)VirtualAlloc(NULL, 32, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
    if (!c) return false;
    c[0] = 0xC7; c[1] = 0x05; memcpy(c + 2, &aspect, 4); memcpy(c + 6, &shape, 4);   // mov dword [aspect], shape
    memcpy(c + 10, was, 6); c[16] = 0xC3;                                            // mov ecx, [aspect]; ret
    BYTE call[6] = { 0xE8, 0, 0, 0, 0, 0x90 };
    DWORD rel = (DWORD)c - (at + 5); memcpy(call + 1, &rel, 4);
    return Poke(at, call, 6);
}

static void ApplyWidescreen()
{
    static bool done;
    if (done || !cfg.custom || !cfg.wide) return;
    done = true;
    const float s = (float)cfg.w / cfg.h * 0.75f, shape = (float)cfg.h / cfg.w, normal = 0.75f;
    for (const Release& r : releases)
    {
        if (!Readable((void*)(r.aspect - 6), 10) || *(WORD*)(r.aspect - 6) != 0x05C7 || memcmp((void*)r.aspect, &normal, 4)) continue;
        const bool cameras = FixCameras(r.camera, *(DWORD*)(r.aspect - 4), shape);
        Poke(r.aspect, &shape, 4);
        int hud = 0;
        for (auto& i : r.hud)
        {
            if (!Readable((void*)i.at, 4) || fabsf(*(float*)i.at - i.was) > 0.0001f) continue;
            float x = i.view ? i.was + (s - 1) : 1 - (1 - i.was) / s;
            hud += Poke(i.at, &x, 4);
        }
        int text = 0;
        DWORD* op = (DWORD*)r.counterText;
        if (Readable(op, 4) && *op == r.hud[4].at)
        {
            hudText = 1 - (1 - r.hud[4].was) / s;
            float* p = &hudText; text += Poke(r.counterText, &p, 4);
        }
        op = (DWORD*)r.textDivisor;
        if (Readable(op, 4) && Readable((void*)*op, 4) && *(int*)*op == 640)
        {
            textWidth = (int)(640 * s + 0.5f);
            int* p = &textWidth; text += Poke(r.textDivisor, &p, 4);
        }
        Log("widescreen: %s release, shape %.4f, HUD %d/5, text %d/2, cameras %s", r.name, shape, hud, text, cameras ? "yes" : "no");
        return;
    }
    Log("widescreen: this version of the game isn't recognised, so the picture shape was left alone");
}

// ------------------------------------------------------------- frame pacing

static void HoldFrame()
{
    static LARGE_INTEGER freq;
    static LONGLONG next, rest;                    // rest: the part of a tick lost to rounding, carried over
    static HANDLE timer;
    LARGE_INTEGER now;
    if (!freq.QuadPart)
    {
        QueryPerformanceFrequency(&freq);
        timeBeginPeriod(1);
        timer = CreateWaitableTimerExW(NULL, NULL, 0x2 /* high resolution, Windows 10 1803+ */, TIMER_ALL_ACCESS);
        if (!timer) timer = CreateWaitableTimerW(NULL, FALSE, NULL);
    }
    const LONGLONG frame = freq.QuadPart / cfg.limit;
    QueryPerformanceCounter(&now);
    next += frame;
    rest += freq.QuadPart % cfg.limit;
    if (rest >= cfg.limit) { rest -= cfg.limit; next++; }
    if (next < now.QuadPart - frame || next > now.QuadPart + 2 * frame) { next = now.QuadPart; return; } // running late (loading): start afresh
    LONGLONG spare = (next - now.QuadPart) * 10000000 / freq.QuadPart - 15000; // sleep until 1.5 ms before, then spin
    if (spare > 0 && timer)
    {
        LARGE_INTEGER due; due.QuadPart = -spare;
        if (SetWaitableTimer(timer, &due, 0, NULL, NULL, FALSE)) WaitForSingleObject(timer, 250);
    }
    do { YieldProcessor(); QueryPerformanceCounter(&now); } while (now.QuadPart < next);
}

// ------------------------------------------------------- FPS counter and clock

// Only for when the game's own font can't be read (see DrawCorner in graphics.cpp).
// Characters are drawn as small filled rectangles with Clear(), so no textures, shaders or render
// states of the game are touched and there is nothing to recreate when the device resets.
static void DrawPlain(IDirect3DDevice9* d, const char* clock, const char* fps)
{
    static const char known[] = "0123456789:APM";
    static const BYTE font[14][7] = {           // 5 wide, 7 tall, top row first
        { 14,17,19,21,25,17,14 }, { 4,12,4,4,4,4,14 }, { 14,17,1,2,4,8,31 }, { 31,2,4,2,1,17,14 }, { 2,6,10,18,31,2,2 },
        { 31,16,30,1,1,17,14 }, { 6,8,16,30,17,17,14 }, { 31,1,2,4,8,8,8 }, { 14,17,17,14,17,17,14 }, { 14,17,17,15,1,2,12 },
        { 0,4,4,0,4,4,0 }, { 14,17,17,31,17,17,17 }, { 30,17,17,30,16,16,16 }, { 17,27,21,21,17,17,17 } };
    IDirect3DSurface9 *back = NULL, *was = NULL;
    if (FAILED(GetRealBack(d, &back))) return;
    d->GetRenderTarget(0, &was);
    D3DSURFACE_DESC desc; back->GetDesc(&desc);
    D3DVIEWPORT9 view; RECT scissor; DWORD scissorOn = FALSE;
    d->GetViewport(&view); d->GetScissorRect(&scissor); d->GetRenderState(D3DRS_SCISSORTESTENABLE, &scissorOn);
    if (was != back) d->SetRenderTarget(0, back);
    D3DVIEWPORT9 full = { 0, 0, desc.Width, desc.Height, 0, 1 };
    d->SetViewport(&full);
    if (scissorOn) d->SetRenderState(D3DRS_SCISSORTESTENABLE, FALSE);

    static D3DRECT text[512], outline[512]; int n = 0, at = 0, first = 0;
    for (int part = 0; part < 2; part++)
    {
        const char* s = part ? fps : clock;
        const int px = max(1, (int)((max(2, (int)(desc.Height + 200) / 400) + 1) * TextScale(part ? fpsSize : clockSize) / 2)), edge = max(1, px / 2);
        for (; *s; s++, at += px * 6)
        {
            const char* k = strchr(known, *s); if (!k) continue;
            for (int y = 0; y < 7; y++)
                for (int x = 0; x < 5 && n < 512; x++)
                {
                    BYTE row = font[k - known][y];
                    if (!(row >> (4 - x) & 1)) continue;
                    int from = x; while (x < 4 && (row >> (3 - x) & 1)) x++;   // one rectangle per run
                    int left = at + px * (3 + from), top = px * (3 + y), right = at + px * (3 + x + 1);
                    text[n] = { left, top, right, top + px };
                    outline[n++] = { left - edge, top - edge, right + edge, top + px + edge };
                }
        }
        if (at) at += px * 12;
        if (!part) first = n;                                     // the rest is the FPS counter
    }
    if (n) d->Clear(n, outline, D3DCLEAR_TARGET, 0xFF000000, 1, 0);   // with no rectangles it would clear everything
    if (first) d->Clear(first, text, D3DCLEAR_TARGET, 0xFF000000 | clockColor, 1, 0);
    if (n > first) d->Clear(n - first, text + first, D3DCLEAR_TARGET, 0xFF000000 | fpsColor, 1, 0);

    if (was && was != back) d->SetRenderTarget(0, was);
    d->SetViewport(&view); d->SetScissorRect(&scissor);
    if (scissorOn) d->SetRenderState(D3DRS_SCISSORTESTENABLE, scissorOn);
    if (was) was->Release();
    back->Release();
}

// The time of day, in 12 or 24 hours as set in Windows.
static void ReadClock(char* out)
{
    static char full[4];
    if (!full[0] && !GetLocaleInfoA(LOCALE_USER_DEFAULT, LOCALE_ITIME, full, sizeof full)) full[0] = '1';
    SYSTEMTIME t; GetLocalTime(&t);
    const bool h24 = full[0] == '1';
    out += sprintf(out, h24 ? "%02d:%02d" : "%d:%02d", h24 ? t.wHour : (t.wHour + 11) % 12 + 1, t.wMinute);
    if (cfg.clock == 2) out += sprintf(out, ":%02d", t.wSecond);
    if (!h24) strcpy(out, t.wHour < 12 ? " AM" : " PM");
}

static void ShowCorner(IDirect3DDevice9* d)
{
    static LARGE_INTEGER freq, start, now;
    static int frames, shown = -1;
    if (!freq.QuadPart) { QueryPerformanceFrequency(&freq); QueryPerformanceCounter(&start); }
    QueryPerformanceCounter(&now);
    frames++;
    if (now.QuadPart - start.QuadPart >= freq.QuadPart / 2)       // refreshed twice a second
    {
        const LONGLONG took = now.QuadPart - start.QuadPart;
        shown = (int)((frames * freq.QuadPart + took / 2) / took);
        start = now; frames = 0;
    }
    char fps[12] = "", clock[16] = "";
    if (cfg.showFps && shown >= 0) sprintf(fps, "%d", shown);
    if (cfg.clock) ReadClock(clock);
    if ((fps[0] || clock[0]) && !DrawCorner(d, clock, fps)) DrawPlain(d, clock, fps);
}

// ---------------------------------------------------------------- Direct3D

typedef IDirect3D9* (WINAPI* Create9_t)(UINT);
typedef HRESULT (WINAPI* CreateDevice_t)(IDirect3D9*, UINT, D3DDEVTYPE, HWND, DWORD, D3DPRESENT_PARAMETERS*, IDirect3DDevice9**);
typedef HRESULT (WINAPI* Reset_t)(IDirect3DDevice9*, D3DPRESENT_PARAMETERS*);
typedef HRESULT (WINAPI* Present_t)(IDirect3DDevice9*, const RECT*, const RECT*, HWND, const RGNDATA*);
static Create9_t realCreate9; static CreateDevice_t realCreateDevice; static Reset_t realReset; static Present_t realPresent;

// Refresh rate to use at this size: the one matching the frame limit if the monitor has it, otherwise
// the fastest. -1 if the monitor doesn't have the size.
static int FindRefresh(IDirect3D9* d3d, UINT adapter, D3DFORMAT f)
{
    int best = -1; UINT n = d3d->GetAdapterModeCount(adapter, f);
    for (UINT i = 0; i < n; i++)
    {
        D3DDISPLAYMODE m;
        if (FAILED(d3d->EnumAdapterModes(adapter, f, i, &m)) || m.Width != cfg.w || m.Height != cfg.h) continue;
        if (cfg.limit && m.RefreshRate && abs((int)m.RefreshRate - cfg.limit) <= 1) return m.RefreshRate;
        best = max(best, (int)m.RefreshRate);
    }
    return best;
}

static void Adjust(IDirect3D9* d3d, UINT adapter, D3DPRESENT_PARAMETERS* pp)
{
    if (cfg.mode == FULLSCREEN)
    {
        D3DFORMAT f = pp->BackBufferFormat == D3DFMT_A8R8G8B8 ? D3DFMT_X8R8G8B8 : pp->BackBufferFormat;
        int hz = FindRefresh(d3d, adapter, f);
        if (hz >= 0)
        {
            pp->BackBufferWidth = cfg.w; pp->BackBufferHeight = cfg.h;
            pp->Windowed = FALSE; pp->FullScreen_RefreshRateInHz = hz;
            // Vsync only where it can't hold the game below the chosen rate.
            pp->PresentationInterval = cfg.limit && hz >= cfg.limit - 1 ? D3DPRESENT_INTERVAL_ONE : D3DPRESENT_INTERVAL_IMMEDIATE;
            vsyncLimits = cfg.limit && abs(hz - cfg.limit) <= 1;
            Log("fullscreen %ux%u at %d Hz", cfg.w, cfg.h, hz);
            return;
        }
        Log("the monitor has no %ux%u fullscreen mode, using borderless", cfg.w, cfg.h);
        cfg.mode = BORDERLESS;
    }
    pp->BackBufferWidth = cfg.w; pp->BackBufferHeight = cfg.h;
    pp->hDeviceWindow = SetUpWindow();
    pp->Windowed = TRUE;
    pp->FullScreen_RefreshRateInHz = 0;
    pp->PresentationInterval = D3DPRESENT_INTERVAL_IMMEDIATE;   // Windows prevents tearing in a window
    vsyncLimits = false;
}

static HRESULT WINAPI MyPresent(IDirect3DDevice9* d, const RECT* a, const RECT* b, HWND w, const RGNDATA* r)
{
    static bool first = true;
    if (first) { first = false; Log("first frame shown"); }
    ShowBigPicture(d);
    if (cfg.showFps || cfg.clock) ShowCorner(d);
    if (cfg.limit && !vsyncLimits) HoldFrame();
    return realPresent(d, a, b, w, r);
}

static UINT plainW, plainH, toldW, toldH;   // the size the device really has, and the size the game thinks it has
static void Begin(IDirect3DDevice9* d, D3DPRESENT_PARAMETERS* pp)
{
    plainW = pp->BackBufferWidth; plainH = pp->BackBufferHeight;
    StartBigPicture(d, pp);
    toldW = pp->BackBufferWidth; toldH = pp->BackBufferHeight;
}

static HRESULT WINAPI MyReset(IDirect3DDevice9* d, D3DPRESENT_PARAMETERS* pp)
{
    GraphicsLetGo();
    if (!pp) return realReset(d, pp);
    if (pp->BackBufferWidth == toldW && pp->BackBufferHeight == toldH) { pp->BackBufferWidth = plainW; pp->BackBufferHeight = plainH; }
    IDirect3D9* d3d = NULL;
    if (cfg.custom && pp && SUCCEEDED(d->GetDirect3D(&d3d)))
    {
        D3DDEVICE_CREATION_PARAMETERS c = {}; d->GetCreationParameters(&c);
        Adjust(d3d, c.AdapterOrdinal, pp);
        d3d->Release();
    }
    HRESULT hr = realReset(d, pp);
    if (FAILED(hr)) Log("Reset failed %08lx", hr); else Begin(d, pp);
    return hr;
}

void Hook(void* target, void* mine, void** real)
{
    if (!*real && MH_CreateHook(target, mine, real) == MH_OK) MH_EnableHook(target);
}

static HRESULT WINAPI MyCreateDevice(IDirect3D9* d3d, UINT adapter, D3DDEVTYPE type, HWND focus, DWORD flags, D3DPRESENT_PARAMETERS* pp, IDirect3DDevice9** out)
{
    if (!pp || !focus) return realCreateDevice(d3d, adapter, type, focus, flags, pp, out);
    const D3DPRESENT_PARAMETERS asked = *pp;
    gameWnd = focus;
    Log("game asked for %ux%u, windowed=%d, refresh %u, format %d, interval %x", pp->BackBufferWidth, pp->BackBufferHeight, pp->Windowed, pp->FullScreen_RefreshRateInHz, pp->BackBufferFormat, pp->PresentationInterval);
    if (cfg.custom) Adjust(d3d, adapter, pp);
    GraphicsLetGo();
    HRESULT hr = realCreateDevice(d3d, adapter, type, focus, flags, pp, out);
    if (FAILED(hr) && cfg.custom)
    {
        Log("CreateDevice failed %08lx at %ux%u, using the game's own settings", hr, cfg.w, cfg.h);
        ownWindow = vsyncLimits = false; cfg.custom = 0;
        *pp = asked;
        hr = realCreateDevice(d3d, adapter, type, focus, flags, pp, out);
    }
    if (FAILED(hr)) { Log("CreateDevice failed %08lx", hr); return hr; }
    Log("device created at %ux%u", pp->BackBufferWidth, pp->BackBufferHeight);
    void** v = *(void***)*out;
    Hook(v[16], (void*)MyReset, (void**)&realReset);
    Hook(v[17], (void*)MyPresent, (void**)&realPresent);
    PadsHookGame();
    ApplyWidescreen();                             // the game's code is unpacked by now
    Begin(*out, pp);
    return hr;
}

static IDirect3D9* WINAPI MyCreate9(UINT v)
{
    IDirect3D9* d3d = realCreate9(v);
    if (d3d) Hook((*(void***)d3d)[16], (void*)MyCreateDevice, (void**)&realCreateDevice);
    return d3d;
}

// ------------------------------------------------- sound and input in the background

typedef HRESULT (WINAPI* SoundCreate_t)(LPCGUID, IDirectSound8**, IUnknown*);
typedef HRESULT (WINAPI* SoundBuffer_t)(IDirectSound8*, LPCDSBUFFERDESC, IDirectSoundBuffer**, IUnknown*);
typedef HRESULT (WINAPI* InputDevice_t)(IDirectInput8A*, REFGUID, IDirectInputDevice8A**, IUnknown*);
typedef HRESULT (WINAPI* InputState_t)(IDirectInputDevice8A*, DWORD, void*);
static SoundCreate_t realSoundCreate; static SoundBuffer_t realSoundBuffer;
typedef HRESULT (WINAPI* InputEnum_t)(IDirectInput8A*, DWORD, LPDIENUMDEVICESCALLBACKA, void*, DWORD);
InputCreate_t realInputCreate; static InputEnum_t realInputEnum; static InputDevice_t realInputDevice; static InputState_t realInputState;

static HRESULT WINAPI MySoundBuffer(IDirectSound8* ds, LPCDSBUFFERDESC want, IDirectSoundBuffer** out, IUnknown* u)
{
    if (!want || (want->dwFlags & DSBCAPS_PRIMARYBUFFER) || want->dwSize > sizeof(DSBUFFERDESC)) return realSoundBuffer(ds, want, out, u);
    DSBUFFERDESC d; memcpy(&d, want, want->dwSize);
    d.dwFlags = (d.dwFlags & ~DSBCAPS_STICKYFOCUS) | DSBCAPS_GLOBALFOCUS;
    HRESULT hr = realSoundBuffer(ds, &d, out, u);
    return SUCCEEDED(hr) ? hr : realSoundBuffer(ds, want, out, u);
}

static HRESULT WINAPI MySoundCreate(LPCGUID g, IDirectSound8** out, IUnknown* u)
{
    HRESULT hr = realSoundCreate(g, out, u);
    if (SUCCEEDED(hr) && out && *out) Hook((*(void***)*out)[3], (void*)MySoundBuffer, (void**)&realSoundBuffer);
    return hr;
}

// The game also hides the cursor from its main loop. Ignore that unless the mouse is over the picture.
typedef HCURSOR (WINAPI* SetCursor_t)(HCURSOR);
static SetCursor_t realSetCursor;
static HCURSOR WINAPI MySetCursor(HCURSOR c)
{
    if (!c && ownWindow)
    {
        POINT p; RECT r;
        GetCursorPos(&p); ScreenToClient(gameWnd, &p); GetClientRect(gameWnd, &r);
        if (!InFront() || !PtInRect(&r, p)) return GetCursor();
    }
    return realSetCursor(c);
}

static HRESULT WINAPI MyInputState(IDirectInputDevice8A* d, DWORD size, void* data)
{
    HRESULT hr = realInputState(d, size, data);
    // Keyboard (256 bytes) and mouse (16 or 20) belong to whatever window is being used
    if (cfg.custom && cfg.background && data && gameWnd && (size == 256 || size == sizeof(DIMOUSESTATE) || size == sizeof(DIMOUSESTATE2)) && !InFront()) memset(data, 0, size);
    return hr;
}

static HRESULT WINAPI MyInputDevice(IDirectInput8A* di, REFGUID g, IDirectInputDevice8A** out, IUnknown* u)
{
    for (int p = 0; p < 2; p++) if (padCfg.on && IsEqualGUID(g, padGuid[p])) { *out = PadsDevice(p); return DI_OK; }
    HRESULT hr = realInputDevice(di, g, out, u);
    if (SUCCEEDED(hr) && out && *out) Hook((*(void***)*out)[9], (void*)MyInputState, (void**)&realInputState);
    return hr;
}

static HRESULT WINAPI MyInputEnum(IDirectInput8A* di, DWORD type, LPDIENUMDEVICESCALLBACKA cb, void* ref, DWORD flags)
{
    if (padCfg.on && type == DI8DEVCLASS_GAMECTRL && cb) { PadsEnumerate(cb, ref); return DI_OK; }
    return realInputEnum(di, type, cb, ref, flags);
}

static HINSTANCE thisDll;
static HRESULT WINAPI MyInputCreate(HINSTANCE i, DWORD v, REFIID id, void** out, IUnknown* u)
{
    HRESULT hr = realInputCreate(i, v, id, out, u);
    if (SUCCEEDED(hr) && out && *out && IsEqualGUID(id, IID_IDirectInput8A))
    {
        Hook((*(void***)*out)[3], (void*)MyInputDevice, (void**)&realInputDevice);
        if (padCfg.on) { Hook((*(void***)*out)[4], (void*)MyInputEnum, (void**)&realInputEnum); PadsStart(thisDll); }
    }
    return hr;
}

static void HookSoundAndInput()
{
    HMODULE s = GetModuleHandleA("dsound.dll"), i = GetModuleHandleA("dinput8.dll");
    const bool background = cfg.custom && cfg.background && cfg.mode != FULLSCREEN;
    void* a = s && background ? (void*)GetProcAddress(s, "DirectSoundCreate8") : NULL;
    void* b = i && (background || padCfg.on) ? (void*)GetProcAddress(i, "DirectInput8Create") : NULL;
    if (a) Hook(a, (void*)MySoundCreate, (void**)&realSoundCreate);
    if (b) Hook(b, (void*)MyInputCreate, (void**)&realInputCreate);
    if (background) Log("background: sound %s, input %s", realSoundCreate ? "ready" : "not found", realInputCreate ? "ready" : "not found");
}

// --------------------------------------------------------- hardware check

typedef HRESULT (WINAPI* CoCreate_t)(REFCLSID, IUnknown*, DWORD, REFIID, void**);
static CoCreate_t realCoCreate;
static HRESULT WINAPI MyCoCreate(REFCLSID c, IUnknown* outer, DWORD ctx, REFIID id, void** out)
{
    static const GUID dxdiag = { 0xA65B8071, 0x3BFE, 0x4213, { 0x9A, 0x5B, 0x49, 0x1D, 0xA4, 0x46, 0x1C, 0xA7 } };
    if (!IsEqualGUID(c, dxdiag)) return realCoCreate(c, outer, ctx, id, out);
    if (out) *out = NULL;
    Log("DxDiag skipped");
    return REGDB_E_CLASSNOTREG;
}

// -------------------------------------------------------------------- start

// Without this, display scaling makes Windows lie about the screen size and blur the picture.
static void UseRealPixels()
{
    HMODULE u = GetModuleHandleA("user32.dll");
    typedef BOOL (WINAPI* Ctx)(HANDLE); typedef BOOL (WINAPI* Old)(void);
    Ctx ctx = (Ctx)(void*)GetProcAddress(u, "SetProcessDpiAwarenessContext");
    if (ctx && (ctx((HANDLE)-4) || ctx((HANDLE)-3))) return;
    Old old = (Old)(void*)GetProcAddress(u, "SetProcessDPIAware");
    if (old) old();
}

BOOL WINAPI DllMain(HINSTANCE self, DWORD why, LPVOID)
{
    if (why != DLL_PROCESS_ATTACH) return TRUE;
    DisableThreadLibraryCalls(self);
    thisDll = self;
    char s[256] = "";
    GetEnvironmentVariableA("LSW_DISPLAY", s, sizeof s);
    if (!s[0]) return TRUE;                                       // opened by the launcher for its Controller tab
    if (sscanf(s, "%d;%u;%u;%d;%d;%d;%d;%d;%d;%d;%d;%d;%d;%d;%d;%d;%d;%lu;%lu", &cfg.custom, &cfg.w, &cfg.h, &cfg.mode, &cfg.black, &cfg.fill, &cfg.wide, &cfg.limit, &cfg.showFps,
               &cfg.background, &cfg.top, &cfg.center, &cfg.x, &cfg.y, &fpsSize, &cfg.clock, &clockSize, &fpsColor, &clockColor) != 19 ||
        fpsSize < 0 || fpsSize > 100 || clockSize < 0 || clockSize > 100 || fpsColor > 0xFFFFFF || clockColor > 0xFFFFFF ||
        cfg.limit < 0 || cfg.limit > 1000 ||
        cfg.w < 320 || cfg.h < 240 || cfg.w > 16384 || cfg.h > 16384) return FALSE;
    char pads[64] = "";
    GetEnvironmentVariableA("LSW_PAD", pads, sizeof pads);        // on;automatic;stick;deadzone;dpad
    if (sscanf(pads, "%d;%d;%d;%d;%d", &padCfg.on, &padCfg.automatic, &padCfg.stick, &padCfg.deadzone, &padCfg.dpad) != 5) padCfg.on = 0;
    padCfg.deadzone = max(0, min(50, padCfg.deadzone));
    char aa[8] = "";
    GetEnvironmentVariableA("LSW_AA", aa, sizeof aa);
    aaSamples = atoi(aa);
    if (aaSamples != 2 && aaSamples != 4 && aaSamples != 8 && aaSamples != 16) aaSamples = 0;
    char dx[4] = "";
    GetEnvironmentVariableA("LSW_NODXDIAG", dx, sizeof dx);
    if (!GetEnvironmentVariableA("LSW_DISPLAY_LOG", logPath, sizeof logPath)) logPath[0] = 0;
    if (logPath[0]) DeleteFileA(logPath);

    HMODULE d3d9 = GetModuleHandleA("d3d9.dll");
    void* create = d3d9 ? (void*)GetProcAddress(d3d9, "Direct3DCreate9") : NULL;
    if (!create || MH_Initialize() != MH_OK) return FALSE;
    if (cfg.custom) UseRealPixels();
    Hook(create, (void*)MyCreate9, (void**)&realCreate9);
    Log("LSWDisplay 1.3.1: %s", s);
    if (cfg.custom) Hook((void*)GetProcAddress(GetModuleHandleA("user32.dll"), "SetCursor"), (void*)MySetCursor, (void**)&realSetCursor);
    if (dx[0] == '1')
    {
        HMODULE ole = GetModuleHandleA("ole32.dll");
        void* co = ole ? (void*)GetProcAddress(ole, "CoCreateInstance") : NULL;
        if (co) Hook(co, (void*)MyCoCreate, (void**)&realCoCreate);
        Log(realCoCreate ? "DxDiag: will be skipped" : "DxDiag: couldn't be turned off");
    }
    static char cal[4096]; if (GetEnvironmentVariableA("LSW_CAL", cal, sizeof cal) < sizeof cal) PadsCalibrate(cal);
    if (padCfg.on) PadsShare();
    VolumeStart();
    ProgressStart();
    KeysStart();
    HookSoundAndInput();
    return realCreate9 != NULL;
}
