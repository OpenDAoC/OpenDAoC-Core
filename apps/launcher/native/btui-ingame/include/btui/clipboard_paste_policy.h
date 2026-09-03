#pragma once

#include <cstdint>

namespace btui
{
constexpr std::uint32_t kClipboardPasteVirtualKey = 0x56U;

// Keep the decision to queue clipboard paste independent from Win32/Wine.
// Every condition is checked before the bridge wakes its paste worker.
constexpr bool ShouldQueueClipboardPaste(
    bool enabled,
    bool injected,
    std::uint32_t virtual_key,
    bool key_up,
    bool control_down,
    bool game_foreground,
    bool keyboard_capture,
    bool has_event)
{
    return enabled && !injected &&
        virtual_key == kClipboardPasteVirtualKey && !key_up && control_down &&
        game_foreground && !keyboard_capture && has_event;
}
} // namespace btui
