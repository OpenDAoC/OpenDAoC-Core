// Inventory sorting, stacking and search, as pure functions over a snapshot
// of the backpack. Portable and unit tested; the game side reads the snapshot
// from client memory and sends each planned move as a PlayerMoveItem request,
// one at a time, re-planning from the updated snapshot after every move.
#pragma once

#include <algorithm>
#include <cctype>
#include <optional>
#include <set>
#include <string>
#include <tuple>
#include <utility>
#include <vector>

namespace btmod::inventory
{
inline constexpr int kFirstBackpack = 40;
inline constexpr int kLastBackpack = 79;

struct Item
{
    int slot{};
    std::string name;
    int count{1};
    int object_type{};  // server eObjectType
    int level{};
    int quality{};
};

enum class SortMode
{
    Type,
    Name,
    Level,
    Quality,
    Slot,  // keep the current order: closes gaps only (tidy)
};

inline const char* ModeName(SortMode mode)
{
    switch (mode)
    {
    case SortMode::Type: return "type";
    case SortMode::Name: return "name";
    case SortMode::Level: return "level";
    case SortMode::Quality: return "quality";
    case SortMode::Slot: return "slot";
    }
    return "type";
}

inline std::optional<SortMode> ModeFromName(const std::string& text)
{
    std::string name;
    for (const char c : text) name += static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
    if (name.empty() || name == "type" || name == "t") return SortMode::Type;
    if (name == "name" || name == "n" || name == "abc") return SortMode::Name;
    if (name == "level" || name == "lvl" || name == "l") return SortMode::Level;
    if (name == "quality" || name == "qua" || name == "q") return SortMode::Quality;
    return std::nullopt;
}

enum class Category
{
    Weapon,
    Shield,
    Ranged,
    Armour,
    Jewellery,
    Consumable,
    Material,
    Other,
};

inline const char* CategoryName(Category category)
{
    switch (category)
    {
    case Category::Weapon: return "weapon";
    case Category::Shield: return "shield";
    case Category::Ranged: return "ranged";
    case Category::Armour: return "armour";
    case Category::Jewellery: return "jewellery";
    case Category::Consumable: return "consumable";
    case Category::Material: return "material";
    case Category::Other: return "other";
    }
    return "other";
}

inline std::string Lower(const std::string& text)
{
    std::string out = text;
    for (char& c : out) c = static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
    return out;
}

// Magical items (object type 41) are worn jewellery or used up; the client is
// not told which slot an item fits, so stacks and consumable names decide.
inline bool LooksConsumable(const Item& item)
{
    if (item.count > 1) return true;
    const std::string name = Lower(item.name);
    for (const char* word : {"potion", "elixir", "draught", "philter", "tonic", "salve", "scroll",
             "charge", "tincture", "poison", "remedy", "brew", "flask", "vial", "bread", "ration"})
        if (name.find(word) != std::string::npos) return true;
    return false;
}

inline Category CategoryOf(const Item& item)
{
    const int t = item.object_type;
    if (t == 5 || t == 9 || t == 10 || t == 15 || t == 16 || t == 18 || t == 43 || t == 44)
        return Category::Ranged;
    if (t >= 1 && t <= 28) return Category::Weapon;
    if (t == 42) return Category::Shield;
    if (t >= 31 && t <= 38) return Category::Armour;
    if (t == 45) return Category::Weapon;  // instruments sit with weapons
    if (t == 41) return LooksConsumable(item) ? Category::Consumable : Category::Jewellery;
    if (t == 46 || t == 47) return Category::Consumable;  // poisons, tinctures
    if (t == 48) return Category::Material;  // spellcraft gems
    return item.count > 1 ? Category::Material : Category::Other;
}

// Full ordering key: the mode first, then a stable tail so equal items sit
// together and the plan always terminates.
inline auto SortKey(const Item& item, SortMode mode)
{
    const int category = static_cast<int>(CategoryOf(item));
    const std::string name = Lower(item.name);
    int primary = 0;
    int secondary = 0;
    switch (mode)
    {
    case SortMode::Type: primary = category; secondary = item.object_type; break;
    case SortMode::Name: break;
    case SortMode::Level: primary = -item.level; secondary = category; break;
    case SortMode::Quality: primary = -item.quality; secondary = category; break;
    case SortMode::Slot: primary = item.slot; break;
    }
    return std::make_tuple(primary, secondary, name, -item.level, -item.count);
}

// True when two items are interchangeable for sorting.
inline bool SameItem(const Item& a, const Item& b)
{
    return a.name == b.name && a.count == b.count && a.object_type == b.object_type &&
        a.level == b.level && a.quality == b.quality;
}

struct Move
{
    int to{};
    int from{};
    int count{};
};

// Next move that brings the unlocked backpack slots closer to sorted order:
// sorted items fill the unlocked slots from the first, in slot order, and
// empty slots end up last. Nothing when sorted. Locked slots never move.
inline std::optional<Move> NextSortMove(const std::vector<Item>& items, SortMode mode,
    const std::set<int>& locked, int first = kFirstBackpack, int last = kLastBackpack)
{
    std::vector<int> slots;
    for (int slot = first; slot <= last; ++slot)
        if (locked.count(slot) == 0) slots.push_back(slot);
    std::vector<const Item*> by_slot(static_cast<std::size_t>(last - first + 1), nullptr);
    std::vector<const Item*> movable;
    for (const Item& item : items)
    {
        if (item.slot < first || item.slot > last) continue;
        by_slot[static_cast<std::size_t>(item.slot - first)] = &item;
        if (locked.count(item.slot) == 0) movable.push_back(&item);
    }
    std::stable_sort(movable.begin(), movable.end(), [mode](const Item* a, const Item* b) {
        return SortKey(*a, mode) < SortKey(*b, mode);
    });
    for (std::size_t k = 0; k < movable.size(); ++k)
    {
        const int target = slots[k];
        const Item* current = by_slot[static_cast<std::size_t>(target - first)];
        const Item& wanted = *movable[k];
        if (current != nullptr && SameItem(*current, wanted)) continue;
        // The wanted item (or an identical one) from a later unlocked slot.
        for (std::size_t j = k; j < slots.size(); ++j)
        {
            const Item* candidate = by_slot[static_cast<std::size_t>(slots[j] - first)];
            if (candidate != nullptr && slots[j] != target && SameItem(*candidate, wanted))
                return Move{target, slots[j], candidate->count};
        }
    }
    return std::nullopt;
}

// Next merge of two part stacks with the same name (the later onto the
// earlier). Pairs in `refused` (from, to) were tried and did not stack.
inline std::optional<Move> NextStackMove(const std::vector<Item>& items,
    const std::set<std::pair<int, int>>& refused, const std::set<int>& locked,
    int first = kFirstBackpack, int last = kLastBackpack)
{
    std::vector<const Item*> sorted;
    for (const Item& item : items)
        if (item.slot >= first && item.slot <= last && locked.count(item.slot) == 0) sorted.push_back(&item);
    std::sort(sorted.begin(), sorted.end(), [](const Item* a, const Item* b) { return a->slot < b->slot; });
    for (std::size_t i = 0; i < sorted.size(); ++i)
    {
        for (std::size_t j = i + 1; j < sorted.size(); ++j)
        {
            const Item& into = *sorted[i];
            const Item& from = *sorted[j];
            if (into.name != from.name || into.object_type != from.object_type) continue;
            if (refused.count({from.slot, into.slot}) != 0) continue;
            return Move{into.slot, from.slot, from.count};
        }
    }
    return std::nullopt;
}

// Search: every word must match the name, a category ("weapon", "armour"...)
// or a level/quality test ("lvl>40", "q>=99").
inline bool Matches(const Item& item, const std::string& query)
{
    const std::string name = Lower(item.name);
    const std::string category = CategoryName(CategoryOf(item));
    std::string word;
    const auto test = [&](const std::string& w) {
        if (w.empty()) return true;
        if (name.find(w) != std::string::npos) return true;
        if (category.rfind(w, 0) == 0 || (w == "armor" && category == "armour") ||
            (w == "jewelry" && category == "jewellery") || (w == "weapons" && category == "weapon"))
            return true;
        // lvl>40, l<=20, q>=99, quality=100
        std::size_t op = w.find_first_of("<>=");
        if (op == std::string::npos || op == 0) return false;
        const std::string field = w.substr(0, op);
        std::string comparison;
        std::size_t value_at = op;
        while (value_at < w.size() && (w[value_at] == '<' || w[value_at] == '>' || w[value_at] == '='))
            comparison += w[value_at++];
        if (value_at >= w.size()) return false;
        int value = 0;
        for (std::size_t i = value_at; i < w.size(); ++i)
        {
            if (!std::isdigit(static_cast<unsigned char>(w[i]))) return false;
            value = value * 10 + (w[i] - '0');
        }
        int actual = 0;
        if (field == "lvl" || field == "level" || field == "l") actual = item.level;
        else if (field == "q" || field == "qua" || field == "quality") actual = item.quality;
        else return false;
        if (comparison == ">") return actual > value;
        if (comparison == ">=") return actual >= value;
        if (comparison == "<") return actual < value;
        if (comparison == "<=") return actual <= value;
        if (comparison == "=" || comparison == "==") return actual == value;
        return false;
    };
    for (const char c : Lower(query) + " ")
    {
        if (c == ' ')
        {
            if (!test(word)) return false;
            word.clear();
        }
        else
        {
            word += c;
        }
    }
    return true;
}
}  // namespace btmod::inventory
