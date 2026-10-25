#include "btui/tooltip_placement.h"

#include <iostream>

int main()
{
    bool passed = true;
    const auto check = [&](bool value, const char* message) {
        if (!value) { passed = false; std::cerr << message << '\n'; }
    };
    for (float scale : {1.0f, 1.5f, 2.0f, 3.0f})
    {
        for (float cursor_x : {100.0f, 950.0f, 1800.0f})
        {
            const auto result = btui::PlaceTooltipNearPointer(220.0f * scale,
                260.0f * scale, cursor_x, 500.0f, 1920.0f, 1080.0f, 12.0f);
            check(result.right == cursor_x - 12.0f || result.left == cursor_x + 12.0f,
                "scaled tooltip must stay exactly 12 pixels beside the item");
            check(result.left >= 4.0f && result.right <= 1916.0f &&
                result.top >= 4.0f && result.bottom <= 1076.0f,
                "tooltip leaves the viewport");
            check(result.top <= 500.0f && result.bottom >= 500.0f,
                "tooltip is unnecessarily far above or below the item");
        }
    }
    // Regression: a bottom backpack row used to put its tooltip at the top left.
    const auto bottom = btui::PlaceTooltipNearPointer(270, 470, 1450, 1050, 2055, 1386, 12);
    check(bottom.right == 1438 && bottom.bottom == 1382 && bottom.top == 912,
        "bottom-row tooltip did not stay beside the hovered item");
    const auto above = btui::PlaceTooltipNearPointer(300, 300, 200, 500, 500, 768, 12);
    check(above.bottom == 488, "narrow viewport did not place tooltip close above item");
    const auto below = btui::PlaceTooltipNearPointer(300, 300, 200, 20, 500, 768, 12);
    check(below.top == 32, "top-edge tooltip did not use nearby space below item");
    // Captured Etheric Ring: the visible control was 124x202, but a render
    // batch retained a 272x396 extent. Read only the authoritative control.
    btui::TooltipBounds<int> native{};
    unsigned reads = 0;
    const auto read = [&](std::uintptr_t address, std::uint32_t* value) {
        ++reads;
        switch (address - 0x1000U)
        {
        case 0x0cU: *value = 124; return true;
        case 0x10U: *value = 202; return true;
        case 0x28U: *value = 2617; return true;
        case 0x2cU: *value = 438; return true;
        default: return false;
        }
    };
    check(btui::ReadNativeTooltipBounds(0x1000U, read, &native) && reads == 4,
        "tooltip measurement did not use its native control fields");
    check(native.right - native.left == 124 && native.bottom - native.top == 202,
        "stale render-batch capacity inflated the tooltip size");
    const auto ring = btui::PlaceTooltipNearPointer(
        static_cast<float>(native.right - native.left) * 2.214f,
        static_cast<float>(native.bottom - native.top) * 2.214f,
        2779.0f, 639.0f, 3440.0f, 1440.0f, 12.0f);
    check(ring.right == 2767.0f, "captured scaled ring tooltip is not close to cursor");
    check(!btui::ReadNativeTooltipBounds(0U, read, &native),
        "missing native tooltip control was accepted");
    check(!btui::ReadNativeTooltipBounds(0x2000U, read, &native),
        "unreadable native tooltip control was accepted");
    return passed ? 0 : 1;
}
