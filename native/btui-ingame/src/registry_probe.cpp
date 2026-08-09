#include "btui/shared_surface.h"
#include "btui/window_registry.h"

#include <algorithm>
#include <chrono>
#include <cstdint>
#include <filesystem>
#include <iostream>
#include <optional>
#include <string>
#include <thread>
#include <vector>

namespace
{
using Clock = std::chrono::steady_clock;

bool WaitUntil(const auto& predicate, std::chrono::seconds timeout = std::chrono::seconds(5))
{
    const auto deadline = Clock::now() + timeout;
    while (Clock::now() < deadline)
    {
        if (predicate()) return true;
        std::this_thread::sleep_for(std::chrono::milliseconds(20));
    }
    return false;
}

std::size_t NonzeroAlpha(const btui::FrameSnapshot& snapshot)
{
    std::size_t count = 0;
    for (std::size_t offset = 3; offset < snapshot.pixels.size(); offset += 4)
    {
        if (snapshot.pixels[offset] != 0U) ++count;
    }
    return count;
}

bool Push(btui::SharedSurface& surface, btui::protocol::InputEvent event)
{
    if (surface.PushInput(event)) return true;
    std::cerr << "Input queue was full.\n";
    return false;
}

bool WaitConsumed(btui::SharedSurface& surface)
{
    const std::uint32_t expected = surface.GetState().input_write_sequence;
    return WaitUntil([&]
    {
        return surface.GetState().input_read_sequence == expected;
    });
}
} // namespace

int main(int argc, char* argv[])
{
    const std::filesystem::path registry_path = argc >= 2
        ? std::filesystem::path(argv[1])
        : std::filesystem::current_path() / "btui-mvp.registry";
    const bool exercise_input = argc >= 5;
    const bool show_all = argc >= 3 && std::string_view(argv[2]) == "--show-all";
    const bool state_only = argc >= 3 && std::string_view(argv[2]) == "--state-only";
    const std::string input_key = exercise_input ? argv[2] : "";
    const int input_x = exercise_input ? std::stoi(argv[3]) : 0;
    const int input_y = exercise_input ? std::stoi(argv[4]) : 0;

    btui::SharedWindowRegistry registry;
    std::string error;
    if (!WaitUntil([&]
        {
            registry = btui::SharedWindowRegistry::Open(registry_path, &error);
            return registry.IsOpen();
        }))
    {
        std::cerr << "Could not open registry: " << error << '\n';
        return 1;
    }

    std::vector<btui::WindowDescriptor> descriptors;
    if (!WaitUntil([&]
        {
            descriptors = registry.ListWindows();
            return !descriptors.empty();
        }))
    {
        std::cerr << "Registry did not publish any windows.\n";
        return 2;
    }

    if (show_all)
    {
        for (const btui::WindowDescriptor& descriptor : descriptors)
        {
            btui::SharedSurface surface =
                btui::SharedSurface::Open(descriptor.surface_path, &error);
            if (!surface.IsOpen())
            {
                std::cerr << "Could not show '" << descriptor.key << "': "
                          << error << '\n';
                return 3;
            }
            surface.SetVisible(true);
            std::cout << "shown=" << descriptor.key << '\n';
        }
        return 0;
    }

    if (state_only)
    {
        for (const btui::WindowDescriptor& descriptor : descriptors)
        {
            btui::SharedSurface surface =
                btui::SharedSurface::Open(descriptor.surface_path, &error);
            if (!surface.IsOpen()) continue;
            const btui::SurfaceState state = surface.GetState();
            std::cout << "window=" << descriptor.key
                      << " id=" << descriptor.window_id
                      << " visible=" << (state.visible ? "true" : "false")
                      << " keyboardCapture="
                      << (state.keyboard_capture ? "true" : "false") << '\n';
        }
        std::cout << "focusedWindowId=" << registry.FocusedWindowId() << '\n';
        return 0;
    }

    std::optional<btui::WindowDescriptor> target_descriptor;
    std::optional<btui::WindowDescriptor> transfer_descriptor;
    std::optional<btui::SharedSurface> target_surface;
    bool frames_valid = true;
    for (const btui::WindowDescriptor& descriptor : descriptors)
    {
        btui::SharedSurface surface;
        if (!WaitUntil([&]
            {
                surface = btui::SharedSurface::Open(descriptor.surface_path, &error);
                return surface.IsOpen();
            }))
        {
            std::cerr << "Could not open '" << descriptor.key << "': " << error << '\n';
            frames_valid = false;
            continue;
        }
        btui::FrameSnapshot snapshot{};
        if (!WaitUntil([&] { return surface.ReadLatest(snapshot); }))
        {
            std::cerr << "Window '" << descriptor.key << "' published no frame.\n";
            frames_valid = false;
            continue;
        }
        const std::size_t alpha = NonzeroAlpha(snapshot);
        const btui::SurfaceState state = surface.GetState();
        std::cout << "window=" << descriptor.key
                  << " id=" << descriptor.window_id
                  << " z=" << descriptor.z_order
                  << " position=" << state.x << ',' << state.y
                  << " size=" << snapshot.width << 'x' << snapshot.height
                  << " visible=" << (state.visible ? "true" : "false")
                  << " keyboardCapture=" << (state.keyboard_capture ? "true" : "false")
                  << " requested=" << state.requested_view_width << 'x'
                  << state.requested_view_height
                  << " frameSequence=" << state.published_sequence
                  << " nonzeroAlphaPixels=" << alpha << '\n';
        frames_valid &= alpha != 0U;
        if (exercise_input && descriptor.key == input_key)
        {
            target_descriptor = descriptor;
            target_surface.emplace(std::move(surface));
        }
        else if (!transfer_descriptor.has_value())
        {
            transfer_descriptor = descriptor;
        }
    }
    std::cout << "windowCount=" << descriptors.size() << '\n';
    std::cout << "focusedWindowId=" << registry.FocusedWindowId() << '\n';
    if (!frames_valid) return 3;
    if (!exercise_input) return 0;
    if (!target_descriptor || !target_surface || !transfer_descriptor)
    {
        std::cerr << "Input exercise needs the named target and one other window.\n";
        return 4;
    }

    btui::SharedSurface other =
        btui::SharedSurface::Open(transfer_descriptor->surface_path, &error);
    if (!other.IsOpen()) return 4;

    btui::protocol::InputEvent focus{};
    focus.type = btui::protocol::InputEventType::Focus;
    const std::uint32_t previous = registry.FocusedWindowId();
    if (previous != 0U)
    {
        const auto found = std::find_if(descriptors.begin(), descriptors.end(),
            [&](const auto& descriptor) { return descriptor.window_id == previous; });
        if (found != descriptors.end())
        {
            btui::SharedSurface old = btui::SharedSurface::Open(found->surface_path, &error);
            if (old.IsOpen()) Push(old, focus);
        }
    }
    registry.SetFocusedWindow(target_descriptor->window_id);
    registry.RaiseWindow(target_descriptor->window_id);
    focus.focused = 1;
    if (!Push(*target_surface, focus)) return 5;

    btui::protocol::InputEvent move{};
    move.type = btui::protocol::InputEventType::MouseMove;
    move.x = input_x;
    move.y = input_y;
    if (!Push(*target_surface, move)) return 5;
    btui::protocol::InputEvent click = move;
    click.type = btui::protocol::InputEventType::MouseDown;
    click.button = btui::protocol::MouseButton::Left;
    click.click_count = 1;
    if (!Push(*target_surface, click)) return 5;
    click.type = btui::protocol::InputEventType::MouseUp;
    if (!Push(*target_surface, click) || !WaitConsumed(*target_surface)) return 5;

    const bool captured = WaitUntil([&]
    {
        return target_surface->GetState().keyboard_capture;
    });
    std::cout << "targetCaptureAfterClick=" << captured << '\n';
    if (!captured) return 5;

    btui::protocol::InputEvent character{};
    character.type = btui::protocol::InputEventType::Character;
    character.character = U'B';
    const std::uint32_t before_character = target_surface->GetState().published_sequence;
    if (!Push(*target_surface, character) || !WaitConsumed(*target_surface)) return 6;
    const bool repainted = WaitUntil([&]
    {
        return target_surface->GetState().published_sequence > before_character;
    });
    std::cout << "targetRepaintedAfterCharacter=" << repainted << '\n';
    if (!repainted) return 6;

    focus.focused = 0;
    if (!Push(*target_surface, focus)) return 7;
    registry.SetFocusedWindow(transfer_descriptor->window_id);
    registry.RaiseWindow(transfer_descriptor->window_id);
    focus.focused = 1;
    if (!Push(other, focus)) return 7;
    if (!WaitConsumed(*target_surface) || !WaitConsumed(other)) return 7;
    const bool released = WaitUntil([&]
    {
        return !target_surface->GetState().keyboard_capture;
    });
    const bool transferred = registry.FocusedWindowId() == transfer_descriptor->window_id;
    std::cout << "targetCaptureReleased=" << released << '\n'
              << "focusTransferredTo=" << transfer_descriptor->key << '\n';
    if (!released || !transferred) return 7;

    const std::vector<btui::WindowDescriptor> raised = registry.ListWindows();
    const bool transfer_is_top = !raised.empty() &&
        raised.back().window_id == transfer_descriptor->window_id;
    std::cout << "transferWindowIsTopmost=" << transfer_is_top << '\n';
    return transfer_is_top ? 0 : 8;
}
