#include "btmod/quickchat_config.h"

#include <iostream>

int main()
{
    using namespace btmod::quickchat;
    bool passed = true;
    const auto check = [&](bool value, const char* message) {
        if (!value) { passed = false; std::cerr << message << '\n'; }
    };

    const Config defaults = Parse(kDefaultFile);
    check(defaults.warnings.empty(), "the default file parses without warnings");
    check(defaults.key == kGraveKey, "the default key is the key left of 1");
    check(KeyFromName("oem3") == kGraveKey, "oem3 (older default files) means the same key");
    check(defaults.pages.size() == 3, "the default file has three pages");
    for (const Page& page : defaults.pages)
        check(page.slots.size() == 8, "each default page fills the wheel");
    check(defaults.pages[0].slots[0].label == "Incoming!" &&
            defaults.pages[0].slots[0].line == "/g Incoming!",
        "label and line are split at the first '='");

    const Config custom = Parse(
        "key = mouse4   # side button\n"
        "Loose = /s before any page\n"
        "[Empty]\n"
        "[ RvR ]\n"
        "Inc = /g Inc = lots\n"
        "broken line\n"
        " = /g no label\n"
        "A very long label that keeps going = /g x\n");
    check(custom.key == 0x05 && custom.key_name == "mouse4", "named mouse keys and trailing comments");
    check(custom.pages.size() == 2, "empty pages are dropped");
    check(custom.pages[0].name == "Quick chat", "slots before any page get one");
    check(custom.pages[1].name == "RvR", "page names are trimmed");
    check(custom.pages[1].slots[0].line == "/g Inc = lots", "a line may contain '='");
    check(custom.pages[1].slots.size() == 2, "bad lines are skipped");
    check(custom.pages[1].slots[1].label.size() == kMaxLabel, "long labels are cut");
    check(custom.warnings.size() == 2, "bad lines are reported");

    std::string nine = "[Nine]\n";
    for (int i = 0; i < 9; ++i) nine += "S" + std::to_string(i) + " = /s " + std::to_string(i) + "\n";
    const Config full = Parse(nine);
    check(full.pages[0].slots.size() == kMaxSlots && full.warnings.size() == 1, "a page holds at most 8 slots");

    check(KeyFromName("F5") == 0x74 && KeyFromName("v") == 'V' && KeyFromName("nope") == 0,
        "key names");
    check(Parse("key = nope\n[P]\nA = /s a\n").key == kGraveKey, "an unknown key keeps the default");
    check(Parse("key = off\n[P]\nA = /s a\n").key == kKeyOff && KeyFromName("None") == kKeyOff,
        "key = off (or none) turns the wheel off");
    check(!defaults.enabled, "the default file leaves the wheel off");
    check(!Parse("key = oem3\n[P]\nA = /s a\n").enabled, "older files without enabled = on stay off");
    check(Parse("enabled = on  # yes\nkey = grave\n[P]\nA = /s a\n").enabled, "enabled = on turns the wheel on");

    // Slots: 0 at the top, clockwise; screen y grows downward.
    check(SlotAt(0, -100, 8, 30) == 0, "straight up is slot 0");
    check(SlotAt(100, 0, 8, 30) == 2, "right is slot 2 of 8");
    check(SlotAt(0, 100, 8, 30) == 4, "down is slot 4 of 8");
    check(SlotAt(-100, 0, 8, 30) == 6, "left is slot 6 of 8");
    check(SlotAt(-70, -72, 8, 30) == 7, "up-left is slot 7 of 8");
    check(SlotAt(10, 10, 8, 30) == -1, "the dead zone cancels");
    check(SlotAt(100, 0, 3, 30) == 1 && SlotAt(-100, 0, 3, 30) == 2, "three slots split the circle");

    if (passed) std::cout << "btmod quick-chat config tests passed\n";
    return passed ? 0 : 1;
}
