// btmod tree menu: a Blackthorn tree button at the right end of the Stats
// panel's tab bar that drops down a menu of Blackthorn windows (Craft, Map,
// Items, Standing, Group, ...).
//
// Off unless btmod-menu.txt next to game1127.dll has the line "enabled = on"
// (read once, at startup). While off, nothing is drawn and the tabs stay where
// the skin put them.
//
// Each entry runs a chat line as if typed, so server commands (/craft,
// /btmap) work. The same file lists the entries, replacing the defaults:
//   Label = /command
// One per line; '#' starts a comment and a line of '-' draws a divider.
#pragma once

#include "btmod/overlay.h"

#include <d3d9.h>

#include <optional>

namespace btmod::tree_menu
{
// Where the Stats panel's tab bar is drawn this frame, UI space.
struct PanelPlacement
{
    float left{};
    float top{};
    float scale{1.0f};
};

// Once per frame on the game thread, after the interface has drawn. panel is
// empty when the Stats panel isn't drawn.
void Frame(IDirect3DDevice9* device, const overlay::DeviceCalls& calls, std::optional<PanelPlacement> panel);
}  // namespace btmod::tree_menu
