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
#include <vector>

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

// --- Remnant: a silvery-gold circle and sparkles at a kept body ----------------------------------------------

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

// Device thread: the remnant's sparkle pixel shader and a state block of just
// the states the effect changes (the device is pure: nothing can be read back,
// so everything goes back from the block).
IDirect3DPixelShader9* g_spark_shader{};
IDirect3DStateBlock9* g_remnant_states{};
bool g_remnant_failed{};
LARGE_INTEGER g_remnant_clock{};

// Remnant light (uv -1..1 over the quad). TEXCOORD1: x = brightness,
// y = twinkle, z = kind (0 a mote with a trail, 1 a star glint), w = the
// mote head's size along the quad (the rest behind it is its trail; the quad
// points along the mote's motion). TEXCOORD2 = its tint. Centres burn white.
constexpr char kSparkShader[] = R"(
float4 main(float2 uv : TEXCOORD0, float4 p : TEXCOORD1, float4 c : TEXCOORD2) : COLOR
{
    float ax = abs(uv.x);
    float ay = abs(uv.y);
    float wy = saturate(1.0 - ay * ay);

    // Mote: a soft head at the front, a trail thinning and fading behind it.
    float k = max(p.w, 0.05);
    float hx = (uv.x - (1.0 - k)) / k;
    float r2 = hx * hx + uv.y * uv.y;
    float along = saturate(((1.0 - k) - uv.x) / max(2.0 - 2.0 * k, 0.001));
    float behind = step(uv.x, 1.0 - k);
    float head = (exp(-r2 * 12.0) * 2.0 + exp(-r2 * 3.2) * 0.16) * saturate(1.0 - hx * hx);
    float fall = 1.0 - along;
    float trail = behind * exp(-uv.y * uv.y * (9.0 + 40.0 * along)) * fall * fall * 0.85 * saturate(1.0 - along * along);
    float mote = lerp(head, max(head, trail), behind) * wy;

    // Glint: a hot core, four long thin rays and four short diagonal ones.
    float g2 = ax * ax + ay * ay;
    float rays = exp(-ax * 28.0) * exp(-ay * 2.3) + exp(-ay * 28.0) * exp(-ax * 2.3);
    float dx = abs(uv.x + uv.y) * 0.7071;
    float dy = abs(uv.x - uv.y) * 0.7071;
    float diag = (exp(-dx * 30.0) * exp(-dy * 5.0) + exp(-dy * 30.0) * exp(-dx * 5.0)) * 0.4;
    float glint = (exp(-g2 * 32.0) * 2.6 + exp(-g2 * 6.0) * 0.22 + (rays + diag) * (0.7 + 0.6 * p.y)) *
        saturate(1.0 - ax * ax) * wy;

    float v = lerp(mote, glint, p.z) * p.x;
    float3 colour = lerp(c.rgb, float3(1.0, 0.99, 0.96), saturate(v * 0.35));
    // Alpha dims what is behind a little, so the tint still shows on snow.
    return float4(colour * v, saturate(v) * 0.45);
}
)";

struct RemnantVertex
{
    float x, y, z, rhw;
    float u, v;
    float p[4];
    float c[4];
};
constexpr DWORD kRemnantFvf = D3DFVF_XYZRHW | D3DFVF_TEX3 | D3DFVF_TEXCOORDSIZE2(0) | D3DFVF_TEXCOORDSIZE4(1) |
    D3DFVF_TEXCOORDSIZE4(2);

// Set by the weather pass while it paints the ground (game thread); the
// sparkles collected for it (device thread).
std::atomic<bool> g_defer_sparks{};
std::vector<RemnantVertex> g_deferred_sparks;

IDirect3DPixelShader9* CompileRemnantShader(IDirect3DDevice9* device, const char* source, std::size_t length, const char* name)
{
    const HMODULE compiler = LoadLibraryW(L"d3dcompiler_47.dll");
    const auto compile = compiler != nullptr ? reinterpret_cast<pD3DCompile>(GetProcAddress(compiler, "D3DCompile")) : nullptr;
    ID3DBlob* code{};
    ID3DBlob* errors{};
    IDirect3DPixelShader9* shader{};
    if (compile == nullptr || FAILED(compile(source, length, name, nullptr, nullptr, "main", "ps_2_b", 0, 0, &code, &errors)) ||
        FAILED(device->CreatePixelShader(static_cast<const DWORD*>(code->GetBufferPointer()), &shader)))
    {
        shader = nullptr;
        std::string message = std::string("remnant shader ") + name + " unavailable";
        if (errors != nullptr) message += std::string(": ") + static_cast<const char*>(errors->GetBufferPointer());
        LogLine(std::wstring(message.begin(), message.end()));
    }
    if (code != nullptr) code->Release();
    if (errors != nullptr) errors->Release();
    return shader;
}

bool PrepareRemnant(IDirect3DDevice9* device)
{
    if (g_remnant_failed) return false;
    if (g_spark_shader == nullptr)
    {
        g_spark_shader = CompileRemnantShader(device, kSparkShader, sizeof(kSparkShader) - 1, "monster_corpse_spark");
        if (g_spark_shader == nullptr)
        {
            g_remnant_failed = true;
            return false;
        }
    }
    if (g_remnant_states == nullptr)
    {
        if (FAILED(device->BeginStateBlock())) return false;
        device->SetVertexShader(nullptr);
        device->SetPixelShader(nullptr);
        device->SetFVF(kRemnantFvf);
        device->SetStreamSource(0, nullptr, 0, 0);
        for (const D3DRENDERSTATETYPE state : {D3DRS_ALPHABLENDENABLE, D3DRS_SRCBLEND, D3DRS_DESTBLEND, D3DRS_BLENDOP,
                 D3DRS_SEPARATEALPHABLENDENABLE, D3DRS_ZWRITEENABLE, D3DRS_CULLMODE, D3DRS_FOGENABLE, D3DRS_ALPHATESTENABLE,
                 D3DRS_DEPTHBIAS, D3DRS_STENCILENABLE})
            device->SetRenderState(state, 0);
        for (DWORD stage = 0; stage < 3; ++stage)
        {
            device->SetTextureStageState(stage, D3DTSS_TEXCOORDINDEX, 0);
            device->SetTextureStageState(stage, D3DTSS_TEXTURETRANSFORMFLAGS, 0);
        }
        if (FAILED(device->EndStateBlock(&g_remnant_states))) g_remnant_states = nullptr;
        if (g_remnant_states == nullptr) return false;
    }
    if (g_remnant_clock.QuadPart == 0) QueryPerformanceFrequency(&g_remnant_clock);
    return true;
}

void OnDeviceReset()
{
    if (g_remnant_states != nullptr) g_remnant_states->Release();
    g_remnant_states = nullptr;
    g_deferred_sparks.clear();
}

// World (render space) to screen: false behind the camera.
bool ToScreen(const float* vp, float x, float y, float z, int width, int height, RemnantVertex* out)
{
    const float cx = x * vp[0] + y * vp[4] + z * vp[8] + vp[12];
    const float cy = x * vp[1] + y * vp[5] + z * vp[9] + vp[13];
    const float cz = x * vp[2] + y * vp[6] + z * vp[10] + vp[14];
    const float cw = x * vp[3] + y * vp[7] + z * vp[11] + vp[15];
    if (cw < 1.0f) return false;
    const float rhw = 1.0f / cw;
    out->x = (cx * rhw + 1.0f) * 0.5f * static_cast<float>(width) - 0.5f;
    out->y = (1.0f - cy * rhw) * 0.5f * static_cast<float>(height) - 0.5f;
    out->z = std::clamp(cz * rhw, 0.0f, 1.0f);
    out->rhw = rhw;
    return true;
}

float Hash(std::uint32_t n)
{
    n = (n << 13U) ^ n;
    n = n * (n * n * 15731U + 789221U) + 1376312589U;
    return static_cast<float>(n & 0x7fffffffU) / 2147483647.0f;
}

// Additive, depth-tested against the world, writing no depth and no stencil
// (inside a figure's draw the stencil would mark the quads as figure).
void DrawSparks(IDirect3DDevice9* device, const RemnantVertex* sparks, int count)
{
    g_remnant_states->Capture();
    device->SetVertexShader(nullptr);
    device->SetFVF(kRemnantFvf);
    device->SetRenderState(D3DRS_ALPHABLENDENABLE, TRUE);
    device->SetRenderState(D3DRS_SEPARATEALPHABLENDENABLE, FALSE);
    device->SetRenderState(D3DRS_SRCBLEND, D3DBLEND_ONE);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA);  // premultiplied: glow plus a slight dimming
    device->SetRenderState(D3DRS_BLENDOP, D3DBLENDOP_ADD);
    device->SetRenderState(D3DRS_ZWRITEENABLE, FALSE);
    device->SetRenderState(D3DRS_CULLMODE, D3DCULL_NONE);
    device->SetRenderState(D3DRS_FOGENABLE, FALSE);
    device->SetRenderState(D3DRS_ALPHATESTENABLE, FALSE);
    device->SetRenderState(D3DRS_DEPTHBIAS, 0);
    device->SetRenderState(D3DRS_STENCILENABLE, FALSE);
    // Texture coordinate sets straight through (a figure's draw can leave
    // them remapped or generated, which scrambled the tint).
    for (DWORD stage = 0; stage < 3; ++stage)
    {
        device->SetTextureStageState(stage, D3DTSS_TEXCOORDINDEX, stage);
        device->SetTextureStageState(stage, D3DTSS_TEXTURETRANSFORMFLAGS, D3DTTFF_DISABLE);
    }
    device->SetPixelShader(g_spark_shader);
    device->DrawPrimitiveUP(D3DPT_TRIANGLELIST, count / 3, sparks, sizeof(RemnantVertex));
    g_remnant_states->Apply();
}

// Per figure (device thread): the frame it was last drawn in, and when its
// remnant first showed (it grows in).
std::uint32_t g_remnant_frame[kMaxGlowFigures]{};
double g_remnant_since[kMaxGlowFigures]{};
double g_remnant_last[kMaxGlowFigures]{};

// Before the first solid draw of a kept body each frame: silvery-gold sparkles
// rising from it, spread to the monster's size.
void RemnantDraw(IDirect3DDevice9* device, const d3d_queue::Highlight& highlight)
{
    const int figure = highlight.figure;
    if (figure <= 0 || figure >= kMaxGlowFigures || g_remnant_frame[figure] == highlight.frame) return;
    g_remnant_frame[figure] = highlight.frame;
    const int width = g_view_width.load();
    const int height = g_view_height.load();
    if (width <= 0 || height <= 0 || !PrepareRemnant(device)) return;

    LARGE_INTEGER now{};
    QueryPerformanceCounter(&now);
    const double seconds = static_cast<double>(now.QuadPart) / static_cast<double>(g_remnant_clock.QuadPart);
    if (seconds - g_remnant_last[figure] > 1.0) g_remnant_since[figure] = seconds;  // newly in sight: grow in
    g_remnant_last[figure] = seconds;
    const float grow = std::clamp(static_cast<float>(seconds - g_remnant_since[figure]) / 0.8f, 0.0f, 1.0f);
    const float t = static_cast<float>(std::fmod(seconds, 3600.0));

    // The bound radius is the standing figure's (about half its height): a
    // little wider than that covers the body lying down.
    const float radius = std::clamp(highlight.radius * 1.3f, 44.0f, 300.0f) * (0.6f + 0.4f * grow);
    const float* const vp = highlight.view_projection;
    const float px = highlight.position[0], py = highlight.position[1];
    const float ground = highlight.position[2] - 4.0f;  // up is -z: just above the ground

    // Pixels per world unit at the body, for the sparkles' size.
    // (Both ground axes: the one the camera looks along is foreshortened.)
    RemnantVertex centre{}, side_x{}, side_y{};
    const bool scaled = ToScreen(vp, px, py, ground, width, height, &centre) &&
        ToScreen(vp, px + radius, py, ground, width, height, &side_x) &&
        ToScreen(vp, px, py + radius, ground, width, height, &side_y);
    const float per_unit = scaled
        ? std::max(std::hypot(side_x.x - centre.x, side_x.y - centre.y), std::hypot(side_y.x - centre.x, side_y.y - centre.y)) / radius
        : 0.0f;

    // Each light is deterministic from its index and the time.
    // Motes: rise from over the body on a slow spiral, drawing in a little as
    // they go, with a trail behind them along their motion on screen.
    // Glints: now and then a larger star flashes and turns over the body.
    constexpr int kMotes = 48;
    constexpr int kGlints = 5;
    RemnantVertex sparks[(kMotes + kGlints) * 6];
    int spark_count = 0;
    const float lift = std::max(radius, 60.0f);
    auto emit = [&](const RemnantVertex& at, float cx, float cy, float ax, float ay, float bx, float by,
                    float brightness, float twinkle, float kind, float head, const float* tint) {
        // Corners: centre +/- a (along u) +/- b (along v), in screen pixels.
        const float corners[4][2] = {{-1, -1}, {1, -1}, {-1, 1}, {1, 1}};
        RemnantVertex quad[4];
        for (int k = 0; k < 4; ++k)
        {
            quad[k] = at;
            quad[k].x = cx + corners[k][0] * ax + corners[k][1] * bx;
            quad[k].y = cy + corners[k][0] * ay + corners[k][1] * by;
            quad[k].u = corners[k][0];
            quad[k].v = corners[k][1];
            quad[k].p[0] = brightness;
            quad[k].p[1] = twinkle;
            quad[k].p[2] = kind;
            quad[k].p[3] = head;
            for (int i = 0; i < 4; ++i) quad[k].c[i] = tint[i];
        }
        sparks[spark_count++] = quad[0]; sparks[spark_count++] = quad[1]; sparks[spark_count++] = quad[2];
        sparks[spark_count++] = quad[1]; sparks[spark_count++] = quad[3]; sparks[spark_count++] = quad[2];
    };
    auto tint_for = [](float h, float* out) {
        // Champagne gold to cool silver.
        out[0] = 1.00f + (0.86f - 1.00f) * h;
        out[1] = 0.80f + (0.92f - 0.80f) * h;
        out[2] = 0.48f + (1.00f - 0.48f) * h;
        out[3] = 1.0f;
    };

    for (int n = 0; n < kMotes && per_unit > 0.0f; ++n)
    {
        const std::uint32_t seed = static_cast<std::uint32_t>(figure) * 7919U + static_cast<std::uint32_t>(n) * 104729U;
        const float life = 2.2f + 1.6f * Hash(seed + 1);
        const float phase = t + Hash(seed + 2) * life;
        const float age = std::fmod(phase, life) / life;  // 0..1
        const std::uint32_t round = static_cast<std::uint32_t>(phase / life);
        const float a0 = 6.2831853f * Hash(seed + 3 + round * 31U);
        const float spread = std::sqrt(Hash(seed + 4 + round * 37U)) * 0.6f * radius + 4.0f;
        const float spin = (Hash(seed + 10) < 0.5f ? -1.0f : 1.0f) * (1.0f + Hash(seed + 11));
        const float climb = (0.5f + 0.5f * Hash(seed + 5)) * lift * 1.3f;
        auto place = [&](float g, RemnantVertex* out) {
            const float angle = a0 + spin * g;
            const float r = spread * (1.0f - 0.4f * g);
            const float rise = std::pow(g, 0.85f) * climb;
            return ToScreen(vp, px + std::cos(angle) * r, py + std::sin(angle) * r, ground - 6.0f - rise, width, height, out);
        };
        RemnantVertex at{}, before{};
        if (!place(age, &at)) continue;
        const bool moved = place(std::max(0.0f, age - 0.16f), &before);
        const float fade = std::pow(std::sin(3.14159265f * age), 1.3f);
        const float twinkle = 0.55f + 0.45f * std::sin(t * (7.0f + 5.0f * Hash(seed + 7)) + Hash(seed + 8) * 20.0f);
        const float brightness = fade * (0.4f + 0.6f * twinkle) * grow * 1.7f;
        if (brightness < 0.02f) continue;
        const float size = std::clamp((4.5f + 4.0f * Hash(seed + 9)) * per_unit * at.rhw / centre.rhw, 3.5f, 22.0f);
        // Along the motion on screen (straight up if it barely moved).
        float dx = moved ? at.x - before.x : 0.0f;
        float dy = moved ? at.y - before.y : -1.0f;
        float length = std::hypot(dx, dy);
        if (length < 0.5f)
        {
            dx = 0.0f;
            dy = -1.0f;
            length = 0.0f;
        }
        else
        {
            dx /= length;
            dy /= length;
        }
        const float trail = std::min(length * 2.2f, size * 6.0f);
        const float half = size + trail * 0.5f;
        float tint[4];
        tint_for(Hash(seed + 12), tint);
        emit(at, at.x - dx * trail * 0.5f, at.y - dy * trail * 0.5f, dx * half, dy * half, -dy * size, dx * size,
             brightness, twinkle, 0.0f, size / half, tint);
    }

    for (int n = 0; n < kGlints && per_unit > 0.0f; ++n)
    {
        const std::uint32_t seed = static_cast<std::uint32_t>(figure) * 6271U + static_cast<std::uint32_t>(n) * 15485863U + 77U;
        const float life = 2.6f + 2.2f * Hash(seed + 1);
        const float phase = t + Hash(seed + 2) * life;
        const float age = std::fmod(phase, life) / life;
        const std::uint32_t round = static_cast<std::uint32_t>(phase / life);
        const float angle = 6.2831853f * Hash(seed + 3 + round * 31U);
        const float spread = std::sqrt(Hash(seed + 4 + round * 37U)) * 0.55f * radius;
        const float up = (0.1f + 0.6f * Hash(seed + 5 + round * 41U)) * lift;
        RemnantVertex at{};
        if (!ToScreen(vp, px + std::cos(angle) * spread, py + std::sin(angle) * spread, ground - 8.0f - up, width, height, &at))
            continue;
        const float flash = std::pow(std::sin(3.14159265f * age), 8.0f);  // brief
        const float brightness = flash * grow * 1.5f;
        if (brightness < 0.02f) continue;
        const float size = std::clamp((16.0f + 14.0f * Hash(seed + 9)) * per_unit * at.rhw / centre.rhw, 10.0f, 56.0f) *
            (0.6f + 0.4f * flash);
        const float turn = Hash(seed + 6) * 1.5708f + age * 0.9f;
        const float cs = std::cos(turn);
        const float sn = std::sin(turn);
        float tint[4];
        tint_for(0.35f + 0.5f * Hash(seed + 12 + round * 7U), tint);
        emit(at, at.x, at.y, cs * size, sn * size, -sn * size, cs * size, brightness, flash, 1.0f, 0.5f, tint);
    }

    if (spark_count == 0) return;
    if (g_defer_sparks.load())
    {
        // The weather pass paints settled snow / wet ground over the world
        // after this, sparkles included: it draws these right after that.
        if (g_deferred_sparks.size() > 64 * 6 * 64) g_deferred_sparks.clear();  // the pass stopped running
        g_deferred_sparks.insert(g_deferred_sparks.end(), sparks, sparks + spark_count);
        return;
    }
    DrawSparks(device, sparks, spark_count);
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
    // The remnant draws through the D3D worker, when it runs (Stats panel or weather on).
    d3d_queue::SetFigureHighlight(&IsGlowFigure, &RemnantDraw);
    d3d_queue::SetResetHandler(&OnDeviceReset);
    LogLine(L"installed");
    return true;
}

void DeferSparks(bool defer)
{
    g_defer_sparks.store(defer);
}

void DrawDeferredSparks(IDirect3DDevice9* device)
{
    if (g_deferred_sparks.empty()) return;
    if (g_spark_shader != nullptr && g_remnant_states != nullptr)
        DrawSparks(device, g_deferred_sparks.data(), static_cast<int>(g_deferred_sparks.size()));
    g_deferred_sparks.clear();
}

}  // namespace btmod::monster_corpse
