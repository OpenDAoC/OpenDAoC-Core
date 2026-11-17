// Legacy (Shrouded Isles) spell and style icons for game1127.dll.
#pragma once

#include "btmod/game.h"

namespace btui::legacy_icons
{
// Hooks the icon composer and the icons.csv loader. Call before the game
// reads its startup tables (the launcher's entry hook does). False when the
// client differs from the one the addresses were taken from; then nothing is
// changed.
bool Install(btmod::LogFunction log);
}  // namespace btui::legacy_icons
