#include "btmod/inventory.h"

#include "btmod/chat.h"
#include "btmod/game.h"
#include "btmod/game1127_symbols.generated.h"

#include <windows.h>

#include <chrono>
#include <cstdio>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <optional>
#include <set>
#include <sstream>

namespace btmod::inventory
{
// Defined in inventory_overlay_win.cpp.
void DrawOverlay(IDirect3DDevice9* device, const overlay::DeviceCalls& calls,
    const std::vector<Item>& items);

namespace
{
namespace sym = btmod::game1127::sym;
using Clock = std::chrono::steady_clock;

// The client's item table: one 0x1d4-byte record per DOL slot number, filled
// by the InventoryUpdate handler. A record whose name starts with NUL is empty.
constexpr std::uintptr_t kItemTableVa = 0x00f96fb0U;
constexpr std::uintptr_t kRecordSize = 0x1d4U;
constexpr std::uintptr_t kLevelOffset = 0x10U;
constexpr std::uintptr_t kObjectTypeOffset = 0x20U;  // low 6 bits
constexpr std::uintptr_t kQualityOffset = 0x34U;
constexpr std::uintptr_t kCountOffset = 0x40U;  // 0 means 1
constexpr std::uintptr_t kNameOffset = 0x4cU;
constexpr std::size_t kNameLength = 128;

// One move in flight at a time; the next waits for the server's update.
constexpr auto kMoveTimeout = std::chrono::milliseconds(900);
constexpr auto kMoveGap = std::chrono::milliseconds(60);
constexpr int kMaxMoves = 160;

enum class JobKind
{
    None,
    Sort,
    Stack,
};

struct Job
{
    JobKind kind{JobKind::None};
    SortMode mode{SortMode::Type};
    int moves{};
    std::optional<Move> pending;
    std::vector<Item> before;
    Clock::time_point sent{};
    std::set<std::pair<int, int>> refused;
};

Job g_job;
std::string g_search;
std::set<int> g_locked;
bool g_locks_loaded{};

std::filesystem::path LocksPath()
{
    wchar_t game_path[MAX_PATH]{};
    if (GetModuleFileNameW(GetModuleHandleW(L"game1127.dll"), game_path, MAX_PATH) == 0) return {};
    return std::filesystem::path(game_path).parent_path() / L"btmod-inventory.txt";
}

void LoadLocks()
{
    if (g_locks_loaded) return;
    g_locks_loaded = true;
    std::ifstream in(LocksPath());
    std::string word;
    int slot = 0;
    while (in >> word >> slot)
        if (word == "lock" && slot >= kFirstBackpack && slot <= kLastBackpack) g_locked.insert(slot);
}

void SaveLocks()
{
    std::ofstream out(LocksPath(), std::ios::trunc);
    out << "# btmod inventory: backpack slots (40-79) sorting leaves alone\n";
    for (const int slot : g_locked) out << "lock " << slot << '\n';
}

bool SameSnapshot(const std::vector<Item>& a, const std::vector<Item>& b)
{
    if (a.size() != b.size()) return false;
    for (std::size_t i = 0; i < a.size(); ++i)
        if (a[i].slot != b[i].slot || !SameItem(a[i], b[i])) return false;
    return true;
}

const Item* At(const std::vector<Item>& items, int slot)
{
    for (const Item& item : items)
        if (item.slot == slot) return &item;
    return nullptr;
}

void SendMove(const Move& move)
{
    std::uint8_t live[kMaxSignatureBytes]{};
    const std::uintptr_t address = game::Address(sym::MoveItem.va);
    if (!ReadBytes(address, live, sym::MoveItem.size) ||
        std::memcmp(live, sym::MoveItem.bytes, sym::MoveItem.size) != 0)
        return;
    reinterpret_cast<sym::MoveItemFn>(address)(move.to, move.from, move.count);
}

// done: "Sorted"; already: "sorted".
void Finish(const char* done, const char* already)
{
    char line[128]{};
    if (g_job.moves == 0) std::snprintf(line, sizeof(line), "[Inventory] Already %s.", already);
    else std::snprintf(line, sizeof(line), "[Inventory] %s in %d move%s.", done, g_job.moves,
        g_job.moves == 1 ? "" : "s");
    chat::Print(line);
    g_job = {};
}

// Advances the running job by at most one move.
void Tick()
{
    if (g_job.kind == JobKind::None) return;
    const Clock::time_point now = Clock::now();
    const std::vector<Item> items = ReadBackpack();
    if (g_job.pending)
    {
        const bool answered = !SameSnapshot(items, g_job.before);
        if (!answered && now - g_job.sent < kMoveTimeout) return;
        if (now - g_job.sent < kMoveGap) return;
        // A stack attempt that left both items in place swapped instead.
        if (g_job.kind == JobKind::Stack)
        {
            const Item* from = At(items, g_job.pending->from);
            const Item* to = At(items, g_job.pending->to);
            if (from != nullptr && to != nullptr && from->name == to->name)
                g_job.refused.insert({g_job.pending->from, g_job.pending->to});
        }
        if (!answered && g_job.kind == JobKind::Sort)
        {
            chat::Print("[Inventory] The server did not answer a move; stopped.");
            g_job = {};
            return;
        }
        g_job.pending.reset();
    }
    if (g_job.moves >= kMaxMoves)
    {
        chat::Print("[Inventory] Too many moves; stopped.");
        g_job = {};
        return;
    }
    std::optional<Move> next;
    if (g_job.kind == JobKind::Stack)
        next = NextStackMove(items, g_job.refused, g_locked);
    else
        next = NextSortMove(items, g_job.mode, g_locked);
    if (!next)
    {
        if (g_job.kind == JobKind::Stack) Finish("Stacked", "stacked");
        else if (g_job.mode == SortMode::Slot) Finish("Tidied", "tidy");
        else Finish("Sorted", "sorted");
        return;
    }
    g_job.before = items;
    g_job.pending = next;
    g_job.sent = now;
    ++g_job.moves;
    SendMove(*next);
}

bool Begin(JobKind kind, SortMode mode)
{
    if (g_job.kind != JobKind::None)
    {
        chat::Print("[Inventory] Busy; /sort stop to cancel.");
        return false;
    }
    LoadLocks();
    g_job = {};
    g_job.kind = kind;
    g_job.mode = mode;
    return true;
}

std::string Help()
{
    return "[Inventory] /sort [type|name|level|quality], /stack, /tidy, /find <words>, /sort stop. "
           "Middle-click a backpack slot to lock it.";
}
}  // namespace

std::vector<Item> ReadBackpack()
{
    std::vector<Item> items;
    const std::uintptr_t table = game::Address(kItemTableVa);
    if (table == 0U) return items;
    for (int slot = kFirstBackpack; slot <= kLastBackpack; ++slot)
    {
        const std::uintptr_t record = table + static_cast<std::uintptr_t>(slot) * kRecordSize;
        char name[kNameLength + 1]{};
        if (!ReadBytes(record + kNameOffset, name, kNameLength) || name[0] == '\0') continue;
        Item item;
        item.slot = slot;
        const char* text = name;
        // Stacks arrive as "12 Arrows": the count is also in the record.
        const char* digits = text;
        while (*digits >= '0' && *digits <= '9') ++digits;
        if (digits != text && *digits == ' ') text = digits + 1;
        item.name = text;
        item.count = std::max(1, ReadOr<int>(record + kCountOffset, 0));
        item.level = ReadOr<int>(record + kLevelOffset, 0);
        item.quality = ReadOr<int>(record + kQualityOffset, 0);
        item.object_type = ReadOr<int>(record + kObjectTypeOffset, 0) & 0x3f;
        items.push_back(std::move(item));
    }
    return items;
}

bool StartSort(SortMode mode)
{
    if (!Begin(JobKind::Sort, mode)) return false;
    return true;
}

bool StartStack()
{
    return Begin(JobKind::Stack, SortMode::Type);
}

bool StartTidy()
{
    return Begin(JobKind::Sort, SortMode::Slot);
}

void Stop()
{
    if (g_job.kind == JobKind::None) return;
    g_job = {};
    chat::Print("[Inventory] Stopped.");
}

void SetSearch(const std::string& query)
{
    g_search = query;
    if (query.empty())
    {
        chat::Print("[Inventory] Search cleared.");
        return;
    }
    int matches = 0;
    for (const Item& item : ReadBackpack())
        if (Matches(item, query)) ++matches;
    char line[160]{};
    std::snprintf(line, sizeof(line), "[Inventory] %d item%s match \"%s\".", matches,
        matches == 1 ? "" : "s", query.c_str());
    chat::Print(line);
}

void SetSearchQuiet(const std::string& query)
{
    g_search = query;
}

const std::string& Search()
{
    return g_search;
}

std::set<int>& Locked()
{
    LoadLocks();
    return g_locked;
}

void ToggleLock(int slot)
{
    LoadLocks();
    if (!g_locked.erase(slot)) g_locked.insert(slot);
    SaveLocks();
}

bool Busy()
{
    return g_job.kind != JobKind::None;
}

void Install()
{
    chat::RegisterCommand("sort", [](const std::string& arguments) {
        if (arguments == "stop" || arguments == "cancel")
        {
            Stop();
            return;
        }
        if (arguments == "help" || arguments == "?")
        {
            chat::Print(Help());
            return;
        }
        const std::optional<SortMode> mode = ModeFromName(arguments);
        if (!mode)
        {
            chat::Print(Help());
            return;
        }
        if (StartSort(*mode))
            chat::Print(std::string("[Inventory] Sorting by ") + ModeName(*mode) + "...");
    });
    chat::RegisterCommand("stack", [](const std::string&) {
        if (StartStack()) chat::Print("[Inventory] Stacking...");
    });
    chat::RegisterCommand("tidy", [](const std::string&) {
        if (StartTidy()) chat::Print("[Inventory] Tidying...");
    });
    chat::RegisterCommand("find", [](const std::string& arguments) { SetSearch(arguments); });
}

void Frame(IDirect3DDevice9* device, const overlay::DeviceCalls& calls)
{
    Tick();
    if (device != nullptr) DrawOverlay(device, calls, ReadBackpack());
}
}  // namespace btmod::inventory
