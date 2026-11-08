// btmod inventory tools: sort, stack, tidy and search the backpack.
//
// Chat commands (handled in the client, never sent):
//   /sort [type|name|level|quality]   sort the backpack (locked slots stay)
//   /stack                            merge part stacks of the same item
//   /tidy                             close the gaps, keeping the order
//   /find <words>                     highlight matches; /find alone clears
//   /sort stop                        stop a running sort
// The inventory page also gets a toolbar with the same actions; middle-click
// a backpack slot to lock or unlock it.
//
// Every move is a normal PlayerMoveItem request, sent one at a time after the
// server has answered the last, so the server stays in charge of the result.
#pragma once

#include "btmod/inventory_plan.h"
#include "btmod/overlay.h"
#include "btmod/ui.h"

#include <optional>
#include <set>
#include <string>
#include <vector>

namespace btmod::inventory
{
// Registers the chat commands. Call once, after chat::Install.
void Install();

// Once per frame on the game thread, after the interface has drawn.
void Frame(IDirect3DDevice9* device, const overlay::DeviceCalls& calls);

// The backpack as the client last heard it from the server.
std::vector<Item> ReadBackpack();

// Starts a job; false (with a chat line saying why) if one is running.
bool StartSort(SortMode mode);
bool StartStack();
bool StartTidy();
void Stop();
void SetSearch(const std::string& query);  // also reports the match count in chat
void SetSearchQuiet(const std::string& query);
const std::string& Search();
bool Busy();

// Where the Stats panel is drawn, for features that scale it: UI point p in
// the panel is drawn at drawn + (p - native) * scale. Without one the panel is
// drawn where it is.
struct PanelTransform
{
    float native_left{};
    float native_top{};
    float drawn_left{};
    float drawn_top{};
    float scale{1.0f};
};
using PanelTransformSource = std::optional<PanelTransform> (*)();
void SetPanelTransformSource(PanelTransformSource source);
// The Stats panel's transform this frame, if it is drawn. native_left/top is
// the tab bar's top-left corner, which every page of the panel shares.
std::optional<PanelTransform> StatsPanelTransform();
// Where the Stats panel is drawn this frame, UI space (scaled size), if shown.
std::optional<ui::Rect> DrawnStatsPanel();

// Locked backpack slots (kept in btmod-inventory.txt next to game1127.dll).
std::set<int>& Locked();
void ToggleLock(int slot);
}  // namespace btmod::inventory
