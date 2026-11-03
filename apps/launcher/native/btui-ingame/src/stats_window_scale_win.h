#pragma once

#include <windows.h>

#include <optional>

// Player-chosen scale for DAoC's Stats/inventory panel: the native inventory
// page, the XML tab bar across its top and the XML pages of the other tabs.
//
// The panel is not laid out at a new size. Every quad it submits is drawn with
// a scaled world transform, and the cursor DAoC reads for its mouse handling is
// mapped back into the panel's unscaled rectangle, so the native layout,
// hit-testing and drag and drop keep working on the original coordinates.
//
// All coordinates here are DAoC UI pixels: the space window positions are kept
// in, which is the game's configured resolution rather than the Win32 client.
namespace btui::stats_window
{
using LogFunction = void (*)(const wchar_t*);

constexpr float kMinimumScale = 1.0f;
constexpr float kMaximumScale = 3.0f;

struct Layout
{
    // Where DAoC believes the panel is, and its unscaled size.
    RECT native{};
    // Where it is drawn: it grows from its top-left corner, and the whole
    // rectangle is kept on screen.
    RECT drawn{};
    float scale{1.0f};
};

// IDirect3DDevice9 methods the scaled panel draws through.
struct DeviceMethods
{
    void* set_sampler_state{};
    void* set_texture{};
    void* set_pixel_shader{};
};

// Installs the draw, render, device and cursor hooks. MinHook must be
// initialized.
bool Install(LogFunction log, const DeviceMethods& device_methods);

// Closes the frame whose window draws were just recorded. Call once per
// presented frame, after the game has drawn its UI.
void EndFrame();

// The panel as the last complete frame drew it, if it drew it at all.
std::optional<Layout> VisibleLayout();

// Whether the panel is the topmost window under `ui`.
bool IsTopmostAt(POINT ui);

// The resize grip in the drawn panel's top-right corner.
RECT GripRect(const Layout& layout);

SIZE UiSize();
POINT ClientToUi(HWND window, POINT client);

float Scale();
// Applies a scale immediately, clamped to the limits and to the screen.
void SetScale(float scale);
void SaveScale();
}  // namespace btui::stats_window
