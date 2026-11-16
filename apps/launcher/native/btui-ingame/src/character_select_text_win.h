#pragma once

#include <windows.h>

#include <d3d9.h>

#include <string>

// Text for the character select list, drawn at the window's own resolution
// instead of DAoC's 1024 x 768 bitmap font. Each string is rendered once with
// GDI into an alpha texture (white glyphs, coverage in alpha) and kept until
// the device or the size changes.
namespace btui::character_select_text
{
enum class Face
{
    // Georgia: names and titles.
    Name,
    // Georgia, set a little smaller by the caller: the location line.
    Caption,
    // Georgia: running text.
    Body,
};

struct Rendered
{
    IDirect3DTexture9* texture{};
    int width{};
    int height{};
};

// The texture for `text`, at most `max_width` pixels wide: one line cut with
// an ellipsis, or with `wrap` as many lines as it needs. Empty if it could not
// be made.
Rendered Render(IDirect3DDevice9* device, const std::wstring& text, Face face, int pixel_height,
    int max_width, bool wrap = false);

// Drops every texture; the next Render rebuilds what it needs.
void Clear();
}  // namespace btui::character_select_text
