#include "btui/edge_hit_mask.h"
#include "btui/spec_swap.h"
#include "btui/shared_surface.h"
#include "btui/clipboard_paste_policy.h"
#include "btui/keyboard_capture_policy.h"
#include "btui/input_repair_policy.h"
#include "btui/window_registry.h"
#include "btui/chat_item_links.h"
#include "btui/chat_coordinate_map.h"
#include "btui/chat_profile.h"
#include "btui/fixed_pointer_map.h"

#include <windows.h>
#include <windowsx.h>

#include <d3d9.h>
#define DIRECTINPUT_VERSION 0x0700
#include <dinput.h>
#include <MinHook.h>

#include <algorithm>
#include <array>
#include <atomic>
#include <cmath>
#include <cstdlib>
#include <cstring>
#include <cstdint>
#include <deque>
#include <filesystem>
#include <fstream>
#include <initializer_list>
#include <iterator>
#include <memory>
#include <mutex>
#include <optional>
#include <sstream>
#include <string>
#include <string_view>
#include <unordered_map>
#include <unordered_set>
#include <vector>

namespace
{
constexpr wchar_t kGameModuleName[] = L"game1127.dll";
constexpr wchar_t kDummyWindowClass[] = L"BlackthornBtuiD3d9DummyWindow";
constexpr std::size_t kResetVtableIndex = 16;
constexpr std::size_t kEndSceneVtableIndex = 42;
constexpr std::size_t kGetDeviceStateVtableIndex = 9;
constexpr std::size_t kGetDeviceDataVtableIndex = 10;
constexpr DWORD kOverlayFvf = D3DFVF_XYZRHW | D3DFVF_DIFFUSE | D3DFVF_TEX1;
// Size of the move / close / resize corner hit areas in logical (unscaled)
// page pixels. This matches CORNER_HIT_AREA_SIZE in BTUIWindow.tsx, which draws
// the corner icons inside the same square, so the native hit area covers the
// icon and nothing more at every window scale.
constexpr LONG kCornerHitAreaPixels = 25;
constexpr float kMinimumWindowScale = 0.5f;
constexpr float kMaximumWindowScale = 1.5f;
constexpr std::uintptr_t kGameImageBase = 0x00400000U;
constexpr std::uintptr_t kChatOpenOffset = 0x0121ce68U;
// Keep Ctrl+V bounded even when a clipboard contains a document or an image
// export represented as text. Sending thousands of key events can otherwise
// make the client appear to freeze.
constexpr std::size_t kMaximumClipboardCharacters = 2048U;
constexpr std::size_t kClipboardInputBatchSize = 256U;
constexpr wchar_t kClipboardSettingEnvironment[] =
    L"BTUI_CLIPBOARD_PASTE_ENABLED";
constexpr wchar_t kLauncherConfigPathEnvironment[] =
    L"BTUI_LAUNCHER_CONFIG_PATH";
constexpr std::uintptr_t kKeyboardActionLimitVa = 0x0052c448U;
constexpr std::uintptr_t kKeyboardActionTableOperandVa = 0x0052c452U;
constexpr std::uintptr_t kKeyboardActionTableVa = 0x0052c8a2U;
constexpr std::uintptr_t kKeyboardActionDefaultVa = 0x0052c89bU;
constexpr std::uintptr_t kKeyboardDisplayOrderVa = 0x00f82c78U;
constexpr std::uintptr_t kKeyboardDisplayOrderInitTailVa = 0x0052c37cU;
// The stock client has a 92-row display table. The five operands below are
// the runtime reads of that table; the two references in the stock
// initializer are intentionally left on the original table.
constexpr std::array<std::uintptr_t, 5> kKeyboardDisplayOrderOperandVas = {
    0x0052c39cU, 0x0052cf26U, 0x0052cfd9U, 0x0052d13aU, 0x0052d174U,
};
constexpr std::uintptr_t kKeyboardGroupLabelRowLimitVa = 0x0052c392U;
constexpr std::uintptr_t kKeyboardDisplayLoopRowLimitVa = 0x0052cfcaU;
constexpr std::uintptr_t kKeyboardSelectionRowLimitVa = 0x0052cffcU;
constexpr std::uintptr_t kKeyboardGroupLabelVa = 0x0052c388U;
constexpr std::uintptr_t kKeyboardGroupLabelCallSiteVa = 0x0052cf49U;
// The /keyboard list widget is created with one slot per display-table row.
// Its stock constructor requests 0x5c (92) slots, so adding display rows
// alone leaves the new Blackthorn entries outside the widget's scroll range.
constexpr std::uintptr_t kKeyboardListConstructorRowCountVa = 0x004dd127U;
constexpr std::uintptr_t kKeyboardListResizeVa = 0x00524f9eU;
constexpr std::uintptr_t kKeyboardListInitializeVa = 0x00524d65U;
constexpr std::uintptr_t kUiManagerGlobalVa = 0x01494658U;
constexpr std::uintptr_t kKeyboardListVtableVa = 0x009521e8U;
constexpr std::uintptr_t kKeyboardListObjectOffset = 0x1308U;
constexpr std::uintptr_t kKeyboardListStateOffset = 0x50U;
constexpr std::uintptr_t kGameStringManagerVa = 0x0104c0ecU;
constexpr std::uintptr_t kBuildGameStringVa = 0x007303fbU;
constexpr std::uintptr_t kNativeActionStateVa = 0x0040a9c9U;
constexpr std::uintptr_t kNativeCurrentModifiersVa = 0x0040d5d6U;
constexpr std::uintptr_t kNativeClearKeyVa = 0x0040d515U;
constexpr std::uintptr_t kNativeClearKeyCallSiteVa = 0x0040a849U;
constexpr std::uintptr_t kNameplateHookVa = 0x00488ea1U;
constexpr std::uintptr_t kNameplateCaveVa = 0x005dfbaeU;
constexpr std::uintptr_t kNameplatePlayerConstantVa = 0x005dfbe8U;
constexpr std::uintptr_t kNameplateMonsterConstantVa = 0x005dfbecU;
constexpr std::uintptr_t kNameplateCallTargetVa = 0x004742abU;
constexpr std::uintptr_t kNameplateReturnVa = 0x00488ec0U;
constexpr std::uintptr_t kUiSingletonVa = 0x0104c2bcU;
constexpr std::uintptr_t kSaveCharacterIniVa = 0x004c1844U;
constexpr std::uintptr_t kReloadCharacterIniVa = 0x0047e632U;
// user.dat [keyboard] writer and reader for the 90 binding slots
// (key%02d/shift%02d, arrays 0xf93cb0/0xf93f80, both void __cdecl(void)).
constexpr std::uintptr_t kSaveKeyboardVa = 0x0040f4b6U;
constexpr std::uintptr_t kLoadKeyboardVa = 0x0040f1e5U;
constexpr std::uintptr_t kApplyChatLayoutVa = 0x004d1ab1U;
constexpr std::uintptr_t kChatWindowVtableVa = 0x00952430U;
constexpr std::uintptr_t kChatWindowDestructorVa = 0x00775882U;
constexpr std::uintptr_t kChatWindowCountVa = 0x01494eacU;
constexpr std::uintptr_t kPrimaryChatParentOffset = 0x0000001cU;
constexpr std::uintptr_t kPrimaryChatTabOffset = 0x00036fc0U;
constexpr std::uintptr_t kChatLayoutInitializedOffset = 0x000355fdU;
constexpr std::uintptr_t kChatTabParentOffset = 0x0000007cU;
constexpr std::uintptr_t kChatTabNameOffset = 0x000000c4U;
constexpr std::size_t kMaximumChatTabName = 63U;
constexpr std::size_t kMaximumLiveChatTabs = 32U;
constexpr UINT kProfileIniMessage = WM_APP + 0x42U;
constexpr UINT kChatLinkInsertMessage = WM_APP + 0x43U;
std::mutex g_chat_link_mutex;
std::deque<std::string> g_btui_requests;
std::string g_chat_link_insert;
bool g_chat_link_open_draft{};
std::atomic<std::uint32_t> g_chat_link_request{};
std::uint32_t g_chat_link_insert_request{};
constexpr float kPlayerNameplateRange = 1550.0f;
constexpr std::uint32_t kNameplateOldTableBase = 0x02090d30U;
constexpr std::uint32_t kNameplateOldTableCount = 0x015eU;
constexpr std::uint32_t kNameplateTableStride = 0x0334U;
constexpr std::uint32_t kNameplateOldTableEnd =
    kNameplateOldTableBase +
    kNameplateOldTableCount * kNameplateTableStride;
constexpr std::uint32_t kNameplateNewTableCount = 0x0400U;
constexpr std::size_t kNameplateTableBytes =
    static_cast<std::size_t>(kNameplateNewTableCount) *
    kNameplateTableStride;

using ResetFn = HRESULT(WINAPI*)(IDirect3DDevice9*, D3DPRESENT_PARAMETERS*);
using EndSceneFn = HRESULT(WINAPI*)(IDirect3DDevice9*);
using GetDeviceStateFn = HRESULT(STDMETHODCALLTYPE*)(
    IDirectInputDevice7A*, DWORD, LPVOID);
using GetDeviceDataFn = HRESULT(STDMETHODCALLTYPE*)(
    IDirectInputDevice7A*, DWORD, LPDIDEVICEOBJECTDATA, LPDWORD, DWORD);
using DirectInputCreateExFn = HRESULT(WINAPI*)(
    HINSTANCE, DWORD, REFIID, LPVOID*, LPUNKNOWN);
using GetAsyncKeyStateFn = SHORT(WINAPI*)(int);
using GetKeyStateFn = SHORT(WINAPI*)(int);
using GetKeyboardStateFn = BOOL(WINAPI*)(PBYTE);
using NativeActionStateFn = int(__cdecl*)(
    std::uint32_t, std::uint32_t, std::uint32_t);
using NativeCurrentModifiersFn = std::uint8_t(__cdecl*)();
using KeyboardListResizeFn = void(__cdecl*)(void*, std::int32_t);
using KeyboardListInitializeFn = void(__thiscall*)(void*);

struct OverlayVertex
{
    float x;
    float y;
    float z;
    float rhw;
    D3DCOLOR color;
    float u;
    float v;
};

HMODULE g_module{};
ResetFn g_reset_original{};
EndSceneFn g_end_scene_original{};
void* g_reset_target{};
void* g_end_scene_target{};
void* g_set_clip_plane_target{};
void* g_get_device_state_target{};
GetDeviceStateFn g_get_device_state_original{};
void* g_get_device_data_target{};
GetDeviceDataFn g_get_device_data_original{};
std::mutex g_direct_input_keyboard_mutex;
std::array<bool, 256> g_direct_input_keys_delivered_down{};
void* g_native_clear_key_original{};
void* g_keyboard_group_label_original{};
void* g_keyboard_group_label_stub{};
GetAsyncKeyStateFn g_get_async_key_state_original{};
GetKeyStateFn g_get_key_state_original{};
GetKeyboardStateFn g_get_keyboard_state_original{};
struct WindowRenderState
{
    btui::WindowDescriptor descriptor;
    btui::SharedSurface surface;
    btui::SurfaceState state;
    std::uint32_t frame_sequence{};
    std::uint32_t frame_width{};
    std::uint32_t frame_height{};
    std::uint32_t frame_stride{};
    IDirect3DTexture9* texture{};
    bool texture_dynamic{};
    std::uint32_t texture_width{};
    std::uint32_t texture_height{};
    std::uint32_t display_width{};
    std::uint32_t display_height{};
    // Logical dimensions belonging to the currently displayed rectangle.
    // They can lag the newest shared state while a resize frame is pending.
    std::uint32_t display_base_width{};
    std::uint32_t display_base_height{};
    // A display size asked for but not shown yet, because the frame it belongs
    // to has not been painted. See RequestDisplaySize.
    std::uint32_t pending_display_width{};
    std::uint32_t pending_display_height{};
    ULONGLONG pending_display_since{};
    std::uint32_t base_width{};
    std::uint32_t base_height{};
    // Where the player put this window, which is not always where it is drawn:
    // the render pass keeps it on screen against however much of it is
    // currently opaque, and that is a smaller rectangle when an effect grid is
    // nearly empty than when it is full. Kept apart from the drawn position so
    // a window nudged in by a wide moment goes back afterwards instead of
    // walking across the screen an effect at a time.
    LONG desired_x{};
    LONG desired_y{};
    // Where those opaque pixels start, which is not always the window's own
    // corner: an effect grid told to fill right to left draws its icons against
    // the right edge of a surface that is always its full extent. Kept in the
    // surface's own pixels, like the two above.
    std::uint32_t content_x{};
    std::uint32_t content_y{};
    std::uint32_t content_width{};
    std::uint32_t content_height{};
    bool content_bounds_initialized{};
    std::uint32_t observed_host_heartbeat{};
    std::uint32_t observed_center_x_sequence{};
    // Left at zero on registration, unlike the centring counter above: a page
    // publishes its saved position as it loads, which is routinely before the
    // bridge has discovered the surface at all. Taking the count as already
    // served there would swallow exactly the ask that matters and leave the
    // window wherever the position file put it.
    std::uint32_t observed_move_sequence{};
    // The anchor last acted on, and the gap it keeps between the window's
    // visible edges and the two screen edges it is anchored to. See
    // ApplyWindowAnchor: the gap is taken from wherever the player left the
    // window rather than configured anywhere, so it needs no storage of its own.
    btui::protocol::WindowAnchor observed_anchor{btui::protocol::WindowAnchor::None};
    LONG anchor_offset_x{};
    LONG anchor_offset_y{};
    // The visible size and viewport the offsets above were taken against. A pass
    // that finds either changed is the pass that spends them.
    std::uint32_t anchored_width{};
    std::uint32_t anchored_height{};
    LONG anchored_content_x{};
    LONG anchored_content_y{};
    LONG anchored_viewport_width{};
    LONG anchored_viewport_height{};
    ULONGLONG host_heartbeat_seen_at{};
    bool host_confirmed{};
    bool registered{};
    // Whether the registry still lists this window.
    //
    // Kept apart from `registered`, which answers a different question. A
    // window is only drawable once the host has proved it is alive, and that
    // takes a pass or two after discovery — but the render thread is what has
    // to release the D3D texture, so it is also what erases dead windows. Given
    // one flag for both, it deletes windows that have merely not been confirmed
    // yet, and since discovery runs at 250ms against a 60fps render loop the
    // window is gone long before its second pass. It is then rediscovered,
    // deleted again, and never registers at all.
    bool present{};
};

std::unique_ptr<btui::SharedWindowRegistry> g_registry;
std::unordered_map<std::uint32_t, std::unique_ptr<WindowRenderState>> g_windows;
std::mutex g_windows_mutex;
HWND g_game_window{};
WNDPROC g_original_window_proc{};
std::atomic_bool g_local_game_input{true};
std::atomic_uint32_t g_hover_window{};
std::atomic_uint32_t g_pointer_window{};
std::atomic_bool g_registry_failure_logged{};
std::atomic_bool g_bridge_started{};
std::uint32_t g_nameplate_request_sequence{};
std::uint32_t g_profile_ini_request_sequence{};
struct PendingProfileIniRequest
{
    std::uint32_t sequence{};
    btui::protocol::ProfileIniOperation operation{
        btui::protocol::ProfileIniOperation::Save};
    std::string character_name;
};
std::mutex g_profile_ini_mutex;
std::optional<PendingProfileIniRequest> g_pending_profile_ini;
std::mutex g_live_chat_cache_mutex;
std::array<void*, kMaximumLiveChatTabs> g_live_chat_tabs{};
std::size_t g_live_chat_tab_count{};
void* g_live_chat_ui_manager{};
std::uint32_t g_live_chat_reported_count{};
ULONGLONG g_live_chat_cache_updated_at{};
bool g_live_chat_cache_ready{};
void* g_nameplate_table_allocation{};
// BTUI positions are expressed in the same pixel coordinate space as the D3D
// overlay. A DPI-virtualized Win32 client rect can be smaller than the actual
// back buffer, which used to clamp windows before the visual bottom/right edge.
std::atomic_uint32_t g_overlay_width{};
std::atomic_uint32_t g_overlay_height{};
std::atomic_bool g_logged_wine_input_scale{};
IDirect3DVertexBuffer9* g_overlay_vertex_buffer{};
IDirect3DStateBlock9* g_overlay_state_block{};
HCURSOR g_game_cursor_before_btui{};
bool g_btui_cursor_owned{};
void* g_keyboard_label_stubs{};
std::int32_t* g_keyboard_display_order{};

struct BridgeKeyboardAction
{
    std::uint32_t native_id;
    const char* label;
    const char* window_key;
};

// Ten IDs inside the stock label switch are unused, and the fixed binding
// arrays contain three additional tail slots (87-89). We relocate and extend
// the label switch table to expose two tail slots without enlarging any game
// globals. That leaves twelve bridge-owned actions: eight now and four reserved.
// 55 and 56 have keyboard.dat default keys (Shift+Numpad 9/3), which the
// loader would refill into an empty slot, so they stay unused.
constexpr std::array<std::uint32_t, 12> kBridgeKeyboardSlots = {
    73U, 74U, 75U, 76U, 77U, 56U, 55U, 17U, 16U, 15U, 87U, 88U,
};
constexpr std::array<BridgeKeyboardAction, 8> kBridgeKeyboardActions = {{
    {73U, "Craft", "craft"},
    {74U, "BTMap", "map"},
    {75U, "Character", "characterbags"},
    // The /character <part> windows.
    {76U, "Equipment", "characterequipment"},
    {77U, "Bonuses", "characterbonuses"},
    {17U, "Bags", "characterstorage"},
    {16U, "Vault", "charactervault"},
    {87U, "Titles", "charactertitles"},
}};
// Native group labels are stored with three leading spaces so their text is
// aligned with the stock headings in the keyboard window.
constexpr char kBlackthornKeyboardGroup[] = "   Blackthorn";
constexpr std::size_t kBridgeKeyboardDisplayFirstRow = 76U;
constexpr std::size_t kBlackthornKeyboardGroupRow = 91U;
// game1127.dll allocates 92 stock display rows. Preserve every stock spacer,
// keep Misc at its native row 77, and extend the table with a spacer, the
// Blackthorn heading, and the eight bridge actions.
constexpr std::array<std::int32_t, 100> kBridgeKeyboardDisplayOrder = {
    -2, 0, 20, 1, 33, 2, 3, 6, 8, 9, 4, 5, 57, 7, 42, 83,
    66, 62, 63, 64, -1, -2, 68, 69, 70, 27, -1, -2, 43, 72,
    26, 24, 25, 35, 44, 45, 46, 47, 48, 49, 50, 51, 52, -1,
    -2, 11, 38, 34, 71, 65, 21, 29, -1, -2, 14, 61, 86, 18,
    39, 78, 12, 13, -1, -2, 53, 54, 36, 37, -1, -2, 31, 30,
    32, 28, 40, 41, -1, -2, 22, 19, 10, 58, 59, 60, 67, 79,
    81, 82, 80, 85, -1, -2, 73, 74, 75, 76, 77, 17,
    16, 87,
};
static_assert(kBridgeKeyboardDisplayOrder.size() == 100U);
// The /keyboard list's row count: every display row (stock 92 plus the eight
// rows added above). Written over the stock 0x5c row limits.
constexpr std::uint8_t kBridgeKeyboardRowCount =
    static_cast<std::uint8_t>(kBridgeKeyboardDisplayOrder.size());
static_assert(kBridgeKeyboardDisplayOrder[kBlackthornKeyboardGroupRow] == -2);
std::array<bool, kBridgeKeyboardActions.size()> g_bridge_action_down{};
bool g_keyboard_display_installed{};
bool g_keyboard_list_capacity_installed{};
std::atomic_bool g_logged_native_before_key_clear{};
std::atomic_bool g_clipboard_paste_started{};
std::atomic_bool g_clipboard_paste_enabled{true};
HANDLE g_clipboard_paste_event{};

bool NativeInterfaceHidden();
bool KeyboardCaptureActive(std::uint32_t* focused_window = nullptr);
bool IsKeyboardDevice(IDirectInputDevice7A* device);

void SetBtuiCursor(LPCWSTR cursor_name)
{
    if (!g_btui_cursor_owned)
    {
        g_game_cursor_before_btui = GetCursor();
        g_btui_cursor_owned = true;
    }
    SetCursor(LoadCursorW(nullptr, cursor_name));
}

void RestoreGameCursor()
{
    if (!g_btui_cursor_owned) return;
    if (g_game_cursor_before_btui != nullptr) SetCursor(g_game_cursor_before_btui);
    g_game_cursor_before_btui = nullptr;
    g_btui_cursor_owned = false;
}

struct WindowDragState
{
    std::uint32_t window_id{};
    POINT pointer_origin{};
    POINT window_origin{};
};

std::optional<WindowDragState> g_window_drag;

struct PointerPressState
{
    std::uint32_t window_id{};
    POINT pointer_origin{};
    std::uint32_t drag_request_sequence{};
};

std::optional<PointerPressState> g_pointer_press;

struct WindowResizeState
{
    std::uint32_t window_id{};
    POINT pointer_origin{};
    std::uint32_t display_width{};
    std::uint32_t source_width{};
    std::uint32_t source_height{};
    bool resize_axis_selected{};
    bool use_vertical_resize_axis{};
};

std::optional<WindowResizeState> g_window_resize;

void DebugMessage(const wchar_t* message)
{
    OutputDebugStringW(L"[btui-game-bridge] ");
    OutputDebugStringW(message);
    OutputDebugStringW(L"\n");

    std::wstring module_path(32768, L'\0');
    const DWORD length = GetModuleFileNameW(
        g_module, module_path.data(), static_cast<DWORD>(module_path.size()));
    if (length == 0 || length >= module_path.size()) return;
    module_path.resize(length);
    const std::filesystem::path log_path =
        std::filesystem::path(module_path).parent_path() / L"btui-game-bridge.log";
    std::wofstream log(log_path, std::ios::app);
    if (log)
    {
        log << L"pid=" << GetCurrentProcessId() << L" thread="
            << GetCurrentThreadId() << L" " << message << L'\n';
    }
}

std::filesystem::path RegistryPath()
{
    const DWORD required = GetEnvironmentVariableW(L"BTUI_MVP_REGISTRY_PATH", nullptr, 0);
    if (required > 1)
    {
        std::wstring value(required, L'\0');
        const DWORD written = GetEnvironmentVariableW(
            L"BTUI_MVP_REGISTRY_PATH", value.data(), required);
        if (written > 0 && written < required)
        {
            value.resize(written);
            return value;
        }
    }

    std::wstring module_path(32768, L'\0');
    const DWORD length = GetModuleFileNameW(
        g_module, module_path.data(), static_cast<DWORD>(module_path.size()));
    module_path.resize(length);
    const auto beside_module =
        std::filesystem::path(module_path).parent_path() / L"btui-mvp.registry";
    if (std::filesystem::exists(beside_module)) return beside_module;

    // Launcher-owned sessions are selected explicitly through the inherited
    // environment variable. Never discover a registry through the persistent
    // runtime cache: an ordinary connect.exe launch could otherwise reopen an
    // abandoned registry and resurrect its last rendered frames.
    return beside_module;
}

std::filesystem::path WindowScalePath(std::string_view key)
{
    const DWORD required = GetEnvironmentVariableW(L"LOCALAPPDATA", nullptr, 0);
    std::filesystem::path root;
    if (required > 1)
    {
        std::wstring value(required, L'\0');
        const DWORD written = GetEnvironmentVariableW(L"LOCALAPPDATA", value.data(), required);
        if (written > 0 && written < required)
        {
            value.resize(written);
            root = value;
        }
    }
    if (root.empty()) root = RegistryPath().parent_path();
    return root / L"Blackthorn" / L"btui-cef-layout" /
        (std::string(key) + ".scale");
}

float LoadWindowScale(std::string_view key)
{
    std::ifstream input(WindowScalePath(key));
    float scale = 1.0f;
    if (!(input >> scale)) return 1.0f;
    return std::clamp(scale, kMinimumWindowScale, kMaximumWindowScale);
}

void SaveWindowScale(const WindowRenderState& window)
{
    if (window.base_width == 0U || window.display_width == 0U) return;
    const std::filesystem::path path = WindowScalePath(window.descriptor.key);
    std::error_code error;
    std::filesystem::create_directories(path.parent_path(), error);
    if (error) return;
    std::ofstream output(path, std::ios::trunc);
    if (output)
    {
        output << static_cast<float>(window.display_width) /
            static_cast<float>(window.base_width);
    }
}

std::filesystem::path WindowPositionPath(std::string_view key)
{
    std::filesystem::path path = WindowScalePath(key);
    path.replace_extension(L".position");
    return path;
}

std::optional<POINT> LoadWindowPosition(std::string_view key)
{
    std::ifstream input(WindowPositionPath(key));
    POINT position{};
    if (!(input >> position.x >> position.y)) return std::nullopt;
    return position;
}

// The position the player asked for, never the one the render pass clamped it
// to: a clamp written back here is the position from then on.
void SaveWindowPosition(const WindowRenderState& window)
{
    const std::filesystem::path path = WindowPositionPath(window.descriptor.key);
    std::error_code error;
    std::filesystem::create_directories(path.parent_path(), error);
    if (error) return;
    std::ofstream output(path, std::ios::trunc);
    if (output) output << window.desired_x << ' ' << window.desired_y;
}

POINT ClampWindowPosition(
    POINT desired, POINT offset, std::uint32_t width, std::uint32_t height);
bool IsOverlayWindow(const WindowRenderState& window);
bool WindowOwnsItsScale(std::string_view key);

void AppendU32(std::vector<std::uint8_t>& bytes, std::uint32_t value)
{
    for (unsigned shift = 0; shift < 32; shift += 8)
        bytes.push_back(static_cast<std::uint8_t>(value >> shift));
}

void AppendJump(
    std::vector<std::uint8_t>& bytes, std::uint8_t opcode,
    std::uintptr_t instruction_va, std::uintptr_t target_va)
{
    bytes.push_back(opcode);
    AppendU32(bytes, static_cast<std::uint32_t>(
        target_va - (instruction_va + 5U)));
}

bool WriteGameMemory(void* address, const void* bytes, std::size_t size)
{
    DWORD old_protection{};
    if (!VirtualProtect(address, size, PAGE_EXECUTE_READWRITE, &old_protection))
        return false;
    std::memcpy(address, bytes, size);
    DWORD ignored{};
    VirtualProtect(address, size, old_protection, &ignored);
    FlushInstructionCache(GetCurrentProcess(), address, size);
    return true;
}

std::uintptr_t GameAddress(std::uintptr_t va)
{
    const HMODULE game = GetModuleHandleW(kGameModuleName);
    return game == nullptr ? 0U :
        reinterpret_cast<std::uintptr_t>(game) + va - kGameImageBase;
}

bool ApplyChatLayoutLine(
    void* tab, void* parent, char* values, std::uintptr_t apply_address)
{
    if (tab == nullptr || parent == nullptr || values == nullptr ||
        apply_address == 0U)
        return false;
    std::uint32_t selected{};
    std::uint32_t scrolling{};
    __try
    {
        // This is the register/stack convention used by the game's own four
        // call sites for its chat-layout parser. It is not a normal C ABI.
        __asm
        {
            push esi
            lea ecx, scrolling
            push ecx
            lea ecx, selected
            push ecx
            push tab
            mov esi, parent
            mov eax, values
            mov ecx, apply_address
            call ecx
            pop esi
        }
        return true;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return false;
    }
}

bool IsWritablePrivateRegion(const MEMORY_BASIC_INFORMATION& region)
{
    if (region.State != MEM_COMMIT || region.Type != MEM_PRIVATE ||
        (region.Protect & (PAGE_GUARD | PAGE_NOACCESS)) != 0U)
        return false;
    switch (region.Protect & 0xffU)
    {
    case PAGE_READWRITE:
    case PAGE_WRITECOPY:
    case PAGE_EXECUTE_READWRITE:
    case PAGE_EXECUTE_WRITECOPY:
        return true;
    default:
        return false;
    }
}

std::size_t CollectLiveChatWindows(
    std::uintptr_t vtable_address, void** tabs, std::size_t capacity)
{
    if (vtable_address == 0U || tabs == nullptr || capacity == 0U) return 0U;

    std::size_t count{};
    SYSTEM_INFO system_info{};
    GetSystemInfo(&system_info);
    std::uintptr_t address = reinterpret_cast<std::uintptr_t>(
        system_info.lpMinimumApplicationAddress);
    const std::uintptr_t maximum = reinterpret_cast<std::uintptr_t>(
        system_info.lpMaximumApplicationAddress);
    while (address < maximum)
    {
        MEMORY_BASIC_INFORMATION region{};
        if (VirtualQuery(
                reinterpret_cast<const void*>(address), &region,
                sizeof(region)) == 0U)
            break;
        const std::uintptr_t begin = reinterpret_cast<std::uintptr_t>(
            region.BaseAddress);
        const std::uintptr_t end = begin + region.RegionSize;
        if (end <= begin) break;
        if (IsWritablePrivateRegion(region) &&
            region.RegionSize > kChatTabNameOffset + kMaximumChatTabName + 1U)
        {
            const std::uintptr_t last = end -
                (kChatTabNameOffset + kMaximumChatTabName + 1U);
            __try
            {
                for (std::uintptr_t candidate = (begin + 3U) & ~3U;
                     candidate <= last; candidate += sizeof(std::uint32_t))
                {
                    if (*reinterpret_cast<const std::uintptr_t*>(candidate) !=
                        vtable_address)
                        continue;
                    tabs[count++] = reinterpret_cast<void*>(candidate);
                    if (count == capacity) return count;
                }
            }
            __except (EXCEPTION_EXECUTE_HANDLER)
            {
                // A heap region can change between VirtualQuery and inspection.
                // Skip it rather than allowing an INI reload to affect the game.
            }
        }
        address = end;
    }
    return count;
}

bool ReadLiveChatState(
    std::uintptr_t singleton_address, std::uintptr_t count_address,
    void** ui_manager, std::uint32_t* reported_count, bool* initialized)
{
    if (singleton_address == 0U || count_address == 0U ||
        ui_manager == nullptr || reported_count == nullptr ||
        initialized == nullptr)
        return false;
    __try
    {
        *ui_manager = *reinterpret_cast<void**>(singleton_address);
        *reported_count = *reinterpret_cast<const std::uint32_t*>(count_address);
        *initialized = *ui_manager != nullptr &&
            *reinterpret_cast<const std::uint8_t*>(
                reinterpret_cast<std::uintptr_t>(*ui_manager) +
                kChatLayoutInitializedOffset) != 0U;
        return true;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return false;
    }
}

void RefreshLiveChatCache()
{
    const std::uintptr_t singleton_address = GameAddress(kUiSingletonVa);
    const std::uintptr_t count_address = GameAddress(kChatWindowCountVa);
    const std::uintptr_t vtable_address = GameAddress(kChatWindowVtableVa);
    void* ui_manager{};
    std::uint32_t reported_count{};
    bool initialized{};
    if (vtable_address == 0U || !ReadLiveChatState(
            singleton_address, count_address, &ui_manager, &reported_count,
            &initialized))
        return;
    if (ui_manager == nullptr || !initialized)
    {
        std::scoped_lock lock(g_live_chat_cache_mutex);
        g_live_chat_tab_count = 0U;
        g_live_chat_ui_manager = nullptr;
        g_live_chat_reported_count = 0U;
        g_live_chat_cache_updated_at = 0U;
        g_live_chat_cache_ready = false;
        return;
    }

    {
        std::scoped_lock lock(g_live_chat_cache_mutex);
        if (g_live_chat_cache_ready && g_live_chat_ui_manager == ui_manager &&
            g_live_chat_reported_count == reported_count)
            return;
    }

    const ULONGLONG started_at = GetTickCount64();
    std::array<void*, kMaximumLiveChatTabs> discovered{};
    const std::size_t discovered_count = CollectLiveChatWindows(
        vtable_address, discovered.data(), discovered.size());
    void* current_ui_manager{};
    std::uint32_t current_reported_count{};
    bool current_initialized{};
    if (!ReadLiveChatState(
            singleton_address, count_address, &current_ui_manager,
            &current_reported_count, &current_initialized) ||
        current_ui_manager != ui_manager ||
        current_reported_count != reported_count || !current_initialized)
        return;

    {
        std::scoped_lock lock(g_live_chat_cache_mutex);
        g_live_chat_tabs = discovered;
        g_live_chat_tab_count = discovered_count;
        g_live_chat_ui_manager = ui_manager;
        g_live_chat_reported_count = reported_count;
        g_live_chat_cache_updated_at = GetTickCount64();
        g_live_chat_cache_ready = true;
    }
    std::wostringstream message;
    message << L"Live chat cache refreshed: tabs=" << discovered_count
            << L" scanMs=" << (GetTickCount64() - started_at) << L".";
    DebugMessage(message.str().c_str());
}

bool LiveChatCacheReady()
{
    std::scoped_lock lock(g_live_chat_cache_mutex);
    return g_live_chat_cache_ready;
}

void* FindCollectedChatWindow(
    const char* name, void* const* tabs, std::size_t tab_count)
{
    if (name == nullptr || *name == '\0' || tabs == nullptr) return nullptr;
    const std::size_t name_length = strnlen(name, kMaximumChatTabName + 1U);
    if (name_length == 0U || name_length > kMaximumChatTabName) return nullptr;
    __try
    {
        for (std::size_t index = 0U; index < tab_count; ++index)
        {
            const char* candidate_name = reinterpret_cast<const char*>(
                reinterpret_cast<std::uintptr_t>(tabs[index]) +
                kChatTabNameOffset);
            if (std::memcmp(candidate_name, name, name_length) == 0 &&
                candidate_name[name_length] == '\0')
                return tabs[index];
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return nullptr;
    }
    return nullptr;
}

void* ReadCollectedChatParent(void* tab, std::uintptr_t vtable_address)
{
    if (tab == nullptr || vtable_address == 0U) return nullptr;
    __try
    {
        if (*reinterpret_cast<const std::uintptr_t*>(tab) != vtable_address)
            return nullptr;
        return *reinterpret_cast<void**>(
            reinterpret_cast<std::uintptr_t>(tab) + kChatTabParentOffset);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return nullptr;
    }
}

bool ApplyLiveChatLayouts(
    void* ui_manager, std::string_view character_name,
    std::uintptr_t chat_vtable_address, std::uintptr_t apply_address)
{
    const char* app_data = std::getenv("APPDATA");
    if (app_data == nullptr || *app_data == '\0' || ui_manager == nullptr)
        return false;
    const std::filesystem::path ini = std::filesystem::path(app_data) /
        "Electronic Arts" / "Dark Age of Camelot" / "Blackthorn" /
        (std::string(character_name) + "-5.ini");
    std::ifstream input(ini);
    if (!input) return false;

    const ULONGLONG started_at = GetTickCount64();
    std::array<void*, kMaximumLiveChatTabs> live_chat_tabs{};
    std::size_t live_chat_tab_count{};
    ULONGLONG cache_updated_at{};
    {
        std::scoped_lock lock(g_live_chat_cache_mutex);
        if (!g_live_chat_cache_ready) return false;
        live_chat_tabs = g_live_chat_tabs;
        live_chat_tab_count = g_live_chat_tab_count;
        cache_updated_at = g_live_chat_cache_updated_at;
    }
    bool in_panels = false;
    bool found_layout = false;
    bool any_applied = false;
    std::uint32_t applied_count{};
    std::uint32_t unavailable_count{};
    std::uint32_t failed_count{};
    std::uint32_t duplicate_count{};
    std::unordered_set<std::string> visited_names;
    std::string line;
    while (std::getline(input, line))
    {
        if (!line.empty() && line.back() == '\r') line.pop_back();
        if (!line.empty() && line.front() == '[')
        {
            in_panels = line == "[Panels]";
            continue;
        }
        if (!in_panels || line.rfind("ChatWindow", 0U) != 0U) continue;
        const std::size_t equals = line.find('=');
        const std::size_t comma = line.find(',', equals + 1U);
        if (equals == std::string::npos || comma == std::string::npos) continue;
        found_layout = true;
        const std::string name = line.substr(equals + 1U, comma - equals - 1U);
        if (!visited_names.insert(name).second)
        {
            ++duplicate_count;
            continue;
        }
        std::vector<char> values(
            line.begin() + static_cast<std::ptrdiff_t>(comma + 1U), line.end());
        values.push_back('\0');

        void* tab{};
        void* parent{};
        if (name == "Main")
        {
            const auto base = reinterpret_cast<std::uintptr_t>(ui_manager);
            // The game's caller loads ESI (the parent) from +0x1c and passes
            // +0x36fc0 as the tab. These were reversed in the crashing build.
            parent = *reinterpret_cast<void**>(base + kPrimaryChatParentOffset);
            tab = *reinterpret_cast<void**>(base + kPrimaryChatTabOffset);
        }
        else
        {
            tab = FindCollectedChatWindow(
                name.c_str(), live_chat_tabs.data(), live_chat_tab_count);
            parent = ReadCollectedChatParent(tab, chat_vtable_address);
        }
        const std::wstring wide_name(name.begin(), name.end());
        if (tab == nullptr || parent == nullptr)
        {
            ++unavailable_count;
            std::wostringstream message;
            message << L"Profile INI chat layout skipped unavailable window '"
                    << wide_name << L"'.";
            DebugMessage(message.str().c_str());
            continue;
        }
        if (ApplyChatLayoutLine(tab, parent, values.data(), apply_address))
        {
            any_applied = true;
            ++applied_count;
            std::wostringstream message;
            message << L"Profile INI chat layout applied to '" << wide_name
                    << L"'.";
            DebugMessage(message.str().c_str());
        }
        else
        {
            ++failed_count;
            std::wostringstream message;
            message << L"Profile INI chat layout guarded failure for '"
                    << wide_name << L"'.";
            DebugMessage(message.str().c_str());
        }
    }
    std::wostringstream summary;
    summary << L"Profile INI chat layout complete: found="
            << (found_layout ? 1 : 0) << L" applied=" << applied_count
            << L" unavailable=" << unavailable_count
            << L" failed=" << failed_count << L" duplicates="
            << duplicate_count << L" liveTabs=" << live_chat_tab_count
            << L" cacheAgeMs=" << (started_at - cache_updated_at)
            << L" totalMs=" << (GetTickCount64() - started_at) << L".";
    DebugMessage(summary.str().c_str());
    // A snapshot can contain tab rows which the target character has not
    // created. Those rows are intentionally ignored; successfully applying at
    // least one live chat container makes the reload a success.
    return found_layout && any_applied;
}

// The game TCP dispatch hook provides an ordering barrier after skill packets.
// Keep all profile work on the game window thread; this hook only observes a marker.
using GameDispatchFn = void(__cdecl*)(std::uint32_t, std::uint32_t, std::uint32_t,
    const std::uint8_t*, std::uint32_t, void*);
GameDispatchFn g_original_game_dispatch{};
std::atomic<bool> g_spec_dispatch_installed{false};
std::mutex g_spec_barrier_mutex;
btui::SpecSwapBarrier g_spec_barrier;

void __cdecl SpecGameDispatch(std::uint32_t opcode, std::uint32_t first,
    std::uint32_t second, const std::uint8_t* payload, std::uint32_t length, void* context)
{
    // 1.127 message payload: chat type byte, UTF-8 text, trailing NUL.
    if (opcode == 0xafU && payload != nullptr && length >= 2U && length <= 128U &&
        payload[length - 1] == 0U)
    {
        std::scoped_lock lock(g_spec_barrier_mutex);
        if (g_spec_barrier.Observe(std::string_view(
                reinterpret_cast<const char*>(payload + 1), length - 2)))
            return;
    }
    g_original_game_dispatch(opcode, first, second, payload, length, context);
}

bool SpecProfileReady(const std::string& value)
{
    std::string name, id;
    if (!btui::ParseSpecProfile(value, name, id)) return true; // reject malformed requests on game thread
    std::scoped_lock lock(g_spec_barrier_mutex);
    return g_spec_barrier.Ready(id);
}

bool IsCurrentSpecCharacter(const std::string& name)
{
    // Native save wrapper 0x493fb4 obtains the current character from this
    // pointer and decodes alternating nibbles through 0x4adf9f. Read locally
    // rather than calling its shared scratch-buffer decoder.
    const auto pointer_address = GameAddress(0x0104a7f8U);
    std::uintptr_t encoded{};
    SIZE_T count{};
    if (!pointer_address || !ReadProcessMemory(GetCurrentProcess(),
            reinterpret_cast<void*>(pointer_address), &encoded, sizeof(encoded), &count) ||
        count != sizeof(encoded) || !encoded) return false;
    for (std::size_t i = 0; i <= name.size(); ++i)
    {
        unsigned char value{};
        if (!ReadProcessMemory(GetCurrentProcess(), reinterpret_cast<void*>(encoded + i),
                &value, 1, &count) || count != 1) return false;
        if (i == name.size()) return value == 0;
        value = btui::DecodeSpecCharacterByte(value, i);
        const auto lower = [](unsigned char c) {
            return c >= 'A' && c <= 'Z' ? static_cast<unsigned char>(c + ('a' - 'A')) : c;
        };
        if (lower(value) != lower(static_cast<unsigned char>(name[i]))) return false;
    }
    return false;
}

bool ApplySpecProfile(const PendingProfileIniRequest& request,
    std::uintptr_t save_address, std::uintptr_t reload_address, void* ui_manager)
{
    std::string name, id;
    if (!g_spec_dispatch_installed.load() || ui_manager == nullptr ||
        !btui::ParseSpecProfile(request.character_name, name, id) ||
        !IsCurrentSpecCharacter(name)) return false;
    const auto state_address = GameAddress(0x00998200U);
    const auto world_address = GameAddress(0x0104a794U);
    if (!state_address || !world_address ||
        *reinterpret_cast<const std::uint32_t*>(state_address) != 2U ||
        *reinterpret_cast<const std::uint32_t*>(world_address) != 1U) return false;
    if (request.operation == btui::protocol::ProfileIniOperation::SaveSpec)
    {
        {
            std::scoped_lock lock(g_spec_barrier_mutex);
            if (g_spec_barrier.Matches(id)) return true;
        }
        using SaveFn = void(__stdcall*)(void*, const char*);
        reinterpret_cast<SaveFn>(save_address)(ui_manager, name.c_str());
        std::scoped_lock lock(g_spec_barrier_mutex);
        g_spec_barrier.Arm(id);
        return true;
    }
    {
        std::scoped_lock lock(g_spec_barrier_mutex);
        if (request.operation == btui::protocol::ProfileIniOperation::RestoreSpec)
        {
            // Recovery uses the server's still-active build during preparation.
            // It is forbidden once the marker for this transaction has arrived.
            if (!g_spec_barrier.Matches(id) || g_spec_barrier.Ready(id)) return false;
        }
        else if (!g_spec_barrier.Ready(id)) return false;
    }
    using ReloadFn = void(__cdecl*)(const char*);
    reinterpret_cast<ReloadFn>(reload_address)(name.c_str());
    // The native loader has already restored quickbars. The optional chat-tab
    // cache is unrelated and must not turn a successful quickbar load into failure.
    return true;
}

bool ApplyKeyboardRequest(btui::protocol::ProfileIniOperation operation)
{
    const bool save = operation == btui::protocol::ProfileIniOperation::SaveKeyboard;
    const std::uintptr_t address =
        GameAddress(save ? kSaveKeyboardVa : kLoadKeyboardVa);
    if (address == 0U) return false;
    // Both are `push ebp; mov ebp,esp; sub esp,imm8` followed by the same
    // push of "user.dat". Refuse to call them on a different client build.
    const auto* prefix = reinterpret_cast<const std::uint8_t*>(address);
    const std::uint8_t frame = save ? 0x30U : 0x44U;
    if (prefix[0] != 0x55U || prefix[1] != 0x8bU || prefix[2] != 0xecU ||
        prefix[3] != 0x83U || prefix[4] != 0xecU || prefix[5] != frame)
        return false;
    using KeyboardFn = void(__cdecl*)();
    reinterpret_cast<KeyboardFn>(address)();
    return true;
}

bool ApplyProfileIniRequest(const PendingProfileIniRequest& request)
{
    if (request.operation == btui::protocol::ProfileIniOperation::SaveKeyboard ||
        request.operation == btui::protocol::ProfileIniOperation::LoadKeyboard)
        return ApplyKeyboardRequest(request.operation);

    const std::uintptr_t save_address = GameAddress(kSaveCharacterIniVa);
    const std::uintptr_t reload_address = GameAddress(kReloadCharacterIniVa);
    const std::uintptr_t apply_chat_address = GameAddress(kApplyChatLayoutVa);
    const std::uintptr_t chat_vtable_address = GameAddress(kChatWindowVtableVa);
    const std::uintptr_t chat_destructor_address =
        GameAddress(kChatWindowDestructorVa);
    const std::uintptr_t singleton_address = GameAddress(kUiSingletonVa);
    if (save_address == 0U || reload_address == 0U ||
        apply_chat_address == 0U || chat_vtable_address == 0U ||
        chat_destructor_address == 0U || singleton_address == 0U)
        return false;

    // Refuse to call through offsets from a different client build.
    const auto* save_prefix = reinterpret_cast<const std::uint8_t*>(save_address);
    const auto* reload_prefix = reinterpret_cast<const std::uint8_t*>(reload_address);
    const auto* apply_chat_prefix =
        reinterpret_cast<const std::uint8_t*>(apply_chat_address);
    const auto* chat_vtable =
        reinterpret_cast<const std::uintptr_t*>(chat_vtable_address);
    if (save_prefix[0] != 0x55U || save_prefix[1] != 0x8bU ||
        save_prefix[2] != 0xecU || reload_prefix[0] != 0xa1U ||
        reload_prefix[5] != 0x85U || reload_prefix[6] != 0xc0U ||
        apply_chat_prefix[0] != 0x55U || apply_chat_prefix[1] != 0x8bU ||
        apply_chat_prefix[2] != 0xecU ||
        chat_vtable[0] != chat_destructor_address)
        return false;

    if (request.operation == btui::protocol::ProfileIniOperation::SaveSpec ||
        request.operation == btui::protocol::ProfileIniOperation::ReloadSpec ||
        request.operation == btui::protocol::ProfileIniOperation::RestoreSpec)
        return ApplySpecProfile(request, save_address, reload_address,
            *reinterpret_cast<void**>(singleton_address));

    if (request.operation == btui::protocol::ProfileIniOperation::Save)
    {
        void* ui_manager = *reinterpret_cast<void**>(singleton_address);
        if (ui_manager == nullptr) return false;
        using SaveFn = void(__stdcall*)(void*, const char*);
        reinterpret_cast<SaveFn>(save_address)(
            ui_manager, request.character_name.c_str());
        return true;
    }
    if (request.operation == btui::protocol::ProfileIniOperation::Reload)
    {
        void* ui_manager = *reinterpret_cast<void**>(singleton_address);
        if (ui_manager == nullptr) return false;
        using ReloadFn = void(__cdecl*)(const char*);
        reinterpret_cast<ReloadFn>(reload_address)(request.character_name.c_str());
        return ApplyLiveChatLayouts(
            ui_manager, request.character_name,
            chat_vtable_address, apply_chat_address);
    }
    return false;
}

void RefreshProfileIniRequest()
{
    if (!g_registry || !g_registry->IsOpen() || g_game_window == nullptr) return;
    const btui::ProfileIniRequestState request = g_registry->GetProfileIniRequest();
    if (request.request_sequence == 0U ||
        request.request_sequence == g_profile_ini_request_sequence ||
        request.request_sequence == request.applied_sequence)
        return;
    if (request.operation == btui::protocol::ProfileIniOperation::Reload &&
        !LiveChatCacheReady())
        return;
    if (request.operation == btui::protocol::ProfileIniOperation::ReloadSpec &&
        !SpecProfileReady(request.character_name)) return;
    g_profile_ini_request_sequence = request.request_sequence;
    {
        std::scoped_lock lock(g_profile_ini_mutex);
        g_pending_profile_ini = PendingProfileIniRequest{
            request.request_sequence, request.operation, request.character_name};
    }
    if (!PostMessageW(g_game_window, kProfileIniMessage, 0U, 0U))
    {
        std::scoped_lock lock(g_profile_ini_mutex);
        g_pending_profile_ini.reset();
        g_registry->CompleteProfileIniRequest(request.request_sequence, false);
    }
}

// Profile INI requests (quickbar saves and loads for live spec and bolster
// quickbar swaps) are watched by their own thread. In the main loop they
// waited up to 250 ms, and longer behind RefreshWindows right after a zone-in,
// when every BTUI window opens again: a bolster swap took 1-4 s to save.
constexpr DWORD kProfileIniPollMs = 15U;
std::atomic<bool> g_profile_ini_worker_started{false};

DWORD WINAPI ProfileIniWorkerThread(void*)
{
    while (GetModuleHandleW(kGameModuleName) != nullptr)
    {
        {
            // EnsureRegistry replaces g_registry under this lock; everything
            // RefreshProfileIniRequest takes inside it is a leaf lock.
            std::scoped_lock lock(g_windows_mutex);
            RefreshProfileIniRequest();
        }
        Sleep(kProfileIniPollMs);
    }
    return 0U;
}

void StartProfileIniWorker()
{
    const HANDLE worker = CreateThread(
        nullptr, 0, &ProfileIniWorkerThread, nullptr, 0, nullptr);
    if (worker == nullptr)
    {
        DebugMessage(L"Could not start the profile INI worker; requests stay on the bridge loop.");
        return;
    }
    g_profile_ini_worker_started.store(true, std::memory_order_release);
    CloseHandle(worker);
}

bool ReadGameDword(std::uintptr_t va, std::uint32_t* value)
{
    const std::uintptr_t address = GameAddress(va);
    if (address == 0U || value == nullptr) return false;
    SIZE_T bytes_read{};
    return ReadProcessMemory(
               GetCurrentProcess(), reinterpret_cast<void*>(address), value,
               sizeof(*value), &bytes_read) &&
        bytes_read == sizeof(*value);
}

bool WriteGameDword(std::uintptr_t va, std::uint32_t value)
{
    const std::uintptr_t address = GameAddress(va);
    return address != 0U && WriteGameMemory(
        reinterpret_cast<void*>(address), &value, sizeof(value));
}

bool EnsureNameplateTableCapacity()
{
    std::uint32_t current_count = 0U;
    if (!ReadGameDword(0x004898a5U, &current_count)) return false;
    if (current_count == kNameplateNewTableCount) return true;
    if (current_count != kNameplateOldTableCount) return false;

    const auto check = [&](std::initializer_list<std::uintptr_t> addresses,
                           std::uint32_t expected) {
        for (const std::uintptr_t address : addresses)
        {
            std::uint32_t current = 0U;
            if (!ReadGameDword(address, &current) || current != expected)
                return false;
        }
        return true;
    };
    if (!check({0x00489891U, 0x004898b2U, 0x00489967U, 0x004899a9U,
                0x004899cfU, 0x004899f1U, 0x00489a12U, 0x00489a3aU,
                0x00489ab0U, 0x00797499U, 0x0079a980U},
               kNameplateOldTableBase) ||
        !check({0x004897f8U, 0x004898c5U},
               kNameplateOldTableBase + kNameplateTableStride) ||
        !check({0x004897d7U},
               kNameplateOldTableBase + kNameplateTableStride + 0x10U) ||
        !check({0x00489920U},
               kNameplateOldTableBase + 2U * kNameplateTableStride - 4U) ||
        !check({0x00489816U, 0x004898d6U}, kNameplateOldTableEnd) ||
        !check({0x004897eeU}, kNameplateOldTableEnd + 0x10U) ||
        !check({0x00489949U}, kNameplateOldTableEnd + 0x330U) ||
        !check({0x00489839U, 0x0048984dU, 0x00489861U, 0x00489875U,
                0x00489a7cU, 0x00489a96U},
               kNameplateOldTableBase + 0x28U) ||
        !check({0x004898a5U, 0x00489957U, 0x0048999bU, 0x004899b9U,
                0x004899dfU, 0x00489a04U, 0x00489a27U, 0x00489a6bU,
                0x00489a88U, 0x0079748fU, 0x0079a976U},
               kNameplateOldTableCount))
        return false;

    void* allocation = VirtualAlloc(
        nullptr, kNameplateTableBytes, MEM_COMMIT | MEM_RESERVE,
        PAGE_READWRITE);
    if (allocation == nullptr) return false;
    const auto table_base = reinterpret_cast<std::uintptr_t>(allocation);
    if (table_base > 0xffffffffU ||
        kNameplateTableBytes - 1U > 0xffffffffU - table_base)
    {
        VirtualFree(allocation, 0, MEM_RELEASE);
        return false;
    }

    const auto new_table_base = static_cast<std::uint32_t>(table_base);
    const auto new_table_end =
        new_table_base + kNameplateNewTableCount * kNameplateTableStride;
    struct DwordPatch
    {
        std::uintptr_t address;
        std::uint32_t expected;
        std::uint32_t replacement;
    };
    std::vector<DwordPatch> patches;
    const auto add = [&](std::initializer_list<std::uintptr_t> addresses,
                         std::uint32_t expected, std::uint32_t replacement) {
        for (const std::uintptr_t address : addresses)
            patches.push_back({address, expected, replacement});
    };
    add({0x00489891U, 0x004898b2U, 0x00489967U, 0x004899a9U, 0x004899cfU,
         0x004899f1U, 0x00489a12U, 0x00489a3aU, 0x00489ab0U, 0x00797499U,
         0x0079a980U},
        kNameplateOldTableBase, new_table_base);
    add({0x004897f8U, 0x004898c5U},
        kNameplateOldTableBase + kNameplateTableStride,
        new_table_base + kNameplateTableStride);
    add({0x004897d7U},
        kNameplateOldTableBase + kNameplateTableStride + 0x10U,
        new_table_base + kNameplateTableStride + 0x10U);
    add({0x00489920U},
        kNameplateOldTableBase + 2U * kNameplateTableStride - 4U,
        new_table_base + 2U * kNameplateTableStride - 4U);
    add({0x00489816U, 0x004898d6U}, kNameplateOldTableEnd, new_table_end);
    add({0x004897eeU}, kNameplateOldTableEnd + 0x10U,
        new_table_end + 0x10U);
    add({0x00489949U}, kNameplateOldTableEnd + 0x330U,
        new_table_end + 0x330U);
    add({0x00489839U, 0x0048984dU, 0x00489861U, 0x00489875U,
         0x00489a7cU, 0x00489a96U},
        kNameplateOldTableBase + 0x28U, new_table_base + 0x28U);
    add({0x004898a5U, 0x00489957U, 0x0048999bU, 0x004899b9U,
         0x004899dfU, 0x00489a04U, 0x00489a27U, 0x00489a6bU,
         0x00489a88U, 0x0079748fU, 0x0079a976U},
        kNameplateOldTableCount, kNameplateNewTableCount);

    for (const DwordPatch& patch : patches)
    {
        if (!WriteGameDword(patch.address, patch.replacement))
            return false;
    }
    g_nameplate_table_allocation = allocation;
    return true;
}

bool GameIsForeground()
{
    const HWND foreground = GetForegroundWindow();
    if (foreground == nullptr) return false;
    DWORD process_id = 0;
    GetWindowThreadProcessId(foreground, &process_id);
    return process_id == GetCurrentProcessId();
}

bool NativeChatInputIsOpen()
{
    const std::uintptr_t address = GameAddress(kChatOpenOffset);
    return address != 0U &&
        *reinterpret_cast<volatile const std::uint8_t*>(address) != 0U;
}

// game1127 opens chat on the Enter key-down (scan 0x1c sets the pressed flag that
// world_chat_hotkeys 0x43ec47 consumes); WM_CHAR '\r' alone is ignored while chat
// is closed. The opener then swallows the next WM_CHAR (normally the '\r' that
// TranslateMessage produces), so send that too. lParam bit 30 (repeat) skips the
// synthetic-key counter 0x4b20ea.
bool OpenNativeChatInput(HWND window)
{
    if (NativeChatInputIsOpen()) return true;
    if (!g_original_window_proc) return false;
    constexpr LPARAM kEnterDown = 1 | (0x1c << 16) | (1 << 30);
    CallWindowProcW(g_original_window_proc, window, WM_KEYDOWN, VK_RETURN, kEnterDown);
    if (!NativeChatInputIsOpen()) return false;
    CallWindowProcW(g_original_window_proc, window, WM_CHAR, L'\r', kEnterDown);
    return NativeChatInputIsOpen();
}

std::size_t BoundedLength(const wchar_t* text, std::size_t limit)
{
    std::size_t length = 0;
    while (length < limit && text[length] != L'\0') ++length;
    return length;
}

std::size_t BoundedLength(const char* text, std::size_t limit)
{
    std::size_t length = 0;
    while (length < limit && text[length] != '\0') ++length;
    return length;
}

std::optional<bool> ReadBooleanEnvironmentVariable(const wchar_t* name)
{
    wchar_t value[32]{};
    const DWORD length = GetEnvironmentVariableW(
        name, value, static_cast<DWORD>(std::size(value)));
    if (length == 0U || length >= std::size(value)) return std::nullopt;
    if (std::wstring_view(value, length) == L"0" ||
        std::wstring_view(value, length) == L"false")
        return false;
    if (std::wstring_view(value, length) == L"1" ||
        std::wstring_view(value, length) == L"true")
        return true;
    return std::nullopt;
}

std::optional<bool> ReadClipboardPasteSettingFromConfig()
{
    wchar_t path_value[32768]{};
    const DWORD length = GetEnvironmentVariableW(
        kLauncherConfigPathEnvironment,
        path_value,
        static_cast<DWORD>(std::size(path_value)));
    if (length == 0U || length >= std::size(path_value)) return std::nullopt;

    std::ifstream input(
        std::filesystem::path(std::wstring(path_value, length)),
        std::ios::binary);
    if (!input) return std::nullopt;
    const std::string contents(
        (std::istreambuf_iterator<char>(input)),
        std::istreambuf_iterator<char>());
    const std::string key = "\"clipboardPasteEnabled\"";
    const std::size_t key_position = contents.find(key);
    if (key_position == std::string::npos) return std::nullopt;
    const std::size_t colon = contents.find(':', key_position + key.size());
    if (colon == std::string::npos) return std::nullopt;

    std::size_t value_position = colon + 1U;
    while (value_position < contents.size() &&
        (contents[value_position] == ' ' || contents[value_position] == '\t' ||
         contents[value_position] == '\r' || contents[value_position] == '\n'))
        ++value_position;
    if (contents.compare(value_position, 4U, "true") == 0) return true;
    if (contents.compare(value_position, 5U, "false") == 0) return false;
    return std::nullopt;
}

bool ClipboardPasteEnabled()
{
    return ReadClipboardPasteSettingFromConfig().value_or(
        g_clipboard_paste_enabled.load(std::memory_order_acquire));
}

std::wstring ReadClipboardText()
{
    if (!OpenClipboard(nullptr)) return {};

    std::wstring text;
    HANDLE data = GetClipboardData(CF_UNICODETEXT);
    if (data != nullptr)
    {
        const SIZE_T byte_count = std::min<SIZE_T>(
            GlobalSize(data),
            (kMaximumClipboardCharacters + 1U) * sizeof(wchar_t));
        const auto* value = static_cast<const wchar_t*>(GlobalLock(data));
        if (value != nullptr && byte_count >= sizeof(wchar_t))
        {
            const std::size_t length = std::min<std::size_t>(
                BoundedLength(value, byte_count / sizeof(wchar_t)),
                kMaximumClipboardCharacters);
            text.assign(
                value,
                length);
            GlobalUnlock(data);
        }
        else if (value != nullptr)
        {
            GlobalUnlock(data);
        }
    }

    if (text.empty())
    {
        data = GetClipboardData(CF_TEXT);
        if (data != nullptr)
        {
            const SIZE_T byte_count = std::min<SIZE_T>(
                GlobalSize(data), kMaximumClipboardCharacters * 4U + 1U);
            const auto* value = static_cast<const char*>(GlobalLock(data));
            if (value != nullptr && byte_count != 0U)
            {
                const std::size_t length = BoundedLength(value, byte_count);
                int wide_length = MultiByteToWideChar(
                    CP_UTF8, MB_ERR_INVALID_CHARS, value,
                    static_cast<int>(length), nullptr, 0);
                const UINT code_page = wide_length > 0 ? CP_UTF8 : CP_ACP;
                if (wide_length <= 0)
                    wide_length = MultiByteToWideChar(
                        code_page, 0, value, static_cast<int>(length),
                        nullptr, 0);
                if (wide_length > 0)
                {
                    const int output_length = std::min<int>(
                        wide_length,
                        static_cast<int>(kMaximumClipboardCharacters));
                    text.resize(static_cast<std::size_t>(output_length));
                    MultiByteToWideChar(
                        code_page, 0, value, static_cast<int>(length),
                        text.data(), output_length);
                }
                GlobalUnlock(data);
            }
            else if (value != nullptr)
            {
                GlobalUnlock(data);
            }
        }
    }
    CloseClipboard();

    for (wchar_t& character : text)
        if (character == L'\r' || character == L'\n') character = L' ';
    return text;
}

void SendClipboardText()
{
    if (!ClipboardPasteEnabled()) return;
    const std::wstring text = ReadClipboardText();
    if (text.empty()) return;

    // SendInput may accept only a prefix of the requested array. Wine can do
    // this when its input queue is briefly full. Since every character is a
    // down/up pair, returning after an odd prefix would leave the last
    // injected character logically held forever. Continue with the remaining
    // suffix so a partial call resumes at the matching key-up; if the queue
    // stops accepting input after a key-down, explicitly finish that pair.
    const auto send_balanced = [](INPUT* inputs, std::size_t input_count) {
        return btui::SendBalancedInputPairs(
            input_count,
            [&](std::size_t offset, std::size_t remaining) {
                // Re-read the setting for every SendInput call. The in-game
                // settings window can disable paste while a large clipboard
                // is being delivered. If a previous call accepted an odd
                // prefix, the repair callback below still sends its matching
                // key-up even after the feature has been disabled.
                if (!ClipboardPasteEnabled()) return std::size_t{0U};
                return static_cast<std::size_t>(SendInput(
                    static_cast<UINT>(remaining), inputs + offset,
                    sizeof(INPUT)));
            },
            [&](std::size_t offset) {
                INPUT release = inputs[offset];
                release.ki.dwFlags |= KEYEVENTF_KEYUP;
                SendInput(1U, &release, sizeof(INPUT));
            });
    };

    std::array<INPUT, kClipboardInputBatchSize> inputs{};
    std::size_t input_count = 0;
    for (const wchar_t character : text)
    {
        if (input_count + 2U > inputs.size())
        {
            if (!send_balanced(inputs.data(), input_count)) return;
            input_count = 0U;
            // Yield between small batches so a long paste cannot monopolize
            // either the input queue or this worker thread.
            Sleep(0);
        }

        INPUT down{};
        down.type = INPUT_KEYBOARD;
        down.ki.wScan = static_cast<WORD>(character);
        down.ki.dwFlags = KEYEVENTF_UNICODE;
        inputs[input_count++] = down;

        INPUT up = down;
        up.ki.dwFlags |= KEYEVENTF_KEYUP;
        inputs[input_count++] = up;
    }
    if (input_count != 0U)
        (void)send_balanced(inputs.data(), input_count);
}

void QueueClipboardPaste()
{
    if (ClipboardPasteEnabled() && g_clipboard_paste_event != nullptr)
        SetEvent(g_clipboard_paste_event);
}

DWORD WINAPI ClipboardPasteWorkerThread(void*)
{
    for (;;)
    {
        const DWORD result = WaitForSingleObject(
            g_clipboard_paste_event, INFINITE);
        if (result != WAIT_OBJECT_0) return 1U;
        SendClipboardText();
    }
}

// Ctrl+V is detected from the game window's own WM_KEYDOWN, never from a
// WH_KEYBOARD_LL hook. Under Wine a low-level hook sits in front of Wine's
// DirectInput keyboard hook in the same process; whenever the hook thread is
// late answering (it used to poll the launcher config here as well) Wine skips
// the rest of the chain, DirectInput never sees that key-up and the key stays
// held in DAoC (stuck strafe, a phantom forward key on every key press) until
// the device is reacquired. Window messages need no extra thread.
void MaybeQueueClipboardPaste(UINT message, WPARAM w_param, LPARAM l_param)
{
    if (message != WM_KEYDOWN ||
        w_param != static_cast<WPARAM>(btui::kClipboardPasteVirtualKey))
        return;
    // Ignore auto-repeat so holding Ctrl+V pastes once.
    if ((static_cast<std::uint32_t>(l_param) & 0x40000000U) != 0U) return;
    const bool control_down = GetKeyState(VK_CONTROL) < 0;
    if (!control_down) return;
    // The settings file is read only after the cheap checks pass.
    const bool enabled = ClipboardPasteEnabled();
    if (btui::ShouldQueueClipboardPaste(
            enabled,
            false,
            static_cast<std::uint32_t>(w_param),
            false,
            control_down,
            GameIsForeground(),
            KeyboardCaptureActive(),
            g_clipboard_paste_event != nullptr) &&
        NativeChatInputIsOpen())
        QueueClipboardPaste();
}

void StartClipboardPaste()
{
    if (g_clipboard_paste_started.exchange(true, std::memory_order_acq_rel))
        return;

    g_clipboard_paste_enabled.store(
        ReadBooleanEnvironmentVariable(kClipboardSettingEnvironment)
            .value_or(true),
        std::memory_order_release);
    g_clipboard_paste_event = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    if (g_clipboard_paste_event == nullptr)
    {
        DebugMessage(L"Could not create clipboard paste event.");
        g_clipboard_paste_started.store(false, std::memory_order_release);
        return;
    }
    const HANDLE worker = CreateThread(
        nullptr, 0, &ClipboardPasteWorkerThread, nullptr, 0, nullptr);
    if (worker == nullptr)
    {
        DebugMessage(L"Could not start clipboard paste worker.");
        CloseHandle(g_clipboard_paste_event);
        g_clipboard_paste_event = nullptr;
        g_clipboard_paste_started.store(false, std::memory_order_release);
        return;
    }
    CloseHandle(worker);
}

// Group labels are selected by display-row index. The expanded display table
// leaves every stock heading at its native row, so only the new Blackthorn row
// needs a bridge-owned label stub.
__declspec(naked) void KeyboardGroupLabelHook()
{
    __asm
    {
        cmp eax, 91
        je blackthorn_group
        jmp dword ptr [g_keyboard_group_label_original]
    blackthorn_group:
        jmp dword ptr [g_keyboard_group_label_stub]
    }
}

// game1127.dll constructs this list before the first /keyboard repaint.  The
// bridge can be loaded after that construction, so patching the constructor
// is necessary for fresh objects, while the direct resize below covers the
// already-created object in the current process.
bool EnsureBridgeKeyboardListCapacity()
{
    if (g_keyboard_list_capacity_installed) return true;

    const std::uintptr_t manager_global_address =
        GameAddress(kUiManagerGlobalVa);
    const std::uintptr_t resize_address = GameAddress(kKeyboardListResizeVa);
    const std::uintptr_t initialize_address =
        GameAddress(kKeyboardListInitializeVa);
    const std::uintptr_t list_vtable_address =
        GameAddress(kKeyboardListVtableVa);
    if (manager_global_address == 0U || resize_address == 0U ||
        initialize_address == 0U || list_vtable_address == 0U)
        return false;

    auto* manager = *reinterpret_cast<std::uint8_t**>(
        manager_global_address);
    if (manager == nullptr) return false;
    auto* list = *reinterpret_cast<std::uint8_t**>(
        manager + kKeyboardListObjectOffset);
    if (list == nullptr ||
        *reinterpret_cast<void**>(list) !=
            reinterpret_cast<void*>(list_vtable_address))
        return false;

    const auto resize = reinterpret_cast<KeyboardListResizeFn>(resize_address);
    const auto initialize = reinterpret_cast<KeyboardListInitializeFn>(
        initialize_address);
    resize(list + kKeyboardListStateOffset, kBridgeKeyboardRowCount);
    initialize(list);
    g_keyboard_list_capacity_installed = true;
    DebugMessage(L"Blackthorn /keyboard list capacity extended.");
    return true;
}

bool InstallBridgeKeyboardLabels()
{
    if (g_keyboard_label_stubs != nullptr) return true;
    const std::uintptr_t limit_address = GameAddress(kKeyboardActionLimitVa);
    const std::uintptr_t table_operand_address =
        GameAddress(kKeyboardActionTableOperandVa);
    const std::uintptr_t table_address = GameAddress(kKeyboardActionTableVa);
    const std::uintptr_t default_address = GameAddress(kKeyboardActionDefaultVa);
    const std::uintptr_t display_order_address =
        GameAddress(kKeyboardDisplayOrderVa);
    const std::uintptr_t display_init_tail_address =
        GameAddress(kKeyboardDisplayOrderInitTailVa);
    const std::uintptr_t group_label_address =
        GameAddress(kKeyboardGroupLabelVa);
    const std::uintptr_t group_label_call_site =
        GameAddress(kKeyboardGroupLabelCallSiteVa);
    const std::uintptr_t list_constructor_row_count_address =
        GameAddress(kKeyboardListConstructorRowCountVa);
    const std::uintptr_t manager_address = GameAddress(kGameStringManagerVa);
    const std::uintptr_t builder_address = GameAddress(kBuildGameStringVa);
    if (limit_address == 0U || table_operand_address == 0U ||
        table_address == 0U || default_address == 0U ||
        display_order_address == 0U || display_init_tail_address == 0U ||
        group_label_address == 0U || group_label_call_site == 0U ||
        list_constructor_row_count_address == 0U ||
        manager_address == 0U || builder_address == 0U) return false;

    constexpr std::size_t kStockActionCount = 87U;
    constexpr std::size_t kExtendedActionCount = 90U;
    // One 10-byte `mov [row], id` per row from the first bridge row, then
    // `pop edi; ret`, rounded up.
    constexpr std::size_t kDisplayInitializerStubBytes = 256U;
    static_assert((kBridgeKeyboardDisplayOrder.size() -
        kBridgeKeyboardDisplayFirstRow) * 10U + 2U <= kDisplayInitializerStubBytes,
        "the display initializer stub must hold every bridge row");
    const auto* stock_table = reinterpret_cast<const std::uint32_t*>(table_address);
    constexpr std::array<std::uint8_t, 10> kExpectedDisplayInitTail = {
        0xc7, 0x05, 0xdc, 0x2d, 0xf8, 0x00, 0x55, 0x00, 0x00, 0x00,
    };
    if (*reinterpret_cast<const std::uint8_t*>(limit_address) != 86U ||
        *reinterpret_cast<const std::uint32_t*>(table_operand_address) !=
            static_cast<std::uint32_t>(table_address) ||
        std::memcmp(reinterpret_cast<const void*>(display_init_tail_address),
            kExpectedDisplayInitTail.data(), kExpectedDisplayInitTail.size()) != 0)
        return false;

    const auto expected_display_order_address =
        static_cast<std::uint32_t>(display_order_address);
    for (const std::uintptr_t operand_va : kKeyboardDisplayOrderOperandVas)
    {
        if (*reinterpret_cast<const std::uint32_t*>(GameAddress(operand_va)) !=
            expected_display_order_address)
            return false;
    }
    if (*reinterpret_cast<const std::uint8_t*>(
            GameAddress(kKeyboardGroupLabelRowLimitVa)) != 0x5cU ||
        *reinterpret_cast<const std::uint8_t*>(
            GameAddress(kKeyboardDisplayLoopRowLimitVa)) != 0x5cU ||
        *reinterpret_cast<const std::uint8_t*>(
            GameAddress(kKeyboardSelectionRowLimitVa)) != 0x5cU ||
        *reinterpret_cast<const std::uint8_t*>(
            list_constructor_row_count_address) != 0x5cU)
        return false;

    for (const BridgeKeyboardAction& action : kBridgeKeyboardActions)
    {
        if (std::find(kBridgeKeyboardSlots.begin(), kBridgeKeyboardSlots.end(),
                action.native_id) == kBridgeKeyboardSlots.end()) return false;
        // Stock reserved IDs deliberately point at the empty/default case.
        // Refuse an unknown client instead of redirecting a real action.
        if (action.native_id < kStockActionCount &&
            stock_table[action.native_id] !=
                static_cast<std::uint32_t>(default_address)) return false;
    }

    constexpr std::size_t kStubBytes = 32U;
    const std::size_t stubs_bytes =
        kStubBytes * (kBridgeKeyboardActions.size() + 1U);
    const std::size_t allocation_bytes = stubs_bytes +
        kDisplayInitializerStubBytes +
        sizeof(std::uint32_t) * kExtendedActionCount +
        sizeof(std::int32_t) * kBridgeKeyboardDisplayOrder.size();
    auto* allocation = static_cast<std::uint8_t*>(VirtualAlloc(
        nullptr, allocation_bytes,
        MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE));
    if (allocation == nullptr) return false;
    auto* display_initializer_stub = allocation + stubs_bytes;
    auto* extended_table = reinterpret_cast<std::uint32_t*>(
        display_initializer_stub + kDisplayInitializerStubBytes);
    auto* display_order = reinterpret_cast<std::int32_t*>(
        extended_table + kExtendedActionCount);
    std::copy(kBridgeKeyboardDisplayOrder.begin(),
        kBridgeKeyboardDisplayOrder.end(), display_order);
    std::memcpy(extended_table, stock_table,
        sizeof(std::uint32_t) * kStockActionCount);
    std::fill(extended_table + kStockActionCount,
        extended_table + kExtendedActionCount,
        static_cast<std::uint32_t>(default_address));

    const auto write_label_stub = [&](std::uint8_t* stub, const char* label) {
        std::vector<std::uint8_t> code;
        code.insert(code.end(), {0x6a, 0x00, 0x68}); // push 0; push label
        AppendU32(code, reinterpret_cast<std::uint32_t>(label));
        code.push_back(0xa1); // mov eax, [game string manager]
        AppendU32(code, static_cast<std::uint32_t>(manager_address));
        code.insert(code.end(), {0x8b, 0xc8, 0xb8}); // mov ecx,eax; mov eax,builder
        AppendU32(code, static_cast<std::uint32_t>(builder_address));
        code.insert(code.end(), {0xff, 0xd0, 0xc3}); // call eax; ret
        std::memcpy(stub, code.data(), code.size());
    };
    for (std::size_t index = 0; index < kBridgeKeyboardActions.size(); ++index)
    {
        const BridgeKeyboardAction& action = kBridgeKeyboardActions[index];
        std::uint8_t* stub = allocation + index * kStubBytes;
        write_label_stub(stub, action.label);
        extended_table[action.native_id] =
            static_cast<std::uint32_t>(reinterpret_cast<std::uintptr_t>(stub));
    }
    auto* group_label_stub =
        allocation + kBridgeKeyboardActions.size() * kStubBytes;
    write_label_stub(group_label_stub, kBlackthornKeyboardGroup);

    std::vector<std::uint8_t> display_initializer_code;
    const auto append_display_row = [&](std::size_t row, std::uint32_t action_id) {
        display_initializer_code.insert(
            display_initializer_code.end(), {0xc7, 0x05}); // mov [row], id
        AppendU32(display_initializer_code, static_cast<std::uint32_t>(
            reinterpret_cast<std::uintptr_t>(display_order) +
            row * sizeof(std::int32_t)));
        AppendU32(display_initializer_code, action_id);
    };
    for (std::size_t row = kBridgeKeyboardDisplayFirstRow;
        row < kBridgeKeyboardDisplayOrder.size(); ++row)
        append_display_row(row,
            static_cast<std::uint32_t>(kBridgeKeyboardDisplayOrder[row]));
    display_initializer_code.insert(
        display_initializer_code.end(), {0x5f, 0xc3}); // pop edi; ret
    std::memcpy(display_initializer_stub, display_initializer_code.data(),
        display_initializer_code.size());
    FlushInstructionCache(GetCurrentProcess(), allocation, allocation_bytes);

    const std::uint32_t extended_table_address = static_cast<std::uint32_t>(
        reinterpret_cast<std::uintptr_t>(extended_table));
    if (!WriteGameMemory(reinterpret_cast<void*>(table_operand_address),
            &extended_table_address, sizeof(extended_table_address)))
    {
        VirtualFree(allocation, 0, MEM_RELEASE);
        return false;
    }
    constexpr std::uint8_t kExtendedLimit =
        static_cast<std::uint8_t>(kExtendedActionCount - 1U);
    if (!WriteGameMemory(reinterpret_cast<void*>(limit_address),
            &kExtendedLimit, sizeof(kExtendedLimit)))
    {
        const std::uint32_t stock_table_address =
            static_cast<std::uint32_t>(table_address);
        if (WriteGameMemory(reinterpret_cast<void*>(table_operand_address),
                &stock_table_address, sizeof(stock_table_address)))
            VirtualFree(allocation, 0, MEM_RELEASE);
        else
            g_keyboard_label_stubs = allocation;
        return false;
    }

    std::vector<std::uint8_t> display_init_patch{0xe9};
    const std::int32_t display_stub_delta = static_cast<std::int32_t>(
        reinterpret_cast<std::uintptr_t>(display_initializer_stub) -
        (display_init_tail_address + 5U));
    AppendU32(display_init_patch, static_cast<std::uint32_t>(display_stub_delta));
    display_init_patch.insert(display_init_patch.end(), 5U, 0x90);
    if (!WriteGameMemory(reinterpret_cast<void*>(display_init_tail_address),
            display_init_patch.data(), display_init_patch.size()))
    {
        g_keyboard_label_stubs = allocation;
        return false;
    }

    const std::uint32_t display_order_pointer = static_cast<std::uint32_t>(
        reinterpret_cast<std::uintptr_t>(display_order));
    for (const std::uintptr_t operand_va : kKeyboardDisplayOrderOperandVas)
    {
        if (!WriteGameMemory(reinterpret_cast<void*>(GameAddress(operand_va)),
                &display_order_pointer, sizeof(display_order_pointer)))
        {
            g_keyboard_label_stubs = allocation;
            return false;
        }
    }
    constexpr std::uint8_t kExtendedDisplayRowLimit = kBridgeKeyboardRowCount;
    if (!WriteGameMemory(reinterpret_cast<void*>(
            GameAddress(kKeyboardGroupLabelRowLimitVa)),
            &kExtendedDisplayRowLimit, sizeof(kExtendedDisplayRowLimit)) ||
        !WriteGameMemory(reinterpret_cast<void*>(
            GameAddress(kKeyboardDisplayLoopRowLimitVa)),
            &kExtendedDisplayRowLimit, sizeof(kExtendedDisplayRowLimit)) ||
        !WriteGameMemory(reinterpret_cast<void*>(
            GameAddress(kKeyboardSelectionRowLimitVa)),
            &kExtendedDisplayRowLimit, sizeof(kExtendedDisplayRowLimit)))
    {
        g_keyboard_label_stubs = allocation;
        return false;
    }
    constexpr std::uint8_t kExtendedKeyboardListRowLimit = kBridgeKeyboardRowCount;
    if (!WriteGameMemory(reinterpret_cast<void*>(
            list_constructor_row_count_address),
            &kExtendedKeyboardListRowLimit,
            sizeof(kExtendedKeyboardListRowLimit)))
    {
        g_keyboard_label_stubs = allocation;
        return false;
    }

    constexpr std::array<std::uint8_t, 5> kExpectedGroupLabelCall = {
        0xe8, 0x3a, 0xf4, 0xff, 0xff,
    };
    std::array<std::uint8_t, 5> group_label_call_patch{0xe8};
    const std::int32_t group_label_delta = static_cast<std::int32_t>(
        reinterpret_cast<std::uintptr_t>(&KeyboardGroupLabelHook) -
        (group_label_call_site + group_label_call_patch.size()));
    std::memcpy(group_label_call_patch.data() + 1U,
        &group_label_delta, sizeof(group_label_delta));
    g_keyboard_group_label_original =
        reinterpret_cast<void*>(group_label_address);
    g_keyboard_group_label_stub = group_label_stub;
    if (std::memcmp(reinterpret_cast<const void*>(group_label_call_site),
            kExpectedGroupLabelCall.data(), kExpectedGroupLabelCall.size()) != 0 ||
        !WriteGameMemory(reinterpret_cast<void*>(group_label_call_site),
            group_label_call_patch.data(), group_label_call_patch.size()))
    {
        g_keyboard_label_stubs = allocation;
        return false;
    }

    g_keyboard_label_stubs = allocation;
    g_keyboard_display_order = display_order;
    return true;
}

bool EnsureBridgeKeyboardDisplayOrder()
{
    if (g_keyboard_display_installed) return true;
    auto* display_order = g_keyboard_display_order;
    if (display_order == nullptr) return false;

    // Keep the relocated table correct even when the game has already passed
    // its stock initializer before the bridge starts.
    for (std::size_t row = kBridgeKeyboardDisplayFirstRow;
        row < kBridgeKeyboardDisplayOrder.size(); ++row)
    {
        const std::int32_t value = kBridgeKeyboardDisplayOrder[row];
        if (display_order[row] == value) continue;
        if (!WriteGameMemory(&display_order[row], &value, sizeof(value)))
            return false;
    }
    g_keyboard_display_installed = true;
    DebugMessage(L"Blackthorn /keyboard display entries installed.");
    return true;
}

void ProcessBridgeNativeActions()
{
    if (!g_logged_native_before_key_clear.exchange(true))
        DebugMessage(L"DAoC native pre-clear action hook reached.");
    EnsureBridgeKeyboardDisplayOrder();
    // The constructor patch handles the normal startup order.  If the bridge
    // arrived after the UI manager was created, grow that live list on the
    // game thread before /keyboard is rebuilt or scrolled.
    EnsureBridgeKeyboardListCapacity();
    const auto action_state = reinterpret_cast<NativeActionStateFn>(
        GameAddress(kNativeActionStateVa));
    const auto current_modifiers = reinterpret_cast<NativeCurrentModifiersFn>(
        GameAddress(kNativeCurrentModifiersVa));
    if (action_state == nullptr || current_modifiers == nullptr) return;

    // DAoC's evaluator owns binding lookup, modifier matching, focus/input
    // availability, and its normal keyboard-state rules. The only additional
    // suppression is for a CEF field, a state the original client cannot know.
    const bool cef_capture = KeyboardCaptureActive();
    const std::uint32_t modifiers = cef_capture ? 0U : current_modifiers();
    for (std::size_t index = 0; index < kBridgeKeyboardActions.size(); ++index)
    {
        const BridgeKeyboardAction& action = kBridgeKeyboardActions[index];
        const bool down = !cef_capture &&
            action_state(action.native_id, modifiers, 1U) > 0;
        if (down && !g_bridge_action_down[index])
        {
            bool published = false;
            std::scoped_lock lock(g_windows_mutex);
            if (g_registry && g_registry->IsOpen())
                published = g_registry->PublishToggleWindow(action.window_key);
            std::wstringstream message;
            message << L"Native binding '" << action.label
                << L"' pressed; toggle target='" << action.window_key
                << L"' published=" << (published ? 1 : 0);
            DebugMessage(message.str().c_str());
        }
        g_bridge_action_down[index] = down;
    }
}

// The cleanup function takes its scan code in EAX. Evaluate bridge actions on
// the first cleanup iteration, preserve all live state, then tail-call DAoC's
// original function so its caller's stack and loop remain completely intact.
__declspec(naked) void NativeClearKeyHook()
{
    __asm
    {
        cmp eax, 1
        jne clear_native_key
        pushfd
        pushad
        call ProcessBridgeNativeActions
        popad
        popfd
    clear_native_key:
        jmp dword ptr [g_native_clear_key_original]
    }
}

bool ApplyNameplateRange(std::uint32_t monster_range)
{
    if (monster_range < 1200U || monster_range > 4000U) return false;
    const HMODULE game = GetModuleHandleW(kGameModuleName);
    if (game == nullptr) return false;
    const auto base = reinterpret_cast<std::uintptr_t>(game);
    const auto at = [&](std::uintptr_t va) {
        return base + va - kGameImageBase;
    };
    auto* hook_address = reinterpret_cast<std::uint8_t*>(at(kNameplateHookVa));
    auto* cave_address = reinterpret_cast<std::uint8_t*>(at(kNameplateCaveVa));

    constexpr std::array<std::uint8_t, 31> stolen = {
        0xd9, 0x45, 0x28, 0x51, 0xd8, 0x0d, 0xac, 0x78, 0x96, 0x00, 0x51,
        0xd9, 0x5c, 0x24, 0x04, 0xd9, 0x05, 0x84, 0x76, 0x96, 0x00, 0xd9,
        0x1c, 0x24, 0x6a, 0x00, 0xe8, 0xeb, 0xb3, 0xfe, 0xff,
    };
    std::vector<std::uint8_t> hook;
    AppendJump(hook, 0xe9, kNameplateHookVa, kNameplateCaveVa);
    hook.resize(stolen.size(), 0x90);
    const bool installed = std::equal(hook.begin(), hook.end(), hook_address);
    if (!installed && !std::equal(stolen.begin(), stolen.end(), hook_address))
        return false;

    if (installed)
    {
        const float player = kPlayerNameplateRange;
        const float monster = static_cast<float>(monster_range);
        return
            WriteGameMemory(
                reinterpret_cast<void*>(at(kNameplatePlayerConstantVa)),
                &player, sizeof(player)) &&
            WriteGameMemory(
                reinterpret_cast<void*>(at(kNameplateMonsterConstantVa)),
                &monster, sizeof(monster));
    }

    std::vector<std::uint8_t> cave = {
        0x8b, 0x45, 0x08, 0xf6, 0x40, 0x28, 0x04, 0x75, 0x0b, 0xd9, 0x45,
        0x28, 0xd8, 0x0d,
    };
    AppendU32(cave, static_cast<std::uint32_t>(at(kNameplatePlayerConstantVa)));
    cave.insert(cave.end(), {0xeb, 0x06, 0xd9, 0x05});
    AppendU32(cave, static_cast<std::uint32_t>(at(kNameplateMonsterConstantVa)));
    cave.insert(cave.end(), {
        0x51, 0x51, 0xd9, 0x5c, 0x24, 0x04, 0xd9, 0x05, 0x84, 0x76,
        0x96, 0x00, 0xd9, 0x1c, 0x24, 0x6a, 0x00,
    });
    AppendJump(cave, 0xe8, kNameplateCaveVa + cave.size(), kNameplateCallTargetVa);
    AppendJump(cave, 0xe9, kNameplateCaveVa + cave.size(), kNameplateReturnVa);
    cave.resize(0x50, 0xcc);
    const float monster = static_cast<float>(monster_range);
    std::memcpy(cave.data() + kNameplatePlayerConstantVa - kNameplateCaveVa,
        &kPlayerNameplateRange, sizeof(kPlayerNameplateRange));
    std::memcpy(cave.data() + kNameplateMonsterConstantVa - kNameplateCaveVa,
        &monster, sizeof(monster));
    return WriteGameMemory(cave_address, cave.data(), cave.size()) &&
        WriteGameMemory(hook_address, hook.data(), hook.size());
}

void RefreshNameplateRequest()
{
    if (!g_registry || !g_registry->IsOpen()) return;
    const btui::NameplateRequestState request = g_registry->GetNameplateRequest();
    if (request.request_sequence == 0U ||
        request.request_sequence == g_nameplate_request_sequence)
        return;
    g_nameplate_request_sequence = request.request_sequence;
    g_registry->CompleteNameplateRequest(
        request.request_sequence, ApplyNameplateRange(request.monster_range));
}

bool EnsureRegistry()
{
    std::scoped_lock lock(g_windows_mutex);
    if (g_registry && g_registry->IsOpen()) return true;
    std::string error;
    btui::SharedWindowRegistry opened =
        btui::SharedWindowRegistry::Open(RegistryPath(), &error);
    if (!opened.IsOpen())
    {
        if (!g_registry_failure_logged.exchange(true))
        {
            const std::wstring detail(error.begin(), error.end());
            const std::wstring message = L"Could not open BTUI window registry at " +
                RegistryPath().wstring() + L": " + detail;
            DebugMessage(message.c_str());
        }
        return false;
    }
    g_registry = std::make_unique<btui::SharedWindowRegistry>(std::move(opened));
    g_registry_failure_logged = false;
    // Which file, not just that it worked. The host can be restarted onto a new
    // session while the game keeps running, and a bridge left reading the old
    // session's registry sees every window that already existed and none of the
    // ones opened afterwards — which looks exactly like windows that refuse to
    // appear.
    DebugMessage(
        (L"Connected to BTUI window registry at " + RegistryPath().wstring())
            .c_str());
    return true;
}

void RefreshWindows()
{
    constexpr ULONGLONG kHostHeartbeatTimeoutMs = 2000U;
    const ULONGLONG now = GetTickCount64();
    std::vector<btui::WindowDescriptor> descriptors;
    {
        std::scoped_lock lock(g_windows_mutex);
        if (!g_registry || !g_registry->IsOpen()) return;
        descriptors = g_registry->ListWindows();
    }

    std::unordered_set<std::uint32_t> active;
    for (const btui::WindowDescriptor& descriptor : descriptors)
    {
        active.insert(descriptor.window_id);
        {
            std::scoped_lock lock(g_windows_mutex);
            const auto existing = g_windows.find(descriptor.window_id);
            if (existing != g_windows.end())
            {
                existing->second->descriptor = descriptor;
                const btui::SurfaceState state = existing->second->surface.GetState();
                if (state.host_heartbeat != existing->second->observed_host_heartbeat)
                {
                    existing->second->observed_host_heartbeat = state.host_heartbeat;
                    existing->second->host_heartbeat_seen_at = now;
                    existing->second->host_confirmed = true;
                }
                continue;
            }
        }

        std::string error;
        btui::SharedSurface surface = btui::SharedSurface::Open(
            descriptor.surface_path, &error);
        if (!surface.IsOpen())
        {
            // Retried every pass, so this is said once per window rather than
            // four times a second: a surface the bridge cannot open is a window
            // that silently never draws, which is indistinguishable from one
            // that was never created at all.
            static std::unordered_set<std::uint32_t> reported;
            if (reported.insert(descriptor.window_id).second)
            {
                const std::wstring path = descriptor.surface_path.wstring();
                std::wostringstream message;
                message << L"window '" << std::wstring(
                        descriptor.key.begin(), descriptor.key.end())
                    << L"' id=" << descriptor.window_id
                    << L" could not open surface '" << path << L"': "
                    << std::wstring(error.begin(), error.end());
                DebugMessage(message.str().c_str());
            }
            continue;
        }
        auto window = std::make_unique<WindowRenderState>();
        window->descriptor = descriptor;
        window->surface = std::move(surface);
        window->state = window->surface.GetState();
        window->observed_host_heartbeat = window->state.host_heartbeat;
        // Whatever the surface already carries has been served by whichever
        // bridge was here before, so a re-injection does not re-centre a
        // window the player has since moved.
        window->observed_center_x_sequence =
            window->state.window_center_x_request_sequence;
        window->host_heartbeat_seen_at = now;
        window->base_width = window->state.base_width != 0U
            ? window->state.base_width : window->state.width;
        window->base_height = window->state.base_height != 0U
            ? window->state.base_height : window->state.height;
        // Ordinary in-game windows use the saved native scale. The bridge
        // previews the resize on the drawn surface and commits it on release.
        const float scale = WindowOwnsItsScale(window->descriptor.key)
            ? 1.0f
            : LoadWindowScale(window->descriptor.key);
        window->display_width = static_cast<std::uint32_t>(
            std::max(1.0f, std::round(window->base_width * scale)));
        window->display_height = static_cast<std::uint32_t>(
            std::max(1.0f, std::round(window->base_height * scale)));
        // An overlay covers the screen; the render pass pins it to the origin
        // and sizes it to the viewport, which is not knowable from here.
        if (!IsOverlayWindow(*window))
        {
            if (const auto position = LoadWindowPosition(window->descriptor.key))
            {
                window->state.x = position->x;
                window->state.y = position->y;
            }
            window->desired_x = window->state.x;
            window->desired_y = window->state.y;
            // Nothing has been painted yet, so the whole surface is all this
            // has to go on; the render pass narrows it to what is drawn as
            // soon as there is a frame to measure.
            const POINT clamped = ClampWindowPosition(
                {window->desired_x, window->desired_y},
                {0, 0},
                window->display_width,
                window->display_height);
            window->surface.SetPosition(clamped.x, clamped.y);
            window->state.x = clamped.x;
            window->state.y = clamped.y;
            window->surface.RequestViewSize(window->display_width, window->display_height);
        }
        // Set before the window is published to the render thread, which would
        // otherwise erase it as absent between here and the pass below.
        window->present = true;
        std::scoped_lock lock(g_windows_mutex);
        g_windows.emplace(descriptor.window_id, std::move(window));
    }

    std::scoped_lock lock(g_windows_mutex);
    for (auto& [window_id, window] : g_windows)
    {
        // Do not render or accept input until the host heartbeat has advanced
        // after this bridge opened the surface. Persisted registries/surfaces
        // can otherwise resurrect dead, uncloseable windows after a reboot.
        const bool was_registered = window->registered;
        window->present = active.contains(window_id);
        window->registered = window->present &&
            window->host_confirmed &&
            now - window->host_heartbeat_seen_at <= kHostHeartbeatTimeoutMs;

        // Logged on change rather than per pass: this runs continuously, and
        // the interesting moment is a window that never becomes drawable.
        if (window->registered != was_registered)
        {
            std::wostringstream message;
            message << L"window '" << std::wstring(
                    window->descriptor.key.begin(), window->descriptor.key.end())
                << L"' id=" << window_id
                << L" registered=" << (window->registered ? 1 : 0)
                << L" active=" << (active.contains(window_id) ? 1 : 0)
                << L" hostConfirmed=" << (window->host_confirmed ? 1 : 0)
                << L" heartbeatAgeMs=" << (now - window->host_heartbeat_seen_at);
            DebugMessage(message.str().c_str());
        }
    }
}

std::uint32_t CurrentModifiers()
{
    std::uint32_t modifiers = btui::protocol::ModifierNone;
    const auto key_state = [](int key) {
        return g_get_key_state_original != nullptr
            ? g_get_key_state_original(key)
            : GetKeyState(key);
    };
    if (key_state(VK_SHIFT) < 0) modifiers |= btui::protocol::ModifierShift;
    if (key_state(VK_CONTROL) < 0) modifiers |= btui::protocol::ModifierControl;
    if (key_state(VK_MENU) < 0) modifiers |= btui::protocol::ModifierAlt;
    if (key_state(VK_LBUTTON) < 0) modifiers |= btui::protocol::ModifierLeftButton;
    if (key_state(VK_MBUTTON) < 0) modifiers |= btui::protocol::ModifierMiddleButton;
    if (key_state(VK_RBUTTON) < 0) modifiers |= btui::protocol::ModifierRightButton;
    if ((key_state(VK_CAPITAL) & 1) != 0) modifiers |= btui::protocol::ModifierCapsLock;
    if ((key_state(VK_NUMLOCK) & 1) != 0) modifiers |= btui::protocol::ModifierNumLock;
    return modifiers;
}

bool PushInput(std::uint32_t window_id, btui::protocol::InputEvent event)
{
    event.modifiers = CurrentModifiers();
    if (event.type == btui::protocol::InputEventType::MouseWheel)
    {
        // Chromium turns Ctrl+wheel into page zoom, which rescales the whole
        // BTUI surface. Withhold only that modifier: plain wheel scrolling and
        // the map's own wheel handling still receive the event unchanged.
        event.modifiers &= ~btui::protocol::ModifierControl;
    }
    std::scoped_lock lock(g_windows_mutex);
    const auto found = g_windows.find(window_id);
    return found != g_windows.end() && found->second->registered &&
        found->second->surface.PushInput(event);
}

bool KeyboardCaptureActive(std::uint32_t* focused_window)
{
    if (g_local_game_input.load(std::memory_order_acquire)) return false;
    if (NativeInterfaceHidden()) return false;
    std::scoped_lock lock(g_windows_mutex);
    if (!g_registry || !g_registry->IsOpen()) return false;
    const std::uint32_t focused = g_registry->FocusedWindowId();
    if (focused_window != nullptr) *focused_window = focused;
    const auto target = g_windows.find(focused);
    return focused != 0U && target != g_windows.end() && target->second->registered &&
        target->second->surface.GetState().keyboard_capture;
}

struct HitResult
{
    std::uint32_t window_id{};
    POINT relative{};
    // Coordinates in the frame/display pixel space. This remains the basis
    // for hit testing and alpha sampling.
    POINT input_relative{};
    POINT display_relative{};
    SIZE display_size{};
    SIZE content_size{};
    // The corner hit areas in display pixels: the logical size scaled by the
    // ratio the page is currently displayed at.
    LONG corner_pixels{};
    bool has_resize_grip{};
    bool owns_its_scale{};
};

bool IsCloseButton(const HitResult& hit);
bool IsMoveButton(const HitResult& hit);
bool IsResizeGrip(const HitResult& hit);
bool IsNativeResizeGrip(const HitResult& hit);

// A passive, screen-sized surface: it spans the viewport, sits above every
// other BTUI window, and never takes the mouse. Tooltips live in one so they
// can extend past the edge of the small window they were hovered in.
//
// Recognised by key rather than by a flag in the surface header, because the
// header's remaining padding is scarce and the key is already published in the
// registry entry the bridge reads anyway.
bool IsOverlayKey(std::string_view key)
{
    return key.starts_with("overlay-");
}

bool IsOverlayWindow(const WindowRenderState& window)
{
    return IsOverlayKey(window.descriptor.key);
}

// Floating combat text is a positioned surface rather than a screen-sized
// overlay, but it must share the overlay's input behaviour: no visible glyph
// or transparent pixel may intercept a click intended for DAoC.
bool IsClickThroughWindow(const WindowRenderState& window)
{
    return IsOverlayWindow(window) || window.descriptor.key == "floatingui";
}

/**
 * A window whose size is described in its own settings rather than dragged.
 *
 * The effect grids are laid out by cell counts and a scale slider, and the
 * bridge's magnification multiplies into whatever those produce: at their
 * limits the two together ask for a view four times the area the settings alone
 * can reach, which is backing store that would be reserved on every surface and
 * never drawn into. The page already declines to draw a resize corner on these
 * windows, so the only way to reach the native one was to drag the bottom-right
 * of the last icon - a control with nothing to show it is there, fighting the
 * numbers the player set. They keep their own scale and are left at 1.
 *
 * The menu bars are the same case: their size comes from the item list, the
 * spacing and the scale slider, and the bar is sized exactly to its icons, so
 * the native grip sat on top of the last one.
 */
bool WindowOwnsItsScale(std::string_view key)
{
    return key == "positiveeffects" || key == "negativeeffects" ||
        key == "menu" || key == "btmenu";
}

/**
 * A window whose opaque part moves around inside a frame that never changes
 * size.
 *
 * Content bounds are normally established once and re-taken only when the frame
 * is cut to a new size, since for an ordinary page the two go together. The
 * effect grids are the exception: in game they are always their full extent,
 * however few icons are in them, so an effect landing or running out changes
 * what is drawn without changing the frame by a pixel. Held to that first scan,
 * their bounds describe an icon count that has since gone - which is what left a
 * centred grid centred on the number of effects the player entered the world
 * with. These frames are small and repaint at most a few times a second, so
 * rescanning one costs far less than the scroll frames the guard exists to
 * spare.
 *
 * The /quests tracker is the same: it is mostly transparent, loads its quests
 * after its first frame, and is often reopened at the size it already had. A
 * crop taken from that first frame - the header alone - cut the tracker down to
 * its header for good. Its page marks both corners now, which makes the scan
 * stop at the first pixel of each edge.
 */
bool WindowContentBoundsVary(std::string_view key)
{
    return key == "positiveeffects" || key == "negativeeffects" ||
        key == "questlog";
}

// Keep native hit-testing in sync with BTUIWindow's explicit
// showResizeHandle={false} windows. These surfaces have their own interaction
// model or are click-through, so their bottom-right pixels must remain regular
// page/game input rather than becoming an invisible native resize grip.
bool WindowHasResizeGrip(std::string_view key)
{
    return !key.starts_with("overlay-") && key != "ezcompass" &&
        key != "floatingui" && key != "floatinguipositioneditor" &&
        key != "window-settings" && key != "positiveeffects" &&
        key != "negativeeffects" && key != "menu" && key != "btmenu";
}

std::uint32_t DisplayWidth(const WindowRenderState& window)
{
    return window.display_width != 0U ? window.display_width : window.state.width;
}

std::uint32_t DisplayHeight(const WindowRenderState& window)
{
    return window.display_height != 0U ? window.display_height : window.state.height;
}

std::uint32_t LogicalWidth(const WindowRenderState& window)
{
    return window.display_base_width != 0U ? window.display_base_width
        : window.state.base_width != 0U ? window.state.base_width
        : window.base_width != 0U ? window.base_width : window.state.width;
}

std::uint32_t LogicalHeight(const WindowRenderState& window)
{
    return window.display_base_height != 0U ? window.display_base_height
        : window.state.base_height != 0U ? window.state.base_height
        : window.base_height != 0U ? window.base_height : window.state.height;
}

std::uint32_t VisibleDisplayWidth(const WindowRenderState& window)
{
    const std::uint32_t source_width = window.state.width;
    const std::uint32_t display_width = DisplayWidth(window);
    return window.content_width != 0U
        ? static_cast<std::uint32_t>(std::max<std::int64_t>(1,
            static_cast<std::int64_t>(window.content_width) * display_width /
                std::max<std::uint32_t>(1U, source_width)))
        : display_width;
}

std::uint32_t VisibleDisplayHeight(const WindowRenderState& window)
{
    const std::uint32_t source_height = window.state.height;
    const std::uint32_t display_height = DisplayHeight(window);
    return window.content_height != 0U
        ? static_cast<std::uint32_t>(std::max<std::int64_t>(1,
            static_cast<std::int64_t>(window.content_height) * display_height /
                std::max<std::uint32_t>(1U, source_height)))
        : display_height;
}

// How far into its own surface a window starts drawing, in the same drawn
// pixels the two sizes above are in. Zero for every window that draws from its
// top left corner, which is all of them until an effect grid is told to fill
// from the other end.
LONG VisibleDisplayOffsetX(const WindowRenderState& window)
{
    const std::uint32_t source_width = window.state.width;
    if (window.content_x == 0U || source_width == 0U) return 0;
    return static_cast<LONG>(static_cast<std::int64_t>(window.content_x) *
        DisplayWidth(window) / source_width);
}

LONG VisibleDisplayOffsetY(const WindowRenderState& window)
{
    const std::uint32_t source_height = window.state.height;
    if (window.content_y == 0U || source_height == 0U) return 0;
    return static_cast<LONG>(static_cast<std::int64_t>(window.content_y) *
        DisplayHeight(window) / source_height);
}

// How long a requested resize waits for CEF to paint at the new size before the
// new rectangle is used regardless.
//
// This is the backstop, not the mechanism: producing that frame is the host's
// job, and it re-issues the resize until one arrives. So this outlasts the
// host's own attempts - expiring first would put the stretch back for the few
// frames between the two, which is exactly what it exists to prevent - while
// still keeping a window whose frame never comes from being the wrong size for
// good.
constexpr ULONGLONG kDisplayResizeFrameWaitMs = 750U;

// A size the bridge itself chose - a corner drag, or a reset - which is shown
// at once. The player is holding the mouse, and the stretch until CEF repaints
// is the feedback they are dragging against.
void SetDisplaySizeNow(
    WindowRenderState& window,
    std::uint32_t width,
    std::uint32_t height)
{
    window.display_width = width;
    window.display_height = height;
    window.display_base_width = window.state.base_width != 0U
        ? window.state.base_width : window.base_width != 0U
            ? window.base_width : window.state.width;
    window.display_base_height = window.state.base_height != 0U
        ? window.state.base_height : window.base_height != 0U
            ? window.base_height : window.state.height;
    window.pending_display_width = 0U;
    window.pending_display_height = 0U;
}

/**
 * Ask for a display rectangle, to take effect when the picture does.
 *
 * The texture is whatever CEF painted last and it is stretched across whatever
 * rectangle the window is drawn at, so moving that rectangle the moment a
 * resize is requested stretches the *previous* frame into it. That is what
 * makes a window visibly warp for the few frames a resize takes - an effect
 * grid gaining an icon, an inventory changing layout - and what leaves it
 * warped for good if the frame it was waiting for never arrives. So the
 * rectangle lags until UpdateTexture has a frame that is no longer the size the
 * current one was cut for, with a deadline so a page that goes quiet cannot pin
 * the window to a stale rectangle.
 */
void RequestDisplaySize(
    WindowRenderState& window,
    std::uint32_t width,
    std::uint32_t height)
{
    if (width == 0U || height == 0U) return;
    if (window.display_width == width && window.display_height == height)
    {
        if (window.display_base_width == 0U || window.display_base_height == 0U)
        {
            window.display_base_width = LogicalWidth(window);
            window.display_base_height = LogicalHeight(window);
        }
        window.pending_display_width = 0U;
        window.pending_display_height = 0U;
        return;
    }
    // Nothing has been drawn yet, so there is no frame to stretch.
    if (window.display_width == 0U || window.display_height == 0U ||
        window.frame_sequence == 0U)
    {
        SetDisplaySizeNow(window, width, height);
        return;
    }
    if (window.pending_display_width != width ||
        window.pending_display_height != height)
    {
        window.pending_display_width = width;
        window.pending_display_height = height;
        window.pending_display_since = GetTickCount64();
        return;
    }
    if (GetTickCount64() - window.pending_display_since >= kDisplayResizeFrameWaitMs)
    {
        SetDisplaySizeNow(window, width, height);
    }
}

// Zero on either axis means the viewport is not knowable yet, which callers
// read as "leave the window where it is".
SIZE GameViewportSize()
{
    LONG game_width = static_cast<LONG>(g_overlay_width.load(std::memory_order_acquire));
    LONG game_height = static_cast<LONG>(g_overlay_height.load(std::memory_order_acquire));
    if (game_width > 0 && game_height > 0) return {game_width, game_height};
    if (g_game_window == nullptr) return {};
    RECT game_client{};
    if (!GetClientRect(g_game_window, &game_client)) return {};
    return {
        game_client.right - game_client.left,
        game_client.bottom - game_client.top,
    };
}

// `offset` is where the window's opaque part starts inside it, so what is held
// on screen is what the player can see rather than the surface around it. A
// window drawing against its right edge is therefore allowed to hang off the
// left of the screen by exactly the empty part it carries, which is what lets
// its icons reach the screen edge at all.
POINT ClampWindowPosition(
    POINT desired, POINT offset, std::uint32_t width, std::uint32_t height)
{
    const SIZE viewport = GameViewportSize();
    if (viewport.cx <= 0 || viewport.cy <= 0) return desired;
    const LONG min_x = -offset.x;
    const LONG min_y = -offset.y;
    const LONG max_x = std::max(min_x,
        viewport.cx - offset.x - static_cast<LONG>(width));
    const LONG max_y = std::max(min_y,
        viewport.cy - offset.y - static_cast<LONG>(height));
    return {
        std::clamp(desired.x, min_x, max_x),
        std::clamp(desired.y, min_y, max_y),
    };
}

/**
 * Hold an anchored window against the screen when the ground moves under it.
 *
 * On the axes it is anchored by an edge, the gap the window keeps from that edge
 * is taken from wherever the player last left it rather than configured, so an
 * anchored window still drags anywhere on screen and simply stops drifting:
 * while its visible size and the game's viewport are what they were, the gap is
 * re-taken every pass and derives back to the position it came from. It only
 * bites on the pass that finds one of them changed — an inventory switching
 * layout, an effect grid filling up, the game changing resolution — which is the
 * moment a bottom-right window would otherwise grow down and to the right, off
 * the screen. Choosing such an anchor therefore never moves the window.
 *
 * The horizontal centre is the exception, because there is no gap to keep: a
 * centred window is centred, so it is put there as soon as the anchor is chosen
 * and returns there after any drag. Its vertical position is still the
 * player's, kept the way a top anchor keeps it.
 *
 * Nothing is persisted for any of this beyond the position file every window
 * already has, since the gaps are measured back out of that position on load.
 *
 * Returns whether the window's desired position was changed.
 */
bool ApplyWindowAnchor(
    WindowRenderState& window,
    POINT visible_offset,
    std::uint32_t visible_width,
    std::uint32_t visible_height,
    SIZE viewport,
    bool dragging)
{
    using btui::protocol::WindowAnchor;

    const WindowAnchor anchor = window.state.window_anchor;
    if (anchor == WindowAnchor::None || viewport.cx <= 0 || viewport.cy <= 0)
    {
        window.observed_anchor = anchor;
        return false;
    }

    const bool to_right = btui::protocol::AnchorsToRight(anchor);
    const bool to_bottom = btui::protocol::AnchorsToBottom(anchor);
    const bool centred_x = btui::protocol::CentersHorizontally(anchor);
    // The gaps are between the screen and what the window draws, so they are
    // measured from the opaque part rather than from the surface's own corner.
    // An effect grid drawing against its right edge otherwise keeps a gap to a
    // transparent edge nobody can see.
    const LONG content_x = window.desired_x + visible_offset.x;
    const LONG content_y = window.desired_y + visible_offset.y;
    const auto measure = [&] {
        window.anchor_offset_x = to_right
            ? viewport.cx - (content_x + static_cast<LONG>(visible_width))
            : content_x;
        window.anchor_offset_y = to_bottom
            ? viewport.cy - (content_y + static_cast<LONG>(visible_height))
            : content_y;
        window.anchored_width = visible_width;
        window.anchored_height = visible_height;
        window.anchored_content_x = visible_offset.x;
        window.anchored_content_y = visible_offset.y;
        window.anchored_viewport_width = viewport.cx;
        window.anchored_viewport_height = viewport.cy;
        window.observed_anchor = anchor;
    };

    // The player is holding the window. Follow the pointer and take the gaps
    // from wherever it is let go; a centred window snaps back on the pass after
    // the drag ends rather than fighting the mouse for every frame of it.
    if (dragging)
    {
        measure();
        return false;
    }

    // Either the anchor was only just chosen, or nothing has moved under the
    // window since the gaps were measured. Both mean measuring again — which for
    // every anchor but the centre derives straight back to where it already is.
    const bool settled = window.observed_anchor == anchor &&
        window.anchored_width == visible_width &&
        window.anchored_height == visible_height &&
        window.anchored_content_x == visible_offset.x &&
        window.anchored_content_y == visible_offset.y &&
        window.anchored_viewport_width == viewport.cx &&
        window.anchored_viewport_height == viewport.cy;
    if (settled || window.observed_anchor != anchor)
    {
        measure();
        if (!centred_x) return false;
    }

    const LONG x = (centred_x
        ? (viewport.cx - static_cast<LONG>(visible_width)) / 2
        : to_right
            ? viewport.cx - static_cast<LONG>(visible_width) - window.anchor_offset_x
            : window.anchor_offset_x) - visible_offset.x;
    const LONG y = (to_bottom
        ? viewport.cy - static_cast<LONG>(visible_height) - window.anchor_offset_y
        : window.anchor_offset_y) - visible_offset.y;
    window.anchored_width = visible_width;
    window.anchored_height = visible_height;
    window.anchored_content_x = visible_offset.x;
    window.anchored_content_y = visible_offset.y;
    window.anchored_viewport_width = viewport.cx;
    window.anchored_viewport_height = viewport.cy;
    const bool moved = x != window.desired_x || y != window.desired_y;
    window.desired_x = x;
    window.desired_y = y;
    return moved;
}

LONG ScaleCoordinate(LONG coordinate, std::uint32_t source, std::uint32_t destination)
{
    if (source == 0U || destination == 0U) return coordinate;
    return static_cast<LONG>(static_cast<std::int64_t>(coordinate) * source / destination);
}

bool RunningUnderWine()
{
    static const bool running_under_wine = []
    {
        const HMODULE ntdll = GetModuleHandleW(L"ntdll.dll");
        return ntdll != nullptr &&
            GetProcAddress(ntdll, "wine_get_version") != nullptr;
    }();
    return running_under_wine;
}

POINT NormalizeGameClientPoint(POINT client)
{
    // The bridge's quads and the positions in shared memory are D3D pixels.
    // Under Wine, especially with a scaled X11/Wayland desktop, the Win32
    // client coordinates in WM_MOUSE* can instead use the DPI-virtualized
    // client size. Normalize that input space to the actual backbuffer space;
    // native Windows keeps its existing one-to-one path.
    if (!RunningUnderWine() || g_game_window == nullptr) return client;

    const SIZE viewport = GameViewportSize();
    if (viewport.cx <= 0 || viewport.cy <= 0) return client;

    RECT client_rect{};
    if (!GetClientRect(g_game_window, &client_rect)) return client;
    const LONG client_width = client_rect.right - client_rect.left;
    const LONG client_height = client_rect.bottom - client_rect.top;
    if (client_width <= 0 || client_height <= 0 ||
        (client_width == viewport.cx && client_height == viewport.cy))
    {
        return client;
    }

    if (!g_logged_wine_input_scale.exchange(true, std::memory_order_acq_rel))
    {
        std::wostringstream message;
        message << L"Wine mouse coordinates normalized from client "
                << client_width << L"x" << client_height << L" to D3D viewport "
                << viewport.cx << L"x" << viewport.cy << L".";
        DebugMessage(message.str().c_str());
    }
    return {
        ScaleCoordinate(client.x, static_cast<std::uint32_t>(viewport.cx),
            static_cast<std::uint32_t>(client_width)),
        ScaleCoordinate(client.y, static_cast<std::uint32_t>(viewport.cy),
            static_cast<std::uint32_t>(client_height)),
    };
}

HitResult MakeHitResult(const WindowRenderState& window, POINT display_relative)
{
    const std::uint32_t display_width = DisplayWidth(window);
    const std::uint32_t display_height = DisplayHeight(window);
    const std::uint32_t source_width = window.state.width;
    const std::uint32_t source_height = window.state.height;
    // The Linux host is native while this bridge runs under Wine. CEF mouse
    // events on that path are in view/DIP coordinates, not in the physical
    // pixels used by the D3D quad. Derive those coordinates from the logical
    // base size so they remain correct while an old frame is stretched during
    // a resize. Native Windows keeps the existing physical-pixel contract.
    const std::uint32_t logical_width = LogicalWidth(window) != 0U
        ? LogicalWidth(window) : source_width;
    const std::uint32_t logical_height = LogicalHeight(window) != 0U
        ? LogicalHeight(window) : source_height;
    const std::uint32_t content_width = window.content_width != 0U
        ? window.content_width : source_width;
    const std::uint32_t content_height = window.content_height != 0U
        ? window.content_height : source_height;
    return HitResult{
        window.descriptor.window_id,
        {
            ScaleCoordinate(display_relative.x, source_width, display_width),
            ScaleCoordinate(display_relative.y, source_height, display_height),
        },
        {
            RunningUnderWine()
                ? ScaleCoordinate(display_relative.x, logical_width, display_width)
                : ScaleCoordinate(display_relative.x, source_width, display_width),
            RunningUnderWine()
                ? ScaleCoordinate(display_relative.y, logical_height, display_height)
                : ScaleCoordinate(display_relative.y, source_height, display_height),
        },
        display_relative,
        {static_cast<LONG>(display_width), static_cast<LONG>(display_height)},
        {
            ScaleCoordinate(static_cast<LONG>(content_width), display_width, source_width),
            ScaleCoordinate(static_cast<LONG>(content_height), display_height, source_height),
        },
        ScaleCoordinate(kCornerHitAreaPixels, display_width, logical_width),
        WindowHasResizeGrip(window.descriptor.key),
        WindowOwnsItsScale(window.descriptor.key),
    };
}

std::optional<HitResult> RelativePoint(std::uint32_t window_id, POINT client)
{
    std::scoped_lock lock(g_windows_mutex);
    const auto found = g_windows.find(window_id);
    if (found == g_windows.end() || !found->second->registered) return std::nullopt;
    found->second->state = found->second->surface.GetState();
    return MakeHitResult(*found->second, {
        client.x - found->second->state.x,
        client.y - found->second->state.y});
}

// game1127's Toggle Interface key ("TemporaryHide" in the character ini)
// writes its flag to the UI manager [0x104c2bc] + 0x252d and to every native
// window's adapter (0x4cf569); 0x480913 is the game's own getter. BTUI follows
// it: nothing is drawn, hit, or given the keyboard while it is set.
bool CheckedPrologue(std::uintptr_t va, std::initializer_list<std::uint8_t> expected);

bool ReadNativeInterfaceHidden()
{
    __try
    {
        const std::uintptr_t slot = GameAddress(0x0104c2bcU);
        if (slot == 0U) return false;
        const auto* ui = *reinterpret_cast<const std::uint8_t* const*>(slot);
        return ui != nullptr && ui[0x252d] != 0U;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return false;
    }
}

bool NativeInterfaceHidden()
{
    // mov eax,[0x104c2bc]; test eax,eax; jnz; xor al,al; ret; mov al,[eax+0x252d]
    static const bool supported = CheckedPrologue(0x00480913U,
        {0xa1, 0xbc, 0xc2, 0x04, 0x01, 0x85, 0xc0, 0x75, 0x03, 0x32, 0xc0, 0xc3,
            0x8a, 0x80, 0x2d, 0x25, 0x00, 0x00});
    return supported && ReadNativeInterfaceHidden();
}

std::optional<HitResult> HitTest(POINT client)
{
    if (NativeInterfaceHidden()) return std::nullopt;
    std::scoped_lock lock(g_windows_mutex);
    std::array<WindowRenderState*, btui::protocol::kMaxWindows> ordered{};
    std::size_t ordered_count = 0;
    for (auto& [_, window] : g_windows)
    {
        // An overlay draws over everything and answers for nothing: the mouse
        // passes through its opaque pixels to the window underneath, so a
        // tooltip lying across the item that summoned it cannot swallow the
        // click that dismisses it.
        if (window->registered && !IsClickThroughWindow(*window))
        {
            if (ordered_count == ordered.size()) return std::nullopt;
            ordered[ordered_count++] = window.get();
        }
    }
    std::sort(ordered.begin(), ordered.begin() + ordered_count, [](const auto* left, const auto* right)
    {
        if (left->descriptor.z_order != right->descriptor.z_order)
        {
            return left->descriptor.z_order > right->descriptor.z_order;
        }
        return left->descriptor.window_id > right->descriptor.window_id;
    });

    for (std::size_t i = 0; i < ordered_count; ++i)
    {
        WindowRenderState* window = ordered[i];
        window->state = window->surface.GetState();
        const LONG x = client.x - window->state.x;
        const LONG y = client.y - window->state.y;
        const std::uint32_t display_width = DisplayWidth(*window);
        const std::uint32_t display_height = DisplayHeight(*window);
        if (!window->state.visible || x < 0 || y < 0 ||
            x >= static_cast<LONG>(display_width) ||
            y >= static_cast<LONG>(display_height))
        {
            continue;
        }

        const HitResult hit = MakeHitResult(*window, {x, y});
        // Once a frame exists, transparent pixels pass through to the next
        // BTUI window (or DAoC). Before the first upload, use the rectangle so
        // a freshly opened window does not leak its first click. A configured
        // resize grip is the one intentional exception: its DOM hit area is
        // transparent, so let the native resize path claim the corner before
        // the page's fallback handler can reset a native-only scale change.
        btui::FrameView frame{};
        const bool has_frame = window->surface.AcquireLatest(frame);
        const bool is_resize_grip = IsNativeResizeGrip(hit);
        if (has_frame && hit.relative.x >= 0 && hit.relative.y >= 0 &&
            static_cast<std::uint32_t>(hit.relative.x) < frame.width &&
            static_cast<std::uint32_t>(hit.relative.y) < frame.height)
        {
            const std::size_t alpha = static_cast<std::size_t>(hit.relative.y) *
                frame.stride +
                static_cast<std::size_t>(hit.relative.x) * 4U + 3U;
            const bool masked_out = btui::UsesEdgeHitMask(window->descriptor.key) &&
                !btui::EdgeHitMaskAllows(frame.pixels, frame.stride, frame.width,
                    frame.height, static_cast<std::uint32_t>(hit.relative.x),
                    static_cast<std::uint32_t>(hit.relative.y));
            if ((frame.pixels[alpha] < 8U || masked_out) && !is_resize_grip)
            {
                window->surface.ReleaseLatest(frame);
                continue;
            }
        }
        if (has_frame) window->surface.ReleaseLatest(frame);
        return hit;
    }
    return std::nullopt;
}

bool BeginWindowDrag(std::uint32_t window_id, POINT client)
{
    std::scoped_lock lock(g_windows_mutex);
    const auto found = g_windows.find(window_id);
    if (found == g_windows.end() || !found->second->registered) return false;

    found->second->state = found->second->surface.GetState();
    g_window_drag = WindowDragState{
        window_id,
        client,
        {found->second->state.x, found->second->state.y}};
    return true;
}

bool UpdateWindowDrag(POINT client)
{
    if (!g_window_drag) return false;

    std::scoped_lock lock(g_windows_mutex);
    const auto found = g_windows.find(g_window_drag->window_id);
    if (found == g_windows.end() || !found->second->registered)
    {
        g_window_drag.reset();
        return false;
    }

    const LONG desired_x = g_window_drag->window_origin.x +
        (client.x - g_window_drag->pointer_origin.x);
    const LONG desired_y = g_window_drag->window_origin.y +
        (client.y - g_window_drag->pointer_origin.y);
    const POINT position = ClampWindowPosition(
        {desired_x, desired_y},
        {VisibleDisplayOffsetX(*found->second),
            VisibleDisplayOffsetY(*found->second)},
        VisibleDisplayWidth(*found->second),
        VisibleDisplayHeight(*found->second));
    found->second->surface.SetPosition(position.x, position.y);
    found->second->state.x = position.x;
    found->second->state.y = position.y;
    // Follow the pointer here too, or the render pass puts the window straight
    // back where it was chosen last and the drag never gets anywhere.
    found->second->desired_x = position.x;
    found->second->desired_y = position.y;
    return true;
}

void EndWindowDrag()
{
    if (g_window_drag)
    {
        std::scoped_lock lock(g_windows_mutex);
        const auto found = g_windows.find(g_window_drag->window_id);
        if (found != g_windows.end() && found->second->registered)
        {
            found->second->state = found->second->surface.GetState();
            // Where the drag left it is what the player chose, clamp and all.
            found->second->desired_x = found->second->state.x;
            found->second->desired_y = found->second->state.y;
            SaveWindowPosition(*found->second);
        }
    }
    g_window_drag.reset();
}

bool IsResizeGrip(const HitResult& hit)
{
    // BTUIWindow positions its transparent grip against the outer surface.
    // The last opaque pixel is not necessarily the outer surface edge, so
    // use the display bounds for the shared resize hit area.
    return hit.display_relative.x >= hit.display_size.cx - hit.corner_pixels &&
        hit.display_relative.x < hit.display_size.cx &&
        hit.display_relative.y >= hit.display_size.cy - hit.corner_pixels &&
        hit.display_relative.y < hit.display_size.cy;
}

// Whether this corner is a resize control at all. It is not on a window that is
// sized from its own settings, where the corner is simply part of the page.
bool HasResizeGrip(const HitResult& hit)
{
    return hit.has_resize_grip && !hit.owns_its_scale && IsResizeGrip(hit);
}

bool IsNativeResizeGrip(const HitResult& hit)
{
    // Every in-game surface uses the native preview. This keeps the CEF frame
    // stable while the quad follows the pointer and avoids rebuilding the
    // React tree for every intermediate size.
    return HasResizeGrip(hit);
}

std::uint32_t WindowDragRequestSequence(std::uint32_t window_id)
{
    std::scoped_lock lock(g_windows_mutex);
    const auto found = g_windows.find(window_id);
    if (found == g_windows.end() || !found->second->registered) return 0U;
    return found->second->surface.GetState().window_drag_request_sequence;
}

bool BeginRequestedWindowDrag(std::uint32_t window_id)
{
    if (!g_pointer_press || g_pointer_press->window_id != window_id) return false;
    const std::uint32_t sequence = WindowDragRequestSequence(window_id);
    if (sequence == g_pointer_press->drag_request_sequence) return false;
    g_pointer_press->drag_request_sequence = sequence;
    return BeginWindowDrag(window_id, g_pointer_press->pointer_origin);
}

bool IsCloseButton(const HitResult& hit)
{
    return hit.display_relative.x >= hit.content_size.cx - hit.corner_pixels &&
        hit.display_relative.x < hit.content_size.cx &&
        hit.display_relative.y >= 0 && hit.display_relative.y < hit.corner_pixels;
}

bool IsMoveButton(const HitResult& hit)
{
    return hit.display_relative.x >= 0 && hit.display_relative.x < hit.corner_pixels &&
        hit.display_relative.y >= 0 && hit.display_relative.y < hit.corner_pixels;
}

bool BeginWindowResize(std::uint32_t window_id, POINT client)
{
    std::scoped_lock lock(g_windows_mutex);
    const auto found = g_windows.find(window_id);
    if (found == g_windows.end() || !found->second->registered) return false;

    WindowRenderState& window = *found->second;
    window.state = window.surface.GetState();
    if (window.base_width == 0U || window.base_height == 0U) return false;
    if (window.display_width == 0U) window.display_width = window.base_width;
    if (window.display_height == 0U) window.display_height = window.base_height;
    g_window_resize = WindowResizeState{
        window_id,
        client,
        window.display_width,
        window.base_width,
        window.base_height,
    };
    return true;
}

bool UpdateWindowResize(POINT client)
{
    if (!g_window_resize) return false;

    SetBtuiCursor(IDC_SIZENWSE);

    std::scoped_lock lock(g_windows_mutex);
    const auto found = g_windows.find(g_window_resize->window_id);
    if (found == g_windows.end() || !found->second->registered)
    {
        g_window_resize.reset();
        return false;
    }

    const LONG delta_x = client.x - g_window_resize->pointer_origin.x;
    const LONG delta_y = client.y - g_window_resize->pointer_origin.y;
    // A corner drag is uniform, so one axis drives the scale. Do not choose
    // that axis afresh on every mouse message: near a diagonal, tiny input
    // differences would alternate between X and Y and make the corner visibly
    // jiggle backwards and forwards. The first meaningful movement establishes
    // the user's intended axis for the whole gesture.
    if (!g_window_resize->resize_axis_selected &&
        (delta_x != 0 || delta_y != 0))
    {
        g_window_resize->resize_axis_selected = true;
        g_window_resize->use_vertical_resize_axis =
            std::abs(delta_y) > std::abs(delta_x);
    }
    const LONG delta = g_window_resize->use_vertical_resize_axis ? delta_y : delta_x;
    const float initial_scale = static_cast<float>(g_window_resize->display_width) /
        static_cast<float>(g_window_resize->source_width);
    const float scale = std::clamp(
        initial_scale + static_cast<float>(delta) /
            static_cast<float>(g_window_resize->source_width),
        kMinimumWindowScale,
        kMaximumWindowScale);
    const std::uint32_t display_width = static_cast<std::uint32_t>(
        std::max(1.0f, std::round(g_window_resize->source_width * scale)));
    const std::uint32_t display_height = static_cast<std::uint32_t>(
        std::max(1.0f, std::round(g_window_resize->source_height * scale)));
    SetDisplaySizeNow(
        *found->second,
        display_width,
        display_height);
    // Keep the CEF backing view fixed while the button is held. Re-rasterizing
    // the page asynchronously for every intermediate size makes the content
    // jump between old and new frames, even though the native quad itself is
    // moving smoothly. EndWindowResize publishes the final size once the
    // preview is complete.
    return true;
}

void EndWindowResize()
{
    if (g_window_resize)
    {
        std::scoped_lock lock(g_windows_mutex);
        const auto found = g_windows.find(g_window_resize->window_id);
        if (found != g_windows.end() && found->second->registered)
        {
            found->second->state = found->second->surface.GetState();
            if (found->second->state.requested_view_width !=
                    found->second->display_width ||
                found->second->state.requested_view_height !=
                    found->second->display_height)
            {
                // Never leave the final few pixels waiting for the next
                // throttled mouse event. The visual size was already updated
                // synchronously during the drag; this makes the CEF backing
                // view converge to that exact size as soon as the button is
                // released.
                found->second->surface.RequestViewSize(
                    found->second->display_width,
                    found->second->display_height);
            }
            SaveWindowScale(*found->second);
        }
    }
    g_window_resize.reset();
}

bool WindowGestureActive()
{
    return g_window_drag.has_value() || g_window_resize.has_value();
}

void CancelWindowGesture(HWND window)
{
    EndWindowDrag();
    EndWindowResize();
    g_pointer_press.reset();
    g_pointer_window.store(0U, std::memory_order_release);
    if (GetCapture() == window) ReleaseCapture();
}

bool ResetWindowSize(std::uint32_t window_id)
{
    std::scoped_lock lock(g_windows_mutex);
    const auto found = g_windows.find(window_id);
    if (found == g_windows.end() || !found->second->registered) return false;
    SetDisplaySizeNow(
        *found->second, found->second->base_width, found->second->base_height);
    found->second->surface.RequestViewSize(
        found->second->display_width,
        found->second->display_height);
    SaveWindowScale(*found->second);
    return true;
}

void SetFocusedWindow(std::uint32_t window_id)
{
    const std::uint32_t modifiers = CurrentModifiers();
    std::scoped_lock lock(g_windows_mutex);
    if (!g_registry || !g_registry->IsOpen()) return;
    const std::uint32_t previous = g_registry->FocusedWindowId();
    if (previous == window_id)
    {
        if (window_id != 0U)
        {
            g_registry->RaiseWindow(window_id);
            const auto target = g_windows.find(window_id);
            if (target != g_windows.end())
            {
                std::uint32_t top = 0;
                for (const auto& [_, window] : g_windows)
                {
                    top = std::max(top, window->descriptor.z_order);
                }
                target->second->descriptor.z_order = top + 1U;
                btui::protocol::InputEvent focus{};
                focus.type = btui::protocol::InputEventType::Focus;
                focus.modifiers = modifiers;
                focus.focused = 1;
                target->second->surface.PushInput(focus);
            }
            g_local_game_input.store(false, std::memory_order_release);
        }
        return;
    }

    btui::protocol::InputEvent focus{};
    focus.type = btui::protocol::InputEventType::Focus;
    focus.modifiers = modifiers;
    if (previous != 0U)
    {
        const auto old = g_windows.find(previous);
        if (old != g_windows.end())
        {
            focus.focused = 0;
            old->second->surface.PushInput(focus);
        }
    }

    g_registry->SetFocusedWindow(window_id);
    if (window_id != 0U)
    {
        g_registry->RaiseWindow(window_id);
        const auto next = g_windows.find(window_id);
        if (next != g_windows.end())
        {
            std::uint32_t top = 0;
            for (const auto& [_, window] : g_windows)
            {
                top = std::max(top, window->descriptor.z_order);
            }
            next->second->descriptor.z_order = top + 1U;
            focus.focused = 1;
            next->second->surface.PushInput(focus);
        }
        g_local_game_input.store(false, std::memory_order_release);
    }
    else
    {
        g_local_game_input.store(true, std::memory_order_release);
    }
}

btui::protocol::MouseButton ButtonForMessage(UINT message)
{
    switch (message)
    {
    case WM_LBUTTONDOWN:
    case WM_LBUTTONUP:
    case WM_LBUTTONDBLCLK:
        return btui::protocol::MouseButton::Left;
    case WM_MBUTTONDOWN:
    case WM_MBUTTONUP:
    case WM_MBUTTONDBLCLK:
        return btui::protocol::MouseButton::Middle;
    case WM_RBUTTONDOWN:
    case WM_RBUTTONUP:
    case WM_RBUTTONDBLCLK:
        return btui::protocol::MouseButton::Right;
    default:
        return btui::protocol::MouseButton::None;
    }
}

// ---- The game's item cursor, driven from BTUI item wells -----------------
// A BTUI page asks through the chat-link insert channel (the only page-to-bridge
// request the installed CEF host forwards) with a reserved text that is never a
// chat link: "[btui:cursor <server slot>]" picks that item up on the game's own
// cursor, as clicking it in the native inventory does; "[btui:cursor -1]" puts
// it down again; "[btui:drop <server slot>]" places the item the game's cursor
// holds into that slot, as clicking a native slot does.
//
// game1127: the UI manager [0x104c2bc] keeps the cursor icon object at +0x168
// (+0x80 kind, +0x84 slot, +0x88 flag, +0x34 shown, +0x4 icon). 0x4c3bad(ui,
// kind, slot, flag, x, y), stdcall, is what the inventory's own press calls
// (0x4c47ec, around 0x4c4ebd): kind 9 with flag 1, after writing {9, slot, 1} to
// the inventory selection [[ui+0x104]+0x14], for a slot whose record holds an
// icon (>= 0): [ui+0x104] + slot * 0xfc + 0x4cc64 (slots 0-9), + 0x4c970
// (10-39), + 0x4bda0 (40+). Slots are the inventory window's (weapons 0-3 =
// server 10-13, worn 10-27 = server 21-38, backpack 40-79 = itself); the
// release handler 0x40818f moves a held kind 9 item (source type 5 by
// 0x47f6a8) to the slot released over.
constexpr std::uintptr_t kUiManagerVa = 0x0104c2bcU;
constexpr std::uintptr_t kPutOnCursorVa = 0x004c3badU;
constexpr int kCursorKindInventory = 9;

int* NativeInventoryRecord(std::uint8_t* inventory, int slot)
{
    const std::size_t base = slot < 10 ? 0x4cc64U : slot < 40 ? 0x4c970U : 0x4bda0U;
    return reinterpret_cast<int*>(inventory + base + static_cast<std::size_t>(slot) * 0xfc);
}
using PutOnCursorFn = void(__stdcall*)(void* ui, int kind, int slot, int flag, int x, int y);
// The cursor is an icon widget (vtable 0x946b24): +0x4 is its icon (-1 none), +0x35 asks for a redraw
// (0x4b8d98). The inventory's own pick-up leaves the icon to its icon grid, so an item picked up from
// anywhere else shows "?" unless given its icon, as widget swaps do (0x4d6e55 copies +0x4):
// objects table 0x106a7f0 + model * 0xc4, short[1].
constexpr std::uintptr_t kObjectsTableVa = 0x0106a7f0U;

int CursorSlotForServerSlot(int server_slot)
{
    if (server_slot >= 10 && server_slot <= 13) return server_slot - 10;
    if (server_slot >= 21 && server_slot <= 38) return server_slot - 11;
    if (server_slot >= 40 && server_slot <= 79) return server_slot;
    return -1;
}

int ServerSlotForCursorSlot(int cursor_slot)
{
    if (cursor_slot >= 0 && cursor_slot <= 3) return cursor_slot + 10;
    if (cursor_slot >= 10 && cursor_slot <= 27) return cursor_slot + 11;
    if (cursor_slot >= 40 && cursor_slot <= 79) return cursor_slot;
    return -1;
}

bool CheckedPrologue(std::uintptr_t va, std::initializer_list<std::uint8_t> bytes)
{
    const auto* code = reinterpret_cast<const std::uint8_t*>(GameAddress(va));
    if (code == nullptr) return false;
    std::size_t i = 0;
    for (std::uint8_t b : bytes) if (code[i++] != b) return false;
    return true;
}

// The function this calls, as this client build has it (push ebp; mov ebp,esp; fld [...]); another
// build leaves the cursor alone.
bool NativeCursorSupported()
{
    static const bool supported =
        CheckedPrologue(kPutOnCursorVa, {0x55, 0x8b, 0xec, 0xd9, 0x05});
    return supported;
}

bool PutItemOnNativeCursor(HWND window, int server_slot, int model)
{
    if (!NativeCursorSupported()) return false;
    __try
    {
        auto* ui = *reinterpret_cast<std::uint8_t**>(GameAddress(kUiManagerVa));
        if (!ui) return false;
        auto* cursor = *reinterpret_cast<std::uint8_t**>(ui + 0x168);
        auto* inventory = *reinterpret_cast<std::uint8_t**>(ui + 0x104);
        if (!cursor || !inventory) return false;
        POINT point{};
        GetCursorPos(&point);
        ScreenToClient(window, &point);
        point = NormalizeGameClientPoint(point);
        const auto put = reinterpret_cast<PutOnCursorFn>(GameAddress(kPutOnCursorVa));
        if (server_slot < 0)
        {
            if (*reinterpret_cast<int*>(cursor + 0x80) == kCursorKindInventory)
                put(ui, kCursorKindInventory, -1, 0, point.x, point.y);
            return true;
        }
        const int slot = CursorSlotForServerSlot(server_slot);
        if (slot < 0) return false;
        // The inventory's own record of the slot: its icon, or -1 when empty.
        const int icon = *NativeInventoryRecord(inventory, slot);
        if (icon < 0) return false;
        // Something already on the game's cursor stays there, as with a native press.
        if (*reinterpret_cast<int*>(cursor + 0x88) != 0 && *reinterpret_cast<std::uint8_t*>(cursor + 0x34) != 0)
            return false;
        // Only the cursor: the inventory selection [[ui+0x104]+0x14] is the click the game acts on next
        // (0x40818f), and with an item held it reads as "put it here" - set to this slot it puts it straight back.
        put(ui, kCursorKindInventory, slot, 1, point.x, point.y);
        // The press draws the icon from the inventory's icon grid; picked up from here it is given directly.
        int shown_icon = icon;
        if (shown_icon == 0 && model > 0 && model < 0x2000)
            shown_icon = *reinterpret_cast<const std::int16_t*>(
                GameAddress(kObjectsTableVa) + static_cast<std::uintptr_t>(model) * 0xc4 + 2);
        if (*reinterpret_cast<int*>(cursor + 0x4) != shown_icon && shown_icon > 0)
        {
            *reinterpret_cast<int*>(cursor + 0x4) = shown_icon;
            *reinterpret_cast<std::uint8_t*>(cursor + 0x35) = 1;
        }
        return true;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return false;
    }
}

bool DropNativeCursorItem(HWND window, int server_slot)
{
    if (!NativeCursorSupported()) return false;
    __try
    {
        auto* ui = *reinterpret_cast<std::uint8_t**>(GameAddress(kUiManagerVa));
        if (!ui) return false;
        auto* cursor = *reinterpret_cast<std::uint8_t**>(ui + 0x168);
        if (!cursor || *reinterpret_cast<std::uint8_t*>(cursor + 0x34) == 0) return false;
        if (*reinterpret_cast<int*>(cursor + 0x80) != kCursorKindInventory) return false;
        const int from = ServerSlotForCursorSlot(*reinterpret_cast<int*>(cursor + 0x84));
        if (from < 0) return false;
        // A slot the game's inventory has: hand the game the same click a native press makes there - the
        // selection {9, slot, 1} - and its own handler (0x40818f) moves or swaps the item and clears the cursor.
        const int target = CursorSlotForServerSlot(server_slot);
        auto* inventory = *reinterpret_cast<std::uint8_t**>(ui + 0x104);
        int* selection = inventory ? *reinterpret_cast<int**>(inventory + 0x14) : nullptr;
        if (target >= 0 && selection != nullptr)
        {
            selection[0] = kCursorKindInventory;
            selection[1] = target;
            selection[2] = 1;
            return true;
        }
        // Elsewhere (vault pages, saddlebags) the game has no slot to click. Never send PlayerMoveItem there:
        // the server reads any target above 1000 as "give to object (target - 1000)", so account vault slots
        // (2500+) handed the item to whatever NPC had that id, and personal vault slots skipped the vault keeper
        // check. Just put the item back down; the page moves it through the server API, which checks the keeper.
        POINT point{};
        GetCursorPos(&point);
        ScreenToClient(window, &point);
        point = NormalizeGameClientPoint(point);
        reinterpret_cast<PutOnCursorFn>(GameAddress(kPutOnCursorVa))(
            ui, kCursorKindInventory, -1, 0, point.x, point.y);
        return false;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return false;
    }
}

bool NativeCursorHoldsInventoryItem()
{
    __try
    {
        auto* ui = *reinterpret_cast<std::uint8_t**>(GameAddress(kUiManagerVa));
        auto* cursor = ui ? *reinterpret_cast<std::uint8_t**>(ui + 0x168) : nullptr;
        return cursor && *reinterpret_cast<std::uint8_t*>(cursor + 0x34) != 0 &&
            *reinterpret_cast<int*>(cursor + 0x80) == kCursorKindInventory &&
            *reinterpret_cast<int*>(cursor + 0x84) >= 0;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return false;
    }
}

// "[btui:click 45 <model>]": a click on a BTUI item well, answered as the native inventory answers one -
// the item the game's cursor holds is put into that slot, or else the slot's item is picked up.
// "[btui:cursor 45]" / "[btui:drop 45]": the two halves on their own. Never typed into chat.
bool HandleNativeCursorRequest(HWND window, const std::string& text)
{
    int slot = 0;
    int model = 0;
    char trailing = 0;
    if (std::sscanf(text.c_str(), "[btui:click %d %d%c", &slot, &model, &trailing) == 3 && trailing == ']')
    {
        const bool holding = NativeCursorHoldsInventoryItem();
        const bool done = holding ? DropNativeCursorItem(window, slot) : PutItemOnNativeCursor(window, slot, model);
        std::wstringstream message;
        message << L"BTUI click slot=" << slot << (holding ? L" drop" : L" pick-up") << L" applied=" << (done ? 1 : 0);
        DebugMessage(message.str().c_str());
        return true;
    }
    if (std::sscanf(text.c_str(), "[btui:cursor %d %d%c", &slot, &model, &trailing) == 3 && trailing == ']')
    {
        const bool done = PutItemOnNativeCursor(window, slot, model);
        std::wstringstream message;
        message << L"BTUI cursor request slot=" << slot << L" model=" << model << L" applied=" << (done ? 1 : 0);
        DebugMessage(message.str().c_str());
        return true;
    }
    if (std::sscanf(text.c_str(), "[btui:cursor %d%c", &slot, &trailing) == 2 && trailing == ']')
    {
        const bool done = PutItemOnNativeCursor(window, slot, 0);
        std::wstringstream message;
        message << L"BTUI cursor request slot=" << slot << L" applied=" << (done ? 1 : 0);
        DebugMessage(message.str().c_str());
        return true;
    }
    if (std::sscanf(text.c_str(), "[btui:drop %d%c", &slot, &trailing) == 2 && trailing == ']')
    {
        const bool done = DropNativeCursorItem(window, slot);
        std::wstringstream message;
        message << L"BTUI drop request slot=" << slot << L" applied=" << (done ? 1 : 0);
        DebugMessage(message.str().c_str());
        return true;
    }
    return text.rfind("[btui:", 0) == 0; // a reserved request this bridge does not know: never chat
}

bool TryLinkNativeInventoryItem(HWND window, POINT point);
bool TryOpenNativeChatLink(bool forward);

bool NativeUiWindowAt(POINT point);
std::optional<HitResult> PointerHitTest(POINT client);
SHORT RealAsyncKeyState(int key);

LRESULT CALLBACK GameWindowProc(HWND window, UINT message, WPARAM w_param, LPARAM l_param)
{
    static bool item_link_click = false;
    if ((message == WM_CHAR && (w_param == L'\r' || w_param == 27)) || message == WM_KILLFOCUS)
        ++g_chat_link_request;
    if (message == kChatLinkInsertMessage)
    {
        std::deque<std::string> requests;
        {
            std::scoped_lock lock(g_chat_link_mutex);
            requests.swap(g_btui_requests);
        }
        for (const auto& request : requests) HandleNativeCursorRequest(window, request);
        std::string text;
        bool open_draft{};
        std::uint32_t request{};
        {
            std::scoped_lock lock(g_chat_link_mutex);
            text.swap(g_chat_link_insert);
            open_draft = g_chat_link_open_draft;
            request = g_chat_link_insert_request;
        }
        if (HandleNativeCursorRequest(window, text)) return 0;
        if (request != 0 && request != g_chat_link_request.load()) return 0;
        if (text.empty() || !g_original_window_proc || !GameIsForeground()) return 0;
        if (!NativeChatInputIsOpen() && !open_draft) return 0;
        if (g_registry) g_registry->SetFocusedWindow(0);
        g_local_game_input.store(true, std::memory_order_release);
        if (!OpenNativeChatInput(window)) return 0;
        for (unsigned char c : text) CallWindowProcW(g_original_window_proc, window, WM_CHAR, c, 1);
        DebugMessage(L"Server-issued chat link inserted into native draft.");
        return 0;
    }
    if (message == WM_LBUTTONUP && item_link_click)
    {
        item_link_click = false;
        return 0;
    }
    if (message == WM_KILLFOCUS || message == WM_CANCELMODE) item_link_click = false;
    if (message == WM_LBUTTONDOWN || message == WM_LBUTTONDBLCLK)
    {
        item_link_click = false;
        if ((w_param & MK_CONTROL) == 0 && TryOpenNativeChatLink((w_param & MK_SHIFT) != 0))
        {
            item_link_click = true;
            return 0;
        }
        if ((w_param & MK_SHIFT) != 0 && (w_param & MK_CONTROL) == 0 &&
            GetAsyncKeyState(VK_MENU) >= 0)
        {
            POINT point{GET_X_LPARAM(l_param), GET_Y_LPARAM(l_param)};
            point = NormalizeGameClientPoint(point);
            if (!HitTest(point).has_value() && TryLinkNativeInventoryItem(window,
                    POINT{GET_X_LPARAM(l_param), GET_Y_LPARAM(l_param)}))
            {
                item_link_click = true;
                return 0;
            }
        }
    }
    if (message == kProfileIniMessage)
    {
        std::optional<PendingProfileIniRequest> request;
        {
            std::scoped_lock lock(g_profile_ini_mutex);
            request = std::move(g_pending_profile_ini);
            g_pending_profile_ini.reset();
        }
        if (request && g_registry)
        {
            const auto current = g_registry->GetProfileIniRequest();
            if (current.request_sequence != request->sequence ||
                current.applied_sequence == request->sequence) return 0;
            const bool success = ApplyProfileIniRequest(*request);
            g_registry->CompleteProfileIniRequest(request->sequence, success);
        }
        return 0;
    }
    const bool app_deactivated = message == WM_ACTIVATEAPP && w_param == FALSE;
    const bool window_deactivated = message == WM_ACTIVATE && LOWORD(w_param) == WA_INACTIVE;
    if (message == WM_KILLFOCUS || message == WM_CANCELMODE ||
        message == WM_CAPTURECHANGED || app_deactivated || window_deactivated)
    {
        if (message == WM_CAPTURECHANGED)
        {
            EndWindowDrag();
            EndWindowResize();
            g_pointer_window.store(0U, std::memory_order_release);
        }
        else
        {
            CancelWindowGesture(window);
        }
        if (message == WM_KILLFOCUS) SetFocusedWindow(0);
    }

    const bool mouse_button = message == WM_LBUTTONDOWN || message == WM_LBUTTONUP ||
        message == WM_LBUTTONDBLCLK || message == WM_MBUTTONDOWN ||
        message == WM_MBUTTONUP || message == WM_MBUTTONDBLCLK ||
        message == WM_RBUTTONDOWN || message == WM_RBUTTONUP ||
        message == WM_RBUTTONDBLCLK;
    const bool mouse_down = message == WM_LBUTTONDOWN || message == WM_LBUTTONDBLCLK ||
        message == WM_MBUTTONDOWN || message == WM_MBUTTONDBLCLK ||
        message == WM_RBUTTONDOWN || message == WM_RBUTTONDBLCLK;

    // A fresh left press proves any older drag/resize already lost its release.
    // Clear that stale gesture before hit-testing this click so controls such
    // as the close button immediately become usable again.
    if (WindowGestureActive() &&
        (message == WM_LBUTTONDOWN || message == WM_LBUTTONDBLCLK))
    {
        CancelWindowGesture(window);
    }

    if (message == WM_MOUSEMOVE)
    {
        const POINT client = NormalizeGameClientPoint(
            {GET_X_LPARAM(l_param), GET_Y_LPARAM(l_param)});
        // DAoC can occasionally steal/replace Win32 mouse capture while the
        // button is released. If WM_LBUTTONUP is lost, do not leave the native
        // gesture latched and consume every future click forever.
        if (WindowGestureActive() && (RealAsyncKeyState(VK_LBUTTON) & 0x8000) == 0)
        {
            CancelWindowGesture(window);
        }
        const std::uint32_t captured = g_pointer_window.load(std::memory_order_acquire);
        if (!WindowGestureActive() && captured != 0U &&
            (RealAsyncKeyState(VK_LBUTTON) & 0x8000) != 0 &&
            BeginRequestedWindowDrag(captured))
        {
            const std::uint32_t previous_hover =
                g_hover_window.exchange(0U, std::memory_order_acq_rel);
            if (previous_hover != 0U)
            {
                btui::protocol::InputEvent leave{};
                leave.type = btui::protocol::InputEventType::MouseLeave;
                PushInput(previous_hover, leave);
            }
        }
        if (UpdateWindowDrag(client)) return 0;
        if (UpdateWindowResize(client)) return 0;

        const std::optional<HitResult> hit = captured != 0U
            ? RelativePoint(captured, client)
            : PointerHitTest(client);
        const std::uint32_t next_hover = hit ? hit->window_id : 0U;
        const std::uint32_t previous_hover =
            g_hover_window.exchange(next_hover, std::memory_order_acq_rel);
        if (previous_hover != 0U && previous_hover != next_hover)
        {
            btui::protocol::InputEvent leave{};
            leave.type = btui::protocol::InputEventType::MouseLeave;
            PushInput(previous_hover, leave);
        }
        if (hit)
        {
            if (HasResizeGrip(*hit))
            {
                SetBtuiCursor(IDC_SIZENWSE);
            }
            else if (IsCloseButton(*hit) || IsMoveButton(*hit))
            {
                SetBtuiCursor(IDC_HAND);
            }
            else
            {
                SetBtuiCursor(IDC_ARROW);
            }
            btui::protocol::InputEvent event{};
            event.type = btui::protocol::InputEventType::MouseMove;
            event.x = hit->input_relative.x;
            event.y = hit->input_relative.y;
            PushInput(hit->window_id, event);
            // An item on the game's own cursor follows the pointer across BTUI windows too: the game
            // moves it in its mouse-move handling (UI manager 0x4c0832), so let it see the move.
            if (g_original_window_proc && NativeCursorHoldsInventoryItem())
                CallWindowProcW(g_original_window_proc, window, message, w_param, l_param);
            return 0;
        }
        // Restore the cursor DAoC had selected before entering BTUI chrome.
        // In particular, do not replace mode-specific game cursors such as
        // Groundtarget with IDC_ARROW on every mouse move outside the overlay.
        RestoreGameCursor();
    }
    else if (mouse_button)
    {
        const POINT client = NormalizeGameClientPoint(
            {GET_X_LPARAM(l_param), GET_Y_LPARAM(l_param)});
        const std::uint32_t captured = g_pointer_window.load(std::memory_order_acquire);
        const std::optional<HitResult> hit = captured != 0U
            ? RelativePoint(captured, client)
            : PointerHitTest(client);
        // Shift+left is not a window drag the bridge can decide on its own. The
        // page uses that chord for its own gestures too — splitting an item
        // stack in the inventory, for one — and only the page knows which
        // element was pressed. So the press is forwarded like any other, which
        // records g_pointer_press below; BTUIWindow answers a shift press it
        // does not claim by calling startDragging(), and the requested drag is
        // picked up from that recorded origin on the next mouse move.
        if (g_window_drag && message == WM_LBUTTONUP)
        {
            UpdateWindowDrag(client);
            EndWindowDrag();
            g_pointer_press.reset();
            g_pointer_window.store(0U, std::memory_order_release);
            ReleaseCapture();
            return 0;
        }
        if (g_window_resize && message == WM_LBUTTONUP)
        {
            UpdateWindowResize(client);
            EndWindowResize();
            g_pointer_press.reset();
            g_pointer_window.store(0U, std::memory_order_release);
            ReleaseCapture();
            return 0;
        }
        const bool resize_gesture = hit && IsNativeResizeGrip(*hit) &&
            (message == WM_LBUTTONDOWN || message == WM_LBUTTONDBLCLK);
        if (resize_gesture)
        {
            SetFocusedWindow(hit->window_id);
            if (message == WM_LBUTTONDBLCLK)
            {
                ResetWindowSize(hit->window_id);
                return 0;
            }
            if (BeginWindowResize(hit->window_id, client))
            {
                const std::uint32_t previous_hover =
                    g_hover_window.exchange(0U, std::memory_order_acq_rel);
                if (previous_hover != 0U)
                {
                    btui::protocol::InputEvent leave{};
                    leave.type = btui::protocol::InputEventType::MouseLeave;
                    PushInput(previous_hover, leave);
                }
                g_pointer_window.store(hit->window_id, std::memory_order_release);
                SetCapture(window);
                return 0;
            }
        }
        if (hit)
        {
            if (mouse_down)
            {
                SetFocusedWindow(hit->window_id);
                g_pointer_window.store(hit->window_id, std::memory_order_release);
                SetCapture(window);
                if (message == WM_LBUTTONDOWN || message == WM_LBUTTONDBLCLK)
                {
                    g_pointer_press = PointerPressState{
                        hit->window_id,
                        client,
                        WindowDragRequestSequence(hit->window_id),
                    };
                }
            }
            btui::protocol::InputEvent event{};
            event.type = mouse_down
                ? btui::protocol::InputEventType::MouseDown
                : btui::protocol::InputEventType::MouseUp;
            event.x = hit->input_relative.x;
            event.y = hit->input_relative.y;
            event.button = ButtonForMessage(message);
            event.click_count =
                (message == WM_LBUTTONDBLCLK || message == WM_MBUTTONDBLCLK ||
                    message == WM_RBUTTONDBLCLK) ? 2U : 1U;
            PushInput(hit->window_id, event);
            if (!mouse_down)
            {
                if (message == WM_LBUTTONUP) g_pointer_press.reset();
                g_pointer_window.store(0U, std::memory_order_release);
                ReleaseCapture();
            }
            return 0;
        }
        if (mouse_down)
        {
            SetFocusedWindow(0);
        }
        else if (captured != 0U)
        {
            if (message == WM_LBUTTONUP) g_pointer_press.reset();
            g_pointer_window.store(0U, std::memory_order_release);
            ReleaseCapture();
        }
    }
    else if (message == WM_MOUSEWHEEL || message == WM_MOUSEHWHEEL)
    {
        POINT client{GET_X_LPARAM(l_param), GET_Y_LPARAM(l_param)};
        ScreenToClient(window, &client);
        client = NormalizeGameClientPoint(client);
        const std::optional<HitResult> hit = PointerHitTest(client);
        if (hit)
        {
            btui::protocol::InputEvent event{};
            event.type = btui::protocol::InputEventType::MouseWheel;
            event.x = hit->input_relative.x;
            event.y = hit->input_relative.y;
            if (message == WM_MOUSEWHEEL) event.delta_y = GET_WHEEL_DELTA_WPARAM(w_param);
            else event.delta_x = GET_WHEEL_DELTA_WPARAM(w_param);
            PushInput(hit->window_id, event);
            return 0;
        }
    }
    else if (message == WM_KEYDOWN || message == WM_SYSKEYDOWN ||
        message == WM_KEYUP || message == WM_SYSKEYUP || message == WM_CHAR)
    {
        MaybeQueueClipboardPaste(message, w_param, l_param);
        std::uint32_t focused = 0;
        const bool capture = KeyboardCaptureActive(&focused);
        if ((message == WM_KEYDOWN || message == WM_SYSKEYDOWN) &&
            w_param == VK_ESCAPE && focused != 0U && !capture)
        {
            SetFocusedWindow(0);
            return 0;
        }
        // Print Screen is a system action. DefWindowProc handles VK_SNAPSHOT
        // (notably on key-up), so it must keep reaching DAoC's original window
        // procedure even while a BTUI text field owns ordinary keyboard input.
        if (btui::ShouldCaptureKeyboardMessage(
                capture, static_cast<std::uint32_t>(message),
                static_cast<std::uintptr_t>(w_param)))
        {
            btui::protocol::InputEvent event{};
            if (message == WM_CHAR)
            {
                event.type = btui::protocol::InputEventType::Character;
                event.character = static_cast<std::uint32_t>(w_param);
            }
            else
            {
                event.type = (message == WM_KEYDOWN || message == WM_SYSKEYDOWN)
                    ? btui::protocol::InputEventType::KeyDown
                    : btui::protocol::InputEventType::KeyUp;
                event.key_code = static_cast<std::uint32_t>(w_param);
                event.scan_code = static_cast<std::uint32_t>((l_param >> 16U) & 0x1FFU);
            }
            PushInput(focused, event);
            return 0;
        }
    }

    return CallWindowProcW(g_original_window_proc, window, message, w_param, l_param);
}

void EnsureWindowHook(IDirect3DDevice9* device)
{
    if (g_game_window != nullptr) return;
    D3DDEVICE_CREATION_PARAMETERS parameters{};
    if (FAILED(device->GetCreationParameters(&parameters)) || parameters.hFocusWindow == nullptr)
    {
        return;
    }
    SetLastError(0);
    const auto previous = reinterpret_cast<WNDPROC>(SetWindowLongPtrW(
        parameters.hFocusWindow,
        GWLP_WNDPROC,
        reinterpret_cast<LONG_PTR>(&GameWindowProc)));
    if (previous == nullptr && GetLastError() != 0)
    {
        DebugMessage(L"Could not subclass the DAoC window procedure.");
        return;
    }
    g_game_window = parameters.hFocusWindow;
    g_original_window_proc = previous;
    DebugMessage(L"DAoC input bridge installed.");
}

bool UpdateTexture(IDirect3DDevice9* device, WindowRenderState& window)
{
    // A reset discards the D3D texture, so request the latest frame even when
    // its sequence has already been uploaded. Normal frames only acquire when
    // a newer paint exists.
    const std::uint32_t after_sequence = window.texture == nullptr
        ? 0U : window.frame_sequence;
    btui::FrameView frame{};
    if (!window.surface.AcquireLatest(frame, after_sequence))
    {
        if (window.texture != nullptr) return true;

        // The texture is gone but the page has nothing new to say — which is
        // what a device reset leaves behind, and entering or leaving the world
        // is a device reset. Nothing new to publish is not the same as nothing
        // to draw: the last frame is still held here, so it is uploaded again
        // rather than dropping the window from this frame's draw list. Without
        // this a window whose page has gone quiet — an effect grid that has not
        // changed, a panel sitting still — stays invisible until something
        // happens to make it repaint.
        if (window.frame_sequence == 0U) return false;
    }

    const auto release_frame = [&]()
    {
        if (frame.pixels != nullptr) window.surface.ReleaseLatest(frame);
    };
    if (frame.pixels == nullptr) return false;
    const bool frame_dimensions_changed =
        frame.width != window.frame_width || frame.height != window.frame_height;
    window.frame_sequence = frame.sequence;
    window.frame_width = frame.width;
    window.frame_height = frame.height;
    window.frame_stride = frame.stride;
    if (window.display_base_width == 0U || window.display_base_height == 0U)
    {
        window.display_base_width = LogicalWidth(window);
        window.display_base_height = LogicalHeight(window);
    }

    // A screen-sized tooltip surface is already pinned to the viewport and is
    // drawn at its full frame size. Scanning its transparent 1920x1080 frame
    // for content bounds only burns CPU; bounds are used only by ordinary
    // movable windows for clamping and centring.
    // Content bounds are used for window clamping and centring, not for the
    // texture itself. Scrolling produces a new frame at the same dimensions,
    // so rescanning every pixel on every wheel frame needlessly competes with
    // the upload that actually presents the scroll. Recheck on the first
    // frame and after a resize; fixed-size pages retain the established bounds
    // while they scroll, unless what they draw inside that frame is what moves
    // - see WindowContentBoundsVary.
    if (!IsOverlayWindow(window) &&
        (!window.content_bounds_initialized || frame_dimensions_changed ||
            WindowContentBoundsVary(window.descriptor.key)))
    {
        const auto opaque = [&](std::uint32_t column, std::uint32_t row) {
            return frame.pixels[static_cast<std::size_t>(row) * frame.stride +
                static_cast<std::size_t>(column) * 4U + 3U] >= 8U;
        };
        const auto row_has_content = [&](std::uint32_t row) {
            for (std::uint32_t column = 0; column < frame.width; ++column)
                if (opaque(column, row)) return true;
            return false;
        };
        // Each edge is walked in from its own side and stops at the first
        // opaque pixel it meets, so a mostly empty frame is not read through.
        // `bottom` and `right` are one past the last opaque row and column.
        std::uint32_t bottom = 0U;
        for (std::uint32_t row = frame.height; row > 0U && bottom == 0U; --row)
            if (row_has_content(row - 1U)) bottom = row;
        std::uint32_t top = 0U;
        for (std::uint32_t row = 0; row < bottom; ++row)
        {
            if (row_has_content(row))
            {
                top = row;
                break;
            }
        }
        const auto column_has_content = [&](std::uint32_t column) {
            for (std::uint32_t row = top; row < bottom; ++row)
                if (opaque(column, row)) return true;
            return false;
        };
        std::uint32_t right = 0U;
        for (std::uint32_t column = frame.width; column > 0U && right == 0U; --column)
            if (column_has_content(column - 1U)) right = column;
        std::uint32_t left = 0U;
        for (std::uint32_t column = 0; column < right; ++column)
        {
            if (column_has_content(column))
            {
                left = column;
                break;
            }
        }
        // A frame with nothing opaque in it at all — an effect grid holding no
        // effects — keeps the bounds it had rather than reporting none, so the
        // window stays where it is until it has something to draw again.
        if (right != 0U && bottom != 0U)
        {
            window.content_x = left;
            window.content_y = top;
            window.content_width = right - left;
            window.content_height = bottom - top;
        }
        window.content_bounds_initialized = true;
    }

    // The frame is no longer the size the current rectangle was cut for, so a
    // resize held back to keep from stretching that frame can be shown now.
    // Any size other than the current one is enough: CEF rounds a logical
    // layout through its own device scale factor and can land a pixel off what
    // was asked for, and waiting for an exact match would wait forever.
    if (window.pending_display_width != 0U && window.pending_display_height != 0U &&
        (frame.width != window.display_width ||
            frame.height != window.display_height))
    {
        window.display_width = window.pending_display_width;
        window.display_height = window.pending_display_height;
        window.display_base_width = window.state.base_width != 0U
            ? window.state.base_width : window.base_width;
        window.display_base_height = window.state.base_height != 0U
            ? window.state.base_height : window.base_height;
        window.pending_display_width = 0U;
        window.pending_display_height = 0U;
    }

    // A native resize changes the CEF frame dimensions repeatedly while the
    // pointer moves. Recreating a D3D texture for every one of those frames
    // stalls the render thread and is the main source of resize hitching. Keep
    // the existing allocation while the new frame fits, and grow it in chunks
    // when necessary. The texture coordinates below expose only the actual
    // frame area, so unused pixels in the allocation never get drawn.
    const auto grown_dimension = [](std::uint32_t current,
                                    std::uint32_t required,
                                    std::uint32_t capacity)
    {
        if (current >= required) return current;
        const std::uint32_t grown = current == 0U
            ? required
            : current + std::max(1U, current / 2U);
        const std::uint32_t bounded = capacity != 0U
            ? std::min(grown, capacity) : grown;
        return std::max(required, bounded);
    };
    const std::uint32_t texture_target_width = grown_dimension(
        window.texture_width, frame.width, window.state.capacity_width);
    const std::uint32_t texture_target_height = grown_dimension(
        window.texture_height, frame.height, window.state.capacity_height);
    if (window.texture == nullptr ||
        window.texture_width < texture_target_width ||
        window.texture_height < texture_target_height)
    {
        if (window.texture != nullptr)
        {
            window.texture->Release();
            window.texture = nullptr;
            window.texture_dynamic = false;
        }
        HRESULT texture_result = device->CreateTexture(
            texture_target_width,
            texture_target_height,
            1,
            D3DUSAGE_DYNAMIC,
            D3DFMT_A8R8G8B8,
            D3DPOOL_DEFAULT,
            &window.texture,
            nullptr);
        if (SUCCEEDED(texture_result))
        {
            window.texture_dynamic = true;
        }
        else
        {
            // A few older D3D9/Wine paths reject dynamic default-pool
            // textures. Keep a managed fallback for compatibility; the usual
            // path gets DISCARD locking and does not wait for the GPU.
            texture_result = device->CreateTexture(
                texture_target_width,
                texture_target_height,
                1,
                0,
                D3DFMT_A8R8G8B8,
                D3DPOOL_MANAGED,
                &window.texture,
                nullptr);
            window.texture_dynamic = false;
        }
        if (FAILED(texture_result))
        {
            release_frame();
            return false;
        }
        window.texture_width = texture_target_width;
        window.texture_height = texture_target_height;
    }

    D3DLOCKED_RECT locked{};
    const DWORD lock_flags = window.texture_dynamic
        ? D3DLOCK_DISCARD | D3DLOCK_NOSYSLOCK : 0U;
    if (FAILED(window.texture->LockRect(0, &locked, nullptr, lock_flags)))
    {
        release_frame();
        return false;
    }
    // The common path is an exactly-sized texture with a matching stride.
    // Avoid a per-row call in that case; resized textures can have padding or
    // a larger growth allocation and keep the safe row-by-row path.
    if (frame.stride == frame.width * 4U &&
        locked.Pitch == static_cast<LONG>(frame.stride))
    {
        std::memcpy(
            locked.pBits,
            frame.pixels,
            static_cast<std::size_t>(frame.stride) * frame.height);
    }
    else for (std::uint32_t row = 0; row < frame.height; ++row)
    {
        std::memcpy(
            static_cast<std::uint8_t*>(locked.pBits) +
                static_cast<std::size_t>(row) * locked.Pitch,
            frame.pixels + static_cast<std::size_t>(row) * frame.stride,
            static_cast<std::size_t>(frame.width) * 4U);
    }
    window.texture->UnlockRect(0);
    release_frame();
    return true;
}

void ConfigureOverlayState(IDirect3DDevice9* device)
{
    device->SetVertexShader(nullptr);
    device->SetPixelShader(nullptr);
    device->SetFVF(kOverlayFvf);
    device->SetRenderState(D3DRS_ZENABLE, FALSE);
    device->SetRenderState(D3DRS_ZWRITEENABLE, FALSE);
    device->SetRenderState(D3DRS_LIGHTING, FALSE);
    device->SetRenderState(D3DRS_FOGENABLE, FALSE);
    device->SetRenderState(D3DRS_CULLMODE, D3DCULL_NONE);
    // CEF leaves RGB undefined for fully transparent OSR pixels. Some DAoC
    // render paths use destination data in ways that make those pixels visible
    // despite conventional blending, so reject them before they can touch the
    // game framebuffer. Alpha 1..255 still blends normally for soft edges.
    device->SetRenderState(D3DRS_ALPHATESTENABLE, TRUE);
    device->SetRenderState(D3DRS_ALPHAREF, 0U);
    device->SetRenderState(D3DRS_ALPHAFUNC, D3DCMP_GREATER);
    device->SetRenderState(D3DRS_ALPHABLENDENABLE, TRUE);
    device->SetRenderState(D3DRS_SRCBLEND, D3DBLEND_ONE);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA);
    device->SetRenderState(D3DRS_BLENDOP, D3DBLENDOP_ADD);
    device->SetRenderState(D3DRS_SEPARATEALPHABLENDENABLE, FALSE);
    device->SetRenderState(D3DRS_COLORWRITEENABLE,
        D3DCOLORWRITEENABLE_RED | D3DCOLORWRITEENABLE_GREEN |
        D3DCOLORWRITEENABLE_BLUE);
    device->SetRenderState(D3DRS_SRGBWRITEENABLE, FALSE);
    device->SetRenderState(D3DRS_SCISSORTESTENABLE, FALSE);
    device->SetTextureStageState(0, D3DTSS_COLOROP, D3DTOP_MODULATE);
    device->SetTextureStageState(0, D3DTSS_COLORARG1, D3DTA_TEXTURE);
    device->SetTextureStageState(0, D3DTSS_COLORARG2, D3DTA_DIFFUSE);
    device->SetTextureStageState(0, D3DTSS_ALPHAOP, D3DTOP_MODULATE);
    device->SetTextureStageState(0, D3DTSS_ALPHAARG1, D3DTA_TEXTURE);
    device->SetTextureStageState(0, D3DTSS_ALPHAARG2, D3DTA_DIFFUSE);
    device->SetTextureStageState(0, D3DTSS_TEXCOORDINDEX, 0);
    device->SetTextureStageState(0, D3DTSS_TEXTURETRANSFORMFLAGS, D3DTTFF_DISABLE);
    for (DWORD stage = 1; stage < 8; ++stage)
    {
        device->SetTexture(stage, nullptr);
        device->SetTextureStageState(stage, D3DTSS_COLOROP, D3DTOP_DISABLE);
        device->SetTextureStageState(stage, D3DTSS_ALPHAOP, D3DTOP_DISABLE);
    }
    // Normally the CEF texture and display rectangle are now the same size.
    // Linear filtering is retained only to keep the brief in-flight frame
    // smooth while CEF repaints at a newly requested resize resolution.
    device->SetSamplerState(0, D3DSAMP_MINFILTER, D3DTEXF_LINEAR);
    device->SetSamplerState(0, D3DSAMP_MAGFILTER, D3DTEXF_LINEAR);
    device->SetSamplerState(0, D3DSAMP_MIPFILTER, D3DTEXF_NONE);
    device->SetSamplerState(0, D3DSAMP_ADDRESSU, D3DTADDRESS_CLAMP);
    device->SetSamplerState(0, D3DSAMP_ADDRESSV, D3DTADDRESS_CLAMP);
    device->SetSamplerState(0, D3DSAMP_SRGBTEXTURE, FALSE);
}

bool EnsureOverlayVertexBuffer(IDirect3DDevice9* device)
{
    if (g_overlay_vertex_buffer != nullptr) return true;
    return SUCCEEDED(device->CreateVertexBuffer(
        sizeof(OverlayVertex) * 4U,
        D3DUSAGE_WRITEONLY,
        kOverlayFvf,
        D3DPOOL_MANAGED,
        &g_overlay_vertex_buffer,
        nullptr));
}

bool IsPrimaryBackBuffer(IDirect3DDevice9* device)
{
    IDirect3DSurface9* render_target{};
    IDirect3DSurface9* back_buffer{};
    if (FAILED(device->GetRenderTarget(0, &render_target)) || render_target == nullptr)
    {
        return false;
    }
    if (FAILED(device->GetBackBuffer(
            0, 0, D3DBACKBUFFER_TYPE_MONO, &back_buffer)) || back_buffer == nullptr)
    {
        render_target->Release();
        return false;
    }

    D3DSURFACE_DESC description{};
    D3DVIEWPORT9 viewport{};
    const bool is_back_buffer = render_target == back_buffer;
    const bool full_viewport = SUCCEEDED(back_buffer->GetDesc(&description)) &&
        SUCCEEDED(device->GetViewport(&viewport)) &&
        viewport.X == 0 && viewport.Y == 0 &&
        viewport.Width == description.Width && viewport.Height == description.Height;
    back_buffer->Release();
    render_target->Release();
    return is_back_buffer && full_viewport;
}

enum class SurfaceDrawPass
{
    All,
    NonOverlay,
    Overlay,
};

void DrawSurfaces(IDirect3DDevice9* device, SurfaceDrawPass pass = SurfaceDrawPass::All)
{
    D3DVIEWPORT9 viewport{};
    if (SUCCEEDED(device->GetViewport(&viewport)))
    {
        g_overlay_width.store(viewport.Width, std::memory_order_release);
        g_overlay_height.store(viewport.Height, std::memory_order_release);
    }

    std::scoped_lock lock(g_windows_mutex);
    for (auto iterator = g_windows.begin(); iterator != g_windows.end();)
    {
        WindowRenderState& window = *iterator->second;
        // Only a window the registry has dropped. One that is still listed but
        // not yet confirmed is on its way in and must be left alone.
        if (!window.present)
        {
            if (window.texture != nullptr) window.texture->Release();
            iterator = g_windows.erase(iterator);
        }
        else
        {
            window.state = window.surface.GetState();
            const SIZE viewport = GameViewportSize();
            // Republished into every surface, not just the overlay's: the
            // window a tooltip was hovered in is what decides which side of the
            // cursor there is room on, and it reads the viewport from its own
            // surface.
            if (viewport.cx > 0 && viewport.cy > 0)
            {
                window.surface.SetGameViewportSize(
                    static_cast<std::uint32_t>(viewport.cx),
                    static_cast<std::uint32_t>(viewport.cy));
            }

            // An overlay is the screen, so there is no position to remember,
            // clamp, or centre: it is pinned to the origin and asked to match
            // the viewport whenever the game's resolution changes.
            if (IsOverlayWindow(window))
            {
                if (window.state.x != 0 || window.state.y != 0)
                {
                    window.surface.SetPosition(0, 0);
                    window.state.x = 0;
                    window.state.y = 0;
                }
                if (viewport.cx > 0 && viewport.cy > 0)
                {
                    // A surface cannot be resized past the allocation it was
                    // created with, and asking for more than that is refused
                    // outright rather than trimmed - which would leave the
                    // overlay at whatever it opened at. So a screen larger than
                    // the allocation is covered as far as it reaches, at the
                    // game's own scale, rather than not at all.
                    const auto width = std::min(
                        static_cast<std::uint32_t>(viewport.cx),
                        window.state.capacity_width != 0U
                            ? window.state.capacity_width
                            : static_cast<std::uint32_t>(viewport.cx));
                    const auto height = std::min(
                        static_cast<std::uint32_t>(viewport.cy),
                        window.state.capacity_height != 0U
                            ? window.state.capacity_height
                            : static_cast<std::uint32_t>(viewport.cy));
                    RequestDisplaySize(window, width, height);
                    if (window.state.requested_view_width != width ||
                        window.state.requested_view_height != height)
                    {
                        window.surface.RequestViewSize(width, height);
                    }
                }
                ++iterator;
                continue;
            }

            if (window.state.base_width != 0U && window.state.base_height != 0U)
            {
                window.base_width = window.state.base_width;
                window.base_height = window.state.base_height;
            }
            // Whichever side wants a different size writes the requested view
            // size - the host when the page's layout changes, the bridge when
            // the player drags a corner - so it is simply the size this window
            // is drawn at, and it is re-read every pass rather than only when
            // the base size changes alongside it. Read once per change, a pass
            // that catches the host midway through writing the two pairs the
            // new base size with the previous view size and then never looks
            // again, which left a resized window stretched until the next
            // resize.
            // During a native corner drag, display_width/display_height are
            // the live preview and the shared requested size intentionally
            // remains at the last painted CEF frame. Applying that stale
            // request here would undo the preview after the resize deadline.
            const bool native_resize_active = g_window_resize.has_value() &&
                g_window_resize->window_id == window.descriptor.window_id;
            if (!native_resize_active)
            {
                const std::uint32_t previous_display_width = window.display_width;
                const std::uint32_t previous_display_height = window.display_height;
                RequestDisplaySize(
                    window,
                    window.state.requested_view_width,
                    window.state.requested_view_height);
                // The scale a window is drawn at is display size over base
                // size, whichever side last changed it - so a host that asks
                // for its base size again has reset the window, and that has to
                // outlive the session the same way dragging the corner does.
                // Otherwise the old scale is loaded straight back over it the
                // next time the bridge registers the surface.
                if (window.display_width != previous_display_width ||
                    window.display_height != previous_display_height)
                {
                    SaveWindowScale(window);
                }
            }
            const std::uint32_t visible_width = VisibleDisplayWidth(window);
            const std::uint32_t visible_height = VisibleDisplayHeight(window);
            const POINT visible_offset{
                VisibleDisplayOffsetX(window), VisibleDisplayOffsetY(window)};
            // A position chosen in settings rather than by dragging, which is
            // the only way a click-through window such as the floating combat
            // text can be moved at all. Served before centring and anchoring so
            // those still have the last word over it, the way they do over a
            // drag.
            bool moved = false;
            if (window.state.window_move_request_sequence !=
                window.observed_move_sequence)
            {
                window.observed_move_sequence =
                    window.state.window_move_request_sequence;
                window.desired_x = window.state.requested_window_x;
                window.desired_y = window.state.requested_window_y;
                moved = true;
            }
            // A window sized to its content is centred on what it actually
            // draws, not on the surface it was allocated: the effect windows
            // in particular draw only the icons they are showing.
            bool centred = false;
            if (window.state.window_center_x_request_sequence !=
                window.observed_center_x_sequence)
            {
                window.observed_center_x_sequence =
                    window.state.window_center_x_request_sequence;
                if (viewport.cx > 0)
                {
                    window.desired_x =
                        (viewport.cx - static_cast<LONG>(visible_width)) / 2 -
                        visible_offset.x;
                    centred = true;
                }
            }
            // After centring, so a centre request is a position the player chose
            // and the anchor measures itself against it rather than undoing it.
            const bool anchored = ApplyWindowAnchor(
                window,
                visible_offset,
                visible_width,
                visible_height,
                viewport,
                g_window_drag &&
                    g_window_drag->window_id == window.descriptor.window_id);

            // Clamped from what the player chose rather than from where the
            // window currently is, so this stays a correction and never
            // accumulates. Clamping the drawn position against a window whose
            // opaque part grows - an effect grid filling up beside the right
            // edge of the screen - used to push it along and save it there, so
            // it never came back when the grid emptied again.
            const POINT clamped = ClampWindowPosition(
                {window.desired_x, window.desired_y},
                visible_offset,
                visible_width,
                visible_height);
            if (clamped.x != window.state.x || clamped.y != window.state.y)
            {
                window.surface.SetPosition(clamped.x, clamped.y);
                window.state.x = clamped.x;
                window.state.y = clamped.y;
            }
            if (moved || centred || anchored) SaveWindowPosition(window);
            ++iterator;
        }
    }

    // Positions above stay current, so the interface comes back where it was.
    const bool interface_hidden = NativeInterfaceHidden();
    static bool logged_interface_hidden{};
    if (interface_hidden != logged_interface_hidden)
    {
        logged_interface_hidden = interface_hidden;
        DebugMessage(interface_hidden
            ? L"Native interface hidden (Toggle Interface): BTUI hidden."
            : L"Native interface shown again: BTUI shown.");
    }
    if (interface_hidden) return;
    std::vector<WindowRenderState*> ordered;
    ordered.reserve(g_windows.size());
    for (auto& [_, window] : g_windows)
    {
        // `registered` is what erasure used to stand in for: a window still
        // waiting on the host's first heartbeat is kept, but not drawn.
        const bool textured = window->registered && window->state.visible &&
            UpdateTexture(device, *window);
        const bool overlay = IsOverlayWindow(*window);
        if (textured &&
            (pass == SurfaceDrawPass::All ||
                (pass == SurfaceDrawPass::Overlay && overlay) ||
                (pass == SurfaceDrawPass::NonOverlay && !overlay)))
            ordered.push_back(window.get());
    }
    if (ordered.empty() || !EnsureOverlayVertexBuffer(device)) return;
    std::sort(ordered.begin(), ordered.end(), [](const auto* left, const auto* right)
    {
        // Overlays draw last whatever their z-order. Clicking a window raises
        // it above its siblings, and a tooltip that could be raised over would
        // spend most of its life hidden behind the window it belongs to.
        const bool left_overlay = IsOverlayWindow(*left);
        const bool right_overlay = IsOverlayWindow(*right);
        if (left_overlay != right_overlay) return right_overlay;
        if (left->descriptor.z_order != right->descriptor.z_order)
        {
            return left->descriptor.z_order < right->descriptor.z_order;
        }
        return left->descriptor.window_id < right->descriptor.window_id;
    });

    if (g_overlay_state_block == nullptr &&
        (FAILED(device->CreateStateBlock(D3DSBT_ALL, &g_overlay_state_block)) ||
            g_overlay_state_block == nullptr))
    {
        return;
    }
    if (FAILED(g_overlay_state_block->Capture()))
    {
        g_overlay_state_block->Release();
        g_overlay_state_block = nullptr;
        return;
    }

    // Preserve the game's geometry bindings explicitly as a defensive measure.
    // Earlier prototypes used DrawPrimitiveUP, which Direct3D documents as
    // clearing stream source 0 after each call. The current renderer uses its
    // own vertex buffer, but restoring these bindings keeps the shared-device
    // contract explicit across native D3D9, WineD3D, and DXVK implementations.
    IDirect3DVertexBuffer9* stream_zero{};
    UINT stream_offset{};
    UINT stream_stride{};
    const bool has_stream_state = SUCCEEDED(device->GetStreamSource(
        0, &stream_zero, &stream_offset, &stream_stride));
    IDirect3DIndexBuffer9* index_buffer{};
    const bool has_index_state = SUCCEEDED(device->GetIndices(&index_buffer));

    ConfigureOverlayState(device);

    for (WindowRenderState* window : ordered)
    {
        // An overlay is the screen rather than a window drawn onto it: its CSS
        // pixels are the game's pixels, which is what lets a tooltip be placed
        // at a viewport coordinate and land there. So it is drawn at the size
        // it was painted at and never stretched into a rectangle its frame has
        // not caught up with - a resolution change still in flight, or a
        // surface whose allocation cannot reach the screen at all. It then
        // covers less of the screen for a moment instead of magnifying and
        // displacing everything it draws.
        const bool overlay = IsOverlayWindow(*window);
        const std::uint32_t draw_width = overlay && window->frame_width != 0U
            ? window->frame_width : DisplayWidth(*window);
        const std::uint32_t draw_height = overlay && window->frame_height != 0U
            ? window->frame_height : DisplayHeight(*window);
        const float left = static_cast<float>(window->state.x) - 0.5f;
        const float top = static_cast<float>(window->state.y) - 0.5f;
        const float right = left + static_cast<float>(draw_width);
        const float bottom = top + static_cast<float>(draw_height);
        const std::array<OverlayVertex, 4> vertices{{
            {left, top, 0.0f, 1.0f, 0xFFFFFFFFU, 0.0f, 0.0f},
            {right, top, 0.0f, 1.0f, 0xFFFFFFFFU,
                static_cast<float>(window->frame_width) /
                    static_cast<float>(std::max(1U, window->texture_width)), 0.0f},
            {left, bottom, 0.0f, 1.0f, 0xFFFFFFFFU, 0.0f,
                static_cast<float>(window->frame_height) /
                    static_cast<float>(std::max(1U, window->texture_height))},
            {right, bottom, 0.0f, 1.0f, 0xFFFFFFFFU,
                static_cast<float>(window->frame_width) /
                    static_cast<float>(std::max(1U, window->texture_width)),
                static_cast<float>(window->frame_height) /
                    static_cast<float>(std::max(1U, window->texture_height))},
        }};
        void* destination{};
        const HRESULT lock_result = g_overlay_vertex_buffer->Lock(
            0, sizeof(vertices), &destination, 0);
        if (FAILED(lock_result) || destination == nullptr)
        {
            if (SUCCEEDED(lock_result)) g_overlay_vertex_buffer->Unlock();
            continue;
        }
        std::memcpy(destination, vertices.data(), sizeof(vertices));
        g_overlay_vertex_buffer->Unlock();
        device->SetTexture(0, window->texture);
        device->SetStreamSource(0, g_overlay_vertex_buffer, 0, sizeof(OverlayVertex));
        device->SetIndices(nullptr);
        device->DrawPrimitive(D3DPT_TRIANGLESTRIP, 0, 2);
    }

    g_overlay_state_block->Apply();
    if (has_stream_state)
    {
        device->SetStreamSource(0, stream_zero, stream_offset, stream_stride);
    }
    if (has_index_state)
    {
        device->SetIndices(index_buffer);
    }
    if (stream_zero != nullptr) stream_zero->Release();
    if (index_buffer != nullptr) index_buffer->Release();
}

struct NativeChatHover
{
    char name[161]{};
    RECT bounds{};
};
NativeChatHover g_native_chat_hover;
NativeChatHover g_native_chat_published;
btui::ChatHoverLifetime g_native_chat_hover_lifetime;
void* g_native_chat_hover_owner{};
using NativeChatDraw = void(__thiscall*)(void*);
NativeChatDraw g_native_chat_draw_original{};
bool g_native_inventory_link_supported{};
std::uintptr_t g_native_chat_set_color{};
btui::ChatLinkValidationCache g_native_chat_validity;

template<class T> T NativeChatField(void* object, std::size_t offset)
{
    return *reinterpret_cast<T*>(static_cast<std::uint8_t*>(object) + offset);
}

struct NativeLinkedSpan
{
    std::int32_t begin{}, end{};
    std::array<wchar_t, 25> token{};
};
struct NativeLinkedRow
{
    const char* text{};
    std::array<NativeLinkedSpan, 8> links{};
    std::size_t count{};
};
std::mutex g_chat_history_mutex;
btui::FixedPointerMap<void*, NativeLinkedRow, 8192> g_chat_history_links;
btui::FixedPointerMap<const char*, void*, 8192> g_chat_history_text;
btui::FixedPointerMap<void*, NativeLinkedRow, 8192> g_chat_label_links;
thread_local bool g_chat_rebuilding{};
// Only touched by native UI/render hooks. Rebuilds invalidate cached visible
// text/ranges; ordinary draws never rescan text or lock history metadata.
std::uint64_t g_chat_layout_revision{1};
struct NativeChatLayout
{
    struct Row { void* label{}; const wchar_t* characters{}; std::size_t length{}, start{}; };
    std::uint64_t revision{}, validation_revision{};
    std::uint64_t next_validation{};
    int count{};
    std::size_t total{}, link_count{};
    std::array<Row, 128> rows{};
    std::array<wchar_t, 32768> joined{};
    std::array<btui::ChatItemRange, 128> links{};
    std::array<std::array<wchar_t, 25>, 128> tokens{};
    std::array<std::array<float, 3>, 128> colors{};
    std::array<bool, 128> color_available{};
};
btui::FixedPointerMap<void*, NativeChatLayout, 32> g_chat_layouts;
void* g_native_chat_split_original{};
void* g_native_chat_label_text_original{};
using NativeChatRebuild = void(__stdcall*)(void*);
NativeChatRebuild g_native_chat_rebuild_original{};

void CallNativeChatSplit(void* chat, void* record, unsigned color, unsigned message_type, unsigned flags)
{
    const auto original = g_native_chat_split_original;
    __asm
    {
        push ebx
        mov ebx, chat
        push flags
        push message_type
        push color
        push record
        call original
        pop ebx
    }
}

void __cdecl SplitNativeChat(void* chat, void* record, unsigned color, unsigned type, unsigned flags)
{
    btui::chat_profile::Scope profile(btui::chat_profile::Kind::Split);
    const auto size = NativeChatField<unsigned>(record, 0x14);
    const auto capacity = NativeChatField<unsigned>(record, 0x18);
    const auto* source = capacity < 16 ? static_cast<char*>(record) + 4 : NativeChatField<const char*>(record, 4);
    const int before_count = NativeChatField<int>(chat, 0x7d0);
    const int before_head = NativeChatField<int>(chat, 0x7d4);
    btui::DecodedChatMessage decoded;
    const bool valid_ring = before_count >= 0 && before_count <= 2500 && before_head >= 0 && before_head < 2500;
    const bool linked = valid_ring && source && size < 1024 && btui::DecodeChatMessage({source, size}, decoded);
    if (linked)
    {
        // The client only reads this VC7 string record. It owns neither the
        // stack record nor our bounded text, so no cross-runtime destructor runs.
        std::array<unsigned, 7> display_record{};
        std::memcpy(display_record.data(), record, 28);
        display_record[1] = reinterpret_cast<unsigned>(decoded.text.data());
        display_record[5] = static_cast<unsigned>(decoded.length);
        display_record[6] = 1023;
        CallNativeChatSplit(chat, display_record.data(), color, type, flags);
    }
    else CallNativeChatSplit(chat, record, color, type, flags);
    if (!valid_ring) return;
    const int after_count = NativeChatField<int>(chat, 0x7d0);
    const int after_head = NativeChatField<int>(chat, 0x7d4);
    const int added = after_count - before_count + (after_head - before_head + 2500) % 2500;
    if (added < 0 || added > 1024) return;
    auto* records = NativeChatField<std::uint8_t*>(chat, 0x7c4);
    if (!records) return;
    const int first = before_count < 2500 ? before_count : before_head;
    std::size_t offset = 0;
    std::scoped_lock lock(g_chat_history_mutex);
    for (int i = 0; i < added; ++i)
    {
        void* row = records + ((first + i) % 2500) * 0x28;
        if (const auto* old = g_chat_history_links.Find(row))
        {
            g_chat_history_text.Erase(old->text);
            g_chat_history_links.Erase(row);
        }
        const auto row_size = NativeChatField<unsigned>(row, 0x14);
        const char* row_text = NativeChatField<unsigned>(row, 0x18) < 16 ?
            static_cast<char*>(row) + 4 : NativeChatField<const char*>(row, 4);
        NativeLinkedRow metadata{};
        metadata.text = row_text;
        if (linked && offset + row_size <= decoded.length &&
            std::memcmp(row_text, decoded.text.data() + offset, row_size) == 0)
        {
            for (std::size_t n = 0; n < decoded.count; ++n)
            {
                const auto& link = decoded.links[n];
                if (link.end <= offset || link.begin >= offset + row_size) continue;
                auto& span = metadata.links[metadata.count++];
                span.begin = static_cast<std::int32_t>(link.begin) - static_cast<std::int32_t>(offset);
                span.end = static_cast<std::int32_t>(link.end) - static_cast<std::int32_t>(offset);
                for (std::size_t c = 0; c < 24; ++c) span.token[c] = link.token[c];
            }
        }
        if (metadata.count)
        {
            if (g_chat_history_links.Full()) { g_chat_history_links.Clear(); g_chat_history_text.Clear(); }
            g_chat_history_links.InsertOrAssign(row, metadata);
            g_chat_history_text.InsertOrAssign(row_text, row);
        }
        offset += row_size;
    }
    ++g_chat_layout_revision;
}

__declspec(naked) void NativeChatSplitHook()
{
    __asm
    {
        push ebp
        mov ebp, esp
        push [ebp + 20]
        push [ebp + 16]
        push [ebp + 12]
        push [ebp + 8]
        push ebx
        call SplitNativeChat
        add esp, 20
        mov eax, [ebp + 16]
        pop ebp
        ret 16
    }
}

void __cdecl BindNativeChatLabel(void* label, const char* text)
{
    btui::chat_profile::Scope profile(btui::chat_profile::Kind::Bind);
    if (!g_chat_rebuilding) return;
    std::scoped_lock lock(g_chat_history_mutex);
    g_chat_label_links.Erase(label);
    const auto* source = g_chat_history_text.Find(text);
    if (!source) return;
    const auto* row = g_chat_history_links.Find(*source);
    if (row)
    {
        if (g_chat_label_links.Full()) g_chat_label_links.Clear();
        g_chat_label_links.InsertOrAssign(label, *row);
    }
}

__declspec(naked) void NativeChatLabelTextHook()
{
    __asm
    {
        push ebp
        mov ebp, esp
        push ecx
        push [ebp + 8]
        call g_native_chat_label_text_original
        push eax
        push [ebp + 8]
        push edi
        call BindNativeChatLabel
        add esp, 8
        pop eax
        pop ecx
        pop ebp
        ret 4
    }
}

void __stdcall NativeChatRebuildHook(void* chat)
{
    const bool previous = g_chat_rebuilding;
    g_chat_rebuilding = true;
    g_native_chat_rebuild_original(chat);
    ++g_chat_layout_revision;
    g_chat_rebuilding = previous;
}

bool ReadNativeInventoryLink(POINT point, wchar_t* name, int capacity, int& slot)
{
    __try
    {
        if (!g_native_inventory_link_supported || !GameIsForeground()) return false;
        auto* ui = *reinterpret_cast<void**>(GameAddress(0x0104c2bcU));
        if (!ui) return false;
        auto* adapter = NativeChatField<void*>(ui, 0x68);
        if (!adapter) return false;
        auto* inventory = NativeChatField<void*>(ui, 0x104);
        if (!inventory) return false;
        // Use the client's cursor call, including the Stats panel's installed
        // inverse-scale mapping. The hit-test entry itself is not scale-aware.
        const auto* cursor_call = reinterpret_cast<const std::uint8_t*>(GameAddress(0x00427975U));
        if (cursor_call && cursor_call[0] == 0xff && cursor_call[1] == 0x15)
        {
            std::uint32_t cursor_slot{};
            std::memcpy(&cursor_slot, cursor_call + 2, sizeof(cursor_slot));
            using ReadCursor = BOOL(WINAPI*)(LPPOINT);
            const auto read_cursor = *reinterpret_cast<ReadCursor*>(cursor_slot);
            POINT native{};
            if (read_cursor && read_cursor(&native) && ScreenToClient(g_game_window, &native))
                point = native;
        }
        // Native adapters use configured UI pixels, which may differ from the
        // Win32 client size even on Windows (for example a resized window).
        RECT client{};
        if (!GetClientRect(g_game_window, &client) || client.right <= 0 || client.bottom <= 0) return false;
        const auto width = *reinterpret_cast<const std::uint32_t*>(GameAddress(0x0167be74U));
        const auto height = *reinterpret_cast<const std::uint32_t*>(GameAddress(0x0167be78U));
        if (!width || !height) return false;
        point.x = ScaleCoordinate(point.x, width, client.right);
        point.y = ScaleCoordinate(point.y, height, client.bottom);
        // Query the native window list now. ui+0x371b4 is cached input state,
        // and has not necessarily been updated when our WndProc receives a click.
        const auto topmost = GameAddress(0x004cc3f3U);
        void* under_pointer{};
        const int x = point.x;
        const int y = point.y;
        __asm
        {
            push 0
            push y
            mov ebx, x
            mov eax, ui
            call topmost
            mov under_pointer, eax
        }
        if (under_pointer != adapter) return false;
        using ItemHit = void*(__thiscall*)(void*, int, int);
        const auto* vtable = *reinterpret_cast<void* const* const*>(adapter);
        auto* hit = reinterpret_cast<ItemHit>(vtable[11])(adapter, point.x, point.y);
        if (!hit) return false;
        const int kind = NativeChatField<int>(hit, 0x10);
        if (kind != 0xbb9 && kind != 0xbba) return false;
        const int control_slot = NativeChatField<int>(hit, 0x14);
        slot = btui::NativeInventoryHitServerSlot(control_slot);
        const auto offset = btui::NativeInventoryNameOffset(control_slot);
        if (slot < 0 || !offset) return false;
        const auto* characters = static_cast<const char*>(inventory) + offset;
        const auto length = BoundedLength(characters, 64);
        if (!length || length >= 64) return false;
        const int converted = MultiByteToWideChar(CP_ACP, 0, characters,
            static_cast<int>(length), name, capacity - 1);
        if (converted <= 0) return false;
        name[converted] = L'\0';
        return true;
    }
    __except (EXCEPTION_EXECUTE_HANDLER) { return false; }
}

// The game draws its own windows over BTUI (DrawSurfaces runs before its UI scene), so where one of them is
// under the pointer the mouse is the game's: a native dialog over a BTUI window must take its clicks. The
// query is the client's own side-effect-free "topmost visible window at this point" (0x4cc3f3, the same
// list walk its click handling does) on the pointer in configured UI pixels, as ReadNativeInventoryLink does.
bool NativeUiWindowAt(POINT point)
{
    __try
    {
        if (!g_native_inventory_link_supported || g_game_window == nullptr) return false;
        auto* ui = *reinterpret_cast<void**>(GameAddress(0x0104c2bcU));
        if (!ui) return false;
        RECT client{};
        if (!GetClientRect(g_game_window, &client) || client.right <= 0 || client.bottom <= 0) return false;
        const auto width = *reinterpret_cast<const std::uint32_t*>(GameAddress(0x0167be74U));
        const auto height = *reinterpret_cast<const std::uint32_t*>(GameAddress(0x0167be78U));
        if (!width || !height) return false;
        const int x = ScaleCoordinate(point.x, width, client.right);
        const int y = ScaleCoordinate(point.y, height, client.bottom);
        const auto topmost = GameAddress(0x004cc3f3U);
        void* under_pointer{};
        __asm
        {
            push 0
            push y
            mov ebx, x
            mov eax, ui
            call topmost
            mov under_pointer, eax
        }
        return under_pointer != nullptr;
    }
    __except (EXCEPTION_EXECUTE_HANDLER) { return false; }
}

// BTUI's hit test for pointer input: nothing where a native window covers the point.
std::optional<HitResult> PointerHitTest(POINT client)
{
    if (NativeUiWindowAt(client)) return std::nullopt;
    return HitTest(client);
}

bool InsertNativeChatItemLink(HWND window, const wchar_t* name, int slot)
{
    if (btui::MakeChatItemLink(name).empty() || !g_registry) return false;
    char utf8[161]{};
    if (WideCharToMultiByte(CP_UTF8, WC_ERR_INVALID_CHARS, name, -1, utf8, 160, nullptr, nullptr) <= 0) return false;
    const auto request = ++g_chat_link_request;
    return g_registry->PublishNativeChatHover(utf8, slot, static_cast<std::int32_t>(request), 0, 0,
        btui::protocol::WindowCommandType::ChatLinkItem);
}

bool TryLinkNativeInventoryItem(HWND window, POINT point)
{
    wchar_t name[161]{};
    int slot{};
    if (!ReadNativeInventoryLink(point, name, static_cast<int>(std::size(name)), slot))
    {
        DebugMessage(L"Native inventory Shift-click: no visible item hit.");
        return false;
    }
    if (g_registry) g_registry->SetFocusedWindow(0);
    g_local_game_input.store(true, std::memory_order_release);
    // Shift-click may start a draft, but never sends it.
    // Open before issuing the asynchronous request so Enter/Escape cancellation
    // still invalidates late replies through g_chat_link_request.
    const bool inserted = OpenNativeChatInput(window) && InsertNativeChatItemLink(window, name, slot);
    DebugMessage(inserted ? L"Native inventory Shift-click: exact item link requested." :
        L"Native inventory Shift-click: draft or link request unavailable.");
    return inserted;
}

bool TryOpenNativeChatLink(bool forward)
{
    if (!g_registry || !GameIsForeground() || !g_native_chat_hover_lifetime.active ||
        g_native_chat_hover.name[0] == '\0') return false;
    POINT pointer{};
    if (!GetCursorPos(&pointer) || !ScreenToClient(g_game_window, &pointer)) return false;
    pointer = NormalizeGameClientPoint(pointer);
    if (!PtInRect(&g_native_chat_hover.bounds, pointer) || HitTest(pointer).has_value()) return false;
    return g_registry->PublishNativeChatHover(g_native_chat_hover.name, forward ? 1 : 0, 0, 0, 0,
        btui::protocol::WindowCommandType::ChatLinkOpen);
}

const float* NativeChatColors(void* text, std::size_t length)
{
    const auto first = NativeChatField<std::uintptr_t>(text, 0x80);
    const auto last = NativeChatField<std::uintptr_t>(text, 0x84);
    if (first == 0 || last < first || last - first != length * 16) return nullptr;
    auto* mesh = NativeChatField<void*>(text, 0x74);
    if (mesh == nullptr) return nullptr;
    auto* geometry = NativeChatField<void*>(mesh, 0x10);
    if (geometry == nullptr) return nullptr;
    auto* data = NativeChatField<void*>(geometry, 0xd4);
    if (data == nullptr) return nullptr;
    return NativeChatField<const float*>(data, 0x28);
}

// Every clickable chat link ("[Label]", brackets included) is drawn in this
// green so players can tell links from plain text at a glance.
constexpr std::array<float, 3> kNativeChatLinkColor{0.35f, 1.0f, 0.35f};

void TintNativeChatRange(void* text, std::size_t length, std::size_t begin, std::size_t end,
    const std::array<float, 3>& rgb)
{
    if (g_native_chat_set_color == 0 || begin >= end || end > length) return;
    const auto* colors = NativeChatColors(text, length);
    if (colors == nullptr) return;
    auto* mesh = NativeChatField<void*>(text, 0x74);
    const float alpha = colors[begin * 16 + 3];
    if (!std::isfinite(alpha) || alpha < 0 || alpha > 1) return;
    const float color[4]{rgb[0], rgb[1], rgb[2], alpha};
    if (colors[begin * 16] == color[0] && colors[begin * 16 + 1] == color[1] &&
        colors[begin * 16 + 2] == color[2]) return;
    const auto setter = g_native_chat_set_color;
    const auto start_index = static_cast<unsigned int>(begin);
    const auto end_index = static_cast<unsigned int>(end);
    // Native SetQuadColors: EBX=mesh, ECX=exclusive end, RGBA and start on
    // the stack. It also marks the color stream dirty for the native renderer.
    __asm
    {
        push ebx
        mov ebx, mesh
        mov ecx, end_index
        push start_index
        lea eax, color
        push [eax + 12]
        push [eax + 8]
        push [eax + 4]
        push [eax]
        call setter
        pop ebx
    }
}

void InspectNativeChat(void* chat)
{
    // Only the control that supplied the hit can invalidate it during redraw.
    // Other chat windows also draw, and must not erase this window's result.
    if (g_native_chat_hover_owner == chat) g_native_chat_hover = {};
    POINT pointer{};
    const bool pointer_available = g_game_window != nullptr &&
        GetForegroundWindow() == g_game_window && GetCursorPos(&pointer) &&
        ScreenToClient(g_game_window, &pointer);
    pointer = NormalizeGameClientPoint(pointer);
    const SIZE viewport = GameViewportSize();
    const btui::ChatCoordinateMap coordinates{
        *reinterpret_cast<const int*>(GameAddress(0x0167be74U)),
        *reinterpret_cast<const int*>(GameAddress(0x0167be78U)),
        viewport.cx, viewport.cy};
    if (!coordinates.Valid()) return;
    const int chat_x = NativeChatField<int>(chat, 4) + NativeChatField<int>(chat, 0x28);
    const int chat_y = NativeChatField<int>(chat, 8) + NativeChatField<int>(chat, 0x2c);
    const auto chat_bounds = coordinates.ToDisplay({chat_x, chat_y,
        chat_x + NativeChatField<int>(chat, 0xc), chat_y + NativeChatField<int>(chat, 0x10)});
    const bool pointer_in_chat = pointer_available && pointer.x >= chat_bounds.left &&
        pointer.y >= chat_bounds.top && pointer.x < chat_bounds.right && pointer.y < chat_bounds.bottom;
    auto* cached_layout = g_chat_layouts.Find(chat);
    if (!cached_layout)
    {
        if (g_chat_layouts.Full()) g_chat_layouts.Clear();
        cached_layout = g_chat_layouts.GetOrInsert(chat);
    }
    auto& layout = *cached_layout;
    auto& rows = layout.rows;
    auto& count = layout.count;
    auto& joined = layout.joined;
    auto& total = layout.total;
    auto& links = layout.links;
    auto& link_tokens = layout.tokens;
    auto& link_count = layout.link_count;
    if (layout.revision != g_chat_layout_revision)
    {
        layout.revision = 0; // Failed/corrupt reads must not leave a reusable layout.
        layout.link_count = 0;
        auto* sentinel = NativeChatField<void*>(chat, 0x78);
        if (sentinel == nullptr) return;
        auto* node = NativeChatField<void*>(sentinel, 0);
        const int visible = std::clamp(NativeChatField<int>(chat, 0x7b4), 0, 128);
        count = 0;
        for (int row = 0; row < visible && node != sentinel && node != nullptr; ++row)
        {
            auto* label = NativeChatField<void*>(node, 8);
            node = NativeChatField<void*>(node, 0);
            if (label == nullptr || !NativeChatField<bool>(label, 0x48)) continue;
            const auto* characters = NativeChatField<const wchar_t*>(label, 0x78);
            if (characters == nullptr) continue;
            std::size_t length = 0;
            while (length < 1024 && characters[length] != 0) ++length;
            if (length == 1024) return;
            rows[count++] = {label, characters, length, 0};
        }
        // The native list runs bottom to top. Its wrapped substrings retain the
        // original whitespace; concatenate in reading order to recover split names.
        total = 0;
        for (int i = count - 1; i >= 0; --i)
        {
            auto& row = rows[i];
            if (total + row.length > joined.size()) return;
            row.start = total;
            std::copy_n(row.characters, row.length, joined.data() + total);
            total += row.length;
        }
        link_count = 0;
        btui::VisitChatItemRanges(std::wstring_view(joined.data(), total),
            [&](const btui::ChatItemRange& range) {
                if (link_count < links.size()) links[link_count++] = range;
            });
        {
            std::scoped_lock lock(g_chat_history_mutex);
            for (int r = 0; r < count && link_count < links.size(); ++r)
            {
                const auto* found = g_chat_label_links.Find(rows[r].label);
                if (!found) continue;
                for (std::size_t n = 0; n < found->count && link_count < links.size(); ++n)
                {
                    const auto& span = found->links[n];
                    const auto begin = static_cast<std::int64_t>(rows[r].start) + span.begin;
                    const auto end = static_cast<std::int64_t>(rows[r].start) + span.end;
                    if (begin < 0 || end > static_cast<std::int64_t>(total) || begin >= end) continue;
                    bool duplicate = false;
                    for (std::size_t prior = 0; prior < link_count; ++prior)
                        if (links[prior].begin == begin && links[prior].end == end &&
                            links[prior].name == std::wstring_view(span.token.data(), 24)) duplicate = true;
                    if (duplicate) continue;
                    link_tokens[link_count] = span.token;
                    links[link_count] = {static_cast<std::size_t>(begin), static_cast<std::size_t>(end),
                        std::wstring_view(link_tokens[link_count].data(), 24)};
                    ++link_count;
                }
            }
        }
        layout.revision = g_chat_layout_revision;
        layout.next_validation = 0;
    }
    if (link_count == 0) return;
    auto& link_colors = layout.colors;
    auto& color_available = layout.color_available;
    const auto now = GetTickCount64();
    const bool refresh = now >= layout.next_validation ||
        layout.validation_revision != g_native_chat_validity.Revision();
    if (!refresh && !pointer_in_chat) return;
    if (refresh)
    {
        color_available.fill(false);
        layout.next_validation = UINT64_MAX;
        for (std::size_t link = 0; link < link_count; ++link)
        {
            const auto& range = links[link];
            char name[161]{};
            const int bytes = WideCharToMultiByte(CP_UTF8, WC_ERR_INVALID_CHARS,
                range.name.data(), static_cast<int>(range.name.size()), name, 160, nullptr, nullptr);
            if (bytes <= 0) continue;
            const bool valid = g_native_chat_validity.Check(name, GetTickCount64(),
                [&](std::uint32_t id) {
                    return g_registry && g_registry->PublishNativeChatHover(name,
                        static_cast<std::int32_t>(id), 0, 0, 0,
                        btui::protocol::WindowCommandType::NativeChatValidate);
                });
            if (!valid) layout.next_validation = now + 2000;
            // The whole "[Label]", brackets included, is tinted so links stand
            // out. An invalid/expired link is restored to the message's own
            // color, read from the first untinted glyph: the opening bracket,
            // else the glyph before it, else the one after the link.
            for (int r = 0; r < count; ++r)
            {
                const auto& opening = rows[r];
                if (range.begin < opening.start || range.begin >= opening.start + opening.length) continue;
                auto* renderer = NativeChatField<void*>(opening.label, 0x70);
                if (!renderer) break;
                const auto* colors = NativeChatColors(renderer, opening.length);
                if (!colors) break;
                if (valid) link_colors[link] = kNativeChatLinkColor;
                else
                {
                    const auto glyph = [&](std::size_t index) {
                        return std::array<float, 3>{colors[index * 16], colors[index * 16 + 1], colors[index * 16 + 2]};
                    };
                    const auto first = range.begin - opening.start;
                    const auto last = std::min(range.end, opening.start + opening.length) - opening.start;
                    auto restore = glyph(first);
                    if (restore == kNativeChatLinkColor && first > 0) restore = glyph(first - 1);
                    if (restore == kNativeChatLinkColor && last < opening.length) restore = glyph(last);
                    if (restore == kNativeChatLinkColor) restore = {1.0f, 1.0f, 1.0f};
                    link_colors[link] = restore;
                }
                color_available[link] = true;
                break;
            }
        }

        // Geometry can be built by the native draw after this probe. Retry
        // tinting until it exists, without revalidating successful references.
        for (std::size_t link = 0; link < link_count; ++link)
            if (!color_available[link]) layout.next_validation = now + 100;
        layout.validation_revision = g_native_chat_validity.Revision();
    }
    for (int i = 0; i < count; ++i)
    {
        const auto& row = rows[i];
        auto* text = NativeChatField<void*>(row.label, 0x70);
        if (text == nullptr) continue;
        const int left = NativeChatField<int>(text, 4) + NativeChatField<int>(text, 0x28);
        const int top = NativeChatField<int>(text, 8) + NativeChatField<int>(text, 0x2c);
        const int height = NativeChatField<int>(row.label, 0x10);
        const auto row_bounds = coordinates.ToDisplay({left, top, left, top + height});
        const bool pointer_in_row = pointer_in_chat && pointer.y >= row_bounds.top && pointer.y < row_bounds.bottom;
        if (!refresh && !pointer_in_row) continue;
        std::array<int, 1025> positions{};
        if (pointer_in_row)
        {
            auto* font = NativeChatField<void*>(text, 0x78);
            if (font == nullptr) continue;
            const float scale = NativeChatField<float>(text, 0xb4);
            if (!std::isfinite(scale) || scale <= 0 || scale > 4) continue;
            const auto* vtable = NativeChatField<std::uintptr_t*>(font, 0);
            // DrawText at 0x51ac52 uses slot 4 for pen advance. Slot 3 gives the
            // bitmap size, which omits spacing and undercounts long chat lines.
            using GlyphAdvance = int(__thiscall*)(void*, unsigned int, float);
            const auto advance = reinterpret_cast<GlyphAdvance>(vtable[4]);
            if (!btui::BuildChatGlyphPositions(std::wstring_view(row.characters, row.length),
                    left, positions.data(), [&](wchar_t character) { return advance(font, character, scale); })) return;
        }
        for (std::size_t link = 0; link < link_count; ++link)
        {
            const auto& range = links[link];
            const auto begin = std::max(range.begin, row.start);
            const auto end = std::min(range.end, row.start + row.length);
            if (begin >= end) continue;
            const auto color_begin = begin;
            const auto color_end = end;
            if (refresh && color_begin < color_end && color_available[link])
                TintNativeChatRange(text, row.length, color_begin - row.start, color_end - row.start, link_colors[link]);
            if (!pointer_in_row) continue;
            const int x1 = positions[begin - row.start], x2 = positions[end - row.start];
            const auto link_bounds = coordinates.ToDisplay({x1, top, x2, top + height});
            if (pointer.x < link_bounds.left || pointer.x >= link_bounds.right) continue;
            NativeChatHover hovered{};
            const int bytes = WideCharToMultiByte(CP_UTF8, WC_ERR_INVALID_CHARS,
                range.name.data(), static_cast<int>(range.name.size()),
                hovered.name, 160, nullptr, nullptr);
            if (bytes <= 0) continue;
            hovered.bounds = {link_bounds.left, link_bounds.top, link_bounds.right, link_bounds.bottom};
            g_native_chat_hover = hovered;
            g_native_chat_hover_owner = chat;
            g_native_chat_hover_lifetime.Confirm(GetTickCount64());
        }
    }
}

// Read native controls only on their own render thread. A stale/corrupt control
// fails closed without propagating an access violation into the game.
void ProbeNativeChat(void* chat)
{
    __try { InspectNativeChat(chat); }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        g_native_chat_hover = {};
        static bool reported = false;
        if (!reported)
        {
            reported = true;
            DebugMessage(L"Native DAoC chat hover probe encountered invalid control data.");
        }
    }
}

void __fastcall NativeChatDrawHook(void* chat, void*)
{
    static bool reported = false;
    if (!reported)
    {
        reported = true;
        DebugMessage(L"Native DAoC chat render hook reached.");
    }
    {
        btui::chat_profile::Scope profile(btui::chat_profile::Kind::Draw);
        if (!btui::chat_profile::Bypass()) ProbeNativeChat(chat);
    }
    g_native_chat_draw_original(chat);
}

void PublishNativeChatHover()
{
    btui::chat_profile::Scope profile(btui::chat_profile::Kind::Publish);
    if (g_registry && g_registry->IsOpen())
    {
        static std::uint64_t next_auth_check{};
        static std::uint32_t auth_generation{};
        const auto now = GetTickCount64();
        if (now >= next_auth_check)
        {
            next_auth_check = now + 250;
            const auto generation = g_registry->GetAccessTokenGeneration();
            if (generation != auth_generation)
            {
                auth_generation = generation;
                g_native_chat_validity.Reset();
            }
        }
        btui::protocol::WindowCommand result{};
        while (g_registry->ConsumeCommand(result, true))
        {
            if (result.type == static_cast<std::uint32_t>(btui::protocol::WindowCommandType::ChatLinkInsert) &&
                std::string_view(result.url).rfind("[btui:", 0) == 0)
            {
                // Item well clicks: every one is answered, in order (one pending chat link would drop all but the last).
                {
                    std::scoped_lock lock(g_chat_link_mutex);
                    g_btui_requests.emplace_back(result.url);
                }
                PostMessageW(g_game_window, kChatLinkInsertMessage, 0, 0);
            }
            else if (result.type == static_cast<std::uint32_t>(btui::protocol::WindowCommandType::ChatLinkInsert))
            {
                {
                    std::scoped_lock lock(g_chat_link_mutex);
                    g_chat_link_insert = result.url;
                    g_chat_link_open_draft = result.x != 0;
                    g_chat_link_insert_request = static_cast<std::uint32_t>(result.y);
                }
                PostMessageW(g_game_window, kChatLinkInsertMessage, 0, 0);
            }
            else g_native_chat_validity.Resolve(result.url, static_cast<std::uint32_t>(result.x), result.width == 1, now);
        }
    }

    if (g_native_chat_hover.name[0] != '\0')
    {
        POINT pointer{};
        const bool available = g_game_window != nullptr &&
            GetForegroundWindow() == g_game_window && GetCursorPos(&pointer) &&
            ScreenToClient(g_game_window, &pointer);
        pointer = NormalizeGameClientPoint(pointer);
        if (!g_native_chat_hover_lifetime.Keep(GetTickCount64(),
                available && PtInRect(&g_native_chat_hover.bounds, pointer),
                available && !HitTest(pointer).has_value())) g_native_chat_hover = {};
    }
    if (std::memcmp(&g_native_chat_hover, &g_native_chat_published, sizeof(NativeChatHover)) != 0 &&
        g_registry && g_registry->IsOpen())
    {
        const auto& rect = g_native_chat_hover.bounds;
        if (g_registry->PublishNativeChatHover(g_native_chat_hover.name, rect.left, rect.top,
                static_cast<std::uint32_t>(rect.right - rect.left),
                static_cast<std::uint32_t>(rect.bottom - rect.top)))
        {
            g_native_chat_published = g_native_chat_hover;
        }
    }
}

// The draw recorder (below) marks where BTUI was drawn in its frame.
bool g_draw_dump_recording{};
std::vector<std::string> g_draw_dump;

// BTUI belongs under the game's own UI, so native windows and the item on the cursor stay on top.
// In the world the native UI is drawn by 0x47e64a -> 0x4cf18f, whose first call (0x575ff7) begins
// the UI scene on the back buffer and sets its 2D transforms; windows, the held item (0x4cf1f2) and
// tooltips follow. BTUI is drawn right after that begin, inside the game's UI scene. This replaces
// "first back-buffer EndScene after the UI update", which flashed: other full back-buffer passes can
// come before the world scene and the world then covered BTUI. Where the UI pass does not run
// (loading screens, character select) BTUI is drawn at every back-buffer EndScene instead.
// With btmod's D3D worker (btui_stats_panel d3d-queue) the game thread only records D3D calls and a
// worker replays them. Any device call from the game thread here (DrawSurfaces' Get*, state block
// Apply) waits in btmod's Sync for the worker while holding the device lock, and the worker waits for
// that lock: the client hung after zoning (#1261). So the game thread only records SetClipPlane with
// a tag index. The bridge's inline hook on the real SetClipPlane, which btmod's replay calls through,
// meets the tag in stream order right after the UI scene's begin and transforms, on whichever thread
// drives the device, swallows it and draws BTUI there. Without the worker the tag arrives at once.
using VoidFn = void(__cdecl*)();
using SetClipPlaneFn = HRESULT(WINAPI*)(IDirect3DDevice9*, DWORD, const float*);
constexpr std::uintptr_t kNativeUiDrawVa = 0x0047e64aU;
constexpr std::uintptr_t kUiSceneBeginVa = 0x00575ff7U;
// Not a real clip plane index (D3D9 has at most 6).
constexpr DWORD kBtuiDrawTag = 0x42545549U;
constexpr DWORD kBtuiOverlayDrawTag = 0x42544f56U;
VoidFn g_native_ui_draw_original{};
VoidFn g_ui_scene_begin_original{};
SetClipPlaneFn g_set_clip_plane_original{};
std::atomic<IDirect3DDevice9*> g_last_device{};
int g_native_ui_depth{};
// Back-buffer EndScenes since BTUI was last drawn in the native UI scene. SetClipPlaneHook and
// EndSceneHook run on the same thread (btmod's worker, or the game thread without it). A world frame
// has two or three (world, UI, sometimes an empty one), so more than 8 means the UI pass stopped
// (loading screen, character select).
// Counted in frames rather than time, so a long frame (a hitch while models load) does not draw BTUI
// a second time at the world's EndScene.
int g_end_scenes_since_ui_draw{1000};
constexpr int kUiPassLostAfterEndScenes = 8;

void __cdecl NativeUiDrawHook()
{
    ++g_native_ui_depth;
    g_native_ui_draw_original();
    --g_native_ui_depth;
    IDirect3DDevice9* const device = g_last_device.load(std::memory_order_acquire);
    if (device == nullptr || g_set_clip_plane_original == nullptr) return;
    static const float kNoPlane[4]{};
    // The tooltip overlay must be composited after the complete native UI pass,
    // including the game's chat window. The tag is recorded on the game thread
    // and replayed by btmod's D3D worker on the device thread when enabled.
    device->SetClipPlane(kBtuiOverlayDrawTag, kNoPlane);
}

void __cdecl UiSceneBeginHook()
{
    g_ui_scene_begin_original();
    IDirect3DDevice9* const device = g_last_device.load(std::memory_order_acquire);
    if (g_native_ui_depth <= 0 || device == nullptr || g_set_clip_plane_original == nullptr) return;
    static const float kNoPlane[4]{};
    device->SetClipPlane(kBtuiDrawTag, kNoPlane);
}

HRESULT WINAPI SetClipPlaneHook(IDirect3DDevice9* device, DWORD index, const float* plane)
{
    if (index != kBtuiDrawTag && index != kBtuiOverlayDrawTag)
        return g_set_clip_plane_original(device, index, plane);
    if (IsPrimaryBackBuffer(device))
    {
        if (index == kBtuiDrawTag)
        {
            if (g_draw_dump_recording) g_draw_dump.push_back("---- BTUI (native UI scene) ----");
            DrawSurfaces(device, SurfaceDrawPass::NonOverlay);
            g_end_scenes_since_ui_draw = 0;
        }
        else DrawSurfaces(device, SurfaceDrawPass::Overlay);
    }
    return D3D_OK;
}

// ---- One-frame draw-call recorder (diagnostics) --------------------------
// Create "btui-drawdump.flag" in the game folder: the next frame's draw calls are written to
// btui-drawdump.txt (method, FVF, primitives, texture size, game1127 return addresses), then the flag
// is removed. Used to find where the game starts drawing its UI, which is where BTUI belongs.
using DrawPrimitiveFn = HRESULT(STDMETHODCALLTYPE*)(IDirect3DDevice9*, D3DPRIMITIVETYPE, UINT, UINT);
using DrawIndexedPrimitiveFn = HRESULT(STDMETHODCALLTYPE*)(IDirect3DDevice9*, D3DPRIMITIVETYPE, INT, UINT, UINT, UINT, UINT);
using DrawPrimitiveUpFn = HRESULT(STDMETHODCALLTYPE*)(IDirect3DDevice9*, D3DPRIMITIVETYPE, UINT, const void*, UINT);
using DrawIndexedPrimitiveUpFn = HRESULT(STDMETHODCALLTYPE*)(IDirect3DDevice9*, D3DPRIMITIVETYPE, UINT, UINT, UINT, const void*, D3DFORMAT, const void*, UINT);
DrawPrimitiveFn g_draw_primitive_original{};
DrawIndexedPrimitiveFn g_draw_indexed_primitive_original{};
DrawPrimitiveUpFn g_draw_primitive_up_original{};
DrawIndexedPrimitiveUpFn g_draw_indexed_primitive_up_original{};
bool g_draw_hooks_installed{};
ULONGLONG g_draw_dump_next_check{};

std::filesystem::path GameFolderPath(const wchar_t* name)
{
    wchar_t path[MAX_PATH]{};
    if (GetModuleFileNameW(GetModuleHandleW(kGameModuleName), path, MAX_PATH) == 0) return {};
    return std::filesystem::path(path).parent_path() / name;
}

void RecordDraw(IDirect3DDevice9* device, const char* method, UINT count)
{
    if (!g_draw_dump_recording || g_draw_dump.size() >= 6000) return;
    void* frames[12]{};
    const USHORT n = CaptureStackBackTrace(1, 12, frames, nullptr);
    const auto game = reinterpret_cast<std::uintptr_t>(GetModuleHandleW(kGameModuleName));
    std::ostringstream line;
    DWORD fvf = 0;
    device->GetFVF(&fvf);
    IDirect3DBaseTexture9* texture = nullptr;
    device->GetTexture(0, &texture);
    std::uint32_t tex_w = 0, tex_h = 0;
    if (texture && texture->GetType() == D3DRTYPE_TEXTURE)
    {
        D3DSURFACE_DESC desc{};
        if (SUCCEEDED(static_cast<IDirect3DTexture9*>(texture)->GetLevelDesc(0, &desc)))
        {
            tex_w = desc.Width;
            tex_h = desc.Height;
        }
    }
    if (texture) texture->Release();
    line << method << " n=" << count << " fvf=0x" << std::hex << fvf << std::dec << " tex=" << tex_w << "x" << tex_h << " at";
    int written = 0;
    for (USHORT i = 0; i < n && written < 4; ++i)
    {
        const auto address = reinterpret_cast<std::uintptr_t>(frames[i]);
        if (game != 0 && address >= game && address < game + 0x2000000)
        {
            line << " 0x" << std::hex << (address - game + kGameImageBase) << std::dec;
            ++written;
        }
    }
    g_draw_dump.push_back(line.str());
}

HRESULT STDMETHODCALLTYPE DrawPrimitiveHook(IDirect3DDevice9* d, D3DPRIMITIVETYPE t, UINT start, UINT count)
{
    RecordDraw(d, "DP", count);
    return g_draw_primitive_original(d, t, start, count);
}
HRESULT STDMETHODCALLTYPE DrawIndexedPrimitiveHook(IDirect3DDevice9* d, D3DPRIMITIVETYPE t, INT base, UINT min, UINT vertices, UINT start, UINT count)
{
    RecordDraw(d, "DIP", count);
    return g_draw_indexed_primitive_original(d, t, base, min, vertices, start, count);
}
HRESULT STDMETHODCALLTYPE DrawPrimitiveUpHook(IDirect3DDevice9* d, D3DPRIMITIVETYPE t, UINT count, const void* data, UINT stride)
{
    RecordDraw(d, "DPUP", count);
    return g_draw_primitive_up_original(d, t, count, data, stride);
}
HRESULT STDMETHODCALLTYPE DrawIndexedPrimitiveUpHook(IDirect3DDevice9* d, D3DPRIMITIVETYPE t, UINT min, UINT vertices, UINT count, const void* indices, D3DFORMAT format, const void* data, UINT stride)
{
    RecordDraw(d, "DIPUP", count);
    return g_draw_indexed_primitive_up_original(d, t, min, vertices, count, indices, format, data, stride);
}

void InstallDrawRecorder(IDirect3DDevice9* device)
{
    if (g_draw_hooks_installed) return;
    g_draw_hooks_installed = true;
    void** vtable = *reinterpret_cast<void***>(device);
    const bool ok =
        MH_CreateHook(vtable[81], reinterpret_cast<void*>(&DrawPrimitiveHook), reinterpret_cast<void**>(&g_draw_primitive_original)) == MH_OK &&
        MH_CreateHook(vtable[82], reinterpret_cast<void*>(&DrawIndexedPrimitiveHook), reinterpret_cast<void**>(&g_draw_indexed_primitive_original)) == MH_OK &&
        MH_CreateHook(vtable[83], reinterpret_cast<void*>(&DrawPrimitiveUpHook), reinterpret_cast<void**>(&g_draw_primitive_up_original)) == MH_OK &&
        MH_CreateHook(vtable[84], reinterpret_cast<void*>(&DrawIndexedPrimitiveUpHook), reinterpret_cast<void**>(&g_draw_indexed_primitive_up_original)) == MH_OK &&
        MH_EnableHook(vtable[81]) == MH_OK && MH_EnableHook(vtable[82]) == MH_OK &&
        MH_EnableHook(vtable[83]) == MH_OK && MH_EnableHook(vtable[84]) == MH_OK;
    DebugMessage(ok ? L"Draw recorder hooks installed." : L"Draw recorder hooks unavailable.");
}

int g_draw_dump_scenes{};
void DrawRecorderFrame(IDirect3DDevice9* device)
{
    if (g_draw_dump_recording && ++g_draw_dump_scenes < 4) return;
    if (g_draw_dump_recording)
    {
        g_draw_dump_scenes = 0;
        g_draw_dump_recording = false;
        std::ofstream out(GameFolderPath(L"btui-drawdump.txt"), std::ios::trunc);
        for (const auto& line : g_draw_dump) out << line << '\n';
        g_draw_dump.clear();
        std::error_code error;
        std::filesystem::remove(GameFolderPath(L"btui-drawdump.flag"), error);
        DebugMessage(L"Draw dump written.");
        return;
    }
    const ULONGLONG now = GetTickCount64();
    if (now < g_draw_dump_next_check) return;
    g_draw_dump_next_check = now + 1000;
    std::error_code error;
    if (!std::filesystem::exists(GameFolderPath(L"btui-drawdump.flag"), error)) return;
    InstallDrawRecorder(device);
    g_draw_dump.clear();
    g_draw_dump_recording = true;
}

HRESULT WINAPI EndSceneHook(IDirect3DDevice9* device)
{
    EnsureWindowHook(device);
    if (g_draw_dump_recording && !IsPrimaryBackBuffer(device)) g_draw_dump.push_back("---- EndScene (other target) ----");
    if (IsPrimaryBackBuffer(device))
    {
#ifdef BTUI_CHAT_PROFILE
        btui::chat_profile::Frame();
#endif
        g_last_device.store(device, std::memory_order_release);
        // In the world BTUI is drawn inside the native UI scene (SetClipPlaneHook).
        if (g_end_scenes_since_ui_draw <= kUiPassLostAfterEndScenes) ++g_end_scenes_since_ui_draw;
        const bool ui_pass_active = g_end_scenes_since_ui_draw <= kUiPassLostAfterEndScenes;
        if (!ui_pass_active)
        {
            if (g_draw_dump_recording) g_draw_dump.push_back("---- BTUI ----");
            DrawSurfaces(device);
        }
        if (g_draw_dump_recording) g_draw_dump.push_back("---- EndScene ----");
        DrawRecorderFrame(device);
        PublishNativeChatHover();
    }
    return g_end_scene_original(device);
}

HRESULT WINAPI ResetHook(IDirect3DDevice9* device, D3DPRESENT_PARAMETERS* parameters)
{
    {
        std::scoped_lock lock(g_windows_mutex);
        for (auto& [_, window] : g_windows)
        {
            if (window->texture != nullptr)
            {
                window->texture->Release();
                window->texture = nullptr;
                window->texture_dynamic = false;
                window->texture_width = 0;
                window->texture_height = 0;
            }
        }
        if (g_overlay_vertex_buffer != nullptr)
        {
            g_overlay_vertex_buffer->Release();
            g_overlay_vertex_buffer = nullptr;
        }
        if (g_overlay_state_block != nullptr)
        {
            g_overlay_state_block->Release();
            g_overlay_state_block = nullptr;
        }
    }
    return g_reset_original(device, parameters);
}

HRESULT STDMETHODCALLTYPE GetDeviceStateHook(
    IDirectInputDevice7A* device,
    DWORD bytes,
    LPVOID data)
{
    const HRESULT result = g_get_device_state_original(device, bytes, data);
    // DAoC polls the system keyboard through DirectInput independently of its
    // window procedure. Swallowing WM_KEYDOWN therefore is not enough: blank
    // the standard 256-byte keyboard state while a CEF text field owns input.
    if (SUCCEEDED(result) && data != nullptr && bytes == 256U &&
        KeyboardCaptureActive())
    {
        std::memset(data, 0, bytes);
    }
    return result;
}

bool IsMouseVirtualKey(int key)
{
    return key >= VK_LBUTTON && key <= VK_XBUTTON2;
}

// A mouse button pressed on a BTUI window is BTUI's. DAoC also polls the buttons itself (its UI
// mouse handler 0x4c3d0b reads GetAsyncKeyState), and a press it sees there is a click on whatever
// lies behind the window: with an item on the game's cursor that drops it into the world - over
// your own figure it is equipped (slot 600) - and the BTUI click then finds the cursor empty. So
// while the pointer is over a BTUI window, or a press began on one, the game sees the buttons up.
bool MouseOwnedByBtui()
{
    if (NativeInterfaceHidden()) return false;
    return g_hover_window.load(std::memory_order_acquire) != 0U ||
        g_pointer_window.load(std::memory_order_acquire) != 0U;
}

SHORT WINAPI GetAsyncKeyStateHook(int key)
{
    if (KeyboardCaptureActive() && !IsMouseVirtualKey(key)) return 0;
    if (IsMouseVirtualKey(key) && MouseOwnedByBtui()) return 0;
    return g_get_async_key_state_original(key);
}

SHORT WINAPI GetKeyStateHook(int key)
{
    if (KeyboardCaptureActive() && !IsMouseVirtualKey(key)) return 0;
    if (IsMouseVirtualKey(key) && MouseOwnedByBtui()) return 0;
    return g_get_key_state_original(key);
}

BOOL WINAPI GetKeyboardStateHook(PBYTE state)
{
    const BOOL result = g_get_keyboard_state_original(state);
    if (result != FALSE && state != nullptr && KeyboardCaptureActive())
    {
        // Preserve VK_LBUTTON through VK_XBUTTON2; those bytes are mouse state,
        // despite sharing the virtual-key table with keyboard keys.
        std::memset(state + VK_BACK, 0, 256U - VK_BACK);
    }
    if (result != FALSE && state != nullptr && MouseOwnedByBtui())
    {
        for (int key = VK_LBUTTON; key <= VK_XBUTTON2; ++key)
            if (key != VK_CANCEL) state[key] = 0;
    }
    return result;
}

// The bridge's own reads of the real buttons (window drags), past the hooks above.
SHORT RealAsyncKeyState(int key)
{
    return g_get_async_key_state_original ? g_get_async_key_state_original(key) : GetAsyncKeyState(key);
}

bool IsKeyboardDevice(IDirectInputDevice7A* device)
{
    DIDEVICEINSTANCEA info{};
    info.dwSize = sizeof(info);
    return device != nullptr && SUCCEEDED(device->GetDeviceInfo(&info)) &&
        GET_DIDEVICE_TYPE(info.dwDevType) == DIDEVTYPE_KEYBOARD;
}

HRESULT STDMETHODCALLTYPE GetDeviceDataHook(
    IDirectInputDevice7A* device,
    DWORD object_data_size,
    LPDIDEVICEOBJECTDATA object_data,
    LPDWORD event_count,
    DWORD flags)
{
    const bool keyboard = IsKeyboardDevice(device);
    const bool capture = KeyboardCaptureActive();
    if (!keyboard)
    {
        return g_get_device_data_original(
            device, object_data_size, object_data, event_count, flags);
    }

    const bool peek = (flags & DIGDD_PEEK) != 0U;
    const bool drain_events = btui::ShouldDrainKeyboardData(
        capture, object_data != nullptr, peek);
    const DWORD requested_event_count = event_count != nullptr ? *event_count : 0U;
    const HRESULT result = g_get_device_data_original(
        device, object_data_size, object_data, event_count,
        drain_events ? flags & ~DIGDD_PEEK : flags);
    if (SUCCEEDED(result) && capture && event_count != nullptr)
    {
        // Do not discard key-up events. DAoC may already have observed the
        // corresponding key-down before CEF acquired keyboard ownership; if
        // we consume the later key-up as well, DAoC's internal key state can
        // remain stuck after capture ends.
        if (object_data != nullptr)
        {
            DWORD write_index = 0U;
            for (DWORD read_index = 0U; read_index < *event_count; ++read_index)
            {
                const DIDEVICEOBJECTDATA& event = object_data[read_index];
                const bool key_up = (event.dwData & 0x80U) == 0U;
                if (key_up) object_data[write_index++] = event;
            }
            *event_count = write_index;
        }
        else
        {
            // There is no event buffer to filter, so preserve the existing
            // behavior for callers that only use the count.
            *event_count = 0U;
        }
    }

    // Wine's buffered DirectInput keyboard queue can lose an event when input
    // arrives faster than DAoC drains it. A lost key-up leaves the client's
    // event-driven key state latched indefinitely. Reconcile the events that
    // DAoC actually consumes with DirectInput's current physical state and
    // append any missing releases. Waiting for a free slot makes this safe even
    // when the returned buffer was completely full at the point it overflowed.
    const bool events_consumed = drain_events;
    if (SUCCEEDED(result) && event_count != nullptr && events_consumed)
    {
        std::scoped_lock lock(g_direct_input_keyboard_mutex);
        if (object_data != nullptr)
        {
            for (DWORD index = 0U; index < *event_count; ++index)
            {
                const DIDEVICEOBJECTDATA& event = object_data[index];
                if (event.dwOfs < g_direct_input_keys_delivered_down.size())
                {
                    g_direct_input_keys_delivered_down[event.dwOfs] =
                        (event.dwData & 0x80U) != 0U;
                }
            }
        }

        std::array<std::uint8_t, 256> physical_state{};
        if (SUCCEEDED(g_get_device_state_original(
                device,
                static_cast<DWORD>(physical_state.size()),
                physical_state.data())))
        {
            for (DWORD key = 0U;
                key < physical_state.size() && *event_count < requested_event_count;
                ++key)
            {
                if (!g_direct_input_keys_delivered_down[key] ||
                    (physical_state[key] & 0x80U) != 0U)
                {
                    continue;
                }

                DIDEVICEOBJECTDATA release{};
                release.dwOfs = key;
                release.dwData = 0U;
                release.dwTimeStamp = GetTickCount();
                // A NULL rgdod is valid for DirectInput flush/count calls. In
                // that case the queue has already consumed the event, but
                // there is nowhere to return our repair. Keep the tracked
                // down state until a normal buffered read gives us a slot for
                // the synthetic release.
                if (object_data == nullptr) continue;
                object_data[(*event_count)++] = release;
                g_direct_input_keys_delivered_down[key] = false;
            }
        }
    }
    return capture && SUCCEEDED(result) ? DI_OK : result;
}

bool FindDirectInputHookTargets(
    void** get_device_state_target,
    void** get_device_data_target)
{
    const HMODULE dinput_module = GetModuleHandleW(L"dinput.dll");
    if (dinput_module == nullptr) return false;
    const auto create_direct_input = reinterpret_cast<DirectInputCreateExFn>(
        GetProcAddress(dinput_module, "DirectInputCreateEx"));
    if (create_direct_input == nullptr) return false;
    IDirectInput7A* direct_input{};
    const HRESULT create_result = create_direct_input(
        GetModuleHandleW(nullptr),
        DIRECTINPUT_VERSION,
        IID_IDirectInput7A,
        reinterpret_cast<void**>(&direct_input),
        nullptr);
    if (FAILED(create_result) || direct_input == nullptr) return false;

    IDirectInputDevice7A* keyboard{};
    const HRESULT device_result = direct_input->CreateDeviceEx(
        GUID_SysKeyboard,
        IID_IDirectInputDevice7A,
        reinterpret_cast<void**>(&keyboard),
        nullptr);
    bool success = false;
    if (SUCCEEDED(device_result) && keyboard != nullptr)
    {
        void** vtable = *reinterpret_cast<void***>(keyboard);
        *get_device_state_target = vtable[kGetDeviceStateVtableIndex];
        *get_device_data_target = vtable[kGetDeviceDataVtableIndex];
        success = *get_device_state_target != nullptr &&
            *get_device_data_target != nullptr;
        keyboard->Release();
    }
    direct_input->Release();
    return success;
}

bool FindHookTargets(void** reset_target, void** end_scene_target)
{
    const HMODULE d3d9_module = GetModuleHandleW(L"d3d9.dll");
    if (d3d9_module == nullptr) return false;
    const auto create_d3d9 = reinterpret_cast<decltype(&Direct3DCreate9)>(
        GetProcAddress(d3d9_module, "Direct3DCreate9"));
    if (create_d3d9 == nullptr) return false;

    WNDCLASSW window_class{};
    window_class.lpfnWndProc = DefWindowProcW;
    window_class.hInstance = g_module;
    window_class.lpszClassName = kDummyWindowClass;
    RegisterClassW(&window_class);
    const HWND window = CreateWindowExW(
        0, kDummyWindowClass, L"", WS_OVERLAPPED, 0, 0, 1, 1,
        nullptr, nullptr, g_module, nullptr);
    if (window == nullptr)
    {
        UnregisterClassW(kDummyWindowClass, g_module);
        return false;
    }

    IDirect3D9* direct3d = create_d3d9(D3D_SDK_VERSION);
    if (direct3d == nullptr)
    {
        DestroyWindow(window);
        UnregisterClassW(kDummyWindowClass, g_module);
        return false;
    }

    D3DPRESENT_PARAMETERS parameters{};
    parameters.BackBufferWidth = 1;
    parameters.BackBufferHeight = 1;
    parameters.BackBufferFormat = D3DFMT_UNKNOWN;
    parameters.BackBufferCount = 1;
    parameters.SwapEffect = D3DSWAPEFFECT_DISCARD;
    parameters.hDeviceWindow = window;
    parameters.Windowed = TRUE;
    parameters.PresentationInterval = D3DPRESENT_INTERVAL_IMMEDIATE;

    IDirect3DDevice9* device{};
    constexpr std::array<D3DDEVTYPE, 3> device_types{
        D3DDEVTYPE_HAL, D3DDEVTYPE_REF, D3DDEVTYPE_NULLREF};
    for (const D3DDEVTYPE type : device_types)
    {
        if (SUCCEEDED(direct3d->CreateDevice(
                D3DADAPTER_DEFAULT,
                type,
                window,
                D3DCREATE_SOFTWARE_VERTEXPROCESSING,
                &parameters,
                &device)))
        {
            break;
        }
    }

    bool success = false;
    if (device != nullptr)
    {
        void** vtable = *reinterpret_cast<void***>(device);
        *reset_target = vtable[kResetVtableIndex];
        *end_scene_target = vtable[kEndSceneVtableIndex];
        g_set_clip_plane_target = vtable[55];  // SetClipPlane
        success = *reset_target != nullptr && *end_scene_target != nullptr;
        device->Release();
    }
    direct3d->Release();
    DestroyWindow(window);
    UnregisterClassW(kDummyWindowClass, g_module);
    return success;
}

bool InstallHooks()
{
    if (!FindHookTargets(&g_reset_target, &g_end_scene_target))
    {
        DebugMessage(L"Could not resolve D3D9 hook targets.");
        return false;
    }
    const MH_STATUS initialized = MH_Initialize();
    if (initialized != MH_OK && initialized != MH_ERROR_ALREADY_INITIALIZED)
    {
        DebugMessage(L"MH_Initialize failed.");
        return false;
    }
    const auto chat_draw = GameAddress(0x0050a83eU);
    // Leave ChatTab's action/drop handler untouched: it implements the game's
    // normal item parsing into chat. Exact snapshot links use Shift-click.
    const auto split_chat = GameAddress(0x0050b03cU);
    const auto rebuild_chat = GameAddress(0x0050ade6U);
    const auto label_text = GameAddress(0x00513eccU);
    constexpr std::array<std::uint8_t, 8> split_signature{0x55, 0x8b, 0xec, 0xb8, 0x08, 0x14, 0x00, 0x00};
    constexpr std::array<std::uint8_t, 6> rebuild_signature{0x55, 0x8b, 0xec, 0x83, 0xec, 0x48};
    constexpr std::array<std::uint8_t, 6> label_signature{0x83, 0xf9, 0xff, 0x8b, 0x47, 0x74};
    if (split_chat && rebuild_chat && label_text &&
        std::memcmp(reinterpret_cast<void*>(split_chat), split_signature.data(), split_signature.size()) == 0 &&
        std::memcmp(reinterpret_cast<void*>(rebuild_chat), rebuild_signature.data(), rebuild_signature.size()) == 0 &&
        std::memcmp(reinterpret_cast<void*>(label_text), label_signature.data(), label_signature.size()) == 0 &&
        MH_CreateHook(reinterpret_cast<void*>(split_chat), &NativeChatSplitHook, &g_native_chat_split_original) == MH_OK &&
        MH_CreateHook(reinterpret_cast<void*>(rebuild_chat), &NativeChatRebuildHook,
            reinterpret_cast<void**>(&g_native_chat_rebuild_original)) == MH_OK &&
        MH_CreateHook(reinterpret_cast<void*>(label_text), &NativeChatLabelTextHook, &g_native_chat_label_text_original) == MH_OK &&
        MH_EnableHook(reinterpret_cast<void*>(label_text)) == MH_OK &&
        MH_EnableHook(reinterpret_cast<void*>(rebuild_chat)) == MH_OK &&
        MH_EnableHook(reinterpret_cast<void*>(split_chat)) == MH_OK)
        DebugMessage(L"Native chat link labels enabled: references retained in history metadata.");
    else
    {
        for (auto address : {split_chat, rebuild_chat, label_text})
            if (address) MH_RemoveHook(reinterpret_cast<void*>(address));
        DebugMessage(L"Native chat link layout unavailable; encoded references remain visible.");
    }
    const auto inventory_hit = GameAddress(0x00543a18U);
    constexpr std::array<std::uint8_t, 6> kInventoryHitSignature{0x8b, 0x51, 0x30, 0x56, 0x57, 0xeb};
    g_native_inventory_link_supported = inventory_hit != 0 &&
        std::memcmp(reinterpret_cast<void*>(inventory_hit), kInventoryHitSignature.data(),
            kInventoryHitSignature.size()) == 0;
    constexpr std::array<std::uint8_t, 6> kWindowHitSignature{0x55, 0x8b, 0xec, 0x51, 0x51, 0x80};
    const auto window_hit = GameAddress(0x004cc3f3U);
    g_native_inventory_link_supported = g_native_inventory_link_supported && window_hit != 0 &&
        std::memcmp(reinterpret_cast<void*>(window_hit), kWindowHitSignature.data(), kWindowHitSignature.size()) == 0;
    const auto set_chat_color = GameAddress(0x00517cf3U);
    constexpr std::array<std::uint8_t, 9> kChatColorSignature{
        0x8b, 0x43, 0x10, 0x8b, 0x80, 0xd4, 0x00, 0x00, 0x00};
    if (set_chat_color != 0 && std::memcmp(reinterpret_cast<void*>(set_chat_color),
            kChatColorSignature.data(), kChatColorSignature.size()) == 0)
        g_native_chat_set_color = set_chat_color;
    constexpr std::array<std::uint8_t, 9> kChatDrawSignature{
        0x56, 0x8b, 0xf1, 0x8b, 0x8e, 0xa8, 0x06, 0x00, 0x00};
    const auto text_draw = GameAddress(0x00513c1cU);
    constexpr std::array<std::uint8_t, 5> kTextDrawSignature{0x8b, 0x49, 0x70, 0x85, 0xc9};
    if (chat_draw != 0 && text_draw != 0 &&
        std::memcmp(reinterpret_cast<void*>(chat_draw), kChatDrawSignature.data(), kChatDrawSignature.size()) == 0 &&
        std::memcmp(reinterpret_cast<void*>(text_draw), kTextDrawSignature.data(), kTextDrawSignature.size()) == 0 &&
        MH_CreateHook(reinterpret_cast<void*>(chat_draw), reinterpret_cast<void*>(&NativeChatDrawHook),
            reinterpret_cast<void**>(&g_native_chat_draw_original)) == MH_OK)
    {
        // Hooks are enabled individually below; creating a trampoline alone
        // does not redirect the game's calls to NativeChatDrawHook.
        if (MH_EnableHook(reinterpret_cast<void*>(chat_draw)) == MH_OK)
            DebugMessage(L"Native DAoC chat item hover enabled.");
        else
        {
            MH_RemoveHook(reinterpret_cast<void*>(chat_draw));
            g_native_chat_draw_original = nullptr;
            DebugMessage(L"Could not enable native DAoC chat item hover hook.");
        }
    }
    else
        DebugMessage(L"Native DAoC chat item hover unavailable: unsupported client instructions.");
    {
        // 0x47e64a: cmp [0x104c2bc],0 / je / push ebx / push 38h / call 0x731263 / mov ebx,[0x104c2bc]
        // 0x575ff7: push ecx / mov ecx,[0x167be58] / mov eax,[ecx] / push esi / call [eax+0BCh]
        constexpr std::array<std::uint8_t, 12> kNativeUiDrawSignature{
            0x83, 0x3d, 0xbc, 0xc2, 0x04, 0x01, 0x00, 0x74, 0x15, 0x53, 0x6a, 0x38};
        constexpr std::array<std::uint8_t, 12> kUiSceneBeginSignature{
            0x51, 0x8b, 0x0d, 0x58, 0xbe, 0x67, 0x01, 0x8b, 0x01, 0x56, 0xff, 0x90};
        const auto native_ui_draw = GameAddress(kNativeUiDrawVa);
        const auto ui_scene_begin = GameAddress(kUiSceneBeginVa);
        if (native_ui_draw != 0 && ui_scene_begin != 0 &&
            std::memcmp(reinterpret_cast<void*>(native_ui_draw), kNativeUiDrawSignature.data(),
                kNativeUiDrawSignature.size()) == 0 &&
            std::memcmp(reinterpret_cast<void*>(ui_scene_begin), kUiSceneBeginSignature.data(),
                kUiSceneBeginSignature.size()) == 0 &&
            MH_CreateHook(reinterpret_cast<void*>(native_ui_draw), reinterpret_cast<void*>(&NativeUiDrawHook),
                reinterpret_cast<void**>(&g_native_ui_draw_original)) == MH_OK &&
            MH_CreateHook(reinterpret_cast<void*>(ui_scene_begin), reinterpret_cast<void*>(&UiSceneBeginHook),
                reinterpret_cast<void**>(&g_ui_scene_begin_original)) == MH_OK &&
            g_set_clip_plane_target != nullptr &&
            MH_CreateHook(g_set_clip_plane_target, reinterpret_cast<void*>(&SetClipPlaneHook),
                reinterpret_cast<void**>(&g_set_clip_plane_original)) == MH_OK &&
            MH_EnableHook(g_set_clip_plane_target) == MH_OK &&
            MH_EnableHook(reinterpret_cast<void*>(native_ui_draw)) == MH_OK &&
            MH_EnableHook(reinterpret_cast<void*>(ui_scene_begin)) == MH_OK)
            DebugMessage(L"BTUI drawn under the native UI.");
        else
            DebugMessage(L"Native UI scene hooks unavailable: BTUI drawn over the native UI.");
    }
    if (MH_CreateHook(
            g_reset_target,
            reinterpret_cast<void*>(&ResetHook),
            reinterpret_cast<void**>(&g_reset_original)) != MH_OK ||
        MH_CreateHook(
            g_end_scene_target,
            reinterpret_cast<void*>(&EndSceneHook),
            reinterpret_cast<void**>(&g_end_scene_original)) != MH_OK)
    {
        DebugMessage(L"Could not create D3D9 hooks.");
        return false;
    }
    const std::uintptr_t native_clear_key = GameAddress(kNativeClearKeyVa);
    const std::uintptr_t native_clear_key_call_site =
        GameAddress(kNativeClearKeyCallSiteVa);
    constexpr std::array<std::uint8_t, 5> kExpectedClearKeyCall = {
        0xe8, 0xc7, 0x2c, 0x00, 0x00,
    };
    std::array<std::uint8_t, 5> clear_key_call_patch{0xe8};
    const std::int32_t clear_key_call_delta = static_cast<std::int32_t>(
        reinterpret_cast<std::uintptr_t>(&NativeClearKeyHook) -
        (native_clear_key_call_site + clear_key_call_patch.size()));
    std::memcpy(clear_key_call_patch.data() + 1U,
        &clear_key_call_delta, sizeof(clear_key_call_delta));
    g_native_clear_key_original = reinterpret_cast<void*>(native_clear_key);
    if (native_clear_key == 0U || native_clear_key_call_site == 0U ||
        std::memcmp(reinterpret_cast<const void*>(native_clear_key_call_site),
            kExpectedClearKeyCall.data(), kExpectedClearKeyCall.size()) != 0 ||
        !WriteGameMemory(reinterpret_cast<void*>(native_clear_key_call_site),
            clear_key_call_patch.data(), clear_key_call_patch.size()))
    {
        DebugMessage(L"Could not install DAoC native pre-clear action hook.");
        g_native_clear_key_original = nullptr;
        return false;
    }
    DebugMessage(L"DAoC native action evaluation hook installed.");
    const HMODULE user32 = GetModuleHandleW(L"user32.dll");
    void* get_async_key_state = user32 != nullptr
        ? reinterpret_cast<void*>(GetProcAddress(user32, "GetAsyncKeyState"))
        : nullptr;
    void* get_key_state = user32 != nullptr
        ? reinterpret_cast<void*>(GetProcAddress(user32, "GetKeyState"))
        : nullptr;
    void* get_keyboard_state = user32 != nullptr
        ? reinterpret_cast<void*>(GetProcAddress(user32, "GetKeyboardState"))
        : nullptr;
    if (get_async_key_state == nullptr || get_key_state == nullptr ||
        get_keyboard_state == nullptr ||
        MH_CreateHook(
            get_async_key_state,
            reinterpret_cast<void*>(&GetAsyncKeyStateHook),
            reinterpret_cast<void**>(&g_get_async_key_state_original)) != MH_OK ||
        MH_CreateHook(
            get_key_state,
            reinterpret_cast<void*>(&GetKeyStateHook),
            reinterpret_cast<void**>(&g_get_key_state_original)) != MH_OK ||
        MH_CreateHook(
            get_keyboard_state,
            reinterpret_cast<void*>(&GetKeyboardStateHook),
            reinterpret_cast<void**>(&g_get_keyboard_state_original)) != MH_OK ||
        MH_EnableHook(get_async_key_state) != MH_OK ||
        MH_EnableHook(get_key_state) != MH_OK ||
        MH_EnableHook(get_keyboard_state) != MH_OK)
    {
        DebugMessage(L"Could not install USER32 keyboard polling hooks.");
    }
    else
    {
        DebugMessage(L"USER32 keyboard polling filters installed.");
    }
    if (FindDirectInputHookTargets(
            &g_get_device_state_target,
            &g_get_device_data_target))
    {
        if (MH_CreateHook(
                g_get_device_state_target,
                reinterpret_cast<void*>(&GetDeviceStateHook),
                reinterpret_cast<void**>(&g_get_device_state_original)) != MH_OK ||
            MH_CreateHook(
                g_get_device_data_target,
                reinterpret_cast<void*>(&GetDeviceDataHook),
                reinterpret_cast<void**>(&g_get_device_data_original)) != MH_OK ||
            MH_EnableHook(g_get_device_state_target) != MH_OK ||
            MH_EnableHook(g_get_device_data_target) != MH_OK)
        {
            DebugMessage(L"Could not install DirectInput keyboard hook.");
            g_get_device_state_target = nullptr;
            g_get_device_data_target = nullptr;
        }
        else
        {
            DebugMessage(L"DirectInput keyboard state and event filtering installed.");
        }
    }
    else
    {
        DebugMessage(L"Could not resolve DirectInput keyboard hook target.");
    }
    if (MH_EnableHook(g_reset_target) != MH_OK ||
        MH_EnableHook(g_end_scene_target) != MH_OK)
    {
        DebugMessage(L"Could not enable D3D9 hooks.");
        return false;
    }
    const auto dispatch = GameAddress(0x00410556U);
    const auto* dispatch_prefix = reinterpret_cast<const std::uint8_t*>(dispatch);
    if (dispatch && dispatch_prefix[0] == 0xb8U && dispatch_prefix[5] == 0xe8U &&
        *reinterpret_cast<const std::uint32_t*>(dispatch_prefix + 1) == GameAddress(0x0079693cU) &&
        MH_CreateHook(reinterpret_cast<void*>(dispatch),
            reinterpret_cast<void*>(&SpecGameDispatch),
            reinterpret_cast<void**>(&g_original_game_dispatch)) == MH_OK &&
        MH_EnableHook(reinterpret_cast<void*>(dispatch)) == MH_OK)
        g_spec_dispatch_installed.store(true);
    else
        DebugMessage(L"Live spec swap packet barrier unavailable; swaps will be refused.");
    DebugMessage(L"D3D9 BTUI hooks installed.");
    // The bridge owns native DAoC chat paste on both Windows and Wine. Keeping
    // the hook here gives both platforms the same chat-state and input path.
    StartClipboardPaste();
    return true;
}

DWORD WINAPI InitializeBridge(void*)
{
    btui::chat_profile::Start(g_module);
    DebugMessage(L"Bridge initialization started.");
    for (DWORD attempt = 0; attempt < 600; ++attempt)
    {
        EnsureRegistry();
        if (GetModuleHandleW(kGameModuleName) != nullptr &&
            GetModuleHandleW(L"d3d9.dll") != nullptr)
        {
            if (!EnsureNameplateTableCapacity())
                DebugMessage(L"Could not expand the DAoC nameplate table.");
            if (!InstallBridgeKeyboardLabels())
                DebugMessage(L"Could not install Blackthorn /keyboard labels.");
            else
                DebugMessage(L"Blackthorn /keyboard labels installed.");
            if (!InstallHooks()) return 1U;

            // Discovery and mapping opens stay off DAoC's render thread. The
            // registry supports windows being added and removed while playing.
            while (!EnsureRegistry())
            {
                Sleep(500);
            }
            StartProfileIniWorker();
            while (GetModuleHandleW(kGameModuleName) != nullptr)
            {
                EnsureBridgeKeyboardDisplayOrder();
                if (g_registry) g_registry->TickBridgeHeartbeat();
                RefreshNameplateRequest();
                if (!g_profile_ini_worker_started.load(std::memory_order_acquire))
                {
                    std::scoped_lock lock(g_windows_mutex);
                    RefreshProfileIniRequest();
                }
                RefreshLiveChatCache();
                RefreshWindows();
                Sleep(250);
            }
            return 0U;
        }
        Sleep(100);
    }
    DebugMessage(L"Timed out waiting for game1127.dll and d3d9.dll.");
    return 2U;
}

void StartBridgeOnce()
{
    if (g_bridge_started.exchange(true, std::memory_order_acq_rel)) return;
    const HANDLE thread = CreateThread(nullptr, 0, InitializeBridge, nullptr, 0, nullptr);
    if (thread != nullptr)
    {
        CloseHandle(thread);
        return;
    }
    g_bridge_started.store(false, std::memory_order_release);
}
} // namespace

extern "C" __declspec(dllexport) LRESULT CALLBACK BtuiWineHookProc(
    int code, WPARAM w_param, LPARAM l_param)
{
    // A cross-process Windows hook is Wine's safe DLL-loading mechanism. Pin
    // the bridge before the injector removes its temporary hook, then start
    // normal bridge initialization exactly once inside the game process.
    HMODULE pinned{};
    GetModuleHandleExW(
        GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_PIN,
        reinterpret_cast<LPCWSTR>(&BtuiWineHookProc),
        &pinned);
    StartBridgeOnce();
    return CallNextHookEx(nullptr, code, w_param, l_param);
}

// Called by the startup stub in a permanently patched game. Keeping this
// explicit preserves the Wine hook injector's pin-before-start behavior while
// allowing a normally loaded bridge to initialize without remote injection.
extern "C" __declspec(dllexport) void WINAPI BtuiStartBridge()
{
    StartBridgeOnce();
}

BOOL WINAPI DllMain(HINSTANCE module, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        g_module = module;
        DisableThreadLibraryCalls(module);
        // Production game1127.dll loads the bridge directly on both Windows
        // and Wine. The once guard keeps the legacy hook/export diagnostics
        // harmless if they invoke startup again.
        StartBridgeOnce();
    }
    return TRUE;
}
