#pragma once
#include <windows.h>
#include <cstring>
#include "draw_distance_payload.generated.h"

namespace bt_draw_distance {
inline std::vector<std::uint8_t> decode(const char* hex) {
    std::vector<std::uint8_t> result;
    const auto digit = [](char c) { return c <= '9' ? c-'0' : c-'a'+10; };
    for (; *hex; hex += 2)
        result.push_back(static_cast<std::uint8_t>((digit(hex[0]) << 4) | digit(hex[1])));
    return result;
}
inline void relocate(std::vector<std::uint8_t>& bytes,
                     const std::vector<Relocation>& relocations,
                     std::uint32_t code, std::uint32_t data,
                     std::uint32_t source_code = code_base,
                     std::uint32_t source_data = data_base) {
    for (const auto& entry : relocations) {
        std::uint32_t value;
        std::memcpy(&value, bytes.data()+entry.offset, sizeof(value));
        value += static_cast<std::uint32_t>(entry.code)*(code-source_code) +
                 static_cast<std::uint32_t>(entry.data)*(data-source_data);
        std::memcpy(bytes.data()+entry.offset, &value, sizeof(value));
    }
}
inline bool matches(HANDLE process, std::uintptr_t address,
                    const std::vector<std::uint8_t>& expected) {
    std::vector<std::uint8_t> actual(expected.size());
    SIZE_T read{};
    return ReadProcessMemory(process, reinterpret_cast<void*>(address),
        actual.data(), actual.size(), &read) && read == actual.size() && actual == expected;
}
inline bool write_verified(HANDLE process, std::uintptr_t address,
                           const std::vector<std::uint8_t>& bytes) {
    auto* pointer = reinterpret_cast<void*>(address);
    DWORD old{}, ignored{};
    if (!VirtualProtectEx(process, pointer, bytes.size(), PAGE_EXECUTE_READWRITE, &old)) return false;
    SIZE_T written{};
    const bool ok = WriteProcessMemory(process, pointer, bytes.data(), bytes.size(), &written) &&
                    written == bytes.size();
    const bool restored = VirtualProtectEx(process, pointer, bytes.size(), old, &ignored) != 0;
    return ok && restored && FlushInstructionCache(process, pointer, bytes.size()) &&
           matches(process, address, bytes);
}
// Only call between CREATE_SUSPENDED and ResumeThread. On false, the caller
// must terminate the child, including any partially changed hooks/allocations.
inline bool apply_startup(HANDLE process) {
    for (const auto& write : writes)
        if (!matches(process, write.address, decode(write.expected))) return false;
    auto code = decode(code_hex);
    auto* code_allocation = VirtualAllocEx(process, nullptr, code.size(),
        MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE);
    auto* data_allocation = VirtualAllocEx(process, nullptr, data_size,
        MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE);
    const auto code_address = reinterpret_cast<std::uintptr_t>(code_allocation);
    const auto data_address = reinterpret_cast<std::uintptr_t>(data_allocation);
    if (!code_allocation || !data_allocation ||
        code_address > 0xffffffffULL || data_address > 0xffffffffULL ||
        code.size()-1 > 0xffffffffULL-code_address ||
        data_size-1 > 0xffffffffULL-data_address) return false;
    const auto code32 = static_cast<std::uint32_t>(code_address);
    const auto data32 = static_cast<std::uint32_t>(data_address);
    relocate(code, code_relocations, code32, data32);
    if (!write_verified(process, code_address, code)) return false;
    DWORD old{};
    if (!VirtualProtectEx(process, code_allocation, code.size(), PAGE_EXECUTE_READ, &old)) return false;
    // VirtualAllocEx guarantees zeroed data. Native constructors run after
    // ResumeThread against the relocated pools. No live-state migration.
    for (const auto& write : writes) {
        auto bytes = decode(write.bytes);
        relocate(bytes, write.relocations, code32, data32);
        if (!write_verified(process, write.address, bytes)) return false;
    }
    return true;
}
}
