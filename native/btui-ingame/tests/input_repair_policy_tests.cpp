#include "btui/input_repair_policy.h"

#include <algorithm>
#include <iostream>
#include <vector>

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

    std::vector<std::size_t> accepted;
    std::vector<std::size_t> repaired;
    std::size_t calls = 0U;
    const bool completed = btui::SendBalancedInputPairs(
        6U,
        [&](std::size_t offset, std::size_t remaining) {
            accepted.push_back(offset);
            ++calls;
            return calls == 1U ? std::min<std::size_t>(3U, remaining) : 0U;
        },
        [&](std::size_t offset) { repaired.push_back(offset); });
    passed &= Check(!completed, "a permanently partial send is reported");
    passed &= Check(accepted == std::vector<std::size_t>{0U, 3U},
        "a partial send resumes at the unsent suffix");
    passed &= Check(repaired == std::vector<std::size_t>{2U},
        "an odd accepted prefix gets a matching key-up repair");

    accepted.clear();
    repaired.clear();
    calls = 0U;
    const bool retried = btui::SendBalancedInputPairs(
        4U,
        [&](std::size_t offset, std::size_t remaining) {
            accepted.push_back(offset);
            ++calls;
            return calls == 1U ? std::min<std::size_t>(1U, remaining) : remaining;
        },
        [&](std::size_t offset) { repaired.push_back(offset); });
    passed &= Check(retried, "the remaining suffix can complete after a short send");
    passed &= Check(repaired.empty(), "no repair is needed once the suffix completes");

    return passed ? 0 : 1;
}
