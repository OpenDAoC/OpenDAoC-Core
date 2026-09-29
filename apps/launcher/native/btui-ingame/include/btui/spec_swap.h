#pragma once
#include <string>
#include <string_view>

namespace btui
{
inline unsigned char DecodeSpecCharacterByte(unsigned char value, std::size_t index)
{
    return index % 2 == 0 ? value :
        static_cast<unsigned char>((value >> 4) | (value << 4));
}

inline bool ParseSpecProfile(std::string_view value, std::string& character, std::string& id)
{
    const auto split = value.find('|');
    if (split == std::string_view::npos || split == 0 || split > 30 ||
        value.size() != split + 33) return false;
    for (const char c : value.substr(0, split))
        if (!((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'))) return false;
    for (const char c : value.substr(split + 1))
        if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
    character = value.substr(0, split);
    id = value.substr(split + 1);
    return true;
}

class SpecSwapBarrier
{
public:
    void Arm(const std::string& value) { id_ = value; ready_ = false; }
    bool Matches(std::string_view value) const { return !id_.empty() && id_ == value; }
    bool Ready(std::string_view value) const { return ready_ && Matches(value); }
    bool Observe(std::string_view message)
    {
        constexpr std::string_view prefix = "[BT-SPEC-READY:";
        if (message.size() != prefix.size() + 33 || message.substr(0, prefix.size()) != prefix ||
            message.back() != ']') return false;
        if (!Matches(message.substr(prefix.size(), 32))) return false;
        ready_ = true;
        return true;
    }
private:
    std::string id_;
    bool ready_{};
};
}
