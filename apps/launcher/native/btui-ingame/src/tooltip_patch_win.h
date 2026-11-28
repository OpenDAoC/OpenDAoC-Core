#pragma once
#include <windows.h>
#include <cstdint>
#include <cstring>
#include <vector>
#include <iomanip>
#include <iostream>
#include "tooltip_payload.generated.h"

namespace bt_tooltips {
inline std::vector<std::uint8_t> decode(const char* hex) {
    std::vector<std::uint8_t> result;
    const auto digit = [](char c) { return c <= '9' ? c-'0' : c-'a'+10; };
    for (; *hex; hex += 2)
        result.push_back(static_cast<std::uint8_t>((digit(hex[0]) << 4) | digit(hex[1])));
    return result;
}
inline bool failure(HANDLE process, const wchar_t* stage, std::uintptr_t address,
                    SIZE_T size, DWORD error, SIZE_T transferred = 0,
                    std::wostream& log = std::wcerr) {
    const auto flags = log.flags();
    log << L"Native tooltip patch: stage=" << stage << L" address=0x" << std::hex
        << address << L" size=0x" << size << std::dec << L" win32_error=" << error
        << L" transferred=" << transferred;
    MEMORY_BASIC_INFORMATION info{};
    if (VirtualQueryEx(process, reinterpret_cast<void*>(address), &info, sizeof(info))) {
        log << std::hex << L" region_base=0x" << reinterpret_cast<std::uintptr_t>(info.BaseAddress)
            << L" allocation_base=0x" << reinterpret_cast<std::uintptr_t>(info.AllocationBase)
            << L" region_size=0x" << info.RegionSize << L" state=0x" << info.State
            << L" protection=0x" << info.Protect << L" type=0x" << info.Type;
    } else {
        const DWORD query_error = GetLastError();
        log << std::dec << L" query_error=" << query_error;
    }
    log.flags(flags);
    log << L'\n';
    return false;
}
inline bool matches(HANDLE process, std::uintptr_t address, const std::vector<std::uint8_t>& bytes,
                    const wchar_t* stage = L"verify", std::wostream& log = std::wcerr) {
    std::vector<std::uint8_t> actual(bytes.size());
    SIZE_T count{};
    const BOOL read = ReadProcessMemory(process, reinterpret_cast<void*>(address), actual.data(), actual.size(), &count);
    const DWORD error = read ? ERROR_SUCCESS : GetLastError();
    if (!read || count != actual.size())
        return failure(process, stage, address, bytes.size(), error, count, log);
    if (actual == bytes) return true;
    failure(process, stage, address, bytes.size(), ERROR_SUCCESS, count, log);
    const auto flags = log.flags();
    const auto fill = log.fill();
    log << L"Native tooltip patch: byte mismatch expected=" << std::hex << std::setfill(L'0');
    // Hooks are short; keep verification failures on large sections bounded.
    std::size_t first = 0;
    while (first < bytes.size() && bytes[first] == actual[first]) ++first;
    const auto end = (bytes.size() - first > 16) ? first + 16 : bytes.size();
    for (auto i = first; i < end; ++i) log << std::setw(2) << unsigned(bytes[i]);
    log << L" actual=";
    for (auto i = first; i < end; ++i) log << std::setw(2) << unsigned(actual[i]);
    log << L" offset=0x" << first;
    log.flags(flags);
    log.fill(fill);
    log << L'\n';
    return false;
}
inline bool write(HANDLE process, std::uintptr_t address, const std::vector<std::uint8_t>& bytes,
                  std::wostream& log = std::wcerr) {
    SIZE_T count{};
    const BOOL written = WriteProcessMemory(process, reinterpret_cast<void*>(address), bytes.data(), bytes.size(), &count);
    const DWORD error = written ? ERROR_SUCCESS : GetLastError();
    if (!written || count != bytes.size())
        return failure(process, L"WriteProcessMemory", address, bytes.size(), error, count, log);
    return matches(process, address, bytes, L"verify-write", log);
}
// Runs only in the newly created suspended client. The caller terminates the
// child on any failure; never resume a partially patched process. The payload
// is linked at this address: fail closed if it is occupied, never relocate it.
inline bool apply_startup(HANDLE process, std::wostream& log = std::wcerr) {
    using WineVersion = const char* (__cdecl*)();
    const auto ntdll = GetModuleHandleW(L"ntdll.dll");
    // memcpy avoids an incompatible-function-pointer cast warning on MSVC.
    const auto symbol = ntdll ? GetProcAddress(ntdll, "wine_get_version") : nullptr;
    WineVersion wine_version{};
    static_assert(sizeof(wine_version) == sizeof(symbol));
    std::memcpy(&wine_version, &symbol, sizeof(symbol));
    const auto flags = log.flags();
    log << std::dec << L"Native tooltip patch: runtime=" << (wine_version ? wine_version() : "Windows")
        << L" helper_bits=" << sizeof(void*) * 8 << L'\n';
    log.flags(flags);
    for (const auto& hook : hooks)
        if (!matches(process, hook.address, decode(hook.expected), L"validate-hook", log)) return false;
    auto* allocation = VirtualAllocEx(process, reinterpret_cast<void*>(base), image_size,
                                     MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE);
    const DWORD allocation_error = allocation ? ERROR_SUCCESS : GetLastError();
    if (reinterpret_cast<std::uintptr_t>(allocation) != base) {
        // x86 emulation on Windows on ARM (Parallels on Apple Silicon) can
        // already reserve the fixed base. Nothing has been written yet, so
        // launch with the stock tooltips instead of failing the game.
        failure(process, L"VirtualAllocEx-fixed-base", base, image_size, allocation_error, 0, log);
        if (allocation) VirtualFreeEx(process, allocation, 0, MEM_RELEASE);
        log << L"Native tooltip patch skipped: fixed payload address unavailable.\n";
        return true;
    }
    for (const auto& section : sections) {
        if (!write(process, base + section.rva, decode(section.hex), log)) return false;
        DWORD old{};
        if (!VirtualProtectEx(process, reinterpret_cast<void*>(base + section.rva),
                              section.size, section.protection, &old))
            return failure(process, L"protect-section", base + section.rva, section.size, GetLastError(), 0, log);
    }
    if (!FlushInstructionCache(process, allocation, image_size))
        return failure(process, L"flush-payload", base, image_size, GetLastError(), 0, log);
    for (const auto& hook : hooks) {
        auto bytes = decode(hook.replacement);
        auto* address = reinterpret_cast<void*>(hook.address);
        DWORD old{}, ignored{};
        if (!VirtualProtectEx(process, address, bytes.size(), PAGE_EXECUTE_READWRITE, &old))
            return failure(process, L"unprotect-hook", hook.address, bytes.size(), GetLastError(), 0, log);
        const bool written = write(process, hook.address, bytes, log);
        const bool restored = VirtualProtectEx(process, address, bytes.size(), old, &ignored) != 0;
        const DWORD restore_error = restored ? ERROR_SUCCESS : GetLastError();
        if (!restored) failure(process, L"restore-hook", hook.address, bytes.size(), restore_error, 0, log);
        if (!written || !restored) return false;
        if (!FlushInstructionCache(process, address, bytes.size()))
            return failure(process, L"flush-hook", hook.address, bytes.size(), GetLastError(), 0, log);
    }
    return true;
}
}
