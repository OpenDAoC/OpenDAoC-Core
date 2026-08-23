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
} // namespace btui
