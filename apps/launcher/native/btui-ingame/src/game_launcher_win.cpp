#include <windows.h>
#include "draw_distance_patch_win.h"
#include "tooltip_patch_win.h"
#include "instrument_scale_patch_win.h"
#include "stats_panel_patch_win.h"
#include "world_entry_acceleration_win.h"

#include <algorithm>
#include <array>
#include <cstdint>
#include <cstring>
#include <cwchar>
#include <initializer_list>
#include <iostream>
#include <optional>
#include <string>
#include <utility>
#include <vector>

namespace {
constexpr std::uintptr_t kGameImageBase = 0x00400000;
constexpr std::uintptr_t kCameraDistanceDefault = 0x004ac5e0;
constexpr std::uintptr_t kCameraDistanceLimit = 0x0096752c;
constexpr std::uintptr_t kSpellEffectsDisplayMessage = 0x0093ff7d;
constexpr std::uintptr_t kMinimapZoneTitleHook = 0x005302c0;
constexpr std::uintptr_t kMinimapZoneTitleCave = 0x005e06f5;
constexpr std::uintptr_t kMinimapZoneTitleRefreshHook = 0x0052f88a;
constexpr std::uintptr_t kMinimapZoneTitleRefreshCave = 0x005e0730;
constexpr std::uintptr_t kMinimapZoneTitleControlSynchronizer = 0x005306eb;
constexpr std::size_t kMinimapZoneTitleCaveSize = 16;
constexpr std::size_t kMinimapZoneTitleRefreshCaveSize = 12;
constexpr std::uintptr_t kTrainerMoveCloseBranch = 0x0043850f;
constexpr std::uintptr_t kVehicleRemovalBranch = 0x0042f6ae;
constexpr std::uintptr_t kVehicleCollisionHook = 0x00465b71;
constexpr std::uintptr_t kVehicleCollisionCallReturn = 0x00465f84;
constexpr std::uintptr_t kVehicleCollisionContinuation = 0x00465b77;
constexpr std::uintptr_t kVehicleCollisionTolerance = 0x00967624;
constexpr std::uintptr_t kNameplateHook = 0x00488ea1;
constexpr std::uintptr_t kNameplateCave = 0x005dfbae;
constexpr std::uintptr_t kNameplatePlayerConstant = 0x005dfbe8;
constexpr std::uintptr_t kNameplateMonsterConstant = 0x005dfbec;
constexpr std::uintptr_t kNameplateCallTarget = 0x004742ab;
constexpr std::uintptr_t kNameplateReturn = 0x00488ec0;
constexpr float kNameplatePlayerRange = 1550.0f;
constexpr std::size_t kVehicleCaveSize = 64;
constexpr std::uintptr_t kRealmWarRegionSelectorHook = 0x00406a82;
constexpr std::uintptr_t kRealmWarRegionSelectorContinuation = 0x00406a87;
constexpr std::uintptr_t kRealmWarRegionLookup = 0x00457ba5;
constexpr std::size_t kRealmWarRegionSelectorCaveSize = 64;
constexpr std::uint32_t kNewFrontiersMapRegion = 0x00a3;
constexpr std::uint32_t kOldFrontiersRegionFirst = 239;
constexpr std::uint32_t kOldFrontiersRegionLast = 241;
// 1.127 client: RealmWar marker rendering calls this mapper with EAX equal to
// the RealmWar page/profile (0 Hibernia, 1 Midgard, 2 Albion, 3 Agramon) and
// ECX equal to the selected map-data entry. The stock function only maps New
// Frontiers entries. The custom map data adds four Old Frontiers entries per
// realm page, so the runtime hook below extends the same mapping table.
constexpr std::uintptr_t kRealmWarMapIndexMapperHook = 0x00535afd;
constexpr std::size_t kRealmWarMapIndexMapperCaveSize = 0x300;

std::wstring quote(const std::wstring& value) {
    if (value.find_first_of(L" \t\"") == std::wstring::npos) return value;
    std::wstring result = L"\"";
    std::size_t slashes = 0;
    for (const wchar_t ch : value) {
        if (ch == L'\\') {
            ++slashes;
        } else if (ch == L'"') {
            result.append(slashes * 2 + 1, L'\\');
            result.push_back(ch);
            slashes = 0;
        } else {
            result.append(slashes, L'\\');
            slashes = 0;
            result.push_back(ch);
        }
    }
    result.append(slashes * 2, L'\\');
    result.push_back(L'"');
    return result;
}

bool matches(const std::uint8_t* bytes, bool patched) {
    constexpr std::array<int, 27> signature = {
        80, 199, 5, -1, -1, -1, -1, 2, 0, 0, 0, 232, -1, -1,
        -1, -1, 89, 199, 5, -1, -1, -1, -1, 3, 0, 0, 0};
    for (std::size_t i = 0; i < signature.size(); ++i) {
        if (patched && (i == 7 || i == 23)) {
            if (bytes[i] != 1) return false;
            continue;
        }
        if (signature[i] >= 0 &&
            bytes[i] != static_cast<std::uint8_t>(signature[i])) return false;
    }
    return true;
}

bool uses_embedded_rsa_key(const wchar_t* game_path) {
    const wchar_t* name = wcsrchr(game_path, L'\\');
    if (name == nullptr) name = wcsrchr(game_path, L'/');
    name = name == nullptr ? game_path : name + 1;
    return _wcsicmp(name, L"game1127.dll") == 0;
}

bool patch_startup(HANDLE process) {
    constexpr std::uintptr_t start = 0x40f000;
    constexpr std::size_t length = 0x5000;
    std::vector<std::uint8_t> memory(length);
    SIZE_T read = 0;
    if (!ReadProcessMemory(process, reinterpret_cast<void*>(start),
                           memory.data(), memory.size(), &read)) return false;

    std::vector<std::uintptr_t> matches_found;
    for (std::size_t i = 0; i + 27 <= read; ++i) {
        if (matches(memory.data() + i, false)) matches_found.push_back(start + i);
    }
    if (matches_found.empty()) {
        for (std::size_t i = 0; i + 27 <= read; ++i) {
            if (matches(memory.data() + i, true)) matches_found.push_back(start + i);
        }
        if (matches_found.size() == 1) return true;
    }
    if (matches_found.size() != 1) return false;

    for (const std::uintptr_t offset : {matches_found[0] + 7,
                                        matches_found[0] + 23}) {
        DWORD old_protection = 0;
        auto* address = reinterpret_cast<void*>(offset);
        if (!VirtualProtectEx(process, address, 1, PAGE_EXECUTE_READWRITE,
                              &old_protection)) return false;
        const std::uint8_t enabled = 1;
        SIZE_T written = 0;
        const bool ok = WriteProcessMemory(process, address, &enabled, 1,
                                           &written) &&
                        written == 1;
        DWORD ignored = 0;
        VirtualProtectEx(process, address, 1, old_protection, &ignored);
        if (!ok) return false;
    }
    FlushInstructionCache(process, nullptr, 0);
    return true;
}

bool same_bytes(const std::vector<std::uint8_t>& actual,
                std::initializer_list<std::uint8_t> expected) {
    return actual.size() == expected.size() &&
           std::equal(actual.begin(), actual.end(), expected.begin());
}

bool same_bytes(const std::vector<std::uint8_t>& left,
                const std::vector<std::uint8_t>& right) {
    return left.size() == right.size() &&
           std::equal(left.begin(), left.end(), right.begin());
}

bool read_process(HANDLE process, std::uintptr_t address, void* destination,
                  std::size_t length) {
    SIZE_T read = 0;
    return ReadProcessMemory(process, reinterpret_cast<void*>(address),
                             destination, length, &read) &&
           read == length;
}

bool write_process(HANDLE process, std::uintptr_t address,
                   const void* source, std::size_t length) {
    DWORD old_protection = 0;
    auto* target = reinterpret_cast<void*>(address);
    if (!VirtualProtectEx(process, target, length, PAGE_EXECUTE_READWRITE,
                          &old_protection))
        return false;
    SIZE_T written = 0;
    const bool ok = WriteProcessMemory(process, target, source, length,
                                       &written) &&
                    written == length;
    DWORD ignored = 0;
    VirtualProtectEx(process, target, length, old_protection, &ignored);
    if (ok) FlushInstructionCache(process, target, length);
    return ok;
}

bool apply_checked_patch(HANDLE process, std::uintptr_t address,
                         std::initializer_list<std::uint8_t> expected,
                         std::initializer_list<std::uint8_t> replacement) {
    std::vector<std::uint8_t> current(expected.size());
    if (!read_process(process, address, current.data(), current.size()))
        return false;
    if (same_bytes(current, replacement)) return true;
    if (!same_bytes(current, expected)) return false;
    const std::vector<std::uint8_t> bytes(replacement);
    return write_process(process, address, bytes.data(), bytes.size());
}

bool append_jump(std::vector<std::uint8_t>& bytes, std::uint8_t opcode,
                 std::uintptr_t from, std::uintptr_t target);

bool apply_checked_buffer_patch(
    HANDLE process, std::uintptr_t address,
    const std::vector<std::uint8_t>& expected,
    const std::vector<std::uint8_t>& replacement) {
    std::vector<std::uint8_t> current(expected.size());
    if (!read_process(process, address, current.data(), current.size()))
        return false;
    if (same_bytes(current, replacement)) return true;
    if (!same_bytes(current, expected)) return false;
    return write_process(process, address, replacement.data(),
                         replacement.size());
}

bool patch_minimap_zone_title(HANDLE process) {
    std::vector<std::uint8_t> cave;
    cave.reserve(kMinimapZoneTitleCaveSize);
    cave.insert(cave.end(), {0x8b, 0xf7});
    // mov esi,edi: 0x5306eb expects the controller in ESI.
    if (!append_jump(cave, 0xe8, kMinimapZoneTitleCave + 2,
                     kMinimapZoneTitleControlSynchronizer))
        return false;
    cave.insert(cave.end(), {0x5f, 0x5e, 0x5b, 0xc9, 0xc2, 0x18, 0x00});
    cave.resize(kMinimapZoneTitleCaveSize, 0xcc);

    std::vector<std::uint8_t> hook;
    if (!append_jump(hook, 0xe9, kMinimapZoneTitleHook,
                     kMinimapZoneTitleCave))
        return false;

    std::vector<std::uint8_t> refresh_cave;
    refresh_cave.reserve(kMinimapZoneTitleRefreshCaveSize);
    if (!append_jump(refresh_cave, 0xe8, kMinimapZoneTitleRefreshCave,
                     kMinimapZoneTitleControlSynchronizer))
        return false;
    refresh_cave.insert(refresh_cave.end(), {0x5e, 0x5b, 0xc2, 0x08, 0x00});
    refresh_cave.resize(kMinimapZoneTitleRefreshCaveSize, 0xcc);

    std::vector<std::uint8_t> refresh_hook;
    if (!append_jump(refresh_hook, 0xe9, kMinimapZoneTitleRefreshHook,
                     kMinimapZoneTitleRefreshCave))
        return false;

    const std::vector<std::uint8_t> cave_expected(
        kMinimapZoneTitleCaveSize, 0xcc);
    const std::vector<std::uint8_t> refresh_cave_expected(
        kMinimapZoneTitleRefreshCaveSize, 0xcc);
    if (!apply_checked_buffer_patch(process, kMinimapZoneTitleCave,
                                    cave_expected, cave) ||
        !apply_checked_buffer_patch(
            process, kMinimapZoneTitleHook,
            {0x5f, 0x5e, 0x5b, 0xc9, 0xc2}, hook) ||
        !apply_checked_buffer_patch(process, kMinimapZoneTitleRefreshCave,
                                    refresh_cave_expected, refresh_cave) ||
        !apply_checked_buffer_patch(
            process, kMinimapZoneTitleRefreshHook,
            {0x5e, 0x5b, 0xc2, 0x08, 0x00}, refresh_hook))
        return false;
    return true;
}

std::optional<std::wstring> environment_value(const wchar_t* name) {
    std::wstring value(256, L'\0');
    for (;;) {
        const DWORD length = GetEnvironmentVariableW(
            name, value.data(), static_cast<DWORD>(value.size()));
        if (length == 0) return std::nullopt;
        if (length < value.size()) {
            value.resize(length);
            return value;
        }
        value.resize(static_cast<std::size_t>(length) + 1U);
    }
}

void append_u32(std::vector<std::uint8_t>& bytes, std::uint32_t value) {
    for (unsigned shift = 0; shift < 32; shift += 8)
        bytes.push_back(static_cast<std::uint8_t>(value >> shift));
}

void write_u32(std::vector<std::uint8_t>& bytes, std::size_t offset,
               std::uint32_t value) {
    for (unsigned shift = 0; shift < 32; shift += 8)
        bytes[offset + shift / 8] =
            static_cast<std::uint8_t>(value >> shift);
}

void write_i32(std::vector<std::uint8_t>& bytes, std::size_t offset,
               std::int32_t value) {
    write_u32(bytes, offset, static_cast<std::uint32_t>(value));
}

std::optional<std::int32_t> relative_displacement(
    std::uintptr_t from, std::uintptr_t target, std::uintptr_t instruction_size) {
    const auto delta = static_cast<std::int64_t>(target) -
        (static_cast<std::int64_t>(from) +
         static_cast<std::int64_t>(instruction_size));
    if (delta < -0x80000000LL || delta > 0x7fffffffLL)
        return std::nullopt;
    return static_cast<std::int32_t>(delta);
}

std::optional<std::int32_t> relative_jump(std::uintptr_t from,
                                          std::uintptr_t target) {
    return relative_displacement(from, target, 5);
}

bool append_jump(std::vector<std::uint8_t>& bytes, std::uint8_t opcode,
                 std::uintptr_t from, std::uintptr_t target) {
    const auto displacement = relative_jump(from, target);
    if (!displacement) return false;
    bytes.push_back(opcode);
    append_u32(bytes, static_cast<std::uint32_t>(*displacement));
    return true;
}

bool parse_hex_offset(std::wstring token, std::uint32_t* value) {
    const auto first = token.find_first_not_of(L" \t\r\n,;");
    if (first == std::wstring::npos) return false;
    const auto last = token.find_last_not_of(L" \t\r\n,;");
    token = token.substr(first, last - first + 1);
    if (token.starts_with(L"0x") || token.starts_with(L"0X"))
        token.erase(0, 2);
    if (token.empty()) return false;
    wchar_t* end = nullptr;
    const unsigned long parsed = std::wcstoul(token.c_str(), &end, 16);
    if (end == token.c_str() || *end != L'\0' || parsed > 0x00ffffffUL)
        return false;
    *value = static_cast<std::uint32_t>(parsed);
    return true;
}

std::optional<std::vector<std::uint32_t>> parse_offset_list(
    const std::wstring& value) {
    std::vector<std::uint32_t> offsets;
    std::size_t start = 0;
    while (start < value.size()) {
        const auto separator = value.find_first_of(L",;", start);
        const auto token = value.substr(
            start, separator == std::wstring::npos ? std::wstring::npos
                                                   : separator - start);
        if (!token.empty()) {
            std::uint32_t offset = 0;
            if (!parse_hex_offset(token, &offset)) return std::nullopt;
            offsets.push_back(offset);
        }
        if (separator == std::wstring::npos) break;
        start = separator + 1;
    }
    return offsets;
}

bool patch_offset_list(HANDLE process, const std::wstring& encoded,
                       std::initializer_list<std::uint8_t> replacement) {
    if (encoded.empty()) return true;
    const auto offsets = parse_offset_list(encoded);
    if (!offsets) return false;
    const std::vector<std::uint8_t> bytes(replacement);
    for (const auto offset : *offsets) {
        if (!write_process(process, kGameImageBase + offset, bytes.data(),
                           bytes.size()))
            return false;
    }
    return true;
}

using RealmWarMapEntry = std::pair<std::uint32_t, std::uint32_t>;

std::optional<std::vector<std::uint8_t>> build_realmwar_region_selector_cave(
    std::uintptr_t cave_address) {
    std::vector<std::uint8_t> bytes;
    bytes.reserve(kRealmWarRegionSelectorCaveSize);

    // Replay the GetCurrentRegion call overwritten by the trampoline.
    if (!append_jump(bytes, 0xe8, cave_address + bytes.size(),
                     kRealmWarRegionLookup))
        return std::nullopt;

    bytes.push_back(0x3d); // cmp eax, 239
    append_u32(bytes, kOldFrontiersRegionFirst);
    const auto below_range_jump = bytes.size();
    bytes.insert(bytes.end(), {0x72, 0x00}); // jb continue_without_alias

    bytes.push_back(0x3d); // cmp eax, 241
    append_u32(bytes, kOldFrontiersRegionLast);
    const auto above_range_jump = bytes.size();
    bytes.insert(bytes.end(), {0x77, 0x00}); // ja continue_without_alias

    bytes.push_back(0xb8); // mov eax, 163
    append_u32(bytes, kNewFrontiersMapRegion);

    const auto continue_without_alias = bytes.size();
    if (!append_jump(bytes, 0xe9, cave_address + bytes.size(),
                     kRealmWarRegionSelectorContinuation))
        return std::nullopt;

    const auto patch_short_jump = [&](std::size_t jump) -> bool {
        const auto displacement = static_cast<std::int64_t>(
                                      continue_without_alias) -
            static_cast<std::int64_t>(jump + 2);
        if (displacement < -128 || displacement > 127) return false;
        bytes[jump + 1] = static_cast<std::uint8_t>(displacement);
        return true;
    };
    if (!patch_short_jump(below_range_jump) ||
        !patch_short_jump(above_range_jump))
        return std::nullopt;
    return bytes;
}

constexpr std::array<RealmWarMapEntry, 8> kRealmWarHiberniaEntries = {{
    {210, 3}, {211, 0}, {212, 2}, {214, 1},
    {171, 1}, {172, 2}, {173, 0}, {174, 3},
}};
constexpr std::array<RealmWarMapEntry, 8> kRealmWarMidgardEntries = {{
    {111, 1}, {112, 3}, {113, 2}, {115, 0},
    {167, 0}, {168, 2}, {169, 3}, {170, 1},
}};
constexpr std::array<RealmWarMapEntry, 8> kRealmWarAlbionEntries = {{
    {14, 0}, {15, 1}, {11, 2}, {12, 3},
    {175, 3}, {176, 2}, {177, 0}, {178, 1},
}};
constexpr std::array<RealmWarMapEntry, 1> kRealmWarAgramonEntries = {{
    {163, 0},
}};

std::optional<std::vector<std::uint8_t>> build_realmwar_map_index_cave(
    std::uintptr_t cave_address) {
    std::vector<std::uint8_t> bytes;
    bytes.reserve(kRealmWarMapIndexMapperCaveSize);

    const auto append_profile_dispatch = [&](std::uint8_t profile) {
        bytes.insert(bytes.end(), {0x83, 0xf8, profile, 0x0f, 0x84});
        const auto branch_offset = bytes.size();
        append_u32(bytes, 0);
        return branch_offset;
    };

    const std::array<std::size_t, 4> dispatch_branches = {
        append_profile_dispatch(0), append_profile_dispatch(1),
        append_profile_dispatch(2), append_profile_dispatch(3)};

    // Unknown profiles return the stock failure value.
    bytes.push_back(0xb8);
    append_u32(bytes, 0xffffffffU);
    bytes.push_back(0xc3);

    const auto append_profile_block = [&](const auto& entries) {
        const auto block_offset = bytes.size();
        for (const auto& [index, control] : entries) {
            bytes.insert(bytes.end(), {0x81, 0xf9}); // cmp ecx, index
            append_u32(bytes, index);
            bytes.insert(bytes.end(), {0x75, 0x06, 0xb8});
            append_u32(bytes, control);
            bytes.push_back(0xc3);
        }
        bytes.push_back(0xb8);
        append_u32(bytes, 0xffffffffU);
        bytes.push_back(0xc3);
        return block_offset;
    };

    const std::array<std::size_t, 4> profile_offsets = {
        append_profile_block(kRealmWarHiberniaEntries),
        append_profile_block(kRealmWarMidgardEntries),
        append_profile_block(kRealmWarAlbionEntries),
        append_profile_block(kRealmWarAgramonEntries)};

    for (std::size_t profile = 0; profile < dispatch_branches.size();
         ++profile) {
        const auto displacement = relative_displacement(
            cave_address + dispatch_branches[profile] - 2,
            cave_address + profile_offsets[profile], 6);
        if (!displacement) return std::nullopt;
        write_i32(bytes, dispatch_branches[profile], *displacement);
    }

    if (bytes.size() > kRealmWarMapIndexMapperCaveSize) return std::nullopt;
    return bytes;
}

std::optional<std::uint32_t> configured_nameplate_range() {
    const auto value = environment_value(L"BT_LAUNCHER_MONSTER_RANGE");
    if (!value || value->empty()) return std::nullopt;
    wchar_t* end = nullptr;
    const unsigned long parsed = std::wcstoul(value->c_str(), &end, 10);
    if (end == value->c_str() || *end != L'\0' || parsed < 1200UL ||
        parsed > 4000UL)
        return std::nullopt;
    return static_cast<std::uint32_t>(parsed);
}

std::optional<std::vector<std::uint8_t>> build_vehicle_cave(
    std::uintptr_t cave_address, std::uintptr_t tolerance_address,
    std::uintptr_t siege_call_return, std::uintptr_t continuation) {
    std::vector<std::uint8_t> bytes(kVehicleCaveSize, 0xcc);
    std::size_t offset = 0;
    bytes[offset++] = 0x81;
    bytes[offset++] = 0x7d;
    bytes[offset++] = 0x04;
    write_u32(bytes, offset, static_cast<std::uint32_t>(siege_call_return));
    offset += 4;
    const auto jump_to_normal = offset;
    bytes[offset++] = 0x0f;
    bytes[offset++] = 0x85;
    offset += 4;

    bytes[offset++] = 0xd9;
    bytes[offset++] = 0x05;
    write_u32(bytes, offset, static_cast<std::uint32_t>(tolerance_address));
    offset += 4;
    for (const auto byte : {0xd9, 0xe0, 0xd9, 0x5d, 0xfc, 0x50})
        bytes[offset++] = byte;
    const auto relaxed_jump = offset;
    bytes[offset++] = 0xe9;
    offset += 4;

    const auto normal = offset;
    for (const auto byte : {0xd9, 0xee, 0xd9, 0x5d, 0xfc, 0x50})
        bytes[offset++] = byte;
    const auto normal_jump = offset;
    bytes[offset++] = 0xe9;
    offset += 4;

    write_i32(bytes, jump_to_normal + 2,
              static_cast<std::int32_t>(normal - (jump_to_normal + 6)));
    const auto relaxed_displacement =
        relative_jump(cave_address + relaxed_jump, continuation);
    const auto normal_displacement =
        relative_jump(cave_address + normal_jump, continuation);
    if (!relaxed_displacement || !normal_displacement) return std::nullopt;
    write_i32(bytes, relaxed_jump + 1, *relaxed_displacement);
    write_i32(bytes, normal_jump + 1, *normal_displacement);
    bytes.resize(offset);
    return bytes;
}

bool patch_siege_vehicle(HANDLE process) {
    if (!apply_checked_patch(process, kVehicleRemovalBranch,
                             {0xeb, 0x5c}, {0x75, 0x5c}) &&
        !apply_checked_patch(process, kVehicleRemovalBranch,
                             {0x75, 0x5c}, {0x75, 0x5c}))
        return false;

    for (const auto address : {std::uintptr_t{0x0042f66f},
                               std::uintptr_t{0x0042f68d}}) {
        if (!apply_checked_patch(process, address,
                                 {0xd8, 0x05, 0x24, 0x76, 0x96, 0x00},
                                 {0x90, 0x90, 0x90, 0x90, 0x90, 0x90}) &&
            !apply_checked_patch(process, address,
                                 {0x90, 0x90, 0x90, 0x90, 0x90, 0x90},
                                 {0x90, 0x90, 0x90, 0x90, 0x90, 0x90}))
            return false;
    }
    if (!apply_checked_patch(process, kVehicleCollisionTolerance,
                             {0x00, 0x00, 0x80, 0x43},
                             {0x00, 0x00, 0x80, 0x43}))
        return false;

    std::vector<std::uint8_t> hook(6);
    if (!read_process(process, kVehicleCollisionHook, hook.data(), hook.size()))
        return false;
    if (hook[0] == 0xe9 && hook[5] == 0x90) return true;
    if (!same_bytes(hook, {0xd9, 0xee, 0x50, 0xd9, 0x5d, 0xfc}))
        return false;

    auto* allocation = VirtualAllocEx(
        process, nullptr, kVehicleCaveSize, MEM_COMMIT | MEM_RESERVE,
        PAGE_EXECUTE_READWRITE);
    if (allocation == nullptr) return false;
    const auto cave_address = reinterpret_cast<std::uintptr_t>(allocation);
    const auto cave = build_vehicle_cave(
        cave_address, kVehicleCollisionTolerance,
        kVehicleCollisionCallReturn, kVehicleCollisionContinuation);
    if (!cave ||
        !write_process(process, cave_address, cave->data(), cave->size())) {
        VirtualFreeEx(process, allocation, 0, MEM_RELEASE);
        return false;
    }
    std::vector<std::uint8_t> replacement_hook = {0xe9, 0, 0, 0, 0, 0x90};
    const auto hook_displacement =
        relative_jump(kVehicleCollisionHook, cave_address);
    if (!hook_displacement) {
        VirtualFreeEx(process, allocation, 0, MEM_RELEASE);
        return false;
    }
    write_i32(replacement_hook, 1, *hook_displacement);
    if (!write_process(process, kVehicleCollisionHook,
                       replacement_hook.data(), replacement_hook.size())) {
        VirtualFreeEx(process, allocation, 0, MEM_RELEASE);
        return false;
    }
    return true;
}

bool patch_nameplate(HANDLE process, std::uint32_t monster_range) {
    std::vector<std::uint8_t> stolen = {
        0xd9, 0x45, 0x28, 0x51, 0xd8, 0x0d, 0xac, 0x78, 0x96, 0x00,
        0x51, 0xd9, 0x5c, 0x24, 0x04, 0xd9, 0x05, 0x84, 0x76, 0x96,
        0x00, 0xd9, 0x1c, 0x24, 0x6a, 0x00, 0xe8, 0xeb, 0xb3, 0xfe,
        0xff,
    };
    std::vector<std::uint8_t> hook;
    if (!append_jump(hook, 0xe9, kNameplateHook, kNameplateCave)) return false;
    hook.resize(stolen.size(), 0x90);

    std::vector<std::uint8_t> current(stolen.size());
    if (!read_process(process, kNameplateHook, current.data(), current.size()))
        return false;
    if (same_bytes(current, hook)) {
        const float player = kNameplatePlayerRange;
        const float monster = static_cast<float>(monster_range);
        return write_process(process, kNameplatePlayerConstant, &player,
                             sizeof(player)) &&
            write_process(process, kNameplateMonsterConstant, &monster,
                          sizeof(monster));
    }
    if (!same_bytes(current, stolen)) return false;

    std::vector<std::uint8_t> cave(0x50, 0xcc);
    cave = {
        0x8b, 0x45, 0x08, 0xf6, 0x40, 0x28, 0x04, 0x75, 0x0b, 0xd9,
        0x45, 0x28, 0xd8, 0x0d,
    };
    append_u32(cave, static_cast<std::uint32_t>(kNameplatePlayerConstant));
    cave.insert(cave.end(), {0xeb, 0x06, 0xd9, 0x05});
    append_u32(cave, static_cast<std::uint32_t>(kNameplateMonsterConstant));
    cave.insert(cave.end(), {
        0x51, 0x51, 0xd9, 0x5c, 0x24, 0x04, 0xd9, 0x05, 0x84, 0x76,
        0x96, 0x00, 0xd9, 0x1c, 0x24, 0x6a, 0x00,
    });
    if (!append_jump(cave, 0xe8, kNameplateCave + cave.size(),
                     kNameplateCallTarget) ||
        !append_jump(cave, 0xe9, kNameplateCave + cave.size(), kNameplateReturn))
        return false;
    cave.resize(0x50, 0xcc);
    const float player = kNameplatePlayerRange;
    const float monster = static_cast<float>(monster_range);
    std::memcpy(cave.data() + kNameplatePlayerConstant - kNameplateCave,
                &player, sizeof(player));
    std::memcpy(cave.data() + kNameplateMonsterConstant - kNameplateCave,
                &monster, sizeof(monster));
    return write_process(process, kNameplateCave, cave.data(), cave.size()) &&
        write_process(process, kNameplateHook, hook.data(), hook.size());
}

struct NameplateDwordPatch {
    std::uintptr_t address;
    std::uint32_t expected;
    std::uint32_t replacement;
};

bool read_dword(HANDLE process, std::uintptr_t address, std::uint32_t* value) {
    return read_process(process, address, value, sizeof(*value));
}

bool write_dword(HANDLE process, std::uintptr_t address, std::uint32_t value) {
    return write_process(process, address, &value, sizeof(value));
}

bool patch_nameplate_table(HANDLE process) {
    constexpr std::uint32_t kOldTableBase = 0x02090d30;
    constexpr std::uint32_t kOldTableCount = 0x015e;
    constexpr std::uint32_t kTableStride = 0x0334;
    constexpr std::uint32_t kOldTableEnd =
        kOldTableBase + kOldTableCount * kTableStride;
    constexpr std::uint32_t kNewTableCount = 0x0400;
    constexpr std::size_t kTableBytes =
        static_cast<std::size_t>(kNewTableCount) * kTableStride;

    std::uint32_t current_count = 0;
    if (!read_dword(process, 0x004898a5, &current_count))
        return false;
    if (current_count == kNewTableCount) return true;
    if (current_count != kOldTableCount) return false;

    const auto check = [&](std::initializer_list<std::uintptr_t> addresses,
                           std::uint32_t expected) {
        for (const auto address : addresses) {
            std::uint32_t current = 0;
            if (!read_dword(process, address, &current) ||
                current != expected)
                return false;
        }
        return true;
    };
    if (!check({0x00489891, 0x004898b2, 0x00489967, 0x004899a9,
                0x004899cf, 0x004899f1, 0x00489a12, 0x00489a3a,
                0x00489ab0, 0x00797499, 0x0079a980},
               kOldTableBase) ||
        !check({0x004897f8, 0x004898c5}, kOldTableBase + kTableStride) ||
        !check({0x004897d7}, kOldTableBase + kTableStride + 0x10) ||
        !check({0x00489920}, kOldTableBase + 2 * kTableStride - 4) ||
        !check({0x00489816, 0x004898d6}, kOldTableEnd) ||
        !check({0x004897ee}, kOldTableEnd + 0x10) ||
        !check({0x00489949}, kOldTableEnd + 0x330) ||
        !check({0x00489839, 0x0048984d, 0x00489861, 0x00489875,
                0x00489a7c, 0x00489a96},
               kOldTableBase + 0x28) ||
        !check({0x004898a5, 0x00489957, 0x0048999b, 0x004899b9,
                0x004899df, 0x00489a04, 0x00489a27, 0x00489a6b,
                0x00489a88, 0x0079748f, 0x0079a976},
               kOldTableCount))
        return false;

    auto* allocation = VirtualAllocEx(
        process, nullptr, kTableBytes, MEM_COMMIT | MEM_RESERVE,
        PAGE_READWRITE);
    if (allocation == nullptr) return false;
    const auto table_base = reinterpret_cast<std::uintptr_t>(allocation);
    if (table_base > 0xffffffffU ||
        kTableBytes - 1U > 0xffffffffU - table_base) {
        VirtualFreeEx(process, allocation, 0, MEM_RELEASE);
        return false;
    }
    const auto new_table_base = static_cast<std::uint32_t>(table_base);
    const auto new_table_end = new_table_base + kNewTableCount * kTableStride;

    std::vector<NameplateDwordPatch> patches;
    const auto add = [&](std::initializer_list<std::uintptr_t> addresses,
                         std::uint32_t expected, std::uint32_t replacement) {
        for (const auto address : addresses)
            patches.push_back({address, expected, replacement});
    };
    add({0x00489891, 0x004898b2, 0x00489967, 0x004899a9, 0x004899cf,
         0x004899f1, 0x00489a12, 0x00489a3a, 0x00489ab0, 0x00797499,
         0x0079a980},
        kOldTableBase, new_table_base);
    add({0x004897f8, 0x004898c5}, kOldTableBase + kTableStride,
        new_table_base + kTableStride);
    add({0x004897d7}, kOldTableBase + kTableStride + 0x10,
        new_table_base + kTableStride + 0x10);
    add({0x00489920}, kOldTableBase + 2 * kTableStride - 4,
        new_table_base + 2 * kTableStride - 4);
    add({0x00489816, 0x004898d6}, kOldTableEnd, new_table_end);
    add({0x004897ee}, kOldTableEnd + 0x10, new_table_end + 0x10);
    add({0x00489949}, kOldTableEnd + 0x330, new_table_end + 0x330);
    add({0x00489839, 0x0048984d, 0x00489861, 0x00489875, 0x00489a7c,
         0x00489a96},
        kOldTableBase + 0x28, new_table_base + 0x28);
    add({0x004898a5, 0x00489957, 0x0048999b, 0x004899b9, 0x004899df,
         0x00489a04, 0x00489a27, 0x00489a6b, 0x00489a88, 0x0079748f,
         0x0079a976},
        kOldTableCount, kNewTableCount);

    for (const auto& patch : patches) {
        if (!write_dword(process, patch.address, patch.replacement)) {
            VirtualFreeEx(process, allocation, 0, MEM_RELEASE);
            return false;
        }
    }
    return true;
}

bool patch_realmwar_relic_map(HANDLE process) {
    std::vector<std::uint8_t> selector_current(5);
    if (!read_process(process, kRealmWarRegionSelectorHook,
                      selector_current.data(), selector_current.size()) ||
        !same_bytes(selector_current, {0xe8, 0x1e, 0x11, 0x05, 0x00}))
        return false;

    std::vector<std::uint8_t> mapper_current(5);
    if (!read_process(process, kRealmWarMapIndexMapperHook,
                      mapper_current.data(), mapper_current.size()) ||
        !same_bytes(mapper_current, {0x83, 0xe8, 0x00, 0x74, 0x3f}))
        return false;

    auto* selector_allocation = VirtualAllocEx(
        process, nullptr, kRealmWarRegionSelectorCaveSize,
        MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
    if (selector_allocation == nullptr) return false;
    const auto selector_cave_address =
        reinterpret_cast<std::uintptr_t>(selector_allocation);
    const auto selector_cave =
        build_realmwar_region_selector_cave(selector_cave_address);
    if (!selector_cave ||
        !write_process(process, selector_cave_address, selector_cave->data(),
                       selector_cave->size())) {
        VirtualFreeEx(process, selector_allocation, 0, MEM_RELEASE);
        return false;
    }

    std::vector<std::uint8_t> selector_hook;
    if (!append_jump(selector_hook, 0xe9, kRealmWarRegionSelectorHook,
                     selector_cave_address) ||
        !write_process(process, kRealmWarRegionSelectorHook,
                       selector_hook.data(), selector_hook.size())) {
        VirtualFreeEx(process, selector_allocation, 0, MEM_RELEASE);
        return false;
    }

    auto* mapper_allocation = VirtualAllocEx(
        process, nullptr, kRealmWarMapIndexMapperCaveSize,
        MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
    if (mapper_allocation == nullptr) return false;
    const auto mapper_cave_address =
        reinterpret_cast<std::uintptr_t>(mapper_allocation);
    const auto mapper_cave = build_realmwar_map_index_cave(mapper_cave_address);
    if (!mapper_cave ||
        !write_process(process, mapper_cave_address, mapper_cave->data(),
                       mapper_cave->size())) {
        VirtualFreeEx(process, mapper_allocation, 0, MEM_RELEASE);
        return false;
    }

    std::vector<std::uint8_t> mapper_hook;
    if (!append_jump(mapper_hook, 0xe9, kRealmWarMapIndexMapperHook,
                     mapper_cave_address) ||
        !write_process(process, kRealmWarMapIndexMapperHook,
                       mapper_hook.data(), mapper_hook.size()))
        return false;
    return true;
}

// btui_stats_panel.dll (the resizable Stats panel and the character select
// patch) ships beside this helper in the in-game UI runtime. Optional: a
// client it cannot be installed in keeps its stock panel and list.
void patch_stats_panel(HANDLE process) {
    std::vector<std::string> start_exports;
    if (environment_value(L"BT_LAUNCHER_STATS_PANEL") == L"1")
        start_exports.emplace_back(bt_stats_panel::kStatsPanelStartExport);
    if (environment_value(L"BT_LAUNCHER_CHARACTER_SELECT") == L"1")
        start_exports.emplace_back(bt_stats_panel::kCharacterSelectStartExport);
    if (environment_value(L"BT_LAUNCHER_LEGACY_ICONS") == L"1")
        start_exports.emplace_back(bt_stats_panel::kLegacyIconsStartExport);
    if (environment_value(L"BT_LAUNCHER_WEATHER") == L"1")
        start_exports.emplace_back(bt_stats_panel::kWeatherStartExport);
    if (environment_value(L"BT_LAUNCHER_WEATHER_COMMANDS") == L"1")
        start_exports.emplace_back(bt_stats_panel::kWeatherCommandsExport);
    if (start_exports.empty()) return;
    std::wstring path(MAX_PATH, L'\0');
    const DWORD length = GetModuleFileNameW(nullptr, path.data(), MAX_PATH);
    if (length == 0 || length >= MAX_PATH) return;
    path.resize(length);
    path = path.substr(0, path.find_last_of(L"\\/") + 1) + L"btui_stats_panel.dll";
    if (GetFileAttributesW(path.c_str()) == INVALID_FILE_ATTRIBUTES) return;
    if (!bt_stats_panel::apply_startup(process, path, start_exports))
        std::wcerr << L"Stats panel runtime patch failed; the stock panel is kept.\n";
}

bool patch_runtime(HANDLE process) {
    // Normal NPC stale-update expiry: 10,000 -> 30,000 milliseconds.
    // Match the complete mov edx instruction before changing its immediate.
    if (!apply_checked_patch(process, 0x00417e16,
                             {0xba, 0x10, 0x27, 0x00, 0x00},
                             {0xba, 0x30, 0x75, 0x00, 0x00}))
        return false;
    // Drop Sleep(1000) after scene loading. World entry still waits for the
    // server replies before rendering. Keep in sync with game-patches.ts.
    if (!apply_checked_patch(
            process, 0x004431dc,
            {0x68, 0xe8, 0x03, 0x00, 0x00, 0xff, 0x15, 0x64, 0xc1, 0x79, 0x00},
            {0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90}))
        return false;
    if (!bt_world_entry::apply_startup(process)) return false;
    // Launcher setting "Blackthorn item tooltips" off: stock DAoC tooltips.
    if (environment_value(L"BT_LAUNCHER_DISABLE_ITEM_TOOLTIPS") != L"1" &&
        !bt_tooltips::apply_startup(process)) {
        std::wcerr << L"Native item tooltip runtime patch failed. See the preceding Native tooltip patch diagnostics in launcher.log.\n";
        return false;
    }
    if (!bt_instrument_scale::apply_startup(process)) {
        std::wcerr << L"Instrument-scale runtime patch failed. Restore a compatible unmodified client.\n";
        return false;
    }
    patch_stats_panel(process);
    if (environment_value(L"BT_LAUNCHER_DISABLE_DRAW_DISTANCE_PATCH") != L"1" &&
        !bt_draw_distance::apply_startup(process)) {
        std::wcerr << L"Draw-distance runtime patch failed. Restore a compatible client without the old draw-distance DLL patch.\n";
        return false;
    }
    if (!apply_checked_patch(process, kCameraDistanceDefault,
                             {0x00, 0x00, 0xfa, 0x43},
                             {0x00, 0x00, 0x16, 0x44}))
        return false;
    // The INI loader clamps the persisted distance against this separate
    // global limit. Keep it in sync with the setter's 600.0f default above.
    if (!apply_checked_patch(process, kCameraDistanceLimit,
                             {0x00, 0x00, 0xfa, 0x43},
                             {0x00, 0x00, 0x16, 0x44}))
        return false;
    if (!apply_checked_patch(
            process, kSpellEffectsDisplayMessage,
            {0x73, 0x65, 0x74, 0x47, 0x72, 0x6f, 0x75, 0x70},
            {0x25, 0x73, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00}))
        return false;
    if (!patch_minimap_zone_title(process)) return false;
    if (!patch_realmwar_relic_map(process)) return false;
    if (!apply_checked_patch(
            process, 0x005dfb05,
            {0xcc, 0xcc, 0xcc, 0xcc, 0xcc, 0xcc, 0xcc, 0xcc, 0xcc, 0xcc,
             0xcc, 0xcc},
            {0x57, 0x6a, 0x01, 0x8d, 0x45, 0xf0, 0x50, 0xe9, 0xe7, 0xbb,
             0xf1, 0xff}) ||
        !apply_checked_patch(process, 0x004fb6f2,
                             {0x57, 0x57, 0x8d, 0x45, 0xf0, 0x50},
                             {0xe9, 0x0e, 0x44, 0x0e, 0x00, 0x90}) ||
        !apply_checked_patch(
            process, 0x005dfb20,
            {0xcc, 0xcc, 0xcc, 0xcc, 0xcc, 0xcc, 0xcc, 0xcc, 0xcc, 0xcc,
             0xcc, 0xcc, 0xcc},
            {0x33, 0xc0, 0x50, 0x6a, 0x01, 0x89, 0x45, 0xe8, 0xe9, 0xd5,
             0xf9, 0xf7, 0xff}) ||
        !apply_checked_patch(process, 0x0055f4fb,
                             {0x33, 0xc0, 0x50, 0x50, 0x89, 0x45, 0xe8},
                             {0xe9, 0x20, 0x06, 0x08, 0x00, 0x90, 0x90}))
        return false;
    if (!patch_nameplate_table(process)) return false;
    if (!patch_siege_vehicle(process)) return false;
    if (!apply_checked_patch(process, kTrainerMoveCloseBranch, {0x74},
                             {0xeb}))
        return false;

    const auto monster_range = configured_nameplate_range();
    if (monster_range && !patch_nameplate(process, *monster_range)) return false;

    const auto char_patches =
        environment_value(L"BT_LAUNCHER_CHAR_PATCHES").value_or(L"");
    const auto button_patches =
        environment_value(L"BT_LAUNCHER_BUTTON_PATCHES").value_or(L"");
    if (!patch_offset_list(
            process, char_patches,
            {0xc7, 0x45, 0xec, 0x00, 0x00, 0x00, 0x00}) ||
        !patch_offset_list(process, button_patches, {0x6a, 0x5a}))
        return false;
    return true;
}
}  // namespace

int wmain(int argc, wchar_t** argv) {
    if (argc < 2) {
        std::wcerr << L"Usage: btui_game_launcher.exe <game> [arguments...]\n";
        return 64;
    }
    std::wstring command_line;
    for (int i = 1; i < argc; ++i) {
        if (!command_line.empty()) command_line.push_back(L' ');
        command_line += quote(argv[i]);
    }
    std::vector<wchar_t> mutable_command(command_line.begin(),
                                         command_line.end());
    mutable_command.push_back(L'\0');

    std::wstring working_directory = argv[1];
    const auto separator = working_directory.find_last_of(L"\\/");
    working_directory =
        separator == std::wstring::npos ? L"." : working_directory.substr(0, separator);

    STARTUPINFOW startup{};
    startup.cb = sizeof(startup);
    PROCESS_INFORMATION child{};
    if (!CreateProcessW(argv[1], mutable_command.data(), nullptr, nullptr, FALSE,
                        CREATE_SUSPENDED, nullptr, working_directory.c_str(),
                        &startup, &child)) {
        std::wcerr << L"CreateProcessW failed: " << GetLastError() << L"\n";
        return 1;
    }
    if (!uses_embedded_rsa_key(argv[1]) && !patch_startup(child.hProcess)) {
        std::wcerr << L"Failed to apply the DAoC startup patch.\n";
        TerminateProcess(child.hProcess, 2);
        CloseHandle(child.hThread);
        CloseHandle(child.hProcess);
        return 2;
    }
    if (environment_value(L"BT_LAUNCHER_DISABLE_RUNTIME_PATCHES") != L"1" &&
        !patch_runtime(child.hProcess)) {
        std::wcerr << L"Failed to apply the DAoC runtime patches.\n";
        TerminateProcess(child.hProcess, 2);
        CloseHandle(child.hThread);
        CloseHandle(child.hProcess);
        return 2;
    }
    std::wcout << L"BT_GAME_PID=" << child.dwProcessId << std::endl;
    if (ResumeThread(child.hThread) == static_cast<DWORD>(-1)) {
        TerminateProcess(child.hProcess, 3);
        CloseHandle(child.hThread);
        CloseHandle(child.hProcess);
        return 3;
    }
    CloseHandle(child.hThread);
    WaitForSingleObject(child.hProcess, INFINITE);
    DWORD exit_code = 1;
    GetExitCodeProcess(child.hProcess, &exit_code);
    CloseHandle(child.hProcess);
    return static_cast<int>(exit_code);
}
