#include "btui/keyboard_capture_policy.h"

#include <iostream>

namespace
{
bool Check(bool condition, const char* message)
{
    if (!condition) std::cerr << "FAILED: " << message << '\n';
    return condition;
}
} // namespace

int main()
{
    bool passed = true;
    passed &= Check(!btui::ShouldCaptureKeyboardMessage(
        true, btui::kKeyDownMessage, btui::kSnapshotVirtualKey),
        "Print Screen key-down reaches DAoC while BTUI captures typing");
    passed &= Check(!btui::ShouldCaptureKeyboardMessage(
        true, btui::kKeyUpMessage, btui::kSnapshotVirtualKey),
        "Print Screen key-up reaches DefWindowProc for the Windows screenshot action");
    passed &= Check(btui::ShouldCaptureKeyboardMessage(
        true, btui::kKeyDownMessage, 'A'),
        "ordinary keys remain captured by BTUI");
    passed &= Check(btui::ShouldCaptureKeyboardMessage(true, 0x0102U, ','),
        "a comma character is not confused with VK_SNAPSHOT");
    passed &= Check(!btui::ShouldCaptureKeyboardMessage(
        false, btui::kKeyDownMessage, 'A'),
        "keys are not captured when BTUI does not own the keyboard");
    return passed ? 0 : 1;
}
