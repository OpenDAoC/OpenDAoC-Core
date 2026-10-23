#pragma once

namespace btui
{
inline float TooltipCursorAnchor(float anchor, float native_cursor, float real_cursor, float scale)
{
    return real_cursor + (anchor - native_cursor) * scale;
}

struct TooltipBounds
{
    float left, top, right, bottom;
};

// Called after the rendered tooltip has been scaled and clamped to the viewport.
inline TooltipBounds KeepTooltipOffPointer(TooltipBounds bounds, float x, float y,
    float viewport_width, float viewport_height, float gap)
{
    if (bounds.right <= x - gap || bounds.left >= x + gap ||
        bounds.bottom <= y - gap || bounds.top >= y + gap)
        return bounds;

    const float width = bounds.right - bounds.left;
    const float height = bounds.bottom - bounds.top;
    if (x - gap - width >= 0.0f)
    {
        bounds.right = x - gap;
        bounds.left = bounds.right - width;
    }
    else if (x + gap + width <= viewport_width)
    {
        bounds.left = x + gap;
        bounds.right = bounds.left + width;
    }
    else if (y - gap - height >= 0.0f)
    {
        bounds.bottom = y - gap;
        bounds.top = bounds.bottom - height;
    }
    else if (y + gap + height <= viewport_height)
    {
        bounds.top = y + gap;
        bounds.bottom = bounds.top + height;
    }
    return bounds;
}
} // namespace btui
