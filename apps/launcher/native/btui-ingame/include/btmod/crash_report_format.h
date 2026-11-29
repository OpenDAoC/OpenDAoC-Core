// Portable pieces of the crash report (btmod/crash_report.h): exception names,
// the call-site check used to pick return addresses out of a raw stack, and
// the report folder's retention rule. Kept apart so tests can run them.
#pragma once

#include <cstddef>
#include <cstdint>

namespace btmod::crash
{
inline const char* ExceptionName(std::uint32_t code)
{
    switch (code)
    {
    case 0xC0000005U: return "ACCESS_VIOLATION";
    case 0xC0000006U: return "IN_PAGE_ERROR";
    case 0xC000001DU: return "ILLEGAL_INSTRUCTION";
    case 0xC0000025U: return "NONCONTINUABLE_EXCEPTION";
    case 0xC000008CU: return "ARRAY_BOUNDS_EXCEEDED";
    case 0xC000008DU: return "FLT_DENORMAL_OPERAND";
    case 0xC000008EU: return "FLT_DIVIDE_BY_ZERO";
    case 0xC000008FU: return "FLT_INEXACT_RESULT";
    case 0xC0000090U: return "FLT_INVALID_OPERATION";
    case 0xC0000091U: return "FLT_OVERFLOW";
    case 0xC0000092U: return "FLT_STACK_CHECK";
    case 0xC0000093U: return "FLT_UNDERFLOW";
    case 0xC0000094U: return "INTEGER_DIVIDE_BY_ZERO";
    case 0xC0000095U: return "INTEGER_OVERFLOW";
    case 0xC0000096U: return "PRIVILEGED_INSTRUCTION";
    case 0xC00000FDU: return "STACK_OVERFLOW";
    case 0xC0000374U: return "HEAP_CORRUPTION";
    case 0xC0000409U: return "STACK_BUFFER_OVERRUN";
    case 0xC0000417U: return "INVALID_CRUNTIME_PARAMETER";
    case 0x80000003U: return "BREAKPOINT";
    case 0xE06D7363U: return "C++ exception";
    default: return "unknown";
    }
}

// Exceptions that are never a crash on their own: C++ throws (caught or
// not, an uncaught one reaches the unhandled filter anyway), debugger
// notices, thread naming.
inline bool IsBenign(std::uint32_t code)
{
    return code == 0x406D1388U || code == 0x40010006U || code == 0x4001000AU ||
        code == 0x80000003U || code == 0x80000004U || code == 0xE06D7363U;
}

// Fatal codes that can skip the unhandled-exception filter, so the vectored
// handler reports them as soon as they are raised.
inline bool IsFatalFirstChance(std::uint32_t code)
{
    return code == 0xC0000374U || code == 0xC0000409U || code == 0xC00000FDU;
}

// Whether the bytes just before a return address are a call instruction:
// before[0..7] are the 8 bytes ending at the return address. Picks real
// return addresses out of a raw stack scan (game1127 omits frame pointers,
// so walking EBP finds little).
inline bool LooksLikeReturnAddress(const std::uint8_t (&before)[8])
{
    if (before[3] == 0xE8U) return true;                              // call rel32
    if (before[6] == 0xFFU && (before[7] & 0x38U) == 0x10U &&         // call r/m32, 2 bytes
        (before[7] & 0xC0U) == 0xC0U) return true;
    if (before[5] == 0xFFU && (before[6] & 0x38U) == 0x10U &&         // call [reg+disp8]
        (before[6] & 0xC0U) == 0x40U) return true;
    if (before[6] == 0xFFU && (before[7] & 0x38U) == 0x10U &&         // call [reg]
        (before[7] & 0xC0U) == 0x00U && (before[7] & 0x07U) != 0x04U && (before[7] & 0x07U) != 0x05U)
        return true;
    if (before[2] == 0xFFU && (before[3] & 0x38U) == 0x10U &&         // call [reg+disp32] / [disp32]
        ((before[3] & 0xC0U) == 0x80U || (before[3] & 0xC7U) == 0x05U)) return true;
    if (before[4] == 0xFFU && (before[5] & 0x38U) == 0x10U && (before[5] & 0x07U) == 0x04U &&
        (before[5] & 0xC0U) == 0x40U) return true;                    // call [sib+disp8]
    return false;
}

inline constexpr std::size_t kKeepReports = 10;
}  // namespace btmod::crash
