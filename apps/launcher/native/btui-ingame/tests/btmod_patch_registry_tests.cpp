#include "btmod/patch_registry.h"

#include <cstring>
#include <iostream>
#include <memory>

int main()
{
    bool passed = true;
    const auto check = [&](bool value, const char* message) {
        if (!value) { passed = false; std::cerr << message << '\n'; }
    };

    auto table = std::make_unique<btmod::PatchClaimTable>();
    check(btmod::AddClaim(*table, 0x1000, 0x1005, "stats-panel"), "first claim is accepted");
    check(btmod::AddClaim(*table, 0x1005, 0x100a, "char-select"),
        "a claim touching the end of another is accepted");
    check(!btmod::AddClaim(*table, 0x1004, 0x1006, "char-select"),
        "an overlapping claim is refused");
    const btmod::PatchClaim* other = btmod::FindCollision(*table, 0x1002, 0x1003);
    check(other != nullptr && std::strcmp(other->owner, "stats-panel") == 0,
        "a collision names the owner");
    check(!btmod::AddClaim(*table, 0x2000, 0x2000, "empty"), "an empty range is refused");

    btmod::RemoveClaim(*table, 0x1000, 0x1005, "char-select");
    check(table->count == 2, "another owner cannot remove a claim");
    btmod::RemoveClaim(*table, 0x1000, 0x1005, "stats-panel");
    check(table->count == 1 && btmod::FindCollision(*table, 0x1000, 0x1005) == nullptr,
        "the owner removes its claim");

    check(btmod::AddClaim(*table, 0x3000, 0x3001,
              "an-owner-name-much-longer-than-thirty-one-characters"),
        "a long owner name is accepted");
    check(table->claims[table->count - 1].owner[btmod::kOwnerNameLength - 1] == '\0',
        "a long owner name is truncated and terminated");

    for (std::uint32_t i = table->count; i < btmod::kMaxPatchClaims; ++i)
        btmod::AddClaim(*table, 0x10000 + i * 8, 0x10000 + i * 8 + 5, "fill");
    check(table->count == btmod::kMaxPatchClaims, "the table fills up");
    check(!btmod::AddClaim(*table, 0x90000, 0x90005, "late"), "a full table refuses claims");

    if (passed) std::cout << "btmod patch registry tests passed\n";
    return passed ? 0 : 1;
}
