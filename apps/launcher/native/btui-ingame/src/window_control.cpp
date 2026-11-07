#include "btui/shared_surface.h"
#include "btui/window_registry.h"

#include <algorithm>
#include <cstdlib>
#include <filesystem>
#include <iostream>
#include <limits>
#include <stdexcept>
#include <string>
#include <thread>
#include <chrono>

int main(int argc, char* argv[])
{
    if (argc != 4 && argc != 5 && argc != 11)
    {
        std::cerr << "Usage: btui_window_control <registry> <key> <toggle|show|hide>\n"
                  << "       btui_window_control <registry> @create <key> <url> <width> <height> <x> <y> <surface> <native-surface>\n"
                  << "       btui_window_control <registry> @auth refresh\n"
                  << "       btui_window_control <registry> @windows hide_all\n"
                  << "       btui_window_control <registry> @viewport get\n"
                  << "       btui_window_control <registry> @nameplates <1200-4000>\n"
                  << "       btui_window_control <registry> @profile <save|reload> <character>\n";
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
    if (key == "@profile")
    {
        if (argc != 5)
        {
            std::cerr << "Profile INI control requires an operation and character.\n";
            return 6;
        }
        const auto operation = action == "save"
            ? btui::protocol::ProfileIniOperation::Save
            : action == "reload"
                ? btui::protocol::ProfileIniOperation::Reload
                : action == "save-spec" ? btui::protocol::ProfileIniOperation::SaveSpec
                : action == "reload-spec" ? btui::protocol::ProfileIniOperation::ReloadSpec
                : action == "restore-spec" ? btui::protocol::ProfileIniOperation::RestoreSpec
                : action == "save-keyboard" ? btui::protocol::ProfileIniOperation::SaveKeyboard
                : action == "load-keyboard" ? btui::protocol::ProfileIniOperation::LoadKeyboard
                : static_cast<btui::protocol::ProfileIniOperation>(0U);
        const std::uint32_t sequence = registry.RequestProfileIni(operation, argv[4]);
        if (sequence == 0U)
        {
            std::cerr << "Profile INI operation or character is invalid.\n";
            return 8;
        }
        const auto deadline = std::chrono::steady_clock::now() +
            std::chrono::seconds(5);
        while (std::chrono::steady_clock::now() < deadline)
        {
            const btui::ProfileIniRequestState state = registry.GetProfileIniRequest();
            if (state.applied_sequence == sequence)
            {
                if (state.status == 1U) return 0;
                std::cerr << "The BTUI bridge rejected the profile INI request.\n";
                return 10;
            }
            std::this_thread::sleep_for(std::chrono::milliseconds(20));
        }
        registry.CompleteProfileIniRequest(sequence, false);
        std::cerr << "Timed out waiting for the BTUI bridge to apply the profile INI request.\n";
        return 11;
    }
    if (key == "@nameplates")
    {
        char* end = nullptr;
        const unsigned long range = std::strtoul(action.c_str(), &end, 10);
        if (end == action.c_str() || *end != '\0' || range < 1200UL || range > 4000UL)
        {
            std::cerr << "Nameplate range must be between 1200 and 4000.\n";
            return 6;
        }
        const std::uint32_t sequence = registry.RequestNameplateRange(
            static_cast<std::uint32_t>(range));
        if (sequence == 0U) return 8;
        const auto deadline = std::chrono::steady_clock::now() +
            std::chrono::seconds(3);
        while (std::chrono::steady_clock::now() < deadline)
        {
            const btui::NameplateRequestState state = registry.GetNameplateRequest();
            if (state.applied_sequence == sequence)
            {
                if (state.status == 1U) return 0;
                std::cerr << "The BTUI bridge rejected the nameplate patch.\n";
                return 10;
            }
            std::this_thread::sleep_for(std::chrono::milliseconds(20));
        }
        std::cerr << "Timed out waiting for the BTUI bridge to apply nameplates.\n";
        return 11;
    }
    if (key == "@bridge")
    {
        if (action != "heartbeat") return 6;
        std::cout << registry.BridgeHeartbeat() << '\n';
        return 0;
    }
    if (key == "@viewport")
    {
        if (action != "get") return 6;
        for (const btui::WindowDescriptor& descriptor : registry.ListWindows())
        {
            btui::SharedSurface surface = btui::SharedSurface::Open(
                descriptor.native_surface_path, &error);
            if (!surface.IsOpen()) continue;
            const btui::SurfaceState state = surface.GetState();
            if (state.viewport_width == 0U || state.viewport_height == 0U) continue;
            std::cout << state.viewport_width << ' ' << state.viewport_height << '\n';
            return 0;
        }
        std::cerr << "The BTUI bridge has not reported the game viewport yet.\n";
        return 12;
    }
    if (key == "@create")
    {
        if (argc != 11)
        {
            std::cerr << "Create requires key, url, width, height, x, y, and surface.\n";
            return 6;
        }
        char* end = nullptr;
        const auto parse_unsigned = [&](const char* value, const char* name) -> std::uint32_t {
            end = nullptr;
            const unsigned long parsed = std::strtoul(value, &end, 10);
            if (end == value || *end != '\0' || parsed == 0 || parsed > 8192)
            {
                throw std::runtime_error(std::string("Invalid ") + name + ".");
            }
            return static_cast<std::uint32_t>(parsed);
        };
        char* signed_end = nullptr;
        const auto parse_signed = [&](const char* value, const char* name) -> std::int32_t {
            signed_end = nullptr;
            const long parsed = std::strtol(value, &signed_end, 10);
            if (signed_end == value || *signed_end != '\0' ||
                parsed < static_cast<long>(std::numeric_limits<std::int32_t>::min()) ||
                parsed > static_cast<long>(std::numeric_limits<std::int32_t>::max()))
            {
                throw std::runtime_error(std::string("Invalid ") + name + ".");
            }
            return static_cast<std::int32_t>(parsed);
        };
        try
        {
            const auto windows = registry.ListWindows();
            const auto existing = std::find_if(
                windows.begin(), windows.end(),
                [&](const auto& window) { return window.key == argv[3]; });
            if (existing != windows.end())
            {
                btui::SharedSurface surface =
                    btui::SharedSurface::Open(existing->surface_path, &error);
                if (!surface.IsOpen())
                {
                    std::cerr << "Could not open existing surface for '" << argv[3]
                              << "': " << error << '\n';
                    return 5;
                }
                surface.SetVisible(true);
                registry.RaiseWindow(existing->window_id);
                std::clog << "Raised existing window '" << argv[3] << "'.\n";
                return 0;
            }
            const bool published = registry.PublishCreateWindow(
                argv[3], argv[4], parse_unsigned(argv[5], "width"),
                parse_unsigned(argv[6], "height"), parse_signed(argv[7], "x"),
                parse_signed(argv[8], "y"), std::filesystem::path(argv[9]),
                std::filesystem::path(argv[10]));
            if (!published)
            {
                std::cerr << "Could not publish create command for '" << argv[3] << "'.\n";
                return 9;
            }
            std::clog << "Published create command for '" << argv[3] << "'.\n";
            return 0;
        }
        catch (const std::exception& exception)
        {
            std::cerr << exception.what() << '\n';
            return 6;
        }
    }
    if (key == "@windows")
    {
        if (action != "hide_all")
        {
            std::cerr << "Unknown windows action '" << action << "'.\n";
            return 6;
        }
        // Which surfaces are up is knowable only from the surfaces themselves:
        // a window can be closed from its own page without the launcher ever
        // hearing about it. The keys that were actually put away are written to
        // stdout, bottom of the stack first, so the caller can raise the same
        // windows in the same order later.
        //
        // Overlays are excluded. They are not a character's UI and show nothing
        // on their own, and hiding one strands it: each is created once, by the
        // first window that needs it, and nothing on the way into the next
        // world asks for it again.
        const std::uint32_t focused = registry.FocusedWindowId();
        bool hid_focused = false;
        for (const btui::WindowDescriptor& descriptor : registry.ListWindows())
        {
            if (descriptor.key.rfind("overlay-", 0) == 0) continue;
            btui::SharedSurface surface = btui::SharedSurface::Open(
                descriptor.native_surface_path, &error);
            if (!surface.IsOpen()) continue;
            if (!surface.GetState().visible) continue;
            surface.SetVisible(false);
            surface.SetKeyboardCapture(false);
            if (descriptor.window_id == focused) hid_focused = true;
            std::cout << descriptor.key << '\n';
        }
        if (hid_focused) registry.SetFocusedWindow(0U);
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

    btui::SharedSurface surface = btui::SharedSurface::Open(
        match->native_surface_path, &error);
    if (!surface.IsOpen())
    {
        std::cerr << "Could not open surface: " << error << '\n';
        return 5;
    }

    const btui::SurfaceState state = surface.GetState();
    const bool visible = action == "show" ||
        (action == "toggle" && !state.visible);
    if (action != "show" && action != "hide" && action != "toggle")
    {
        std::cerr << "Unknown action '" << action << "'.\n";
        return 6;
    }

    surface.SetVisible(visible);
    if (visible)
    {
        registry.RaiseWindow(match->window_id);
        // Visibility is polled by the CEF host. A character switch can hide
        // and re-show a surface entirely between two polls, leaving the final
        // visible bit unchanged and Chromium unaware that it needs a frame.
        // Re-publish the current view size as a sequenced repaint request so
        // every external show is observed even when that visibility race occurs.
        surface.RequestViewSize(
            state.requested_view_width,
            state.requested_view_height);
    }
    else if (registry.FocusedWindowId() == match->window_id)
    {
        surface.SetKeyboardCapture(false);
        registry.SetFocusedWindow(0U);
    }
    return 0;
}
