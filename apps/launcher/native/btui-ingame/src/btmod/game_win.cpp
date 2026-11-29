#include "btmod/game.h"

#include "btmod/crash_report.h"

#include "btmod/game1127_symbols.generated.h"

#include <windows.h>

#include <atomic>
#include <filesystem>
#include <fstream>
#include <mutex>

namespace btmod
{
namespace
{
constexpr wchar_t kGameModuleName[] = L"game1127.dll";
std::mutex g_log_mutex;
}  // namespace

void Log(const wchar_t* owner, const wchar_t* message)
{
    wchar_t crumb[200]{};
    swprintf_s(crumb, L"[%s] %.*s", owner, 180, message);
    crash::Breadcrumb(crumb);
    OutputDebugStringW(L"[btmod:");
    OutputDebugStringW(owner);
    OutputDebugStringW(L"] ");
    OutputDebugStringW(message);
    OutputDebugStringW(L"\n");
    wchar_t game_path[MAX_PATH]{};
    if (GetModuleFileNameW(GetModuleHandleW(kGameModuleName), game_path, MAX_PATH) == 0) return;
    std::scoped_lock lock(g_log_mutex);
    std::wofstream log(std::filesystem::path(game_path).parent_path() / L"btmod.log", std::ios::app);
    if (log) log << L"pid=" << GetCurrentProcessId() << L" [" << owner << L"] " << message << L'\n';
}

namespace game
{
std::uintptr_t Base()
{
    // Called from per-object hooks. GetModuleHandleW takes the loader lock and
    // was a measurable share of the frame; the base never changes once loaded.
    static std::atomic<std::uintptr_t> cached{0U};
    std::uintptr_t base = cached.load(std::memory_order_relaxed);
    if (base == 0U)
    {
        base = reinterpret_cast<std::uintptr_t>(GetModuleHandleW(kGameModuleName));
        cached.store(base, std::memory_order_relaxed);
    }
    return base;
}

std::uintptr_t Address(std::uintptr_t va)
{
    const std::uintptr_t base = Base();
    return base == 0U ? 0U : base + va - kImageBase;
}

bool IsExpectedBuild()
{
    const std::uintptr_t base = Base();
    if (base == 0U) return false;
    IMAGE_DOS_HEADER dos{};
    IMAGE_NT_HEADERS32 nt{};
    if (!Read(base, &dos) || dos.e_magic != IMAGE_DOS_SIGNATURE ||
        !Read(base + static_cast<std::uintptr_t>(dos.e_lfanew), &nt) ||
        nt.Signature != IMAGE_NT_SIGNATURE)
        return false;
    return nt.FileHeader.TimeDateStamp == game1127::kTimeDateStamp &&
        nt.OptionalHeader.SizeOfImage == game1127::kSizeOfImage;
}
}  // namespace game

bool ReadBytes(std::uintptr_t address, void* out, std::size_t size)
{
    if (address == 0U) return false;
    __try
    {
        std::memcpy(out, reinterpret_cast<const void*>(address), size);
        return true;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return false;
    }
}

bool WriteBytes(std::uintptr_t address, const void* bytes, std::size_t size)
{
    if (address == 0U) return false;
    DWORD old_protection{};
    if (!VirtualProtect(reinterpret_cast<void*>(address), size, PAGE_EXECUTE_READWRITE,
            &old_protection))
        return false;
    bool ok = true;
    __try
    {
        std::memcpy(reinterpret_cast<void*>(address), bytes, size);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        ok = false;
    }
    DWORD ignored{};
    VirtualProtect(reinterpret_cast<void*>(address), size, old_protection, &ignored);
    FlushInstructionCache(GetCurrentProcess(), reinterpret_cast<void*>(address), size);
    return ok;
}

std::uintptr_t Follow(std::uintptr_t base, const std::uintptr_t* offsets, std::size_t count)
{
    std::uintptr_t address = base;
    for (std::size_t i = 0; i < count; ++i)
    {
        std::uint32_t next{};
        if (!Read(address, &next) || next == 0U) return 0U;
        address = static_cast<std::uintptr_t>(next) + offsets[i];
    }
    return address;
}
}  // namespace btmod
