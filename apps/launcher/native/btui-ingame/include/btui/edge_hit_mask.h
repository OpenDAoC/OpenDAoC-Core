#pragma once

#include <cstddef>
#include <cstdint>
#include <string_view>

namespace btui
{
/**
 * Hit testing for a window that wants most of what it draws to be
 * click-through, like the /questsview tracker: its objective text lies over the
 * game world and must not swallow a click meant for a mob behind it, while the
 * quest names in between it have to stay clickable.
 *
 * The shared-surface ABI has no room left for a list of rectangles, so the page
 * describes its hit areas in the frame itself. It marks the rows its hit areas
 * cover in the frame's last column, and their columns in the frame's last row,
 * with pixels faint enough (alpha 10 of 255) not to be seen over the game. A
 * pixel takes the mouse only when both its row and its column are marked.
 *
 * That is the cross product of the marked rows and columns rather than the
 * exact rectangles, so a short quest name also claims the space to the right of
 * it up to the widest hit area - a few pixels of its own row, never a row of
 * objective text.
 */
constexpr std::uint8_t kEdgeHitMaskMinAlpha = 8;

inline bool UsesEdgeHitMask(std::string_view window_key)
{
    return window_key == "questlog";
}

inline bool EdgeHitMaskAllows(
    const std::uint8_t* pixels,
    std::uint32_t stride,
    std::uint32_t width,
    std::uint32_t height,
    std::uint32_t x,
    std::uint32_t y)
{
    if (pixels == nullptr || width == 0 || height == 0 || x >= width || y >= height)
    {
        return false;
    }
    const auto alpha_at = [&](std::uint32_t px, std::uint32_t py) {
        return pixels[static_cast<std::size_t>(py) * stride +
            static_cast<std::size_t>(px) * 4U + 3U];
    };
    return alpha_at(width - 1U, y) >= kEdgeHitMaskMinAlpha &&
        alpha_at(x, height - 1U) >= kEdgeHitMaskMinAlpha;
}
} // namespace btui
