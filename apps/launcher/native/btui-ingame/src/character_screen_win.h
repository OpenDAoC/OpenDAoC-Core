#pragma once

#include <windows.h>

#include <d3d9.h>

#include <utility>
#include <vector>

// What the classic pregame screens (character select, realm select, character
// creation) share: screen-space quads drawn into DAoC's frame with every
// device state put back, the centred 4:3 rectangle the 1024 x 768 UI is fitted
// into, and the original (2001) arch background laid out on any window.
namespace btui::character_screen
{
constexpr float kZoomPerWidth = 0.15f;
constexpr float kMaxZoom = 1.12f;
constexpr float kZoomCropTop = 1.0f;
constexpr float kWallZone = 0.3f;
constexpr float kEdgeDarkening = 0.55f;
// The backdrop (the Shrouded Isles night) is drawn at the art's scale behind
// the archway's opening (its left edge in the 800 x 600 art) to the art's
// right edge, starting from this share of its width: the moon in the archway.
constexpr float kOpeningLeft = 518.0f;
constexpr float kBackdropU0 = 0.55f;
constexpr D3DCOLOR kBackdropTint = 0xFFB8B8B8U;

constexpr DWORD kVertexFvf = D3DFVF_XYZRHW | D3DFVF_DIFFUSE | D3DFVF_TEX1;

struct Vertex
{
    float x;
    float y;
    float z;
    float rhw;
    D3DCOLOR colour;
    float u;
    float v;
};

// Quads drawn in one go: untextured ones (bars, in vertex colour) first, then
// each texture tinted by its vertex colour.
struct DrawList
{
    std::vector<Vertex> plain;
    std::vector<std::pair<IDirect3DBaseTexture9*, std::vector<Vertex>>> textured;
};

// Where the UI pass of the frame being drawn goes, as fractions of the window:
// the largest centred rectangle with the UI's own aspect.
struct UiArea
{
    float left{};
    float top{};
    float width{1.0f};
    float height{1.0f};
};

struct Frustum
{
    float left{};
    float right{};
    float top{};
    float bottom{};
    bool operator==(const Frustum&) const = default;
};

template <typename T>
bool ReadGame(std::uintptr_t address, T* value)
{
    __try
    {
        *value = *reinterpret_cast<const T*>(address);
        return true;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return false;
    }
}

template <typename T>
void WriteGame(std::uintptr_t address, const T& value)
{
    __try
    {
        *reinterpret_cast<T*>(address) = value;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
    }
}

void AppendQuad(std::vector<Vertex>& vertices, float left, float top, float right, float bottom,
    D3DCOLOR colour, float u0 = 0.0f, float v0 = 0.0f, float u1 = 1.0f, float v1 = 1.0f);
// Quads in screen pixels (XYZRHW), each texture tinted by its vertex colour.
void Draw(IDirect3DDevice9* device, const DrawList& list, DWORD filter);
// The largest centred rectangle with the UI's aspect, as fractions of `viewport`.
UiArea FitArea(const D3DVIEWPORT9& viewport, int ui_width, int ui_height);
// How far the window reaches past the 4:3 rectangle on each side, in UI pixels.
float StageSide(const UiArea& area, int ui_width);
// How far the arch art is zoomed in on this window (1 on a 4:3 one).
float Zoom(const UiArea& area);
float ArtLeftShare(const UiArea& area, float zoom);
// A point of the 800 x 600 arch art, as a share of the fitted rectangle.
float ArtShareX(float art_x, float zoom, const UiArea& area);
float ArtShareY(float art_y, float zoom);
// The arch, its wall carried to the window's left edge and the night behind
// its opening, filling `viewport`.
void DrawBackground(IDirect3DDevice9* device, const D3DVIEWPORT9& viewport, const UiArea& area);
}  // namespace btui::character_screen
