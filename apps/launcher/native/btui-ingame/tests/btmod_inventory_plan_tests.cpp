#include "btmod/inventory_plan.h"

#include <iostream>
#include <map>

using namespace btmod::inventory;

namespace
{
// The server's rules for a move inside the backpack: same-name stackables
// merge, anything else swaps.
void Apply(std::map<int, Item>& bag, const Move& move, const std::set<std::string>& stackable)
{
    auto from = bag.find(move.from);
    if (from == bag.end()) return;
    auto to = bag.find(move.to);
    if (to != bag.end() && to->second.name == from->second.name && stackable.count(from->second.name))
    {
        to->second.count += from->second.count;
        bag.erase(from);
        return;
    }
    Item moving = from->second;
    bag.erase(from);
    if (to != bag.end())
    {
        Item other = to->second;
        other.slot = move.from;
        bag[move.from] = other;
        bag.erase(move.to);
    }
    moving.slot = move.to;
    bag[move.to] = moving;
}

std::vector<Item> Snapshot(const std::map<int, Item>& bag)
{
    std::vector<Item> items;
    for (const auto& [slot, item] : bag) items.push_back(item);
    return items;
}

Item Make(int slot, const char* name, int object_type, int level, int quality = 100, int count = 1)
{
    Item item;
    item.slot = slot;
    item.name = name;
    item.object_type = object_type;
    item.level = level;
    item.quality = quality;
    item.count = count;
    return item;
}
}  // namespace

int main()
{
    bool passed = true;
    const auto check = [&](bool value, const char* message) {
        if (!value) { passed = false; std::cerr << message << '\n'; }
    };

    std::map<int, Item> bag;
    for (const Item& item : {
             Make(40, "Speedy Plate Breastplate", 36, 50), Make(43, "Healing Potion", 41, 30, 100, 3),
             Make(44, "Bodybender Sword", 3, 50), Make(47, "Silver Ring", 41, 45, 99),
             Make(50, "Thrustbender Crossbow", 10, 49), Make(52, "Healing Potion", 41, 30, 100, 2),
             Make(55, "Bodybender Sword", 3, 50), Make(60, "Heatbender Large Shield", 42, 50),
             Make(61, "Arcane Rune", 0, 1, 100, 5), Make(70, "Decimator Pike", 7, 48, 94)})
        bag[item.slot] = item;
    const std::set<std::string> stackable = {"Healing Potion", "Arcane Rune"};

    // Stacking first: the two potion stacks merge; nothing else does.
    std::set<std::pair<int, int>> refused;
    int stack_moves = 0;
    while (auto move = NextStackMove(Snapshot(bag), refused, {}))
    {
        const std::size_t before = bag.size();
        Apply(bag, *move, stackable);
        if (bag.size() == before) refused.insert({move->from, move->to});
        if (++stack_moves > 20) break;
    }
    check(bag.count(52) == 0 && bag[43].count == 5, "part stacks of the same name merge");
    check(refused.size() == 1, "two identical swords are tried once and remembered as not stacking");

    // Sorting by type, with slot 41 locked (empty) and slot 70 locked (pike stays).
    const std::set<int> locked = {41, 70};
    int moves = 0;
    while (auto move = NextSortMove(Snapshot(bag), SortMode::Type, locked))
    {
        check(locked.count(move->to) == 0 && locked.count(move->from) == 0, "locked slots never move");
        Apply(bag, *move, stackable);
        if (++moves > 40) break;
    }
    check(moves <= 9, "sorting finishes in at most one move per item");
    check(bag[70].name == "Decimator Pike", "a locked item stays put");
    check(bag.count(41) == 0, "a locked empty slot stays empty");
    check(bag[40].name == "Bodybender Sword" && bag[42].name == "Bodybender Sword",
        "weapons first, skipping the locked slot");
    check(bag[43].name == "Heatbender Large Shield" && bag[44].name == "Thrustbender Crossbow" &&
            bag[45].name == "Speedy Plate Breastplate" && bag[46].name == "Silver Ring" &&
            bag[47].name == "Healing Potion" && bag[48].name == "Arcane Rune",
        "then shields, ranged, armour, jewellery, consumables, materials");
    std::vector<std::string> order;
    for (const auto& [slot, item] : bag) order.push_back(item.name);
    check(order.size() == 9, "nothing lost");
    check(!NextSortMove(Snapshot(bag), SortMode::Type, locked), "a sorted bag needs no moves");

    // Categories and search.
    check(CategoryOf(Make(0, "Silver Ring", 41, 45)) == Category::Jewellery, "rings are jewellery");
    check(CategoryOf(Make(0, "Healing Potion", 41, 30, 100, 3)) == Category::Consumable, "potions are consumables");
    check(CategoryOf(Make(0, "Decimator Pike", 7, 48)) == Category::Weapon, "polearms are weapons");
    check(CategoryOf(Make(0, "Thrustbender Crossbow", 10, 49)) == Category::Ranged, "crossbows are ranged");
    const Item sword = Make(0, "Bodybender Sword", 3, 50, 99);
    check(Matches(sword, "body"), "name substring");
    check(Matches(sword, "WEAPON body"), "category plus name, any case");
    check(!Matches(sword, "armour"), "wrong category");
    check(Matches(sword, "lvl>=50 q>98") && !Matches(sword, "lvl<50"), "level and quality tests");
    check(Matches(sword, ""), "an empty query matches everything");

    // Sort by name gives alphabetical order.
    std::map<int, Item> abc;
    abc[40] = Make(40, "Zweihander", 6, 1);
    abc[41] = Make(41, "axe", 13, 1);
    abc[45] = Make(45, "Mace", 2, 1);
    while (auto move = NextSortMove(Snapshot(abc), SortMode::Name, {})) Apply(abc, *move, {});
    check(abc[40].name == "axe" && abc[41].name == "Mace" && abc[42].name == "Zweihander" && abc.size() == 3,
        "name sort is case-insensitive and packs from the first slot");

    // Tidy closes gaps and keeps the order.
    std::map<int, Item> gaps;
    gaps[42] = Make(42, "Zweihander", 6, 1);
    gaps[50] = Make(50, "axe", 13, 1);
    gaps[79] = Make(79, "Mace", 2, 1);
    int tidy_moves = 0;
    while (auto move = NextSortMove(Snapshot(gaps), SortMode::Slot, {}))
    {
        check(gaps.count(move->to) == 0, "tidying only moves into empty slots");
        Apply(gaps, *move, {});
        ++tidy_moves;
    }
    check(tidy_moves == 3 && gaps[40].name == "Zweihander" && gaps[41].name == "axe" && gaps[42].name == "Mace",
        "tidy packs the bag in its existing order");

    if (passed) std::cout << "btmod inventory plan tests passed\n";
    return passed ? 0 : 1;
}
