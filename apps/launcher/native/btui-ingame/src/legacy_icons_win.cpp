// Legacy (Shrouded Isles) spell and style icons.
//
// Since Catacombs the client composes every icon at draw time: icons.csv row N
// names a picture in one of 19 sheets (ids 0..1899) and a border drawn over it
// (IconCompose 0x5125e3). Shrouded Isles had no icons.csv: an icon id was a
// cell in one of 22 sheets (SPL1_B.bmp, COMBAT1_B.bmp, ...) with the border
// painted in, and each spell and style named its icon in spells.csv and
// styles.csv.
//
// This brings the old pictures back without touching a client file:
// - The SI pictures this patch can draw, packed into sheets of their own, are
//   client files (icons/legacy/*.bmp, shipped by btclient). Each is checked
//   against the hash this build expects, written out as a 24-bit BMP under
//   %LOCALAPPDATA%\Blackthorn\legacy-icons and loaded through the game's own
//   image loader into sheets of our own, beside the game's 19 (which cannot
//   grow: they are a fixed array). Icon ids stay SI's; kLegacyCells says
//   where each picture is. A missing or different sheet keeps its icons
//   modern.
// - Once icons.csv is read (IconTableLoad, after spells.csv and styles.csv),
//   each icons.csv row used by a spell or style that SI knew gets the SI icon
//   most of them had. A spell or style whose SI icon differs from its row's
//   gets a spare icons.csv row of its own (a copy of its row, so nothing else
//   changes) and points at that instead.
// - IconCompose draws a row that has an SI icon from the SI sheet, border and
//   all; every other row (newer spells, items, abilities) keeps its modern
//   picture and border.
// - Spells SI never had (custom_icons.json) get the cata+ client's classic
//   picture for them (icon ids 2200 and up, in sheets BT1..): a spare row
//   each, drawn the same way.
#include "legacy_icons_win.h"

#include "legacy_icons_data.generated.h"

#include "btmod/game.h"
#include "btmod/game1127_symbols.generated.h"
#include "btmod/patch.h"

#include <windows.h>

#include <algorithm>
#include <array>
#include <cctype>
#include <climits>
#include <cstdint>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <map>
#include <string>
#include <utility>
#include <vector>

namespace btui::legacy_icons
{
namespace
{
using btmod::LogFunction;
namespace game = btmod::game;
namespace sym = btmod::game1127::sym;

constexpr int kIconRows = 0x1838;  // IconCompose clamps rows to this
constexpr std::size_t kIconRowBytes = 20;
constexpr std::size_t kNameOffset = 0;
constexpr std::size_t kIconOffset = 0x40;
constexpr std::size_t kSpellStride = 0x8c;
constexpr std::size_t kStyleStride = 0x68;
constexpr int kSheetCount = static_cast<int>(std::size(kLegacySheets));
constexpr wchar_t kCacheVersion[] = L"v2";

// The game's icon sheet (what IconSheetDrawCell reads).
struct Sheet
{
    void* image;
    int first;
    int rows;
    int columns;
    int cell_height;
    int cell_width;
    int flags;
};
static_assert(sizeof(Sheet) == 0x1c);

LogFunction g_log{};
sym::IconComposeFn g_compose{};
sym::IconTableLoadFn g_table_load{};
// SI (or Blackthorn) icon id per row while mapping, then the cell to draw
// (sheet index * 100 + cell); -1 = modern.
std::array<std::int16_t, kIconRows> g_legacy_icon{};
std::array<Sheet, kSheetCount> g_sheets{};
enum class SheetState
{
    NotLoaded,
    Ready,
    Failed,
} g_sheet_state = SheetState::NotLoaded;

void Log(const std::wstring& text)
{
    if (g_log != nullptr) g_log((L"Legacy icons: " + text).c_str());
}

template <typename T>
T* At(std::uintptr_t va)
{
    return reinterpret_cast<T*>(game::Address(va));
}

template <typename Fn>
Fn GameFunction(const btmod::FunctionSymbol& symbol)
{
    return reinterpret_cast<Fn>(game::Address(symbol.va));
}

bool HasBytes(const btmod::FunctionSymbol& symbol)
{
    std::uint8_t live[btmod::kMaxSignatureBytes]{};
    return btmod::ReadBytes(game::Address(symbol.va), live, symbol.size) &&
        std::memcmp(live, symbol.bytes, symbol.size) == 0;
}

// ---- Icon table -----------------------------------------------------------

std::uint8_t* IconRow(int row)
{
    return At<std::uint8_t>(sym::IconTable.va) + static_cast<std::size_t>(row) * kIconRowBytes;
}

bool RowUnused(int row)
{
    const std::uint8_t* bytes = IconRow(row);
    return std::all_of(bytes, bytes + kIconRowBytes, [](std::uint8_t b) { return b == 0; });
}

struct Use
{
    std::int32_t* row;
    int icon;
};

// Words of a name that say what it is: lowercase letter runs of 3+, without
// rank words ("Minor", "Greater") and fillers.
std::vector<std::string> NameWords(const char* name)
{
    static constexpr const char* kIgnored[] = {"the", "and", "from", "for", "with", "minor", "lesser", "greater",
        "superior", "major", "improved", "weak", "strong", "enhanced", "empty", "lore"};
    std::vector<std::string> words;
    std::string word;
    auto flush = [&] {
        if (word.size() >= 3 &&
            std::none_of(std::begin(kIgnored), std::end(kIgnored), [&](const char* w) { return word == w; }))
            words.push_back(word);
        word.clear();
    };
    for (const char* c = name; *c != 0; ++c)
    {
        if (*c >= 'A' && *c <= 'Z') word += static_cast<char>(*c - 'A' + 'a');
        else if (*c >= 'a' && *c <= 'z') word += *c;
        else flush();
    }
    flush();
    return words;
}

std::string Squashed(const char* name)
{
    std::string out;
    for (const char* c = name; *c != 0; ++c)
        if (std::isalnum(static_cast<unsigned char>(*c)) != 0)
            out += static_cast<char>(std::tolower(static_cast<unsigned char>(*c)));
    return out;
}

// Later clients reused some SI ids for other spells (SI's "Warmth from Below"
// is "Minor Earth Invigoration" now), and renamed others ("Healing Spirit 4"
// became "Soothing Spirit"). Same spell: the same name, or a word in common
// (one word may start the other: "Wispfire 2" and "Wisp Glow").
bool SameSpell(const char* si_name, const char* client_name)
{
    if (Squashed(si_name) == Squashed(client_name)) return true;
    const auto si_words = NameWords(si_name);
    for (const std::string& a : NameWords(client_name))
        for (const std::string& b : si_words)
        {
            if (a == b) return true;
            const std::string& shorter = a.size() < b.size() ? a : b;
            const std::string& longer = a.size() < b.size() ? b : a;
            if (shorter.size() >= 4 && longer.compare(0, shorter.size(), shorter) == 0) return true;
        }
    return false;
}

// Where an icon's picture is (sheet index * 100 + cell), or -1: SI showed an
// empty square there, or nothing here uses that picture so it was not packed.
int CellOf(int icon)
{
    const auto found = std::lower_bound(std::begin(kLegacyCells), std::end(kLegacyCells), icon,
        [](const LegacyCell& cell, int id) { return cell.icon < id; });
    return found != std::end(kLegacyCells) && found->icon == icon ? found->cell : -1;
}

bool IsBlank(int icon)
{
    return CellOf(icon) < 0;
}

void CollectUses(std::uintptr_t table_va, std::size_t stride, const LegacyIcon* list, std::size_t count,
    std::map<int, std::map<int, int>>& votes, std::vector<Use>& uses)
{
    auto* table = At<std::uint8_t>(table_va);
    for (std::size_t i = 0; i < count; ++i)
    {
        std::uint8_t* record = table + static_cast<std::size_t>(list[i].id) * stride;
        if (record[kNameOffset] == 0) continue;  // not in this client's table
        char name[65]{};
        std::memcpy(name, record + kNameOffset, 64);
        if (!SameSpell(list[i].name, name)) continue;  // the id is another spell now
        if (IsBlank(list[i].icon)) continue;  // an empty square in SI
        auto* row = reinterpret_cast<std::int32_t*>(record + kIconOffset);
        if (*row <= 0 || *row >= kIconRows) continue;  // 0 is the question mark
        ++votes[*row][list[i].icon];
        uses.push_back({row, list[i].icon});
    }
}

int Picture(int row)
{
    return reinterpret_cast<const std::int16_t*>(IconRow(row))[0];
}

// A spell's tier as the modern client shows it: no border, then borders 0..3.
// SI numbered the tiers of a spell one after another (Saint's Vigor 835 ..
// Saint's Perseverance 839), each with its frame painted in. -1: no tier.
int Tier(int row)
{
    const int border = reinterpret_cast<const std::int16_t*>(IconRow(row))[1];
    return border >= -1 && border <= 3 ? border + 1 : -1;
}

// Spells and styles SI's tables do not list (SI's server named some icons
// itself, and later spells reuse old pictures): a row with no SI icon takes
// the one of a row drawing the same modern picture with the same border, or
// failing that the one of the same picture at another tier, stepped to this
// row's tier (never onto an empty cell or into another sheet). Minor Earth
// Invigoration's rows draw Saint's Vigor's picture, so its five tiers get
// Saint's 835..839. Only rows that spells and styles use; items and abilities
// keep theirs. Returns how many rows it gave an SI icon.
int ShareByPicture(const std::map<int, std::map<int, int>>& votes)
{
    std::map<std::pair<int, int>, std::map<int, int>> by_tier;  // (picture, tier) -> SI icon -> spells/styles
    for (const auto& [row, counts] : votes)
    {
        int total = 0;
        for (const auto& [icon, count] : counts) total += count;
        if (Picture(row) >= 0) by_tier[{Picture(row), Tier(row)}][g_legacy_icon[row]] += total;
    }
    auto icon_for = [&](int row) -> int {
        const int picture = Picture(row);
        const int tier = Tier(row);
        std::map<int, int> candidates;  // SI icon -> spells/styles behind it
        for (auto it = by_tier.lower_bound({picture, INT_MIN}); it != by_tier.end() && it->first.first == picture; ++it)
        {
            const int their_tier = it->first.second;
            for (const auto& [icon, count] : it->second)
            {
                if (their_tier == tier)
                {
                    candidates[icon] += count * 1000;  // the same tier wins outright
                    continue;
                }
                if (tier < 0 || their_tier < 0) continue;
                const int stepped = icon + (tier - their_tier);
                if (stepped < 0 || stepped / 100 != icon / 100 || IsBlank(stepped)) continue;
                candidates[stepped] += count;
            }
        }
        if (candidates.empty()) return -1;
        return std::max_element(candidates.begin(), candidates.end(),
            [](const auto& a, const auto& b) { return a.second < b.second; })->first;
    };
    int shared = 0;
    auto share = [&](std::uintptr_t table_va, std::size_t stride, int count) {
        auto* table = At<std::uint8_t>(table_va);
        for (int id = 1; id < count; ++id)
        {
            const std::uint8_t* record = table + static_cast<std::size_t>(id) * stride;
            const int row = *reinterpret_cast<const std::int32_t*>(record + kIconOffset);
            if (record[kNameOffset] == 0 || row <= 0 || row >= kIconRows || g_legacy_icon[row] >= 0) continue;
            const int icon = icon_for(row);
            if (icon < 0) continue;
            g_legacy_icon[row] = static_cast<std::int16_t>(icon);
            ++shared;
        }
    };
    share(sym::SpellTable.va, kSpellStride, 20000);
    share(sym::StyleTable.va, kStyleStride, 1000);
    return shared;
}

// Runs once the startup tables are read, before any packet names a spell.
void MapRows()
{
    g_legacy_icon.fill(-1);
    std::map<int, std::map<int, int>> votes;
    std::vector<Use> uses;
    CollectUses(sym::SpellTable.va, kSpellStride, kLegacySpellIcons, std::size(kLegacySpellIcons), votes, uses);
    CollectUses(sym::StyleTable.va, kStyleStride, kLegacyStyleIcons, std::size(kLegacyStyleIcons), votes, uses);

    for (const auto& [row, counts] : votes)
    {
        // Most spells/styles on the row win; a tie keeps the icon with the
        // row's own number (Mythic kept ids when it redrew the old icons).
        const auto best = std::max_element(counts.begin(), counts.end(), [row = row](const auto& a, const auto& b) {
            if (a.second != b.second) return a.second < b.second;
            return (a.first == row) < (b.first == row);
        });
        g_legacy_icon[row] = static_cast<std::int16_t>(best->first);
    }
    // Rows below 2200 that no SI spell/style names kept their SI number:
    // Mythic redrew SI icon N as icons.csv row N.
    int identity = 0;
    auto keep_number = [&](std::uintptr_t table_va, std::size_t stride, int count) {
        auto* table = At<std::uint8_t>(table_va);
        for (int id = 1; id < count; ++id)
        {
            const std::uint8_t* record = table + static_cast<std::size_t>(id) * stride;
            const int row = *reinterpret_cast<const std::int32_t*>(record + kIconOffset);
            if (record[kNameOffset] == 0 || row <= 0 || row >= kLegacySiSheetCount * 100 || g_legacy_icon[row] >= 0 ||
                IsBlank(row))
                continue;
            g_legacy_icon[row] = static_cast<std::int16_t>(row);
            ++votes[row][row];
            ++identity;
        }
    };
    keep_number(sym::SpellTable.va, kSpellStride, 20000);
    keep_number(sym::StyleTable.va, kStyleStride, 1000);
    const int sharing = ShareByPicture(votes) + identity;

    // Records whose SI icon is not their row's get a spare row of their own.
    std::map<std::pair<int, int>, int> spare_rows;
    int next_spare = kIconRows - 1;
    int moved = 0;
    int unplaced = 0;
    for (const Use& use : uses)
    {
        const int row = *use.row;
        if (g_legacy_icon[row] == use.icon) continue;
        auto found = spare_rows.find({row, use.icon});
        if (found == spare_rows.end())
        {
            while (next_spare > 0 && (!RowUnused(next_spare) || g_legacy_icon[next_spare] >= 0)) --next_spare;
            if (next_spare <= 0)
            {
                ++unplaced;
                continue;
            }
            std::memcpy(IconRow(next_spare), IconRow(row), kIconRowBytes);
            g_legacy_icon[next_spare] = static_cast<std::int16_t>(use.icon);
            found = spare_rows.emplace(std::make_pair(row, use.icon), next_spare--).first;
        }
        *use.row = found->second;
        ++moved;
    }
    // Spells SI never had (custom_icons.json, classic pictures) win over SI's:
    // each spell gets a spare row of its own drawing its picture from the BT
    // sheets.
    int custom = 0;
    auto* spells = At<std::uint8_t>(sym::SpellTable.va);
    for (const LegacyIcon& entry : kLegacyCustomSpellIcons)
    {
        std::uint8_t* record = spells + static_cast<std::size_t>(entry.id) * kSpellStride;
        auto* row = reinterpret_cast<std::int32_t*>(record + kIconOffset);
        if (entry.id >= 20000 || record[kNameOffset] == 0 || *row < 0 || *row >= kIconRows) continue;
        auto found = spare_rows.find({*row, entry.icon});
        if (found == spare_rows.end())
        {
            while (next_spare > 0 && (!RowUnused(next_spare) || g_legacy_icon[next_spare] >= 0)) --next_spare;
            if (next_spare <= 0)
            {
                ++unplaced;
                continue;
            }
            std::memcpy(IconRow(next_spare), IconRow(*row), kIconRowBytes);
            g_legacy_icon[next_spare] = static_cast<std::int16_t>(entry.icon);
            found = spare_rows.emplace(std::make_pair(*row, static_cast<int>(entry.icon)), next_spare--).first;
        }
        *row = found->second;
        ++custom;
    }
    for (std::int16_t& icon : g_legacy_icon)
        if (icon >= 0) icon = static_cast<std::int16_t>(CellOf(icon));
    const auto mapped = std::count_if(g_legacy_icon.begin(), g_legacy_icon.end(), [](std::int16_t i) { return i >= 0; });
    Log(std::to_wstring(uses.size()) + L" spells/styles have an SI icon; " + std::to_wstring(mapped) +
        L" icon rows draw SI art; " + std::to_wstring(moved) + L" moved to " + std::to_wstring(spare_rows.size()) +
        L" spare rows; " + std::to_wstring(sharing) + L" more rows by number or picture; " +
        std::to_wstring(custom) + L" spells with classic icons SI never had" + (unplaced != 0 ? L"; " + std::to_wstring(unplaced) + L" left modern (no spare rows)" : L"") +
        L".");
}

// ---- Sheets ---------------------------------------------------------------

// icons/legacy in the game folder (beside game1127.dll).
std::filesystem::path SheetDirectory()
{
    wchar_t game[MAX_PATH]{};
    const DWORD length = GetModuleFileNameW(GetModuleHandleW(L"game1127.dll"), game, MAX_PATH);
    if (length == 0 || length >= MAX_PATH) return {};
    return std::filesystem::path(game).parent_path() / L"icons" / L"legacy";
}

std::uint64_t Fnv1a(const std::vector<std::uint8_t>& data)
{
    std::uint64_t value = 0xCBF29CE484222325ULL;
    for (const std::uint8_t byte : data) value = (value ^ byte) * 0x100000001B3ULL;
    return value;
}

enum class SourceState
{
    Ok,
    Missing,
    Different,
};

// The sheet as the client ships it, if it is the one this build was made for.
SourceState ReadSourceSheet(const std::filesystem::path& file, std::uint64_t hash, std::vector<std::uint8_t>& data)
{
    std::ifstream in(file, std::ios::binary);
    if (!in) return SourceState::Missing;
    data.assign(std::istreambuf_iterator<char>(in), std::istreambuf_iterator<char>());
    return Fnv1a(data) == hash ? SourceState::Ok : SourceState::Different;
}

// The SI sheets are 8-bit palette BMPs; the game reads 24-bit ones (our own
// BT sheets are 24-bit already and pass through).
bool ToRgbBmp(const std::uint8_t* data, std::size_t size, std::vector<std::uint8_t>& out)
{
    if (size < 54 || data[0] != 'B' || data[1] != 'M') return false;
    BITMAPFILEHEADER file{};
    BITMAPINFOHEADER info{};
    std::memcpy(&file, data, sizeof file);
    std::memcpy(&info, data + sizeof file, sizeof info);
    if (info.biBitCount == 24 && info.biCompression == BI_RGB)
    {
        out.assign(data, data + size);
        return true;
    }
    const int width = info.biWidth;
    const int height = info.biHeight < 0 ? -info.biHeight : info.biHeight;
    if (info.biBitCount != 8 || info.biCompression != BI_RGB || width <= 0 || height <= 0 || width > 4096 ||
        height > 4096)
        return false;
    const std::size_t colours = info.biClrUsed != 0 ? info.biClrUsed : 256;
    const std::size_t palette = sizeof file + info.biSize;
    const std::size_t in_stride = (static_cast<std::size_t>(width) + 3U) & ~3U;
    if (palette + colours * 4 > size || file.bfOffBits + in_stride * height > size || colours > 256) return false;

    const std::size_t out_stride = (static_cast<std::size_t>(width) * 3U + 3U) & ~3U;
    BITMAPFILEHEADER out_file{};
    BITMAPINFOHEADER out_info{};
    out_info.biSize = sizeof out_info;
    out_info.biWidth = width;
    out_info.biHeight = info.biHeight;  // same row order
    out_info.biPlanes = 1;
    out_info.biBitCount = 24;
    out_info.biCompression = BI_RGB;
    out_info.biSizeImage = static_cast<DWORD>(out_stride * height);
    out_file.bfType = 0x4d42;
    out_file.bfOffBits = sizeof out_file + sizeof out_info;
    out_file.bfSize = out_file.bfOffBits + out_info.biSizeImage;
    out.assign(out_file.bfSize, 0);
    std::memcpy(out.data(), &out_file, sizeof out_file);
    std::memcpy(out.data() + sizeof out_file, &out_info, sizeof out_info);
    for (int y = 0; y < height; ++y)
    {
        const std::uint8_t* in = data + file.bfOffBits + in_stride * y;
        std::uint8_t* to = out.data() + out_file.bfOffBits + out_stride * y;
        for (int x = 0; x < width; ++x)
        {
            const std::size_t index = in[x] < colours ? in[x] : 0;
            const std::uint8_t* entry = data + palette + index * 4;  // B, G, R, 0
            to[x * 3] = entry[0];
            to[x * 3 + 1] = entry[1];
            to[x * 3 + 2] = entry[2];
        }
    }
    return true;
}

std::filesystem::path CacheDirectory()
{
    wchar_t base[MAX_PATH]{};
    const DWORD length = GetEnvironmentVariableW(L"LOCALAPPDATA", base, MAX_PATH);
    std::filesystem::path directory = length > 0 && length < MAX_PATH
        ? std::filesystem::path(base) / L"Blackthorn"
        : std::filesystem::temp_directory_path() / L"Blackthorn";
    return directory / L"legacy-icons" / kCacheVersion;
}

// A path the game's char* file functions can open.
std::string AnsiPath(const std::filesystem::path& path)
{
    std::wstring wide = path.wstring();
    wchar_t short_path[MAX_PATH]{};
    const DWORD length = GetShortPathNameW(wide.c_str(), short_path, MAX_PATH);
    if (length > 0 && length < MAX_PATH) wide = short_path;
    BOOL lossy = FALSE;
    const int size = WideCharToMultiByte(CP_ACP, 0, wide.c_str(), -1, nullptr, 0, nullptr, &lossy);
    if (size <= 1 || lossy) return {};
    std::string narrow(static_cast<std::size_t>(size), '\0');
    WideCharToMultiByte(CP_ACP, 0, wide.c_str(), -1, narrow.data(), size, nullptr, nullptr);
    narrow.resize(static_cast<std::size_t>(size) - 1);
    return narrow;
}

// Writes the sheet's 24-bit BMP unless an identical one is there already.
bool WriteSheet(const std::vector<std::uint8_t>& source, const std::filesystem::path& file)
{
    std::vector<std::uint8_t> bmp;
    if (!ToRgbBmp(source.data(), source.size(), bmp)) return false;
    std::error_code error;
    if (std::filesystem::file_size(file, error) == bmp.size() && !error)
    {
        std::ifstream existing(file, std::ios::binary);
        std::vector<std::uint8_t> current(bmp.size());
        if (existing.read(reinterpret_cast<char*>(current.data()), static_cast<std::streamsize>(current.size())) &&
            current == bmp)
            return true;
    }
    const std::filesystem::path temporary = file.wstring() + L".tmp";
    {
        std::ofstream out(temporary, std::ios::binary | std::ios::trunc);
        if (!out.write(reinterpret_cast<const char*>(bmp.data()), static_cast<std::streamsize>(bmp.size()))) return false;
    }
    return MoveFileExW(temporary.c_str(), file.c_str(), MOVEFILE_REPLACE_EXISTING) != 0;
}

void Release(void* image)
{
    auto* counted = static_cast<std::uint8_t*>(image);
    auto& references = *reinterpret_cast<int*>(counted + 4);
    if (--references == 0)
    {
        using DeleteFn = void(__thiscall*)(void*, int);
        (*reinterpret_cast<DeleteFn*>(*reinterpret_cast<void**>(image)))(image, 1);
    }
}

// A refcounted game image of the file (we keep one reference), or null.
void* LoadImage(const std::string& path)
{
    void* memory = GameFunction<sym::GameAllocFn>(sym::GameAlloc)(0x10);
    if (memory == nullptr) return nullptr;
    void* image = GameFunction<sym::ImageConstructFn>(sym::ImageConstruct)(memory);
    auto& references = *reinterpret_cast<int*>(static_cast<std::uint8_t*>(image) + 4);
    references += 2;  // ours, and the one ImageLoadFile takes by value
    GameFunction<sym::ImageLoadFileFn>(sym::ImageLoadFile)(path.c_str(), image, 1);
    // The skin loader's test for a failed load: pixel data under 3x3.
    const auto pixels = *reinterpret_cast<std::uint8_t**>(static_cast<std::uint8_t*>(image) + 0xc);
    const std::uint32_t width = pixels != nullptr ? **reinterpret_cast<std::uint32_t**>(pixels + 0x38) : 0;
    const std::uint32_t height = pixels != nullptr ? **reinterpret_cast<std::uint32_t**>(pixels + 0x3c) : 0;
    if (width < 32 || height < 32)
    {
        Release(image);
        return nullptr;
    }
    return image;
}

// On the game thread, the first time an SI icon is drawn.
bool EnsureSheets()
{
    if (g_sheet_state != SheetState::NotLoaded) return g_sheet_state == SheetState::Ready;
    g_sheet_state = SheetState::Failed;
    const std::filesystem::path source_directory = SheetDirectory();
    const std::filesystem::path directory = CacheDirectory();
    std::error_code error;
    std::filesystem::create_directories(directory, error);
    int loaded = 0;
    std::wstring missing;
    std::wstring different;
    for (int sheet = 0; sheet < kSheetCount; ++sheet)
    {
        const char* sheet_name = kLegacySheets[sheet].name;
        const std::wstring name(sheet_name, sheet_name + std::strlen(sheet_name));
        std::vector<std::uint8_t> source;
        const SourceState state = ReadSourceSheet(source_directory / (name + L".bmp"), kLegacySheets[sheet].hash, source);
        if (state != SourceState::Ok)
        {
            (state == SourceState::Missing ? missing : different) += L" " + name;
            continue;
        }
        const std::filesystem::path file = directory / (name + L".bmp");
        if (!WriteSheet(source, file))
        {
            Log(L"could not write " + file.wstring() + L".");
            continue;
        }
        const std::string path = AnsiPath(file);
        void* image = path.empty() ? nullptr : LoadImage(path);
        if (image == nullptr)
        {
            Log(L"the game could not load " + file.wstring() + L".");
            continue;
        }
        g_sheets[sheet] = {image, sheet * 100, kLegacySheets[sheet].rows, 10, 32, 32, 0};
        ++loaded;
    }
    if (!missing.empty()) Log(L"missing from " + source_directory.wstring() + L" (update the client):" + missing + L".");
    if (!different.empty())
        Log(L"not the sheets this launcher expects in " + source_directory.wstring() + L" (client and launcher out of step):" +
            different + L".");
    Log(std::to_wstring(loaded) + L" of " + std::to_wstring(kSheetCount) + L" icon sheets loaded from " +
        source_directory.wstring() + L"; the rest keep modern icons.");
    if (loaded > 0) g_sheet_state = SheetState::Ready;
    return loaded > 0;
}

// ---- Hooks ----------------------------------------------------------------

void __stdcall IconComposeHook(void* sheets, void* image, int row)
{
    if (row >= 0 && row < kIconRows && g_legacy_icon[row] >= 0 && EnsureSheets())
    {
        const int cell = g_legacy_icon[row];
        Sheet& sheet = g_sheets[static_cast<std::size_t>(cell / 100)];
        if (sheet.image != nullptr)
        {
            // Takes over our reference to image, as IconCompose would.
            GameFunction<sym::IconSheetDrawCellFn>(sym::IconSheetDrawCell)(&sheet, image, cell);
            return;
        }
    }
    g_compose(sheets, image, row);
}

int __cdecl IconTableLoadHook()
{
    const int result = g_table_load();
    if (result != 0)
    {
        __try
        {
            MapRows();
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            g_legacy_icon.fill(-1);
        }
    }
    return result;
}
}  // namespace

bool Install(LogFunction log)
{
    g_log = log;
    g_legacy_icon.fill(-1);
    if (!game::IsExpectedBuild() || !HasBytes(sym::IconSheetDrawCell) || !HasBytes(sym::ImageConstruct) ||
        !HasBytes(sym::ImageLoadFile) || !HasBytes(sym::GameAlloc))
    {
        Log(L"unexpected game code; not installed.");
        return false;
    }
    static btmod::Patcher patcher("legacy-icons", log);
    patcher.Hook(sym::IconCompose, &IconComposeHook, &g_compose);
    patcher.Hook(sym::IconTableLoad, &IconTableLoadHook, &g_table_load);
    if (!patcher.Commit())
    {
        Log(L"could not patch the game.");
        return false;
    }
    Log(L"installed (Shrouded Isles spell and style icons).");
    return true;
}
}  // namespace btui::legacy_icons
