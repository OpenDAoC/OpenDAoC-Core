#include "btmod/ui.h"

#include "btmod/chat.h"
#include "btmod/game.h"
#include "btmod/game1127_symbols.generated.h"
#include "btmod/inspector.h"
#include "btmod/quickchat.h"

#include <windows.h>

#include <cstdio>
#include <filesystem>
#include <fstream>
#include <cstring>

namespace btmod::ui
{
namespace
{
namespace sym = btmod::game1127::sym;
using namespace layout;

// Guards against a corrupt list sending a walk round forever.
constexpr int kMaxListNodes = 4096;

using AdapterSetPosFn = void(__thiscall*)(void*, int, int);
using AdapterSetShownFn = void(__thiscall*)(void*, bool);

std::uint32_t U32(std::uintptr_t address)
{
    return ReadOr<std::uint32_t>(address, 0U);
}

int I32(std::uintptr_t address)
{
    return ReadOr<int>(address, 0);
}

bool Byte(std::uintptr_t address)
{
    return ReadOr<std::uint8_t>(address, 0U) != 0U;
}

std::string FixedString(std::uintptr_t address)
{
    char buffer[kNameLength + 1]{};
    if (address == 0U || !ReadBytes(address, buffer, kNameLength)) return {};
    // Fields that only some definition types fill (Label) hold junk in the
    // rest; a real name is printable ASCII.
    for (const char* c = buffer; *c != '\0'; ++c)
    {
        if (*c < 0x20 || *c > 0x7e) return {};
    }
    return buffer;
}

std::uintptr_t Manager()
{
    return U32(game::Address(sym::UiManager.va));
}

// MSVC 7.1 std::list: the container holds a pointer to a circular sentinel.
template <typename Visit>
void WalkStdList(std::uintptr_t sentinel_slot, Visit visit)
{
    const std::uintptr_t sentinel = U32(sentinel_slot);
    if (sentinel == 0U) return;
    std::uintptr_t node = U32(sentinel);
    for (int count = 0; node != 0U && node != sentinel && count < kMaxListNodes; ++count)
    {
        if (!visit(node)) return;
        node = U32(node);
    }
}

std::uintptr_t VtableSlot(std::uintptr_t object, std::size_t slot)
{
    const std::uintptr_t vtable = U32(object);
    return vtable == 0U ? 0U : U32(vtable + slot * 4U);
}

bool CodeMatches(const FunctionSymbol& symbol)
{
    std::uint8_t live[kMaxSignatureBytes]{};
    return ReadBytes(game::Address(symbol.va), live, symbol.size) &&
        std::memcmp(live, symbol.bytes, symbol.size) == 0;
}

void CallWindowResize(std::uintptr_t window, int width, int height)
{
    int extent[2] = {width, height};
    const std::uintptr_t function = game::Address(sym::WindowResize.va);
    __asm
    {
        push ebx
        push 0  // force: still skip the work when the size is unchanged
        push 1  // notify: the window's OnResize runs, as when the player drags
        lea eax, extent
        mov ebx, window
        call function
        pop ebx
    }
}

void CallControlMove(std::uintptr_t control, int x, int y)
{
    int point[2] = {x, y};
    const std::uintptr_t function = game::Address(sym::ControlMove.va);
    __asm
    {
        push esi
        push edi
        mov esi, control
        lea edi, point
        call function
        pop edi
        pop esi
    }
}

void CallControlResize(std::uintptr_t control, int width, int height)
{
    int extent[2] = {width, height};
    const std::uintptr_t function = game::Address(sym::ControlResize.va);
    __asm
    {
        push esi
        push 1  // notify
        mov esi, control
        lea eax, extent
        call function
        pop esi
    }
}
}  // namespace

bool Available()
{
    static const bool available = game::IsExpectedBuild() &&
        CodeMatches(sym::WindowResize) && CodeMatches(sym::ControlMove) &&
        CodeMatches(sym::ControlResize) && CodeMatches(sym::WindowFindControl);
    return available;
}

Rect Screen()
{
    return {0, 0, I32(game::Address(sym::UiWidth.va)), I32(game::Address(sym::UiHeight.va))};
}

std::vector<Window> XmlWindows()
{
    std::vector<Window> windows;
    const std::uintptr_t manager = Manager();
    if (manager == 0U) return windows;
    WalkStdList(manager + kManagerXmlWindows, [&](std::uintptr_t node) {
        if (const std::uintptr_t window = U32(node + 8U)) windows.emplace_back(window);
        return true;
    });
    return windows;
}

std::vector<std::uintptr_t> DrawOrder()
{
    std::vector<std::uintptr_t> adapters;
    const std::uintptr_t manager = Manager();
    if (manager == 0U) return adapters;
    std::uintptr_t node = U32(manager + kManagerZHead);
    for (int count = 0; node != 0U && count < kMaxListNodes; ++count)
    {
        if (const std::uintptr_t adapter = U32(node + 8U)) adapters.push_back(adapter);
        node = U32(node);
    }
    return adapters;
}

Window FindWindowByName(const char* name)
{
    if (name == nullptr) return {};
    for (const Window& window : XmlWindows())
    {
        if (_stricmp(window.name().c_str(), name) == 0) return window;
    }
    return {};
}

std::string Window::name() const
{
    const std::uintptr_t def = U32(address_ + kWindowDef);
    // Windows made without a template have no def slot; the id copied from
    // the def tells a real one from whatever else sits at +0xb8.
    if (def == 0U || U32(def + kDefWindowId) != U32(address_ + kWindowId)) return {};
    return FixedString(def + kDefName);
}

int Window::window_id() const
{
    return I32(address_ + kWindowId);
}

Rect Window::rect() const
{
    const bool minimised = Byte(address_ + kWindowMinimised);
    return {I32(address_ + kWindowX), I32(address_ + kWindowY),
        I32(address_ + (minimised ? kWindowMinimisedWidth : kWindowWidth)),
        I32(address_ + (minimised ? kWindowMinimisedHeight : kWindowHeight))};
}

bool Window::shown() const
{
    return Byte(address_ + kWindowShown);
}

std::uintptr_t Window::adapter() const
{
    return U32(address_ + kWindowAdapter);
}

std::vector<Control> Window::controls() const
{
    std::vector<Control> controls;
    WalkStdList(address_ + kWindowControls, [&](std::uintptr_t node) {
        if (const std::uintptr_t control = U32(node + 0xcU)) controls.emplace_back(control);
        return true;
    });
    return controls;
}

Control Window::FindControl(int id) const
{
    for (const Control& control : controls())
    {
        if (control.id() == id) return control;
    }
    return {};
}

Control Window::FindControl(const char* template_name_or_label) const
{
    if (template_name_or_label == nullptr) return {};
    for (const Control& control : controls())
    {
        if (_stricmp(control.template_name().c_str(), template_name_or_label) == 0 ||
            _stricmp(control.label().c_str(), template_name_or_label) == 0)
            return control;
    }
    return {};
}

void Window::SetPos(int x, int y) const
{
    const std::uintptr_t adapter_address = adapter();
    if (!Available() || adapter_address == 0U ||
        U32(adapter_address) != game::Address(sym::XmlWindowAdapterVtable.va))
        return;
    reinterpret_cast<AdapterSetPosFn>(VtableSlot(adapter_address, kAdapterSetPosSlot))(
        reinterpret_cast<void*>(adapter_address), x, y);
}

void Window::Resize(int width, int height) const
{
    if (!Available() || address_ == 0U) return;
    CallWindowResize(address_, width, height);
}

void Window::SetShown(bool shown) const
{
    const std::uintptr_t adapter_address = adapter();
    // Writing +0x0c alone is undone by the adapter; its setter keeps both in
    // step and brings the window to the front when showing it.
    if (!Available() || adapter_address == 0U ||
        U32(adapter_address) != game::Address(sym::XmlWindowAdapterVtable.va))
        return;
    reinterpret_cast<AdapterSetShownFn>(VtableSlot(adapter_address, kAdapterSetShownSlot))(
        reinterpret_cast<void*>(adapter_address), shown);
}

int Control::id() const
{
    return I32(address_ + kControlId);
}

Rect Control::rect() const
{
    return {I32(address_ + kControlX), I32(address_ + kControlY),
        I32(address_ + kControlWidth), I32(address_ + kControlHeight)};
}

bool Control::shown() const
{
    return Byte(address_ + kControlShown);
}

std::uintptr_t Control::ControlDef() const
{
    const std::uintptr_t window = U32(address_ + kControlWindow);
    if (window == 0U) return 0U;
    const std::uintptr_t def = U32(window + kWindowDef);
    if (def == 0U || U32(def + kDefWindowId) != U32(window + kWindowId)) return 0U;
    const int control_id = id();
    std::uintptr_t found = 0U;
    WalkStdList(def + kDefControls, [&](std::uintptr_t node) {
        const std::uintptr_t control_def = U32(node + 8U);
        if (control_def != 0U && I32(control_def + kControlDefId) == control_id)
        {
            found = control_def;
            return false;
        }
        return true;
    });
    return found;
}

std::string Control::template_name() const
{
    const std::uintptr_t def = ControlDef();
    return def == 0U ? std::string() : FixedString(def + kControlDefTemplateName);
}

std::string Control::label() const
{
    const std::uintptr_t def = ControlDef();
    return def == 0U ? std::string() : FixedString(def + kControlDefLabel);
}

void Control::SetShown(bool shown) const
{
    // No setter exists; the draw gate reads this byte every frame.
    if (!Available() || address_ == 0U) return;
    const std::uint8_t value = shown ? 1U : 0U;
    WriteBytes(address_ + kControlShown, &value, 1);
}

void Control::SetPos(int x, int y) const
{
    if (!Available() || address_ == 0U) return;
    CallControlMove(address_, x, y);
}

void Control::Resize(int width, int height) const
{
    if (!Available() || address_ == 0U) return;
    CallControlResize(address_, width, height);
}

std::string Describe()
{
    std::string out;
    char line[256]{};
    const Rect screen = Screen();
    std::snprintf(line, sizeof(line), "UI %dx%d, build %s, setters %s\n", screen.width,
        screen.height, game::IsExpectedBuild() ? "expected" : "UNEXPECTED",
        Available() ? "available" : "off");
    out += line;
    for (const Window& window : XmlWindows())
    {
        const Rect r = window.rect();
        const std::string name = window.name();
        std::snprintf(line, sizeof(line), "window %-32s id=%-4d %s x=%d y=%d w=%d h=%d @%08x\n",
            name.empty() ? "(no template)" : name.c_str(), window.window_id(),
            window.shown() ? "shown " : "hidden", r.x, r.y, r.width, r.height,
            static_cast<unsigned>(window.address()));
        out += line;
        for (const Control& control : window.controls())
        {
            const Rect c = control.rect();
            std::snprintf(line, sizeof(line),
                "    control id=%-5d %-24s %-24s %s x=%d y=%d w=%d h=%d\n", control.id(),
                control.template_name().c_str(), control.label().c_str(),
                control.shown() ? "shown " : "hidden", c.x, c.y, c.width, c.height);
            out += line;
        }
    }
    return out;
}
namespace
{
void LogText(const std::string& text)
{
    const std::wstring wide(text.begin(), text.end());
    Log(L"ui", wide.c_str());
}

// One command line: move|resize <window> a b, show|hide <window>, chat <line>,
// cmove|cresize <window> <control id> a b, cshow|chide <window> <control id>.
void RunCommand(const std::string& line)
{
    char verb[16]{};
    char name[kNameLength + 1]{};
    int a = 0;
    int b = 0;
    int c = 0;
    const int fields = std::sscanf(line.c_str(), "%15s %32s %d %d %d", verb, name, &a, &b, &c);
    if (fields < 2) return;
    if (std::string(verb) == "chat")
    {
        // chat <line>: runs a chat line as if typed, btmod commands included.
        const std::size_t at = line.find("chat ");
        chat::SubmitAsTyped(line.substr(at + 5));
        LogText(line);
        return;
    }
    if (std::string(verb) == "wheel")
    {
        // wheel open <page> <slot> | wheel release (runs the slot)
        const std::string mode = name;
        if (mode == "open" && std::sscanf(line.c_str(), "%*s %*s %d %d", &a, &b) == 2)
            quickchat::DebugOpen(a - 1, b - 1);
        else if (mode == "release") quickchat::DebugRelease();
        else { LogText("usage: wheel open <page> <slot> | wheel release"); return; }
        LogText(line);
        return;
    }
    if (std::string(verb) == "inspect")
    {
        const std::string mode = name;
        if (mode == "on") { inspector::SetEnabled(true); inspector::Follow(); }
        else if (mode == "off") inspector::SetEnabled(false);
        else if (mode == "at" && std::sscanf(line.c_str(), "%*s %*s %d %d", &a, &b) == 2)
        {
            inspector::SetEnabled(true);
            inspector::PinAt(a, b);
        }
        else { LogText("usage: inspect on|off|at <x> <y>"); return; }
        LogText(line + " -> inspector " + (inspector::Enabled() ? "on" : "off"));
        return;
    }
    const Window window = FindWindowByName(name);
    if (!window)
    {
        LogText("no window named " + std::string(name));
        return;
    }
    const std::string v = verb;
    if (v == "move" && fields >= 4) window.SetPos(a, b);
    else if (v == "resize" && fields >= 4) window.Resize(a, b);
    else if (v == "show") window.SetShown(true);
    else if (v == "hide") window.SetShown(false);
    else if (v[0] == 'c' && fields >= 3)
    {
        const Control control = window.FindControl(a);
        if (!control)
        {
            LogText("no control " + std::to_string(a) + " in " + name);
            return;
        }
        if (v == "cmove" && fields >= 5) control.SetPos(b, c);
        else if (v == "cresize" && fields >= 5) control.Resize(b, c);
        else if (v == "cshow") control.SetShown(true);
        else if (v == "chide") control.SetShown(false);
        else return;
        const Rect r = control.rect();
        LogText(line + " -> control x=" + std::to_string(r.x) + " y=" + std::to_string(r.y) +
            " w=" + std::to_string(r.width) + " h=" + std::to_string(r.height) +
            (control.shown() ? " shown" : " hidden"));
        return;
    }
    else
    {
        LogText("unknown command: " + line);
        return;
    }
    const Rect r = window.rect();
    LogText(line + " -> x=" + std::to_string(r.x) + " y=" + std::to_string(r.y) +
        " w=" + std::to_string(r.width) + " h=" + std::to_string(r.height) +
        (window.shown() ? " shown" : " hidden"));
}
}  // namespace

void ServiceDumpRequest()
{
    static unsigned frame = 0;
    if (++frame % 60U != 0U) return;
    wchar_t game_path[MAX_PATH]{};
    if (GetModuleFileNameW(GetModuleHandleW(L"game1127.dll"), game_path, MAX_PATH) == 0) return;
    const std::filesystem::path folder = std::filesystem::path(game_path).parent_path();
    std::error_code error;
    const std::filesystem::path request = folder / L"btmod-ui-dump.request";
    if (std::filesystem::exists(request, error))
    {
        std::filesystem::remove(request, error);
        std::ofstream out(folder / L"btmod-ui.txt", std::ios::trunc);
        if (out) out << Describe();
        Log(L"ui", L"wrote btmod-ui.txt");
    }
    const std::filesystem::path commands = folder / L"btmod-ui.cmd";
    if (std::filesystem::exists(commands, error))
    {
        std::vector<std::string> lines;
        {
            std::ifstream in(commands);
            for (std::string line; std::getline(in, line);)
                if (!line.empty()) lines.push_back(line);
        }
        std::filesystem::remove(commands, error);
        for (const std::string& line : lines) RunCommand(line);
    }
}
}  // namespace btmod::ui
