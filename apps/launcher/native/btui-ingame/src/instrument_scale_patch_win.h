#pragma once

#include <windows.h>

#include <algorithm>
#include <cstddef>
#include <cstdint>
#include <vector>

namespace bt_instrument_scale {
constexpr std::uintptr_t kHookAddress = 0x00422889;
constexpr std::uintptr_t kContinuationAddress = 0x00422890;
constexpr std::size_t kCodeSize = 33;

inline bool same_bytes(const std::vector<std::uint8_t>& left,
                       const std::vector<std::uint8_t>& right) {
    return left.size() == right.size() &&
        std::equal(left.begin(), left.end(), right.begin());
}

inline bool read_process(HANDLE process, std::uintptr_t address,
                         void* destination, std::size_t length) {
    SIZE_T read = 0;
    return ReadProcessMemory(process, reinterpret_cast<void*>(address),
                             destination, length, &read) && read == length;
}

inline bool write_verified(HANDLE process, std::uintptr_t address,
                           const std::vector<std::uint8_t>& bytes) {
    auto* target = reinterpret_cast<void*>(address);
    DWORD old_protection = 0;
    if (!VirtualProtectEx(process, target, bytes.size(),
                          PAGE_EXECUTE_READWRITE, &old_protection))
        return false;
    SIZE_T written = 0;
    const bool written_ok = WriteProcessMemory(
                                process, target, bytes.data(), bytes.size(),
                                &written) &&
                            written == bytes.size();
    DWORD ignored = 0;
    const bool restored = VirtualProtectEx(
                              process, target, bytes.size(), old_protection,
                              &ignored) != 0;
    if (!written_ok || !restored) return false;
    FlushInstructionCache(process, target, bytes.size());
    std::vector<std::uint8_t> actual(bytes.size());
    return read_process(process, address, actual.data(), actual.size()) &&
           same_bytes(actual, bytes);
}

inline void write_u32(std::vector<std::uint8_t>& bytes, std::size_t offset,
                      std::uint32_t value) {
    for (unsigned shift = 0; shift < 32; shift += 8)
        bytes[offset + shift / 8] =
            static_cast<std::uint8_t>(value >> shift);
}

// Only call between CREATE_SUSPENDED and ResumeThread. The stub repeats the
// stock 0.9 setter, selects 1.0 for object records with packed Stance=0 and
// Hand=1,
// restores EFLAGS, and then resumes at the original continuation.
inline bool apply_startup(HANDLE process) {
    const std::vector<std::uint8_t> expected =
        {0xc7, 0x45, 0x64, 0x66, 0x66, 0x66, 0x3f};
    std::vector<std::uint8_t> current(expected.size());
    if (!read_process(process, kHookAddress, current.data(), current.size()) ||
        !same_bytes(current, expected))
        return false;

    auto* allocation = VirtualAllocEx(
        process, nullptr, kCodeSize, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
    if (allocation == nullptr) return false;
    const auto code_address = reinterpret_cast<std::uintptr_t>(allocation);
    if (code_address > 0xffffffffULL ||
        kCodeSize - 1 > 0xffffffffULL - code_address) {
        VirtualFreeEx(process, allocation, 0, MEM_RELEASE);
        return false;
    }

    std::vector<std::uint8_t> code = {
        0xc7, 0x45, 0x64, 0x66, 0x66, 0x66, 0x3f, 0x9c,
        0x66, 0x81, 0xbb, 0x10, 0xa8, 0x06, 0x01, 0x00, 0x01,
        0x75, 0x07,
        0xc7, 0x45, 0x64, 0x00, 0x00, 0x80, 0x3f, 0x9d,
        0x68, 0x90, 0x28, 0x42, 0x00, 0xc3};
    if (code.size() != kCodeSize) {
        VirtualFreeEx(process, allocation, 0, MEM_RELEASE);
        return false;
    }
    write_u32(code, 28, static_cast<std::uint32_t>(kContinuationAddress));
    if (!write_verified(process, code_address, code)) {
        VirtualFreeEx(process, allocation, 0, MEM_RELEASE);
        return false;
    }
    DWORD ignored = 0;
    if (!VirtualProtectEx(process, allocation, code.size(), PAGE_EXECUTE_READ,
                          &ignored)) {
        VirtualFreeEx(process, allocation, 0, MEM_RELEASE);
        return false;
    }

    std::vector<std::uint8_t> hook = {0x68, 0, 0, 0, 0, 0xc3, 0x90};
    write_u32(hook, 1, static_cast<std::uint32_t>(code_address));
    if (!write_verified(process, kHookAddress, hook)) {
        VirtualFreeEx(process, allocation, 0, MEM_RELEASE);
        return false;
    }
    return true;
}
}  // namespace bt_instrument_scale
