// btmod quick-chat wheel: hold a key, flick the mouse toward a slot, let go,
// and the slot's line runs as if typed ("/g Incoming!", "/wave"). Pages and the
// key come from btmod-quickchat.txt next to game1127.dll, written with
// defaults on first use and reloaded when it changes.
#pragma once

#include "btmod/overlay.h"

#include <string>

namespace btmod::quickchat
{
// Once per frame on the game thread, after the interface has drawn.
void Frame(IDirect3DDevice9* device, const overlay::DeviceCalls& calls);

// Runs a line as if the player had typed it. Game thread only.
bool RunLine(const std::string& line);

// For btmod-ui.cmd: open the wheel on a page, point at a slot, and release
// (runs the slot), without the keyboard.
void DebugOpen(int page, int slot);
void DebugRelease();
}  // namespace btmod::quickchat
