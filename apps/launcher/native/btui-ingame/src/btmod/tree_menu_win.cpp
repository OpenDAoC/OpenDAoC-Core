// The Blackthorn tree button at the right end of the Stats panel's tab bar
// and the menu it drops down. Drawn over the interface; clicks on it are
// taken from the game window before the game sees them.
#include "btmod/tree_menu.h"

#include "btmod/chat.h"
#include "btmod/game.h"
#include "btmod/game1127_symbols.generated.h"
#include "btmod/inventory.h"
#include "btmod/tree_menu_icon.generated.h"
#include "btmod/ui.h"

#include <windows.h>
#include <commctrl.h>

#include <algorithm>
#include <cmath>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <mutex>
#include <optional>
#include <string>
#include <vector>

namespace btmod::tree_menu
{
namespace
{
namespace sym = btmod::game1127::sym;
using overlay::Premultiplied;

// Tab bar space: the bar (XML window "stats_index") is 192 x 32 with six
// 28 px tabs at x 12, 40 .. 152 (controls 1000-1005) over sockets painted
// into its background. Moving the tabs 25 px apart from x 4 still covers
// those sockets and ends the last one at x 157, where the tree starts, so
// the tree never hides part of it. The tree stays clear of the resize grip
// over the bar's top-right corner.
constexpr char kTabBarName[] = "stats_index";
constexpr int kFirstTabId = 1000;
constexpr int kTabCount = 6;
constexpr int kTabLeft = 4;
constexpr int kTabStep = 25;
constexpr int kTabSize = 28;
constexpr int kTabTop = 2;
constexpr float kBarWidth = 192.0f;
constexpr float kButtonLeft = static_cast<float>(kTabLeft + kTabStep * (kTabCount - 1) + kTabSize);
constexpr float kButtonTop = static_cast<float>(kTabTop);
constexpr float kButtonSize = 28.0f;
// The menu hangs under the bar, its right edge on the bar's.
constexpr float kMenuWidth = 118.0f;
constexpr float kMenuTop = kButtonTop + kButtonSize + 2.0f;
constexpr float kItemHeight = 19.0f;
constexpr float kDividerHeight = 7.0f;
constexpr float kMenuPad = 4.0f;
constexpr float kHeaderHeight = 18.0f;

constexpr UINT_PTR kSubclassId = 0x6274746d;  // 'bttm'

struct Entry
{
    std::string label;  // empty for a divider
    std::string command;
};

struct Box
{
    float l{}, t{}, r{}, b{};
    bool Contains(float x, float y) const { return x >= l && x < r && y >= t && y < b; }
};

// Bar space -> screen this frame.
struct View
{
    float drawn_x{}, drawn_y{};  // where the bar's origin is drawn, UI space
    float scale{1.0f};
    float vx{}, vy{}, sx{1.0f}, sy{1.0f};  // UI space -> viewport pixels

    float X(float bx) const { return vx + (drawn_x + bx * scale) * sx; }
    float Y(float by) const { return vy + (drawn_y + by * scale) * sy; }
};

struct Click
{
    float x{}, y{};  // bar space
};

// Palette of the custom skin's panels, gold for the lit parts.
const D3DCOLOR kMenuFill = Premultiplied(18, 21, 27, 0.96f);
const D3DCOLOR kMenuEdge = Premultiplied(104, 84, 50, 1.0f);
const D3DCOLOR kMenuEdgeInner = Premultiplied(40, 46, 58, 1.0f);
const D3DCOLOR kRowHot = Premultiplied(214, 178, 102, 0.20f);
const D3DCOLOR kRowHotEdge = Premultiplied(214, 178, 102, 0.85f);
const D3DCOLOR kDivider = Premultiplied(80, 88, 104, 0.8f);
const D3DCOLOR kText = Premultiplied(226, 222, 210, 1.0f);
const D3DCOLOR kTextHot = Premultiplied(255, 226, 150, 1.0f);
const D3DCOLOR kHeader = Premultiplied(214, 178, 102, 1.0f);

std::vector<Entry> g_entries;
bool g_loaded{};
bool g_fonts_loaded{};
overlay::TextCache g_text{64};

std::mutex g_mutex;  // shared with the window procedure
std::optional<View> g_frame;
bool g_open{};
std::vector<Click> g_clicks;
HWND g_subclassed{};

// The button image, resampled to the size it is drawn at.
struct Icon
{
    IDirect3DTexture9* texture{};
    int size{};
    bool lit{};
};
Icon g_icons[2];
IDirect3DDevice9* g_icon_device{};

std::filesystem::path GameDir()
{
    wchar_t path[MAX_PATH]{};
    if (GetModuleFileNameW(GetModuleHandleW(L"game1127.dll"), path, MAX_PATH) == 0) return {};
    return std::filesystem::path(path).parent_path();
}

std::string Trim(const std::string& text)
{
    const auto first = text.find_first_not_of(" \t\r\n");
    if (first == std::string::npos) return {};
    const auto last = text.find_last_not_of(" \t\r\n");
    return text.substr(first, last - first + 1);
}

const char* const kDefaultConfig =
    "# Blackthorn tree menu (the tree button on the Stats panel's tab bar).\n"
    "# One entry per line: Label = /command. A line of - draws a divider.\n"
    "Craft = /craft\n"
    "Map = /btmap\n"
    "Items = /items\n"
    "Standing = /standing\n"
    "Group = /grp\n"
    "-\n"
    "Wiki = /wiki\n";

void LoadEntries()
{
    if (g_loaded) return;
    g_loaded = true;
    const std::filesystem::path file = GameDir() / L"btmod-menu.txt";
    std::error_code error;
    if (!std::filesystem::exists(file, error))
    {
        std::ofstream out(file, std::ios::trunc);
        out << kDefaultConfig;
    }
    std::ifstream in(file);
    std::string line;
    std::vector<Entry> entries;
    const auto parse = [&entries](const std::string& raw) {
        const std::string text = Trim(raw);
        if (text.empty() || text[0] == '#') return;
        if (text.find_first_not_of('-') == std::string::npos)
        {
            if (!entries.empty() && !entries.back().label.empty()) entries.push_back({});
            return;
        }
        const auto equals = text.find('=');
        if (equals == std::string::npos) return;
        Entry entry{Trim(text.substr(0, equals)), Trim(text.substr(equals + 1))};
        if (entry.label.empty() || entry.command.empty()) return;
        if (entry.command[0] != '/') entry.command.insert(entry.command.begin(), '/');
        entries.push_back(std::move(entry));
    };
    if (in)
        while (std::getline(in, line)) parse(line);
    if (entries.empty())
    {
        std::string defaults = kDefaultConfig;
        std::size_t start = 0;
        while (start < defaults.size())
        {
            const std::size_t end = defaults.find('\n', start);
            parse(defaults.substr(start, end - start));
            if (end == std::string::npos) break;
            start = end + 1;
        }
    }
    while (!entries.empty() && entries.back().label.empty()) entries.pop_back();
    g_entries = std::move(entries);
}

void LoadFonts()
{
    if (g_fonts_loaded) return;
    g_fonts_loaded = true;
    for (const wchar_t* file : {L"myriadpro-regular.ttf", L"myriadpro-semibold.ttf"})
    {
        const std::filesystem::path path = GameDir() / L"ui" / L"fonts" / file;
        AddFontResourceExW(path.c_str(), FR_PRIVATE, nullptr);
    }
}

// --- layout -------------------------------------------------------------------

Box ButtonBox() { return {kButtonLeft, kButtonTop, kButtonLeft + kButtonSize, kButtonTop + kButtonSize}; }

float MenuHeight()
{
    float height = kMenuPad * 2.0f + kHeaderHeight;
    for (const Entry& entry : g_entries) height += entry.label.empty() ? kDividerHeight : kItemHeight;
    return height;
}

Box MenuBox()
{
    return {kBarWidth - kMenuWidth, kMenuTop, kBarWidth, kMenuTop + MenuHeight()};
}

// Index of the entry under (x, y), or -1.
int EntryAt(float x, float y)
{
    const Box menu = MenuBox();
    if (!menu.Contains(x, y)) return -1;
    float top = menu.t + kMenuPad + kHeaderHeight;
    for (std::size_t i = 0; i < g_entries.size(); ++i)
    {
        const float height = g_entries[i].label.empty() ? kDividerHeight : kItemHeight;
        if (y >= top && y < top + height) return g_entries[i].label.empty() ? -1 : static_cast<int>(i);
        top += height;
    }
    return -1;
}

// --- input --------------------------------------------------------------------

HWND GameWindow()
{
    return reinterpret_cast<HWND>(static_cast<std::uintptr_t>(
        ReadOr<std::uint32_t>(game::Address(sym::GameWindow.va), 0U)));
}

// Spaces the native tabs to make room for the tree. False when the bar is not
// the layout this was made for (another skin), so nothing is drawn.
bool ArrangeTabs()
{
    const ui::Window bar = ui::FindWindowByName(kTabBarName);
    if (!bar || static_cast<float>(bar.rect().width) != kBarWidth) return false;
    for (int i = 0; i < kTabCount; ++i)
    {
        const ui::Control tab = bar.FindControl(kFirstTabId + i);
        if (!tab) return false;
        const ui::Rect rect = tab.rect();
        const int x = kTabLeft + kTabStep * i;
        if (rect.x != x || rect.y != kTabTop) tab.SetPos(x, kTabTop);
    }
    return true;
}

std::optional<View> CurrentView(IDirect3DDevice9* device)
{
    const std::optional<inventory::PanelTransform> panel = inventory::StatsPanelTransform();
    if (!panel) return std::nullopt;
    D3DVIEWPORT9 viewport{};
    const ui::Rect screen = ui::Screen();
    if (FAILED(device->GetViewport(&viewport)) || screen.width <= 0 || screen.height <= 0) return std::nullopt;
    View view;
    view.drawn_x = panel->drawn_left;
    view.drawn_y = panel->drawn_top;
    view.scale = panel->scale > 0.0f ? panel->scale : 1.0f;
    view.vx = static_cast<float>(viewport.X);
    view.vy = static_cast<float>(viewport.Y);
    view.sx = static_cast<float>(viewport.Width) / static_cast<float>(screen.width);
    view.sy = static_cast<float>(viewport.Height) / static_cast<float>(screen.height);
    return view;
}

std::optional<std::pair<float, float>> ToBarSpace(const View& view, HWND window, POINT client)
{
    RECT area{};
    const ui::Rect screen = ui::Screen();
    if (!GetClientRect(window, &area) || area.right <= 0 || area.bottom <= 0 || screen.width <= 0) return std::nullopt;
    const float ui_x = static_cast<float>(client.x) * screen.width / area.right;
    const float ui_y = static_cast<float>(client.y) * screen.height / area.bottom;
    return std::make_pair((ui_x - view.drawn_x) / view.scale, (ui_y - view.drawn_y) / view.scale);
}

LRESULT CALLBACK MenuSubclass(HWND window, UINT message, WPARAM w_param, LPARAM l_param, UINT_PTR, DWORD_PTR)
{
    const bool left = message == WM_LBUTTONDOWN || message == WM_LBUTTONDBLCLK;
    const bool other = message == WM_RBUTTONDOWN || message == WM_MBUTTONDOWN;
    const bool up = message == WM_LBUTTONUP;
    if (left || other || up)
    {
        std::scoped_lock lock(g_mutex);
        if (g_frame)
        {
            const POINT client{static_cast<short>(LOWORD(l_param)), static_cast<short>(HIWORD(l_param))};
            if (const auto point = ToBarSpace(*g_frame, window, client))
            {
                const auto [x, y] = *point;
                const bool ours = ButtonBox().Contains(x, y) || (g_open && MenuBox().Contains(x, y));
                if (ours)
                {
                    if (left) g_clicks.push_back({x, y});
                    return 0;
                }
                // A click anywhere else closes the menu and still reaches the game.
                if ((left || other) && g_open) g_open = false;
            }
        }
    }
    else if (message == WM_KEYDOWN && w_param == VK_ESCAPE)
    {
        std::scoped_lock lock(g_mutex);
        if (g_open)
        {
            g_open = false;
            return 0;
        }
    }
    return DefSubclassProc(window, message, w_param, l_param);
}

void EnsureSubclass()
{
    const HWND window = GameWindow();
    if (window == nullptr || window == g_subclassed) return;
    if (SetWindowSubclass(window, &MenuSubclass, kSubclassId, 0)) g_subclassed = window;
}

void HandleClicks()
{
    std::vector<Click> clicks;
    bool open{};
    {
        std::scoped_lock lock(g_mutex);
        clicks.swap(g_clicks);
        open = g_open;
    }
    std::string run;
    for (const Click& click : clicks)
    {
        if (ButtonBox().Contains(click.x, click.y))
        {
            open = !open;
            continue;
        }
        if (!open) continue;
        const int index = EntryAt(click.x, click.y);
        if (index >= 0)
        {
            run = g_entries[static_cast<std::size_t>(index)].command;
            open = false;
        }
    }
    {
        std::scoped_lock lock(g_mutex);
        g_open = open;
    }
    if (!run.empty()) chat::SubmitAsTyped(run);
}

std::optional<std::pair<float, float>> PointerInBar(const View& view)
{
    POINT point{};
    const HWND window = GameWindow();
    if (window == nullptr || !GetCursorPos(&point) || !ScreenToClient(window, &point)) return std::nullopt;
    return ToBarSpace(view, window, point);
}

// --- drawing ------------------------------------------------------------------

void ReleaseIcons()
{
    for (Icon& icon : g_icons)
    {
        if (icon.texture != nullptr) icon.texture->Release();
        icon = {};
    }
}

// The source image area-averaged (or bilinearly enlarged) to size x size.
std::vector<std::uint32_t> Resample(const std::uint32_t* source, int size)
{
    const int n = kTreeIconSize;
    std::vector<std::uint32_t> out(static_cast<std::size_t>(size) * size);
    const float step = static_cast<float>(n) / size;
    for (int y = 0; y < size; ++y)
        for (int x = 0; x < size; ++x)
        {
            float sum[4]{};
            float weight = 0.0f;
            if (step >= 1.0f)
            {
                const float x0 = x * step, x1 = x0 + step, y0 = y * step, y1 = y0 + step;
                for (int sy = static_cast<int>(y0); sy < static_cast<int>(std::ceil(y1)) && sy < n; ++sy)
                    for (int sx = static_cast<int>(x0); sx < static_cast<int>(std::ceil(x1)) && sx < n; ++sx)
                    {
                        const float wx = std::min<float>(x1, sx + 1.0f) - std::max<float>(x0, static_cast<float>(sx));
                        const float wy = std::min<float>(y1, sy + 1.0f) - std::max<float>(y0, static_cast<float>(sy));
                        const float w = wx * wy;
                        if (w <= 0.0f) continue;
                        const std::uint32_t p = source[sy * n + sx];
                        for (int c = 0; c < 4; ++c) sum[c] += w * static_cast<float>((p >> (c * 8)) & 0xffU);
                        weight += w;
                    }
            }
            else
            {
                const float fx = std::clamp((x + 0.5f) * step - 0.5f, 0.0f, n - 1.0f);
                const float fy = std::clamp((y + 0.5f) * step - 0.5f, 0.0f, n - 1.0f);
                const int ix = static_cast<int>(fx), iy = static_cast<int>(fy);
                const int jx = std::min(ix + 1, n - 1), jy = std::min(iy + 1, n - 1);
                const float ax = fx - ix, ay = fy - iy;
                const std::pair<int, float> taps[4] = {{iy * n + ix, (1 - ax) * (1 - ay)}, {iy * n + jx, ax * (1 - ay)},
                    {jy * n + ix, (1 - ax) * ay}, {jy * n + jx, ax * ay}};
                for (const auto& [i, w] : taps)
                    for (int c = 0; c < 4; ++c) sum[c] += w * static_cast<float>((source[i] >> (c * 8)) & 0xffU);
                weight = 1.0f;
            }
            std::uint32_t pixel = 0U;
            if (weight > 0.0f)
                for (int c = 0; c < 4; ++c)
                    pixel |= static_cast<std::uint32_t>(std::clamp(std::lround(sum[c] / weight), 0L, 255L)) << (c * 8);
            out[static_cast<std::size_t>(y) * size + x] = pixel;
        }
    return out;
}

IDirect3DTexture9* IconTexture(IDirect3DDevice9* device, int size, bool lit)
{
    if (device != g_icon_device)
    {
        ReleaseIcons();
        g_icon_device = device;
    }
    size = std::clamp(size, 8, 256);
    Icon& icon = g_icons[lit ? 1 : 0];
    if (icon.texture != nullptr && icon.size == size) return icon.texture;
    if (icon.texture != nullptr) icon.texture->Release();
    icon = {};
    const std::vector<std::uint32_t> pixels = Resample(lit ? kTreeIconLit : kTreeIcon, size);
    IDirect3DTexture9* texture{};
    D3DLOCKED_RECT locked{};
    if (FAILED(device->CreateTexture(size, size, 1, 0, D3DFMT_A8R8G8B8, D3DPOOL_MANAGED, &texture, nullptr)) ||
        FAILED(texture->LockRect(0, &locked, nullptr, 0)))
    {
        if (texture != nullptr) texture->Release();
        return nullptr;
    }
    for (int y = 0; y < size; ++y)
        std::memcpy(static_cast<std::uint8_t*>(locked.pBits) + static_cast<std::ptrdiff_t>(y) * locked.Pitch,
            pixels.data() + static_cast<std::size_t>(y) * size, static_cast<std::size_t>(size) * 4U);
    texture->UnlockRect(0);
    icon = {texture, size, lit};
    return texture;
}

void FillBox(overlay::StateGuard& guard, const View& view, const Box& box, D3DCOLOR colour)
{
    overlay::FillRect(guard, std::round(view.X(box.l)), std::round(view.Y(box.t)), std::round(view.X(box.r)),
        std::round(view.Y(box.b)), colour);
}

void OutlineBox(overlay::StateGuard& guard, const View& view, const Box& box, D3DCOLOR colour)
{
    overlay::OutlineRect(guard, std::round(view.X(box.l)), std::round(view.Y(box.t)), std::round(view.X(box.r)),
        std::round(view.Y(box.b)), std::max(1.0f, std::round(view.scale * view.sx)), colour);
}

void Text(overlay::StateGuard& guard, IDirect3DDevice9* device, const View& view, const std::string& text,
    float bx, float by, float px, D3DCOLOR colour, bool bold)
{
    overlay::TextStyle style;
    style.font = bold ? L"Myriad Pro Light" : L"Myriad Pro";  // semibold's legacy family name
    style.weight = bold ? FW_BOLD : FW_NORMAL;
    style.pixels = std::max(9, static_cast<int>(std::lround(px * view.scale * view.sy)));
    style.outline = 1;
    const overlay::TextImage* image = g_text.Get(device, text, style);
    if (image == nullptr) return;
    guard.BeginTextured(image->texture, false);
    overlay::DrawImageAt(guard, *image, view.X(bx), view.Y(by) - image->height * 0.5f, colour);
}

void Draw(IDirect3DDevice9* device, const overlay::DeviceCalls& calls, const View& view, bool open)
{
    const auto pointer = PointerInBar(view);
    const bool button_hot = pointer && ButtonBox().Contains(pointer->first, pointer->second);
    const int entry_hot = open && pointer ? EntryAt(pointer->first, pointer->second) : -1;

    overlay::StateGuard guard(device, calls);

    // The button.
    const Box button = ButtonBox();
    const float left = std::round(view.X(button.l));
    const float top = std::round(view.Y(button.t));
    const int size = static_cast<int>(std::lround(kButtonSize * view.scale * view.sx));
    if (IDirect3DTexture9* texture = IconTexture(device, size, button_hot || open))
    {
        guard.BeginTextured(texture, false);
        overlay::DrawTexture(guard, left, top, left + size, top + size, 0.0f, 0.0f, 1.0f, 1.0f,
            Premultiplied(255, 255, 255, 1.0f));
    }
    if (!open) return;

    // The menu.
    const Box menu = MenuBox();
    guard.BeginColour();
    FillBox(guard, view, {menu.l + 2.0f, menu.t + 2.0f, menu.r + 2.0f, menu.b + 2.0f}, Premultiplied(0, 0, 0, 0.45f));
    FillBox(guard, view, menu, kMenuFill);
    OutlineBox(guard, view, menu, kMenuEdge);
    OutlineBox(guard, view, {menu.l + 1.0f, menu.t + 1.0f, menu.r - 1.0f, menu.b - 1.0f}, kMenuEdgeInner);
    const float header_bottom = menu.t + kMenuPad + kHeaderHeight;
    FillBox(guard, view, {menu.l + 6.0f, header_bottom - 2.0f, menu.r - 6.0f, header_bottom - 1.0f}, kMenuEdge);
    float row = header_bottom;
    for (std::size_t i = 0; i < g_entries.size(); ++i)
    {
        if (g_entries[i].label.empty())
        {
            const float mid = std::floor(row + kDividerHeight * 0.5f);
            FillBox(guard, view, {menu.l + 8.0f, mid, menu.r - 8.0f, mid + 1.0f}, kDivider);
            row += kDividerHeight;
            continue;
        }
        if (static_cast<int>(i) == entry_hot)
        {
            const Box hot{menu.l + 3.0f, row, menu.r - 3.0f, row + kItemHeight};
            FillBox(guard, view, hot, kRowHot);
            FillBox(guard, view, {hot.l, hot.t, hot.l + 2.0f, hot.b}, kRowHotEdge);
        }
        row += kItemHeight;
    }

    // Text last (texture state).
    Text(guard, device, view, "Blackthorn", menu.l + 10.0f, menu.t + kMenuPad + kHeaderHeight * 0.5f - 1.0f, 12.0f,
        kHeader, true);
    row = header_bottom;
    for (std::size_t i = 0; i < g_entries.size(); ++i)
    {
        if (g_entries[i].label.empty())
        {
            row += kDividerHeight;
            continue;
        }
        const bool hot = static_cast<int>(i) == entry_hot;
        Text(guard, device, view, g_entries[i].label, menu.l + 12.0f, row + kItemHeight * 0.5f, 12.0f,
            hot ? kTextHot : kText, false);
        row += kItemHeight;
    }
}
}  // namespace

void Frame(IDirect3DDevice9* device, const overlay::DeviceCalls& calls)
{
    if (device == nullptr) return;
    LoadEntries();
    LoadFonts();
    EnsureSubclass();
    std::optional<View> view = CurrentView(device);
    if (view && !ArrangeTabs()) view.reset();
    bool open{};
    {
        std::scoped_lock lock(g_mutex);
        g_frame = view;
        if (!view)
        {
            g_clicks.clear();
            g_open = false;
        }
        open = g_open;
    }
    if (!view) return;
    HandleClicks();
    {
        std::scoped_lock lock(g_mutex);
        open = g_open;
    }
    Draw(device, calls, *view, open);
}
}  // namespace btmod::tree_menu
