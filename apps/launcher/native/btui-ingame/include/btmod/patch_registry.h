// Portable bookkeeping for btmod patches: which byte ranges of the game are
// claimed, and by whom. The Windows side keeps one table per process in shared
// memory so separate feature DLLs see each other's claims.
#pragma once

#include <cstddef>
#include <cstdint>
#include <cstring>

namespace btmod
{
inline constexpr std::size_t kMaxPatchClaims = 256;
inline constexpr std::size_t kOwnerNameLength = 32;

struct PatchClaim
{
    std::uint32_t start{};
    std::uint32_t end{};  // exclusive
    char owner[kOwnerNameLength]{};
};

struct PatchClaimTable
{
    std::uint32_t version{};
    std::uint32_t count{};
    PatchClaim claims[kMaxPatchClaims]{};
};

inline bool Overlaps(std::uint32_t a_start, std::uint32_t a_end, std::uint32_t b_start,
    std::uint32_t b_end)
{
    return a_start < b_end && b_start < a_end;
}

// The claim [start, end) collides with, or nullptr.
inline const PatchClaim* FindCollision(const PatchClaimTable& table, std::uint32_t start,
    std::uint32_t end)
{
    for (std::uint32_t i = 0; i < table.count && i < kMaxPatchClaims; ++i)
    {
        if (Overlaps(start, end, table.claims[i].start, table.claims[i].end))
            return &table.claims[i];
    }
    return nullptr;
}

inline bool AddClaim(PatchClaimTable& table, std::uint32_t start, std::uint32_t end,
    const char* owner)
{
    if (end <= start || table.count >= kMaxPatchClaims ||
        FindCollision(table, start, end) != nullptr)
        return false;
    PatchClaim& claim = table.claims[table.count++];
    claim.start = start;
    claim.end = end;
    std::memset(claim.owner, 0, sizeof(claim.owner));
    std::strncpy(claim.owner, owner != nullptr ? owner : "", kOwnerNameLength - 1);
    return true;
}

// Removes every claim of exactly [start, end) owned by owner.
inline void RemoveClaim(PatchClaimTable& table, std::uint32_t start, std::uint32_t end,
    const char* owner)
{
    for (std::uint32_t i = 0; i < table.count && i < kMaxPatchClaims;)
    {
        const PatchClaim& claim = table.claims[i];
        if (claim.start == start && claim.end == end &&
            std::strncmp(claim.owner, owner, kOwnerNameLength) == 0)
        {
            table.claims[i] = table.claims[table.count - 1];
            --table.count;
            continue;
        }
        ++i;
    }
}
}  // namespace btmod
