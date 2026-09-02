#pragma once

#include <cstddef>
#include <utility>

namespace btui
{
// Send an input array in the face of APIs that may accept only a prefix. The
// clipboard bridge builds alternating key-down/key-up pairs, so an odd prefix
// needs one final key-up if the API stops accepting the remainder.
template<typename Send, typename Repair>
bool SendBalancedInputPairs(
    std::size_t input_count, Send&& send, Repair&& repair)
{
    std::size_t sent_total = 0U;
    while (sent_total < input_count)
    {
        const std::size_t sent = std::forward<Send>(send)(
            sent_total, input_count - sent_total);
        if (sent == 0U) break;
        sent_total += sent;
    }
    if (sent_total < input_count && (sent_total & 1U) != 0U)
        std::forward<Repair>(repair)(sent_total - 1U);
    return sent_total == input_count;
}
} // namespace btui
