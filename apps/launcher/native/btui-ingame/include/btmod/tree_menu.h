// btmod tree menu: a Blackthorn tree button at the right end of the Stats
// panel's tab bar that drops down a menu of Blackthorn windows (Craft, Map,
// Items, Standing, Group, ...).
//
// Each entry runs a chat line as if typed, so server commands (/craft,
// /btmap) work. The entries come from
// btmod-menu.txt next to game1127.dll, written with the defaults on first use:
//   Label = /command
// One per line; '#' starts a comment and a line of '-' draws a divider.
#pragma once

#include "btmod/overlay.h"

#include <d3d9.h>

namespace btmod::tree_menu
{
// Once per frame on the game thread, after the interface has drawn.
void Frame(IDirect3DDevice9* device, const overlay::DeviceCalls& calls);
}  // namespace btmod::tree_menu
