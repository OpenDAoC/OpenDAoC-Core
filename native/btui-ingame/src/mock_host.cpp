#include "btui/shared_surface.h"
#include "btui/window_registry.h"

#include <algorithm>
#include <chrono>
#include <cstdint>
#include <filesystem>
#include <iostream>
#include <string>
#include <thread>
#include <utility>
#include <vector>

namespace
{
struct Color
{
    std::uint8_t blue;
    std::uint8_t green;
    std::uint8_t red;
    std::uint8_t alpha;
};

struct MockWindow
{
    std::string key;
    std::uint32_t width{};
    std::uint32_t height{};
    std::int32_t x{};
    std::int32_t y{};
    Color accent{};
    btui::SharedSurface surface;
    std::uint32_t window_id{};
    bool keyboard_capture{};
    std::u32string typed_text;
    std::vector<std::uint8_t> pixels;
};

void FillRect(
    MockWindow& window,
    int left,
    int top,
    int right,
    int bottom,
    Color color)
{
    left = std::clamp(left, 0, static_cast<int>(window.width));
    right = std::clamp(right, 0, static_cast<int>(window.width));
    top = std::clamp(top, 0, static_cast<int>(window.height));
    bottom = std::clamp(bottom, 0, static_cast<int>(window.height));
    for (int y = top; y < bottom; ++y)
    {
        for (int x = left; x < right; ++x)
        {
            const std::size_t offset =
                (static_cast<std::size_t>(y) * window.width + x) * 4U;
            window.pixels[offset] = color.blue;
            window.pixels[offset + 1U] = color.green;
            window.pixels[offset + 2U] = color.red;
            window.pixels[offset + 3U] = color.alpha;
        }
    }
}

bool InInput(const MockWindow& window, const btui::protocol::InputEvent& event)
{
    return event.x >= 24 && event.x < static_cast<std::int32_t>(window.width) - 24 &&
        event.y >= static_cast<std::int32_t>(window.height) - 70 &&
        event.y < static_cast<std::int32_t>(window.height) - 28;
}

std::filesystem::path SurfacePath(
    const std::filesystem::path& registry_path,
    const std::string& key)
{
    return registry_path.parent_path() /
        (registry_path.stem().string() + "." + key + ".surface");
}

bool InitializeWindow(
    MockWindow& window,
    const std::filesystem::path& registry_path,
    btui::SharedWindowRegistry& registry)
{
    std::string error;
    const std::filesystem::path surface_path =
        std::filesystem::absolute(SurfacePath(registry_path, window.key));
    window.surface = btui::SharedSurface::Create(
        surface_path, window.width, window.height, &error);
    if (!window.surface.IsOpen())
    {
        std::cerr << "Could not create mock '" << window.key << "' surface: "
                  << error << '\n';
        return false;
    }
    window.surface.SetPosition(window.x, window.y);
    window.pixels.resize(static_cast<std::size_t>(window.width) * window.height * 4U);
    window.window_id = registry.RegisterWindow(window.key, surface_path, surface_path);
    if (window.window_id == 0U)
    {
        std::cerr << "Could not register mock '" << window.key << "' window.\n";
        return false;
    }
    return true;
}

void ConsumeInput(MockWindow& window)
{
    btui::protocol::InputEvent event{};
    while (window.surface.PopInput(event))
    {
        if (event.type == btui::protocol::InputEventType::MouseDown &&
            event.button == btui::protocol::MouseButton::Left)
        {
            window.keyboard_capture = InInput(window, event);
            window.surface.SetKeyboardCapture(window.keyboard_capture);
        }
        else if (event.type == btui::protocol::InputEventType::Focus &&
            event.focused == 0U)
        {
            window.keyboard_capture = false;
            window.surface.SetKeyboardCapture(false);
        }
        else if (window.keyboard_capture &&
            event.type == btui::protocol::InputEventType::Character &&
            event.character >= 32U)
        {
            window.typed_text.push_back(static_cast<char32_t>(event.character));
            if (window.typed_text.size() > 20U) window.typed_text.erase(window.typed_text.begin());
        }
        else if (window.keyboard_capture &&
            event.type == btui::protocol::InputEventType::KeyDown &&
            event.key_code == 8U && !window.typed_text.empty())
        {
            window.typed_text.pop_back();
        }
    }
}

bool Publish(MockWindow& window)
{
    std::fill(window.pixels.begin(), window.pixels.end(), 0U);
    // Transparent rounded-corner approximation proves pixel-level pass-through.
    FillRect(window, 8, 0, static_cast<int>(window.width) - 8,
        static_cast<int>(window.height), {24, 28, 34, 236});
    FillRect(window, 0, 8, static_cast<int>(window.width),
        static_cast<int>(window.height) - 8, {24, 28, 34, 236});
    FillRect(window, 12, 12, static_cast<int>(window.width) - 12, 16, window.accent);
    FillRect(window, 24, 34, static_cast<int>(window.width) - 24,
        static_cast<int>(window.height) - 88, {38, 44, 52, 245});
    const int input_top = static_cast<int>(window.height) - 70;
    const int input_bottom = static_cast<int>(window.height) - 28;
    FillRect(window, 24, input_top, static_cast<int>(window.width) - 24, input_bottom,
        window.keyboard_capture ? Color{44, 52, 61, 255} : Color{20, 24, 29, 255});
    FillRect(window, 24, input_top, static_cast<int>(window.width) - 24, input_top + 3,
        window.keyboard_capture ? window.accent : Color{105, 112, 122, 255});

    int text_x = 36;
    for (char32_t character : window.typed_text)
    {
        const int bar_height = 8 + static_cast<int>(character % 20U);
        FillRect(window, text_x, input_bottom - 8 - bar_height,
            text_x + 7, input_bottom - 8, {214, 221, 228, 255});
        text_x += 12;
    }
    if (window.keyboard_capture)
    {
        const bool cursor_on =
            (std::chrono::steady_clock::now().time_since_epoch() /
                std::chrono::milliseconds(450)) % 2 == 0;
        if (cursor_on)
        {
            FillRect(window, text_x, input_top + 8, text_x + 2,
                input_bottom - 8, {230, 235, 240, 255});
        }
    }
    if (!window.surface.Publish(
            window.pixels, window.width, window.height, window.width * 4U))
    {
        return false;
    }
    window.surface.TickHeartbeat();
    return true;
}
} // namespace

int main(int argc, char* argv[])
{
    const std::filesystem::path registry_path = argc >= 2
        ? std::filesystem::path(argv[1])
        : std::filesystem::current_path() / "btui-mvp.registry";
    std::string error;
    btui::SharedWindowRegistry registry =
        btui::SharedWindowRegistry::Create(registry_path, &error);
    if (!registry.IsOpen())
    {
        std::cerr << "Could not create BTUI registry: " << error << '\n';
        return 1;
    }

    std::vector<MockWindow> windows;
    windows.push_back({"map", 520, 340, 70, 70, {174, 116, 55, 255}});
    windows.push_back({"craft", 430, 270, 250, 170, {70, 150, 205, 255}});
    windows.push_back({"items", 380, 310, 500, 100, {76, 182, 116, 255}});
    for (MockWindow& window : windows)
    {
        if (!InitializeWindow(window, registry_path, registry)) return 2;
    }

    std::cout << "Publishing three overlapping BTUI windows through "
              << registry_path << '\n';
    std::cout << "Clicking raises a window; only its lower input strip captures typing.\n";
    while (true)
    {
        for (MockWindow& window : windows)
        {
            ConsumeInput(window);
            if (!Publish(window)) return 3;
        }
        std::this_thread::sleep_for(std::chrono::milliseconds(33));
    }
}
