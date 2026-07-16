#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <cstdint>
#include <cstring>

namespace
{
constexpr std::uintptr_t kProfileReloadWrapperRva = 0x0007E632;
constexpr WPARAM kDispatchWParam = 0x4254494E; // "BTIN"
constexpr LPARAM kDispatchLParam = 0x49554952; // "IUIR"

#pragma pack(push, 1)
struct ProfileReloadRequest
{
    std::uint32_t uiThreadId;
    std::uint32_t windowHandle;
    char characterName[64];
};
#pragma pack(pop)

static_assert(sizeof(ProfileReloadRequest) == 72, "Launcher and helper request layouts must match");

HINSTANCE g_module = nullptr;
HHOOK g_hook = nullptr;
volatile LONG g_pending = 0;
HWND g_window = nullptr;
char g_characterName[64] = {};

void ReloadProfileOnUiThread()
{
    HMODULE gameModule = GetModuleHandleW(L"game1127.dll");
    if (gameModule == nullptr)
    {
        return;
    }

    using ReloadProfileFn = void(__cdecl*)(const char*);
    const auto reload = reinterpret_cast<ReloadProfileFn>(
        reinterpret_cast<std::uintptr_t>(gameModule) + kProfileReloadWrapperRva);
    reload(g_characterName);
}

LRESULT CALLBACK CallWindowProcHook(int code, WPARAM wParam, LPARAM lParam)
{
    if (code >= 0 && lParam != 0)
    {
        const auto* message = reinterpret_cast<const CWPSTRUCT*>(lParam);
        if (message->hwnd == g_window && message->message == WM_NULL &&
            message->wParam == kDispatchWParam && message->lParam == kDispatchLParam &&
            InterlockedCompareExchange(&g_pending, 0, 1) == 1)
        {
            HHOOK hook = g_hook;
            g_hook = nullptr;
            if (hook != nullptr)
            {
                UnhookWindowsHookEx(hook);
            }

            ReloadProfileOnUiThread();
        }
    }

    return CallNextHookEx(nullptr, code, wParam, lParam);
}
} // namespace

extern "C" __declspec(dllexport) DWORD WINAPI ScheduleProfileReload(const ProfileReloadRequest* request)
{
    if (request == nullptr || request->uiThreadId == 0 || request->windowHandle == 0 ||
        request->characterName[0] == '\0')
    {
        return 0;
    }

    if (InterlockedCompareExchange(&g_pending, 1, 0) != 0)
    {
        // A previous UI-thread reload is still queued. Keeping one queued reload
        // avoids re-entering the client's UI loader from multiple messages.
        return 2;
    }

    std::memcpy(g_characterName, request->characterName, sizeof(g_characterName));
    g_characterName[sizeof(g_characterName) - 1] = '\0';

    g_window = reinterpret_cast<HWND>(static_cast<std::uintptr_t>(request->windowHandle));
    HHOOK hook = SetWindowsHookExW(
        WH_CALLWNDPROC, CallWindowProcHook, g_module, request->uiThreadId);
    if (hook == nullptr)
    {
        InterlockedExchange(&g_pending, 0);
        return 0;
    }

    g_hook = hook;
    DWORD_PTR messageResult = 0;
    const LRESULT sent = SendMessageTimeoutW(
        g_window,
        WM_NULL,
        kDispatchWParam,
        kDispatchLParam,
        SMTO_ABORTIFHUNG | SMTO_BLOCK,
        5000,
        &messageResult);

    // Require proof that the UI-thread hook ran, not just that Windows
    // accepted the message.
    if (sent == 0 || InterlockedCompareExchange(&g_pending, 0, 0) != 0)
    {
        g_hook = nullptr;
        UnhookWindowsHookEx(hook);
        InterlockedExchange(&g_pending, 0);
        return 0;
    }

    return 1;
}

BOOL WINAPI DllMain(HINSTANCE module, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        g_module = module;
        DisableThreadLibraryCalls(module);
    }
    return TRUE;
}
