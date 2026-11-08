// btmod text input: type into an overlay text box while the game has the
// keyboard.
//
// DAoC reads keys through DirectInput, so window messages cannot stop a key
// from also moving the character. While a box is focused, a low-level
// keyboard hook (which runs before DirectInput sees a key) captures every key
// and hands it to the box instead. Focus always ends on Enter, Esc, a call to
// Blur, the game window losing focus, or a stretch with no typing, so the
// keyboard cannot get stuck away from the game.
#pragma once

#include <string>

namespace btmod::text_input
{
enum class Event
{
    None,
    Changed,
    Submitted,  // Enter
    Cancelled,  // Esc, focus lost or timed out
};

// Starts capturing keys into `text` (game thread).
void Focus(const std::string& text);
void Blur();
bool Focused();

// Applies captured keys; call once per frame on the game thread.
Event Update(void* game_window);
const std::string& Text();
// Seconds since focus, for a blinking caret.
double FocusedSeconds();
}  // namespace btmod::text_input
