// btmod monster corpses (see btmod/monster_corpse.h and docs/runtime-monster-corpses.md).
//
// Every hook here runs on the game thread (packet dispatch and the per-frame
// object loop), so the table of kept corpses needs no lock.
#include "btmod/monster_corpse.h"

#include "btmod/d3d_queue.h"
#include "btmod/game1127_symbols.generated.h"
#include "btmod/patch.h"

#include <windows.h>

#include <d3d9.h>
#include <d3dcompiler.h>

#include <algorithm>
#include <atomic>
#include <iterator>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <string>
#include <unordered_map>

namespace btmod::monster_corpse
{
namespace
{
namespace sym = btmod::game1127::sym;

// Object fields (see symbols.tsv ObjectAt).
constexpr std::uintptr_t kKind = 0xda6;
constexpr std::uintptr_t kInUse = 0x1946;
constexpr std::uintptr_t kServerId = 0x1a48;
constexpr std::uintptr_t kCorpseTimer = 0x1838;
constexpr std::uintptr_t kFigure = 0x1764;
constexpr std::uint16_t kKindNpc = 2;
constexpr std::uint16_t kKindCorpse = 7;

// The corpse timer: the game starts it at 20000 ms; above 19000 a flying
// monster drops to the ground, at 3000 and below it sinks, at 0 it goes.
// While the server's body stands, keep the timer inside the quiet band.
constexpr int kTimerRefill = 18000;
constexpr int kTimerRefillBelow = 11000;
constexpr int kTimerSink = 3000;

// The marker after id and type: 4 magic bytes, then seconds (big-endian).
// "BTNC": this NPC is a monster's body: lay it down and keep it for the
// seconds (0: its time is up, let it sink). "BTNR": this is the monster whose
// body was just laid down: drop its own corpse at once.
constexpr unsigned kMarkerOffset = 4;
constexpr unsigned kMarkedLength = 10;
// Newer servers add, after the seconds, the id of the dying monster the body
// stands in for (big-endian; 0 when it has already left the world).
constexpr unsigned kSourceOffset = 10;
constexpr unsigned kSourcedLength = 12;
constexpr unsigned char kMagicBody[4] = {'B', 'T', 'N', 'C'};
constexpr unsigned char kMagicReplaced[4] = {'B', 'T', 'N', 'R'};
constexpr unsigned kMaxSeconds = 6 * 60 * 60;

struct Kept
{
    int index{};
    DWORD until{};  // GetTickCount when the server's time is up
    bool ending{};  // past its time: the timer runs down the stock way
};

// A body that arrived before its NPC had a figure (zone still loading, gear
// not in yet): laid down by ObjectTick once it has one.
struct Pending
{
    DWORD until{};
    DWORD give_up{};
};

// A body whose monster this client saw die: its own corpse (already falling
// from the killing blow) becomes the body when the monster's removal comes, so
// the death plays once. Keyed by the monster's id.
struct Adopt
{
    std::uint16_t body{};
    DWORD until{};    // the body's time
    DWORD give_up{};  // the monster's removal never came
};

LogFunction g_log{};
std::unordered_map<std::uint16_t, Kept> g_kept;
std::unordered_map<std::uint16_t, Adopt> g_adopt;
std::unordered_map<std::uint16_t, Pending> g_pending;

std::uintptr_t g_remove_object{};  // 0x4169f1
std::uintptr_t g_object_at{};      // 0x435afa
const void* g_accept{};            // 0x43c167: select + interact
const void* g_reject{};            // 0x43c1ba: nothing
sym::ObjectIndexByIdFn g_index_by_id{};
sym::ObjectDeleteFn g_delete{};
sym::CorpseFromNpcFn g_corpse_from_npc{};
sym::NpcCreatePacketFn g_npc_create{};
sym::ObjectTickFn g_object_tick{};

std::uintptr_t g_world_pick{};  // 0x465fbd
sym::UiHitTestFn g_ui_hit_test{};
HCURSOR g_shovel{};
DWORD g_last_hover{};
bool g_hovering{};

void LogLine(const std::wstring& text)
{
    if (g_log != nullptr) g_log((L"[monster-corpse] " + text).c_str());
}

std::uintptr_t ObjectAt(int index)
{
    std::uintptr_t object = 0;
    const std::uintptr_t function = g_object_at;
    __asm
    {
        mov ecx, index
        call function
        mov object, eax
    }
    return object;
}

void CallRemoveObject(const unsigned char* payload)
{
    const std::uintptr_t function = g_remove_object;
    __asm
    {
        mov eax, payload
        call function
    }
}

template <typename T>
T Field(std::uintptr_t object, std::uintptr_t offset)
{
    return ReadOr<T>(object + offset, T{});
}

template <typename T>
void SetField(std::uintptr_t object, std::uintptr_t offset, T value)
{
    WriteBytes(object + offset, &value, sizeof(value));
}

// The kept corpse with this id, still in its slot; forgets it otherwise.
std::uintptr_t FindKept(std::uint16_t id, Kept** kept)
{
    const auto it = g_kept.find(id);
    if (it == g_kept.end()) return 0;
    const std::uintptr_t object = ObjectAt(it->second.index);
    if (object != 0 && Field<std::int16_t>(object, kInUse) != 0 &&
        Field<std::uint16_t>(object, kKind) == kKindCorpse &&
        Field<std::uint32_t>(object, kServerId) == id)
    {
        *kept = &it->second;
        return object;
    }
    g_kept.erase(it);
    return 0;
}

bool TimeLeft(DWORD until) { return static_cast<int>(until - GetTickCount()) > 0; }

// A body NPC (kind 2 with a figure) becomes a corpse that keeps its id. The
// game's own conversion, without the death sound RemoveObject plays first
// (that would replay for everyone who walks up to the body).
void LayDown(int index, std::uint16_t id, DWORD until)
{
    g_corpse_from_npc(index);
    const std::uintptr_t corpse = ObjectAt(index);
    if (Field<std::int16_t>(corpse, kInUse) == 0 || Field<std::uint16_t>(corpse, kKind) != kKindCorpse)
    {
        LogLine(L"  the game did not make a corpse of id " + std::to_wstring(id));
        return;
    }
    SetField<std::uint32_t>(corpse, kServerId, id);
    g_kept[id] = Kept{index, until, false};
    LogLine(L"  kept id " + std::to_wstring(id) + L" as a corpse in slot " + std::to_wstring(index));
}

void __cdecl OnRemoveObject(const unsigned char* payload, unsigned length)
{
    const bool body = payload != nullptr && length >= kMarkedLength &&
        std::memcmp(payload + kMarkerOffset, kMagicBody, sizeof(kMagicBody)) == 0;
    const bool replaced = payload != nullptr && length >= kMarkedLength &&
        std::memcmp(payload + kMarkerOffset, kMagicReplaced, sizeof(kMagicReplaced)) == 0;
    if (!body && !replaced)
    {
        CallRemoveObject(payload);
        return;
    }

    const std::uint16_t id = *reinterpret_cast<const std::uint16_t*>(payload);
    const std::uint16_t type = *reinterpret_cast<const std::uint16_t*>(payload + 2);
    const unsigned seconds = std::min<unsigned>((payload[8] << 8) | payload[9], kMaxSeconds);
    {
        wchar_t line[96];
        swprintf_s(line, L"%s id %u type %u seconds %u", body ? L"body" : L"replaced", id, type, seconds);
        LogLine(line);
    }

    Kept* kept = nullptr;
    if (const std::uintptr_t corpse = body ? FindKept(id, &kept) : 0; corpse != 0)
    {
        // The body is going (or staying longer): sink now, or renew its time.
        if (seconds == 0)
        {
            kept->ending = true;
            SetField<int>(corpse, kCorpseTimer, std::min(Field<int>(corpse, kCorpseTimer), kTimerSink));
        }
        else
        {
            kept->ending = false;
            kept->until = GetTickCount() + seconds * 1000U;
        }
        return;
    }

    g_pending.erase(id);
    const int index = type == 0 ? g_index_by_id(id) : -1;
    const std::uintptr_t npc = index >= 0 ? ObjectAt(index) : 0;
    const bool is_npc = npc != 0 && Field<std::uint16_t>(npc, kKind) == kKindNpc;
    if (!is_npc)
    {
        CallRemoveObject(payload);
        return;
    }

    if (replaced)
    {
        // The monster itself: the stock removal (death sound, its own corpse,
        // carrying on from the death the killing blow started).
        const std::int16_t figure = Field<std::int16_t>(npc, kFigure);
        CallRemoveObject(payload);
        const std::uintptr_t corpse = ObjectAt(index);
        const bool own_corpse = figure != 0 && Field<std::int16_t>(corpse, kInUse) != 0 &&
            Field<std::uint16_t>(corpse, kKind) == kKindCorpse && Field<std::uint32_t>(corpse, kServerId) == 0 &&
            Field<std::int16_t>(corpse, kFigure) == figure;
        const auto adopt = g_adopt.find(id);
        if (own_corpse && adopt != g_adopt.end() && TimeLeft(adopt->second.give_up))
        {
            // That corpse is the body: it gets the body's id and time.
            const Adopt taken = adopt->second;
            g_adopt.erase(adopt);
            SetField<std::uint32_t>(corpse, kServerId, taken.body);
            g_kept[taken.body] = Kept{index, taken.until, false};
            LogLine(L"  its own corpse is body " + std::to_wstring(taken.body) + L" in slot " + std::to_wstring(index));
            return;
        }
        if (adopt != g_adopt.end()) g_adopt.erase(adopt);
        // Otherwise the body already fell in the same spot (older servers): its
        // own corpse goes at once.
        if (own_corpse) g_delete(index);
        return;
    }
    if (seconds == 0)
    {
        CallRemoveObject(payload);
        return;
    }

    const DWORD now = GetTickCount();
    const std::uint16_t source = length >= kSourcedLength
        ? static_cast<std::uint16_t>((payload[kSourceOffset] << 8) | payload[kSourceOffset + 1])
        : 0;
    if (source != 0)
    {
        // This client sees the monster that died: it is already falling (the
        // killing blow started its death). The body would fall a second time,
        // so it goes, and the monster's own corpse becomes the body when the
        // monster's removal ("BTNR") comes, right after this.
        const int source_index = g_index_by_id(source);
        const std::uintptr_t monster = source_index >= 0 ? ObjectAt(source_index) : 0;
        if (monster != 0 && Field<std::uint16_t>(monster, kKind) == kKindNpc)
        {
            // Its figure plays the death (from the killing blow, or from the
            // removal right after this); a monster with no figure yet (just
            // after loading a zone) has nothing to keep: the body falls instead.
            if (Field<std::int16_t>(monster, kFigure) != 0)
            {
                g_delete(index);
                g_adopt[source] = Adopt{id, now + seconds * 1000U, now + 15000U};
                LogLine(L"  monster " + std::to_wstring(source) + L" is in sight: its own corpse will be the body");
                return;
            }
        }
    }
    if (Field<std::int16_t>(npc, kFigure) == 0)
    {
        // No figure yet: lay it down as soon as it has one.
        g_pending[id] = Pending{now + seconds * 1000U, now + 60000U};
        LogLine(L"  no figure yet: pending");
        return;
    }
    LayDown(index, id, now + seconds * 1000U);
}

// RemoveObjectCall stub: EAX = payload, EBP = the dispatcher's frame.
__declspec(naked) void RemoveObjectStub()
{
    __asm
    {
        pushad
        pushfd
        push dword ptr [ebp + 0x18]
        push eax
        call OnRemoveObject
        add esp, 8
        popfd
        popad
        ret
    }
}

void __cdecl NpcCreateHook(const unsigned short* payload)
{
    if (payload != nullptr)
    {
        g_pending.erase(*payload);
        // The id lookup skips corpses: without this the new NPC would stand
        // next to the old body.
        Kept* kept = nullptr;
        if (FindKept(*payload, &kept) != 0)
        {
            const int index = kept->index;
            g_kept.erase(*payload);
            g_delete(index);
            LogLine(L"created again: dropped the old corpse of id " + std::to_wstring(*payload));
        }
    }
    g_npc_create(payload);
}

void UpdateCursor();

void __cdecl ObjectTickHook(int index)
{
    if (!g_kept.empty() || !g_pending.empty())
    {
        const std::uintptr_t object = ObjectAt(index);
        const std::uint16_t kind = object != 0 ? Field<std::uint16_t>(object, kKind) : 0xffff;
        const std::uint32_t id = object != 0 ? Field<std::uint32_t>(object, kServerId) : 0;
        if (kind == kKindCorpse && id != 0 && id <= 0xffff)
        {
            Kept* kept = nullptr;
            if (FindKept(static_cast<std::uint16_t>(id), &kept) != 0 && kept->index == index && !kept->ending)
            {
                if (TimeLeft(kept->until))
                {
                    if (Field<int>(object, kCorpseTimer) < kTimerRefillBelow)
                        SetField<int>(object, kCorpseTimer, kTimerRefill);
                }
                else
                {
                    kept->ending = true;
                }
            }
        }
        else if (kind == kKindNpc && id != 0 && id <= 0xffff && !g_pending.empty())
        {
            const auto it = g_pending.find(static_cast<std::uint16_t>(id));
            if (it != g_pending.end())
            {
                const Pending pending = it->second;
                if (!TimeLeft(pending.give_up) || !TimeLeft(pending.until))
                    g_pending.erase(it);
                else if (Field<std::int16_t>(object, kFigure) != 0)
                {
                    g_pending.erase(it);
                    LayDown(index, static_cast<std::uint16_t>(id), pending.until);
                }
            }
        }
    }
    g_object_tick(index);
}

// --- Shovel cursor over a kept body ------------------------------------------

// The shovel's shape in pixels: the shaft runs from the blade tip (3, 28),
// the hot spot, to the grip (28, 3). u = how far along (0..1), v = distance
// from the axis. grow > 0 widens it for the outline.
float ShovelCoverage(float px, float py, float grow)
{
    constexpr float kTipX = 3.0f, kTipY = 28.0f, kLength = 35.36f;
    const float dx = px - kTipX, dy = py - kTipY;
    const float u = (dx * 0.7071f - dy * 0.7071f) / kLength;
    const float v = std::fabs(dx * 0.7071f + dy * 0.7071f);
    float half = -1.0f;
    if (u >= 0.0f && u < 0.40f)
        half = 5.6f * std::min(1.0f, std::sqrt(u / 0.16f));  // blade, rounded to a point
    else if (u >= 0.40f && u < 0.47f)
        half = 1.6f;  // neck
    else if (u >= 0.47f && u < 0.88f)
        half = 1.3f;  // shaft
    else if (u >= 0.88f && u <= 1.0f)
        half = u > 0.92f ? 3.6f : 1.3f;  // T grip
    if (half < 0.0f && grow > 0.0f && u > -0.04f && u < 1.04f) half = 0.0f;
    return half >= 0.0f && v <= half + grow ? 1.0f : 0.0f;
}

bool IsBlade(float px, float py)
{
    return ((px - 3.0f) * 0.7071f - (py - 28.0f) * 0.7071f) / 35.36f < 0.47f;
}

HCURSOR MakeShovelCursor()
{
    constexpr int kSize = 32;
    BITMAPV5HEADER header{};
    header.bV5Size = sizeof(header);
    header.bV5Width = kSize;
    header.bV5Height = -kSize;
    header.bV5Planes = 1;
    header.bV5BitCount = 32;
    header.bV5Compression = BI_BITFIELDS;
    header.bV5RedMask = 0x00ff0000;
    header.bV5GreenMask = 0x0000ff00;
    header.bV5BlueMask = 0x000000ff;
    header.bV5AlphaMask = 0xff000000;
    void* bits = nullptr;
    HDC screen = GetDC(nullptr);
    HBITMAP colour = CreateDIBSection(screen, reinterpret_cast<BITMAPINFO*>(&header), DIB_RGB_COLORS, &bits, nullptr, 0);
    ReleaseDC(nullptr, screen);
    if (colour == nullptr || bits == nullptr) return nullptr;
    auto* pixels = static_cast<std::uint32_t*>(bits);
    for (int y = 0; y < kSize; ++y)
    {
        for (int x = 0; x < kSize; ++x)
        {
            // 4x4 samples: the fill, and a dark outline about a pixel wide.
            float fill = 0.0f, outline = 0.0f, blade = 0.0f;
            for (int sy = 0; sy < 4; ++sy)
            {
                for (int sx = 0; sx < 4; ++sx)
                {
                    const float px = x + (sx + 0.5f) / 4.0f, py = y + (sy + 0.5f) / 4.0f;
                    const float in = ShovelCoverage(px, py, 0.0f);
                    fill += in;
                    outline += ShovelCoverage(px, py, 1.1f);
                    if (in > 0.0f && IsBlade(px, py)) blade += 1.0f;
                }
            }
            const float alpha = std::max(fill, outline) / 16.0f;
            if (alpha <= 0.0f)
            {
                pixels[y * kSize + x] = 0;
                continue;
            }
            // Steel blade (lighter toward its top edge), wooden shaft.
            const bool steel = fill > 0.0f && blade * 2.0f >= fill;
            float r = steel ? 176.0f : 140.0f, g = steel ? 182.0f : 94.0f, b = steel ? 190.0f : 52.0f;
            if (steel && x + y < 30)
            {
                r += 30.0f;
                g += 30.0f;
                b += 28.0f;
            }
            const float k = fill / std::max(fill, outline);  // fill vs outline share
            r = r * k + 24.0f * (1.0f - k);
            g = g * k + 20.0f * (1.0f - k);
            b = b * k + 16.0f * (1.0f - k);
            const auto a = static_cast<std::uint32_t>(alpha * 255.0f + 0.5f);
            pixels[y * kSize + x] = (a << 24) | (static_cast<std::uint32_t>(r * alpha) << 16) |
                (static_cast<std::uint32_t>(g * alpha) << 8) | static_cast<std::uint32_t>(b * alpha);
        }
    }
    HBITMAP mask = CreateBitmap(kSize, kSize, 1, 1, nullptr);
    ICONINFO info{};
    info.fIcon = FALSE;
    info.xHotspot = 3;
    info.yHotspot = 28;
    info.hbmMask = mask;
    info.hbmColor = colour;
    HCURSOR cursor = CreateIconIndirect(&info);
    DeleteObject(mask);
    DeleteObject(colour);
    return cursor;
}

int WorldPick(int x, int y, int self_figure, int* kind)
{
    int flag = 0;
    int result = 0;
    int* flag_out = &flag;
    const std::uintptr_t function = g_world_pick;
    __asm
    {
        push 0
        push 0
        push 0
        push flag_out
        push kind
        push self_figure
        push self_figure
        mov ecx, x
        mov eax, y
        call function
        add esp, 0x1c
        mov result, eax
    }
    return result;
}

// Whether a kept body is under the mouse (game thread). why: the check that
// failed, for the log.
bool BodyUnderMouse(const wchar_t** why)
{
    const HWND window = ReadOr<HWND>(game::Address(sym::GameWindow.va), nullptr);
    POINT point{};
    // The mouse must be over the game itself (focused or not), not over another window.
    if (window == nullptr || !GetCursorPos(&point)) return (*why = L"no window or cursor"), false;
    if (WindowFromPoint(point) != window) return (*why = L"another window is under the mouse"), false;
    if (!ScreenToClient(window, &point)) return (*why = L"ScreenToClient failed"), false;
    RECT client{};
    GetClientRect(window, &client);
    if (point.x < 0 || point.y < 0 || point.x >= client.right || point.y >= client.bottom)
        return (*why = L"outside the client area"), false;

    // Not through a UI window.
    const int window_width = ReadOr<int>(game::Address(sym::WindowWidth.va), 0);
    const int window_height = ReadOr<int>(game::Address(sym::WindowHeight.va), 0);
    const int ui_width = ReadOr<int>(game::Address(sym::UiWidth.va), 0);
    const int ui_height = ReadOr<int>(game::Address(sym::UiHeight.va), 0);
    if (window_width > 0 && window_height > 0)
    {
        int control = 0;
        int ui_window = 0;
        g_ui_hit_test(static_cast<int>(static_cast<long long>(ui_width) * point.x / window_width),
            static_cast<int>(static_cast<long long>(ui_height) * point.y / window_height), &control, &ui_window);
        if (ui_window != 0) return (*why = L"a UI window is under the mouse"), false;
    }

    const std::uintptr_t world = ReadOr<std::uintptr_t>(game::Address(sym::WorldState.va), 0);
    if (world == 0) return (*why = L"no world"), false;
    const std::uintptr_t player = ObjectAt(ReadOr<int>(world + 0x64, -1));
    const int self_figure = player != 0 ? Field<std::int16_t>(player, kFigure) : 0;
    int kind = 0;
    const int figure = WorldPick(point.x, point.y, self_figure, &kind);
    static wchar_t text[160];
    if (figure <= 0 || kind != 1)
    {
        swprintf_s(text, L"pick at %ld,%ld: figure %d kind %d", point.x, point.y, figure, kind);
        *why = text;
        return false;
    }
    for (const auto& [id, kept] : g_kept)
    {
        const std::uintptr_t object = ObjectAt(kept.index);
        if (Field<std::int16_t>(object, kFigure) == figure && Field<std::uint16_t>(object, kKind) == kKindCorpse &&
            Field<std::uint32_t>(object, kServerId) == id)
        {
            *why = L"over a body";
            return true;
        }
    }
    swprintf_s(text, L"pick at %ld,%ld: figure %d is not a kept body", point.x, point.y, figure);
    *why = text;
    return false;
}

// The shovel replaces the normal arrow while it is over a kept body; any other
// cursor the game set (ground target, mouse look) is left alone.
void UpdateCursor()
{
    const DWORD now = GetTickCount();
    if (now - g_last_hover < 50) return;
    g_last_hover = now;
    const HCURSOR arrow = ReadOr<HCURSOR>(game::Address(sym::ArrowCursor.va), nullptr);
    // After the mouse has been over another window, Windows may leave its own
    // arrow until the game sets one again: that is the normal pointer too.
    static const HCURSOR system_arrow = LoadCursorW(nullptr, IDC_ARROW);
    const HCURSOR current = GetCursor();
    const bool normal = current == arrow || current == system_arrow;
    const wchar_t* why = L"";
    static wchar_t cursor_text[96];
    bool hover = false;
    if (g_kept.empty() || g_shovel == nullptr)
        why = L"no bodies";
    else if (!normal && current != g_shovel)
    {
        swprintf_s(cursor_text, L"the game's cursor is %p, not the arrow %p", current, arrow);
        why = cursor_text;
    }
    else
        hover = BodyUnderMouse(&why);
    if (hover && current != g_shovel)
        SetCursor(g_shovel);
    else if (!hover && current == g_shovel)
        SetCursor(arrow != nullptr ? arrow : system_arrow);
    g_hovering = hover;

    // Why there is no shovel, for a debugger (BodyUnderMouse names the failed check).
    static const wchar_t* volatile last_why = nullptr;
    last_why = why;
}

// --- White glow around a kept body ----------------------------------------------

// Figures (object +0x1764) of the bodies that glow: kept and not past their
// time. Rebuilt on the game thread each world frame, read by the D3D worker's
// figure draw hooks on the same thread.
constexpr int kMaxGlowFigures = 0x5DC;  // d3d_queue's figure table size
bool g_glow_figures[kMaxGlowFigures]{};
std::atomic<int> g_view_width{0};
std::atomic<int> g_view_height{0};

void RefreshGlowFigures()
{
    std::fill(std::begin(g_glow_figures), std::end(g_glow_figures), false);
    for (const auto& [id, kept] : g_kept)
    {
        if (kept.ending) continue;
        const std::uintptr_t object = ObjectAt(kept.index);
        const int figure = Field<std::int16_t>(object, kFigure);
        if (figure > 0 && figure < kMaxGlowFigures && Field<std::uint16_t>(object, kKind) == kKindCorpse &&
            Field<std::uint32_t>(object, kServerId) == id)
            g_glow_figures[figure] = true;
    }
    g_view_width.store(ReadOr<int>(game::Address(sym::WindowWidth.va), 0));
    g_view_height.store(ReadOr<int>(game::Address(sym::WindowHeight.va), 0));
}

bool IsGlowFigure(int figure)
{
    return figure > 0 && figure < kMaxGlowFigures && g_glow_figures[figure];
}

// Device thread: the glow's pixel shader and a state block of just the states
// the glow changes (the device is pure: nothing can be read back).
IDirect3DPixelShader9* g_glow_shader{};
IDirect3DStateBlock9* g_glow_states{};
bool g_glow_failed{};
LARGE_INTEGER g_glow_clock{};

constexpr char kGlowShader[] = "float4 colour : register(c31);\nfloat4 main() : COLOR { return colour; }\n";

bool PrepareGlow(IDirect3DDevice9* device)
{
    if (g_glow_failed) return false;
    if (g_glow_shader == nullptr)
    {
        const HMODULE compiler = LoadLibraryW(L"d3dcompiler_47.dll");
        const auto compile = compiler != nullptr ? reinterpret_cast<pD3DCompile>(GetProcAddress(compiler, "D3DCompile")) : nullptr;
        ID3DBlob* code{};
        if (compile == nullptr ||
            FAILED(compile(kGlowShader, sizeof(kGlowShader) - 1, "monster_corpse_glow", nullptr, nullptr, "main", "ps_2_0", 0, 0, &code, nullptr)) ||
            FAILED(device->CreatePixelShader(static_cast<const DWORD*>(code->GetBufferPointer()), &g_glow_shader)))
        {
            g_glow_shader = nullptr;
            g_glow_failed = true;
            LogLine(L"glow shader unavailable: no glow");
        }
        if (code != nullptr) code->Release();
        if (g_glow_failed) return false;
    }
    if (g_glow_states == nullptr)
    {
        static const float zero[16]{};
        if (FAILED(device->BeginStateBlock())) return false;
        device->SetPixelShader(nullptr);
        device->SetPixelShaderConstantF(31, zero, 1);
        device->SetVertexShaderConstantF(0, zero, 4);
        for (const D3DRENDERSTATETYPE state : {D3DRS_ALPHABLENDENABLE, D3DRS_SRCBLEND, D3DRS_DESTBLEND, D3DRS_BLENDOP,
                 D3DRS_SEPARATEALPHABLENDENABLE, D3DRS_ZWRITEENABLE, D3DRS_DEPTHBIAS, D3DRS_FOGENABLE})
            device->SetRenderState(state, 0);
        if (FAILED(device->EndStateBlock(&g_glow_states))) g_glow_states = nullptr;
        if (g_glow_states == nullptr) return false;
    }
    if (g_glow_clock.QuadPart == 0) QueryPerformanceFrequency(&g_glow_clock);
    return true;
}

void OnDeviceReset()
{
    if (g_glow_states != nullptr) g_glow_states->Release();
    g_glow_states = nullptr;
}

DWORD FloatBits(float value)
{
    DWORD bits;
    std::memcpy(&bits, &value, sizeof(bits));
    return bits;
}

// Before each solid draw of a glowing body: the same draw shifted a few pixels
// in eight directions, in rings, in additive white that writes no depth. The
// body itself then draws over the inside, leaving a soft white rim of even width
// whatever its shape (a body lies flat, so growing it about a centre does not
// work: the game's bound is the standing figure's). A slow pulse draws the eye.
void GlowDraw(IDirect3DDevice9* device, const d3d_queue::Highlight& highlight)
{
    const int width = g_view_width.load();
    const int height = g_view_height.load();
    if (width <= 0 || height <= 0 || !PrepareGlow(device)) return;
    LARGE_INTEGER now{};
    QueryPerformanceCounter(&now);
    const double seconds = static_cast<double>(now.QuadPart) / static_cast<double>(g_glow_clock.QuadPart);
    const float pulse = 0.75f + 0.25f * static_cast<float>(std::sin(seconds * 3.2));

    g_glow_states->Capture();
    device->SetPixelShader(g_glow_shader);
    device->SetRenderState(D3DRS_ALPHABLENDENABLE, TRUE);
    device->SetRenderState(D3DRS_SEPARATEALPHABLENDENABLE, FALSE);
    device->SetRenderState(D3DRS_SRCBLEND, D3DBLEND_ONE);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_ONE);
    device->SetRenderState(D3DRS_BLENDOP, D3DBLENDOP_ADD);
    device->SetRenderState(D3DRS_ZWRITEENABLE, FALSE);
    device->SetRenderState(D3DRS_FOGENABLE, FALSE);
    // Toward the camera, so the rim along the ground the body lies on shows.
    device->SetRenderState(D3DRS_DEPTHBIAS, FloatBits(-0.0004f));

    struct Ring
    {
        float pixels;
        float strength;
    };
    // Outer rings first; eight copies each, so the strengths add up around the edge.
    constexpr Ring kRings[] = {{6.5f, 0.045f}, {4.0f, 0.09f}, {2.0f, 0.16f}};
    constexpr float kDirections[8][2] = {{1, 0}, {0.7071f, 0.7071f}, {0, 1}, {-0.7071f, 0.7071f}, {-1, 0},
        {-0.7071f, -0.7071f}, {0, -1}, {0.7071f, -0.7071f}};
    for (const Ring& ring : kRings)
    {
        const float k = ring.strength * pulse;
        const float white[4] = {k, k, k, 1.0f};
        device->SetPixelShaderConstantF(31, white, 1);
        for (const auto& direction : kDirections)
        {
            // A shift of (ox, oy) in NDC: x' = x + ox w (c0..c3 are the rows of the clip transform).
            const float ox = direction[0] * ring.pixels * 2.0f / static_cast<float>(width);
            const float oy = direction[1] * ring.pixels * 2.0f / static_cast<float>(height);
            float shifted[16];
            std::memcpy(shifted, highlight.wvp, sizeof(shifted));
            for (int c = 0; c < 4; ++c)
            {
                shifted[0 + c] = highlight.wvp[0 + c] + ox * highlight.wvp[12 + c];
                shifted[4 + c] = highlight.wvp[4 + c] + oy * highlight.wvp[12 + c];
            }
            device->SetVertexShaderConstantF(0, shifted, 4);
            d3d_queue::DrawUnfiltered(device, highlight.call);
        }
    }
    g_glow_states->Apply();
}

// ObjectLoopCall: once per world frame, before the objects update, so the pick
// sees a whole scene (from inside the loop it gave a different answer each time).
const void* g_object_loop{};  // 0x42fcce (maybe detoured by stability)

bool g_had_glow{};

void __cdecl OnWorldFrame()
{
    if (!g_kept.empty() || g_hovering) UpdateCursor();
    if (!g_kept.empty() || g_had_glow) RefreshGlowFigures();
    g_had_glow = !g_kept.empty();
}

__declspec(naked) void ObjectLoopStub()
{
    __asm
    {
        pushad
        pushfd
        call OnWorldFrame
        popfd
        popad
        jmp dword ptr [g_object_loop]
    }
}

// RightClickPlayerKind: EAX = the picked object. Players (kind 0) and kept
// corpses (kind 7 with a server id) go on to select + interact.
__declspec(naked) void RightClickStub()
{
    __asm
    {
        cmp word ptr [eax + 0xda6], 0
        je accept
        cmp word ptr [eax + 0xda6], 7
        jne reject
        cmp dword ptr [eax + 0x1a48], 0
        je reject
    accept:
        jmp dword ptr [g_accept]
    reject:
        jmp dword ptr [g_reject]
    }
}
}  // namespace

bool Install(LogFunction log)
{
    g_log = log;
    if (!game::IsExpectedBuild())
    {
        LogLine(L"unexpected game1127.dll build: off");
        return false;
    }
    g_remove_object = game::Address(sym::RemoveObjectCall.target);
    g_object_at = game::Address(sym::ObjectAt.va);
    g_index_by_id = reinterpret_cast<sym::ObjectIndexByIdFn>(game::Address(sym::ObjectIndexById.va));
    g_delete = reinterpret_cast<sym::ObjectDeleteFn>(game::Address(sym::ObjectDelete.va));
    g_corpse_from_npc = reinterpret_cast<sym::CorpseFromNpcFn>(game::Address(sym::CorpseFromNpc.va));
    g_world_pick = game::Address(sym::WorldPick.va);
    g_ui_hit_test = reinterpret_cast<sym::UiHitTestFn>(game::Address(sym::UiHitTest.va));
    g_shovel = MakeShovelCursor();
    g_object_loop = reinterpret_cast<const void*>(game::Address(sym::ObjectLoopCall.target));
    g_accept = reinterpret_cast<const void*>(game::Address(0x0043c167U));
    g_reject = reinterpret_cast<const void*>(game::Address(0x0043c1baU));

    static Patcher patcher("monster-corpse", log);
    patcher.RedirectCall(sym::RemoveObjectCall, reinterpret_cast<const void*>(&RemoveObjectStub));
    patcher.Hook(sym::NpcCreatePacket, &NpcCreateHook, &g_npc_create);
    patcher.Hook(sym::ObjectTick, &ObjectTickHook, &g_object_tick);
    patcher.RedirectCall(sym::ObjectLoopCall, reinterpret_cast<const void*>(&ObjectLoopStub));
    patcher.JumpFrom(sym::RightClickPlayerKind, reinterpret_cast<const void*>(&RightClickStub));
    if (!patcher.Commit())
    {
        LogLine(L"could not patch the client: off");
        return false;
    }
    // The white glow draws through the D3D worker, when it runs (Stats panel or weather on).
    d3d_queue::SetFigureHighlight(&IsGlowFigure, &GlowDraw);
    d3d_queue::SetResetHandler(&OnDeviceReset);
    LogLine(L"installed");
    return true;
}
}  // namespace btmod::monster_corpse
