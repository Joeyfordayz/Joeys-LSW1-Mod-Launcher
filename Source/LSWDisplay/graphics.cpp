// Anti-aliasing, and the text of the FPS counter and clock, for LEGO Star Wars: The Video Game (PC)
//
// WHY SUPERSAMPLING AND NOT MSAA
//   The game doesn't draw its scene to the screen. It draws it into a texture the size of the screen (made at
//   0x0054823C) and puts that on the back buffer as one flat rectangle at the end of the frame (0x0052A110).
//   MSAA on the back buffer, including the kind graphics drivers can force, only smooths the edges of that
//   rectangle. Drawing everything larger and shrinking the finished picture has no such problem, and it smooths
//   textures and thin lines too.
//
// HOW
//   The game sizes everything from its D3DPRESENT_PARAMETERS block, which it reads again after creating the device.
//   The real device is made at the normal size. Then the block is changed to the larger size, and the game is handed
//   a larger surface when it asks for the back buffer. Just before Present that surface is shrunk onto the real one,
//   never by more than half at a time, so every pixel drawn counts equally.
#include "shared.h"
#include <d3d9.h>
#include <math.h>
#include <stdio.h>
#include <string.h>
#include <algorithm>
using std::min; using std::max;

typedef HRESULT (WINAPI* GetBack_t)(IDirect3DDevice9*, UINT, UINT, D3DBACKBUFFER_TYPE, IDirect3DSurface9**);
static GetBack_t realGetBack;
static IDirect3DDevice9* device;            // the one the big picture belongs to; NULL when not in use
static IDirect3DSurface9 *big, *bigDepth, *step[2];
static int steps;
int fpsSize = 50, clockSize = 50;
DWORD fpsColor = 0xFEBE00, clockColor = 0xFEBE00;
float TextScale(int size) { return size < 50 ? 0.4f + size * 0.012f : size / 50.0f; }   // 0% is still readable
int aaSamples;                              // 0, 2, 4, 8 or 16

template <class T> static void Drop(T*& p) { if (p) { p->Release(); p = NULL; } }

HRESULT GetRealBack(IDirect3DDevice9* d, IDirect3DSurface9** out)
{
    return realGetBack ? realGetBack(d, 0, 0, D3DBACKBUFFER_TYPE_MONO, out) : d->GetBackBuffer(0, 0, D3DBACKBUFFER_TYPE_MONO, out);
}

static HRESULT WINAPI MyGetBack(IDirect3DDevice9* d, UINT chain, UINT n, D3DBACKBUFFER_TYPE t, IDirect3DSurface9** out)
{
    if (d != device || !big || chain || n || !out) return realGetBack(d, chain, n, t, out);
    big->AddRef(); *out = big;
    return D3D_OK;
}

static void FreeBig()
{
    Drop(big); Drop(bigDepth); Drop(step[0]); Drop(step[1]);
    steps = 0; device = NULL;
}

static bool MakeBig(IDirect3DDevice9* d, UINT w, UINT h, UINT bw, UINT bh, D3DFORMAT f, const D3DPRESENT_PARAMETERS* pp)
{
    if (FAILED(d->CreateRenderTarget(bw, bh, f, D3DMULTISAMPLE_NONE, 0, FALSE, &big, NULL))) return false;
    if (pp->EnableAutoDepthStencil && FAILED(d->CreateDepthStencilSurface(bw, bh, pp->AutoDepthStencilFormat, D3DMULTISAMPLE_NONE, 0, FALSE, &bigDepth, NULL))) return false;
    for (UINT x = bw, y = bh; x > w * 2 || y > h * 2; )
    {
        x = (x + 1) / 2; y = (y + 1) / 2;
        if (steps == 2 || FAILED(d->CreateRenderTarget(x, y, f, D3DMULTISAMPLE_NONE, 0, FALSE, &step[steps], NULL))) return false;
        steps++;
    }
    return true;
}

// The device was just created or reset at its normal size. Changes pp, the game's own block, to the larger one.
void StartBigPicture(IDirect3DDevice9* d, D3DPRESENT_PARAMETERS* pp)
{
    FreeBig();
    if (!aaSamples) return;
    IDirect3DSurface9* back = NULL; D3DSURFACE_DESC desc; D3DCAPS9 caps;
    if (FAILED(GetRealBack(d, &back))) return;
    back->GetDesc(&desc); d->GetDeviceCaps(&caps); back->Release();
    const UINT w = desc.Width, h = desc.Height;
    for (int n = aaSamples; n >= 2; n /= 2)
    {
        const float k = sqrtf((float)n);
        const UINT bw = (UINT)(w * k + 0.5f) & ~1u, bh = (UINT)(h * k + 0.5f) & ~1u;
        // The game makes several textures of this size besides these surfaces, and stops if one can't be made.
        const UINT needMB = (UINT)((unsigned long long)bw * bh * 40 >> 20), haveMB = d->GetAvailableTextureMem() >> 20;
        if (bw > caps.MaxTextureWidth || bh > caps.MaxTextureHeight) { Log("anti-aliasing x%d: %ux%u is more than the graphics card can draw", n, bw, bh); continue; }
        if (needMB > haveMB) { Log("anti-aliasing x%d: needs about %u MB of graphics memory, %u free", n, needMB, haveMB); continue; }
        if (!MakeBig(d, w, h, bw, bh, desc.Format, pp)) { FreeBig(); Log("anti-aliasing x%d: couldn't make a %ux%u picture", n, bw, bh); continue; }
        Hook((*(void***)d)[18], (void*)MyGetBack, (void**)&realGetBack);
        if (!realGetBack) { FreeBig(); break; }
        device = d;
        d->SetRenderTarget(0, big);
        if (bigDepth) d->SetDepthStencilSurface(bigDepth);
        d->Clear(0, NULL, D3DCLEAR_TARGET, 0xFF000000, 1, 0);
        pp->BackBufferWidth = bw; pp->BackBufferHeight = bh;
        Log("anti-aliasing x%d: drawing at %ux%u, shown at %ux%u", n, bw, bh, w, h);
        return;
    }
    Log("anti-aliasing: off");
}

void ShowBigPicture(IDirect3DDevice9* d)
{
    if (d != device || !big) return;
    IDirect3DSurface9 *back = NULL, *from = big;
    if (FAILED(GetRealBack(d, &back))) return;
    for (int i = 0; i < steps; i++) { d->StretchRect(from, NULL, step[i], NULL, D3DTEXF_LINEAR); from = step[i]; }
    HRESULT hr = d->StretchRect(from, NULL, back, NULL, D3DTEXF_LINEAR);
    static bool told; if (FAILED(hr) && !told) { told = true; Log("anti-aliasing: shrinking the picture failed %08lx", hr); }
    back->Release();
}

// ------------------------------------------------------- FPS counter and clock
// The characters come from the game's own font picture, read from the player's game folder. White there, any color here.

enum { SHEET_W = 512, SHEET_H = 1024, SHEET_USED = 360, ROW_H = 43, CAP_H = 36, DIGITS_TOP = 247, CHARS = 14 };
static WORD sheet[SHEET_USED][SHEET_W];                                          // 4 bits each: alpha, red, green, blue
static const char chars[CHARS + 1] = "0123456789:APM";
static struct { int x, w, top; } glyph[CHARS] = { {}, {}, {}, {}, {}, {}, {}, {}, {}, {}, { 41, 17, 306 }, { 2, 36, 5 }, { 2, 32, 66 }, { 394, 40, 5 } };
struct Letters                                                                   // the font at one size
{
    IDirect3DTexture9* tex; int height, cellH, space, digitW;
    struct { float u0, u1, v1; int w; } cell[CHARS];
};
static Letters fpsLetters, clockLetters;
static IDirect3DStateBlock9* saved;

static bool Blank(int x, int top) { for (int y = 0; y < ROW_H; y++) if (sheet[top + y][x] >> 12) return false; return true; }

static bool ReadFont()
{
    static int state;                                            // 1 read, -1 not available
    if (state) return state > 0;
    state = -1;
    char path[MAX_PATH + 64]; GetModuleFileNameA(NULL, path, MAX_PATH);
    char* end = strrchr(path, '\\'); if (!end) return false;
    strcpy(end + 1, "lego_data\\Stuff\\lego_font_06B.dds");
    FILE* f = fopen(path, "rb"); if (!f) { Log("FPS and clock: the game's font wasn't found, using plain letters"); return false; }
    DWORD h[32];
    bool ok = fread(h, 4, 32, f) == 32 && h[0] == 0x20534444 && h[3] == SHEET_H && h[4] == SHEET_W && h[20] == 0x41 && h[22] == 16 && h[26] == 0xF000
        && !fseek(f, 128, SEEK_SET) && fread(sheet, sizeof sheet, 1, f) == 1;
    fclose(f);
    int n = 0;
    for (int x = 0, from = -1; ok && x < SHEET_W && n < 10; x++)  // digits are separated by empty columns
    {
        const bool ink = !Blank(x, DIGITS_TOP);
        if (ink && from < 0) from = x;
        if (!ink && from >= 0) { glyph[n].x = from; glyph[n].top = DIGITS_TOP; glyph[n++].w = x - from; from = -1; }
    }
    for (int i = 10; n == 10 && i < CHARS; i++)                   // the others have to be exactly where they're expected
        if (Blank(glyph[i].x, glyph[i].top) || !Blank(glyph[i].x - 1, glyph[i].top) || !Blank(glyph[i].x + glyph[i].w, glyph[i].top)) n = 0;
    if (n != 10) { Log("FPS and clock: the game's font isn't the usual one, using plain letters"); return false; }
    state = 1;
    return true;
}

// Shrinks the characters to the exact size they're shown at, so they stay sharp.
static bool MakeLetters(Letters& f, IDirect3DDevice9* d, int screenH, int size, DWORD color)
{
    if (f.tex && f.height == screenH) return true;
    Drop(f.tex);
    const float k = max(13.0f, screenH / 72.0f) * TextScale(size) / CAP_H;    // how tall a digit is
    const int cellH = f.cellH = (int)ceilf(ROW_H * k); auto& cell = f.cell;
    f.space = max(2, (int)(CAP_H * k * 0.45f)); f.digitW = 0;
    int total = 0; for (int i = 0; i < CHARS; i++) { cell[i].w = (int)ceilf(glyph[i].w * k); total += cell[i].w + 2; if (i < 10) f.digitW = max(f.digitW, cell[i].w); }
    int tw = 64, th = 16; while (tw < total) tw *= 2; while (th < cellH) th *= 2;
    D3DLOCKED_RECT l;
    if (FAILED(d->CreateTexture(tw, th, 1, 0, D3DFMT_A8R8G8B8, D3DPOOL_MANAGED, &f.tex, NULL))) return false;
    if (FAILED(f.tex->LockRect(0, &l, NULL, 0))) { Drop(f.tex); return false; }
    for (int y = 0; y < th; y++) memset((BYTE*)l.pBits + y * l.Pitch, 0, tw * 4);
    for (int i = 0, left = 0; i < CHARS; left += cell[i++].w + 2)
    {
        cell[i].u0 = (float)left / tw; cell[i].u1 = (float)(left + cell[i].w) / tw; cell[i].v1 = (float)cellH / th;
        for (int y = 0; y < cellH; y++) for (int x = 0; x < cell[i].w; x++)
        {
            // average of the part of the sheet this pixel covers
            float x0 = x / k, x1 = (x + 1) / k, y0 = y / k, y1 = (y + 1) / k, alpha = 0, light = 0;
            for (int sy = (int)y0; sy < y1 && sy < ROW_H; sy++) for (int sx = (int)x0; sx < x1 && sx < glyph[i].w; sx++)
            {
                const float part = (min(x1, sx + 1.0f) - max(x0, (float)sx)) * (min(y1, sy + 1.0f) - max(y0, (float)sy));
                const WORD p = sheet[glyph[i].top + sy][glyph[i].x + sx];
                const float a = (p >> 12) / 15.0f * part;
                alpha += a; light += a * (p >> 4 & 15) / 15.0f;
            }
            alpha *= k * k; light *= k * k;
            light = min(1.0f, light);
            const DWORD a = (DWORD)(min(1.0f, alpha) * 255 + 0.5f), r = (DWORD)(light * (color >> 16 & 255) + 0.5f), g = (DWORD)(light * (color >> 8 & 255) + 0.5f), b = (DWORD)(light * (color & 255) + 0.5f);
            ((DWORD*)((BYTE*)l.pBits + y * l.Pitch))[left + x] = a << 24 | r << 16 | g << 8 | b;   // already multiplied by alpha
        }
    }
    f.tex->UnlockRect(0);
    f.height = screenH;
    return true;
}

void GraphicsLetGo() { FreeBig(); Drop(saved); }                 // before a reset: these can't outlive it

struct Corner { float x, y, z, w, u, v; };
enum { MAX_TEXT = 16 };

// Adds a line of text and returns where it ends. "fixed" gives all digits the same room, so a clock doesn't wobble.
static int Lay(const Letters& f, const char* text, bool fixed, int x, int top, Corner* v, int& n)
{
    n = 0;
    for (const char* c = text; *c && n < MAX_TEXT * 6; c++)
    {
        const char* at = strchr(chars, *c);
        if (!at) { x += f.space; continue; }
        auto& g = f.cell[at - chars];
        const int room = fixed && at - chars < 10 ? f.digitW : g.w;
        const float l = x + (room - g.w) / 2 - 0.5f, t = top - 0.5f, r = l + g.w, b = t + f.cellH;
        const Corner q[4] = { { l, t, 0, 1, g.u0, 0 }, { r, t, 0, 1, g.u1, 0 }, { l, b, 0, 1, g.u0, g.v1 }, { r, b, 0, 1, g.u1, g.v1 } };
        for (int i : { 0, 1, 2, 2, 1, 3 }) v[n++] = q[i];
        x += room;
    }
    return x;
}

// Draws the clock and then the FPS next to it, or just one of them ("" for none), on the real back buffer after the game
// is done with the frame. False if the font can't be used.
bool DrawCorner(IDirect3DDevice9* d, const char* clock, const char* fps)
{
    if (!ReadFont()) return false;
    IDirect3DSurface9 *back = NULL, *was = NULL, *depth = NULL;
    if (FAILED(GetRealBack(d, &back))) return false;
    D3DSURFACE_DESC desc; back->GetDesc(&desc);
    if ((*clock && !MakeLetters(clockLetters, d, desc.Height, clockSize, clockColor)) || (*fps && !MakeLetters(fpsLetters, d, desc.Height, fpsSize, fpsColor))
        || (!saved && FAILED(d->CreateStateBlock(D3DSBT_ALL, &saved)))) { back->Release(); return false; }

    static Corner v[2][MAX_TEXT * 6];
    int n[2] = {};
    const int edge = max(2, (int)(desc.Height + 160) / 320);
    int x = edge;
    if (*clock) x = Lay(clockLetters, clock, true, x, edge, v[0], n[0]) + 3 * max(clockLetters.space, fpsLetters.space);
    if (*fps) Lay(fpsLetters, fps, false, x, edge, v[1], n[1]);

    saved->Capture();
    d->GetRenderTarget(0, &was); d->GetDepthStencilSurface(&depth);
    d->SetRenderTarget(0, back); d->SetDepthStencilSurface(NULL);   // also sets the viewport to all of it
    d->SetVertexShader(NULL); d->SetPixelShader(NULL);
    d->SetFVF(D3DFVF_XYZRHW | D3DFVF_TEX1);
    d->SetTexture(1, NULL);
    static const DWORD rs[][2] = { { D3DRS_ZENABLE, 0 }, { D3DRS_ZWRITEENABLE, 0 }, { D3DRS_ALPHATESTENABLE, 0 }, { D3DRS_STENCILENABLE, 0 }, { D3DRS_SCISSORTESTENABLE, 0 },
        { D3DRS_CULLMODE, D3DCULL_NONE }, { D3DRS_FILLMODE, D3DFILL_SOLID }, { D3DRS_LIGHTING, 0 }, { D3DRS_FOGENABLE, 0 }, { D3DRS_CLIPPLANEENABLE, 0 }, { D3DRS_SRGBWRITEENABLE, 0 },
        { D3DRS_COLORWRITEENABLE, 15 }, { D3DRS_SEPARATEALPHABLENDENABLE, 0 }, { D3DRS_WRAP0, 0 },
        { D3DRS_ALPHABLENDENABLE, 1 }, { D3DRS_BLENDOP, D3DBLENDOP_ADD }, { D3DRS_SRCBLEND, D3DBLEND_ONE }, { D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA } };
    for (auto& s : rs) d->SetRenderState((D3DRENDERSTATETYPE)s[0], s[1]);
    static const DWORD ts[][2] = { { D3DTSS_COLOROP, D3DTOP_SELECTARG1 }, { D3DTSS_COLORARG1, D3DTA_TEXTURE }, { D3DTSS_ALPHAOP, D3DTOP_SELECTARG1 }, { D3DTSS_ALPHAARG1, D3DTA_TEXTURE },
        { D3DTSS_TEXCOORDINDEX, 0 }, { D3DTSS_TEXTURETRANSFORMFLAGS, D3DTTFF_DISABLE }, { D3DTSS_RESULTARG, D3DTA_CURRENT } };
    for (auto& s : ts) d->SetTextureStageState(0, (D3DTEXTURESTAGESTATETYPE)s[0], s[1]);
    d->SetTextureStageState(1, D3DTSS_COLOROP, D3DTOP_DISABLE); d->SetTextureStageState(1, D3DTSS_ALPHAOP, D3DTOP_DISABLE);
    static const DWORD ss[][2] = { { D3DSAMP_MINFILTER, D3DTEXF_POINT }, { D3DSAMP_MAGFILTER, D3DTEXF_POINT }, { D3DSAMP_MIPFILTER, D3DTEXF_NONE },
        { D3DSAMP_ADDRESSU, D3DTADDRESS_CLAMP }, { D3DSAMP_ADDRESSV, D3DTADDRESS_CLAMP }, { D3DSAMP_SRGBTEXTURE, 0 } };
    for (auto& s : ss) d->SetSamplerState(0, (D3DSAMPLERSTATETYPE)s[0], s[1]);
    const bool scene = SUCCEEDED(d->BeginScene());
    for (int i = 0; i < 2; i++) if (n[i]) { d->SetTexture(0, i ? fpsLetters.tex : clockLetters.tex); d->DrawPrimitiveUP(D3DPT_TRIANGLELIST, n[i] / 3, v[i], sizeof(Corner)); }
    if (scene) d->EndScene();

    if (was) d->SetRenderTarget(0, was);
    d->SetDepthStencilSurface(depth);
    saved->Apply();
    Drop(was); Drop(depth); back->Release();
    return true;
}
