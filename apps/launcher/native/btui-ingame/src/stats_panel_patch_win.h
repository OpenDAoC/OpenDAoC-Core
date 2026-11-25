#pragma once

#include <windows.h>

#include <cstddef>
#include <cstdint>
#include <cstring>
#include <string>
#include <vector>

// Loads btui_stats_panel.dll (the resizable Stats panel and the character
// select patch) into a suspended 1.127 client by hooking its entry point,
// and calls the start export of each runtime patch that is on. The Wine-side
// counterpart of node-src/native/stats-panel-patch.ts; keep the two stubs
// identical.
namespace bt_stats_panel {
constexpr std::uintptr_t kImageBase = 0x00400000U;
constexpr std::uintptr_t kLoadLibraryASlot = 0x0079c1fcU;
constexpr std::uintptr_t kGetProcAddressSlot = 0x0079c200U;
constexpr std::size_t kEntryHookLength = 7;
constexpr char kStatsPanelStartExport[] = "_BtuiStartStatsPanel@0";
constexpr char kCharacterSelectStartExport[] = "_BtuiStartCharacterSelect@0";
constexpr char kLegacyIconsStartExport[] = "_BtuiStartLegacyIcons@0";
constexpr char kWeatherStartExport[] = "_BtuiStartWeather@0";
constexpr char kWeatherCommandsExport[] = "_BtuiAllowWeatherCommands@0";

inline bool read_process(HANDLE process, std::uintptr_t address, void* destination,
                         std::size_t length) {
    SIZE_T read = 0;
    return ReadProcessMemory(process, reinterpret_cast<void*>(address), destination,
                             length, &read) && read == length;
}

inline bool write_verified(HANDLE process, std::uintptr_t address,
                           const std::vector<std::uint8_t>& bytes) {
    auto* target = reinterpret_cast<void*>(address);
    DWORD old_protection = 0;
    if (!VirtualProtectEx(process, target, bytes.size(), PAGE_EXECUTE_READWRITE,
                          &old_protection))
        return false;
    SIZE_T written = 0;
    const bool ok = WriteProcessMemory(process, target, bytes.data(), bytes.size(),
                                       &written) && written == bytes.size();
    DWORD ignored = 0;
    VirtualProtectEx(process, target, bytes.size(), old_protection, &ignored);
    FlushInstructionCache(process, target, bytes.size());
    std::vector<std::uint8_t> actual(bytes.size());
    return ok && read_process(process, address, actual.data(), actual.size()) &&
           actual == bytes;
}

// Before the loader runs, an IAT slot holds the RVA of its import's name.
inline bool import_is(HANDLE process, std::uintptr_t slot, const char* name) {
    std::uint32_t rva = 0;
    char actual[16]{};
    return read_process(process, slot, &rva, sizeof(rva)) &&
           read_process(process, kImageBase + rva + 2U, actual, sizeof(actual) - 1U) &&
           std::strcmp(actual, name) == 0;
}

inline bool supported_prologue(const std::uint8_t* bytes) {
    return (bytes[0] == 0x6a && bytes[2] == 0x68) ||
           (bytes[0] == 0x9c && bytes[1] == 0x60 && bytes[2] == 0x68);
}

inline std::vector<std::uint8_t> build_stub(std::uintptr_t code_address,
                                            std::uintptr_t entry_address,
                                            const std::uint8_t* prologue,
                                            const std::wstring& dll_path,
                                            const std::vector<std::string>& start_exports) {
    std::vector<std::uint8_t> code;
    const auto u32 = [&](std::uint32_t value) {
        for (unsigned shift = 0; shift < 32; shift += 8)
            code.push_back(static_cast<std::uint8_t>(value >> shift));
    };
    std::vector<std::size_t> fail_jumps;
    std::vector<std::pair<std::size_t, int>> string_refs;
    const auto jump_if_zero = [&] {
        code.insert(code.end(), {0x85, 0xc0, 0x0f, 0x84});
        fail_jumps.push_back(code.size());
        u32(0);
    };
    const auto push_string = [&](int index) {
        code.push_back(0x68);
        string_refs.emplace_back(code.size(), index);
        u32(0);
    };
    const auto call_slot = [&](std::uintptr_t slot) {
        code.insert(code.end(), {0xff, 0x15});
        u32(static_cast<std::uint32_t>(slot));
    };
    code.insert(code.end(), {0x9c, 0x60});
    push_string(0);
    call_slot(kLoadLibraryASlot);
    jump_if_zero();
    push_string(1);
    code.push_back(0x50);
    call_slot(kGetProcAddressSlot);
    jump_if_zero();
    push_string(2);
    code.insert(code.end(), {0xff, 0xd0});
    jump_if_zero();
    code.insert(code.end(), {0x8b, 0xf0});
    for (std::size_t index = 0; index < start_exports.size(); ++index) {
        push_string(static_cast<int>(3 + index));
        code.push_back(0x56);
        call_slot(kGetProcAddressSlot);
        code.insert(code.end(), {0x85, 0xc0, 0x74, 0x02, 0xff, 0xd0});
    }
    const std::size_t done = code.size();
    for (const std::size_t at : fail_jumps) {
        const auto relative = static_cast<std::int32_t>(done - (at + 4));
        std::memcpy(code.data() + at, &relative, sizeof(relative));
    }
    code.insert(code.end(), {0x61, 0x9d});
    code.insert(code.end(), prologue, prologue + kEntryHookLength);
    code.push_back(0x68);
    u32(static_cast<std::uint32_t>(entry_address + kEntryHookLength));
    code.push_back(0xc3);

    std::vector<std::vector<std::uint8_t>> strings;
    const auto ascii = [](const char* text) {
        return std::vector<std::uint8_t>(text, text + std::strlen(text) + 1);
    };
    strings.push_back(ascii("kernel32.dll"));
    strings.push_back(ascii("LoadLibraryW"));
    std::vector<std::uint8_t> wide;
    for (const wchar_t c : dll_path) {
        wide.push_back(static_cast<std::uint8_t>(c & 0xff));
        wide.push_back(static_cast<std::uint8_t>((c >> 8) & 0xff));
    }
    wide.insert(wide.end(), {0, 0});
    strings.push_back(wide);
    for (const std::string& name : start_exports) strings.push_back(ascii(name.c_str()));
    std::vector<std::uint32_t> addresses;
    std::size_t offset = code.size();
    for (const auto& value : strings) {
        addresses.push_back(static_cast<std::uint32_t>(code_address + offset));
        offset += value.size();
    }
    for (const auto& [at, index] : string_refs)
        std::memcpy(code.data() + at, &addresses[index], sizeof(std::uint32_t));
    for (const auto& value : strings) code.insert(code.end(), value.begin(), value.end());
    return code;
}

// Only call between CREATE_SUSPENDED and ResumeThread.
inline bool apply_startup(HANDLE process, const std::wstring& dll_path,
                          const std::vector<std::string>& start_exports) {
    if (start_exports.empty()) return true;
    if (!import_is(process, kLoadLibraryASlot, "LoadLibraryA") ||
        !import_is(process, kGetProcAddressSlot, "GetProcAddress"))
        return false;
    std::uint32_t header = 0;
    std::uint32_t entry_rva = 0;
    if (!read_process(process, kImageBase + 0x3cU, &header, sizeof(header)) ||
        !read_process(process, kImageBase + header + 0x28U, &entry_rva, sizeof(entry_rva)))
        return false;
    const std::uintptr_t entry = kImageBase + entry_rva;
    std::uint8_t prologue[kEntryHookLength]{};
    if (!read_process(process, entry, prologue, sizeof(prologue)) ||
        !supported_prologue(prologue))
        return false;

    const std::size_t size = build_stub(0, entry, prologue, dll_path, start_exports).size();
    void* allocation = VirtualAllocEx(process, nullptr, size, MEM_COMMIT | MEM_RESERVE,
                                      PAGE_EXECUTE_READWRITE);
    if (allocation == nullptr) return false;
    const auto code_address = reinterpret_cast<std::uintptr_t>(allocation);
    std::vector<std::uint8_t> hook = {0x68, 0, 0, 0, 0, 0xc3, 0x90};
    const auto stub_address = static_cast<std::uint32_t>(code_address);
    std::memcpy(hook.data() + 1, &stub_address, sizeof(stub_address));
    if (code_address > 0xffffffffULL ||
        !write_verified(process, code_address,
                        build_stub(code_address, entry, prologue, dll_path, start_exports)) ||
        !write_verified(process, entry, hook)) {
        VirtualFreeEx(process, allocation, 0, MEM_RELEASE);
        return false;
    }
    return true;
}
}  // namespace bt_stats_panel
