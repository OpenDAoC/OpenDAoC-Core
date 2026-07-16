#include "btui/shared_surface.h"
#include "btui/window_registry.h"

#include <algorithm>
#include <filesystem>
#include <iostream>
#include <string>

int main(int argc, char* argv[])
{
    if (argc != 4)
    {
        std::cerr << "Usage: btui_window_control <registry> <key> <toggle|show|hide>\n";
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

    const std::string action = argv[3];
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
