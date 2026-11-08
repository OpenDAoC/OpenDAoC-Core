// btmod quest tracker: the quest journal's active quests and objective
// counts, always on screen at the right edge.
//
// Reads the client's journal table (filled by the QuestEntry handler, no
// packet hooks) a few times a second. Click the header to fold the tracker,
// a quest title to fold that quest, Shift+click a title to stop tracking it;
// drag the header to move it. /tracker [show|hide|reset|all|scale <n>].
// Settings live in btmod-quests.txt next to game1127.dll.
#pragma once

#include "btmod/overlay.h"

#include <d3d9.h>

namespace btmod::quest_tracker
{
// Registers /tracker. Call once, after chat::Install.
void Install();
// Reads, lays out and draws the tracker; call once per frame after the
// interface draws.
void Frame(IDirect3DDevice9* device, const overlay::DeviceCalls& calls);
}  // namespace btmod::quest_tracker
