// The quest tracker: the journal's quests and objective counts at the right
// edge of the screen, read from the client's journal table.
#include "btmod/quest_tracker.h"

#include "btmod/chat.h"
#include "btmod/game.h"
#include "btmod/game1127_symbols.generated.h"
#include "btmod/inventory.h"
#include "btmod/quest_tracker_model.h"
#include "btmod/ui.h"

#include <windows.h>
#include <commctrl.h>

#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <filesystem>
#include <fstream>
#include <map>
#include <mutex>
#include <optional>
#include <set>
#include <sstream>
#include <string>
#include <vector>

namespace btmod::quest_tracker
{
namespace
{
namespace sym = btmod::game1127::sym;
using overlay::Premultiplied;
using Clock = std::chrono::steady_clock;
using namespace std::chrono_literals;

// The journal: one 16-byte entry per QuestEntry index (0x41e350). Index 0 is
// the personal task line; 1.73+ servers send quests at 1-25.
//   +0 name (char*), +4 older quests' step text (char*), +8 goal block,
//   +0xe level (u16).
// Goal block (0x41e1c6): +0 description char[256], +0x100 goal count (u8),
// goals from +0x104, 0x1f0 bytes each: +0 text length (u16), +4 text (char*),
// +0x10 goal type (u16), +0x1a achieved (u8).
constexpr std::uintptr_t kJournalVa = 0x0161d6d0U;
constexpr std::uintptr_t kEntrySize = 0x10U;
constexpr std::uintptr_t kEntryName = 0x0U;
constexpr std::uintptr_t kEntryStep = 0x4U;
constexpr std::uintptr_t kEntryGoals = 0x8U;
constexpr std::uintptr_t kEntryLevel = 0xeU;
constexpr std::uintptr_t kGoalCount = 0x100U;
constexpr std::uintptr_t kGoalFirst = 0x104U;
constexpr std::uintptr_t kGoalSize = 0x1f0U;
constexpr std::uintptr_t kGoalLength = 0x0U;
constexpr std::uintptr_t kGoalText = 0x4U;
constexpr std::uintptr_t kGoalType = 0x10U;
constexpr std::uintptr_t kGoalAchieved = 0x1aU;
constexpr int kFirstSlot = 1;
constexpr int kLastSlot = 25;
constexpr int kJournalSize = 25;
constexpr int kMaxGoals = 10;  // what fits in the 0x1464-byte block

constexpr auto kReadEvery = 250ms;
constexpr auto kWorldCheckEvery = 1s;
constexpr auto kFlashTime = 1600ms;
constexpr UINT_PTR kSubclassId = 0x62747174;  // 'btqt'
constexpr float kDragThreshold = 4.0f;

const wchar_t* const kFont = L"Palatino Linotype";

// --- settings -------------------------------------------------------------

struct Config
{
    bool shown{true};
    bool collapsed{};
    float x{-1.0f}, y{-1.0f};  // top-left as a fraction of the screen; -1 = default
    float scale{1.0f};
    float width{290.0f};  // at 1080p, before scale
    float max_height{0.6f};  // fraction of the screen
    float background{0.22f};  // backdrop opacity
    bool levels{true};  // "[15]" before titles
    bool finished{true};  // keep finished objectives listed
    bool flash{true};  // flash lines whose count moved
    bool locked{};  // no moving or resizing
    std::set<std::string> untracked;
    std::set<std::string> folded;
};

Config g_config;
bool g_config_loaded{};

std::filesystem::path ConfigPath()
{
    wchar_t game_path[MAX_PATH]{};
    if (GetModuleFileNameW(GetModuleHandleW(L"game1127.dll"), game_path, MAX_PATH) == 0) return {};
    return std::filesystem::path(game_path).parent_path() / L"btmod-quests.txt";
}

constexpr float kMinWidth = 180.0f, kMaxWidth = 600.0f;
constexpr float kMinHeight = 0.15f, kMaxHeight = 0.9f;

void ClampConfig()
{
    g_config.scale = std::clamp(g_config.scale, 0.6f, 2.0f);
    g_config.width = std::clamp(g_config.width, kMinWidth, kMaxWidth);
    g_config.max_height = std::clamp(g_config.max_height, kMinHeight, kMaxHeight);
    g_config.background = std::clamp(g_config.background, 0.0f, 0.85f);
}

void LoadConfig()
{
    if (g_config_loaded) return;
    g_config_loaded = true;
    std::ifstream in(ConfigPath());
    std::string line;
    while (std::getline(in, line))
    {
        if (!line.empty() && line.back() == '\r') line.pop_back();
        if (line.empty() || line[0] == '#') continue;
        const std::size_t space = line.find(' ');
        const std::string word = line.substr(0, space);
        const std::string rest = space == std::string::npos ? std::string() : line.substr(space + 1);
        std::istringstream values(rest);
        if (word == "shown") values >> g_config.shown;
        else if (word == "collapsed") values >> g_config.collapsed;
        else if (word == "position") values >> g_config.x >> g_config.y;
        else if (word == "scale") values >> g_config.scale;
        else if (word == "width") values >> g_config.width;
        else if (word == "max_height") values >> g_config.max_height;
        else if (word == "background") values >> g_config.background;
        else if (word == "levels") values >> g_config.levels;
        else if (word == "finished") values >> g_config.finished;
        else if (word == "flash") values >> g_config.flash;
        else if (word == "locked") values >> g_config.locked;
        else if (word == "untrack" && !rest.empty()) g_config.untracked.insert(rest);
        else if (word == "fold" && !rest.empty()) g_config.folded.insert(rest);
    }
    ClampConfig();
}

void SaveConfig()
{
    std::ofstream out(ConfigPath(), std::ios::trunc);
    out << "# btmod quest tracker (see /tracker help)\n";
    out << "shown " << (g_config.shown ? 1 : 0) << '\n';
    out << "collapsed " << (g_config.collapsed ? 1 : 0) << '\n';
    char position[64]{};
    std::snprintf(position, sizeof(position), "position %.4f %.4f\n", g_config.x, g_config.y);
    out << position;
    char scale[32]{};
    std::snprintf(scale, sizeof(scale), "scale %.2f\n", g_config.scale);
    out << scale;
    char sizes[96]{};
    std::snprintf(sizes, sizeof(sizes), "width %.0f\nmax_height %.2f\nbackground %.2f\n", g_config.width,
        g_config.max_height, g_config.background);
    out << sizes;
    out << "levels " << (g_config.levels ? 1 : 0) << '\n';
    out << "finished " << (g_config.finished ? 1 : 0) << '\n';
    out << "flash " << (g_config.flash ? 1 : 0) << '\n';
    out << "locked " << (g_config.locked ? 1 : 0) << '\n';
    for (const std::string& name : g_config.untracked) out << "untrack " << name << '\n';
    for (const std::string& name : g_config.folded) out << "fold " << name << '\n';
}

// --- reading the journal --------------------------------------------------

// Printable ASCII only (the text cache widens bytes as they are).
std::string Clean(const std::string& text)
{
    std::string out;
    out.reserve(text.size());
    for (const char c : text)
    {
        const auto byte = static_cast<unsigned char>(c);
        if (byte == '\r' || byte == '\n' || byte == '\t') out += ' ';
        else if (byte >= 0x20 && byte < 0x7f) out += c;
    }
    return out;
}

// A NUL-terminated string, read without crossing into an unmapped page.
std::string ReadCString(std::uintptr_t address, std::size_t max)
{
    std::string out;
    while (address != 0U && out.size() < max)
    {
        char chunk[64]{};
        const std::size_t page_left = 0x1000U - (address & 0xfffU);
        const std::size_t size = std::min<std::size_t>({sizeof(chunk), page_left, max - out.size()});
        if (!ReadBytes(address, chunk, size)) break;
        for (std::size_t i = 0; i < size; ++i)
        {
            if (chunk[i] == '\0') return out;
            out += chunk[i];
        }
        address += size;
    }
    return out;
}

std::vector<Quest> ReadJournal()
{
    std::vector<Quest> quests;
    const std::uintptr_t table = game::Address(kJournalVa);
    if (table == 0U) return quests;
    for (int slot = kFirstSlot; slot <= kLastSlot; ++slot)
    {
        const std::uintptr_t entry = table + static_cast<std::uintptr_t>(slot) * kEntrySize;
        const auto name_at = ReadOr<std::uint32_t>(entry + kEntryName, 0U);
        if (name_at == 0U) continue;
        Quest quest;
        quest.slot = slot;
        quest.name = Clean(ReadCString(name_at, 200));
        if (quest.name.empty()) continue;
        quest.level = ReadOr<std::uint16_t>(entry + kEntryLevel, 0);
        if (const auto block = ReadOr<std::uint32_t>(entry + kEntryGoals, 0U); block != 0U)
        {
            const int count = std::min<int>(ReadOr<std::uint8_t>(block + kGoalCount, 0), kMaxGoals);
            for (int index = 0; index < count; ++index)
            {
                const std::uintptr_t record = block + kGoalFirst + static_cast<std::uintptr_t>(index) * kGoalSize;
                Goal goal;
                const std::size_t length = ReadOr<std::uint16_t>(record + kGoalLength, 0);
                goal.text = Clean(ReadCString(ReadOr<std::uint32_t>(record + kGoalText, 0U), std::min<std::size_t>(length, 400)));
                goal.type = ReadOr<std::uint16_t>(record + kGoalType, 0);
                goal.achieved = ReadOr<std::uint8_t>(record + kGoalAchieved, 0) != 0;
                if (!goal.text.empty()) quest.goals.push_back(std::move(goal));
            }
        }
        if (quest.goals.empty())
            if (const auto step = ReadOr<std::uint32_t>(entry + kEntryStep, 0U); step != 0U)
                quest.step = Clean(ReadCString(step, 400));
        quests.push_back(std::move(quest));
    }
    return quests;
}

std::string Signature(const std::vector<Quest>& quests)
{
    std::string out;
    for (const Quest& quest : quests)
    {
        out += std::to_string(quest.slot) + '|' + std::to_string(quest.level) + '|' + quest.name + '|' + quest.step;
        for (const Goal& goal : quest.goals)
            out += '|' + std::to_string(goal.type) + (goal.achieved ? "+" : "-") + goal.text;
        out += '\n';
    }
    return out;
}

// --- layout ---------------------------------------------------------------

enum class Kind
{
    Header,
    Title,
    Objective,
    Ready,
    More,
    Menu,  // the settings button
    Grip,  // the resize corner
    Setting,  // a settings panel button
    Panel,  // the settings panel's background
};

struct Line
{
    Kind kind{};
    std::string text;
    std::string quest;  // quest name for titles and objectives
    std::string flash;  // flash key, empty for none
    float x{}, y{};  // relative to the tracker's top-left, pixels
    float height{};
    float width{};  // measured text width
    int pixels{};
    int weight{};
    bool done{};
    bool folded{};
};

struct Layout
{
    std::vector<Line> lines;
    float width{};
    float height{};
    float header_height{};
    float ui{1.0f};
};

// GDI text measurement matching the text cache's fonts.
class Measurer
{
public:
    ~Measurer()
    {
        for (auto& [key, font] : fonts_) DeleteObject(font);
        if (dc_ != nullptr) DeleteDC(dc_);
    }

    float Width(const std::string& text, int pixels, int weight)
    {
        if (text.empty()) return 0.0f;
        if (dc_ == nullptr) dc_ = CreateCompatibleDC(nullptr);
        HFONT& font = fonts_[{pixels, weight}];
        if (font == nullptr)
            font = CreateFontW(-pixels, 0, 0, 0, weight, FALSE, FALSE, FALSE, DEFAULT_CHARSET, OUT_TT_PRECIS,
                CLIP_DEFAULT_PRECIS, ANTIALIASED_QUALITY, DEFAULT_PITCH, kFont);
        const HGDIOBJ old = SelectObject(dc_, font);
        const std::wstring wide(text.begin(), text.end());
        RECT measure{0, 0, 0, 0};
        DrawTextW(dc_, wide.c_str(), static_cast<int>(wide.size()), &measure, DT_CALCRECT | DT_NOPREFIX | DT_SINGLELINE);
        SelectObject(dc_, old);
        return static_cast<float>(measure.right);
    }

private:
    HDC dc_{};
    std::map<std::pair<int, int>, HFONT> fonts_;
};

Measurer g_measure;

Layout BuildLayout(const std::vector<QuestView>& quests, float viewport_height)
{
    Layout layout;
    const float ui = std::max(0.7f, viewport_height / 1080.0f) * g_config.scale;
    layout.ui = ui;
    layout.width = std::round(g_config.width * ui);
    const int header_px = static_cast<int>(std::lround(18.0f * ui));
    const int title_px = static_cast<int>(std::lround(16.0f * ui));
    const int line_px = static_cast<int>(std::lround(15.0f * ui));
    const float indent = std::round(10.0f * ui);
    const float max_height = viewport_height * g_config.max_height;

    std::vector<Line>& lines = layout.lines;
    float y = 0.0f;
    const auto add = [&](Kind kind, const std::string& text, int pixels, int weight, float x, float spacing) -> Line& {
        Line line;
        line.kind = kind;
        line.text = text;
        line.pixels = pixels;
        line.weight = weight;
        line.x = x;
        line.y = y;
        line.height = std::round(pixels * spacing);
        line.width = g_measure.Width(text, pixels, weight);
        y += line.height;
        lines.push_back(std::move(line));
        return lines.back();
    };

    char header[48]{};
    std::snprintf(header, sizeof(header), "Quests (%d/%d)", static_cast<int>(quests.size()), kJournalSize);
    add(Kind::Header, header, header_px, FW_SEMIBOLD, 0.0f, 1.45f);
    layout.header_height = y;
    if (g_config.collapsed)
    {
        layout.height = y;
        return layout;
    }
    y += std::round(4.0f * ui);

    int tracked = 0;
    for (const QuestView& quest : quests)
    {
        if (g_config.untracked.count(quest.name) != 0) continue;
        if (y > max_height)
        {
            add(Kind::More, "...", title_px, FW_SEMIBOLD, 0.0f, 1.2f);
            break;
        }
        ++tracked;
        const bool folded = g_config.folded.count(quest.name) != 0;
        std::string title = g_config.levels && quest.level > 0 ? "[" + std::to_string(quest.level) + "] " + quest.name : quest.name;
        const auto title_lines = Wrap(title, layout.width, [&](const std::string& text) {
            return g_measure.Width(text, title_px, FW_SEMIBOLD);
        });
        for (std::size_t i = 0; i < title_lines.size(); ++i)
        {
            Line& line = add(Kind::Title, title_lines[i], title_px, FW_SEMIBOLD, i == 0 ? 0.0f : indent, 1.3f);
            line.quest = quest.name;
            line.folded = folded;
            line.flash = "new|" + quest.name;
        }
        if (!folded)
        {
            const auto objective_lines = [&](Kind kind, const std::string& text, const std::string& flash, bool done) {
                const float dash = g_measure.Width("- ", line_px, FW_NORMAL);
                const auto wrapped = Wrap(text, layout.width - indent - dash, [&](const std::string& part) {
                    return g_measure.Width(part, line_px, FW_NORMAL);
                });
                for (std::size_t i = 0; i < wrapped.size(); ++i)
                {
                    Line& line = add(kind, (i == 0 ? "- " : "") + wrapped[i], line_px, FW_NORMAL,
                        i == 0 ? indent : indent + dash, 1.28f);
                    line.quest = quest.name;
                    line.flash = flash;
                    line.done = done;
                }
            };
            if (quest.ready)
            {
                std::string text = "Ready to turn in";
                for (const Objective& objective : quest.objectives)
                    if (objective.finish && !objective.done) text = objective.label;
                objective_lines(Kind::Ready, text, "ready|" + quest.name, false);
            }
            else
            {
                for (std::size_t i = 0; i < quest.objectives.size(); ++i)
                {
                    const Objective& objective = quest.objectives[i];
                    if (objective.done && !g_config.finished) continue;
                    objective_lines(Kind::Objective, objective.Text(), quest.name + "|" + std::to_string(i), objective.done);
                }
            }
        }
        y += std::round(7.0f * ui);
    }
    if (tracked == 0 && !quests.empty())
    {
        Line& line = add(Kind::Objective, "All quests hidden: /tracker all", line_px, FW_NORMAL, 0.0f, 1.3f);
        line.done = true;
    }
    if (quests.empty())
    {
        Line& line = add(Kind::Objective, "No quests", line_px, FW_NORMAL, 0.0f, 1.3f);
        line.done = true;
    }
    layout.height = y;
    return layout;
}

// --- state ----------------------------------------------------------------

std::vector<QuestView> g_quests;
std::string g_signature;
bool g_have_read{};
Clock::time_point g_last_read{};
Clock::time_point g_last_world_check{};
bool g_in_world{};
std::map<std::string, Clock::time_point> g_flash;
Layout g_layout;
bool g_layout_dirty{true};
float g_layout_viewport_height{};
overlay::TextCache g_text{256};
HWND g_subclassed{};

// Settings panel buttons.
enum Action : int
{
    kNoAction,
    kSizeDown,
    kSizeUp,
    kWidthDown,
    kWidthUp,
    kHeightDown,
    kHeightUp,
    kBackgroundDown,
    kBackgroundUp,
    kToggleLevels,
    kToggleFinished,
    kToggleFlash,
    kToggleLocked,
    kShowAll,
    kReset,
    kClose,
};

bool g_settings_open{};

// Shared with the window procedure.
struct Hit
{
    float l{}, t{}, r{}, b{};  // viewport pixels
    Kind kind{};
    std::string quest;
    int action{};
    bool Contains(float x, float y) const { return x >= l && x < r && y >= t && y < b; }
};

struct Press
{
    float x{}, y{};  // viewport pixels
    Kind kind{};
    std::string quest;
    int action{};
    bool shift{};
    float start_left{}, start_top{};
    float start_width{};  // config width at the press
    float start_height{};  // shown height at the press, pixels
    bool dragging{};
};

struct Click
{
    Kind kind{};
    std::string quest;
    int action{};
    bool shift{};
};

std::mutex g_mutex;
bool g_drawn{};
D3DVIEWPORT9 g_viewport{};
Hit g_bounds;  // tracker
Hit g_panel_bounds;  // settings panel, empty when closed
std::vector<Hit> g_hits;
std::optional<Press> g_press;
std::vector<Click> g_clicks;
bool g_moved{};  // moved or resized by a drag, save when it ends
bool g_resized{};  // relayout needed (resize drag)
float g_left{}, g_top{};  // where the tracker was drawn
float g_ui{1.0f};
float g_shown_height{};

// Shown native windows in viewport pixels, for the default position.
struct Box
{
    float l{}, t{}, r{}, b{};
};
std::vector<Box> g_obstacles;
Clock::time_point g_obstacles_at{};

void RefreshObstacles()
{
    const Clock::time_point now = Clock::now();
    if (now - g_obstacles_at < 500ms) return;
    g_obstacles_at = now;
    g_obstacles.clear();
    const ui::Rect screen = ui::Screen();
    if (screen.width <= 0 || screen.height <= 0) return;
    const float sx = static_cast<float>(g_viewport.Width) / screen.width;
    const float sy = static_cast<float>(g_viewport.Height) / screen.height;
    std::vector<ui::Rect> rects = ui::ShownWindowRects();
    if (const auto stats = inventory::DrawnStatsPanel()) rects.push_back(*stats);
    for (const ui::Rect& rect : rects)
    {
        // Skip screen-sized layers.
        if (rect.width > screen.width / 2 || rect.height > screen.height * 4 / 5) continue;
        g_obstacles.push_back({g_viewport.X + rect.x * sx, g_viewport.Y + rect.y * sy,
            g_viewport.X + (rect.x + rect.width) * sx, g_viewport.Y + (rect.y + rect.height) * sy});
    }
}

std::uint32_t U32(std::uintptr_t address)
{
    return ReadOr<std::uint32_t>(address, 0U);
}

HWND GameWindow()
{
    return reinterpret_cast<HWND>(static_cast<std::uintptr_t>(U32(game::Address(sym::GameWindow.va))));
}

// A client-area point in viewport pixels.
std::optional<std::pair<float, float>> ToViewport(HWND window, LPARAM l_param)
{
    RECT area{};
    if (!GetClientRect(window, &area) || area.right <= 0 || area.bottom <= 0 || g_viewport.Width == 0U) return std::nullopt;
    const float x = static_cast<float>(static_cast<short>(LOWORD(l_param)));
    const float y = static_cast<float>(static_cast<short>(HIWORD(l_param)));
    return std::make_pair(g_viewport.X + x * g_viewport.Width / area.right,
        g_viewport.Y + y * g_viewport.Height / area.bottom);
}

std::optional<std::pair<float, float>> CursorInViewport()
{
    const HWND window = GameWindow();
    POINT point{};
    if (window == nullptr || !GetCursorPos(&point) || !ScreenToClient(window, &point)) return std::nullopt;
    return ToViewport(window, MAKELPARAM(point.x, point.y));
}

LRESULT CALLBACK TrackerSubclass(HWND window, UINT message, WPARAM w_param, LPARAM l_param, UINT_PTR, DWORD_PTR)
{
    if (message == WM_LBUTTONDOWN || message == WM_MOUSEMOVE || message == WM_LBUTTONUP)
    {
        std::scoped_lock lock(g_mutex);
        const auto point = ToViewport(window, l_param);
        const bool on_us = point && g_drawn &&
            (g_bounds.Contains(point->first, point->second) || g_panel_bounds.Contains(point->first, point->second));
        if (message == WM_LBUTTONDOWN && on_us)
        {
            Press press;
            press.x = point->first;
            press.y = point->second;
            press.kind = g_panel_bounds.Contains(press.x, press.y) ? Kind::Panel : Kind::Objective;
            for (const Hit& hit : g_hits)
                if (hit.Contains(press.x, press.y))
                {
                    press.kind = hit.kind;
                    press.quest = hit.quest;
                    press.action = hit.action;
                    break;
                }
            press.shift = (w_param & MK_SHIFT) != 0;
            press.start_left = g_left;
            press.start_top = g_top;
            press.start_width = g_config.width;
            press.start_height = g_shown_height;
            g_press = press;
            SetCapture(window);
            return 0;
        }
        if (g_press && message == WM_MOUSEMOVE && point)
        {
            const float dx = point->first - g_press->x;
            const float dy = point->second - g_press->y;
            if (!g_press->dragging && std::hypot(dx, dy) >= kDragThreshold) g_press->dragging = true;
            const bool movable = g_press->kind == Kind::Header || g_press->kind == Kind::Objective ||
                g_press->kind == Kind::Title || g_press->kind == Kind::Ready || g_press->kind == Kind::More;
            if (g_press->dragging && !g_config.locked && g_viewport.Width > 0U && g_viewport.Height > 0U)
            {
                if (g_press->kind == Kind::Grip)
                {
                    g_config.width = std::clamp(g_press->start_width + dx / g_ui, kMinWidth, kMaxWidth);
                    g_config.max_height = std::clamp((g_press->start_height + dy) / g_viewport.Height, kMinHeight, kMaxHeight);
                    g_resized = true;
                    g_moved = true;
                }
                else if (movable)
                {
                    g_config.x = (g_press->start_left + dx - g_viewport.X) / g_viewport.Width;
                    g_config.y = (g_press->start_top + dy - g_viewport.Y) / g_viewport.Height;
                    g_moved = true;
                }
            }
            return 0;
        }
        if (g_press && message == WM_LBUTTONUP)
        {
            if (GetCapture() == window) ReleaseCapture();
            if (!g_press->dragging) g_clicks.push_back({g_press->kind, g_press->quest, g_press->action, g_press->shift});
            g_press.reset();
            return 0;
        }
    }
    return DefSubclassProc(window, message, w_param, l_param);
}

void EnsureSubclass()
{
    const HWND window = GameWindow();
    if (window == nullptr || window == g_subclassed) return;
    if (SetWindowSubclass(window, &TrackerSubclass, kSubclassId, 0)) g_subclassed = window;
}

// A settings button; true when it changed the config.
bool Apply(int action)
{
    const auto step = [](float& value, float by, float low, float high) {
        value = std::clamp(std::round((value + by) / std::fabs(by)) * std::fabs(by), low, high);
    };
    switch (action)
    {
    case kSizeDown: step(g_config.scale, -0.1f, 0.6f, 2.0f); break;
    case kSizeUp: step(g_config.scale, 0.1f, 0.6f, 2.0f); break;
    case kWidthDown: step(g_config.width, -20.0f, kMinWidth, kMaxWidth); break;
    case kWidthUp: step(g_config.width, 20.0f, kMinWidth, kMaxWidth); break;
    case kHeightDown: step(g_config.max_height, -0.05f, kMinHeight, kMaxHeight); break;
    case kHeightUp: step(g_config.max_height, 0.05f, kMinHeight, kMaxHeight); break;
    case kBackgroundDown: step(g_config.background, -0.05f, 0.0f, 0.85f); break;
    case kBackgroundUp: step(g_config.background, 0.05f, 0.0f, 0.85f); break;
    case kToggleLevels: g_config.levels = !g_config.levels; break;
    case kToggleFinished: g_config.finished = !g_config.finished; break;
    case kToggleFlash: g_config.flash = !g_config.flash; break;
    case kToggleLocked: g_config.locked = !g_config.locked; break;
    case kShowAll:
        if (g_config.untracked.empty()) return false;
        g_config.untracked.clear();
        break;
    case kReset:
    {
        const bool shown = g_config.shown;
        g_config = Config{};
        g_config.shown = shown;
        break;
    }
    case kClose: g_settings_open = false; return false;
    default: return false;
    }
    return true;
}

void HandleClicks()
{
    std::vector<Click> clicks;
    bool moved = false;
    {
        std::scoped_lock lock(g_mutex);
        clicks.swap(g_clicks);
        moved = g_moved && !g_press;
        if (moved) g_moved = false;
        if (g_resized) g_layout_dirty = true;
        g_resized = false;
    }
    bool changed = moved;
    for (const Click& click : clicks)
    {
        if (click.kind == Kind::Menu)
        {
            g_settings_open = !g_settings_open;
        }
        else if (click.kind == Kind::Setting)
        {
            if (Apply(click.action)) changed = true;
        }
        else if (click.kind == Kind::Header)
        {
            g_config.collapsed = !g_config.collapsed;
            changed = true;
        }
        else if (click.kind == Kind::Title && !click.quest.empty())
        {
            if (click.shift)
            {
                g_config.untracked.insert(click.quest);
                g_config.folded.erase(click.quest);
                chat::Print("[Tracker] Stopped tracking " + click.quest + ". Settings > Show all brings it back.");
            }
            else if (!g_config.folded.erase(click.quest))
            {
                g_config.folded.insert(click.quest);
            }
            changed = true;
        }
    }
    if (changed)
    {
        g_layout_dirty = true;
        SaveConfig();
    }
}

// Reads the journal when due; flashes objectives whose count moved.
void Refresh()
{
    const Clock::time_point now = Clock::now();
    if (g_have_read && now - g_last_read < kReadEvery) return;
    g_last_read = now;
    const std::vector<Quest> quests = ReadJournal();
    std::string signature = Signature(quests);
    if (g_have_read && signature == g_signature) return;
    std::vector<QuestView> views;
    for (const Quest& quest : quests) views.push_back(Describe(quest));
    if (g_have_read)
    {
        std::map<std::string, const QuestView*> before;
        for (const QuestView& quest : g_quests) before[quest.name] = &quest;
        for (const QuestView& quest : views)
        {
            const auto old = before.find(quest.name);
            if (old == before.end())
            {
                g_flash["new|" + quest.name] = now;
                continue;
            }
            if (quest.ready && !old->second->ready) g_flash["ready|" + quest.name] = now;
            for (std::size_t i = 0; i < quest.objectives.size(); ++i)
            {
                const Objective& objective = quest.objectives[i];
                const bool moved = i >= old->second->objectives.size() ||
                    old->second->objectives[i].current != objective.current ||
                    old->second->objectives[i].label != objective.label;
                if (moved) g_flash[quest.name + "|" + std::to_string(i)] = now;
            }
        }
    }
    g_quests = std::move(views);
    g_signature = std::move(signature);
    g_have_read = true;
    g_layout_dirty = true;
}

bool InWorld()
{
    const Clock::time_point now = Clock::now();
    if (now - g_last_world_check >= kWorldCheckEvery)
    {
        g_last_world_check = now;
        g_in_world = static_cast<bool>(ui::FindWindowByName("compass"));
    }
    return g_in_world;
}

// --- drawing --------------------------------------------------------------

struct Colour
{
    float r, g, b;
};

const Colour kGold{255.0f, 209.0f, 0.0f};
const Colour kWhite{255.0f, 255.0f, 255.0f};
const Colour kBody{222.0f, 222.0f, 222.0f};
const Colour kDone{150.0f, 150.0f, 150.0f};
const Colour kGreen{70.0f, 230.0f, 70.0f};

Colour Mix(Colour a, Colour b, float t)
{
    return {a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t};
}

D3DCOLOR Opaque(Colour colour, float alpha = 1.0f)
{
    const auto byte = [](float v) { return static_cast<std::uint8_t>(std::clamp(v, 0.0f, 255.0f)); };
    return Premultiplied(byte(colour.r), byte(colour.g), byte(colour.b), alpha);
}

float FlashAmount(const std::string& key, Clock::time_point now)
{
    if (key.empty() || !g_config.flash) return 0.0f;
    const auto found = g_flash.find(key);
    if (found == g_flash.end()) return 0.0f;
    const float elapsed = std::chrono::duration<float>(now - found->second).count();
    const float total = std::chrono::duration<float>(kFlashTime).count();
    if (elapsed >= total) return 0.0f;
    return 1.0f - elapsed / total;
}

enum class Align
{
    Left,
    Centre,
    Right,
};

// Text with its vertical middle at mid_y.
void DrawLabel(overlay::StateGuard& guard, IDirect3DDevice9* device, const std::string& text, float x, float mid_y,
    int pixels, int weight, Colour colour, Align align, float ui)
{
    overlay::TextStyle style;
    style.font = kFont;
    style.pixels = pixels;
    style.weight = weight;
    style.outline = ui >= 1.2f ? 2 : 1;
    const overlay::TextImage* image = g_text.Get(device, text, style);
    if (image == nullptr) return;
    guard.BeginTextured(image->texture, false);
    float left = x - style.outline;
    if (align == Align::Centre) left = x - image->width * 0.5f;
    else if (align == Align::Right) left = x - image->width + style.outline;
    overlay::DrawImageAt(guard, *image, std::round(left), std::round(mid_y - image->height * 0.5f), Opaque(colour));
}

// The settings panel beside the tracker. Adds its buttons to hits.
Hit DrawSettings(overlay::StateGuard& guard, IDirect3DDevice9* device, const Hit& tracker, float ui,
    const std::optional<std::pair<float, float>>& cursor, std::vector<Hit>& hits)
{
    const float width = std::round(300.0f * ui);
    const float row = std::round(28.0f * ui);
    const float pad = std::round(10.0f * ui);
    const int text_px = static_cast<int>(std::lround(15.0f * ui));
    const int title_px = static_cast<int>(std::lround(17.0f * ui));
    const float vw = static_cast<float>(g_viewport.Width);
    const float vh = static_cast<float>(g_viewport.Height);

    char value[32]{};
    struct Row
    {
        std::string label;
        std::string value;
        int down{};  // numeric rows: minus/plus actions
        int up{};
        int toggle{};  // on/off rows
        bool on{};
        int button{};  // a single button row
    };
    std::vector<Row> rows;
    std::snprintf(value, sizeof(value), "%d%%", static_cast<int>(std::lround(g_config.scale * 100.0f)));
    rows.push_back({"Text size", value, kSizeDown, kSizeUp});
    std::snprintf(value, sizeof(value), "%d", static_cast<int>(std::lround(g_config.width)));
    rows.push_back({"Width", value, kWidthDown, kWidthUp});
    std::snprintf(value, sizeof(value), "%d%%", static_cast<int>(std::lround(g_config.max_height * 100.0f)));
    rows.push_back({"Max height", value, kHeightDown, kHeightUp});
    std::snprintf(value, sizeof(value), "%d%%", static_cast<int>(std::lround(g_config.background * 100.0f)));
    rows.push_back({"Background", value, kBackgroundDown, kBackgroundUp});
    rows.push_back({"Quest levels", "", 0, 0, kToggleLevels, g_config.levels});
    rows.push_back({"Finished objectives", "", 0, 0, kToggleFinished, g_config.finished});
    rows.push_back({"Flash on progress", "", 0, 0, kToggleFlash, g_config.flash});
    rows.push_back({"Lock position", "", 0, 0, kToggleLocked, g_config.locked});
    std::snprintf(value, sizeof(value), "%d hidden", static_cast<int>(g_config.untracked.size()));
    Row hidden{"Untracked quests", value};
    hidden.button = kShowAll;
    rows.push_back(hidden);

    const float height = pad * 2.0f + row * (rows.size() + 2.4f);
    float left = tracker.l - width - std::round(8.0f * ui);
    if (left < g_viewport.X) left = tracker.r + std::round(8.0f * ui);
    left = std::round(std::clamp(left, static_cast<float>(g_viewport.X), g_viewport.X + vw - width));
    const float top = std::round(std::clamp(tracker.t, static_cast<float>(g_viewport.Y), g_viewport.Y + vh - height));
    const Hit panel{left, top, left + width, top + height, Kind::Panel, {}, 0};

    const auto hot = [&](const Hit& hit) { return cursor && hit.Contains(cursor->first, cursor->second); };
    struct Text
    {
        std::string text;
        float x, y;
        int pixels, weight;
        Colour colour;
        Align align;
    };
    std::vector<Text> texts;
    std::vector<std::pair<Hit, bool>> buttons;  // drawn boxes, lit
    const auto button = [&](float l, float t, float r, float b, int action, bool active) -> Hit {
        Hit hit{l, t, r, b, Kind::Setting, {}, action};
        hits.push_back(hit);
        buttons.push_back({hit, hot(hit) || active});
        return hit;
    };

    const float right = left + width - pad;
    texts.push_back({"Tracker settings", left + pad, top + pad + row * 0.5f, title_px, FW_SEMIBOLD, kGold, Align::Left});
    const float box_h = std::round(row * 0.78f);
    const float square = box_h;
    const float value_w = std::round(70.0f * ui);
    for (std::size_t i = 0; i < rows.size(); ++i)
    {
        const Row& r = rows[i];
        const float mid = top + pad + row * (i + 1.5f);
        const float bt = std::round(mid - box_h * 0.5f);
        const float bb = bt + box_h;
        texts.push_back({r.label, left + pad, mid, text_px, FW_NORMAL, kBody, Align::Left});
        if (r.down != 0)
        {
            const Hit plus = button(right - square, bt, right, bb, r.up, false);
            const Hit minus = button(right - square * 2.0f - value_w, bt, right - square - value_w, bb, r.down, false);
            texts.push_back({"-", (minus.l + minus.r) * 0.5f, mid, text_px, FW_SEMIBOLD, kWhite, Align::Centre});
            texts.push_back({"+", (plus.l + plus.r) * 0.5f, mid, text_px, FW_SEMIBOLD, kWhite, Align::Centre});
            texts.push_back({r.value, right - square - value_w * 0.5f, mid, text_px, FW_SEMIBOLD, kGold, Align::Centre});
        }
        else if (r.toggle != 0)
        {
            const Hit toggle = button(right - square * 2.0f - value_w, bt, right, bb, r.toggle, false);
            texts.push_back({r.on ? "On" : "Off", (toggle.l + toggle.r) * 0.5f, mid, text_px, FW_SEMIBOLD,
                r.on ? kGold : kDone, Align::Centre});
        }
        else if (r.button != 0)
        {
            const float bw = std::round(80.0f * ui);
            const bool any = !g_config.untracked.empty();
            const Hit show = button(right - bw, bt, right, bb, r.button, false);
            texts.push_back({"Show all", (show.l + show.r) * 0.5f, mid, text_px, FW_SEMIBOLD, any ? kWhite : kDone,
                Align::Centre});
            texts.push_back({r.value, show.l - std::round(8.0f * ui), mid, text_px, FW_NORMAL, kDone, Align::Right});
        }
    }
    // Footer.
    const float mid = top + pad + row * (rows.size() + 1.9f);
    const float bt = std::round(mid - box_h * 0.5f);
    const float bw = std::round(90.0f * ui);
    const Hit reset = button(left + pad, bt, left + pad + bw, bt + box_h, kReset, false);
    const Hit close = button(right - bw, bt, right, bt + box_h, kClose, false);
    texts.push_back({"Reset", (reset.l + reset.r) * 0.5f, mid, text_px, FW_SEMIBOLD, kBody, Align::Centre});
    texts.push_back({"Close", (close.l + close.r) * 0.5f, mid, text_px, FW_SEMIBOLD, kBody, Align::Centre});

    guard.BeginColour();
    overlay::FillRect(guard, panel.l, panel.t, panel.r, panel.b, Premultiplied(14, 11, 8, 0.92f));
    overlay::OutlineRect(guard, panel.l, panel.t, panel.r, panel.b, 1.0f, Premultiplied(150, 120, 72, 0.95f));
    for (const auto& [box, lit] : buttons)
    {
        overlay::FillRect(guard, box.l, box.t, box.r, box.b, lit ? Premultiplied(70, 52, 22, 0.95f) : Premultiplied(32, 26, 18, 0.95f));
        overlay::OutlineRect(guard, box.l, box.t, box.r, box.b, 1.0f,
            lit ? Premultiplied(255, 206, 96, 1.0f) : Premultiplied(120, 96, 60, 0.9f));
    }
    for (const Text& text : texts)
        DrawLabel(guard, device, text.text, text.x, text.y, text.pixels, text.weight, text.colour, text.align, ui);
    return panel;
}

void Draw(IDirect3DDevice9* device, const overlay::DeviceCalls& calls)
{
    const Layout& layout = g_layout;
    const float ui = layout.ui;
    const float vw = static_cast<float>(g_viewport.Width);
    const float vh = static_cast<float>(g_viewport.Height);
    float x_fraction{}, y_fraction{};
    {
        std::scoped_lock lock(g_mutex);
        x_fraction = g_config.x;
        y_fraction = g_config.y;
    }
    float left = x_fraction >= 0.0f ? g_viewport.X + x_fraction * vw : g_viewport.X + vw - layout.width - std::round(30.0f * ui);
    float top = y_fraction >= 0.0f ? g_viewport.Y + y_fraction * vh : g_viewport.Y + vh * 0.28f;
    const float pad = std::round(6.0f * ui);
    // The default place steps left of any open window it would cover.
    if (x_fraction < 0.0f)
    {
        RefreshObstacles();
        for (int pass = 0; pass < 8; ++pass)
        {
            bool moved = false;
            for (const Box& box : g_obstacles)
                if (left - pad < box.r && left + layout.width + pad > box.l && top - pad < box.b &&
                    top + layout.height + pad > box.t)
                {
                    left = box.l - layout.width - pad * 2.0f;
                    moved = true;
                }
            if (!moved) break;
        }
    }
    left = std::round(std::clamp(left, static_cast<float>(g_viewport.X), g_viewport.X + vw - layout.width));
    top = std::round(std::clamp(top, static_cast<float>(g_viewport.Y), g_viewport.Y + vh - layout.header_height));

    const Hit bounds{left - pad, top - pad, left + layout.width + pad, top + layout.height + pad, Kind::Header, {}, 0};
    const float header_h = layout.header_height;
    // Header buttons: settings (three bars) left of the fold marker.
    const float button = std::round(header_h * 0.9f);
    const Hit menu{left + layout.width - button * 2.0f, top, left + layout.width - button, top + button, Kind::Menu, {}, 0};
    const float grip_size = std::round(16.0f * ui);
    const Hit grip{bounds.r - grip_size, bounds.b - grip_size, bounds.r, bounds.b, Kind::Grip, {}, 0};

    const auto cursor = CursorInViewport();
    std::vector<Hit> hits;
    hits.push_back(menu);
    if (!g_config.locked) hits.push_back(grip);
    for (const Line& line : layout.lines)
        if (line.kind == Kind::Header)
            hits.push_back({left - pad, top + line.y, left + layout.width + pad, top + line.y + line.height, Kind::Header, {}, 0});
        else if (line.kind == Kind::Title)
            hits.push_back({left + line.x, top + line.y, left + line.x + line.width + pad, top + line.y + line.height,
                Kind::Title, line.quest, 0});

    bool dragging = false;
    bool resizing = false;
    {
        std::scoped_lock lock(g_mutex);
        dragging = g_press && g_press->dragging;
        resizing = dragging && g_press->kind == Kind::Grip;
    }
    const bool hover = dragging || (cursor && bounds.Contains(cursor->first, cursor->second));
    const Hit* hot = nullptr;
    if (cursor)
        for (const Hit& hit : hits)
            if (hit.Contains(cursor->first, cursor->second))
            {
                hot = &hit;
                break;
            }
    const bool menu_hot = hot != nullptr && hot->kind == Kind::Menu;
    const bool grip_hot = hot != nullptr && hot->kind == Kind::Grip;

    const Clock::time_point now = Clock::now();
    overlay::StateGuard guard(device, calls);
    guard.BeginColour();
    const float backdrop = std::clamp(g_config.background + (hover ? 0.2f : 0.0f), 0.0f, 0.9f);
    if (backdrop > 0.0f) overlay::FillRect(guard, bounds.l, bounds.t, bounds.r, bounds.b, Premultiplied(0, 0, 0, backdrop));
    if (hover || g_settings_open)
        overlay::OutlineRect(guard, bounds.l, bounds.t, bounds.r, bounds.b, 1.0f, Premultiplied(150, 120, 60, 0.6f));
    // While resizing, the height cap.
    if (resizing)
    {
        const float cap = top + vh * g_config.max_height + pad;
        overlay::OutlineRect(guard, bounds.l, bounds.t, bounds.r, cap, 1.0f, Premultiplied(255, 206, 96, 0.7f));
    }
    // Flash bars behind lines whose count just moved.
    for (const Line& line : layout.lines)
        if (const float flash = FlashAmount(line.flash, now); flash > 0.0f)
            overlay::FillRect(guard, left - pad * 0.5f, top + line.y, left + layout.width, top + line.y + line.height,
                Premultiplied(255, 200, 40, 0.30f * flash));
    // Settings button: three bars.
    if (hover || g_settings_open)
    {
        const D3DCOLOR bar = menu_hot || g_settings_open ? Opaque(kGold) : Opaque(Mix(kGold, kDone, 0.5f));
        const float bw = std::round(button * 0.55f);
        const float bh = std::max(1.0f, std::round(2.0f * ui));
        const float cx = std::round((menu.l + menu.r) * 0.5f - bw * 0.5f);
        const float cy = std::round((menu.t + menu.b) * 0.5f);
        for (int i = -1; i <= 1; ++i)
        {
            const float y = cy + i * std::round(bh * 2.5f) - bh * 0.5f;
            overlay::FillRect(guard, cx, y, cx + bw, y + bh, bar);
        }
    }
    // Resize grip: a corner triangle.
    if ((hover || g_settings_open) && !g_config.locked)
    {
        const D3DCOLOR colour = grip_hot || resizing ? Opaque(kGold) : Premultiplied(200, 170, 90, 0.6f);
        const float inset = std::round(3.0f * ui);
        const overlay::ColourVertex triangle[3] = {
            {grip.r - inset, grip.t + inset, 0.0f, 1.0f, colour},
            {grip.r - inset, grip.b - inset, 0.0f, 1.0f, colour},
            {grip.l + inset, grip.b - inset, 0.0f, 1.0f, colour},
        };
        overlay::DrawTriangles(guard, triangle, 3);
    }

    for (const Line& line : layout.lines)
    {
        Colour colour = kBody;
        switch (line.kind)
        {
        case Kind::Header: colour = hot != nullptr && hot->kind == Kind::Header ? Mix(kGold, kWhite, 0.45f) : kGold; break;
        case Kind::Title:
            colour = hot != nullptr && hot->kind == Kind::Title && hot->quest == line.quest ? kWhite
                : line.folded ? Mix(kGold, kDone, 0.45f) : kGold;
            break;
        case Kind::Objective: colour = line.done ? kDone : kBody; break;
        case Kind::Ready: colour = kGreen; break;
        default: colour = kGold; break;
        }
        colour = Mix(colour, kWhite, 0.7f * FlashAmount(line.flash, now));
        DrawLabel(guard, device, line.text, left + line.x, top + line.y + line.height * 0.5f, line.pixels, line.weight,
            colour, Align::Left, ui);
        // Fold marker at the header's right edge.
        if (line.kind == Kind::Header)
            DrawLabel(guard, device, g_config.collapsed ? "+" : "-", left + layout.width, top + line.y + line.height * 0.5f,
                line.pixels, line.weight, Mix(colour, kDone, 0.3f), Align::Right, ui);
    }

    Hit panel{};
    if (g_settings_open) panel = DrawSettings(guard, device, bounds, ui, cursor, hits);

    std::scoped_lock lock(g_mutex);
    g_drawn = true;
    g_bounds = bounds;
    g_panel_bounds = panel;
    // Panel buttons first: the panel may overlap nothing, but keep it on top.
    std::stable_partition(hits.begin(), hits.end(), [](const Hit& hit) { return hit.kind == Kind::Setting; });
    g_hits = std::move(hits);
    g_left = left;
    g_top = top;
    g_ui = ui;
    g_shown_height = layout.height;
}

std::string Help()
{
    return "[Tracker] /tracker [show|hide|settings|reset|all|scale <0.6-2>]. The bars in the header open settings; "
           "drag the corner to resize, the header to move. Click a title to fold it, Shift+click to untrack it.";
}
}  // namespace

void Install()
{
    chat::RegisterCommand("tracker", [](const std::string& raw) {
        LoadConfig();
        std::istringstream words(raw);
        std::string command;
        words >> command;
        for (char& c : command) c = static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
        if (command.empty()) command = g_config.shown ? "hide" : "show";
        if (command == "settings" || command == "options")
        {
            g_config.shown = true;
            g_settings_open = true;
            return;
        }
        if (command == "show") g_config.shown = true;
        else if (command == "hide") g_config.shown = false;
        else if (command == "all")
        {
            g_config.untracked.clear();
            g_config.folded.clear();
            g_config.collapsed = false;
        }
        else if (command == "reset") g_config = Config{};
        else if (command == "scale")
        {
            float scale = 0.0f;
            if (!(words >> scale) || scale < 0.6f || scale > 2.0f)
            {
                chat::Print("[Tracker] /tracker scale <0.6-2>, for example /tracker scale 1.2");
                return;
            }
            g_config.scale = scale;
        }
        else
        {
            chat::Print(Help());
            return;
        }
        g_layout_dirty = true;
        SaveConfig();
        if (command == "show" || command == "hide")
            chat::Print(std::string("[Tracker] ") + (g_config.shown ? "Shown." : "Hidden; /tracker show brings it back."));
        else if (command == "all") chat::Print("[Tracker] Tracking every quest.");
        else if (command == "reset") chat::Print("[Tracker] Back to the default place and size, tracking every quest.");
        else chat::Print("[Tracker] Scale set.");
    });
}

void Frame(IDirect3DDevice9* device, const overlay::DeviceCalls& calls)
{
    LoadConfig();
    EnsureSubclass();
    D3DVIEWPORT9 viewport{};
    const bool visible = device != nullptr && g_config.shown && InWorld() && SUCCEEDED(device->GetViewport(&viewport)) &&
        viewport.Width > 0U && viewport.Height > 0U;
    {
        std::scoped_lock lock(g_mutex);
        if (visible) g_viewport = viewport;
        if (!visible)
        {
            g_drawn = false;
            g_press.reset();
            g_clicks.clear();
        }
    }
    if (!visible) return;
    HandleClicks();
    Refresh();
    if (g_layout_dirty || g_layout_viewport_height != static_cast<float>(viewport.Height))
    {
        g_layout = BuildLayout(g_quests, static_cast<float>(viewport.Height));
        g_layout_viewport_height = static_cast<float>(viewport.Height);
        g_layout_dirty = false;
    }
    // Forget finished flashes.
    const Clock::time_point now = Clock::now();
    for (auto it = g_flash.begin(); it != g_flash.end();)
        it = now - it->second > kFlashTime ? g_flash.erase(it) : std::next(it);
    Draw(device, calls);
}
}  // namespace btmod::quest_tracker
