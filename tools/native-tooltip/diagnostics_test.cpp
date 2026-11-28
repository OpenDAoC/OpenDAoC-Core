// Exercise every installation failure without a client or a running game.
#include <windows.h>
#include <cstdint>
#include <cstring>
#include <iostream>
#include <sstream>
#include <stdexcept>
#include <unordered_map>
#include <vector>

namespace {
enum class Fault {
    none, read, short_read, mismatch, allocation, wrong_allocation,
    write, short_write, verification, section_protection, payload_flush,
    hook_protection, hook_restore, hook_flush
};
Fault fault{};
std::unordered_map<std::uintptr_t, std::vector<std::uint8_t>> memory;
unsigned hook_writes{}, frees{};
constexpr std::uintptr_t payload_base = 0x4000000;

BOOL WINAPI read_memory(HANDLE, LPCVOID address, LPVOID target, SIZE_T size, SIZE_T* count) {
    if (fault == Fault::read) { SetLastError(ERROR_PARTIAL_COPY); return FALSE; }
    const auto& bytes = memory.at(reinterpret_cast<std::uintptr_t>(address));
    *count = fault == Fault::short_read ? size - 1 : size;
    std::memcpy(target, bytes.data(), *count);
    return TRUE;
}
BOOL WINAPI write_memory(HANDLE, LPVOID address, LPCVOID source, SIZE_T size, SIZE_T* count) {
    if (fault == Fault::write) { SetLastError(ERROR_ACCESS_DENIED); return FALSE; }
    const auto key = reinterpret_cast<std::uintptr_t>(address);
    if (key < payload_base) ++hook_writes;
    *count = fault == Fault::short_write ? size - 1 : size;
    const auto* begin = static_cast<const std::uint8_t*>(source);
    memory[key] = std::vector<std::uint8_t>(begin, begin + size);
    if (fault == Fault::verification) memory[key][0] ^= 1;
    return TRUE;
}
LPVOID WINAPI allocate_memory(HANDLE, LPVOID address, SIZE_T, DWORD, DWORD) {
    if (fault == Fault::allocation) { SetLastError(ERROR_INVALID_ADDRESS); return nullptr; }
    if (fault == Fault::wrong_allocation) return reinterpret_cast<void*>(payload_base + 0x10000);
    return address;
}
BOOL WINAPI free_memory(HANDLE, LPVOID, SIZE_T, DWORD) { ++frees; return TRUE; }
BOOL WINAPI protect_memory(HANDLE, LPVOID address, SIZE_T, DWORD protection, PDWORD old) {
    const bool section = reinterpret_cast<std::uintptr_t>(address) >= payload_base;
    if ((section && fault == Fault::section_protection) ||
        (!section && protection == PAGE_EXECUTE_READWRITE && fault == Fault::hook_protection) ||
        (!section && protection == PAGE_EXECUTE_READ && fault == Fault::hook_restore)) {
        SetLastError(ERROR_ACCESS_DENIED);
        return FALSE;
    }
    *old = PAGE_EXECUTE_READ;
    return TRUE;
}
BOOL WINAPI flush_memory(HANDLE, LPCVOID address, SIZE_T) {
    if ((reinterpret_cast<std::uintptr_t>(address) >= payload_base && fault == Fault::payload_flush) ||
        (reinterpret_cast<std::uintptr_t>(address) < payload_base && fault == Fault::hook_flush)) {
        SetLastError(ERROR_INVALID_FUNCTION);
        return FALSE;
    }
    return TRUE;
}
SIZE_T WINAPI query_memory(HANDLE, LPCVOID, PMEMORY_BASIC_INFORMATION info, SIZE_T) {
    *info = {};
    info->BaseAddress = reinterpret_cast<void*>(payload_base);
    info->AllocationBase = info->BaseAddress;
    info->RegionSize = 0x10000;
    info->State = MEM_COMMIT;
    info->Protect = PAGE_READWRITE;
    info->Type = MEM_PRIVATE;
    // Deliberately clobber LastError to catch diagnostics that capture it late.
    SetLastError(ERROR_BAD_ENVIRONMENT);
    return sizeof(*info);
}
}

#define ReadProcessMemory read_memory
#define WriteProcessMemory write_memory
#define VirtualAllocEx allocate_memory
#define VirtualFreeEx free_memory
#define VirtualProtectEx protect_memory
#define FlushInstructionCache flush_memory
#define VirtualQueryEx query_memory
#include "../../apps/launcher/native/btui-ingame/src/tooltip_patch_win.h"
#undef ReadProcessMemory
#undef WriteProcessMemory
#undef VirtualAllocEx
#undef VirtualFreeEx
#undef VirtualProtectEx
#undef FlushInstructionCache
#undef VirtualQueryEx

static void require(bool value) { if (!value) throw std::runtime_error("Diagnostic assertion failed"); }
static std::wstring run(Fault injected, bool expected_success = false) {
    memory.clear(); hook_writes = 0; frees = 0; fault = injected;
    for (const auto& hook : bt_tooltips::hooks)
        memory[hook.address] = bt_tooltips::decode(hook.expected);
    if (fault == Fault::mismatch) memory[bt_tooltips::hooks[0].address][0] = 0xcc;
    std::wostringstream log;
    // Non-default formatting must survive both failure and byte logging.
    log << std::hex << std::setfill(L'_');
    const auto flags = log.flags();
    require(bt_tooltips::apply_startup(reinterpret_cast<HANDLE>(1), log) == expected_success);
    require(log.flags() == flags && log.fill() == L'_');
    return log.str();
}
int main() {
    try {
        const struct { Fault fault; const wchar_t* diagnostic; } cases[] = {
            {Fault::read, L"stage=validate-hook"},
            {Fault::short_read, L"transferred=4"},
            {Fault::mismatch, L"actual=cc"},
            {Fault::allocation, L"stage=VirtualAllocEx-fixed-base"},
            {Fault::wrong_allocation, L"stage=VirtualAllocEx-fixed-base"},
            {Fault::write, L"stage=WriteProcessMemory"},
            {Fault::short_write, L"stage=WriteProcessMemory"},
            {Fault::verification, L"stage=verify-write"},
            {Fault::section_protection, L"stage=protect-section"},
            {Fault::payload_flush, L"stage=flush-payload"},
            {Fault::hook_protection, L"stage=unprotect-hook"},
            {Fault::hook_restore, L"stage=restore-hook"},
            {Fault::hook_flush, L"stage=flush-hook"},
        };
        for (const auto& test : cases) {
            // An occupied fixed base skips the patch (stock tooltips) and lets
            // the game launch; every other failure stops the launch.
            const bool skips = test.fault == Fault::allocation ||
                               test.fault == Fault::wrong_allocation;
            const auto log = run(test.fault, skips);
            if (skips) require(log.find(L"Native tooltip patch skipped") != std::wstring::npos);
            require(log.find(test.diagnostic) != std::wstring::npos);
            require(log.find(L"address=0x") != std::wstring::npos);
            require(log.find(L"region_size=0x") != std::wstring::npos);
            if (test.fault == Fault::read)
                require(log.find(L"win32_error=299") != std::wstring::npos);
            if (test.fault == Fault::allocation)
                require(log.find(L"win32_error=487") != std::wstring::npos);
            if (test.fault == Fault::wrong_allocation) require(frees == 1);
            if (test.fault <= Fault::payload_flush) require(hook_writes == 0);
        }
        run(Fault::none, true);
        require(hook_writes == sizeof(bt_tooltips::hooks) / sizeof(bt_tooltips::hooks[0]));
        std::cout << "PASS: 13 injected failures, preserved errors/formatting, success installs all hooks\n";
    } catch (const std::exception& error) { std::cerr << error.what() << '\n'; return 1; }
}
