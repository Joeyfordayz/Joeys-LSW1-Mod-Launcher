// The launcher's volume slider. It sets the game's own volume in Windows, the one in the volume mixer, so it covers
// music, effects and videos alike.
//
// LSW_VOLUME is the volume to start with, 0 to 100. It's left alone if nobody has ever moved the slider.
// While the launcher is open it keeps the slider's position in shared memory, which is followed live.
#include "shared.h"
#include <mmdeviceapi.h>
#include <audiopolicy.h>
#include <stdlib.h>
#include <algorithm>
using std::min; using std::max;

#define VOLUME_SHARED "Local\\JoeysLSW1Launcher.Volume"
static const GUID kEnumerator = { 0xBCDE0395, 0xE52F, 0x467C, { 0x8E, 0x3D, 0xC4, 0x57, 0x92, 0x91, 0x69, 0x2E } };
static const GUID kIEnumerator = { 0xA95664D2, 0x9614, 0x4F35, { 0xA7, 0x46, 0xDE, 0x8D, 0xB6, 0x36, 0x17, 0xE6 } };
static const GUID kIManager = { 0xBFA971F1, 0x4D5E, 0x40BB, { 0x93, 0x5E, 0x96, 0x70, 0x39, 0xBF, 0xBE, 0xE4 } };

static int volume = -1;

// What the slider says now: 0 to 100, or -1 if the launcher is closed or the slider was never moved.
static int Slider()
{
    int v = -1;
    if (HANDLE h = OpenFileMappingA(FILE_MAP_READ, FALSE, VOLUME_SHARED))
    {
        if (void* p = MapViewOfFile(h, FILE_MAP_READ, 0, 0, sizeof v)) { v = *(int*)p - 1; UnmapViewOfFile(p); }   // 0 means not set
        CloseHandle(h);
    }
    return v >= 0 && v <= 100 ? v : -1;
}

static DWORD WINAPI VolumeThread(void*)
{
    HMODULE ole = LoadLibraryA("ole32.dll");
    auto init = (HRESULT (WINAPI*)(void*, DWORD))GetProcAddress(ole, "CoInitializeEx");
    auto create = (HRESULT (WINAPI*)(REFCLSID, IUnknown*, DWORD, REFIID, void**))GetProcAddress(ole, "CoCreateInstance");
    auto release = (void (WINAPI*)(void*))GetProcAddress(ole, "CoTaskMemFree");
    if (!init || !create || !release) return 0;
    init(NULL, COINIT_MULTITHREADED);
    IMMDeviceEnumerator* all = NULL;
    HRESULT hr = create(kEnumerator, NULL, CLSCTX_ALL, kIEnumerator, (void**)&all);
    if (FAILED(hr)) { Log("volume: not available (%08lX)", hr); return 0; }

    WCHAR on[256] = L""; int set = -1; bool told = false;        // the device and volume that were set last
    for (int n = 0; ; n++, Sleep(50))
    {
        const int s = Slider();
        if (s >= 0) volume = s;
        if (volume < 0 || (volume == set && n % 40)) continue;    // every 2 seconds, see if the sound moved to another device
        IMMDevice* dev = NULL; WCHAR* id = NULL;
        if (FAILED(all->GetDefaultAudioEndpoint(eRender, eConsole, &dev))) { Sleep(1000); continue; }   // nothing to play sound on
        if (SUCCEEDED(dev->GetId(&id)) && (volume != set || wcsncmp(id, on, 255)))
        {
            IAudioSessionManager* m = NULL; ISimpleAudioVolume* v = NULL;
            hr = dev->Activate(kIManager, CLSCTX_ALL, NULL, (void**)&m);
            if (SUCCEEDED(hr)) hr = m->GetSimpleAudioVolume(NULL, FALSE, &v);   // everything this program plays
            if (SUCCEEDED(hr)) hr = v->SetMasterVolume(volume / 100.0f, NULL);
            if (!told) { told = true; Log(SUCCEEDED(hr) ? "volume: %d%%" : "volume: couldn't be set to %d%% (%08lX)", volume, hr); }
            set = volume; lstrcpynW(on, id, 255);
            if (v) v->Release();
            if (m) m->Release();
        }
        if (id) release(id);
        dev->Release();
    }
}

void VolumeStart()
{
    char v[8] = "";
    GetEnvironmentVariableA("LSW_VOLUME", v, sizeof v);
    if (v[0]) volume = max(0, min(100, atoi(v)));
    if (HANDLE t = CreateThread(NULL, 0, VolumeThread, NULL, 0, NULL)) CloseHandle(t);
}
