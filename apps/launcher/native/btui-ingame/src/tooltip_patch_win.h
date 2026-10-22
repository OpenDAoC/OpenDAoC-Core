#pragma once
#include <windows.h>
#include <cstdint>
#include <vector>
#include "tooltip_payload.generated.h"

namespace bt_tooltips {
inline std::vector<std::uint8_t> decode(const char* hex) {
    std::vector<std::uint8_t> result;
    const auto digit = [](char c) { return c <= '9' ? c-'0' : c-'a'+10; };
    for (; *hex; hex += 2)
        result.push_back(static_cast<std::uint8_t>((digit(hex[0]) << 4) | digit(hex[1])));
    return result;
}
inline bool matches(HANDLE process, std::uintptr_t address, const std::vector<std::uint8_t>& bytes) {
    std::vector<std::uint8_t> actual(bytes.size());
    SIZE_T count{};
    return ReadProcessMemory(process, reinterpret_cast<void*>(address), actual.data(), actual.size(), &count)
        && count == actual.size() && actual == bytes;
}
inline bool write(HANDLE process, std::uintptr_t address, const std::vector<std::uint8_t>& bytes) {
    SIZE_T count{};
    return WriteProcessMemory(process, reinterpret_cast<void*>(address), bytes.data(), bytes.size(), &count)
        && count == bytes.size() && matches(process, address, bytes);
}
// Runs only in the newly created suspended client. The caller terminates the
// child on any failure; never resume a partially patched process. The payload
// is linked at this address: fail closed if it is occupied, never relocate it.
inline bool apply_startup(HANDLE process) {
    for (const auto& hook : hooks)
        if (!matches(process, hook.address, decode(hook.expected))) return false;
    auto* allocation = VirtualAllocEx(process, reinterpret_cast<void*>(base), image_size,
                                     MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE);
    if (reinterpret_cast<std::uintptr_t>(allocation) != base) return false;
    for (const auto& section : sections) {
        if (!write(process, base + section.rva, decode(section.hex))) return false;
        DWORD old{};
        if (!VirtualProtectEx(process, reinterpret_cast<void*>(base + section.rva),
                              section.size, section.protection, &old)) return false;
    }
    if (!FlushInstructionCache(process, allocation, image_size)) return false;
    for (const auto& hook : hooks) {
        auto bytes = decode(hook.replacement);
        auto* address = reinterpret_cast<void*>(hook.address);
        DWORD old{}, ignored{};
        if (!VirtualProtectEx(process, address, bytes.size(), PAGE_EXECUTE_READWRITE, &old)) return false;
        const bool written = write(process, hook.address, bytes);
        const bool restored = VirtualProtectEx(process, address, bytes.size(), old, &ignored) != 0;
        if (!written || !restored || !FlushInstructionCache(process, address, bytes.size())) return false;
    }
    return true;
}
}
