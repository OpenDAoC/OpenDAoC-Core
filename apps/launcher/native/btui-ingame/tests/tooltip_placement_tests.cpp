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
        // The native tooltip ends 32 pixels left of the remapped equipment
        // cursor. Scaling must preserve that gap around the real cursor.
        const float native_cursor = 500.0f, real_cursor = 950.0f;
        const float left = btui::TooltipCursorAnchor(248.0f, native_cursor, real_cursor, scale);
        const float right = left + 220.0f * scale;
        check(right == real_cursor - 32.0f * scale, "cursor-relative scaling lost the item gap");
        // Reproduce the old left-edge anchor: the enlarged right edge covered
        // the equipped icon. Also exercise left/right/bottom screen clamping.
        for (float cursor_x : {100.0f, 950.0f, 1800.0f})
        {
            const float gap = 32.0f * scale;
            const btui::TooltipBounds covered{cursor_x - 100.0f, 200.0f,
                cursor_x - 100.0f + 220.0f * scale, 200.0f + 260.0f * scale};
            const auto result = btui::KeepTooltipOffPointer(covered, cursor_x, 500.0f,
                1920.0f, 1080.0f, gap);
            check(result.right <= cursor_x - gap || result.left >= cursor_x + gap ||
                result.bottom <= 500.0f - gap || result.top >= 500.0f + gap,
                "scaled tooltip covers the equipped icon");
            check(result.left >= 0.0f && result.right <= 1920.0f &&
                result.top >= 0.0f && result.bottom <= 1080.0f,
                "corrected tooltip leaves the viewport");
        }
    }
    const btui::TooltipBounds clear{10.0f, 10.0f, 150.0f, 200.0f};
    const auto unchanged = btui::KeepTooltipOffPointer(clear, 600.0f, 400.0f, 1024.0f, 768.0f, 32.0f);
    check(unchanged.left == clear.left && unchanged.top == clear.top,
        "an already clear backpack tooltip moved");
    const auto above = btui::KeepTooltipOffPointer({100, 300, 400, 600}, 200, 500, 500, 768, 32);
    check(above.bottom <= 468.0f, "narrow viewport did not use space above the icon");
    return passed ? 0 : 1;
}
