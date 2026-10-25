#pragma once

#include <cstdint>

namespace btui
{
template <typename Number> struct TooltipBounds
{
    Number left, top, right, bottom;
};

// The native control owns its actual visible rectangle. Render-batch vertex
// buffers include capacity for stale quads and are not tooltip measurements.
template <typename ReadWord>
inline bool ReadNativeTooltipBounds(std::uintptr_t control, ReadWord read,
    TooltipBounds<int>* bounds)
{
    std::uint32_t width{}, height{}, left{}, top{};
    if (control == 0 || !read(control + 0x0cU, &width) ||
        !read(control + 0x10U, &height) || !read(control + 0x28U, &left) ||
        !read(control + 0x2cU, &top) || width == 0 || height == 0 ||
        width > 32768 || height > 32768)
        return false;
    *bounds = {static_cast<int>(left), static_cast<int>(top),
        static_cast<int>(left) + static_cast<int>(width),
        static_cast<int>(top) + static_cast<int>(height)};
    return true;
}

// Use the final rendered size and cursor in the same coordinate space. Never
// carry a native inventory-panel offset through a second scaling transform.
template <typename Number>
inline TooltipBounds<Number> PlaceTooltipNearPointer(Number width, Number height,
    Number x, Number y, Number viewport_width, Number viewport_height, Number gap)
{
    const Number margin = 4;
    Number left = x - width - gap;
    Number top = y - gap;
    if (left < margin)
    {
        if (x + gap + width <= viewport_width - margin)
            left = x + gap;
        else
        {
            // Neither side fits: keep it close above or below the item.
            left = x - width / 2;
            top = y - height - gap;
            if (top < margin) top = y + gap;
        }
    }
    if (left + width > viewport_width - margin) left = viewport_width - width - margin;
    if (left < margin) left = margin;
    if (top + height > viewport_height - margin) top = viewport_height - height - margin;
    if (top < margin) top = margin;
    return {left, top, left + width, top + height};
}
} // namespace btui
