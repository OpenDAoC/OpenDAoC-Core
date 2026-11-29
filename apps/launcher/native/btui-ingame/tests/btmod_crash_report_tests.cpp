#include "btmod/crash_report_format.h"

#include <cstring>
#include <iostream>

namespace
{
// The 8 bytes ending at a return address: `tail` are its last bytes.
bool Returns(std::initializer_list<std::uint8_t> tail)
{
    std::uint8_t before[8]{0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90};
    std::size_t i = 8 - tail.size();
    for (const std::uint8_t byte : tail) before[i++] = byte;
    return btmod::crash::LooksLikeReturnAddress(before);
}
}  // namespace

int main()
{
    using namespace btmod::crash;
    bool passed = true;
    const auto check = [&](bool value, const char* message) {
        if (!value) { passed = false; std::cerr << message << '\n'; }
    };

    check(std::strcmp(ExceptionName(0xC0000005U), "ACCESS_VIOLATION") == 0, "access violation is named");
    check(std::strcmp(ExceptionName(0x12345678U), "unknown") == 0, "unknown codes say so");
    check(IsFatalFirstChance(0xC0000374U) && IsFatalFirstChance(0xC00000FDU), "heap corruption and stack overflow report early");
    check(!IsFatalFirstChance(0xC0000005U), "access violations wait for the unhandled filter (games catch some)");

    check(Returns({0xE8, 0x10, 0x20, 0x30, 0x40}), "call rel32");
    check(Returns({0xFF, 0xD0}), "call eax");
    check(Returns({0xFF, 0x10}), "call [eax]");
    check(Returns({0xFF, 0x50, 0x08}), "call [eax+8]");
    check(Returns({0xFF, 0x54, 0x24, 0x04}), "call [esp+4]");
    check(Returns({0xFF, 0x90, 0x00, 0x01, 0x00, 0x00}), "call [eax+0x100]");
    check(Returns({0xFF, 0x15, 0x00, 0x10, 0x40, 0x00}), "call [imm32]");
    check(!Returns({0x90, 0x90}), "nops are not a call");
    check(!Returns({0xFF, 0xE0}), "jmp eax is not a call");
    check(!Returns({0x8B, 0x45, 0x08}), "mov eax,[ebp+8] is not a call");

    if (passed) std::cout << "btmod crash report tests passed\n";
    return passed ? 0 : 1;
}
