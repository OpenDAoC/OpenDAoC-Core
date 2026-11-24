// btmod monster corpses: a monster's body stays on the ground and can be
// right-clicked.
//
// The stock client lays a monster down only when the server removes it as dead
// (0xA2 RemoveObject, type 0): the NPC becomes a client-only corpse (object
// kind 7) whose server id is zeroed, which fades after 20 s and can't be
// interacted with. The Blackthorn server leaves a separate "body" NPC for a
// monster (for players who have not discovered its species) and, right after creating it, removes it as dead with a marker
// appended to the packet (magic "BTNC" + seconds to stay, big-endian). For a
// marked removal this feature:
// - lets the game turn the NPC into its corpse as usual (same death, same
//   look), then puts the server id back on it;
// - keeps the corpse's timer from running out until the seconds are up, after
//   which it sinks into the ground the stock way (a marked removal with 0
//   seconds ends it early);
// - lets a right-click on such a corpse select it and send the normal 0x7A
//   interact (the server digs through it, as /dig does);
// - shows a shovel cursor while the mouse is over one;
// - drops the old corpse when the server creates the same id again (the
//   client's id lookup skips corpses, so the new NPC would stand beside it).
// Stock clients ignore the marker: they show the usual 20 s corpse.
// See docs/runtime-monster-corpses.md.
#pragma once

#include "btmod/game.h"

struct IDirect3DDevice9;

namespace btmod::monster_corpse
{
// Patches the client. Game thread or before the game starts.
bool Install(LogFunction log);

// The weather pass paints settled snow and wet ground over the finished world,
// which would bury the bodies' sparkles. While it does (game thread, each
// frame), the sparkles are collected instead of drawn, and the pass draws them
// after the ground (device thread).
void DeferSparks(bool defer);
void DrawDeferredSparks(IDirect3DDevice9* device);
}  // namespace btmod::monster_corpse
