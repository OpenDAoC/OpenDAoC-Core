#include "btmod/inspector.h"

#include "btmod/game.h"
#include "btmod/game1127_symbols.generated.h"
#include "btmod/ui.h"

#include <windows.h>

#include <algorithm>
#include <array>
#include <cmath>
#include <cstring>
#include <initializer_list>
#include <cstdint>
#include <cstdio>
#include <optional>
#include <string>
#include <vector>

namespace btmod::ui::inspector
{
namespace
{
namespace sym = btmod::game1127::sym;
using namespace btmod::ui::layout;

constexpr int kFontPixels = 15;
constexpr int kPadding = 6;

// Premultiplied colours (blend ONE, INVSRCALPHA).
constexpr D3DCOLOR kWindowLine = 0xFF3FB8FFU;
constexpr D3DCOLOR kWindowFill = 0x1A06121AU;
constexpr D3DCOLOR kControlLine = 0xFFFFC23FU;
constexpr D3DCOLOR kControlFill = 0x261A1206U;
constexpr D3DCOLOR kSiblingLine = 0x60606060U;
constexpr D3DCOLOR kNativeLine = 0xFFB07CFFU;
constexpr D3DCOLOR kLabelBack = 0xE0101010U;

struct Hit
{
    std::uintptr_t adapter{};
    Window window;
    Rect window_rect;
    Control control;
    Rect control_rect;  // UI space
    std::vector<Rect> siblings;  // UI space
};

bool g_enabled{};
std::optional<POINT> g_pinned;
bool g_toggle_down{};
bool g_copy_down{};
overlay::TextCache g_text{16};

using AdapterGetPosFn = void(__thiscall*)(void*, int*, int*);
using AdapterSizeFn = int(__thiscall*)(void*);

std::uint32_t U32(std::uintptr_t address)
{
    return ReadOr<std::uint32_t>(address, 0U);
}

HWND GameWindow()
{
    return reinterpret_cast<HWND>(static_cast<std::uintptr_t>(
        U32(game::Address(sym::GameWindow.va))));
}

bool Contains(const Rect& rect, POINT point)
{
    return point.x >= rect.x && point.y >= rect.y && point.x < rect.x + rect.width &&
        point.y < rect.y + rect.height;
}

bool AdapterShown(std::uintptr_t adapter)
{
    return ReadOr<std::uint8_t>(adapter + kAdapterShown, 0U) != 0U &&
        ReadOr<std::uint8_t>(adapter + kAdapterHiddenByToggle, 0U) == 0U;
}

bool NativeAdapterRect(std::uintptr_t adapter, Rect* rect)
{
    const std::uintptr_t vtable = U32(adapter);
    if (vtable == 0U) return false;
    __try
    {
        auto* object = reinterpret_cast<void*>(adapter);
        int x = 0;
        int y = 0;
        reinterpret_cast<AdapterGetPosFn>(U32(vtable + kAdapterGetPosSlot * 4U))(object, &x, &y);
        const int width = reinterpret_cast<AdapterSizeFn>(U32(vtable + kAdapterWidthSlot * 4U))(object);
        const int height = reinterpret_cast<AdapterSizeFn>(U32(vtable + kAdapterHeightSlot * 4U))(object);
        if (width <= 0 || height <= 0) return false;
        *rect = {x, y, width, height};
        return true;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return false;
    }
}

std::optional<POINT> ProbePoint()
{
    if (g_pinned) return g_pinned;
    const HWND window = GameWindow();
    POINT point{};
    RECT client{};
    if (window == nullptr || !GetCursorPos(&point) || !ScreenToClient(window, &point) ||
        !GetClientRect(window, &client) || client.right <= 0 || client.bottom <= 0)
        return std::nullopt;
    const Rect screen = Screen();
    if (screen.width <= 0 || screen.height <= 0) return std::nullopt;
    return POINT{
        static_cast<LONG>(static_cast<std::int64_t>(point.x) * screen.width / client.right),
        static_cast<LONG>(static_cast<std::int64_t>(point.y) * screen.height / client.bottom)};
}

// The topmost shown window under the point, and its smallest shown control there.
std::optional<Hit> HitTest(POINT point)
{
    const std::vector<std::uintptr_t> order = DrawOrder();
    const std::uintptr_t xml_vtable = game::Address(sym::XmlWindowAdapterVtable.va);
    for (auto it = order.rbegin(); it != order.rend(); ++it)
    {
        const std::uintptr_t adapter = *it;
        if (!AdapterShown(adapter)) continue;
        Hit hit;
        hit.adapter = adapter;
        if (U32(adapter) == xml_vtable)
        {
            hit.window = Window(U32(adapter + kXmlAdapterWindow));
            if (!hit.window || !hit.window.shown()) continue;
            hit.window_rect = hit.window.rect();
        }
        else if (!NativeAdapterRect(adapter, &hit.window_rect))
        {
            continue;
        }
        if (!Contains(hit.window_rect, point)) continue;

        long long best_area = -1;
        for (const Control& control : hit.window ? hit.window.controls() : std::vector<Control>{})
        {
            if (!control.shown()) continue;
            Rect r = control.rect();
            r.x += hit.window_rect.x;
            r.y += hit.window_rect.y;
            if (r.width <= 0 || r.height <= 0) continue;
            hit.siblings.push_back(r);
            const long long area = static_cast<long long>(r.width) * r.height;
            if (Contains(r, point) && (best_area < 0 || area < best_area))
            {
                best_area = area;
                hit.control = control;
                hit.control_rect = r;
            }
        }
        return hit;
    }
    return std::nullopt;
}

std::string RectText(const Rect& r)
{
    char buffer[96]{};
    std::snprintf(buffer, sizeof(buffer), "x=%d y=%d  %dx%d", r.x, r.y, r.width, r.height);
    return buffer;
}

std::string Describe(const Hit& hit, POINT point)
{
    std::string text;
    char buffer[160]{};
    if (hit.window)
    {
        const std::string name = hit.window.name();
        std::snprintf(buffer, sizeof(buffer), "window  %s   WindowId %d   ",
            name.empty() ? "(no template)" : name.c_str(), hit.window.window_id());
        text += buffer;
    }
    else
    {
        std::snprintf(buffer, sizeof(buffer), "native window  adapter vtable 0x%08x   ",
            static_cast<unsigned>(U32(hit.adapter) - game::Base() + game::kImageBase));
        text += buffer;
    }
    text += RectText(hit.window_rect);
    if (hit.control)
    {
        const std::string template_name = hit.control.template_name();
        const std::string label = hit.control.label();
        Rect local = hit.control.rect();
        std::snprintf(buffer, sizeof(buffer), "\ncontrol id %d   %s%s%s%s   ", hit.control.id(),
            template_name.empty() ? "(no template)" : template_name.c_str(),
            label.empty() ? "" : "   \"", label.c_str(), label.empty() ? "" : "\"");
        text += buffer;
        text += RectText(local) + " in window";
    }
    std::snprintf(buffer, sizeof(buffer), "\npointer %ld,%ld   Ctrl+Shift+F11 copy   Ctrl+Shift+F12 close",
        point.x, point.y);
    text += buffer;
    return text;
}

std::string Snippet(const Hit& hit)
{
    if (!hit.window) return {};
    const std::string name = hit.window.name();
    if (name.empty()) return {};
    std::string text = "btmod::ui::FindWindowByName(\"" + name + "\")";
    if (hit.control) text += ".FindControl(" + std::to_string(hit.control.id()) + ")";
    return text;
}

void CopyToClipboard(const std::string& text)
{
    if (text.empty() || !OpenClipboard(GameWindow())) return;
    EmptyClipboard();
    if (HGLOBAL memory = GlobalAlloc(GMEM_MOVEABLE, text.size() + 1))
    {
        if (void* data = GlobalLock(memory))
        {
            std::memcpy(data, text.c_str(), text.size() + 1);
            GlobalUnlock(memory);
            if (SetClipboardData(CF_TEXT, memory) == nullptr) GlobalFree(memory);
        }
        else
        {
            GlobalFree(memory);
        }
    }
    CloseClipboard();
    const std::wstring wide(text.begin(), text.end());
    Log(L"inspector", (L"copied " + wide).c_str());
}

bool KeyDown(int key)
{
    return (GetAsyncKeyState(key) & 0x8000) != 0;
}

void ReadHotkeys(const std::optional<Hit>& hit)
{
    const HWND game = GameWindow();
    const bool focused = game != nullptr && GetForegroundWindow() == game;
    const bool chord = focused && KeyDown(VK_CONTROL) && KeyDown(VK_SHIFT);
    const bool toggle = chord && KeyDown(VK_F12);
    if (toggle && !g_toggle_down)
    {
        SetEnabled(!g_enabled);
        if (g_enabled) Follow();
    }
    g_toggle_down = toggle;
    const bool copy = chord && KeyDown(VK_F11);
    if (copy && !g_copy_down && g_enabled && hit) CopyToClipboard(Snippet(*hit));
    g_copy_down = copy;
}

void Draw(IDirect3DDevice9* device, const DeviceCalls& calls, const Hit& hit, POINT point)
{
    D3DVIEWPORT9 viewport{};
    const Rect screen = Screen();
    if (FAILED(device->GetViewport(&viewport)) || screen.width <= 0 || screen.height <= 0) return;
    const float sx = static_cast<float>(viewport.Width) / static_cast<float>(screen.width);
    const float sy = static_cast<float>(viewport.Height) / static_cast<float>(screen.height);
    struct Box { float l, t, r, b; };
    const auto map = [&](const Rect& r) {
        return Box{viewport.X + r.x * sx - 0.5f, viewport.Y + r.y * sy - 0.5f,
            viewport.X + (r.x + r.width) * sx - 0.5f, viewport.Y + (r.y + r.height) * sy - 0.5f};
    };

    overlay::TextStyle style;
    style.font = L"Consolas";
    style.pixels = kFontPixels;
    style.weight = FW_SEMIBOLD;
    style.padding = kPadding;
    const overlay::TextImage* label = g_text.Get(device, Describe(hit, point), style);

    overlay::StateGuard guard(device, calls);
    guard.BeginColour();
    const Box window = map(hit.window_rect);
    overlay::FillRect(guard, window.l, window.t, window.r, window.b, kWindowFill);
    for (const Rect& sibling : hit.siblings)
    {
        const Box b = map(sibling);
        overlay::OutlineRect(guard, b.l, b.t, b.r, b.b, 1.0f, kSiblingLine);
    }
    overlay::OutlineRect(guard, window.l, window.t, window.r, window.b, 2.0f,
        hit.window ? kWindowLine : kNativeLine);
    if (hit.control)
    {
        const Box c = map(hit.control_rect);
        overlay::FillRect(guard, c.l, c.t, c.r, c.b, kControlFill);
        overlay::OutlineRect(guard, c.l, c.t, c.r, c.b, 2.0f, kControlLine);
    }
    if (label == nullptr) return;

    // The label sits below the pointer, kept on screen.
    const float px = viewport.X + point.x * sx;
    const float py = viewport.Y + point.y * sy;
    float left = std::clamp(px + 18.0f, static_cast<float>(viewport.X),
        static_cast<float>(viewport.X + viewport.Width - label->width));
    float top = py + 24.0f;
    if (top + label->height > viewport.Y + viewport.Height) top = py - 12.0f - label->height;
    left = std::floor(left) - 0.5f;
    top = std::floor(top) - 0.5f;
    overlay::FillRect(guard, left, top, left + label->width, top + label->height, kLabelBack);
    overlay::OutlineRect(guard, left, top, left + label->width, top + label->height, 1.0f,
        hit.control ? kControlLine : kWindowLine);
    guard.BeginTextured(label->texture, false);
    overlay::DrawImageAt(guard, *label, left + 0.5f, top + 0.5f, 0xFFFFFFFFU);
}
}  // namespace

void SetEnabled(bool enabled)
{
    if (g_enabled == enabled) return;
    g_enabled = enabled;
    if (!enabled) g_text.Clear();
    Log(L"inspector", enabled ? L"on" : L"off");
}

bool Enabled()
{
    return g_enabled;
}

void PinAt(int x, int y)
{
    g_pinned = POINT{x, y};
}

void Follow()
{
    g_pinned.reset();
}

void Frame(IDirect3DDevice9* device, const DeviceCalls& calls)
{
    std::optional<POINT> point = g_enabled ? ProbePoint() : std::nullopt;
    std::optional<Hit> hit = point ? HitTest(*point) : std::nullopt;
    ReadHotkeys(hit);
    if (!g_enabled || device == nullptr || !point || !hit) return;
    Draw(device, calls, *hit, *point);
}
}  // namespace btmod::ui::inspector

namespace btmod::ui
{
std::vector<Rect> ShownWindowRects()
{
    std::vector<Rect> rects;
    const std::uintptr_t xml_vtable = game::Address(btmod::game1127::sym::XmlWindowAdapterVtable.va);
    for (const std::uintptr_t adapter : DrawOrder())
    {
        if (!inspector::AdapterShown(adapter)) continue;
        Rect rect;
        if (ReadOr<std::uint32_t>(adapter, 0U) == xml_vtable)
        {
            const Window window(ReadOr<std::uint32_t>(adapter + layout::kXmlAdapterWindow, 0U));
            if (!window || !window.shown()) continue;
            rect = window.rect();
        }
        else if (!inspector::NativeAdapterRect(adapter, &rect))
        {
            continue;
        }
        if (rect.width > 0 && rect.height > 0) rects.push_back(rect);
    }
    return rects;
}
}  // namespace btmod::ui
