#pragma once

#include <cstdint>

namespace btui
{
constexpr std::uint32_t kKeyDownMessage = 0x0100U;
constexpr std::uint32_t kKeyUpMessage = 0x0101U;
constexpr std::uint32_t kSystemKeyDownMessage = 0x0104U;
constexpr std::uint32_t kSystemKeyUpMessage = 0x0105U;
constexpr std::uintptr_t kSnapshotVirtualKey = 0x2CU;

constexpr bool ShouldCaptureKeyboardMessage(
    bool keyboard_capture, std::uint32_t message, std::uintptr_t key)
{
    if (!keyboard_capture) return false;

    const bool key_message = message == kKeyDownMessage ||
        message == kKeyUpMessage || message == kSystemKeyDownMessage ||
        message == kSystemKeyUpMessage;
    return !key_message || key != kSnapshotVirtualKey;
}

// A NULL DirectInput event buffer is also used for DIGDD_PEEK count queries.
// Do not turn such a query into a destructive flush just because BTUI owns the
// keyboard; a later buffered read still needs to see key-up events.
constexpr bool ShouldDrainKeyboardData(
    bool keyboard_capture, bool has_output_buffer, bool peek)
{
    return !peek || (keyboard_capture && has_output_buffer);
}
} // namespace btui
