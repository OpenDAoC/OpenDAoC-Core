#include "btmod/quickchat.h"

#include "btmod/chat.h"
#include "btmod/game.h"
#include "btmod/game1127_symbols.generated.h"
#include "btmod/quickchat_config.h"
#include "btmod/ui.h"

#include <windows.h>
#include <commctrl.h>

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <optional>
#include <sstream>
#include <vector>

namespace btmod::quickchat
{
namespace
{
namespace sym = btmod::game1127::sym;
using overlay::ColourVertex;
using overlay::Premultiplied;

constexpr float kPi = 3.14159265359f;
constexpr float kTau = 2.0f * kPi;
constexpr double kOpenSeconds = 0.09;
constexpr double kCloseSeconds = 0.22;
constexpr UINT_PTR kSubclassId = 0x62746d71;  // 'btmq'

using Clock = std::chrono::steady_clock;

struct Wheel
{
    float x{};
    float y{};
    std::size_t page{};
    int slot{-1};
    Clock::time_point opened{};
    bool debug{};  // opened from btmod-ui.cmd: the pointer is simulated
    float debug_dx{};
    float debug_dy{};
};

struct Closing
{
    Wheel wheel;
    Clock::time_point at{};
    bool sent{};
};

Config g_config;
std::filesystem::file_time_type g_config_time{};
Clock::time_point g_config_checked{};
bool g_config_loaded{};
std::optional<Wheel> g_wheel;
std::optional<Closing> g_closing;
bool g_key_down{};
bool g_debug_release{};
std::atomic<int> g_page_steps{};
HWND g_subclassed{};
overlay::TextCache g_text;

// The wheel key as the keyboard reports it. DirectInput can keep keys away
// from GetAsyncKeyState while the game has the keyboard, so a low-level hook
// (which sees every key before DirectInput does) tracks it as well. The hook
// only observes; it never swallows a key.
std::atomic<int> g_hook_key{0};
std::atomic<bool> g_hook_down{false};
std::atomic<bool> g_hook_started{false};
int g_logged_key{-1};

LRESULT CALLBACK LowLevelKeyboard(int code, WPARAM w_param, LPARAM l_param)
{
    if (code == HC_ACTION)
    {
        const auto* key = reinterpret_cast<const KBDLLHOOKSTRUCT*>(l_param);
        if (static_cast<int>(key->vkCode) == g_hook_key.load())
            g_hook_down = w_param == WM_KEYDOWN || w_param == WM_SYSKEYDOWN;
    }
    return CallNextHookEx(nullptr, code, w_param, l_param);
}

DWORD WINAPI HookThread(void*)
{
    HMODULE module{};
    GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS |
            GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
        reinterpret_cast<LPCWSTR>(&LowLevelKeyboard), &module);
    HHOOK hook = SetWindowsHookExW(WH_KEYBOARD_LL, &LowLevelKeyboard, module, 0);
    if (hook == nullptr)
    {
        Log(L"quickchat", L"low-level keyboard hook unavailable; using key state only");
        return 1U;
    }
    MSG message{};
    while (GetMessageW(&message, nullptr, 0, 0) > 0)
    {
    }
    UnhookWindowsHookEx(hook);
    return 0U;
}

// Virtual-key code for the configured key on the current layout.
int ResolveKey(int key)
{
    if (key != kGraveKey) return key;
    const UINT vk = MapVirtualKeyW(0x29, MAPVK_VSC_TO_VK);
    return vk != 0U ? static_cast<int>(vk) : 0xC0;
}

bool WheelKeyDown(bool focused)
{
    const int vk = ResolveKey(g_config.key);
    g_hook_key = vk;
    if (!g_hook_started.exchange(true))
    {
        if (HANDLE thread = CreateThread(nullptr, 0, &HookThread, nullptr, 0, nullptr)) CloseHandle(thread);
    }
    if (vk != g_logged_key)
    {
        g_logged_key = vk;
        char text[64]{};
        std::snprintf(text, sizeof(text), "wheel key %s is virtual key 0x%02X", g_config.key_name.c_str(), vk);
        const std::string line = text;
        const std::wstring wide(line.begin(), line.end());
        Log(L"quickchat", wide.c_str());
    }
    if (!focused)
    {
        g_hook_down = false;
        return false;
    }
    return g_hook_down.load() || (GetAsyncKeyState(vk) & 0x8000) != 0;
}

HWND GameWindow()
{
    return reinterpret_cast<HWND>(static_cast<std::uintptr_t>(
        ReadOr<std::uint32_t>(game::Address(sym::GameWindow.va), 0U)));
}

std::filesystem::path ConfigPath()
{
    wchar_t game_path[MAX_PATH]{};
    if (GetModuleFileNameW(GetModuleHandleW(L"game1127.dll"), game_path, MAX_PATH) == 0) return {};
    return std::filesystem::path(game_path).parent_path() / L"btmod-quickchat.txt";
}

void LogText(const std::string& text)
{
    const std::wstring wide(text.begin(), text.end());
    Log(L"quickchat", wide.c_str());
}

// Loads the file, writing the defaults first if it is missing; reloads after
// edits (checked once a second).
void RefreshConfig()
{
    const Clock::time_point now = Clock::now();
    if (g_config_loaded && now - g_config_checked < std::chrono::seconds(1)) return;
    g_config_checked = now;
    const std::filesystem::path path = ConfigPath();
    if (path.empty()) return;
    std::error_code error;
    if (!std::filesystem::exists(path, error))
    {
        std::ofstream out(path, std::ios::binary);
        out << kDefaultFile;
    }
    const auto time = std::filesystem::last_write_time(path, error);
    if (error || (g_config_loaded && time == g_config_time)) return;
    std::ifstream in(path, std::ios::binary);
    std::stringstream text;
    text << in.rdbuf();
    Config parsed = Parse(text.str());
    if (parsed.pages.empty())
    {
        parsed = Parse(kDefaultFile);
        parsed.warnings.push_back("no pages with slots; using the defaults");
    }
    g_config = std::move(parsed);
    g_config_time = time;
    g_config_loaded = true;
    std::size_t slots = 0;
    for (const Page& page : g_config.pages) slots += page.slots.size();
    LogText("loaded " + std::to_string(g_config.pages.size()) + " pages, " +
        std::to_string(slots) + " slots, key " + g_config.key_name);
    for (const std::string& warning : g_config.warnings) LogText("btmod-quickchat.txt " + warning);
}

LRESULT CALLBACK WheelSubclass(HWND window, UINT message, WPARAM w_param, LPARAM l_param,
    UINT_PTR, DWORD_PTR)
{
    // While the wheel is open the mouse wheel turns its pages instead of
    // reaching the game's window handling.
    if (message == WM_MOUSEWHEEL && g_wheel)
    {
        g_page_steps += GET_WHEEL_DELTA_WPARAM(w_param) > 0 ? -1 : 1;
        return 0;
    }
    return DefSubclassProc(window, message, w_param, l_param);
}

void EnsureSubclass(HWND window)
{
    if (window == nullptr || window == g_subclassed) return;
    if (SetWindowSubclass(window, &WheelSubclass, kSubclassId, 0)) g_subclassed = window;
}

bool InWorld()
{
    // Pregame windows are not on the manager's XML list; the compass is one
    // of the first in-world windows.
    return static_cast<bool>(ui::FindWindowByName("compass"));
}

std::optional<POINT> PointerInViewport(const D3DVIEWPORT9& viewport)
{
    const HWND window = GameWindow();
    POINT point{};
    RECT client{};
    if (window == nullptr || !GetCursorPos(&point) || !ScreenToClient(window, &point) ||
        !GetClientRect(window, &client) || client.right <= 0 || client.bottom <= 0)
        return std::nullopt;
    return POINT{
        static_cast<LONG>(viewport.X + static_cast<std::int64_t>(point.x) * viewport.Width / client.right),
        static_cast<LONG>(viewport.Y + static_cast<std::int64_t>(point.y) * viewport.Height / client.bottom)};
}

void AddArcBand(std::vector<ColourVertex>& out, float cx, float cy, float inner, float outer,
    float from, float to, D3DCOLOR colour)
{
    const int segments = std::max(2, static_cast<int>((to - from) / (kTau / 96.0f)));
    for (int i = 0; i < segments; ++i)
    {
        const float a0 = from + (to - from) * i / segments;
        const float a1 = from + (to - from) * (i + 1) / segments;
        const auto at = [&](float radius, float angle) {
            return ColourVertex{cx + std::sin(angle) * radius - 0.5f,
                cy - std::cos(angle) * radius - 0.5f, 0.0f, 1.0f, colour};
        };
        const ColourVertex p0 = at(inner, a0), p1 = at(outer, a0), p2 = at(outer, a1), p3 = at(inner, a1);
        out.insert(out.end(), {p0, p1, p2, p0, p2, p3});
    }
}

float Ease(float t)
{
    t = std::clamp(t, 0.0f, 1.0f);
    return 1.0f - (1.0f - t) * (1.0f - t) * (1.0f - t);
}

void DrawWheel(IDirect3DDevice9* device, const overlay::DeviceCalls& calls,
    const D3DVIEWPORT9& viewport, const Wheel& wheel, float opacity, float grow,
    int flash_slot, float flash)
{
    if (wheel.page >= g_config.pages.size()) return;
    const Page& page = g_config.pages[wheel.page];
    const std::size_t count = page.slots.size();
    const float s = std::max(0.6f, static_cast<float>(viewport.Height) / 1080.0f) * grow;
    const float outer = 205.0f * s;
    const float inner = 70.0f * s;
    const float rim = 5.0f * s;
    // Keep the whole wheel on screen.
    const float cx = std::clamp(wheel.x, viewport.X + outer + 4.0f,
        viewport.X + viewport.Width - outer - 4.0f);
    const float cy = std::clamp(wheel.y, viewport.Y + outer + 4.0f,
        viewport.Y + viewport.Height - outer - 4.0f);
    const float slice = kTau / static_cast<float>(count);
    const float gap = 0.012f + 1.5f / outer;

    std::vector<ColourVertex> shapes;
    // Soft shadow behind the ring.
    AddArcBand(shapes, cx, cy, inner - 8.0f * s, outer + 10.0f * s, 0.0f, kTau,
        Premultiplied(0, 0, 0, 0.35f * opacity));
    for (std::size_t i = 0; i < count; ++i)
    {
        const float centre = slice * static_cast<float>(i);
        const float from = centre - slice * 0.5f + gap;
        const float to = centre + slice * 0.5f - gap;
        const bool selected = static_cast<int>(i) == wheel.slot;
        const bool flashing = static_cast<int>(i) == flash_slot;
        // The selected slice reaches a little further out.
        const float reach = selected || flashing ? outer + 12.0f * s : outer;
        D3DCOLOR fill = Premultiplied(20, 16, 12, 0.80f * opacity);
        D3DCOLOR edge = Premultiplied(120, 96, 60, 0.85f * opacity);
        if (selected)
        {
            fill = Premultiplied(112, 78, 26, 0.92f * opacity);
            edge = Premultiplied(255, 206, 96, opacity);
        }
        if (flashing)
        {
            const float f = std::clamp(flash, 0.0f, 1.0f);
            fill = Premultiplied(static_cast<std::uint8_t>(112 + 120 * f),
                static_cast<std::uint8_t>(78 + 140 * f), static_cast<std::uint8_t>(26 + 120 * f),
                0.95f * opacity);
            edge = Premultiplied(255, 236, 170, opacity);
        }
        AddArcBand(shapes, cx, cy, inner, reach - rim, from, to, fill);
        AddArcBand(shapes, cx, cy, reach - rim, reach, from, to, edge);
        AddArcBand(shapes, cx, cy, inner, inner + 2.0f * s, from, to,
            Premultiplied(120, 96, 60, 0.6f * opacity));
    }
    // Hub.
    AddArcBand(shapes, cx, cy, 0.0f, inner - 8.0f * s, 0.0f, kTau, Premultiplied(12, 10, 8, 0.88f * opacity));
    AddArcBand(shapes, cx, cy, inner - 10.0f * s, inner - 8.0f * s, 0.0f, kTau,
        Premultiplied(160, 128, 76, 0.8f * opacity));
    // A pointer notch on the hub rim toward the selection.
    if (wheel.slot >= 0)
    {
        const float a = slice * static_cast<float>(wheel.slot);
        AddArcBand(shapes, cx, cy, inner - 18.0f * s, inner - 8.0f * s, a - 0.16f, a + 0.16f,
            Premultiplied(255, 206, 96, opacity));
    }

    overlay::StateGuard guard(device, calls);
    guard.BeginColour();
    overlay::DrawTriangles(guard, shapes.data(), shapes.size());

    overlay::TextStyle label_style;
    label_style.pixels = static_cast<int>(std::lround(23.0f * s / grow));
    label_style.outline = std::max(1, static_cast<int>(std::lround(2.0f * s / grow)));
    for (std::size_t i = 0; i < count; ++i)
    {
        const overlay::TextImage* image = g_text.Get(device, page.slots[i].label, label_style);
        if (image == nullptr) continue;
        const float angle = slice * static_cast<float>(i);
        const float radius = (inner + outer) * 0.5f + 4.0f * s;
        const bool hot = static_cast<int>(i) == wheel.slot || static_cast<int>(i) == flash_slot;
        guard.BeginTextured(image->texture, true);
        overlay::DrawImage(guard, *image, cx + std::sin(angle) * radius,
            cy - std::cos(angle) * radius, grow,
            hot ? Premultiplied(255, 232, 160, opacity) : Premultiplied(236, 226, 206, opacity));
    }

    overlay::TextStyle title_style;
    title_style.pixels = static_cast<int>(std::lround(19.0f * s / grow));
    title_style.outline = 1;
    overlay::TextStyle hint_style;
    hint_style.font = L"Segoe UI";
    hint_style.weight = FW_SEMIBOLD;
    hint_style.pixels = static_cast<int>(std::lround(13.0f * s / grow));
    hint_style.outline = 1;
    const std::string page_text = std::to_string(wheel.page + 1) + " / " + std::to_string(g_config.pages.size());
    if (const overlay::TextImage* title = g_text.Get(device, page.name, title_style))
    {
        guard.BeginTextured(title->texture, true);
        overlay::DrawImage(guard, *title, cx, cy - 8.0f * s, grow, Premultiplied(255, 214, 120, opacity));
    }
    if (const overlay::TextImage* hint = g_text.Get(device,
            g_config.pages.size() > 1 ? page_text + "  scroll" : page_text, hint_style))
    {
        guard.BeginTextured(hint->texture, true);
        overlay::DrawImage(guard, *hint, cx, cy + 16.0f * s, grow, Premultiplied(190, 180, 160, opacity));
    }
    // What the slot sends, under the wheel.
    const int shown = wheel.slot >= 0 ? wheel.slot : flash_slot;
    if (shown >= 0 && static_cast<std::size_t>(shown) < count)
    {
        overlay::TextStyle line_style = hint_style;
        line_style.pixels = static_cast<int>(std::lround(17.0f * s / grow));
        line_style.outline = 2;
        if (const overlay::TextImage* line = g_text.Get(device, page.slots[shown].line, line_style))
        {
            guard.BeginTextured(line->texture, true);
            overlay::DrawImage(guard, *line, cx, cy + outer + 30.0f * s, grow,
                Premultiplied(220, 220, 220, opacity));
        }
    }
}

void Send(const Wheel& wheel)
{
    if (wheel.page >= g_config.pages.size()) return;
    const Page& page = g_config.pages[wheel.page];
    if (wheel.slot < 0 || static_cast<std::size_t>(wheel.slot) >= page.slots.size()) return;
    const Slot& slot = page.slots[wheel.slot];
    const bool ok = RunLine(slot.line);
    LogText((ok ? "sent " : "could not send ") + slot.line);
}
}  // namespace

bool RunLine(const std::string& line)
{
    if (line.empty() || line.size() > kMaxLine) return false;
    // As typed: local commands such as /sort work from the wheel too.
    return chat::SubmitAsTyped(line);
}

void DebugOpen(int page, int slot)
{
    RefreshConfig();
    if (page < 0 || static_cast<std::size_t>(page) >= g_config.pages.size()) return;
    Wheel wheel;
    wheel.page = static_cast<std::size_t>(page);
    wheel.debug = true;
    wheel.opened = Clock::now();
    wheel.x = -1.0f;  // centred on the first frame
    const std::size_t count = g_config.pages[wheel.page].slots.size();
    if (slot >= 0 && static_cast<std::size_t>(slot) < count)
    {
        const float angle = kTau * static_cast<float>(slot) / static_cast<float>(count);
        wheel.debug_dx = std::sin(angle) * 140.0f;
        wheel.debug_dy = -std::cos(angle) * 140.0f;
    }
    g_wheel = wheel;
    g_closing.reset();
}

void DebugRelease()
{
    if (g_wheel && g_wheel->debug) g_debug_release = true;
}

void Frame(IDirect3DDevice9* device, const overlay::DeviceCalls& calls)
{
    RefreshConfig();
    const HWND game_window = GameWindow();
    EnsureSubclass(game_window);
    D3DVIEWPORT9 viewport{};
    if (device == nullptr || FAILED(device->GetViewport(&viewport)) || g_config.pages.empty()) return;
    const Clock::time_point now = Clock::now();

    const bool focused = game_window != nullptr && GetForegroundWindow() == game_window;
    const bool key = WheelKeyDown(focused);
    const std::optional<POINT> pointer = PointerInViewport(viewport);

    if (key && !g_key_down && pointer && InWorld())
    {
        Wheel wheel;
        wheel.x = static_cast<float>(pointer->x);
        wheel.y = static_cast<float>(pointer->y);
        wheel.opened = now;
        if (g_closing) wheel.page = g_closing->wheel.page;  // reopen where it was
        g_wheel = wheel;
        g_closing.reset();
        g_page_steps = 0;
    }

    if (g_wheel)
    {
        Wheel& wheel = *g_wheel;
        if (wheel.x < 0.0f)
        {
            wheel.x = viewport.X + viewport.Width * 0.5f;
            wheel.y = viewport.Y + viewport.Height * 0.5f;
        }
        const int steps = g_page_steps.exchange(0);
        if (steps != 0)
        {
            const int pages = static_cast<int>(g_config.pages.size());
            wheel.page = static_cast<std::size_t>(((static_cast<int>(wheel.page) + steps) % pages + pages) % pages);
        }
        wheel.page = std::min(wheel.page, g_config.pages.size() - 1);
        const float s = std::max(0.6f, static_cast<float>(viewport.Height) / 1080.0f);
        float dx = wheel.debug_dx * s;
        float dy = wheel.debug_dy * s;
        if (!wheel.debug && pointer)
        {
            dx = static_cast<float>(pointer->x) - wheel.x;
            dy = static_cast<float>(pointer->y) - wheel.y;
        }
        wheel.slot = SlotAt(dx, dy, g_config.pages[wheel.page].slots.size(), 34.0f * s);

        const bool released = wheel.debug ? g_debug_release : !key;
        if (released)
        {
            g_debug_release = false;
            Closing closing{wheel, now, wheel.slot >= 0};
            if (closing.sent) Send(wheel);
            g_closing = closing;
            g_wheel.reset();
        }
    }
    g_key_down = key;

    if (g_wheel)
    {
        const float t = static_cast<float>(std::chrono::duration<double>(now - g_wheel->opened).count() / kOpenSeconds);
        const float e = Ease(t);
        DrawWheel(device, calls, viewport, *g_wheel, e, 0.88f + 0.12f * e, -1, 0.0f);
    }
    else if (g_closing)
    {
        const float t = static_cast<float>(std::chrono::duration<double>(now - g_closing->at).count() / kCloseSeconds);
        if (t >= 1.0f)
        {
            g_closing.reset();
            return;
        }
        Wheel shown = g_closing->wheel;
        const int flash_slot = g_closing->sent ? shown.slot : -1;
        shown.slot = -1;
        DrawWheel(device, calls, viewport, shown, 1.0f - t, 1.0f + 0.06f * t, flash_slot, 1.0f - t);
    }
}
}  // namespace btmod::quickchat
