#pragma once

namespace bttip {

struct Item {
    int slot, model, level, value1, value2, hand, packedType;
    int condition, durability, quality, bonus, bonusLevel;
    char name[65];
};

} // namespace bttip
