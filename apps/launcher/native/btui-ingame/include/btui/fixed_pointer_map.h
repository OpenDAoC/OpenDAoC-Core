#pragma once
#include <array>
#include <cstddef>
#include <cstdint>
#include <type_traits>

namespace btui {
// Fixed backing storage, no heap allocation or tombstone accumulation. Keys
// identify native objects; callers own their lifecycle/invalidation policy.
template<class Key, class Value, std::size_t Capacity>
class FixedPointerMap
{
    static_assert(std::is_pointer_v<Key> && Capacity > 0 && (Capacity & (Capacity - 1)) == 0);
    static constexpr std::size_t Buckets = Capacity * 2;
    struct Slot { Key key{}; Value value{}; };
    std::array<Slot, Capacity> slots_{};
    std::array<std::uint32_t, Buckets> index_{};
    std::array<std::uint32_t, Capacity> free_{};
    std::size_t used_{}, free_count_{}, size_{};
    static std::size_t Home(Key key)
    {
        auto hash = reinterpret_cast<std::uintptr_t>(key);
        hash ^= hash >> 16; hash *= 0x7feb352dU;
        hash ^= hash >> 15; hash *= 0x846ca68bU;
        hash ^= hash >> 16;
        return hash & (Buckets - 1);
    }
    std::size_t Bucket(Key key) const
    {
        auto bucket = Home(key);
        while (index_[bucket] && slots_[index_[bucket] - 1].key != key) bucket = (bucket + 1) & (Buckets - 1);
        return bucket;
    }
public:
    bool Full() const { return size_ == Capacity; }
    std::size_t Size() const { return size_; }
    Value* Find(Key key)
    {
        const auto id = index_[Bucket(key)];
        return id ? &slots_[id - 1].value : nullptr;
    }
    Value* GetOrInsert(Key key)
    {
        const auto bucket = Bucket(key);
        if (index_[bucket]) return &slots_[index_[bucket] - 1].value;
        if (Full()) return nullptr;
        const auto id = free_count_ ? free_[--free_count_] : static_cast<std::uint32_t>(used_++);
        slots_[id].key = key;
        slots_[id].value = {};
        index_[bucket] = id + 1;
        ++size_;
        return &slots_[id].value;
    }
    bool InsertOrAssign(Key key, const Value& value)
    {
        if (auto* result = GetOrInsert(key)) { *result = value; return true; }
        return false;
    }
    bool Erase(Key key)
    {
        auto hole = Bucket(key);
        const auto id = index_[hole];
        if (!id) return false;
        free_[free_count_++] = id - 1;
        --size_;
        // Backward-shift deletion keeps the probe chain intact after churn.
        for (auto next = (hole + 1) & (Buckets - 1); index_[next]; next = (next + 1) & (Buckets - 1))
        {
            const auto home = Home(slots_[index_[next] - 1].key);
            if (((hole - home) & (Buckets - 1)) < ((next - home) & (Buckets - 1)))
            { index_[hole] = index_[next]; hole = next; }
        }
        index_[hole] = 0;
        return true;
    }
    void Clear()
    {
        index_.fill(0);
        used_ = free_count_ = size_ = 0;
    }
};
}
