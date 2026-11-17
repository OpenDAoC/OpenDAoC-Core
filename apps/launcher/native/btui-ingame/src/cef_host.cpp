#include "btui/shared_surface.h"
#include "btui/hidden_browser_lifetime.h"
#include "btui/window_registry.h"

#include "include/cef_app.h"
#include "include/cef_browser.h"
#include "include/cef_client.h"
#include "include/cef_parser.h"
#include "include/cef_render_handler.h"
#include "include/cef_request_handler.h"
#include "include/cef_task.h"
#include "include/cef_v8.h"
#include "include/wrapper/cef_helpers.h"

#include <algorithm>
#include <cctype>
#include <cerrno>
#include <charconv>
#include <chrono>
#include <cmath>
#include <cstdint>
#include <cstdlib>
#include <filesystem>
#include <fstream>
#include <functional>
#include <iostream>
#include <memory>
#include <optional>
#include <span>
#include <string>
#include <string_view>
#include <system_error>
#include <unordered_map>
#include <vector>

#ifdef _WIN32
#include <windows.h>
#include <shellapi.h>
#else
#include <sys/types.h>
#include <sys/wait.h>
#include <unistd.h>
#endif

namespace
{
constexpr char kKeyboardCaptureMessage[] = "btui.keyboardCapture";
constexpr char kStartDraggingMessage[] = "btui.startDragging";
constexpr char kCenterWindowXMessage[] = "btui.centerWindowX";
constexpr char kWindowPositionMessage[] = "btui.windowPosition";
constexpr char kWindowAnchorMessage[] = "btui.windowAnchor";
constexpr char kChatValidationMessage[] = "btui.chatValidation";
constexpr char kChatInsertMessage[] = "btui.chatInsert";
constexpr char kWindowVisibilityMessage[] = "btui.windowVisibility";
constexpr char kWindowResizeMessage[] = "btui.windowResize";
constexpr char kWindowResetSizeMessage[] = "btui.resetWindowSize";
constexpr char kWindowRequestMessage[] = "btui.windowRequest";
constexpr char kOpenExternalMessage[] = "btui.openExternal";
constexpr char kAccessTokenChangedMessage[] = "btui.accessTokenChanged";
constexpr char kRendererIdentityMessage[] = "btui.rendererIdentity";
constexpr double kMaximumWindowScale = 1.5;
// Request a high interactive cadence for OSR scrolling. CEF documents this as
// a maximum, so slower machines naturally produce fewer frames; keeping the
// request above 60 also prevents a 120/144 Hz game from displaying the BTUI at
// an unnecessarily low cadence.
constexpr int kBtuiFrameRate = 120;

std::string JavaScriptStringLiteral(const std::string& text)
{
    auto value = CefValue::Create();
    value->SetString(text);
    return CefWriteJSON(value, JSON_WRITER_DEFAULT).ToString();
}

struct WindowOptions
{
    std::string key{"main"};
    std::string url{"http://localhost:1420/btui/menu?mock=1"};
    std::filesystem::path surface_path{std::filesystem::current_path() / "btui-mvp.surface"};
    std::filesystem::path bridge_surface_path{
        std::filesystem::current_path() / "btui-mvp.surface"};
    std::uint32_t width{600};
    std::uint32_t height{118};
    std::int32_t x{120};
    std::int32_t y{120};
    bool visible_at_start{};
};

struct HostOptions
{
    std::filesystem::path registry_path{
        std::filesystem::current_path() / "btui-mvp.registry"};
    std::vector<WindowOptions> windows;
    std::filesystem::path cache_path{
        std::filesystem::temp_directory_path() / "blackthorn-btui-cef-cache"};
    std::filesystem::path log_path{
        std::filesystem::temp_directory_path() / "blackthorn-btui-cef.log"};
    std::string access_token;
};

unsigned long CurrentProcessIdValue()
{
#ifdef _WIN32
    return static_cast<unsigned long>(GetCurrentProcessId());
#else
    return static_cast<unsigned long>(getpid());
#endif
}

std::string ArgumentValue(int argc, char* argv[], const std::string& name)
{
    const std::string prefix = "--" + name + "=";
    for (int index = 1; index < argc; ++index)
    {
        const std::string argument = argv[index];
        if (argument.rfind(prefix, 0) == 0)
        {
            return argument.substr(prefix.size());
        }
        if (argument == "--" + name && index + 1 < argc)
        {
            return argv[index + 1];
        }
    }
    return {};
}

bool HasArgument(int argc, char* argv[], const std::string& name)
{
    const std::string expected = "--" + name;
    for (int index = 1; index < argc; ++index)
    {
        if (argv[index] == expected) return true;
    }
    return false;
}

std::vector<std::string> ArgumentValues(int argc, char* argv[], const std::string& name)
{
    std::vector<std::string> values;
    const std::string prefix = "--" + name + "=";
    for (int index = 1; index < argc; ++index)
    {
        const std::string argument = argv[index];
        if (argument.rfind(prefix, 0) == 0)
        {
            values.push_back(argument.substr(prefix.size()));
        }
        else if (argument == "--" + name && index + 1 < argc)
        {
            values.emplace_back(argv[++index]);
        }
    }
    return values;
}

std::uint32_t ParseUnsigned(const std::string& value, std::uint32_t fallback)
{
    if (value.empty()) return fallback;
    std::uint32_t parsed{};
    const auto result = std::from_chars(
        value.data(), value.data() + value.size(), parsed);
    return result.ec == std::errc{} && result.ptr == value.data() + value.size() &&
        parsed > 0 && parsed <= 8192 ? parsed : fallback;
}

std::int32_t ParseSigned(const std::string& value, std::int32_t fallback)
{
    if (value.empty()) return fallback;
    std::int32_t parsed{};
    const auto result = std::from_chars(
        value.data(), value.data() + value.size(), parsed);
    return result.ec == std::errc{} && result.ptr == value.data() + value.size()
        ? parsed
        : fallback;
}

std::string WithCefCapability(std::string url)
{
    if (url.find("btuiHost=") == std::string::npos)
    {
        url += url.find('?') == std::string::npos ? "?" : "&";
        url += "btuiHost=cef";
    }
    return url;
}

bool IsValidKey(std::string_view key)
{
    return !key.empty() && key.size() < btui::protocol::kWindowKeyBytes &&
        std::all_of(key.begin(), key.end(), [](unsigned char character)
        {
            return std::isalnum(character) != 0 || character == '-' || character == '_';
        });
}

std::vector<std::string> Split(std::string_view text, char separator)
{
    std::vector<std::string> fields;
    std::size_t start = 0;
    while (start <= text.size())
    {
        const std::size_t end = text.find(separator, start);
        fields.emplace_back(text.substr(start, end == std::string_view::npos
            ? text.size() - start : end - start));
        if (end == std::string_view::npos) break;
        start = end + 1;
    }
    return fields;
}

std::filesystem::path WindowSurfacePath(
    const std::filesystem::path& registry_path,
    std::string_view key)
{
    const std::string filename = registry_path.stem().string() + "." +
        std::string(key) + ".surface";
    return registry_path.parent_path() / filename;
}

std::string UrlPath(std::string_view url)
{
    std::size_t start = 0;
    const std::size_t scheme = url.find("://");
    if (scheme != std::string_view::npos)
    {
        start = url.find('/', scheme + 3);
        if (start == std::string_view::npos) return "/";
    }
    const std::size_t end = url.find_first_of("?#", start);
    return std::string(url.substr(start, end == std::string_view::npos
        ? url.size() - start : end - start));
}

std::string UrlOrigin(const std::string& url)
{
    CefURLParts parts{};
    if (!CefParseURL(url, parts)) return {};
    std::string scheme = CefString(&parts.scheme).ToString();
    std::string host = CefString(&parts.host).ToString();
    std::string port = CefString(&parts.port).ToString();
    std::transform(scheme.begin(), scheme.end(), scheme.begin(),
        [](unsigned char value) { return static_cast<char>(std::tolower(value)); });
    std::transform(host.begin(), host.end(), host.begin(),
        [](unsigned char value) { return static_cast<char>(std::tolower(value)); });
    if ((scheme != "http" && scheme != "https") || host.empty()) return {};
    if (port.empty()) port = scheme == "https" ? "443" : "80";
    return scheme + "://" + host + ":" + port;
}

/**
 * The whole desktop, which no game viewport can be larger than.
 *
 * An overlay surface is allocated once and can never be resized past that
 * allocation, so the screen it may one day have to cover - the player changing
 * resolution, or a bridge that had not reported one yet when the surface was
 * created - is reserved from the start rather than guessed from the viewport of
 * the moment. Zero when it cannot be determined, which leaves the caller's own
 * fallback in place.
 */
std::pair<std::uint32_t, std::uint32_t> DesktopSize()
{
#ifdef _WIN32
    const int width = GetSystemMetrics(SM_CXVIRTUALSCREEN);
    const int height = GetSystemMetrics(SM_CYVIRTUALSCREEN);
    if (width > 0 && height > 0)
    {
        return {static_cast<std::uint32_t>(width), static_cast<std::uint32_t>(height)};
    }
    return {static_cast<std::uint32_t>(std::max(0, GetSystemMetrics(SM_CXSCREEN))),
        static_cast<std::uint32_t>(std::max(0, GetSystemMetrics(SM_CYSCREEN)))};
#else
    return {0U, 0U};
#endif
}

void OpenExternalUrl(const std::string& url)
{
#ifdef _WIN32
    const std::wstring wide_url = CefString(url).ToWString();
    ShellExecuteW(nullptr, L"open", wide_url.c_str(), nullptr, nullptr, SW_SHOWNORMAL);
#else
    // Avoid a shell so URL characters are never interpreted as commands. The
    // short-lived first child is reaped here; the detached grandchild is
    // adopted by init after exec.
    const pid_t child = fork();
    if (child < 0)
    {
        std::cerr << "Could not fork xdg-open process.\n";
        return;
    }
    if (child == 0)
    {
        const pid_t detached = fork();
        if (detached < 0) _exit(127);
        if (detached == 0)
        {
            setsid();
            execlp("xdg-open", "xdg-open", url.c_str(), nullptr);
            _exit(127);
        }
        _exit(0);
    }
    int status{};
    while (waitpid(child, &status, 0) < 0 && errno == EINTR) {}
#endif
}

HostOptions ParseOptions(int argc, char* argv[])
{
    HostOptions options;
    if (const char* token = std::getenv("BTUI_ACCESS_TOKEN"))
    {
        options.access_token = token;
    }
    const bool show_at_start = HasArgument(argc, argv, "show-at-start");
    const std::string registry = ArgumentValue(argc, argv, "registry");
    if (!registry.empty()) options.registry_path = registry;
    const std::string cache = ArgumentValue(argc, argv, "cache-path");
    if (!cache.empty()) options.cache_path = cache;
    const std::string log = ArgumentValue(argc, argv, "log-path");
    if (!log.empty()) options.log_path = log;
    const std::string bridge_surface_root = ArgumentValue(
        argc, argv, "bridge-surface-root");

    for (const std::string& encoded : ArgumentValues(argc, argv, "window"))
    {
        const std::vector<std::string> fields = Split(encoded, '|');
        if (fields.size() != 6 || !IsValidKey(fields[0]) || fields[1].empty())
        {
            std::cerr << "Ignoring invalid --window specification: " << encoded << '\n';
            continue;
        }
        WindowOptions window;
        window.key = fields[0];
        window.url = WithCefCapability(fields[1]);
        window.width = ParseUnsigned(fields[2], window.width);
        window.height = ParseUnsigned(fields[3], window.height);
        window.x = ParseSigned(fields[4], window.x);
        window.y = ParseSigned(fields[5], window.y);
        window.surface_path = WindowSurfacePath(options.registry_path, window.key);
        window.bridge_surface_path = bridge_surface_root.empty()
            ? window.surface_path
            : std::filesystem::path(bridge_surface_root) /
                window.surface_path.filename();
        window.visible_at_start = show_at_start;
        options.windows.push_back(std::move(window));
    }

    if (options.windows.empty())
    {
        WindowOptions window;
        const std::string url = ArgumentValue(argc, argv, "url");
        const std::string surface = ArgumentValue(argc, argv, "surface");
        if (!url.empty()) window.url = url;
        if (!surface.empty()) window.surface_path = surface;
        window.bridge_surface_path = window.surface_path;
        window.url = WithCefCapability(window.url);
        window.width = ParseUnsigned(ArgumentValue(argc, argv, "width"), window.width);
        window.height = ParseUnsigned(ArgumentValue(argc, argv, "height"), window.height);
        window.x = ParseSigned(ArgumentValue(argc, argv, "x"), window.x);
        window.y = ParseSigned(ArgumentValue(argc, argv, "y"), window.y);
        window.visible_at_start = show_at_start;
        options.windows.push_back(std::move(window));
    }
    return options;
}

int CefModifiers(std::uint32_t modifiers)
{
    int result = EVENTFLAG_NONE;
    if ((modifiers & btui::protocol::ModifierShift) != 0U) result |= EVENTFLAG_SHIFT_DOWN;
    if ((modifiers & btui::protocol::ModifierControl) != 0U) result |= EVENTFLAG_CONTROL_DOWN;
    if ((modifiers & btui::protocol::ModifierAlt) != 0U) result |= EVENTFLAG_ALT_DOWN;
    if ((modifiers & btui::protocol::ModifierLeftButton) != 0U) result |= EVENTFLAG_LEFT_MOUSE_BUTTON;
    if ((modifiers & btui::protocol::ModifierMiddleButton) != 0U) result |= EVENTFLAG_MIDDLE_MOUSE_BUTTON;
    if ((modifiers & btui::protocol::ModifierRightButton) != 0U) result |= EVENTFLAG_RIGHT_MOUSE_BUTTON;
    if ((modifiers & btui::protocol::ModifierCapsLock) != 0U) result |= EVENTFLAG_CAPS_LOCK_ON;
    if ((modifiers & btui::protocol::ModifierNumLock) != 0U) result |= EVENTFLAG_NUM_LOCK_ON;
    return result;
}

cef_mouse_button_type_t CefButton(btui::protocol::MouseButton button)
{
    switch (button)
    {
    case btui::protocol::MouseButton::Middle:
        return MBT_MIDDLE;
    case btui::protocol::MouseButton::Right:
        return MBT_RIGHT;
    default:
        return MBT_LEFT;
    }
}

class HostClient;
class HostApp;

class CommandPumpTask final : public CefTask
{
public:
    explicit CommandPumpTask(HostApp* app) : app_(app) {}
    void Execute() override;

private:
    HostApp* app_{};
    IMPLEMENT_REFCOUNTING(CommandPumpTask);
};

class HostWindowCoordinator
{
public:
    using CreateHandler = std::function<void(WindowOptions)>;

    void Register(HostClient* client);
    void Unregister(HostClient* client);
    void SetCreateHandler(CreateHandler handler);
    // The game viewport as most recently published by the bridge into any
    // surface, or {0, 0} before a bridge has been in touch.
    [[nodiscard]] std::pair<std::uint32_t, std::uint32_t> ObservedViewportSize() const;
    void Request(
        std::string target,
        bool force_show,
        std::string signature,
        std::string extra_data_json,
        std::optional<WindowOptions> dynamic_window = std::nullopt);

private:
    std::vector<HostClient*> clients_;
    std::unordered_map<std::string, std::chrono::steady_clock::time_point> recent_requests_;
    CreateHandler create_handler_;
};

class RendererPageTracker
{
public:
    explicit RendererPageTracker(const std::filesystem::path& registry_path)
        : directory_(registry_path.string() + ".renderers")
    {
        std::error_code error;
        std::filesystem::remove_all(directory_, error);
        error.clear();
        std::filesystem::create_directories(directory_, error);
        if (error)
        {
            std::cerr << "Could not create BTUI renderer diagnostics directory: "
                      << error.message() << ".\n";
        }
    }

    void Record(int browser_id, unsigned long process_id, const std::string& key,
        std::string route)
    {
        CEF_REQUIRE_UI_THREAD();
        route.erase(std::remove(route.begin(), route.end(), '\r'), route.end());
        route.erase(std::remove(route.begin(), route.end(), '\n'), route.end());
        const std::filesystem::path target = EntryPath(browser_id);
        std::ofstream output(target, std::ios::trunc);
        if (!output)
        {
            std::cerr << "Could not publish BTUI renderer identity for key='"
                      << key << "'.\n";
            return;
        }
        output << process_id << '\n' << key << '\n' << route << '\n';
    }

    void Remove(int browser_id)
    {
        CEF_REQUIRE_UI_THREAD();
        std::error_code error;
        std::filesystem::remove(EntryPath(browser_id), error);
    }

private:
    [[nodiscard]] std::filesystem::path EntryPath(int browser_id) const
    {
        return directory_ / (std::to_string(browser_id) + ".txt");
    }

    std::filesystem::path directory_;
};

class InputPumpTask final : public CefTask
{
public:
    explicit InputPumpTask(CefRefPtr<HostClient> client) : client_(std::move(client)) {}
    void Execute() override;

private:
    CefRefPtr<HostClient> client_;
    IMPLEMENT_REFCOUNTING(InputPumpTask);
};

class HostClient final :
    public CefClient,
    public CefRenderHandler,
    public CefLifeSpanHandler,
    public CefLoadHandler,
    public CefDisplayHandler,
    public CefRequestHandler
{
public:
    using ClosedHandler = std::function<void(HostClient*)>;

    HostClient(
        WindowOptions options,
        std::shared_ptr<btui::SharedWindowRegistry> registry,
        std::shared_ptr<HostWindowCoordinator> coordinator,
        std::shared_ptr<RendererPageTracker> renderer_pages,
        ClosedHandler closed_handler)
        : options_(std::move(options)),
          registry_(std::move(registry)),
          coordinator_(std::move(coordinator)),
          renderer_pages_(std::move(renderer_pages)),
          closed_handler_(std::move(closed_handler)),
          allowed_origin_(UrlOrigin(options_.url))
    {
    }

    bool InitializeSurface()
    {
        std::string error;
        options_.surface_path = std::filesystem::absolute(options_.surface_path);
        // A shared surface cannot grow after creation. Reserve enough backing
        // storage for each window's largest React layout and the native 150%
        // scale control. The minimums also keep newer pages working with an
        // older cached launcher manifest.
        const double capacity_scale =
            options_.key == "inventory" || options_.key == "group"
                ? 2.0 : kMaximumWindowScale;
        std::uint32_t capacity_width = static_cast<std::uint32_t>(
            std::ceil(options_.width * capacity_scale));
        std::uint32_t capacity_height = static_cast<std::uint32_t>(
            std::ceil(options_.height * capacity_scale));
        if (options_.key == "map")
        {
            capacity_width = std::max(capacity_width, 2214u);
            capacity_height = std::max(capacity_height, 1712u);
        }
        else if (options_.key == "craft")
        {
            capacity_width = std::max(capacity_width, 1500u);
            capacity_height = std::max(capacity_height, 960u);
        }
        else if (options_.key == "inventory")
        {
            capacity_width = std::max(capacity_width, 900u);
            capacity_height = std::max(capacity_height, 1809u);
        }
        else if (options_.key == "group")
        {
            capacity_width = std::max(capacity_width, 1238u);
            capacity_height = std::max(capacity_height, 803u);
        }
        else if (options_.key == "lootroll")
        {
            capacity_width = std::max(capacity_width, 648u);
            capacity_height = std::max(capacity_height, 516u);
        }
        else if (options_.key == "menu" || options_.key == "btmenu")
        {
            capacity_width = std::max(capacity_width, 1536u);
            capacity_height = std::max(capacity_height, 1536u);
        }
        else if (options_.key == "sequences")
        {
            capacity_width = std::max(capacity_width, 1638u);
            capacity_height = std::max(capacity_height, 1134u);
        }
        else if (options_.key == "positiveeffects" || options_.key == "negativeeffects")
        {
            // These two are the only windows the player resizes by describing
            // them rather than by dragging them, and the settings go a long way
            // past the manifest size: MAX_EFFECTS_EXTENT cells on each axis at
            // MAX_EFFECTS_SCALE. That is 20 * 32px cells with 2px between them,
            // doubled - 1356 square - against a manifest of 542x100, so
            // anything above four rows used to ask for a view the surface could
            // not hold. A refused resize leaves the page laid out for a size
            // the surface never reaches, and the renderer then scales the whole
            // window down to fit the view it actually has, which is what made
            // the effect grid shrink as it was made taller. See
            // src/btui/statuseffects/effectsLayout.ts for the limits.
            capacity_width = std::max(capacity_width, 1356u);
            capacity_height = std::max(capacity_height, 1356u);
        }
        if (IsOverlay())
        {
            // An overlay spans the game viewport, so it opens at the size the
            // bridge has already published into a sibling surface, or at the
            // desktop's size before any bridge has reported one - a host
            // started without the game, or a tooltip asked for in the moment
            // between injections.
            //
            // Its capacity is the whole desktop whatever it opened at, because
            // that allocation is fixed for the life of the surface while the
            // viewport is not. A view the surface has no room for is refused,
            // and the bridge is then left stretching a frame that can never
            // grow into the screen it is drawn across: tooltips came out
            // magnified, distorted and away from what they described, for the
            // rest of the session.
            const auto [viewport_width, viewport_height] =
                coordinator_->ObservedViewportSize();
            const auto [desktop_width, desktop_height] = DesktopSize();
            const auto initial_width =
                viewport_width != 0U ? viewport_width : desktop_width;
            const auto initial_height =
                viewport_height != 0U ? viewport_height : desktop_height;
            options_.width = std::clamp(
                initial_width != 0U ? initial_width : 1920u, 640u, 3840u);
            options_.height = std::clamp(
                initial_height != 0U ? initial_height : 1080u, 480u, 2160u);
            capacity_width = std::clamp(
                std::max({viewport_width, desktop_width, options_.width}),
                640u,
                3840u);
            capacity_height = std::clamp(
                std::max({viewport_height, desktop_height, options_.height}),
                480u,
                2160u);
        }
        physical_width_ = options_.width;
        physical_height_ = options_.height;
        surface_ = btui::SharedSurface::Create(
            options_.surface_path,
            capacity_width,
            capacity_height,
            &error,
            options_.width,
            options_.height);
        if (!surface_.IsOpen())
        {
            std::cerr << "Could not create shared BTUI surface: " << error << '\n';
            return false;
        }
        surface_.SetPosition(options_.x, options_.y);
        surface_.SetVisible(options_.visible_at_start);
        window_id_ = registry_->RegisterWindow(
            options_.key, options_.bridge_surface_path, options_.surface_path);
        if (window_id_ == 0U)
        {
            std::cerr << "Could not register BTUI window '" << options_.key << "'.\n";
            return false;
        }
        coordinator_->Register(this);
        return true;
    }

    bool CreateBrowser()
    {
        CEF_REQUIRE_UI_THREAD();
        CefWindowInfo window_info;
        window_info.SetAsWindowless(kNullWindowHandle);
        CefBrowserSettings browser_settings;
        browser_settings.windowless_frame_rate = kBtuiFrameRate;
        browser_settings.background_color = CefColorSetARGB(0, 0, 0, 0);
        if (!CefBrowserHost::CreateBrowser(
                window_info, this, options_.url, browser_settings, nullptr, nullptr))
        {
            std::cerr << "CEF did not start BTUI browser '" << options_.key << "'.\n";
            registry_->UnregisterWindow(window_id_);
            window_id_ = 0;
            coordinator_->Unregister(this);
            return false;
        }
        return true;
    }

    CefRefPtr<CefRenderHandler> GetRenderHandler() override { return this; }
    CefRefPtr<CefLifeSpanHandler> GetLifeSpanHandler() override { return this; }
    CefRefPtr<CefLoadHandler> GetLoadHandler() override { return this; }
    CefRefPtr<CefDisplayHandler> GetDisplayHandler() override { return this; }
    CefRefPtr<CefRequestHandler> GetRequestHandler() override { return this; }

    bool OnBeforeBrowse(
        CefRefPtr<CefBrowser>,
        CefRefPtr<CefFrame>,
        CefRefPtr<CefRequest> request,
        bool,
        bool) override
    {
        CEF_REQUIRE_UI_THREAD();
        const std::string target = request->GetURL().ToString();
        if (!allowed_origin_.empty() && UrlOrigin(target) == allowed_origin_) return false;
        std::cerr << "Blocked cross-origin CEF navigation key='" << options_.key
                  << "' route='" << UrlPath(target) << "'.\n";
        return true;
    }

    bool OnOpenURLFromTab(
        CefRefPtr<CefBrowser>,
        CefRefPtr<CefFrame>,
        const CefString& target_url,
        CefRequestHandler::WindowOpenDisposition,
        bool) override
    {
        CEF_REQUIRE_UI_THREAD();
        std::cerr << "Blocked CEF tab navigation key='" << options_.key
                  << "' route='" << UrlPath(target_url.ToString()) << "'.\n";
        return true;
    }

    void OnRenderProcessTerminated(
        CefRefPtr<CefBrowser> browser,
        TerminationStatus status,
        int error_code,
        const CefString& error_string) override
    {
        CEF_REQUIRE_UI_THREAD();
        std::cerr << "CEF renderer terminated key='" << options_.key
                  << "' browser_id=" << (browser != nullptr ? browser->GetIdentifier() : -1)
                  << " status=" << static_cast<int>(status)
                  << " error_code=" << error_code
                  << " error='" << error_string.ToString()
                  << "' route='" << (browser != nullptr && browser->GetMainFrame() != nullptr
                        ? UrlPath(browser->GetMainFrame()->GetURL().ToString()) : "unknown")
                  << "' host_pid=" << CurrentProcessIdValue() << ".\n";
    }

    void GetViewRect(CefRefPtr<CefBrowser>, CefRect& rect) override
    {
        // CEF expects this rectangle in logical (DIP/CSS pixel) coordinates.
        // The physical backing-buffer size is controlled separately through
        // CefScreenInfo::device_scale_factor.
        rect = CefRect(0, 0, static_cast<int>(options_.width), static_cast<int>(options_.height));
    }

    bool GetScreenInfo(CefRefPtr<CefBrowser>, CefScreenInfo& screen_info) override
    {
        screen_info.device_scale_factor = device_scale_factor_;
        screen_info.depth = 32;
        screen_info.depth_per_component = 8;
        screen_info.is_monochrome = false;
#ifdef _WIN32
        // Preserve the existing Windows contract. The Windows path receives
        // physical bridge coordinates and performs its explicit DIP
        // conversion in ApplyInput.
        screen_info.rect = CefRect(
            0, 0, static_cast<int>(physical_width_), static_cast<int>(physical_height_));
#else
        // Linux CEF uses the screen rectangle as a logical/DIP rectangle. The
        // painted buffer remains physical and is represented by
        // device_scale_factor. Keeping this in the same coordinate space as
        // GetViewRect prevents a resize from changing CEF's screen mapping
        // underneath an otherwise unchanged mouse event.
        screen_info.rect = CefRect(
            0, 0, static_cast<int>(options_.width), static_cast<int>(options_.height));
#endif
        screen_info.available_rect = screen_info.rect;
        return true;
    }

    void OnPaint(
        CefRefPtr<CefBrowser>,
        PaintElementType type,
        const RectList&,
        const void* buffer,
        int width,
        int height) override
    {
        CEF_REQUIRE_UI_THREAD();
        if (type != PET_VIEW || buffer == nullptr || width <= 0 || height <= 0) return;
        const auto* bytes = static_cast<const std::uint8_t*>(buffer);
        const std::size_t byte_count = static_cast<std::size_t>(width) * height * 4U;
        if (!first_paint_logged_)
        {
            first_paint_logged_ = true;
            std::clog << "CEF first paint key='" << options_.key << "' size="
                      << width << "x" << height << ".\n";
        }
        surface_.Publish(
            std::span<const std::uint8_t>(bytes, byte_count),
            static_cast<std::uint32_t>(width),
            static_cast<std::uint32_t>(height),
            static_cast<std::uint32_t>(width) * 4U);
        last_paint_width_ = static_cast<std::uint32_t>(width);
        last_paint_height_ = static_cast<std::uint32_t>(height);
        surface_.TickHeartbeat();
    }

    void OnAfterCreated(CefRefPtr<CefBrowser> browser) override
    {
        CEF_REQUIRE_UI_THREAD();
        browser_ = browser;
        browser_->GetHost()->SetWindowlessFrameRate(kBtuiFrameRate);
        // OSR browsers need an explicit hidden-state notification. Without it,
        // a preloaded surface shown during character login can remain
        // throttled until the first mouse event wakes Chromium's compositor.
        const bool visible = surface_.GetState().visible;
        browser_->GetHost()->WasHidden(!visible);
        UpdateHiddenSince(visible);
        CefPostDelayedTask(TID_UI, new InputPumpTask(this), 2);
    }

    bool DoClose(CefRefPtr<CefBrowser>) override
    {
        CEF_REQUIRE_UI_THREAD();
        closing_ = true;
        surface_.SetKeyboardCapture(false);
        return false;
    }

    void OnBeforeClose(CefRefPtr<CefBrowser>) override
    {
        CEF_REQUIRE_UI_THREAD();
        closing_ = true;
        surface_.SetVisible(false);
        surface_.SetKeyboardCapture(false);
        if (browser_ != nullptr) renderer_pages_->Remove(browser_->GetIdentifier());
        if (window_id_ != 0U)
        {
            coordinator_->Unregister(this);
            registry_->UnregisterWindow(window_id_);
            window_id_ = 0;
        }
        browser_ = nullptr;
        hidden_lifetime_.Reset();
        if (closed_handler_) closed_handler_(this);
    }

    void OnLoadEnd(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame> frame, int) override
    {
        CEF_REQUIRE_UI_THREAD();
        if (!frame->IsMain()) return;
        std::clog << "CEF load complete key='" << options_.key << "' route='"
                  << UrlPath(frame->GetURL().ToString()) << "'.\n";
        frame->ExecuteJavaScript(R"JS(
(() => {
  if (window.__btuiInputBridgeInstalled) return;
  window.__btuiInputBridgeInstalled = true;
  const needsKeyboard = (element) => {
    if (!(element instanceof Element)) return false;
    if (element.matches('textarea,[contenteditable="true"]')) return true;
    if (!element.matches('input')) return false;
    return !['button','checkbox','color','file','hidden','image','radio','range','reset','submit']
      .includes((element.getAttribute('type') || 'text').toLowerCase());
  };
  const sync = () => window.btuiHost?.setKeyboardCapture(needsKeyboard(document.activeElement));
  window.__btuiSyncKeyboardCapture = sync;
  document.addEventListener('focusin', sync, true);
  document.addEventListener('focusout', () => setTimeout(sync, 0), true);
  window.addEventListener('blur', () => window.btuiHost?.setKeyboardCapture(false));
  sync();

  // Windowless CEF has no native browser tooltip widget, so render ordinary
  // HTML title attributes inside the surface.
  const tip = document.createElement('div');
  Object.assign(tip.style, {
    position: 'fixed', display: 'none', pointerEvents: 'none', zIndex: '2147483647',
    maxWidth: '260px', padding: '4px 7px', border: '1px solid #7b6746',
    background: 'rgba(8,8,8,.96)', color: '#eee0bc', font: '13px sans-serif',
    boxShadow: '0 2px 7px rgba(0,0,0,.8)', whiteSpace: 'normal'
  });
  document.body.appendChild(tip);
  let owner = null;
  const moveTip = (event) => {
    if (!owner) return;
    const left = Math.min(event.clientX + 12, innerWidth - tip.offsetWidth - 4);
    const top = Math.min(event.clientY + 16, innerHeight - tip.offsetHeight - 4);
    tip.style.left = Math.max(4, left) + 'px';
    tip.style.top = Math.max(4, top) + 'px';
  };
  document.addEventListener('mouseover', (event) => {
    const next = event.target instanceof Element ? event.target.closest('[title]') : null;
    const text = next?.getAttribute('title')?.trim();
    if (!text) return;
    owner = next;
    tip.textContent = text;
    tip.style.display = 'block';
    moveTip(event);
  }, true);
  document.addEventListener('mousemove', moveTip, true);
  document.addEventListener('mouseout', (event) => {
    if (!owner || (event.relatedTarget instanceof Node && owner.contains(event.relatedTarget))) return;
    owner = null;
    tip.style.display = 'none';
  }, true);
})();
)JS", frame->GetURL(), 0);
        load_complete_ = true;
        // A fresh page has not seen the visible window list yet.
        published_visible_windows_.clear();
        if (!pending_extra_data_json_.empty()) ApplyExtraData();
        PollHostState(true);
    }

    void OnLoadStart(
        CefRefPtr<CefBrowser>,
        CefRefPtr<CefFrame> frame,
        TransitionType) override
    {
        CEF_REQUIRE_UI_THREAD();
        if (frame->IsMain())
        {
            std::clog << "CEF load start key='" << options_.key << "' route='"
                      << UrlPath(frame->GetURL().ToString()) << "'.\n";
        }
    }

    void OnLoadError(
        CefRefPtr<CefBrowser>,
        CefRefPtr<CefFrame> frame,
        ErrorCode error_code,
        const CefString& error_text,
        const CefString& failed_url) override
    {
        CEF_REQUIRE_UI_THREAD();
        if (!frame->IsMain()) return;
        std::cerr << "CEF load error key='" << options_.key << "' route='"
                  << UrlPath(failed_url.ToString()) << "' code="
                  << static_cast<int>(error_code) << " text='"
                  << error_text.ToString() << "'.\n";
    }

    bool OnConsoleMessage(
        CefRefPtr<CefBrowser>,
        cef_log_severity_t,
        const CefString& message,
        const CefString& source,
        int line) override
    {
        std::cerr << "CEF console key='" << options_.key << "' source='"
                  << UrlPath(source.ToString()) << ":" << line << "' message='"
                  << message.ToString() << "'.\n";
        return false;
    }

    bool OnProcessMessageReceived(
        CefRefPtr<CefBrowser> browser,
        CefRefPtr<CefFrame>,
        CefProcessId source_process,
        CefRefPtr<CefProcessMessage> message) override
    {
        CEF_REQUIRE_UI_THREAD();
        if (source_process != PID_RENDERER)
        {
            return false;
        }
        if (message->GetName() == kRendererIdentityMessage && browser != nullptr)
        {
            CefRefPtr<CefListValue> arguments = message->GetArgumentList();
            const unsigned long renderer_pid = std::strtoul(
                arguments->GetString(0).ToString().c_str(), nullptr, 10);
            renderer_pages_->Record(
                browser->GetIdentifier(), renderer_pid, options_.key,
                UrlPath(arguments->GetString(1).ToString()));
            return true;
        }
        if (message->GetName() == kChatValidationMessage)
        {
            if (options_.key != "overlay-tooltip") return true;
            const auto args = message->GetArgumentList();
            registry_->PublishNativeChatHover(args->GetString(0).ToString(), args->GetInt(1), 0,
                args->GetBool(2) ? 1U : 0U, 0, btui::protocol::WindowCommandType::NativeChatResolved);
            return true;
        }
        if (message->GetName() == kChatInsertMessage)
        {
            const auto args = message->GetArgumentList();
            const auto text = args->GetString(0).ToString();
            if (text.size() > 160 || text.empty() || text.front() != '[' || text.back() != ']') return true;
            for (unsigned char c : text) if (c < 32 || c > 126) return true;
            registry_->PublishNativeChatHover(text, args->GetBool(1) ? 1 : 0, args->GetInt(2), 0, 0,
                btui::protocol::WindowCommandType::ChatLinkInsert);
            return true;
        }
        if (message->GetName() == kKeyboardCaptureMessage)
        {
            const bool capture = message->GetArgumentList()->GetBool(0);
            // The DOM focus notification can beat the queued native Focus
            // event. Preserve the renderer's request; the bridge only honors
            // capture for the registry's currently focused surface.
            surface_.SetKeyboardCapture(capture);
            return true;
        }
        if (message->GetName() == kStartDraggingMessage)
        {
            surface_.RequestWindowDrag();
            return true;
        }
        if (message->GetName() == kCenterWindowXMessage)
        {
            surface_.RequestCenterX();
            return true;
        }
        if (message->GetName() == kWindowPositionMessage)
        {
            CefRefPtr<CefListValue> arguments = message->GetArgumentList();
            surface_.RequestWindowPosition(
                arguments->GetInt(0), arguments->GetInt(1));
            return true;
        }
        if (message->GetName() == kWindowAnchorMessage)
        {
            const auto anchor = static_cast<std::uint32_t>(
                message->GetArgumentList()->GetInt(0));
            surface_.SetWindowAnchor(
                btui::protocol::IsWindowAnchor(anchor)
                    ? static_cast<btui::protocol::WindowAnchor>(anchor)
                    : btui::protocol::WindowAnchor::None);
            return true;
        }
        if (message->GetName() == kWindowVisibilityMessage)
        {
            SetVisible(message->GetArgumentList()->GetBool(0));
            return true;
        }
        if (message->GetName() == kWindowRequestMessage)
        {
            CefRefPtr<CefListValue> arguments = message->GetArgumentList();
            std::optional<WindowOptions> dynamic_window;
            if (arguments->GetSize() >= 8 && arguments->GetString(3).length() > 0)
            {
                dynamic_window = WindowOptions{
                    .key = arguments->GetString(3).ToString(),
                    .url = WithCefCapability(arguments->GetString(0).ToString()),
                    .surface_path = {},
                    .width = static_cast<std::uint32_t>(arguments->GetInt(4)),
                    .height = static_cast<std::uint32_t>(arguments->GetInt(5)),
                    .x = arguments->GetInt(6),
                    .y = arguments->GetInt(7),
                    .visible_at_start = false,
                };
                dynamic_window->surface_path = WindowSurfacePath(
                    registry_->Path(), dynamic_window->key);
                // JavaScript-created windows share the same surface with the
                // game bridge. WindowOptions otherwise retains its default
                // bridge path (btui-mvp.surface in the process working
                // directory), so the host paints successfully but the bridge
                // registers and tries to open a nonexistent file.
                dynamic_window->bridge_surface_path = dynamic_window->surface_path;
            }
            coordinator_->Request(
                arguments->GetString(0), arguments->GetBool(1), arguments->GetString(2),
                arguments->GetSize() >= 9
                    ? arguments->GetString(8).ToString() : "null",
                std::move(dynamic_window));
            return true;
        }
        if (message->GetName() == kWindowResizeMessage)
        {
            const int width = message->GetArgumentList()->GetInt(0);
            const int height = message->GetArgumentList()->GetInt(1);
            ResizeLogical(width, height);
            return true;
        }
        if (message->GetName() == kWindowResetSizeMessage)
        {
            ResetSizeToBase();
            return true;
        }
        if (message->GetName() == kOpenExternalMessage)
        {
            const std::string url = message->GetArgumentList()->GetString(0).ToString();
            if (url.rfind("https://", 0) == 0 || url.rfind("http://", 0) == 0)
            {
                OpenExternalUrl(url);
            }
            return true;
        }
        return false;
    }

    bool PumpInput()
    {
        CEF_REQUIRE_UI_THREAD();
        if (closing_ || browser_ == nullptr) return false;
        const auto now = std::chrono::steady_clock::now();
        PumpResizeRepaint(now);
        const bool resize_pending = surface_.GetState().requested_view_sequence !=
            resize_generation_;
        if (now >= next_host_state_poll_ || resize_pending)
        {
            // This is a liveness signal, not a paint counter. Chromium can
            // stop painting a hidden or unchanged OSR browser while its host
            // remains perfectly healthy.
            surface_.TickHeartbeat();
            PollHostState(false);
            // Normal state is deliberately polled slowly because this is a
            // liveness check. During a native corner drag, however, the bridge
            // publishes a coalesced stream of view sizes and the host should
            // consume those at frame cadence instead of making the window
            // visibly trail the pointer by 100ms.
            const bool resize_still_pending =
                surface_.GetState().requested_view_sequence != resize_generation_;
            next_host_state_poll_ = now + (resize_still_pending
                ? std::chrono::milliseconds(16)
                : std::chrono::milliseconds(100));
        }
        if (!KeepsBrowserWhileHidden() && hidden_lifetime_.ShouldClose(now))
        {
            std::clog << "Closing hidden BTUI browser key='" << options_.key
                      << "' after five minutes.\n";
            closing_ = true;
            browser_->GetHost()->CloseBrowser(true);
            return false;
        }
        btui::protocol::InputEvent event{};
        int processed = 0;
        while (processed < 128 && surface_.PopInput(event))
        {
            ApplyInput(event);
            ++processed;
        }
        return true;
    }

    const std::string& Key() const { return options_.key; }
    std::string RoutePath() const { return UrlPath(options_.url); }
    bool IsVisible() const { return surface_.GetState().visible; }

    // Tell the page which windows are on screen (a JSON array of manifest
    // keys), so a page such as the help guide can offer "Hide" for a window
    // that is already up. Sent only when the list changes for this page.
    void PublishVisibleWindows(const std::string& keys_json)
    {
        CEF_REQUIRE_UI_THREAD();
        if (!load_complete_ || browser_ == nullptr ||
            keys_json == published_visible_windows_)
        {
            return;
        }
        published_visible_windows_ = keys_json;
        CefRefPtr<CefFrame> frame = browser_->GetMainFrame();
        frame->ExecuteJavaScript(
            "window.__btuiVisibleWindows=" + keys_json +
                ";window.dispatchEvent(new CustomEvent('btui-visible-windows',"
                "{detail:window.__btuiVisibleWindows}))",
            frame->GetURL(),
            0);
    }
    btui::SurfaceState SurfaceSnapshot() const { return surface_.GetState(); }
    bool IsClosing() const { return closing_; }

    // A screen-sized, click-through surface drawn above every window. The
    // bridge recognises the same key prefix and is what pins it to the origin
    // and sizes it to the viewport.
    bool IsOverlay() const { return options_.key.rfind("overlay-", 0) == 0; }

    bool KeepsBrowserWhileHidden() const
    {
        return options_.key == "map" || options_.key == "craft";
    }

    void SetVisible(bool visible)
    {
        CEF_REQUIRE_UI_THREAD();
        surface_.SetVisible(visible);
        if (browser_ != nullptr) browser_->GetHost()->WasHidden(!visible);
        UpdateHiddenSince(visible);
        if (visible)
        {
            registry_->RaiseWindow(window_id_);
            if (browser_ != nullptr) browser_->GetHost()->Invalidate(PET_VIEW);
            return;
        }

        input_focused_ = false;
        surface_.SetKeyboardCapture(false);
        if (browser_ != nullptr) browser_->GetHost()->SetFocus(false);
        if (registry_->FocusedWindowId() == window_id_) registry_->SetFocusedWindow(0U);
    }

    void ResizeLogical(int width, int height)
    {
        CEF_REQUIRE_UI_THREAD();
        if (width <= 0 || height <= 0 || width > 8192 || height > 8192) return;
        const auto logical_width = static_cast<std::uint32_t>(width);
        const auto logical_height = static_cast<std::uint32_t>(height);
        const auto view_width = static_cast<std::uint32_t>(
            std::max(1.0F, std::round(logical_width * device_scale_factor_)));
        const auto view_height = static_cast<std::uint32_t>(
            std::max(1.0F, std::round(logical_height * device_scale_factor_)));
        if (!surface_.SetBaseSize(
                logical_width, logical_height, view_width, view_height)) return;
        options_.width = logical_width;
        options_.height = logical_height;
        physical_width_ = view_width;
        physical_height_ = view_height;
        resize_generation_ = surface_.GetState().requested_view_sequence;
        if (browser_ != nullptr)
        {
            // A logical layout change (notably toggling the map quest panel)
            // must produce a correctly sized frame immediately. Otherwise the
            // game bridge briefly stretches the previous frame and CEF may not
            // repaint until the next mouse event.
            browser_->GetHost()->NotifyScreenInfoChanged();
            browser_->GetHost()->WasResized();
            browser_->GetHost()->Invalidate(PET_VIEW);
            AwaitPaintAtViewSize();
        }
    }

    /**
     * Draw this window at the size its layout was designed for again.
     *
     * In game a window's size is the scale the bridge paints its surface at,
     * not anything the page holds: the CSS viewport stays the layout's own size
     * whatever the player drags the corner to. So resetting it is asking for the
     * view to be the base size once more, and the bridge puts the window back on
     * its next pass exactly as it does for a double-click on the corner grip.
     *
     * The base size is untouched - this is the same layout, drawn unscaled.
     */
    void ResetSizeToBase()
    {
        CEF_REQUIRE_UI_THREAD();
        // An overlay is the screen rather than a window, so it has no scale of
        // its own to put back.
        if (IsOverlay()) return;
        if (options_.width == 0U || options_.height == 0U) return;
        if (!surface_.SetBaseSize(
                options_.width, options_.height, options_.width, options_.height))
            return;
        physical_width_ = options_.width;
        physical_height_ = options_.height;
        device_scale_factor_ = 1.0F;
        resize_generation_ = surface_.GetState().requested_view_sequence;
        if (browser_ != nullptr)
        {
            browser_->GetHost()->NotifyScreenInfoChanged();
            browser_->GetHost()->WasResized();
            browser_->GetHost()->Invalidate(PET_VIEW);
            AwaitPaintAtViewSize();
        }
    }

    void SendChatValidation(const std::string& json)
    {
        CEF_REQUIRE_UI_THREAD();
        // Validation must not replace the retained hover while Chromium loads.
        // Unready pages are retried by the bridge's bounded validation cache.
        if (!load_complete_ || browser_ == nullptr) return;
        const auto literal = JavaScriptStringLiteral(json);
        browser_->GetMainFrame()->ExecuteJavaScript(
            "window.dispatchEvent(new CustomEvent('btui-window-extra-data',{detail:JSON.parse(" +
            literal + ")}))", browser_->GetMainFrame()->GetURL(), 0);
    }

    void SetExtraData(std::string extra_data_json)
    {
        CEF_REQUIRE_UI_THREAD();
        pending_extra_data_json_ = extra_data_json.empty() ? "null" : std::move(extra_data_json);
        if (load_complete_) ApplyExtraData();
    }

private:
    void UpdateHiddenSince(bool visible)
    {
        hidden_lifetime_.Observe(visible);
    }

    /**
     * Chase a resize until the page has actually painted at the new size.
     *
     * Chromium can take a resize without producing a frame for it. The
     * invalidate issued alongside WasResized is applied to the view being
     * replaced, and if nothing on the page has changed - an effect grid whose
     * cells only moved, a panel that gained empty space - no damage follows the
     * new view, so no OnPaint does either. The game bridge is then left holding
     * a frame of the old size to stretch across the new rectangle, and it stays
     * that way until something unrelated makes the page repaint. Toggling any
     * visible setting used to be what fixed it.
     *
     * So the size that was asked for is remembered, and the resize re-issued
     * until a frame of that size arrives. Attempts are bounded: a page that
     * never paints at the requested size is a page with a problem this cannot
     * solve, and it must not be nudged forever.
     */
    void PumpResizeRepaint(std::chrono::steady_clock::time_point now)
    {
        static constexpr auto kInterval = std::chrono::milliseconds(32);
        static constexpr int kMaxAttempts = 16;

        if (awaited_paint_width_ == 0U || browser_ == nullptr) return;
        if (last_paint_width_ == awaited_paint_width_ &&
            last_paint_height_ == awaited_paint_height_)
        {
            awaited_paint_width_ = 0U;
            awaited_paint_height_ = 0U;
            return;
        }
        // A hidden browser is not painting by design. Leave the resize
        // outstanding: it is chased again when the surface comes back, which
        // is also when a stale frame would start being drawn.
        if (!observed_visible_) return;
        if (now < next_resize_repaint_) return;
        if (resize_repaint_attempts_ >= kMaxAttempts)
        {
            awaited_paint_width_ = 0U;
            awaited_paint_height_ = 0U;
            return;
        }
        ++resize_repaint_attempts_;
        next_resize_repaint_ = now + kInterval;
        browser_->GetHost()->WasResized();
        browser_->GetHost()->Invalidate(PET_VIEW);
    }

    // Start waiting for a frame at the view size just requested.
    void AwaitPaintAtViewSize()
    {
        awaited_paint_width_ = physical_width_;
        awaited_paint_height_ = physical_height_;
        resize_repaint_attempts_ = 0;
        next_resize_repaint_ =
            std::chrono::steady_clock::now() + std::chrono::milliseconds(32);
    }

    void ApplyExtraData()
    {
        if (browser_ == nullptr || pending_extra_data_json_.empty()) return;
        const std::string literal = JavaScriptStringLiteral(pending_extra_data_json_);
        const std::string script =
            "(()=>{const payload=JSON.parse(" + literal +
            ");window.__btuiWindowExtraData=payload;if(payload==null){localStorage.removeItem('WindowExtraData')}else{localStorage.setItem('WindowExtraData',JSON.stringify(payload))}window.dispatchEvent(new CustomEvent('btui-window-extra-data',{detail:payload}))})()";
        browser_->GetMainFrame()->ExecuteJavaScript(
            script, browser_->GetMainFrame()->GetURL(), 0);
        pending_extra_data_json_.clear();
    }

    void PollHostState(bool force)
    {
        CEF_REQUIRE_UI_THREAD();
        if (!load_complete_ || browser_ == nullptr) return;

        const btui::AccessTokenState auth = registry_->GetAccessToken();
        if (force || auth.generation != auth_generation_)
        {
            CefRefPtr<CefProcessMessage> message =
                CefProcessMessage::Create(kAccessTokenChangedMessage);
            message->GetArgumentList()->SetString(0, auth.token);
            browser_->GetMainFrame()->SendProcessMessage(PID_RENDERER, message);
            auth_generation_ = auth.generation;
        }

        const btui::SurfaceState surface_state = surface_.GetState();

        // Visibility is settled before the view size, and a surface that has
        // just come back is resized again whether or not its requested size
        // changed. An external show arrives as one command that both sets the
        // visible bit and republishes the view size, so both land in the same
        // poll; Chromium defers a resize issued against a browser it still
        // believes is hidden, and nothing re-applies it once the browser wakes.
        // The window then draws from a renderer laid out at the previous view
        // size while the scale factor input is divided by here has already
        // moved on - a window that looks right but answers no click.
        const bool visible = surface_state.visible;
        const bool became_visible =
            visible && (!visibility_initialized_ || !observed_visible_);
        if (force || !visibility_initialized_ || visible != observed_visible_)
        {
            // window_control changes visibility through shared memory, so this
            // polling path must wake/suspend Chromium just like SetVisible().
            // Without it, a surface shown on character login stays throttled
            // until mouse input happens to wake the OSR compositor.
            browser_->GetHost()->WasHidden(!visible);
            browser_->GetMainFrame()->ExecuteJavaScript(
                visible
                    ? "window.dispatchEvent(new CustomEvent('btui-window-visibility-changed',{detail:{visible:true}}))"
                    : "window.dispatchEvent(new CustomEvent('btui-window-visibility-changed',{detail:{visible:false}}))",
                browser_->GetMainFrame()->GetURL(),
                0);
            observed_visible_ = visible;
            visibility_initialized_ = true;
            UpdateHiddenSince(visible);
        }

        if (surface_state.requested_view_width != 0U &&
            surface_state.requested_view_height != 0U &&
            (force || became_visible ||
                surface_state.requested_view_sequence != resize_generation_))
        {
            physical_width_ = surface_state.requested_view_width;
            physical_height_ = surface_state.requested_view_height;
            if (IsOverlay())
            {
                // An overlay is not a window scaled to fit a frame; it is the
                // screen. Its CSS pixels are the game's pixels, so a tooltip
                // placed at a viewport coordinate lands there exactly.
                options_.width = physical_width_;
                options_.height = physical_height_;
                device_scale_factor_ = 1.0F;
            }
            else
            {
                const float width_scale = static_cast<float>(physical_width_) /
                    static_cast<float>(options_.width);
                const float height_scale = static_cast<float>(physical_height_) /
                    static_cast<float>(options_.height);
                device_scale_factor_ = std::min(width_scale, height_scale);
            }
            browser_->GetHost()->NotifyScreenInfoChanged();
            browser_->GetHost()->WasResized();
            browser_->GetHost()->Invalidate(PET_VIEW);
            AwaitPaintAtViewSize();
            resize_generation_ = surface_state.requested_view_sequence;
        }
        else if (became_visible)
        {
            browser_->GetHost()->Invalidate(PET_VIEW);
        }

        PublishSurfaceGeometry(surface_state, force);
    }

    /**
     * Tell the page where on the game screen it is being drawn.
     *
     * A CEF surface has no equivalent of a window's screen position: the page
     * only ever sees client coordinates. Anything that has to be placed against
     * the whole screen rather than against this window - a tooltip drawn in the
     * overlay so it is not clipped by the frame it was hovered in - needs both
     * this origin and the viewport to work in.
     *
     * Pushed on change rather than offered as a callable binding because a
     * binding would have to answer synchronously from the renderer process,
     * which cannot read the shared surface.
     */
    void PublishSurfaceGeometry(const btui::SurfaceState& state, bool force)
    {
        const bool changed = state.x != observed_geometry_.x ||
            state.y != observed_geometry_.y ||
            state.viewport_width != observed_geometry_.viewport_width ||
            state.viewport_height != observed_geometry_.viewport_height ||
            physical_width_ != observed_geometry_.width ||
            physical_height_ != observed_geometry_.height;
        if (!force && !changed) return;

        observed_geometry_ = {
            state.x,
            state.y,
            physical_width_,
            physical_height_,
            state.viewport_width,
            state.viewport_height,
        };
        const std::string detail = "{x:" + std::to_string(observed_geometry_.x) +
            ",y:" + std::to_string(observed_geometry_.y) +
            ",width:" + std::to_string(observed_geometry_.width) +
            ",height:" + std::to_string(observed_geometry_.height) +
            ",viewportWidth:" + std::to_string(observed_geometry_.viewport_width) +
            ",viewportHeight:" + std::to_string(observed_geometry_.viewport_height) + "}";
        browser_->GetMainFrame()->ExecuteJavaScript(
            "(()=>{const detail=" + detail +
                ";window.__btuiSurfaceGeometry=detail;"
                "window.dispatchEvent(new CustomEvent('btui-surface-geometry',{detail}))})()",
            browser_->GetMainFrame()->GetURL(),
            0);
    }

    void ApplyInput(const btui::protocol::InputEvent& event)
    {
        CefRefPtr<CefBrowserHost> host = browser_->GetHost();
        CefMouseEvent mouse{};
#ifdef _WIN32
        // The native Windows bridge publishes physical pixels. Keep that
        // contract unchanged; CEF mouse events use the logical coordinates
        // returned by GetViewRect.
        mouse.x = static_cast<int>(static_cast<float>(event.x) / device_scale_factor_);
        mouse.y = static_cast<int>(static_cast<float>(event.y) / device_scale_factor_);
#else
        // On Linux the bridge is a Win32 process under Wine and publishes
        // logical/DIP coordinates directly. Do not divide them by the
        // current device scale: during a resize that scale can already be
        // updated while the displayed frame is still from the old generation.
        mouse.x = event.x;
        mouse.y = event.y;
#endif
        mouse.modifiers = CefModifiers(event.modifiers);

        switch (event.type)
        {
        case btui::protocol::InputEventType::MouseMove:
            host->SendMouseMoveEvent(mouse, false);
            break;
        case btui::protocol::InputEventType::MouseLeave:
            host->SendMouseMoveEvent(mouse, true);
            break;
        case btui::protocol::InputEventType::MouseDown:
            host->SendMouseClickEvent(
                mouse, CefButton(event.button), false, std::max(1U, event.click_count));
            break;
        case btui::protocol::InputEventType::MouseUp:
            host->SendMouseClickEvent(
                mouse, CefButton(event.button), true, std::max(1U, event.click_count));
            break;
        case btui::protocol::InputEventType::MouseWheel:
            host->SendMouseWheelEvent(mouse, event.delta_x, event.delta_y);
            break;
        case btui::protocol::InputEventType::KeyDown:
        case btui::protocol::InputEventType::KeyUp:
        case btui::protocol::InputEventType::Character:
        {
            CefKeyEvent key{};
            key.modifiers = CefModifiers(event.modifiers);
            key.windows_key_code = static_cast<int>(event.key_code);
            key.native_key_code = static_cast<int>(event.scan_code);
            if (event.type == btui::protocol::InputEventType::Character)
            {
                key.type = KEYEVENT_CHAR;
                key.character = static_cast<char16_t>(event.character);
                key.unmodified_character = key.character;
                key.windows_key_code = static_cast<int>(event.character);
            }
            else
            {
                key.type = event.type == btui::protocol::InputEventType::KeyDown
                    ? KEYEVENT_RAWKEYDOWN
                    : KEYEVENT_KEYUP;
            }
            host->SendKeyEvent(key);
            break;
        }
        case btui::protocol::InputEventType::Focus:
            input_focused_ = event.focused != 0U;
            host->SetFocus(input_focused_);
            if (!input_focused_)
            {
                surface_.SetKeyboardCapture(false);
            }
            else
            {
                browser_->GetMainFrame()->ExecuteJavaScript(
                    "window.__btuiSyncKeyboardCapture?.()",
                    browser_->GetMainFrame()->GetURL(),
                    0);
            }
            break;
        default:
            break;
        }
    }

    WindowOptions options_;
    std::shared_ptr<btui::SharedWindowRegistry> registry_;
    std::shared_ptr<HostWindowCoordinator> coordinator_;
    std::shared_ptr<RendererPageTracker> renderer_pages_;
    ClosedHandler closed_handler_;
    std::string allowed_origin_;
    btui::SharedSurface surface_;
    CefRefPtr<CefBrowser> browser_;
    std::uint32_t window_id_{};
    bool closing_{};
    bool input_focused_{};
    bool load_complete_{};
    std::string published_visible_windows_;
    bool first_paint_logged_{};
    bool visibility_initialized_{};
    bool observed_visible_{};
    std::uint32_t auth_generation_{};
    std::uint32_t resize_generation_{};
    std::uint32_t physical_width_{};
    std::uint32_t physical_height_{};
    struct SurfaceGeometry
    {
        std::int32_t x{-1};
        std::int32_t y{-1};
        std::uint32_t width{};
        std::uint32_t height{};
        std::uint32_t viewport_width{};
        std::uint32_t viewport_height{};
    };
    SurfaceGeometry observed_geometry_{};
    float device_scale_factor_{1.0F};
    std::string pending_extra_data_json_;
    std::chrono::steady_clock::time_point next_host_state_poll_{};
    btui::HiddenBrowserLifetime hidden_lifetime_;
    // The size of the last frame handed to the surface, and the size a resize
    // is still waiting to see. See PumpResizeRepaint.
    std::uint32_t last_paint_width_{};
    std::uint32_t last_paint_height_{};
    std::uint32_t awaited_paint_width_{};
    std::uint32_t awaited_paint_height_{};
    int resize_repaint_attempts_{};
    std::chrono::steady_clock::time_point next_resize_repaint_{};

    IMPLEMENT_REFCOUNTING(HostClient);
};

void HostWindowCoordinator::Register(HostClient* client)
{
    CEF_REQUIRE_UI_THREAD();
    if (client != nullptr) clients_.push_back(client);
}

void HostWindowCoordinator::Unregister(HostClient* client)
{
    CEF_REQUIRE_UI_THREAD();
    clients_.erase(std::remove(clients_.begin(), clients_.end(), client), clients_.end());
}

void HostWindowCoordinator::SetCreateHandler(CreateHandler handler)
{
    CEF_REQUIRE_UI_THREAD();
    create_handler_ = std::move(handler);
}

std::pair<std::uint32_t, std::uint32_t> HostWindowCoordinator::ObservedViewportSize() const
{
    CEF_REQUIRE_UI_THREAD();
    for (const HostClient* client : clients_)
    {
        if (client == nullptr) continue;
        const btui::SurfaceState state = client->SurfaceSnapshot();
        if (state.viewport_width != 0U && state.viewport_height != 0U)
        {
            return {state.viewport_width, state.viewport_height};
        }
    }
    return {0U, 0U};
}

void HostWindowCoordinator::Request(
    std::string target,
    bool force_show,
    std::string signature,
    std::string extra_data_json,
    std::optional<WindowOptions> dynamic_window)
{
    CEF_REQUIRE_UI_THREAD();
    // The renderer sends an absolute URL so a window can also be created on
    // demand. Existing clients expose only their pathname, however, so compare
    // like-for-like. Without this normalization menu clicks miss every
    // pre-registered window and the attempted duplicate surface cannot open.
    const std::string target_path = UrlPath(target);
    const auto now = std::chrono::steady_clock::now();
    if (signature.empty())
    {
        signature = target + (force_show ? "|show" : "|toggle");
    }
    for (auto entry = recent_requests_.begin(); entry != recent_requests_.end();)
    {
        if (now - entry->second >= std::chrono::milliseconds(500))
        {
            entry = recent_requests_.erase(entry);
        }
        else
        {
            ++entry;
        }
    }
    if (recent_requests_.contains(signature))
    {
        return;
    }
    recent_requests_.emplace(std::move(signature), now);

    const std::string target_key = dynamic_window ? dynamic_window->key : "";
    const auto match = std::find_if(clients_.begin(), clients_.end(), [&](HostClient* client)
    {
        return (!target_key.empty() && client->Key() == target_key) ||
            client->Key() == target || client->RoutePath() == target_path;
    });
    if (match == clients_.end())
    {
        if (dynamic_window && create_handler_)
        {
            const std::string dynamic_key = dynamic_window->key;
            create_handler_(std::move(*dynamic_window));
            const auto created = std::find_if(clients_.begin(), clients_.end(),
                [&](HostClient* client) { return client->Key() == dynamic_key; });
            if (created != clients_.end())
            {
                (*created)->SetExtraData(std::move(extra_data_json));
                // A toggle request for a window that does not exist yet is
                // necessarily its first "show". Creating it hidden makes the
                // player click once to create and a second time to reveal it.
                (*created)->SetVisible(true);
            }
            return;
        }
        std::cerr << "No BTUI CEF window matches '" << target << "'.\n";
        return;
    }

    HostClient* client = *match;
    client->SetExtraData(std::move(extra_data_json));
    client->SetVisible(force_show || !client->IsVisible());
}

void InputPumpTask::Execute()
{
    CEF_REQUIRE_UI_THREAD();
    if (client_->PumpInput())
    {
        // Hidden preloaded surfaces do not need a high-frequency input poll,
        // but they still need an occasional host-state poll to notice when
        // the bridge shows them. Keeping those browsers at the visible rate
        // needlessly competes with the active surface's compositor and input
        // work on the same CEF UI thread.
        const int delay_ms = client_->IsVisible() ? 2 : 32;
        CefPostDelayedTask(TID_UI, new InputPumpTask(client_), delay_ms);
    }
}

class KeyboardCaptureV8Handler final : public CefV8Handler
{
public:
    bool Execute(
        const CefString& name,
        CefRefPtr<CefV8Value>,
        const CefV8ValueList& arguments,
        CefRefPtr<CefV8Value>& retval,
        CefString& exception) override
    {
        CEF_REQUIRE_RENDERER_THREAD();
        if (name != "setKeyboardCapture" || arguments.size() != 1 || !arguments[0]->IsBool())
        {
            exception = "setKeyboardCapture expects one boolean";
            return true;
        }
        CefRefPtr<CefV8Context> context = CefV8Context::GetCurrentContext();
        if (context == nullptr || context->GetFrame() == nullptr)
        {
            exception = "BTUI has no active CEF frame";
            return true;
        }
        CefRefPtr<CefProcessMessage> message = CefProcessMessage::Create(kKeyboardCaptureMessage);
        message->GetArgumentList()->SetBool(0, arguments[0]->GetBoolValue());
        context->GetFrame()->SendProcessMessage(PID_BROWSER, message);
        retval = CefV8Value::CreateBool(true);
        return true;
    }

private:
    IMPLEMENT_REFCOUNTING(KeyboardCaptureV8Handler);
};

class StartDraggingV8Handler final : public CefV8Handler
{
public:
    bool Execute(
        const CefString& name,
        CefRefPtr<CefV8Value>,
        const CefV8ValueList& arguments,
        CefRefPtr<CefV8Value>& retval,
        CefString& exception) override
    {
        CEF_REQUIRE_RENDERER_THREAD();
        if (name != "startDragging" || !arguments.empty())
        {
            exception = "startDragging expects no arguments";
            return true;
        }
        CefRefPtr<CefV8Context> context = CefV8Context::GetCurrentContext();
        if (context == nullptr || context->GetFrame() == nullptr)
        {
            exception = "BTUI has no active CEF frame";
            return true;
        }
        CefRefPtr<CefProcessMessage> message = CefProcessMessage::Create(kStartDraggingMessage);
        context->GetFrame()->SendProcessMessage(PID_BROWSER, message);
        retval = CefV8Value::CreateBool(true);
        return true;
    }

private:
    IMPLEMENT_REFCOUNTING(StartDraggingV8Handler);
};

class CenterWindowXV8Handler final : public CefV8Handler
{
public:
    bool Execute(
        const CefString& name,
        CefRefPtr<CefV8Value>,
        const CefV8ValueList& arguments,
        CefRefPtr<CefV8Value>& retval,
        CefString& exception) override
    {
        CEF_REQUIRE_RENDERER_THREAD();
        if (name != "centerWindowX" || !arguments.empty())
        {
            exception = "centerWindowX expects no arguments";
            return true;
        }
        CefRefPtr<CefV8Context> context = CefV8Context::GetCurrentContext();
        if (context == nullptr || context->GetFrame() == nullptr)
        {
            exception = "BTUI has no active CEF frame";
            return true;
        }
        context->GetFrame()->SendProcessMessage(
            PID_BROWSER, CefProcessMessage::Create(kCenterWindowXMessage));
        retval = CefV8Value::CreateBool(true);
        return true;
    }

private:
    IMPLEMENT_REFCOUNTING(CenterWindowXV8Handler);
};

class WindowResetSizeV8Handler final : public CefV8Handler
{
public:
    bool Execute(
        const CefString& name,
        CefRefPtr<CefV8Value>,
        const CefV8ValueList& arguments,
        CefRefPtr<CefV8Value>& retval,
        CefString& exception) override
    {
        CEF_REQUIRE_RENDERER_THREAD();
        if (name != "resetWindowSize" || !arguments.empty())
        {
            exception = "resetWindowSize expects no arguments";
            return true;
        }
        CefRefPtr<CefV8Context> context = CefV8Context::GetCurrentContext();
        if (context == nullptr || context->GetFrame() == nullptr)
        {
            exception = "BTUI has no active CEF frame";
            return true;
        }
        context->GetFrame()->SendProcessMessage(
            PID_BROWSER, CefProcessMessage::Create(kWindowResetSizeMessage));
        retval = CefV8Value::CreateBool(true);
        return true;
    }

private:
    IMPLEMENT_REFCOUNTING(WindowResetSizeV8Handler);
};

class WindowPositionV8Handler final : public CefV8Handler
{
public:
    bool Execute(
        const CefString& name,
        CefRefPtr<CefV8Value>,
        const CefV8ValueList& arguments,
        CefRefPtr<CefV8Value>& retval,
        CefString& exception) override
    {
        CEF_REQUIRE_RENDERER_THREAD();
        if (name != "setWindowPosition" || arguments.size() != 2 ||
            !arguments[0]->IsInt() || !arguments[1]->IsInt())
        {
            exception = "setWindowPosition expects integer x and y";
            return true;
        }
        CefRefPtr<CefV8Context> context = CefV8Context::GetCurrentContext();
        if (context == nullptr || context->GetFrame() == nullptr)
        {
            exception = "BTUI has no active CEF frame";
            return true;
        }
        CefRefPtr<CefProcessMessage> message =
            CefProcessMessage::Create(kWindowPositionMessage);
        message->GetArgumentList()->SetInt(0, arguments[0]->GetIntValue());
        message->GetArgumentList()->SetInt(1, arguments[1]->GetIntValue());
        context->GetFrame()->SendProcessMessage(PID_BROWSER, message);
        retval = CefV8Value::CreateBool(true);
        return true;
    }

private:
    IMPLEMENT_REFCOUNTING(WindowPositionV8Handler);
};

class WindowAnchorV8Handler final : public CefV8Handler
{
public:
    bool Execute(
        const CefString& name,
        CefRefPtr<CefV8Value>,
        const CefV8ValueList& arguments,
        CefRefPtr<CefV8Value>& retval,
        CefString& exception) override
    {
        CEF_REQUIRE_RENDERER_THREAD();
        if (name != "setWindowAnchor" || arguments.size() != 1 || !arguments[0]->IsInt())
        {
            exception = "setWindowAnchor expects one integer anchor";
            return true;
        }
        CefRefPtr<CefV8Context> context = CefV8Context::GetCurrentContext();
        if (context == nullptr || context->GetFrame() == nullptr)
        {
            exception = "BTUI has no active CEF frame";
            return true;
        }
        CefRefPtr<CefProcessMessage> message = CefProcessMessage::Create(kWindowAnchorMessage);
        message->GetArgumentList()->SetInt(0, arguments[0]->GetIntValue());
        context->GetFrame()->SendProcessMessage(PID_BROWSER, message);
        retval = CefV8Value::CreateBool(true);
        return true;
    }

private:
    IMPLEMENT_REFCOUNTING(WindowAnchorV8Handler);
};

class WindowRequestV8Handler final : public CefV8Handler
{
public:
    bool Execute(
        const CefString& name,
        CefRefPtr<CefV8Value>,
        const CefV8ValueList& arguments,
        CefRefPtr<CefV8Value>& retval,
        CefString& exception) override
    {
        CEF_REQUIRE_RENDERER_THREAD();
        if (name != "requestWindow" || (arguments.size() != 3 && arguments.size() != 9) ||
            !arguments[0]->IsString() || !arguments[1]->IsBool() ||
            !arguments[2]->IsString() ||
            (arguments.size() == 9 &&
                (!arguments[3]->IsString() || !arguments[4]->IsInt() ||
                 !arguments[5]->IsInt() || !arguments[6]->IsInt() ||
                 !arguments[7]->IsInt() || !arguments[8]->IsString())))
        {
            exception = "requestWindow expects a route, force-show boolean, and signature";
            return true;
        }
        CefRefPtr<CefV8Context> context = CefV8Context::GetCurrentContext();
        if (context == nullptr || context->GetFrame() == nullptr)
        {
            exception = "BTUI has no active CEF frame";
            return true;
        }
        CefRefPtr<CefProcessMessage> message = CefProcessMessage::Create(kWindowRequestMessage);
        CefRefPtr<CefListValue> message_arguments = message->GetArgumentList();
        message_arguments->SetString(0, arguments[0]->GetStringValue());
        message_arguments->SetBool(1, arguments[1]->GetBoolValue());
        message_arguments->SetString(2, arguments[2]->GetStringValue());
        if (arguments.size() == 9)
        {
            message_arguments->SetString(3, arguments[3]->GetStringValue());
            message_arguments->SetInt(4, arguments[4]->GetIntValue());
            message_arguments->SetInt(5, arguments[5]->GetIntValue());
            message_arguments->SetInt(6, arguments[6]->GetIntValue());
            message_arguments->SetInt(7, arguments[7]->GetIntValue());
            message_arguments->SetString(8, arguments[8]->GetStringValue());
        }
        context->GetFrame()->SendProcessMessage(PID_BROWSER, message);
        retval = CefV8Value::CreateBool(true);
        return true;
    }

private:
    IMPLEMENT_REFCOUNTING(WindowRequestV8Handler);
};

class OpenExternalV8Handler final : public CefV8Handler
{
public:
    bool Execute(
        const CefString& name,
        CefRefPtr<CefV8Value>,
        const CefV8ValueList& arguments,
        CefRefPtr<CefV8Value>& retval,
        CefString& exception) override
    {
        CEF_REQUIRE_RENDERER_THREAD();
        if (name != "openExternal" || arguments.size() != 1 || !arguments[0]->IsString())
        {
            exception = "openExternal expects one URL string";
            return true;
        }
        CefRefPtr<CefV8Context> context = CefV8Context::GetCurrentContext();
        if (context == nullptr || context->GetFrame() == nullptr)
        {
            exception = "BTUI has no active CEF frame";
            return true;
        }
        CefRefPtr<CefProcessMessage> message = CefProcessMessage::Create(kOpenExternalMessage);
        message->GetArgumentList()->SetString(0, arguments[0]->GetStringValue());
        context->GetFrame()->SendProcessMessage(PID_BROWSER, message);
        retval = CefV8Value::CreateBool(true);
        return true;
    }

private:
    IMPLEMENT_REFCOUNTING(OpenExternalV8Handler);
};

class ChatValidationV8Handler final : public CefV8Handler
{
public:
    bool Execute(const CefString&, CefRefPtr<CefV8Value>, const CefV8ValueList& arguments,
        CefRefPtr<CefV8Value>& retval, CefString& exception) override
    {
        CEF_REQUIRE_RENDERER_THREAD();
        if (arguments.size() != 3 || !arguments[0]->IsString() ||
            !arguments[1]->IsInt() || !arguments[2]->IsBool())
        {
            exception = "resolveChatLink expects name, request ID, and validity";
            return true;
        }
        auto context = CefV8Context::GetCurrentContext();
        if (!context || !context->GetFrame()) return true;
        auto message = CefProcessMessage::Create(kChatValidationMessage);
        auto args = message->GetArgumentList();
        args->SetString(0, arguments[0]->GetStringValue());
        args->SetInt(1, arguments[1]->GetIntValue());
        args->SetBool(2, arguments[2]->GetBoolValue());
        context->GetFrame()->SendProcessMessage(PID_BROWSER, message);
        retval = CefV8Value::CreateBool(true);
        return true;
    }
private:
    IMPLEMENT_REFCOUNTING(ChatValidationV8Handler);
};

class ChatInsertV8Handler final : public CefV8Handler
{
public:
    bool Execute(const CefString&, CefRefPtr<CefV8Value>, const CefV8ValueList& arguments,
        CefRefPtr<CefV8Value>& retval, CefString& exception) override
    {
        CEF_REQUIRE_RENDERER_THREAD();
        if (arguments.size() != 3 || !arguments[0]->IsString() || !arguments[1]->IsBool() || !arguments[2]->IsInt())
        {
            exception = "insertChatLink expects link text and whether to open a draft";
            return true;
        }
        auto context = CefV8Context::GetCurrentContext();
        if (!context || !context->GetFrame()) return true;
        auto message = CefProcessMessage::Create(kChatInsertMessage);
        message->GetArgumentList()->SetString(0, arguments[0]->GetStringValue());
        message->GetArgumentList()->SetBool(1, arguments[1]->GetBoolValue());
        message->GetArgumentList()->SetInt(2, arguments[2]->GetIntValue());
        context->GetFrame()->SendProcessMessage(PID_BROWSER, message);
        retval = CefV8Value::CreateBool(true);
        return true;
    }
private:
    IMPLEMENT_REFCOUNTING(ChatInsertV8Handler);
};

class WindowVisibilityV8Handler final : public CefV8Handler
{
public:
    bool Execute(
        const CefString& name,
        CefRefPtr<CefV8Value>,
        const CefV8ValueList& arguments,
        CefRefPtr<CefV8Value>& retval,
        CefString& exception) override
    {
        CEF_REQUIRE_RENDERER_THREAD();
        if (name != "setVisible" || arguments.size() != 1 || !arguments[0]->IsBool())
        {
            exception = "setVisible expects one boolean";
            return true;
        }
        CefRefPtr<CefV8Context> context = CefV8Context::GetCurrentContext();
        if (context == nullptr || context->GetFrame() == nullptr)
        {
            exception = "BTUI has no active CEF frame";
            return true;
        }
        CefRefPtr<CefProcessMessage> message = CefProcessMessage::Create(
            kWindowVisibilityMessage);
        message->GetArgumentList()->SetBool(0, arguments[0]->GetBoolValue());
        context->GetFrame()->SendProcessMessage(PID_BROWSER, message);
        retval = CefV8Value::CreateBool(true);
        return true;
    }

private:
    IMPLEMENT_REFCOUNTING(WindowVisibilityV8Handler);
};

class WindowResizeV8Handler final : public CefV8Handler
{
public:
    bool Execute(
        const CefString& name,
        CefRefPtr<CefV8Value>,
        const CefV8ValueList& arguments,
        CefRefPtr<CefV8Value>& retval,
        CefString& exception) override
    {
        CEF_REQUIRE_RENDERER_THREAD();
        if (name != "setWindowSize" || arguments.size() != 2 ||
            !arguments[0]->IsInt() || !arguments[1]->IsInt())
        {
            exception = "setWindowSize expects integer width and height";
            return true;
        }
        CefRefPtr<CefV8Context> context = CefV8Context::GetCurrentContext();
        if (context == nullptr || context->GetFrame() == nullptr)
        {
            exception = "BTUI has no active CEF frame";
            return true;
        }
        CefRefPtr<CefProcessMessage> message = CefProcessMessage::Create(kWindowResizeMessage);
        message->GetArgumentList()->SetInt(0, arguments[0]->GetIntValue());
        message->GetArgumentList()->SetInt(1, arguments[1]->GetIntValue());
        context->GetFrame()->SendProcessMessage(PID_BROWSER, message);
        retval = CefV8Value::CreateBool(true);
        return true;
    }

private:
    IMPLEMENT_REFCOUNTING(WindowResizeV8Handler);
};

class HostApp final :
    public CefApp,
    public CefBrowserProcessHandler,
    public CefRenderProcessHandler
{
public:
    explicit HostApp(HostOptions options) : options_(std::move(options)) {}

    CefRefPtr<CefBrowserProcessHandler> GetBrowserProcessHandler() override { return this; }
    CefRefPtr<CefRenderProcessHandler> GetRenderProcessHandler() override { return this; }

    void OnBeforeCommandLineProcessing(
        const CefString&,
        CefRefPtr<CefCommandLine> command_line) override
    {
        if (command_line == nullptr) return;

        // OSR otherwise treats each WM_MOUSEWHEEL message as a discrete jump.
        // Keep Chromium's compositor scroll animation enabled so the content
        // follows the wheel at frame rate instead of stepping between paints.
        command_line->AppendSwitch("enable-smooth-scrolling");
    }

    void OnBeforeChildProcessLaunch(CefRefPtr<CefCommandLine> command_line) override
    {
        const std::string process_type = command_line != nullptr
            ? command_line->GetSwitchValue("type").ToString() : std::string{};
        std::clog << "CEF launching child type='"
                  << (process_type.empty() ? "unknown" : process_type)
                  << "' browser_pid=" << CurrentProcessIdValue() << ".\n";
    }

    void OnContextInitialized() override
    {
        CEF_REQUIRE_UI_THREAD();
        std::string error;
        btui::SharedWindowRegistry opened =
            std::filesystem::exists(options_.registry_path)
                ? btui::SharedWindowRegistry::Open(options_.registry_path, &error)
                : btui::SharedWindowRegistry::Create(options_.registry_path, &error);
        if (!opened.IsOpen())
        {
            std::cerr << "Could not create BTUI window registry: " << error << '\n';
            CefQuitMessageLoop();
            return;
        }
        registry_ = std::make_shared<btui::SharedWindowRegistry>(std::move(opened));
        renderer_pages_ = std::make_shared<RendererPageTracker>(options_.registry_path);
        registry_->ResetHostState();
        if (!registry_->SetAccessToken(options_.access_token))
        {
            std::cerr << "Could not publish the initial BTUI access token.\n";
        }
        coordinator_ = std::make_shared<HostWindowCoordinator>();
        coordinator_->SetCreateHandler([this](WindowOptions window) {
            CreateDynamicWindow(std::move(window));
        });
        for (WindowOptions& window : options_.windows)
        {
            CreateDynamicWindow(std::move(window));
        }
        PollCommands();
    }

    void OnContextCreated(
        CefRefPtr<CefBrowser> browser,
        CefRefPtr<CefFrame> frame,
        CefRefPtr<CefV8Context> context) override
    {
        CEF_REQUIRE_RENDERER_THREAD();
        if (browser != nullptr && frame != nullptr && frame->IsMain())
        {
            CefRefPtr<CefProcessMessage> identity =
                CefProcessMessage::Create(kRendererIdentityMessage);
            identity->GetArgumentList()->SetString(
                0, std::to_string(CurrentProcessIdValue()));
            identity->GetArgumentList()->SetString(1, frame->GetURL());
            frame->SendProcessMessage(PID_BROWSER, identity);
        }
        if (!options_.access_token.empty())
        {
            CefRefPtr<CefV8Value> storage = context->GetGlobal()->GetValue("localStorage");
            CefRefPtr<CefV8Value> set_item = storage != nullptr
                ? storage->GetValue("setItem") : nullptr;
            if (set_item != nullptr && set_item->IsFunction())
            {
                CefV8ValueList arguments{
                    CefV8Value::CreateString("accessToken"),
                    CefV8Value::CreateString(options_.access_token),
                };
                set_item->ExecuteFunction(storage, arguments);
            }
        }
        CefRefPtr<CefV8Value> host = CefV8Value::CreateObject(nullptr, nullptr);
        host->SetValue(
            "startDragging",
            CefV8Value::CreateFunction("startDragging", new StartDraggingV8Handler()),
            V8_PROPERTY_ATTRIBUTE_NONE);
        host->SetValue(
            "centerWindowX",
            CefV8Value::CreateFunction("centerWindowX", new CenterWindowXV8Handler()),
            V8_PROPERTY_ATTRIBUTE_NONE);
        host->SetValue(
            "setWindowPosition",
            CefV8Value::CreateFunction("setWindowPosition", new WindowPositionV8Handler()),
            V8_PROPERTY_ATTRIBUTE_NONE);
        host->SetValue(
            "setWindowAnchor",
            CefV8Value::CreateFunction("setWindowAnchor", new WindowAnchorV8Handler()),
            V8_PROPERTY_ATTRIBUTE_NONE);
        host->SetValue(
            "setKeyboardCapture",
            CefV8Value::CreateFunction("setKeyboardCapture", new KeyboardCaptureV8Handler()),
            V8_PROPERTY_ATTRIBUTE_NONE);
        host->SetValue(
            "setVisible",
            CefV8Value::CreateFunction("setVisible", new WindowVisibilityV8Handler()),
            V8_PROPERTY_ATTRIBUTE_NONE);
        host->SetValue(
            "setWindowSize",
            CefV8Value::CreateFunction("setWindowSize", new WindowResizeV8Handler()),
            V8_PROPERTY_ATTRIBUTE_NONE);
        host->SetValue(
            "resetWindowSize",
            CefV8Value::CreateFunction("resetWindowSize", new WindowResetSizeV8Handler()),
            V8_PROPERTY_ATTRIBUTE_NONE);
        host->SetValue(
            "openExternal",
            CefV8Value::CreateFunction("openExternal", new OpenExternalV8Handler()),
            V8_PROPERTY_ATTRIBUTE_NONE);
        host->SetValue(
            "requestWindow",
            CefV8Value::CreateFunction("requestWindow", new WindowRequestV8Handler()),
            V8_PROPERTY_ATTRIBUTE_NONE);
        host->SetValue("resolveChatLink",
            CefV8Value::CreateFunction("resolveChatLink", new ChatValidationV8Handler()),
            V8_PROPERTY_ATTRIBUTE_NONE);
        host->SetValue("insertChatLink",
            CefV8Value::CreateFunction("insertChatLink", new ChatInsertV8Handler()),
            V8_PROPERTY_ATTRIBUTE_NONE);
        context->GetGlobal()->SetValue("btuiHost", host, V8_PROPERTY_ATTRIBUTE_READONLY);
    }

    bool OnProcessMessageReceived(
        CefRefPtr<CefBrowser>,
        CefRefPtr<CefFrame> frame,
        CefProcessId source_process,
        CefRefPtr<CefProcessMessage> message) override
    {
        CEF_REQUIRE_RENDERER_THREAD();
        if (source_process != PID_BROWSER ||
            message->GetName() != kAccessTokenChangedMessage || frame == nullptr)
        {
            return false;
        }

        options_.access_token = message->GetArgumentList()->GetString(0).ToString();
        CefRefPtr<CefV8Context> context = frame->GetV8Context();
        if (context != nullptr && context->Enter())
        {
            CefRefPtr<CefV8Value> storage = context->GetGlobal()->GetValue("localStorage");
            const char* method_name = options_.access_token.empty() ? "removeItem" : "setItem";
            CefRefPtr<CefV8Value> method = storage != nullptr
                ? storage->GetValue(method_name) : nullptr;
            if (method != nullptr && method->IsFunction())
            {
                CefV8ValueList arguments{CefV8Value::CreateString("accessToken")};
                if (!options_.access_token.empty())
                {
                    arguments.push_back(CefV8Value::CreateString(options_.access_token));
                }
                method->ExecuteFunction(storage, arguments);
            }
            context->Exit();
        }
        frame->ExecuteJavaScript(
            "window.dispatchEvent(new Event('btui-auth-token-updated'))",
            frame->GetURL(),
            0);
        return true;
    }

private:
    friend class CommandPumpTask;

    void CreateDynamicWindow(WindowOptions window)
    {
        CEF_REQUIRE_UI_THREAD();
        clients_.erase(
            std::remove_if(clients_.begin(), clients_.end(),
                [](const auto& client) { return client->IsClosing(); }),
            clients_.end());
        if (window.key.empty() || window.url.empty() ||
            !IsValidKey(window.key) ||
            std::find_if(clients_.begin(), clients_.end(), [&](const auto& client) {
                return client->Key() == window.key;
            }) != clients_.end())
        {
            return;
        }
        known_windows_.insert_or_assign(window.key, window);
        CefRefPtr<HostClient> client =
            new HostClient(
                std::move(window), registry_, coordinator_, renderer_pages_,
                [this](HostClient* closed) {
                    clients_.erase(
                        std::remove_if(clients_.begin(), clients_.end(),
                            [closed](const auto& client) {
                                return client.get() == closed;
                            }),
                        clients_.end());
                });
        if (!client->InitializeSurface() || !client->CreateBrowser()) return;
        clients_.push_back(client);
    }

    void PollCommands()
    {
        CEF_REQUIRE_UI_THREAD();
        btui::protocol::WindowCommand command{};
        while (registry_->ConsumeCommand(command))
        {
            if (command.type == static_cast<std::uint32_t>(
                    btui::protocol::WindowCommandType::NativeChatHover) ||
                command.type == static_cast<std::uint32_t>(btui::protocol::WindowCommandType::NativeChatValidate) ||
                command.type == static_cast<std::uint32_t>(btui::protocol::WindowCommandType::ChatLinkItem) ||
                command.type == static_cast<std::uint32_t>(btui::protocol::WindowCommandType::ChatLinkOpen))
            {
                auto target = std::find_if(clients_.begin(), clients_.end(),
                    [](const auto& client) { return client->Key() == "overlay-tooltip"; });
                if (target == clients_.end() && command.url[0] != '\0' && !known_windows_.empty())
                {
                    WindowOptions overlay = known_windows_.begin()->second;
                    const auto route = overlay.url.find("/btui/");
                    if (route == std::string::npos) continue;
                    overlay.key = "overlay-tooltip";
                    overlay.url = WithCefCapability(overlay.url.substr(0, route) + "/btui/tooltip-overlay");
                    overlay.surface_path = registry_->Path().parent_path() / "overlay-tooltip.surface";
                    overlay.bridge_surface_path = overlay.surface_path;
                    const auto [width, height] = coordinator_->ObservedViewportSize();
                    overlay.width = width ? width : 1920;
                    overlay.height = height ? height : 1080;
                    overlay.x = overlay.y = 0;
                    overlay.visible_at_start = true;
                    CreateDynamicWindow(std::move(overlay));
                    target = std::find_if(clients_.begin(), clients_.end(),
                        [](const auto& client) { return client->Key() == "overlay-tooltip"; });
                }
                if (target != clients_.end())
                {
                    auto value = CefValue::Create();
                    auto payload = CefDictionaryValue::Create();
                    payload->SetString("nativeChatItem", command.url);
                    payload->SetString("action", command.type == static_cast<std::uint32_t>(btui::protocol::WindowCommandType::ChatLinkItem)
                        ? "create-item" : command.type == static_cast<std::uint32_t>(btui::protocol::WindowCommandType::ChatLinkOpen) ? "open" : "hover");
                    payload->SetBool("validateOnly", command.type == static_cast<std::uint32_t>(
                        btui::protocol::WindowCommandType::NativeChatValidate));
                    payload->SetInt("validationId", command.x);
                    payload->SetInt("x", command.x);
                    payload->SetInt("y", command.y);
                    payload->SetInt("width", static_cast<int>(command.width));
                    payload->SetInt("height", static_cast<int>(command.height));
                    value->SetDictionary(payload);
                    const auto json = CefWriteJSON(value, JSON_WRITER_DEFAULT).ToString();
                    if (command.type == static_cast<std::uint32_t>(btui::protocol::WindowCommandType::NativeChatValidate))
                        (*target)->SendChatValidation(json);
                    else
                        (*target)->SetExtraData(json);
                    if (!(*target)->IsVisible()) (*target)->SetVisible(true);
                }
                continue;
            }
            if (command.type == static_cast<std::uint32_t>(
                    btui::protocol::WindowCommandType::Toggle))
            {
                const auto target = std::find_if(
                    clients_.begin(), clients_.end(), [&](const auto& client) {
                        return client->Key() == command.key;
                    });
                if (target != clients_.end() && !(*target)->IsClosing())
                    (*target)->SetVisible(!(*target)->IsVisible());
                else if (const auto known = known_windows_.find(command.key);
                    known != known_windows_.end())
                {
                    CreateDynamicWindow(known->second);
                    const auto created = std::find_if(
                        clients_.begin(), clients_.end(), [&](const auto& client) {
                            return client->Key() == command.key;
                        });
                    if (created != clients_.end()) (*created)->SetVisible(true);
                }
                else if (const auto overlay = std::find_if(
                        clients_.begin(), clients_.end(), [](const auto& client) {
                            return client->Key() == "overlay-tooltip";
                        });
                    overlay != clients_.end() && !(*overlay)->IsClosing())
                {
                    // Companion mode runs only the chat tooltip overlay here;
                    // its panels are launcher windows. Hand a Blackthorn
                    // keybind to the overlay, which asks the launcher.
                    auto value = CefValue::Create();
                    auto payload = CefDictionaryValue::Create();
                    payload->SetString("toggleWindow", command.key);
                    payload->SetInt("sequence", static_cast<int>(command.sequence));
                    value->SetDictionary(payload);
                    (*overlay)->SetExtraData(
                        CefWriteJSON(value, JSON_WRITER_DEFAULT).ToString());
                }
                continue;
            }
            if (command.type != static_cast<std::uint32_t>(
                    btui::protocol::WindowCommandType::Create)) continue;
            WindowOptions window;
            window.key = command.key;
            window.url = WithCefCapability(command.url);
            window.width = command.width;
            window.height = command.height;
            window.x = command.x;
            window.y = command.y;
            window.surface_path = command.surface_path;
            window.bridge_surface_path = command.surface_path;
            if (command.native_surface_path[0] != '\0')
                window.surface_path = command.native_surface_path;
            CreateDynamicWindow(std::move(window));
            auto created = std::find_if(clients_.begin(), clients_.end(), [&](const auto& client) {
                return client->Key() == command.key;
            });
            if (created != clients_.end()) (*created)->SetVisible(true);
        }
        PublishVisibleWindows();
        CefPostDelayedTask(TID_UI, new CommandPumpTask(this), 25);
    }

    // Visibility changes through commands, pages and the bridge alike, so the
    // list is read from the surfaces on every pump rather than tracked at each
    // of those places. Keys pass IsValidKey, so they need no JSON escaping.
    void PublishVisibleWindows()
    {
        CEF_REQUIRE_UI_THREAD();
        std::vector<std::string> keys;
        for (const auto& client : clients_)
        {
            if (client->IsClosing() || client->IsOverlay() || !client->IsVisible())
                continue;
            keys.push_back(client->Key());
        }
        std::sort(keys.begin(), keys.end());
        std::string json = "[";
        for (std::size_t index = 0; index < keys.size(); ++index)
        {
            if (index != 0) json += ',';
            json += '"';
            json += keys[index];
            json += '"';
        }
        json += ']';
        for (const auto& client : clients_)
        {
            if (!client->IsClosing()) client->PublishVisibleWindows(json);
        }
    }

    HostOptions options_;
    std::shared_ptr<btui::SharedWindowRegistry> registry_;
    std::shared_ptr<HostWindowCoordinator> coordinator_;
    std::shared_ptr<RendererPageTracker> renderer_pages_;
    std::unordered_map<std::string, WindowOptions> known_windows_;
    std::vector<CefRefPtr<HostClient>> clients_;
    IMPLEMENT_REFCOUNTING(HostApp);
};

void CommandPumpTask::Execute()
{
    CEF_REQUIRE_UI_THREAD();
    if (app_ != nullptr) app_->PollCommands();
}
} // namespace

int main(int argc, char* argv[])
{
#ifdef _WIN32
    CefMainArgs main_args(GetModuleHandleW(nullptr));
#else
    CefMainArgs main_args(argc, argv);
#endif
    const HostOptions options = ParseOptions(argc, argv);
    const std::string process_type = ArgumentValue(argc, argv, "type");
    std::clog << "BTUI CEF process starting pid=" << CurrentProcessIdValue()
              << " type='" << (process_type.empty() ? "browser" : process_type)
#ifdef _WIN32
              << "' platform='windows'"
#else
              << "' platform='linux'"
#endif
              << " registry='" << options.registry_path.string()
              << "' cache='" << options.cache_path.string()
              << "' cef_log='" << options.log_path.string()
              << "' configured_windows=" << options.windows.size() << ".\n";
    if (process_type.empty())
    {
        for (const WindowOptions& window : options.windows)
        {
            std::clog << "BTUI CEF window key='" << window.key
                      << "' size=" << window.width << "x" << window.height
                      << " surface='" << window.surface_path.string() << "'.\n";
        }
    }
    CefRefPtr<HostApp> app = new HostApp(options);
    const int subprocess_exit = CefExecuteProcess(main_args, app, nullptr);
    if (subprocess_exit >= 0)
    {
        std::clog << "BTUI CEF subprocess exiting pid=" << CurrentProcessIdValue()
                  << " type='" << (process_type.empty() ? "unknown" : process_type)
                  << "' code=" << subprocess_exit << ".\n";
        return subprocess_exit;
    }

    CefSettings settings;
    settings.no_sandbox = true; // MVP only; production packaging must enable a supported sandbox.
    settings.windowless_rendering_enabled = true;
    settings.log_severity = LOGSEVERITY_INFO;
    settings.uncaught_exception_stack_size = 50;
    CefString(&settings.cache_path).FromString(
        options.cache_path.string());
    CefString(&settings.log_file).FromString(options.log_path.string());
    if (!CefInitialize(main_args, settings, app, nullptr))
    {
        std::cerr << "CEF initialization failed.\n";
        return 1;
    }

    CefRunMessageLoop();
    app = nullptr;
    CefShutdown();
    std::clog << "BTUI CEF browser process stopped pid="
              << CurrentProcessIdValue() << ".\n";
    return 0;
}
