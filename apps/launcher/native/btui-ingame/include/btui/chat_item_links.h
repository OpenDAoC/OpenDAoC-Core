#pragma once
#include <cstddef>
#include <cstdint>
#include <string_view>
#include <string>
#include <array>
#include <algorithm>

namespace btui {
class ChatLinkValidationCache
{
    struct Entry { std::array<char, 25> name{}; std::uint32_t id{}; std::uint64_t retry{}, seen{}; bool valid{}; };
    std::array<Entry, 256> entries_{};
    std::uint32_t sequence_{};
    std::uint64_t revision_{};
public:
    void Reset() { for (auto& entry : entries_) entry = {}; ++revision_; }
    std::uint64_t Revision() const { return revision_; }
    template<class Send>
    bool Check(std::string_view name, std::uint64_t now, Send&& send)
    {
        if (name.empty() || name.size() >= 25) return false;
        Entry* found = nullptr;
        for (auto& entry : entries_) if (std::string_view(entry.name.data()) == name) { found = &entry; break; }
        if (!found)
        {
            found = &*std::min_element(entries_.begin(), entries_.end(),
                [](const Entry& a, const Entry& b) { return a.seen < b.seen; });
            *found = {};
            std::copy(name.begin(), name.end(), found->name.begin());
        }
        found->seen = now;
        if (!found->valid && now >= found->retry)
        {
            found->id = ++sequence_;
            if (send(found->id)) found->retry = now + 2000;
            else found->retry = now + 100;
        }
        return found->valid;
    }
    void Resolve(std::string_view name, std::uint32_t id, bool valid, std::uint64_t now)
    {
        for (auto& entry : entries_)
            if (std::string_view(entry.name.data()) == name && entry.id == id)
            {
                entry.valid = valid;
                entry.retry = now + 60000;
                ++revision_;
                return;
            }
    }
};

struct ChatItemRange { std::size_t begin{}, end{}; std::wstring_view name; };

inline bool IsChatLinkToken(std::wstring_view token)
{
    if (token.size() != 24) return false;
    for (wchar_t c : token) if (!((c >= L'0' && c <= L'9') || (c >= L'a' && c <= L'f'))) return false;
    return true;
}

struct DecodedChatLink
{
    std::size_t begin{}, end{};
    std::array<char, 25> token{};
};
struct DecodedChatMessage
{
    std::array<char, 1024> text{};
    std::size_t length{}, count{};
    std::array<DecodedChatLink, 8> links{};
};

// Decode before native line wrapping. Identity stays attached to each native
// history record, never to its label or another message with the same words.
inline bool DecodeChatMessage(std::string_view source, DecodedChatMessage& result)
{
    result = {};
    if (source.size() >= result.text.size()) return false;
    for (std::size_t i = 0; i < source.size();)
    {
        if (source[i] == '[')
        {
            const auto close = source.find(']', i + 1);
            if (close != std::string_view::npos)
            {
                const auto body = source.substr(i + 1, close - i - 1);
                const auto pipe = body.rfind('|');
                bool valid = pipe != std::string_view::npos && pipe > 0 && body.size() - pipe - 1 == 24 &&
                    body.find('[') == std::string_view::npos && body.size() <= 160;
                if (valid)
                    for (char c : body.substr(pipe + 1))
                        if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) valid = false;
                if (valid)
                {
                    if (result.count == result.links.size()) return false;
                    auto& link = result.links[result.count++];
                    link.begin = result.length;
                    result.text[result.length++] = '[';
                    std::copy_n(body.data(), pipe, result.text.data() + result.length);
                    result.length += pipe;
                    result.text[result.length++] = ']';
                    link.end = result.length;
                    std::copy_n(body.data() + pipe + 1, 24, link.token.data());
                    i = close + 1;
                    continue;
                }
            }
        }
        result.text[result.length++] = source[i++];
    }
    return result.count != 0;
}

// Native control IDs are one-based for equipment. The server inventory uses
// protocol slots 10..13 (weapons), 21..29 and 32..37 (worn items).
inline int NativeInventoryHitServerSlot(int control_slot)
{
    if (control_slot >= 1 && control_slot <= 4) return control_slot + 9;
    if ((control_slot >= 11 && control_slot <= 19) ||
        (control_slot >= 22 && control_slot <= 27)) return control_slot + 10;
    if (control_slot >= 40 && control_slot <= 79) return control_slot;
    return -1;
}

inline int NativeInventoryDragServerSlot(int cursor_slot)
{
    if (cursor_slot >= 0 && cursor_slot <= 3) return cursor_slot + 10;
    if ((cursor_slot >= 10 && cursor_slot <= 18) ||
        (cursor_slot >= 21 && cursor_slot <= 26)) return cursor_slot + 11;
    if (cursor_slot >= 40 && cursor_slot <= 79) return cursor_slot;
    return -1;
}

inline std::size_t NativeInventoryNameOffset(int slot)
{
    if (slot >= 40 && slot <= 79) return 0x4e4c0 + (slot - 40) * 0xfc;
    if (slot >= 1 && slot <= 4) return 0x4cc24 + (slot - 1) * 0xfc;
    if (slot >= 11 && slot <= 28) return 0x4d308 + (slot - 11) * 0xfc;
    return 0;
}

inline std::wstring MakeChatItemLink(std::wstring_view name)
{
    if (name.empty() || name.size() > 160) return {};
    for (wchar_t c : name) if (c < L' ' || c == L'[' || c == L']') return {};
    return L"[" + std::wstring(name) + L"]";
}

// The drag cursor uses zero-based equipment indices, unlike inventory hit records.
inline std::size_t NativeDraggedInventoryNameOffset(int slot)
{
    if ((slot >= 0 && slot <= 3) || (slot >= 10 && slot <= 27))
        return NativeInventoryNameOffset(slot + 1);
    if (slot >= 40 && slot <= 79) return NativeInventoryNameOffset(slot);
    return 0;
}

// Advance includes the spacing between glyphs; bitmap width does not.
template<class Advance>
bool BuildChatGlyphPositions(std::wstring_view text, int left, int* positions, Advance&& advance)
{
    positions[0] = left;
    for (std::size_t i = 0; i < text.size(); ++i)
    {
        const int width = advance(text[i]);
        if (width < 0 || width > 256) return false;
        positions[i + 1] = positions[i] + width;
    }
    return true;
}

// EndScene can run more often than chat draws. Keep a confirmed hit between
// passes, but expire it if the control stops drawing (hidden tab/window).
struct ChatHoverLifetime
{
    std::uint64_t confirmed{};
    bool active{};
    void Confirm(std::uint64_t now) { confirmed = now; active = true; }
    bool Keep(std::uint64_t now, bool pointerInside, bool unobstructed)
    {
        active = active && pointerInside && unobstructed && now - confirmed < 250;
        return active;
    }
};

// Names are literal text, never commands or markup. An incomplete/nested link
// cannot consume the rest of a chat row or match a different player's message.
template<class Visitor>
void VisitChatItemRanges(std::wstring_view text, Visitor&& visitor)
{
    std::size_t begin = std::wstring_view::npos;
    for (std::size_t i = 0; i < text.size(); ++i)
    {
        if (text[i] == L'[') begin = i;
        else if (text[i] == L']' && begin != std::wstring_view::npos)
        {
            const auto size = i - begin - 1;
            if (size > 0 && size <= 160)
            {
                const auto body = text.substr(begin + 1, size);
                const auto separator = body.rfind(L'|');
                if (separator != std::wstring_view::npos && separator > 0 &&
                    IsChatLinkToken(body.substr(separator + 1)))
                    visitor(ChatItemRange{begin, i + 1, body.substr(separator + 1)});
            }
            begin = std::wstring_view::npos;
        }
    }
}
}
