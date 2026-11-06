#include "btui/edge_hit_mask.h"

#include <cstdint>
#include <iostream>
#include <vector>

int main()
{
    bool passed = true;
    const auto check = [&](bool value, const char* message) {
        if (!value) { passed = false; std::cerr << message << '\n'; }
    };

    constexpr std::uint32_t width = 20;
    constexpr std::uint32_t height = 10;
    constexpr std::uint32_t stride = width * 4;
    std::vector<std::uint8_t> pixels(stride * height, 0);
    const auto set_alpha = [&](std::uint32_t x, std::uint32_t y, std::uint8_t a) {
        pixels[y * stride + x * 4 + 3] = a;
    };

    // Opaque text everywhere: on its own it must never take the mouse.
    for (std::uint32_t y = 0; y < height - 1; ++y)
        for (std::uint32_t x = 0; x < width - 1; ++x) set_alpha(x, y, 255);

    // One hit area: rows 2-3, columns 4-9.
    for (std::uint32_t y = 2; y <= 3; ++y) set_alpha(width - 1, y, 10);
    for (std::uint32_t x = 4; x <= 9; ++x) set_alpha(x, height - 1, 10);

    check(btui::EdgeHitMaskAllows(pixels.data(), stride, width, height, 5, 2),
        "a pixel inside the hit area must take the mouse");
    check(!btui::EdgeHitMaskAllows(pixels.data(), stride, width, height, 5, 5),
        "objective text outside the hit rows must pass through");
    check(!btui::EdgeHitMaskAllows(pixels.data(), stride, width, height, 12, 2),
        "a hit row outside the hit columns must pass through");
    check(!btui::EdgeHitMaskAllows(pixels.data(), stride, width, height, width, 2),
        "out-of-range coordinates must pass through");
    check(!btui::EdgeHitMaskAllows(nullptr, stride, width, height, 5, 2),
        "a missing frame must pass through");
    check(btui::UsesEdgeHitMask("questlog") && !btui::UsesEdgeHitMask("map"),
        "only the quest tracker opts in");

    if (passed) std::cout << "edge hit mask tests passed\n";
    return passed ? 0 : 1;
}
