// btmod: shared runtime-modding core for game1127.dll (the DAoC client).
//
// Feature DLLs (btui_stats_panel, the character select patch, ...) are loaded
// by the launcher's entry hook and change the game by hooking functions at
// addresses found with REA/Ghidra (C:\games\btnew\re-game1127). This header
// turns those addresses into live ones and refuses any client build they were
// not taken from. See docs/runtime-btmod-core.md.
#pragma once

#include <cstdint>
#include <cstring>

namespace btmod
{
using LogFunction = void (*)(const wchar_t* message);

// Writes a line to the debugger and to btmod.log next to game1127.dll.
void Log(const wchar_t* owner, const wchar_t* message);

namespace game
{
// game1127.dll is a PE EXE linked at 0x400000. Every address in the RE dumps
// and in game1127_symbols.generated.h is a VA in that image.
inline constexpr std::uintptr_t kImageBase = 0x00400000U;

// Live module base, or 0 while game1127.dll is not mapped.
std::uintptr_t Base();

// A VA from the RE dumps as a live address (0 while the game is not mapped).
std::uintptr_t Address(std::uintptr_t va);

// True for the one build the symbol table describes (PE TimeDateStamp and
// SizeOfImage). Per-symbol byte checks still guard every patch.
bool IsExpectedBuild();
}  // namespace game

// Reads and writes that survive a bad pointer (structured exceptions).
bool ReadBytes(std::uintptr_t address, void* out, std::size_t size);
bool WriteBytes(std::uintptr_t address, const void* bytes, std::size_t size);

template <typename T>
bool Read(std::uintptr_t address, T* value)
{
    return ReadBytes(address, value, sizeof(T));
}

template <typename T>
T ReadOr(std::uintptr_t address, T fallback)
{
    T value{};
    return Read(address, &value) ? value : fallback;
}

// Follows a chain of pointers: base, then [base]+offsets[0], ... Returns 0 if
// any link is null or unreadable.
std::uintptr_t Follow(std::uintptr_t base, const std::uintptr_t* offsets, std::size_t count);

template <std::size_t N>
std::uintptr_t Follow(std::uintptr_t base, const std::uintptr_t (&offsets)[N])
{
    return Follow(base, offsets, N);
}
}  // namespace btmod
