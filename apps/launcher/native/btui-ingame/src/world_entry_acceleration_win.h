#pragma once

#include <iostream>
#include "draw_distance_patch_win.h"
#include "world_entry_payload.generated.h"

namespace bt_world_entry {
// A signature mismatch is safe to skip. Once installation starts, the
// caller must dispose of a failed child before it can run any game code.
inline bool apply_startup(HANDLE process) {
    using bt_draw_distance::decode;
    using bt_draw_distance::matches;
    using bt_draw_distance::write_verified;
    for (const auto& hook : hooks) {
        if (!matches(process, hook.address, decode(hook.expected))) {
            std::wcerr << L"World-entry acceleration skipped for incompatible client code.\n";
            return true;
        }
    }

    auto code = decode(code_hex);
    auto* code_memory = VirtualAllocEx(process, nullptr, code.size(),
        MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE);
    auto* data_memory = VirtualAllocEx(process, nullptr, data_size,
        MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE);
    if (!code_memory || !data_memory) return false;
    const auto code_address = reinterpret_cast<std::uintptr_t>(code_memory);
    const auto data_address = reinterpret_cast<std::uintptr_t>(data_memory);
    if (code_address > 0xffffffffULL || data_address > 0xffffffffULL ||
        code.size() - 1 > 0xffffffffULL - code_address ||
        data_size - 1 > 0xffffffffULL - data_address) return false;
    const auto code32 = static_cast<std::uint32_t>(code_address);
    const auto data32 = static_cast<std::uint32_t>(data_address);
    bt_draw_distance::relocate(code, relocations, code32, data32, code_base, data_base);
    if (!write_verified(process, code_address, code)) return false;
    DWORD previous{};
    for (const auto& region : regions) {
        if (!VirtualProtectEx(process, reinterpret_cast<void*>(code_address + region.offset),
                              region.size, region.protection, &previous))
            return false;
    }

    for (const auto& hook : hooks) {
        auto call = decode(hook.code);
        bt_draw_distance::relocate(call, {{1, 1, 0}}, code32, data32, code_base, data_base);
        if (!write_verified(process, hook.address, call)) return false;
    }
    return true;
}
}  // namespace bt_world_entry
