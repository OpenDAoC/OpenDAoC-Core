#pragma once

#include <cstdint>
#include <limits>

namespace btui {
struct ChatPixelRect { int left{}, top{}, right{}, bottom{}; };

// Native chat controls and glyph advances use logical UI pixels. The mouse
// and the CEF overlay use backbuffer pixels, including at non-default UI scale.
struct ChatCoordinateMap
{
    int ui_width{}, ui_height{}, display_width{}, display_height{};

    bool Valid() const
    {
        return ui_width > 0 && ui_height > 0 && display_width > 0 && display_height > 0 &&
            ui_width <= 65536 && ui_height <= 65536 && display_width <= 65536 && display_height <= 65536;
    }

    static int Edge(int value, int source, int destination, bool upper)
    {
        const auto product = static_cast<std::int64_t>(value) * destination;
        auto result = product / source;
        const auto remainder = product % source;
        if (upper && remainder > 0) ++result;
        if (!upper && remainder < 0) --result;
        if (result < std::numeric_limits<int>::min()) return std::numeric_limits<int>::min();
        if (result > std::numeric_limits<int>::max()) return std::numeric_limits<int>::max();
        return static_cast<int>(result);
    }

    ChatPixelRect ToDisplay(ChatPixelRect rect) const
    {
        if (!Valid()) return {};
        // Round outward so fractional scaling does not lose edge pixels.
        return {Edge(rect.left, ui_width, display_width, false),
            Edge(rect.top, ui_height, display_height, false),
            Edge(rect.right, ui_width, display_width, true),
            Edge(rect.bottom, ui_height, display_height, true)};
    }
};
} // namespace btui
