#include "btui/shared_surface.h"

#include <chrono>
#include <cstdint>
#include <filesystem>
#include <iostream>
#include <string>
#include <thread>

int main(int argc, char* argv[])
{
    const std::filesystem::path path = argc >= 2
        ? std::filesystem::path(argv[1])
        : std::filesystem::current_path() / "btui-mvp.surface";
    const auto deadline = std::chrono::steady_clock::now() + std::chrono::seconds(10);
    const bool exercise_input = argc >= 4;
    const int input_x = exercise_input ? std::stoi(argv[2]) : 0;
    const int input_y = exercise_input ? std::stoi(argv[3]) : 0;
    btui::SharedSurface surface;
    std::string last_error;
    while (std::chrono::steady_clock::now() < deadline)
    {
        surface = btui::SharedSurface::Open(path, &last_error);
        if (surface.IsOpen()) break;
        std::this_thread::sleep_for(std::chrono::milliseconds(50));
    }
    if (!surface.IsOpen())
    {
        std::cerr << "Could not open surface: " << last_error << '\n';
        return 1;
    }

    btui::FrameSnapshot snapshot{};
    while (std::chrono::steady_clock::now() < deadline)
    {
        if (surface.ReadLatest(snapshot)) break;
        std::this_thread::sleep_for(std::chrono::milliseconds(20));
    }
    if (snapshot.sequence == 0)
    {
        std::cerr << "Surface opened but no complete frame was published.\n";
        return 2;
    }

    std::size_t nonzero_alpha = 0;
    for (std::size_t offset = 3; offset < snapshot.pixels.size(); offset += 4)
    {
        if (snapshot.pixels[offset] != 0U) ++nonzero_alpha;
    }
    const btui::SurfaceState state = surface.GetState();
    std::cout << "sequence=" << snapshot.sequence
              << " width=" << snapshot.width
              << " height=" << snapshot.height
              << " position=" << state.x << ',' << state.y
              << " visible=" << state.visible
              << " nonzeroAlphaPixels=" << nonzero_alpha
              << " inputWrite=" << state.input_write_sequence
              << " inputRead=" << state.input_read_sequence
              << " inputDropped=" << state.dropped_input_events
              << '\n';
    if (nonzero_alpha == 0) return 3;

    if (exercise_input)
    {
        auto wait_for_input = [&](std::uint32_t expected_write)
        {
            const auto input_deadline = std::chrono::steady_clock::now() +
                std::chrono::seconds(3);
            while (std::chrono::steady_clock::now() < input_deadline)
            {
                if (surface.GetState().input_read_sequence == expected_write) return true;
                std::this_thread::sleep_for(std::chrono::milliseconds(20));
            }
            return false;
        };
        auto wait_for_capture = [&](bool expected)
        {
            const auto capture_deadline = std::chrono::steady_clock::now() +
                std::chrono::seconds(3);
            while (std::chrono::steady_clock::now() < capture_deadline)
            {
                if (surface.GetState().keyboard_capture == expected) return true;
                std::this_thread::sleep_for(std::chrono::milliseconds(20));
            }
            return false;
        };
        auto push = [&](const btui::protocol::InputEvent& event)
        {
            if (surface.PushInput(event)) return true;
            std::cerr << "Could not enqueue input event.\n";
            return false;
        };

        btui::protocol::InputEvent focus{};
        focus.type = btui::protocol::InputEventType::Focus;
        focus.focused = 0;
        if (!push(focus)) return 4;
        if (!wait_for_input(surface.GetState().input_write_sequence) ||
            !wait_for_capture(false))
        {
            std::cerr << "Could not establish the initial game-input state.\n";
            return 4;
        }

        focus.focused = 1;
        if (!push(focus)) return 4;

        btui::protocol::InputEvent move{};
        move.type = btui::protocol::InputEventType::MouseMove;
        move.x = input_x;
        move.y = input_y;
        if (!push(move)) return 4;

        btui::protocol::InputEvent down{};
        down.type = btui::protocol::InputEventType::MouseDown;
        down.button = btui::protocol::MouseButton::Left;
        down.click_count = 1;
        down.x = input_x;
        down.y = input_y;
        if (!push(down)) return 4;
        down.type = btui::protocol::InputEventType::MouseUp;
        if (!push(down)) return 4;

        const std::uint32_t click_write = surface.GetState().input_write_sequence;
        const bool click_consumed = wait_for_input(click_write);
        const bool captured = wait_for_capture(true);
        std::cout << "keyboardCaptureAfterClick=" << captured << '\n';
        const btui::SurfaceState after_click = surface.GetState();
        std::cout << "inputAfterClick=" << after_click.input_read_sequence
                  << '/' << after_click.input_write_sequence << '\n';
        if (!click_consumed || !captured) return 4;

        btui::protocol::InputEvent character{};
        character.type = btui::protocol::InputEventType::Character;
        character.character = U'B';
        if (!push(character)) return 5;
        const std::uint32_t character_write = surface.GetState().input_write_sequence;
        if (!wait_for_input(character_write)) return 5;

        btui::FrameSnapshot typed_snapshot{};
        const auto paint_deadline = std::chrono::steady_clock::now() +
            std::chrono::seconds(3);
        while (std::chrono::steady_clock::now() < paint_deadline)
        {
            if (surface.ReadLatest(typed_snapshot, snapshot.sequence)) break;
            std::this_thread::sleep_for(std::chrono::milliseconds(20));
        }
        const bool typed_frame_published = typed_snapshot.sequence > snapshot.sequence;
        std::cout << "framePublishedAfterCharacter=" << typed_frame_published << '\n';
        if (!typed_frame_published) return 5;

        focus.focused = 0;
        if (!push(focus)) return 6;
        const std::uint32_t focus_write = surface.GetState().input_write_sequence;
        const bool focus_consumed = wait_for_input(focus_write);
        const bool released = wait_for_capture(false);
        std::cout << "keyboardReleasedAfterGameFocus=" << released << '\n';
        if (!focus_consumed || !released) return 6;
    }
    return 0;
}
