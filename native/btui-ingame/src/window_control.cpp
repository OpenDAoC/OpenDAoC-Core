#include "btui/shared_surface.h"
#include "btui/window_registry.h"

#include <algorithm>
#include <cstdlib>
#include <filesystem>
#include <iostream>
#include <string>

int main(int argc, char* argv[])
{
    if (argc != 4 && argc != 10)
    {
        std::cerr << "Usage: btui_window_control <registry> <key> <toggle|show|hide>\n"
                  << "       btui_window_control <registry> @auth refresh\n"
                  << "       btui_window_control <registry> @create <key> <url> <width> <height> <x> <y> <surface>\n";
        return 2;
    }

    std::string error;
    btui::SharedWindowRegistry registry =
        btui::SharedWindowRegistry::Open(std::filesystem::absolute(argv[1]), &error);
    if (!registry.IsOpen())
    {
        std::cerr << "Could not open registry: " << error << '\n';
        return 3;
    }

    const std::string key = argv[2];
    const std::string action = argv[3];
    if (key == "@create")
    {
        if (argc != 10 || !registry.PublishCreateWindow(
                argv[3], argv[4], static_cast<std::uint32_t>(std::stoul(argv[5])),
                static_cast<std::uint32_t>(std::stoul(argv[6])),
                static_cast<std::int32_t>(std::stol(argv[7])),
                static_cast<std::int32_t>(std::stol(argv[8])), argv[9]))
        {
            std::cerr << "Could not publish BTUI create command.\n";
            return 9;
        }
        return 0;
    }
    if (key == "@auth")
    {
        if (action != "refresh")
        {
            std::cerr << "Unknown auth action '" << action << "'.\n";
            return 6;
        }
        const char* token = std::getenv("BTUI_ACCESS_TOKEN");
        if (token == nullptr || token[0] == '\0')
        {
            std::cerr << "BTUI_ACCESS_TOKEN is empty.\n";
            return 7;
        }
        if (!registry.SetAccessToken(token))
        {
            std::cerr << "Could not publish BTUI access token.\n";
            return 8;
        }
        return 0;
    }
    const auto windows = registry.ListWindows();
    const auto match = std::find_if(windows.begin(), windows.end(), [&](const auto& window)
    {
        return window.key == key;
    });
    if (match == windows.end())
    {
        std::cerr << "No configured BTUI window matches '" << key << "'.\n";
        return 4;
    }

    btui::SharedSurface surface = btui::SharedSurface::Open(match->surface_path, &error);
    if (!surface.IsOpen())
    {
        std::cerr << "Could not open surface: " << error << '\n';
        return 5;
    }

    const bool visible = action == "show" ||
        (action == "toggle" && !surface.GetState().visible);
    if (action != "show" && action != "hide" && action != "toggle")
    {
        std::cerr << "Unknown action '" << action << "'.\n";
        return 6;
    }

    surface.SetVisible(visible);
    if (visible)
    {
        registry.RaiseWindow(match->window_id);
    }
    else if (registry.FocusedWindowId() == match->window_id)
    {
        surface.SetKeyboardCapture(false);
        registry.SetFocusedWindow(0U);
    }
    return 0;
}
