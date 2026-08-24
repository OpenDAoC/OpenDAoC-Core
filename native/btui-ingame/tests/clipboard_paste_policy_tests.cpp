#include "btui/clipboard_paste_policy.h"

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
    const auto should_queue = [](bool enabled) {
        return btui::ShouldQueueClipboardPaste(
            enabled,
            false,
            btui::kClipboardPasteVirtualKey,
            false,
            true,
            true,
            false,
            true);
    };

    passed &= Check(should_queue(true),
        "Ctrl+V queues a paste when the feature is enabled");
    passed &= Check(!should_queue(false),
        "disabled Ctrl+V never queues a paste request");
    passed &= Check(!btui::ShouldQueueClipboardPaste(
        true, true, btui::kClipboardPasteVirtualKey, false, true, true, false,
        true),
        "injected V events do not recursively queue another paste");
    passed &= Check(!btui::ShouldQueueClipboardPaste(
        true, false, btui::kClipboardPasteVirtualKey, true, true, true, false,
        true),
        "Ctrl+V key-up does not queue a paste");
    passed &= Check(!btui::ShouldQueueClipboardPaste(
        true, false, btui::kClipboardPasteVirtualKey, false, true, true, true,
        true),
        "BTUI keyboard capture blocks native chat paste");
    return passed ? 0 : 1;
}
