#pragma once

#include <windows.h>

#include <d3d9.h>

// The classic character select art, built into the DLL
// (character_select_art.rc, made by resources/character_select/make_art.py):
// the original (2001) background, a stone wall and archway (1600 x 1200, RGBA,
// the archway's opening see-through), the Shrouded Isles night seen through
// it, and for PLAY, OPTIONS, QUIT and Delete Character a strip of four states
// (normal, highlighted, lit, pressed) with the word cut out (alpha), and
// "Choose Realm" made to match.
namespace btui::character_select_art
{
enum class Image
{
    Background = 101,
    Play = 102,
    Options = 103,
    Quit = 104,
    Delete = 105,
    Backdrop = 106,
    Realm = 107,
    RealmScreen = 108,
    RealmEmblems = 109,
    Moons = 110,
    // Character creation (resources/character_creation/make_art.py).
    CreationPlate = 111,
    CreationGlyphs = 112,
    CreationStatWords = 113,
    CreationBigWords = 114,
    CreationStatButtons = 115,
    CreationBackground = 116,
    CreationWords = 117,
    Customize = 118,
};

struct Texture
{
    IDirect3DTexture9* texture{};
    // The image's own size, and the power-of-two texture it sits in (top left).
    int width{};
    int height{};
    int texture_width{};
    int texture_height{};
};

// The image as a texture on `device`, made on first use.
Texture Get(IDirect3DDevice9* device, Image image);

// Drops every texture; the next Get rebuilds what it needs.
void Clear();
}  // namespace btui::character_select_art
