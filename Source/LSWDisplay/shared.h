// Things both halves of LSWDisplay.dll use.
#pragma once
#define WIN32_LEAN_AND_MEAN
#define _WIN32_WINNT 0x0601
#include <windows.h>
#define DIRECTINPUT_VERSION 0x0800
#include <dinput.h>

void Log(const char* f, ...);
void Hook(void* target, void* mine, void** real);

typedef HRESULT (WINAPI* InputCreate_t)(HINSTANCE, DWORD, REFIID, void**, IUnknown*);
extern InputCreate_t realInputCreate;

// ---- pads.cpp
// What an input display needs to know. The game's copy of this DLL keeps it in shared memory (PADS_SHARED) while
// it runs, because a GameCube adapter can only be read by one program.
struct PadView { int here, kind; float lx, ly, rx, ry, lt, rt; DWORD buttons; };   // kind: 0 Xbox, 1 PlayStation, 2 GameCube
#define PADS_SHARED "Local\\JoeysLSW1Launcher.Pads"
struct PadSettings { int on, automatic, stick, deadzone, dpad; };   // stick: 0 fixed, 1 DXTweak style, 2 original
extern PadSettings padCfg;
extern const GUID padGuid[2];                                  // the two controllers the game is shown
void* ShareMemory(const char* name, DWORD size);               // that the launcher can read, NULL if it can't be made
void PadsCalibrate(const char* text);                           // before PadsStart
void PadsShare();                                             // makes the shared memory; the game only
void PadsStart(HINSTANCE self);                                // starts reading controllers
void PadsHookGame();                                           // automatic layout; call once the game's code is unpacked
bool PadsEnumerate(LPDIENUMDEVICESCALLBACKA cb, void* ref);
IDirectInputDevice8A* PadsDevice(int player);

// ---- progress.cpp
void ProgressStart();

// ---- keys.cpp
void KeysStart();

// ---- volume.cpp
void VolumeStart();

// ---- graphics.cpp
struct IDirect3DDevice9; struct IDirect3DSurface9; struct _D3DPRESENT_PARAMETERS_;
extern int fpsSize, clockSize;                                 // in percent, 50 = normal
extern DWORD fpsColor, clockColor;                             // 0xRRGGBB
float TextScale(int size);
extern int aaSamples;                                          // 0 = no anti-aliasing
void StartBigPicture(IDirect3DDevice9* d, _D3DPRESENT_PARAMETERS_* pp);
void ShowBigPicture(IDirect3DDevice9* d);
void GraphicsLetGo();
bool DrawCorner(IDirect3DDevice9* d, const char* clock, const char* fps);
HRESULT GetRealBack(IDirect3DDevice9* d, IDirect3DSurface9** out);
