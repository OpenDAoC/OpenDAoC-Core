// btmod UI: find game1127's XML windows by name and move, resize, show or
// hide them and their controls.
//
// Layouts come from RE of the XML UI system (0x4e0000-0x53ffff); see
// docs/runtime-btmod-core.md. Reads are safe from any thread. Every call that
// changes something (SetPos, Resize, SetShown, Control::*) must run on the
// game thread, from inside a btmod hook such as a draw or frame callback.
#pragma once

#include <cstdint>
#include <functional>
#include <string>
#include <vector>

namespace btmod::ui
{
struct Rect
{
    int x{};
    int y{};
    int width{};
    int height{};
};

namespace layout
{
// UI manager ([UiManager]).
inline constexpr std::uintptr_t kManagerZList = 0x6e8;  // custom list: +4 head, +8 tail, +0xc count
inline constexpr std::uintptr_t kManagerZHead = 0x6ec;  // node {next, prev, Adapter*}; head draws first
inline constexpr std::uintptr_t kManagerZTail = 0x6f0;  // topmost window
inline constexpr std::uintptr_t kManagerXmlWindows = 0x36f6c;  // std::list<XmlWindow*> sentinel pointer
// Adapter (every top-level window has one).
inline constexpr std::uintptr_t kAdapterHiddenByToggle = 0x18;  // byte, the hide-UI key
inline constexpr std::uintptr_t kAdapterShown = 0x1a;  // byte
inline constexpr std::uintptr_t kXmlAdapterWindow = 0x1c;  // XmlWindow* (XML adapters only)
inline constexpr std::uintptr_t kXmlAdapterId = 0x20;
inline constexpr std::size_t kAdapterSetPosSlot = 0x0c / 4;  // thiscall (int x, int y)
inline constexpr std::size_t kAdapterGetPosSlot = 0x10 / 4;  // thiscall (int*, int*)
inline constexpr std::size_t kAdapterWidthSlot = 0x14 / 4;
inline constexpr std::size_t kAdapterHeightSlot = 0x18 / 4;
inline constexpr std::size_t kAdapterSetShownSlot = 0x34 / 4;  // thiscall (bool), XML adapters
// XmlWindow.
inline constexpr std::uintptr_t kWindowShown = 0x0c;  // byte
inline constexpr std::uintptr_t kWindowId = 0x18;  // WindowId enum, from the def
inline constexpr std::uintptr_t kWindowX = 0x24;
inline constexpr std::uintptr_t kWindowY = 0x28;
inline constexpr std::uintptr_t kWindowWidth = 0x2c;
inline constexpr std::uintptr_t kWindowHeight = 0x30;
inline constexpr std::uintptr_t kWindowMinimisedWidth = 0x34;
inline constexpr std::uintptr_t kWindowMinimisedHeight = 0x38;
inline constexpr std::uintptr_t kWindowControls = 0x40;  // std::list sentinel; node {next, prev, id, Control*}
inline constexpr std::uintptr_t kWindowMinWidth = 0x4c;
inline constexpr std::uintptr_t kWindowMinHeight = 0x50;
inline constexpr std::uintptr_t kWindowMinimised = 0x55;  // byte
inline constexpr std::uintptr_t kWindowAdapter = 0x7c;
inline constexpr std::uintptr_t kWindowDef = 0xb8;  // WindowDef*, template windows only
// WindowDef (parsed template).
inline constexpr std::uintptr_t kDefControls = 0x04;  // std::list<ControlDef*> sentinel; value at node+8
inline constexpr std::uintptr_t kDefName = 0x1c;  // char[32]
inline constexpr std::uintptr_t kDefWindowId = 0x88;
// ControlDef.
inline constexpr std::uintptr_t kControlDefType = 0x04;
inline constexpr std::uintptr_t kControlDefId = 0x08;
inline constexpr std::uintptr_t kControlDefTemplateName = 0x20;  // char[32]
inline constexpr std::uintptr_t kControlDefLabel = 0x40;  // char[32]
// Control.
inline constexpr std::uintptr_t kControlX = 0x04;  // window relative
inline constexpr std::uintptr_t kControlY = 0x08;
inline constexpr std::uintptr_t kControlWidth = 0x0c;
inline constexpr std::uintptr_t kControlHeight = 0x10;
inline constexpr std::uintptr_t kControlId = 0x38;
inline constexpr std::uintptr_t kControlShown = 0x48;  // byte, read by the draw gate
inline constexpr std::uintptr_t kControlDisabled = 0x50;
inline constexpr std::uintptr_t kControlWindow = 0x54;
inline constexpr std::size_t kNameLength = 32;
}  // namespace layout

class Control
{
public:
    Control() = default;
    explicit Control(std::uintptr_t address) : address_(address) {}
    explicit operator bool() const { return address_ != 0U; }
    std::uintptr_t address() const { return address_; }

    int id() const;
    Rect rect() const;  // window relative
    bool shown() const;
    // Template and label from the window's definition ("" if none).
    std::string template_name() const;
    std::string label() const;

    void SetShown(bool shown) const;  // game thread
    void SetPos(int x, int y) const;  // game thread, window relative
    void Resize(int width, int height) const;  // game thread

private:
    std::uintptr_t ControlDef() const;
    std::uintptr_t address_{};
};

class Window
{
public:
    Window() = default;
    explicit Window(std::uintptr_t address) : address_(address) {}
    explicit operator bool() const { return address_ != 0U; }
    std::uintptr_t address() const { return address_; }

    // The XML template name ("" for windows not built from a template).
    std::string name() const;
    int window_id() const;
    Rect rect() const;  // UI space, as drawn (minimised size when minimised)
    bool shown() const;
    std::uintptr_t adapter() const;

    std::vector<Control> controls() const;
    Control FindControl(int id) const;
    // By ControlDef template name or label, case-insensitive.
    Control FindControl(const char* template_name_or_label) const;

    // All game thread. The game clamps to the screen and relays out controls.
    void SetPos(int x, int y) const;
    void Resize(int width, int height) const;
    void SetShown(bool shown) const;

private:
    std::uintptr_t address_{};
};

// UI space size ([UiWidth] x [UiHeight]).
Rect Screen();

// XML windows the manager knows, shown or not, in its creation order.
std::vector<Window> XmlWindows();

// Every top-level adapter in draw order (topmost last), XML or native.
std::vector<std::uintptr_t> DrawOrder();

// UI-space rects of every shown top-level window, XML or native, in draw
// order (topmost last). Native panels report their unscaled size.
std::vector<Rect> ShownWindowRects();

// First XML window whose template name matches, case-insensitive.
Window FindWindowByName(const char* name);

// True when the code the setters call is the code the layouts were taken
// from. Checked once; the setters do nothing when false.
bool Available();

// Human-readable list of every XML window and its controls.
std::string Describe();

// Call once per frame on the game thread. When btmod-ui-dump.request exists
// next to game1127.dll, writes Describe() to btmod-ui.txt and deletes the
// request: `type nul > btmod-ui-dump.request` while the game runs.
// Also runs, then deletes, btmod-ui.cmd: one command per line, results in
// btmod.log. move|resize <window> a b; show|hide <window>;
// cmove|cresize <window> <control id> a b; cshow|chide <window> <control id>.
void ServiceDumpRequest();
}  // namespace btmod::ui
