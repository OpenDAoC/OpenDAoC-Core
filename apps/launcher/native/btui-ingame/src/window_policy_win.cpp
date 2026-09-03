#include <windows.h>
#include <commctrl.h>

#include <mutex>
#include <unordered_set>

namespace
{
constexpr UINT kMouseActivateMessage = WM_MOUSEACTIVATE;
constexpr LRESULT kNoActivate = MA_NOACTIVATE;
constexpr UINT_PTR kSubclassId = 0x42545549U;

std::mutex g_rootMutex;
std::unordered_set<HWND> g_roots;

LRESULT CALLBACK RootSubclassProc(
    HWND window,
    UINT message,
    WPARAM wParam,
    LPARAM lParam,
    UINT_PTR subclassId,
    DWORD_PTR referenceData)
{
    if (message == kMouseActivateMessage) return kNoActivate;
    return DefSubclassProc(window, message, wParam, lParam);
}

}

extern "C" __declspec(dllexport) BOOL BTUI_InstallNoActivateMousePolicy(HWND window)
{
    if (window == nullptr) return FALSE;

    {
        std::lock_guard lock(g_rootMutex);
        if (!g_roots.contains(window))
        {
            if (!SetWindowSubclass(
                    window, &RootSubclassProc, kSubclassId, 0))
                return FALSE;
            g_roots.insert(window);
        }
    }

    // Companion BrowserWindows are created with focusable:false. Chromium's
    // in-process render child then returns MA_NOACTIVATE for mouse activation,
    // which preserves the click. Do not replace child WNDPROCs here: those
    // widgets can be recreated on a different Chromium UI thread, and a
    // cross-thread WNDPROC handoff is exactly the kind of native state that can
    // survive a hide/show cycle and make a reused surface dead.
    return TRUE;
}

extern "C" __declspec(dllexport) BOOL BTUI_RemoveNoActivateMousePolicy(HWND window)
{
    if (window == nullptr) return FALSE;

    {
        std::lock_guard lock(g_rootMutex);
        if (g_roots.erase(window) != 0)
            RemoveWindowSubclass(window, &RootSubclassProc, kSubclassId);
    }
    return TRUE;
}
