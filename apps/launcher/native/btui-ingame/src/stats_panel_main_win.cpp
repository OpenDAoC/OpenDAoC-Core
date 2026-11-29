// btui_stats_panel.dll: launcher runtime patches that need code in the game.
//
// The launcher ships this DLL in its in-game UI runtime and, while the game is
// still suspended, hooks the client's entry point to load it and call the start
// export of each feature that is on (node-src/native/stats-panel-patch.ts and
// stats_panel_patch_win.h). No client file is modified.
// - BtuiStartStatsPanel: the resizable Stats panel. The panel lives in
//   stats_window_scale_win.cpp and the text in stats_window_{text,fonts}_win.cpp.
// - BtuiStartCharacterSelect: character select fitted to the window, with a
//   rested bar under each character (character_select_win.cpp).
// - BtuiStartLegacyIcons: Shrouded Isles spell and style icons, borders
//   painted in, instead of composed ones (legacy_icons_win.cpp).
// - BtuiStartWeather: heavy rain, snow, storm haze, lightning and thunder in
//   the server's storms (btmod/weather_win.cpp), plus the tree and water
//   effects. They draw through the D3D worker (btmod::d3d_queue), which the
//   shared startup below installs for either export: weather works with the
//   resizable Stats panel off (it used to need it, and players who turned the
//   panel off lost weather, trees and water without a word).
// - BtuiAllowWeatherCommands: /weatherfx answers in chat; the launcher calls
//   it for GM accounts only (others get the server's "No such command").
// - BtuiStartMonsterCorpses: a monster's body stays on the ground and
//   answers a right-click (btmod/monster_corpse_win.cpp).
#include "character_select_win.h"
#include "legacy_icons_win.h"
#include "stats_window_scale_win.h"

#include "btmod/crash_report.h"
#include "btmod/d3d_queue.h"
#include "btmod/monster_corpse.h"
#include "btmod/stability.h"
#include "btmod/water.h"
#include "btmod/weather.h"
#include "btmod/trees.h"

#include <windows.h>

#include <d3d9.h>
#include <MinHook.h>

#include <algorithm>
#include <array>
#include <atomic>
#include <filesystem>
#include <fstream>
#include <string>

namespace
{
constexpr wchar_t kGameModuleName[] = L"game1127.dll";
constexpr wchar_t kDummyWindowClass[] = L"BlackthornStatsPanelD3d9DummyWindow";
constexpr std::size_t kSetTextureVtableIndex = 65;
constexpr std::size_t kSetSamplerStateVtableIndex = 69;
constexpr std::size_t kSetPixelShaderVtableIndex = 107;

HMODULE g_module{};
std::atomic_bool g_started{};
// What the startup thread installs: set by the start exports, which the
// launcher's entry hook calls back to back before the game creates its
// renderer, so the thread (waiting for d3d9.dll) sees both.
std::atomic_bool g_want_panel{};
std::atomic_bool g_want_weather{};

void Log(const wchar_t* message)
{
    btmod::crash::Breadcrumb(message);
    OutputDebugStringW(L"[btui-stats-panel] ");
    OutputDebugStringW(message);
    OutputDebugStringW(L"\n");
    wchar_t game_path[MAX_PATH]{};
    if (GetModuleFileNameW(GetModuleHandleW(kGameModuleName), game_path, MAX_PATH) == 0) return;
    std::wofstream log(std::filesystem::path(game_path).parent_path() / L"btui-stats-panel.log",
        std::ios::app);
    if (log) log << L"pid=" << GetCurrentProcessId() << L" " << message << L'\n';
}

// The device methods the panel hooks, read from a throwaway device's vtable:
// every device of the process shares it.
bool FindDeviceMethods(btui::stats_window::DeviceMethods* methods, void*** device_vtable)
{
    const HMODULE d3d9 = GetModuleHandleW(L"d3d9.dll");
    const auto create = d3d9 != nullptr
        ? reinterpret_cast<decltype(&Direct3DCreate9)>(GetProcAddress(d3d9, "Direct3DCreate9"))
        : nullptr;
    if (create == nullptr) return false;

    WNDCLASSW window_class{};
    window_class.lpfnWndProc = DefWindowProcW;
    window_class.hInstance = g_module;
    window_class.lpszClassName = kDummyWindowClass;
    RegisterClassW(&window_class);
    const HWND window = CreateWindowExW(0, kDummyWindowClass, L"", WS_OVERLAPPED, 0, 0, 1, 1,
        nullptr, nullptr, g_module, nullptr);
    IDirect3D9* direct3d = window != nullptr ? create(D3D_SDK_VERSION) : nullptr;
    IDirect3DDevice9* device{};
    if (direct3d != nullptr)
    {
        D3DPRESENT_PARAMETERS parameters{};
        parameters.BackBufferWidth = 1;
        parameters.BackBufferHeight = 1;
        parameters.BackBufferFormat = D3DFMT_UNKNOWN;
        parameters.BackBufferCount = 1;
        parameters.SwapEffect = D3DSWAPEFFECT_DISCARD;
        parameters.hDeviceWindow = window;
        parameters.Windowed = TRUE;
        for (const D3DDEVTYPE type : {D3DDEVTYPE_HAL, D3DDEVTYPE_REF, D3DDEVTYPE_NULLREF})
        {
            if (SUCCEEDED(direct3d->CreateDevice(D3DADAPTER_DEFAULT, type, window,
                    D3DCREATE_SOFTWARE_VERTEXPROCESSING, &parameters, &device)))
                break;
        }
    }
    bool found = false;
    if (device != nullptr)
    {
        void** vtable = *reinterpret_cast<void***>(device);
        *methods = {vtable[kSetSamplerStateVtableIndex], vtable[kSetTextureVtableIndex],
            vtable[kSetPixelShaderVtableIndex]};
        // A copy: the table does not outlive this throwaway device.
        static void* vtable_copy[119]{};
        std::copy_n(vtable, 119, vtable_copy);
        *device_vtable = vtable_copy;
        found = true;
        device->Release();
    }
    if (direct3d != nullptr) direct3d->Release();
    if (window != nullptr) DestroyWindow(window);
    UnregisterClassW(kDummyWindowClass, g_module);
    return found;
}

DWORD WINAPI Initialize(void*)
{
    // The entry hook runs before DAoC creates its renderer.
    for (int attempt = 0; attempt < 1200; ++attempt)
    {
        if (GetModuleHandleW(kGameModuleName) != nullptr && GetModuleHandleW(L"d3d9.dll") != nullptr)
        {
            const MH_STATUS status = MH_Initialize();
            btui::stats_window::DeviceMethods methods;
            void** device_vtable{};
            if ((status != MH_OK && status != MH_ERROR_ALREADY_INITIALIZED) ||
                !FindDeviceMethods(&methods, &device_vtable))
            {
                Log(L"Stats window scale: could not prepare its hooks.");
                return 1U;
            }
            btmod::stability::Install(&Log, device_vtable);
            // The panel when asked for; the D3D worker for the panel (only if
            // its hooks went in, as before) or, without the panel, for weather.
            const bool want_panel = g_want_panel.load();
            const bool panel = want_panel && btui::stats_window::Install(&Log, methods);
            const bool queue = want_panel ? panel
                                          : g_want_weather.load() && btmod::d3d_queue::HookDeviceWithoutPanel(&Log, device_vtable);
            if (queue && btmod::stability::WantsD3dQueue())
            {
                btmod::d3d_queue::Install(&Log, device_vtable, !btmod::stability::OwnsPresent());
                btmod::d3d_queue::InstallImpostors(&Log);
            }
            return 0U;
        }
        Sleep(100);
    }
    Log(L"Stats window scale: timed out waiting for game1127.dll and d3d9.dll.");
    return 2U;
}
// The shared startup thread, once for whichever export comes first.
void StartGraphics()
{
    if (g_started.exchange(true)) return;
    const HANDLE thread = CreateThread(nullptr, 0, Initialize, nullptr, 0, nullptr);
    if (thread != nullptr) CloseHandle(thread);
    else g_started.store(false);
}

// Crash reports (btmod/crash_report.h) for every launch that loads this DLL:
// the first export the launcher calls installs them, each notes its feature.
void StartCrashReports(const char* feature)
{
    btmod::crash::Install(&Log);
    btmod::crash::NoteFeature(feature);
}
}  // namespace

// Called once by the launcher's entry hook, on the game's main thread before
// its own startup code runs; the work happens on a thread of its own.
extern "C" __declspec(dllexport) void WINAPI BtuiStartStatsPanel()
{
    StartCrashReports("stats-panel");
    g_want_panel.store(true);
    StartGraphics();
}

// Called once by the launcher's entry hook, on the game's main thread before
// its own startup code runs. game1127.dll is mapped by then, which is all the
// character select patch needs.
extern "C" __declspec(dllexport) void WINAPI BtuiStartCharacterSelect()
{
    StartCrashReports("character-select");
    static std::atomic_bool started{};
    if (started.exchange(true)) return;
    btui::character_select::Install(&Log);
}

// Called once by the launcher's entry hook, on the game's main thread before
// its own startup code runs: the icon tables are read later in startup.
extern "C" __declspec(dllexport) void WINAPI BtuiStartLegacyIcons()
{
    StartCrashReports("legacy-icons");
    static std::atomic_bool started{};
    if (started.exchange(true)) return;
    btui::legacy_icons::Install(&Log);
}

// GM accounts only: /weatherfx is handled in the client instead of being sent
// to the server. Order against BtuiStartWeather does not matter.
extern "C" __declspec(dllexport) void WINAPI BtuiAllowWeatherCommands()
{
    StartCrashReports("weather-commands");
    btmod::weather::AllowCommands();
}

// Called once by the launcher's entry hook, on the game's main thread before
// its own startup code runs. Hooks the UI scene begin; drawing starts once the
// D3D worker has the device (started here too, so the Stats panel is optional).
extern "C" __declspec(dllexport) void WINAPI BtuiStartWeather()
{
    StartCrashReports("weather");
    static std::atomic_bool started{};
    if (started.exchange(true)) return;
    g_want_weather.store(true);
    const MH_STATUS status = MH_Initialize();
    if (status != MH_OK && status != MH_ERROR_ALREADY_INITIALIZED)
    {
        Log(L"Weather: MinHook unavailable.");
        return;
    }
    btmod::weather::Install(&Log);
    // The classic trees ride along: their wind follows the weather's.
    btmod::trees::Install(&Log);
    btmod::water::Install(&Log);
    // Their D3D worker, when the Stats panel didn't already start it.
    StartGraphics();
}

// Called once by the launcher's entry hook, on the game's main thread before
// its own startup code runs: a named monster's body stays on the ground and
// answers a right-click (the server sends the body; see btmod/monster_corpse.h).
extern "C" __declspec(dllexport) void WINAPI BtuiStartMonsterCorpses()
{
    StartCrashReports("monster-corpses");
    static std::atomic_bool started{};
    if (started.exchange(true)) return;
    const MH_STATUS status = MH_Initialize();
    if (status != MH_OK && status != MH_ERROR_ALREADY_INITIALIZED)
    {
        Log(L"Monster corpses: MinHook unavailable.");
        return;
    }
    btmod::monster_corpse::Install(&Log);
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
