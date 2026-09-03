#pragma once

#include <chrono>
#include <optional>

namespace btui
{
class HiddenBrowserLifetime
{
public:
    using Clock = std::chrono::steady_clock;

    explicit HiddenBrowserLifetime(
        Clock::duration close_delay = std::chrono::minutes(5))
        : close_delay_(close_delay)
    {
    }

    void Observe(bool visible, Clock::time_point now = Clock::now())
    {
        if (visible)
        {
            hidden_since_.reset();
        }
        else if (!hidden_since_.has_value())
        {
            hidden_since_ = now;
        }
    }

    [[nodiscard]] bool ShouldClose(Clock::time_point now = Clock::now()) const
    {
        return hidden_since_.has_value() && now - *hidden_since_ >= close_delay_;
    }

    void Reset() { hidden_since_.reset(); }

private:
    Clock::duration close_delay_;
    std::optional<Clock::time_point> hidden_since_;
};
} // namespace btui
