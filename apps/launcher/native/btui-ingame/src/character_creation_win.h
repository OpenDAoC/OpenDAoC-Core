#pragma once

#include "character_screen_win.h"

// DAoC's character creation drawn as the classic (Shrouded Isles) screen: one
// page, race, class and sex down the left, the attributes down the right, the
// character in the middle in front of the original (2001) arch, and the words
// in the SI lettering on SI's button plates.
//
// Client 1.127 creates a character in two steps of one screen object
// ([0xf9387c]): race, class, sex and name (state 4, one window), then face,
// size and attributes (state 5, a customize window with the attributes window
// over it). Both steps are drawn with the same classic layout; what a step
// cannot change is shown but greyed, and on the second step clicking the race,
// class or sex goes back to the first. The game's windows still draw and
// hit-test, unseen: their controls are moved under the classic words each
// frame, and the cursor is mapped into the centred 4:3 rectangle the UI pass
// is drawn into, as on character select.
namespace btui::character_creation
{
using LogFunction = void (*)(const wchar_t*);

// Patches the creation frame's call sites and the customize window's command
// slot. Every byte is checked first; on a mismatch nothing is changed.
bool Install(LogFunction log);

// Character select is showing: the next creation or customize screen opens
// on the whole figure, describing its race.
void Forget();

// While creation is open: the rectangle the game's cursor is mapped into.
bool CursorArea(character_screen::UiArea* area);
}  // namespace btui::character_creation
