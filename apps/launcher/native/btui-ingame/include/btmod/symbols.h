// Kinds of game1127 symbols. The table itself is generated from
// tools/game1127/symbols.tsv into game1127_symbols.generated.h by
// tools/game1127/gen_symbols.py, which copies each symbol's bytes out of the
// real game1127.dll so the patcher can refuse a build that differs.
#pragma once

#include <cstddef>
#include <cstdint>

namespace btmod
{
inline constexpr std::size_t kMaxSignatureBytes = 16;

// The first bytes of a function. Hooking one rewrites at least 5 of them.
struct FunctionSymbol
{
    const char* name;
    std::uintptr_t va;
    std::uint8_t bytes[kMaxSignatureBytes];
    std::uint8_t size;
};

// A `call rel32` (E8) or `call [abs32]` (FF 15) instruction inside a function.
// Redirecting one changes a single caller, not the callee.
struct CallSiteSymbol
{
    const char* name;
    std::uintptr_t va;
    std::uintptr_t target;  // the callee VA (E8) or the pointer slot VA (FF 15)
    std::uint8_t bytes[kMaxSignatureBytes];
    std::uint8_t size;
};

// Any other code range patched in place, checked byte for byte.
struct CodeSymbol
{
    const char* name;
    std::uintptr_t va;
    std::uint8_t bytes[kMaxSignatureBytes];
    std::uint8_t size;
};

// A global variable, singleton slot or vtable. Not checked: its contents change.
struct DataSymbol
{
    const char* name;
    std::uintptr_t va;
};
}  // namespace btmod
