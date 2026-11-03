#pragma once

#include <windows.h>
#include <d3d9.h>

// Sharp text for the scaled Stats panel.
//
// DAoC composites a native window in software: its bitmap fonts blit glyphs
// into the window's RGBA image, which is then sliced into 128x128 tile
// textures. Scaling those tiles can only enlarge 1x pixels. This keeps a
// high-resolution copy of the inventory window's image instead: pixels the game
// changes are copied in enlarged, and every DrawText into the window is drawn
// again with a TrueType font at the same glyph positions. While the scaled
// panel draws, its tiles are given textures cut from that copy.
namespace btui::stats_window_text
{
using LogFunction = void (*)(const wchar_t*);

// Hooks the bitmap font's DrawText. MinHook must be initialized.
bool Install(LogFunction log);

// Brings the high-resolution copy up to date for `factor` (its pixels per
// window pixel) and uploads changed tiles. Call before the panel draws.
void PrepareFrame(IDirect3DDevice9* device, int factor);

// The high-resolution texture for a tile batch's geometry, if it has one.
IDirect3DTexture9* TextureFor(void* geometry);

// The XML pages' Arial font atlases at `factor` (stats_window_fonts_win.cpp).
void PrepareFonts(IDirect3DDevice9* device, int factor);

// The high-resolution atlas for a quad batch drawing text in an Arial font.
IDirect3DTexture9* FontTextureFor(void* batch);
}  // namespace btui::stats_window_text
