// The inventory page's toolbar, search highlights, bag match counts and
// slot locks, drawn over and under the native Stats panel.
#include "btmod/inventory.h"

#include "btmod/game.h"
#include "btmod/game1127_symbols.generated.h"
#include "btmod/text_input.h"
#include "btmod/ui.h"

#include <windows.h>
#include <commctrl.h>

#include <algorithm>
#include <array>
#include <cmath>
#include <mutex>
#include <optional>
#include <vector>

namespace btmod::inventory
{
namespace
{
namespace sym = btmod::game1127::sym;
using overlay::Premultiplied;

// The native inventory page (manager+0x104). Its rows and buttons are
// controls in window space; see docs/runtime-btmod-core.md.
constexpr std::uintptr_t kInventoryWindowOffset = 0x104U;
constexpr std::uintptr_t kWindowX = 0x24U;
constexpr std::uintptr_t kWindowY = 0x28U;
constexpr std::uintptr_t kWindowWidth = 0x04U;
constexpr std::uintptr_t kWindowHeight = 0x08U;
constexpr std::uintptr_t kWindowMode = 0x5bce0U;  // 1 = inventory page
constexpr std::uintptr_t kWindowBag = 0x529a8U;  // 0..4
constexpr int kRowsPerBag = 8;
constexpr int kBags = 5;
// Row i: icon x 12-28, name x 29-149, y 278+17i .. 294+17i (inclusive).
constexpr float kRowLeft = 11.0f;
constexpr float kRowRight = 150.0f;
constexpr float kRowTop = 278.0f;
constexpr float kRowStep = 17.0f;
constexpr float kRowHeight = 17.0f;
// Bag buttons x 172-187.
constexpr std::array<float, kBags> kBagTop = {277.0f, 304.0f, 331.0f, 356.0f, 385.0f};
constexpr float kBagLeft = 172.0f;
constexpr float kBagRight = 188.0f;
constexpr float kBagHeight = 27.0f;
// The toolbar strip under the panel (window space).
constexpr float kBarTop = 458.0f;
constexpr float kBarRow = 19.0f;
constexpr float kBarGap = 3.0f;

constexpr UINT_PTR kSubclassId = 0x62746976;  // 'btiv'

enum class Hot
{
    None,
    Search,
    Clear,
    Sort,
    Mode,
    Stack,
    Tidy,
};

struct Box
{
    float l{}, t{}, r{}, b{};  // window space
    bool Contains(float x, float y) const { return x >= l && x < r && y >= t && y < b; }
};

struct Click
{
    float x{}, y{};  // window space
    int button{};  // 0 left, 1 middle, 2 right
};

// Where the window is and how window space reaches the screen this frame.
struct View
{
    std::uintptr_t window{};
    float origin_x{}, origin_y{};  // window position, UI space
    float drawn_x{}, drawn_y{};  // where that origin is drawn, UI space
    float scale{1.0f};
    float vx{}, vy{}, sx{1.0f}, sy{1.0f};  // UI space -> viewport pixels
    int bag{};

    float X(float wx) const { return vx + (drawn_x + wx * scale) * sx; }
    float Y(float wy) const { return vy + (drawn_y + wy * scale) * sy; }
};

PanelTransformSource g_source{};
SortMode g_mode{SortMode::Type};
overlay::TextCache g_text{96};
HWND g_subclassed{};

// Shared with the window procedure (same thread, kept simple and guarded).
std::mutex g_mutex;
std::optional<View> g_frame;  // last drawn frame, for hit tests
std::vector<Click> g_clicks;

Box SearchBox() { return {0.0f, kBarTop, 192.0f, kBarTop + kBarRow}; }
Box ClearBox() { return {192.0f - kBarRow, kBarTop, 192.0f, kBarTop + kBarRow}; }
Box SortBox() { const float t = kBarTop + kBarRow + kBarGap; return {0.0f, t, 46.0f, t + kBarRow}; }
Box ModeBox() { const float t = kBarTop + kBarRow + kBarGap; return {48.0f, t, 104.0f, t + kBarRow}; }
Box StackBox() { const float t = kBarTop + kBarRow + kBarGap; return {106.0f, t, 148.0f, t + kBarRow}; }
Box TidyBox() { const float t = kBarTop + kBarRow + kBarGap; return {150.0f, t, 192.0f, t + kBarRow}; }
Box BarBox() { return {0.0f, kBarTop, 192.0f, kBarTop + kBarRow * 2.0f + kBarGap}; }
Box RowBox(int row) { const float t = kRowTop + kRowStep * row; return {kRowLeft, t, kRowRight, t + kRowHeight}; }
Box BagBox(int bag) { return {kBagLeft, kBagTop[bag], kBagRight, kBagTop[bag] + kBagHeight}; }

std::uint32_t U32(std::uintptr_t address)
{
    return ReadOr<std::uint32_t>(address, 0U);
}

HWND GameWindow()
{
    return reinterpret_cast<HWND>(static_cast<std::uintptr_t>(U32(game::Address(sym::GameWindow.va))));
}

// The inventory page when it is the shown tab of a visible Stats panel.
std::optional<View> CurrentFrame(IDirect3DDevice9* device)
{
    const std::uintptr_t manager = U32(game::Address(sym::UiManager.va));
    const std::uintptr_t window = manager != 0U ? U32(manager + kInventoryWindowOffset) : 0U;
    if (window == 0U || U32(window + kWindowMode) != 1U) return std::nullopt;
    if (U32(window + kWindowWidth) != 192U || U32(window + kWindowHeight) != 448U) return std::nullopt;
    const std::optional<PanelTransform> panel = g_source != nullptr ? g_source() : std::nullopt;
    if (g_source != nullptr && !panel) return std::nullopt;  // the panel is not drawn
    D3DVIEWPORT9 viewport{};
    const ui::Rect screen = ui::Screen();
    if (FAILED(device->GetViewport(&viewport)) || screen.width <= 0 || screen.height <= 0) return std::nullopt;
    View frame;
    frame.window = window;
    frame.origin_x = static_cast<float>(ReadOr<int>(window + kWindowX, 0));
    frame.origin_y = static_cast<float>(ReadOr<int>(window + kWindowY, 0));
    frame.drawn_x = frame.origin_x;
    frame.drawn_y = frame.origin_y;
    if (panel)
    {
        frame.scale = panel->scale;
        frame.drawn_x = panel->drawn_left + (frame.origin_x - panel->native_left) * panel->scale;
        frame.drawn_y = panel->drawn_top + (frame.origin_y - panel->native_top) * panel->scale;
    }
    frame.vx = static_cast<float>(viewport.X);
    frame.vy = static_cast<float>(viewport.Y);
    frame.sx = static_cast<float>(viewport.Width) / static_cast<float>(screen.width);
    frame.sy = static_cast<float>(viewport.Height) / static_cast<float>(screen.height);
    frame.bag = std::clamp(ReadOr<int>(window + kWindowBag, 0), 0, kBags - 1);
    return frame;
}

// A client-area point in window space, for the last drawn frame.
std::optional<std::pair<float, float>> ToWindowSpace(const View& frame, HWND window, POINT client)
{
    RECT area{};
    const ui::Rect screen = ui::Screen();
    if (!GetClientRect(window, &area) || area.right <= 0 || area.bottom <= 0 || screen.width <= 0) return std::nullopt;
    const float ui_x = static_cast<float>(client.x) * screen.width / area.right;
    const float ui_y = static_cast<float>(client.y) * screen.height / area.bottom;
    return std::make_pair((ui_x - frame.drawn_x) / frame.scale, (ui_y - frame.drawn_y) / frame.scale);
}

LRESULT CALLBACK InventorySubclass(HWND window, UINT message, WPARAM w_param, LPARAM l_param,
    UINT_PTR, DWORD_PTR)
{
    const int button = message == WM_LBUTTONDOWN ? 0 : message == WM_MBUTTONDOWN ? 1 :
        message == WM_RBUTTONDOWN ? 2 : -1;
    if (button >= 0)
    {
        std::scoped_lock lock(g_mutex);
        if (g_frame)
        {
            const POINT client{static_cast<short>(LOWORD(l_param)), static_cast<short>(HIWORD(l_param))};
            if (const auto point = ToWindowSpace(*g_frame, window, client))
            {
                const auto [x, y] = *point;
                bool ours = BarBox().Contains(x, y);
                // Middle-click on a backpack row locks it.
                for (int row = 0; row < kRowsPerBag && !ours; ++row)
                    if (button == 1 && RowBox(row).Contains(x, y)) ours = true;
                if (ours || text_input::Focused())
                {
                    g_clicks.push_back({x, y, button});
                    if (ours) return 0;
                }
            }
        }
    }
    return DefSubclassProc(window, message, w_param, l_param);
}

void EnsureSubclass()
{
    const HWND window = GameWindow();
    if (window == nullptr || window == g_subclassed) return;
    if (SetWindowSubclass(window, &InventorySubclass, kSubclassId, 0)) g_subclassed = window;
}

SortMode NextMode(SortMode mode)
{
    switch (mode)
    {
    case SortMode::Type: return SortMode::Name;
    case SortMode::Name: return SortMode::Level;
    case SortMode::Level: return SortMode::Quality;
    default: return SortMode::Type;
    }
}

void HandleClicks(const View& frame)
{
    std::vector<Click> clicks;
    {
        std::scoped_lock lock(g_mutex);
        clicks.swap(g_clicks);
    }
    for (const Click& click : clicks)
    {
        if (click.button == 1)
        {
            for (int row = 0; row < kRowsPerBag; ++row)
                if (RowBox(row).Contains(click.x, click.y)) ToggleLock(kFirstBackpack + frame.bag * kRowsPerBag + row);
            continue;
        }
        if (click.button != 0) continue;
        if (!Search().empty() && ClearBox().Contains(click.x, click.y))
        {
            text_input::Blur();
            SetSearch({});
        }
        else if (SearchBox().Contains(click.x, click.y))
        {
            text_input::Focus(Search());
        }
        else
        {
            if (text_input::Focused()) text_input::Blur();
            if (SortBox().Contains(click.x, click.y))
            {
                if (Busy()) Stop();
                else StartSort(g_mode);
            }
            else if (ModeBox().Contains(click.x, click.y)) g_mode = NextMode(g_mode);
            else if (StackBox().Contains(click.x, click.y)) StartStack();
            else if (TidyBox().Contains(click.x, click.y)) StartTidy();
        }
    }
}

Hot HotAt(const View& frame)
{
    POINT point{};
    const HWND window = GameWindow();
    if (window == nullptr || !GetCursorPos(&point) || !ScreenToClient(window, &point)) return Hot::None;
    const auto at = ToWindowSpace(frame, window, point);
    if (!at) return Hot::None;
    const auto [x, y] = *at;
    if (!Search().empty() && ClearBox().Contains(x, y)) return Hot::Clear;
    if (SearchBox().Contains(x, y)) return Hot::Search;
    if (SortBox().Contains(x, y)) return Hot::Sort;
    if (ModeBox().Contains(x, y)) return Hot::Mode;
    if (StackBox().Contains(x, y)) return Hot::Stack;
    if (TidyBox().Contains(x, y)) return Hot::Tidy;
    return Hot::None;
}

const char* ModeLabel(SortMode mode)
{
    switch (mode)
    {
    case SortMode::Type: return "by type";
    case SortMode::Name: return "by name";
    case SortMode::Level: return "by level";
    case SortMode::Quality: return "by quality";
    default: return "by type";
    }
}

void DrawText(overlay::StateGuard& guard, IDirect3DDevice9* device, const View& frame,
    const std::string& text, float wx, float wy, float px, D3DCOLOR colour, bool centred,
    int weight = FW_SEMIBOLD)
{
    overlay::TextStyle style;
    style.font = L"Segoe UI";
    style.weight = weight;
    style.pixels = std::max(9, static_cast<int>(std::lround(px * frame.scale * frame.sy)));
    style.outline = 1;
    const overlay::TextImage* image = g_text.Get(device, text, style);
    if (image == nullptr) return;
    guard.BeginTextured(image->texture, false);
    const float x = frame.X(wx);
    const float y = frame.Y(wy);
    if (centred) overlay::DrawImage(guard, *image, std::floor(x) + (image->width % 2 ? 0.5f : 0.0f),
        std::floor(y) + (image->height % 2 ? 0.5f : 0.0f), 1.0f, colour);
    else overlay::DrawImageAt(guard, *image, x, y - image->height * 0.5f, colour);
}

void FillBox(overlay::StateGuard& guard, const View& frame, const Box& box, D3DCOLOR colour)
{
    overlay::FillRect(guard, frame.X(box.l), frame.Y(box.t), frame.X(box.r), frame.Y(box.b), colour);
}

void OutlineBox(overlay::StateGuard& guard, const View& frame, const Box& box, float thickness, D3DCOLOR colour)
{
    overlay::OutlineRect(guard, frame.X(box.l), frame.Y(box.t), frame.X(box.r), frame.Y(box.b),
        std::max(1.0f, std::round(thickness * frame.scale)), colour);
}

// A small padlock at the row's right end.
void DrawLock(overlay::StateGuard& guard, const View& frame, const Box& row)
{
    const float cx = row.r - 6.0f;
    const float top = row.t + 4.0f;
    const D3DCOLOR gold = Premultiplied(255, 206, 96, 1.0f);
    overlay::FillRect(guard, frame.X(cx - 3.5f), frame.Y(top + 4.0f), frame.X(cx + 3.5f), frame.Y(top + 10.0f), gold);
    overlay::OutlineRect(guard, frame.X(cx - 2.5f), frame.Y(top), frame.X(cx + 2.5f), frame.Y(top + 5.0f),
        std::max(1.0f, std::round(1.2f * frame.scale)), gold);
}

void Draw(IDirect3DDevice9* device, const overlay::DeviceCalls& calls, const View& frame,
    const std::vector<Item>& items)
{
    const std::string& query = text_input::Focused() ? text_input::Text() : Search();
    const bool searching = !query.empty();
    const std::set<int>& locked = Locked();
    const Hot hot = HotAt(frame);

    std::array<int, kBags> bag_matches{};
    std::array<const Item*, kRowsPerBag> rows{};
    for (const Item& item : items)
    {
        const int index = item.slot - kFirstBackpack;
        if (index < 0 || index >= kBags * kRowsPerBag) continue;
        if (searching && Matches(item, query)) ++bag_matches[static_cast<std::size_t>(index / kRowsPerBag)];
        if (index / kRowsPerBag == frame.bag) rows[static_cast<std::size_t>(index % kRowsPerBag)] = &item;
    }

    overlay::StateGuard guard(device, calls);
    guard.BeginColour();

    // Rows: matches outlined, the rest dimmed; locks marked.
    for (int row = 0; row < kRowsPerBag; ++row)
    {
        const Box box = RowBox(row);
        const Item* item = rows[static_cast<std::size_t>(row)];
        const int slot = kFirstBackpack + frame.bag * kRowsPerBag + row;
        if (searching)
        {
            if (item != nullptr && Matches(*item, query))
            {
                FillBox(guard, frame, box, Premultiplied(255, 200, 80, 0.16f));
                OutlineBox(guard, frame, box, 1.0f, Premultiplied(255, 206, 96, 1.0f));
            }
            else
            {
                FillBox(guard, frame, box, Premultiplied(0, 0, 0, 0.62f));
            }
        }
        if (locked.count(slot) != 0)
        {
            FillBox(guard, frame, {box.l, box.t, box.l + 2.0f, box.b}, Premultiplied(255, 206, 96, 0.9f));
            DrawLock(guard, frame, box);
        }
    }

    // Bag buttons: how many matches each bag holds.
    std::vector<std::pair<int, int>> badges;
    if (searching)
        for (int bag = 0; bag < kBags; ++bag)
        {
            const Box box = BagBox(bag);
            if (bag_matches[static_cast<std::size_t>(bag)] == 0)
            {
                FillBox(guard, frame, box, Premultiplied(0, 0, 0, 0.45f));
                continue;
            }
            OutlineBox(guard, frame, box, 1.0f, Premultiplied(255, 206, 96, 1.0f));
            badges.push_back({bag, bag_matches[static_cast<std::size_t>(bag)]});
        }

    // Toolbar.
    const D3DCOLOR panel = Premultiplied(16, 13, 10, 0.88f);
    const D3DCOLOR edge = Premultiplied(150, 120, 72, 0.95f);
    const D3DCOLOR edge_hot = Premultiplied(255, 206, 96, 1.0f);
    FillBox(guard, frame, {BarBox().l - 2.0f, BarBox().t - 2.0f, BarBox().r + 2.0f, BarBox().b + 2.0f},
        Premultiplied(0, 0, 0, 0.55f));
    const bool focused = text_input::Focused();
    FillBox(guard, frame, SearchBox(), focused ? Premultiplied(28, 22, 14, 0.95f) : panel);
    OutlineBox(guard, frame, SearchBox(), 1.0f, focused || hot == Hot::Search ? edge_hot : edge);
    const bool busy = Busy();
    const std::array<std::pair<Box, Hot>, 4> buttons = {{{SortBox(), Hot::Sort}, {ModeBox(), Hot::Mode},
        {StackBox(), Hot::Stack}, {TidyBox(), Hot::Tidy}}};
    for (const auto& [box, id] : buttons)
    {
        const bool lit = hot == id;
        FillBox(guard, frame, box, lit ? Premultiplied(70, 52, 22, 0.95f) : panel);
        OutlineBox(guard, frame, box, 1.0f, lit ? edge_hot : edge);
    }
    if (focused && std::fmod(text_input::FocusedSeconds(), 1.0) < 0.55)
    {
        // Caret after the text: measured from the cached text image.
        overlay::TextStyle style;
        style.font = L"Segoe UI";
        style.weight = FW_SEMIBOLD;
        style.pixels = std::max(9, static_cast<int>(std::lround(11.0f * frame.scale * frame.sy)));
        style.outline = 1;
        float caret = frame.X(SearchBox().l + 5.0f);
        if (!query.empty())
            if (const overlay::TextImage* image = g_text.Get(device, query, style))
                caret += static_cast<float>(image->width) - 2.0f;
        guard.BeginColour();
        overlay::FillRect(guard, caret, frame.Y(SearchBox().t + 4.0f), caret + std::max(1.0f, frame.scale),
            frame.Y(SearchBox().b - 4.0f), Premultiplied(255, 230, 170, 1.0f));
    }

    // Text last (texture state).
    const float mid_search = (SearchBox().t + SearchBox().b) * 0.5f;
    if (query.empty() && !focused)
        DrawText(guard, device, frame, "Search items...  (type, lvl>40, armour)", SearchBox().l + 5.0f, mid_search,
            10.5f, Premultiplied(150, 140, 120, 1.0f), false, FW_NORMAL);
    else if (!query.empty())
        DrawText(guard, device, frame, query, SearchBox().l + 5.0f, mid_search, 11.0f,
            Premultiplied(255, 236, 190, 1.0f), false);
    if (!query.empty())
    {
        const Box clear = ClearBox();
        DrawText(guard, device, frame, "x", (clear.l + clear.r) * 0.5f, (clear.t + clear.b) * 0.5f - 1.0f, 12.0f,
            hot == Hot::Clear ? Premultiplied(255, 206, 96, 1.0f) : Premultiplied(200, 190, 170, 1.0f), true);
    }
    const auto label = [&](const Box& box, const char* text, D3DCOLOR colour) {
        DrawText(guard, device, frame, text, (box.l + box.r) * 0.5f, (box.t + box.b) * 0.5f, 11.0f, colour, true);
    };
    const D3DCOLOR text_colour = Premultiplied(240, 228, 200, 1.0f);
    label(SortBox(), busy ? "Stop" : "Sort", busy ? Premultiplied(255, 150, 120, 1.0f) : text_colour);
    label(ModeBox(), ModeLabel(g_mode), Premultiplied(255, 214, 120, 1.0f));
    label(StackBox(), "Stack", text_colour);
    label(TidyBox(), "Tidy", text_colour);
    for (const auto& [bag, count] : badges)
    {
        const Box box = BagBox(bag);
        DrawText(guard, device, frame, std::to_string(count), box.l - 4.0f, box.t + 6.0f, 10.0f,
            Premultiplied(255, 214, 120, 1.0f), true, FW_BOLD);
    }
}
}  // namespace

void SetPanelTransformSource(PanelTransformSource source)
{
    g_source = source;
}

std::optional<PanelTransform> StatsPanelTransform()
{
    return g_source != nullptr ? g_source() : std::nullopt;
}

std::optional<ui::Rect> DrawnStatsPanel()
{
    const std::uintptr_t manager = U32(game::Address(sym::UiManager.va));
    const std::uintptr_t window = manager != 0U ? U32(manager + kInventoryWindowOffset) : 0U;
    if (window == 0U || g_source == nullptr) return std::nullopt;
    const std::optional<PanelTransform> panel = g_source();
    if (!panel) return std::nullopt;
    const float width = static_cast<float>(ReadOr<int>(window + kWindowWidth, 0)) * panel->scale;
    const float height = static_cast<float>(ReadOr<int>(window + kWindowHeight, 0)) * panel->scale;
    if (width <= 0.0f || height <= 0.0f) return std::nullopt;
    return ui::Rect{static_cast<int>(panel->drawn_left), static_cast<int>(panel->drawn_top),
        static_cast<int>(width), static_cast<int>(height)};
}

void DrawOverlay(IDirect3DDevice9* device, const overlay::DeviceCalls& calls, const std::vector<Item>& items)
{
    EnsureSubclass();
    const std::optional<View> frame = CurrentFrame(device);
    {
        std::scoped_lock lock(g_mutex);
        g_frame = frame;
        if (!frame) g_clicks.clear();
    }
    if (!frame)
    {
        if (text_input::Focused()) text_input::Blur();
        return;
    }
    // The search applies live while typing; Enter also reports the count in
    // chat, Esc just leaves the box.
    HandleClicks(*frame);
    switch (text_input::Update(GameWindow()))
    {
    case text_input::Event::Submitted: SetSearch(text_input::Text()); break;
    case text_input::Event::Changed: SetSearchQuiet(text_input::Text()); break;
    case text_input::Event::Cancelled:
    case text_input::Event::None: break;
    }
    Draw(device, calls, *frame, items);
}
}  // namespace btmod::inventory
