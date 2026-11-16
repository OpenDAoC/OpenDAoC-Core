#pragma once

// DAoC's character select screen, made to fit the window and given a rested
// bar under each character.
//
// Layout: the client lays character select out in a 1024 x 768 UI space and
// stretches it over the whole window, so on a wide window everything is wide
// and flat. The UI pass of the character select frame is drawn into a centred
// 4:3 viewport instead (the 3D scene keeps the whole window), and the cursor
// the game reads is mapped into that viewport so its hit-testing matches.
//
// Rested bars: the server writes how full each character's rested pool will be
// at its next login into bytes of the character overview (FC) record that
// client 1.127 reads but never uses (PacketLib1126.WriteRestedBar). The record
// reader's one call is redirected so those bytes are kept by character name,
// and the bars are drawn under each character's second line after the UI pass.
namespace btui::character_select
{
using LogFunction = void (*)(const wchar_t*);

// Patches the call sites and the GetCursorPos import. Every byte is checked
// first; on a mismatch nothing is changed and the stock screen is kept.
bool Install(LogFunction log);
}  // namespace btui::character_select
