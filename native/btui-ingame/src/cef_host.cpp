#include "btui/shared_surface.h"
#include "btui/window_registry.h"

#include "include/cef_app.h"
#include "include/cef_browser.h"
#include "include/cef_client.h"
#include "include/cef_parser.h"
#include "include/cef_render_handler.h"
#include "include/cef_task.h"
#include "include/cef_v8.h"
#include "include/wrapper/cef_helpers.h"

#include <algorithm>
#include <cctype>
#include <cstdint>
#include <filesystem>
#include <iostream>
#include <memory>
#include <span>
#include <string>
#include <string_view>
#include <vector>

#ifdef _WIN32
#include <windows.h>
#endif

namespace
{
constexpr char kKeyboardCaptureMessage[] = "btui.keyboardCapture";

struct WindowOptions
{
    std::string key{"main"};
    std::string url{"http://localhost:1420/btui/menu?mock=1"};
    std::filesystem::path surface_path{std::filesystem::current_path() / "btui-mvp.surface"};
    std::uint32_t width{600};
    std::uint32_t height{118};
    std::int32_t x{120};
    std::int32_t y{120};
};

struct HostOptions
{
    std::filesystem::path registry_path{
        std::filesystem::current_path() / "btui-mvp.registry"};
    std::vector<WindowOptions> windows;
};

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
    try
    {
        const unsigned long parsed = std::stoul(value);
        return parsed > 0 && parsed <= 8192 ? static_cast<std::uint32_t>(parsed) : fallback;
    }
    catch (...)
    {
        return fallback;
    }
}

std::int32_t ParseSigned(const std::string& value, std::int32_t fallback)
{
    if (value.empty()) return fallback;
    try
    {
        return static_cast<std::int32_t>(std::stol(value));
    }
    catch (...)
    {
        return fallback;
    }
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

HostOptions ParseOptions(int argc, char* argv[])
{
    HostOptions options;
    const std::string registry = ArgumentValue(argc, argv, "registry");
    if (!registry.empty()) options.registry_path = registry;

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
        options.windows.push_back(std::move(window));
    }

    if (options.windows.empty())
    {
        WindowOptions window;
        const std::string url = ArgumentValue(argc, argv, "url");
        const std::string surface = ArgumentValue(argc, argv, "surface");
        if (!url.empty()) window.url = url;
        if (!surface.empty()) window.surface_path = surface;
        window.url = WithCefCapability(window.url);
        window.width = ParseUnsigned(ArgumentValue(argc, argv, "width"), window.width);
        window.height = ParseUnsigned(ArgumentValue(argc, argv, "height"), window.height);
        window.x = ParseSigned(ArgumentValue(argc, argv, "x"), window.x);
        window.y = ParseSigned(ArgumentValue(argc, argv, "y"), window.y);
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

class HostLifetime
{
public:
    explicit HostLifetime(std::size_t browser_count) : remaining_(browser_count) {}

    void BrowserClosed()
    {
        CEF_REQUIRE_UI_THREAD();
        if (remaining_ > 0) --remaining_;
        if (remaining_ == 0) CefQuitMessageLoop();
    }

private:
    std::size_t remaining_{};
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
    public CefLoadHandler
{
public:
    HostClient(
        WindowOptions options,
        std::shared_ptr<btui::SharedWindowRegistry> registry,
        std::shared_ptr<HostLifetime> lifetime)
        : options_(std::move(options)),
          registry_(std::move(registry)),
          lifetime_(std::move(lifetime))
    {
    }

    bool InitializeSurface()
    {
        std::string error;
        options_.surface_path = std::filesystem::absolute(options_.surface_path);
        surface_ = btui::SharedSurface::Create(
            options_.surface_path, options_.width, options_.height, &error);
        if (!surface_.IsOpen())
        {
            std::cerr << "Could not create shared BTUI surface: " << error << '\n';
            return false;
        }
        surface_.SetPosition(options_.x, options_.y);
        surface_.SetVisible(true);
        window_id_ = registry_->RegisterWindow(options_.key, options_.surface_path);
        if (window_id_ == 0U)
        {
            std::cerr << "Could not register BTUI window '" << options_.key << "'.\n";
            return false;
        }
        return true;
    }

    bool CreateBrowser()
    {
        CEF_REQUIRE_UI_THREAD();
        CefWindowInfo window_info;
        window_info.SetAsWindowless(kNullWindowHandle);
        CefBrowserSettings browser_settings;
        browser_settings.windowless_frame_rate = 30;
        browser_settings.background_color = CefColorSetARGB(0, 0, 0, 0);
        if (!CefBrowserHost::CreateBrowser(
                window_info, this, options_.url, browser_settings, nullptr, nullptr))
        {
            std::cerr << "CEF did not start BTUI browser '" << options_.key << "'.\n";
            registry_->UnregisterWindow(window_id_);
            window_id_ = 0;
            return false;
        }
        return true;
    }

    CefRefPtr<CefRenderHandler> GetRenderHandler() override { return this; }
    CefRefPtr<CefLifeSpanHandler> GetLifeSpanHandler() override { return this; }
    CefRefPtr<CefLoadHandler> GetLoadHandler() override { return this; }

    void GetViewRect(CefRefPtr<CefBrowser>, CefRect& rect) override
    {
        rect = CefRect(0, 0, static_cast<int>(options_.width), static_cast<int>(options_.height));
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
        surface_.Publish(
            std::span<const std::uint8_t>(bytes, byte_count),
            static_cast<std::uint32_t>(width),
            static_cast<std::uint32_t>(height),
            static_cast<std::uint32_t>(width) * 4U);
        surface_.TickHeartbeat();
    }

    void OnAfterCreated(CefRefPtr<CefBrowser> browser) override
    {
        CEF_REQUIRE_UI_THREAD();
        browser_ = browser;
        browser_->GetHost()->SetWindowlessFrameRate(30);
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
        if (window_id_ != 0U)
        {
            registry_->UnregisterWindow(window_id_);
            window_id_ = 0;
        }
        browser_ = nullptr;
        if (!closed_notified_)
        {
            closed_notified_ = true;
            lifetime_->BrowserClosed();
        }
    }

    void OnLoadEnd(CefRefPtr<CefBrowser>, CefRefPtr<CefFrame> frame, int) override
    {
        CEF_REQUIRE_UI_THREAD();
        if (!frame->IsMain()) return;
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
})();
)JS", frame->GetURL(), 0);
    }

    bool OnProcessMessageReceived(
        CefRefPtr<CefBrowser>,
        CefRefPtr<CefFrame>,
        CefProcessId source_process,
        CefRefPtr<CefProcessMessage> message) override
    {
        CEF_REQUIRE_UI_THREAD();
        if (source_process != PID_RENDERER || message->GetName() != kKeyboardCaptureMessage)
        {
            return false;
        }
        const bool capture = message->GetArgumentList()->GetBool(0);
        surface_.SetKeyboardCapture(input_focused_ && capture);
        return true;
    }

    bool PumpInput()
    {
        CEF_REQUIRE_UI_THREAD();
        if (closing_ || browser_ == nullptr) return false;
        btui::protocol::InputEvent event{};
        int processed = 0;
        while (processed < 128 && surface_.PopInput(event))
        {
            ApplyInput(event);
            ++processed;
        }
        return true;
    }

private:
    void ApplyInput(const btui::protocol::InputEvent& event)
    {
        CefRefPtr<CefBrowserHost> host = browser_->GetHost();
        CefMouseEvent mouse{};
        mouse.x = event.x;
        mouse.y = event.y;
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
    std::shared_ptr<HostLifetime> lifetime_;
    btui::SharedSurface surface_;
    CefRefPtr<CefBrowser> browser_;
    std::uint32_t window_id_{};
    bool closing_{};
    bool input_focused_{};
    bool closed_notified_{};

    IMPLEMENT_REFCOUNTING(HostClient);
};

void InputPumpTask::Execute()
{
    CEF_REQUIRE_UI_THREAD();
    if (client_->PumpInput())
    {
        CefPostDelayedTask(TID_UI, new InputPumpTask(client_), 2);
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

class HostApp final :
    public CefApp,
    public CefBrowserProcessHandler,
    public CefRenderProcessHandler
{
public:
    explicit HostApp(HostOptions options) : options_(std::move(options)) {}

    CefRefPtr<CefBrowserProcessHandler> GetBrowserProcessHandler() override { return this; }
    CefRefPtr<CefRenderProcessHandler> GetRenderProcessHandler() override { return this; }

    void OnContextInitialized() override
    {
        CEF_REQUIRE_UI_THREAD();
        std::string error;
        btui::SharedWindowRegistry opened =
            btui::SharedWindowRegistry::Create(options_.registry_path, &error);
        if (!opened.IsOpen())
        {
            std::cerr << "Could not create BTUI window registry: " << error << '\n';
            CefQuitMessageLoop();
            return;
        }
        registry_ = std::make_shared<btui::SharedWindowRegistry>(std::move(opened));
        lifetime_ = std::make_shared<HostLifetime>(options_.windows.size());
        for (WindowOptions& window : options_.windows)
        {
            CefRefPtr<HostClient> client =
                new HostClient(std::move(window), registry_, lifetime_);
            if (!client->InitializeSurface() || !client->CreateBrowser())
            {
                lifetime_->BrowserClosed();
                continue;
            }
            clients_.push_back(client);
        }
    }

    void OnContextCreated(
        CefRefPtr<CefBrowser>,
        CefRefPtr<CefFrame>,
        CefRefPtr<CefV8Context> context) override
    {
        CEF_REQUIRE_RENDERER_THREAD();
        CefRefPtr<CefV8Value> host = CefV8Value::CreateObject(nullptr, nullptr);
        host->SetValue(
            "setKeyboardCapture",
            CefV8Value::CreateFunction("setKeyboardCapture", new KeyboardCaptureV8Handler()),
            V8_PROPERTY_ATTRIBUTE_NONE);
        context->GetGlobal()->SetValue("btuiHost", host, V8_PROPERTY_ATTRIBUTE_READONLY);
    }

private:
    HostOptions options_;
    std::shared_ptr<btui::SharedWindowRegistry> registry_;
    std::shared_ptr<HostLifetime> lifetime_;
    std::vector<CefRefPtr<HostClient>> clients_;
    IMPLEMENT_REFCOUNTING(HostApp);
};
} // namespace

int main(int argc, char* argv[])
{
#ifdef _WIN32
    CefMainArgs main_args(GetModuleHandleW(nullptr));
#else
    CefMainArgs main_args(argc, argv);
#endif
    const HostOptions options = ParseOptions(argc, argv);
    CefRefPtr<HostApp> app = new HostApp(options);
    const int subprocess_exit = CefExecuteProcess(main_args, app, nullptr);
    if (subprocess_exit >= 0)
    {
        return subprocess_exit;
    }

    CefSettings settings;
    settings.no_sandbox = true; // MVP only; production packaging must enable a supported sandbox.
    settings.windowless_rendering_enabled = true;
    CefString(&settings.cache_path).FromString(
        (std::filesystem::temp_directory_path() / "blackthorn-btui-cef-cache").string());
    if (!CefInitialize(main_args, settings, app, nullptr))
    {
        std::cerr << "CEF initialization failed.\n";
        return 1;
    }

    CefRunMessageLoop();
    app = nullptr;
    CefShutdown();
    return 0;
}
