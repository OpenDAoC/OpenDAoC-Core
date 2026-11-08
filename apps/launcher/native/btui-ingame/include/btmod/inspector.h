// btmod UI inspector: devtools for the DAoC interface.
//
// Ctrl+Shift+F12 toggles it. While on, the window and control under the
// pointer are outlined and labelled with their name, ids and rect, and every
// other control of that window is traced faintly. Ctrl+Shift+F11 copies a
// btmod::ui snippet that reaches the hovered element to the clipboard.
//
// btmod-ui.cmd also drives it: `inspect on`, `inspect off`, and
// `inspect at <x> <y>` to probe a fixed UI point instead of the pointer.
#pragma once

#include "btmod/overlay.h"

#include <d3d9.h>

namespace btmod::ui::inspector
{
using DeviceCalls = overlay::DeviceCalls;

// Once per frame on the game thread, after the interface has drawn: reads the
// hotkeys and, while on, draws the overlay.
void Frame(IDirect3DDevice9* device, const DeviceCalls& calls);

void SetEnabled(bool enabled);
bool Enabled();
// Probe a fixed UI-space point (tests, screenshots); Follow() returns to the pointer.
void PinAt(int x, int y);
void Follow();
}  // namespace btmod::ui::inspector
