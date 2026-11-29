#include "character_creation_win.h"

#include "character_creation_glyphs.h"
#include "character_select_art_win.h"
#include "character_select_text_win.h"

#include <windows.h>

#include <d3d9.h>

#include <algorithm>
#include <array>
#include <atomic>
#include <cctype>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <map>
#include <mutex>
#include <optional>
#include <string>
#include <tuple>
#include <vector>

namespace btui::character_creation
{
namespace
{
using namespace btui::character_screen;

// --- The game --------------------------------------------------------------

// The creation screen object (0 while closed). Its step is +0xe55c: 4 race,
// class, sex and name; 5 face, size and attributes.
constexpr std::uintptr_t kCreationVa = 0x00f9387cU;
constexpr std::uintptr_t kStateOffset = 0xe55cU;
constexpr std::uintptr_t kRealmOffset = 0x48U;
constexpr int kStateRaceClass = 4;
constexpr int kStateCustomize = 5;
// Set (1) when the screen customizes an existing character (Customize on
// character select): it opens on step 5 with the character's race, class, sex
// and name, which cannot change; its Proceed sends the new looks.
constexpr std::uintptr_t kExistingOffset = 0xfa28U;
constexpr std::uintptr_t kMainWindowOffset = 0x0U;
constexpr std::uintptr_t kCustomizeWindowOffset = 0x4U;
constexpr std::uintptr_t kStatsWindowOffset = 0x8U;
constexpr std::uintptr_t kCameraOffset = 0x14U;
// The orbit camera's distance, between the head close-up (+0xe584) and the
// whole figure (+0xe580); the face step starts at the close-up, dragging with
// the right button zooms. 0x59ee41 (screen in EBX) places the camera from it.
constexpr std::uintptr_t kCameraDistanceOffset = 0xe57cU;
constexpr std::uintptr_t kCameraFarOffset = 0xe580U;
constexpr std::uintptr_t kCameraUpdateVa = 0x0059ee41U;
constexpr std::array<std::uint8_t, 5> kCameraUpdateBytes = {0x55, 0x8d, 0x6c, 0x24, 0x88};

// The creation frame 0x59d645 (creation object in ESI): frame begin, the 3D
// scene, the UI pass with the step's windows, then any message dialogs.
constexpr std::uintptr_t kFrameBeginCallVa = 0x0059d64aU;
constexpr std::uintptr_t kFrameBeginVa = 0x0065c380U;
constexpr std::uintptr_t kUiPassBeginCallVa = 0x0059d667U;
constexpr std::uintptr_t kUiPassBeginVa = 0x00575ff7U;
constexpr std::uintptr_t kUiPassEndCallVa = 0x0059d6beU;
constexpr std::uintptr_t kUiPassEndVa = 0x005760b3U;
// `mov eax, [ecx]; call [eax + 0x60]`: the customize window's draw, and the
// race and class window's (step 4) or the attributes window's (step 5).
constexpr std::uintptr_t kCustomizeDrawVa = 0x0059d689U;
constexpr std::uintptr_t kWindowDrawVa = 0x0059d697U;
constexpr std::array<std::uint8_t, 5> kWindowDrawBytes = {0x8b, 0x01, 0xff, 0x50, 0x60};
// The customize window's command handler (vtable slot +0x3c, thiscall, the
// control as its one argument).
constexpr std::uintptr_t kCustomizeVtableCommandVa = 0x0095ac98U + 0x3cU;
constexpr std::uintptr_t kCustomizeCommandVa = 0x005a0c57U;

// Base classes. 1.127 offers only the advanced classes: its creation tables
// ([eax] at 0x5b0350, rebuilt each time creation opens) are filled one
// 0x5b04c2 registration per class, into an array by class id at +0x38. The SI
// base classes are registered there too once every table is built, and the advanced
// classes kept out of the class list (a record's lowest expansion, +0x28, set
// past any); the server starts them as base classes and promotes them at 5.
// The last of the tables (after Albion's 0x5b0fe7, Midgard's 0x5b2558 and
// Hibernia's 0x5b3ab5, each of which makes its realm's races first: a class
// record links to its races' records, so a realm's classes need them).
constexpr std::uintptr_t kLastTablesCallVa = 0x005b0370U;
constexpr std::uintptr_t kLastTablesVa = 0x005b46b8U;
constexpr std::uintptr_t kRegisterClassVa = 0x005b04c2U;
constexpr std::uintptr_t kGameNewVa = 0x00769b30U;
constexpr std::uintptr_t kClassArrayOffset = 0x38U;
constexpr std::uintptr_t kRecordRealmOffset = 0x4U;
constexpr std::uintptr_t kRecordExpansionOffset = 0x28U;
constexpr int kHiddenExpansion = 100;
constexpr int kClassSlots = 64;

constexpr std::uintptr_t kCameraRendererOffset = 0x188U;
constexpr std::uintptr_t kRendererDeviceOffset = 0xa8U;
constexpr std::uintptr_t kCameraFrustumOffset = 0x128U;
constexpr std::uintptr_t kCameraSceneOffset = 0x154U;
constexpr std::uintptr_t kNodeFlagsOffset = 0x20U;
constexpr std::uintptr_t kNodeChildrenOffset = 0xb8U;
constexpr std::uintptr_t kNodeChildCountOffset = 0xbcU;
constexpr std::uintptr_t kPlainNodeVtable = 0x007b1c18U;
constexpr std::uint32_t kNodeHidden = 0x1U;

constexpr std::uintptr_t kUiWidthVa = 0x0167be74U;
constexpr std::uintptr_t kUiHeightVa = 0x0167be78U;
constexpr std::uintptr_t kUiCursorXVa = 0x0099dfe8U;
constexpr std::uintptr_t kUiCursorYVa = 0x0099dfecU;
constexpr std::uintptr_t kGameWindowVa = 0x00aa5a70U;

// XML windows: hidden flag, rectangle in UI pixels, child list (node: next +0,
// control +0xc).
constexpr std::uintptr_t kWindowHiddenOffset = 0xdU;
constexpr std::uintptr_t kWindowRectOffset = 0x24U;
constexpr std::uintptr_t kWindowChildrenOffset = 0x40U;
// Controls: rectangle (x, y, w, h, relative to the window), hit box, id, the
// shown flag; a button's label control; a label's text and colour.
constexpr std::uintptr_t kControlRectOffset = 0x4U;
constexpr std::uintptr_t kControlHitBoxOffset = 0x18U;
constexpr std::uintptr_t kControlIdOffset = 0x38U;
constexpr std::uintptr_t kControlShownOffset = 0x48U;
constexpr std::uintptr_t kControlDisabledOffset = 0x50U;
constexpr std::uintptr_t kButtonLabelOffset = 0x90U;
constexpr std::uintptr_t kLabelTextOffset = 0x7cU;
constexpr std::uintptr_t kLabelColourOffset = 0x80U;
// Edit boxes and text areas keep their text in a std::string here.
constexpr std::uintptr_t kControlStringOffset = 0x90U;
constexpr std::uintptr_t kButtonVtable = 0x00950b98U;
constexpr std::uintptr_t kLabelVtable = 0x00951810U;
constexpr std::uintptr_t kEditVtable = 0x00951020U;
constexpr std::uintptr_t kTextAreaVtable = 0x00951c50U;
constexpr int kOffScreen = -4000;
// Controls the stock XML parks far off screen are left out.
constexpr int kParkedBeyond = 2000;

// Step 4 (race and class window).
constexpr int kGenerateId = 1013;
constexpr int kFirstRaceId = 1014;
constexpr int kLastRaceId = 1018;
constexpr int kFirstClassId = 1021;
constexpr int kLastClassId = 1036;
constexpr int kMaleId = 1090;
constexpr int kFemaleId = 1091;
constexpr int kNameEditId = 1051;
constexpr int kRaceTextId = 1054;
constexpr int kClassTextId = 1055;
constexpr int kMainCancelId = 1067;
constexpr int kMainContinueId = 1068;
// Step 5 (customize window).
constexpr int kCustomizeCancelIcon = 1002;
constexpr int kCustomizeCancelLabel = 1039;
constexpr int kCustomizeContinueIcon = 1003;
constexpr int kCustomizeContinueLabel = 1068;
constexpr int kCustomizeBackIcon = 1004;
constexpr int kCustomizeBackLabel = 1041;
// The feature lock buttons (no use on the classic screen) stand in for Short,
// Average and Tall; their commands are caught.
constexpr std::array<int, 3> kSizeProxyIds = {1050, 1051, 1052};
// The customize window's feature labels ("Face", "Hair Color", "Size", ...),
// each with a left arrow, its value and a right arrow level with it (their ids
// differ from race to race).
constexpr int kFirstFeatureLabel = 1070;
constexpr int kLastFeatureLabel = 1089;
// Row labels stand at the window's left (value labels sit between the arrows).
constexpr int kFeatureLabelMaxX = 780;
// With the new character models (user.dat CatacombsFigures) the rows also
// have sliders (Nose, Eyes, Jaw, Ears, Mood, Skin Tone): value +0x9c, from 0
// to +0x94; the customize window's command for the slider sends the value.
constexpr std::uintptr_t kSliderVtable = 0x00951360U;
constexpr std::uintptr_t kSliderValueOffset = 0x9cU;
constexpr std::uintptr_t kSliderMaxOffset = 0x94U;
// Step 5 (attributes window).
constexpr int kFirstPlusId = 1031;
constexpr int kFirstMinusId = 1039;
constexpr int kFirstStatWordId = 1056;
constexpr int kFirstStatValueId = 1005;
constexpr int kPointsId = 1004;
constexpr int kStatTextId = 1076;
constexpr int kStatCount = 8;
// The points put into each attribute (eight ints, Strength to Charisma), as
// the creation screen keeps them (0x59c46e; 0x245bbc8 is what is left).
constexpr std::uintptr_t kRaisedStatsVa = 0x0245bba8U;

// Lowering a starting stat. A race stat above kStatLowerFloor may be taken down
// to it, kMaxLoweredPoints in all, each point one more to spend (the server's
// CharacterStatValidator holds the same rule). 1.127 has no such thing: its
// minus (0x59b2c1) only takes back points put in, and its plus (0x59b0e1)
// compares the points put in unsigned. Both are called from the attributes
// window's command loop (0x59cdbd) as stdcall (screen, stat index); those two
// calls are redirected, and a lowered stat is kept as negative points put in,
// which the create packet sends as is (each stat a byte, start + raised).
constexpr std::uintptr_t kStatPlusCallVa = 0x0059ce42U;
constexpr std::uintptr_t kStatPlusVa = 0x0059b0e1U;
constexpr std::uintptr_t kStatMinusCallVa = 0x0059ce50U;
constexpr std::uintptr_t kStatMinusVa = 0x0059b2c1U;
// Rewrites every attribute's value and the points left (stdcall, the screen).
constexpr std::uintptr_t kStatRefreshVa = 0x0059a8b0U;
// Puts every point back (30 left, nothing put in).
constexpr std::uintptr_t kStatResetVa = 0x0059c521U;
constexpr std::uintptr_t kPointsLeftVa = 0x0245bbc8U;
// The chosen race's starting stats, eight ints in the screen.
constexpr std::uintptr_t kStartingStatsOffset = 0x64U;
constexpr int kStatLowerFloor = 60;
constexpr int kMaxLoweredPoints = 10;

// How far below its start a stat may be lowered.
int MaxLowering(int start) { return std::clamp(start - kStatLowerFloor, 0, kMaxLoweredPoints); }
// What the game's plus charges for the next point (0x59b0e1).
int NextPointCost(int raised) { return raised >= 15 ? 3 : raised >= 10 ? 2 : 1; }

// One page: the race and class step only lasts until its first frame. 1.127
// goes on to the face and attributes step (0x59c806, stdcall, the screen) once
// the server has checked the name; here it goes on at once, and the name is
// checked when the player proceeds: the race and class step's Continue
// (0x59abc1, screen in EAX; it only acts while that step shows) sends the
// check, and the reply (0x59e0b3) calls 0x59c806 at 0x59e101 when it passes,
// which is redirected to create the character instead.
constexpr std::uintptr_t kFaceStepVa = 0x0059c806U;
constexpr std::uintptr_t kNameCheckVa = 0x0059abc1U;
constexpr std::uintptr_t kNamePassedCallVa = 0x0059e101U;
// The race and class window's command slot (thiscall, the control), which the
// face step's clicks on race, class, sex and Generate go through.
constexpr std::uintptr_t kMainCommandVa = 0x005a0689U;
// The name as typed (char[], the name box shows it).
constexpr std::uintptr_t kNameVa = 0x0245bb68U;
// The customize window's buttons that stand in for Generate on the face step
// (its Realm button) and for the race, class and sex plates (its Race/Class
// button, under the whole column).
constexpr int kCustomizeNameProxy = 1014;
// The customize window's Random (a random face, hair and size).
constexpr int kCustomizeRandomId = 1028;
// The race and class window's chosen race, class and sex (indices of its
// buttons from 1014, 1021 and 1090).
constexpr std::uintptr_t kChosenRaceOffset = 0x130U;
constexpr std::uintptr_t kChosenClassOffset = 0x134U;
constexpr std::uintptr_t kChosenSexOffset = 0x138U;
// The chosen race, class and sex the screen keeps.
constexpr std::uintptr_t kChosenVa = 0x0245bb80U;
constexpr int kCustomizeRealmIcon = 1013;
constexpr int kCustomizeRealmLabel = 1040;

// --- The classic layout, in the 800 x 600 art's pixels ----------------------

// The art is laid over the 1024 x 768 UI at this scale.
constexpr float kArtScale = 1024.0f / 800.0f;
// The lettering textures' scale over the art (make_art.py TEXT_SCALE).
constexpr float kTextScale = static_cast<float>(character_creation_glyphs::kScale);
constexpr float kPlateWidth = 97.0f;
constexpr float kPlateHeight = 23.0f;
constexpr float kColumnA = 8.0f;
constexpr float kColumnB = 109.0f;
constexpr float kColumnMiddle = 57.0f;
constexpr float kLeftCentre = 104.0f;
constexpr float kRaceHeadingTop = 89.0f;
// Below a group of plates, the next heading; below a heading, its plates.
constexpr float kHeadingGap = 3.0f;
constexpr float kHeadingToPlates = 24.0f;
constexpr float kFeatureGap = 12.0f;
constexpr float kFeaturePitch = 28.0f;
constexpr float kLeftBottom = 560.0f;
constexpr float kFeatureMinusX = 33.0f;
constexpr float kFeaturePlusX = 160.0f;
constexpr float kIconSize = 16.0f;
// Top: the name.
constexpr float kNameHeadingCentre = 251.0f;
constexpr float kNameHeadingTop = 7.0f;
constexpr float kNameBoxLeft = 307.0f;
constexpr float kNameBoxTop = 5.0f;
constexpr float kNameBoxRight = 503.0f;
constexpr float kNameBoxBottom = 27.0f;
constexpr float kGenerateLeft = 203.0f;
constexpr float kGenerateTop = 32.0f;
// Right: the attributes.
constexpr float kPointsCentre = 685.0f;
constexpr float kPointsHeadingTop = 25.0f;
constexpr float kPointsBoxLeft = 637.0f;
constexpr float kPointsBoxTop = 50.0f;
constexpr float kPointsBoxRight = 733.0f;
constexpr float kPointsBoxBottom = 72.0f;
constexpr float kStatFirstCentre = 122.0f;
constexpr float kStatPitch = 36.0f;
// Re-allocate (points still to be freed by lowering stats over 60), a row of
// its own between Points Left and the attributes: the word, then its box.
constexpr float kReallocTop = 79.0f;
constexpr float kReallocWordCentre = 668.0f;
constexpr float kReallocBoxLeft = 722.0f;
constexpr float kReallocBoxRight = 758.0f;
constexpr float kReallocBoxTop = 80.0f;
constexpr float kReallocBoxBottom = 100.0f;
constexpr float kReallocLeft = 622.0f;
constexpr float kStatMinusX = 611.0f;
constexpr float kStatValueCentre = 646.0f;
constexpr float kStatPlusX = 664.0f;
constexpr float kStatWordX = 694.0f;
constexpr float kStatWordWidth = 92.0f;
constexpr float kStatWordHeight = 18.0f;
constexpr float kStatsWindowLeft = 600.0f;
constexpr float kStatsWindowTop = 80.0f;
constexpr float kStatsWindowRight = 794.0f;
constexpr float kStatsWindowBottom = 385.0f;
// The description box.
constexpr float kDescLeft = 578.0f;
constexpr float kDescTop = 391.0f;
constexpr float kDescRight = 794.0f;
constexpr float kDescBottom = 545.0f;
constexpr float kDescPadding = 6.0f;
// Bottom: Cancel, Short / Average / Tall, Proceed.
constexpr float kBigWordWidth = 109.0f;
constexpr float kBigWordHeight = 23.0f;
constexpr float kCancelLeft = 13.0f;
constexpr float kProceedLeft = 676.0f;
constexpr float kBigWordTop = 567.0f;
constexpr std::array<float, 3> kSizeLefts = {253.0f, 354.0f, 455.0f};
constexpr float kSizeTop = 569.0f;
constexpr std::array<const char*, 3> kSizeWords = {"Short", "Average", "Tall"};

// SI's colours: the headings' blue, and the plates' words.
constexpr D3DCOLOR kHeadingColour = 0xFF62B6D4U;
constexpr D3DCOLOR kNormalColour = 0xFFFFFFFFU;
constexpr D3DCOLOR kHoverColour = 0xFFFFF200U;
constexpr D3DCOLOR kSelectedColour = 0xFFFF0000U;
constexpr D3DCOLOR kDisabledColour = 0xFF757575U;
constexpr D3DCOLOR kRaisedColour = 0xFFE8C46AU;
constexpr D3DCOLOR kLoweredColour = 0xFFD8907AU;
constexpr D3DCOLOR kFrameOuter = 0xFF5D5E5DU;
constexpr D3DCOLOR kFrameInner = 0xFF232425U;
constexpr D3DCOLOR kBoxFill = 0xFF000000U;
constexpr D3DCOLOR kDescFill = 0x90000000U;
constexpr D3DCOLOR kBodyColour = 0xFFE8E2D6U;
constexpr D3DCOLOR kShadowColour = 0xC0000000U;

// The figure, where the 2001 screen put it: in the archway, on its round
// floor. Shares of
// the fitted 4:3 rectangle; the creation camera shows the figure (feet to
// head) this high and this far from the view's centre at frustum scale 1.
constexpr float kFigureCentreX = 0.5f;
constexpr float kFigureCentreY = 0.575f;
constexpr float kFigureHeight = 0.575f;
constexpr float kViewFigureX = 0.0f;
// On the face step the game moves the camera aside (0x59ee41 adds a sideways
// offset there), leaving the figure this far left of the view's centre.
constexpr float kViewFigureXCustomize = -0.095f;
constexpr float kViewFigureY = -0.038f;
constexpr float kViewFigureHeight = 0.379f;

enum class Look
{
    Normal,
    Hover,
    Selected,
    Disabled,
};

struct ArtRect
{
    float left;
    float top;
    float right;
    float bottom;
    bool Contains(float x, float y) const { return x >= left && x < right && y >= top && y < bottom; }
};

ArtRect Plate(float left, float top) { return {left, top, left + kPlateWidth, top + kPlateHeight}; }

// --- Reading the game -------------------------------------------------------

LogFunction g_log{};
std::uintptr_t g_frame_begin = kFrameBeginVa;
std::uintptr_t g_ui_pass_begin = kUiPassBeginVa;
std::uintptr_t g_ui_pass_end = kUiPassEndVa;
std::uintptr_t g_customize_command = kCustomizeCommandVa;

std::mutex g_mutex;
bool g_fitted{};
UiArea g_area;
std::optional<D3DVIEWPORT9> g_full_viewport;
std::optional<DWORD> g_colour_writes;
// The overlay is drawn once a frame, after the step's main window.
bool g_overlay_drawn{};
// The camera's own frustum, and the one this patch last gave it.
std::uintptr_t g_camera{};
Frustum g_camera_frustum;
Frustum g_written_frustum;
std::uintptr_t g_camera_update = kCameraUpdateVa;
int g_camera_state{};

// Looking closer at the figure: the wheel (or a right drag, as the stock
// screen said) zooms in towards the height under the cursor (the face, the
// boots), the figure staying centred across; zooming out goes back the same
// way. g_zoom is how many times larger than the whole figure, easing to
// g_zoom_target; g_pan_y where the view is centred up and down, in the whole
// figure's view (-1 to 1 edge to edge).
constexpr float kMaxZoom = 4.0f;
constexpr float kWheelZoomStep = 1.25f;
// Each frame the zoom goes this share of the way to its target.
constexpr float kZoomEase = 0.25f;
float g_zoom = 1.0f;
float g_zoom_target = 1.0f;
float g_pan_y{};
// The height zoomed towards (-1 bottom to 1 top of the view, the frustum's way).
float g_zoom_anchor_y{};
// Zoomed in, the figure is kept between the side columns.
constexpr float kFigureClipLeft = 210.0f;
constexpr float kFigureClipRight = 576.0f;
constexpr float kFigureClipTop = 58.0f;
constexpr float kFigureClipBottom = 564.0f;
bool g_figure_clipped{};
// Zooming asked for since the last frame: wheel notches (in, positive) and
// a right drag's rise in client pixels (up zooms in), with where it was.
std::atomic<int> g_wheel{};
std::atomic<int> g_drag_rise{};
POINT g_drag_at{};
POINT g_wheel_at{};
bool g_right_down{};
int g_drag_last_y{};
HWND GameWindow();

// What the description box shows: the race or the class, whichever was last
// chosen, or the attribute last clicked.
enum class Described { Race, Class, Stat };
Described g_described = Described::Race;
int g_described_stat{};
std::array<int, 3> g_described_choices{-1, -1, -1};

struct Control
{
    std::uintptr_t address{};
    int id{};
    std::uintptr_t vtable{};
};

// Each window's controls as the stock XML placed them, so parked ones stay
// parked once this patch has moved the rest.
// (The game makes new windows and controls at addresses it used before, so a
// control is known by its address and id, and everything is forgotten when a
// new creation screen opens: a reused address must not inherit another
// control's place, which hid race and class buttons now and then.)
struct KnownControl
{
    int id{};
    std::array<int, 4> rect{};
};
struct WindowControls
{
    std::uintptr_t screen{};
    std::uintptr_t window{};
    std::map<std::uintptr_t, KnownControl> original;
};
std::array<WindowControls, 3> g_windows;

std::string ReadCString(std::uintptr_t address, std::size_t limit = 256)
{
    std::string text;
    if (address == 0U) return text;
    for (std::size_t i = 0; i < limit; ++i)
    {
        char c{};
        if (!ReadGame(address + i, &c) || c == '\0') break;
        text.push_back(c);
    }
    return text;
}

// MSVC std::string: 16-byte buffer or pointer, then size and capacity.
std::string ReadStdString(std::uintptr_t address)
{
    std::uint32_t size{};
    std::uint32_t capacity{};
    if (!ReadGame(address + 0x10U, &size) || !ReadGame(address + 0x14U, &capacity) || size > 32768U)
        return {};
    std::uintptr_t data = address;
    if (capacity >= 16U && !ReadGame(address, &data)) return {};
    return ReadCString(data, size);
}

std::wstring Widen(const std::string& text)
{
    if (text.empty()) return {};
    const int length = MultiByteToWideChar(CP_ACP, 0, text.data(), static_cast<int>(text.size()), nullptr, 0);
    std::wstring wide(static_cast<std::size_t>(std::max(length, 0)), L'\0');
    if (length > 0) MultiByteToWideChar(CP_ACP, 0, text.data(), static_cast<int>(text.size()), wide.data(), length);
    return wide;
}

std::vector<Control> Controls(std::uintptr_t window)
{
    std::vector<Control> controls;
    std::uintptr_t head{};
    std::uintptr_t node{};
    if (window == 0U || !ReadGame(window + kWindowChildrenOffset, &head) || head == 0U || !ReadGame(head, &node))
        return controls;
    for (int guard = 0; node != head && node != 0U && guard < 256; ++guard)
    {
        Control control;
        if (ReadGame(node + 0xcU, &control.address) && control.address != 0U &&
            ReadGame(control.address, &control.vtable) && ReadGame(control.address + kControlIdOffset, &control.id))
            controls.push_back(control);
        if (!ReadGame(node, &node)) break;
    }
    return controls;
}

std::uintptr_t CreationScreen()
{
    std::uintptr_t screen{};
    ReadGame(kCreationVa, &screen);
    return screen;
}

WindowControls& Originals(int slot, std::uintptr_t window)
{
    WindowControls& known = g_windows[static_cast<std::size_t>(slot)];
    const std::uintptr_t screen = CreationScreen();
    if (known.window != window || known.screen != screen)
    {
        known.screen = screen;
        known.window = window;
        known.original.clear();
    }
    return known;
}

std::array<int, 4> OriginalRect(WindowControls& known, const Control& control)
{
    const auto found = known.original.find(control.address);
    if (found != known.original.end() && found->second.id == control.id) return found->second.rect;
    KnownControl entry;
    entry.id = control.id;
    ReadGame(control.address + kControlRectOffset, &entry.rect);
    known.original[control.address] = entry;
    return entry.rect;
}

bool Parked(const std::array<int, 4>& rect)
{
    return rect[0] >= kParkedBeyond || rect[1] >= kParkedBeyond || rect[0] <= -kParkedBeyond;
}

// A window's controls by id, those the XML parked off screen left out.
struct Window
{
    std::uintptr_t address{};
    std::map<int, std::vector<Control>> by_id;
    const Control* Find(int id) const
    {
        const auto found = by_id.find(id);
        return found == by_id.end() || found->second.empty() ? nullptr : &found->second.front();
    }
    // Of the controls sharing `id`, the one with this vtable.
    const Control* Find(int id, std::uintptr_t vtable) const
    {
        const auto found = by_id.find(id);
        if (found == by_id.end()) return nullptr;
        for (const Control& control : found->second)
            if (control.vtable == vtable) return &control;
        return nullptr;
    }
};

Window ReadWindow(int slot, std::uintptr_t address, bool keep_parked = false)
{
    Window window;
    window.address = address;
    if (address == 0U) return window;
    WindowControls& known = Originals(slot, address);
    for (const Control& control : Controls(address))
    {
        if (!keep_parked && Parked(OriginalRect(known, control))) continue;
        window.by_id[control.id].push_back(control);
    }
    return window;
}

std::uintptr_t LabelOf(const Control& control)
{
    if (control.vtable == kLabelVtable) return control.address;
    std::uintptr_t label{};
    if (control.vtable == kButtonVtable && ReadGame(control.address + kButtonLabelOffset, &label)) return label;
    return 0U;
}

std::string LabelText(const Control* control)
{
    if (control == nullptr) return {};
    const std::uintptr_t label = LabelOf(*control);
    std::uintptr_t text{};
    if (label == 0U || !ReadGame(label + kLabelTextOffset, &text)) return {};
    return ReadCString(text, 64);
}

// A button's state, from its label's colour: red when chosen, grey when it
// cannot be chosen.
Look LabelLook(const Control* control)
{
    if (control == nullptr) return Look::Disabled;
    const std::uintptr_t label = LabelOf(*control);
    std::array<float, 4> colour{};
    if (label == 0U || !ReadGame(label + kLabelColourOffset, &colour)) return Look::Normal;
    if (colour[0] > 0.8f && colour[1] < 0.4f && colour[2] < 0.4f) return Look::Selected;
    if (std::max({colour[0], colour[1], colour[2]}) < 0.7f) return Look::Disabled;
    return Look::Normal;
}

bool Shown(const Control& control)
{
    std::uint8_t shown{};
    return ReadGame(control.address + kControlShownOffset, &shown) && shown != 0U;
}

// --- The model: what the classic screen shows -------------------------------

struct Choice
{
    const Control* control{};
    std::string text;
    Look look{Look::Normal};
    ArtRect rect{};
};

struct Feature
{
    std::string label;
    const Control* minus{};
    const Control* plus{};
    // A slider row: no arrows, - and + step the slider.
    const Control* slider{};
    // Which of its options shows ("3"), as the stock rows numbered them.
    std::string value;
    float centre_y{};
    // The row's span: the whole left column, or half of it when there are many.
    float left{8.0f};
    float right{206.0f};
};

struct Model
{
    int state{};
    // Customizing an existing character (kExistingOffset).
    bool existing{};
    // Typing the name: the race and class step is active, the page the same.
    bool typing{};
    int realm{};
    Window main;
    Window customize;
    Window stats;
    std::vector<Choice> races;
    std::vector<Choice> classes;
    std::vector<Choice> sexes;
    std::vector<Feature> features;
    std::string name;
    bool name_focused{};
    // The race's, the class's and the last clicked attribute's descriptions;
    // the box shows the one last chosen (DescriptionOf).
    std::string race_text;
    std::string class_text;
    std::string stat_text;
    std::string points;
    std::array<std::string, kStatCount> values;
    // How far each attribute has been raised with the points.
    std::array<int, kStatCount> raised{};
    // The race's starting stats and the points left to spend.
    std::array<int, kStatCount> start{};
    int left{};
    int size_index{-1};
    const Control* size_left{};
    const Control* size_right{};
    const Control* size_value{};
    // The left column's plates, for going back from the face step.
    ArtRect left_block{};
    float heading_class_top{};
    float heading_sex_top{};
    // Random, under the face rows.
    const Control* random{};
    ArtRect random_rect{};
};

std::vector<Choice> ReadChoices(const Window& window, int first, int last, std::uintptr_t chosen_offset = 0U)
{
    int chosen = -1;
    if (chosen_offset != 0U) ReadGame(window.address + chosen_offset, &chosen);
    std::vector<Choice> choices;
    for (int id = first; id <= last; ++id)
    {
        const Control* control = window.Find(id, kButtonVtable);
        if (control == nullptr || !Shown(*control)) continue;
        Choice choice;
        choice.control = control;
        choice.text = LabelText(control);
        if (choice.text.empty()) continue;
        choice.look = LabelLook(control);
        // The window reddens its chosen label only when it draws.
        if (chosen_offset != 0U)
        {
            if (id - first == chosen) choice.look = Look::Selected;
            else if (choice.look == Look::Selected) choice.look = Look::Normal;
        }
        choices.push_back(choice);
    }
    return choices;
}

// Two plates a row, an odd last one centred, from `top`; returns the bottom.
float LayPlates(std::vector<Choice>& choices, float top, float pitch)
{
    for (std::size_t i = 0; i < choices.size(); ++i)
    {
        const float row_top = top + pitch * static_cast<float>(i / 2U);
        const bool alone = i + 1U == choices.size() && i % 2U == 0U;
        choices[i].rect = Plate(alone ? kColumnMiddle : i % 2U == 0U ? kColumnA : kColumnB, row_top);
    }
    const std::size_t rows = (choices.size() + 1U) / 2U;
    return rows == 0U ? top : top + pitch * static_cast<float>(rows - 1U) + kPlateHeight;
}

int SizeIndex(const std::string& text)
{
    std::string lower = text;
    std::transform(lower.begin(), lower.end(), lower.begin(), [](unsigned char c) { return static_cast<char>(std::tolower(c)); });
    if (lower.empty()) return -1;
    // Small / Medium / Large on 1.127 ("Very ..." counts with its side).
    for (const char* word : {"short", "small", "little", "tiny"})
        if (lower.find(word) != std::string::npos) return 0;
    for (const char* word : {"tall", "large", "big", "huge"})
        if (lower.find(word) != std::string::npos) return 2;
    return 1;
}

std::string FeatureName(const std::string& label)
{
    if (label == "Face") return "Select Face";
    return label;
}

// The customize window's rows: each feature label with the two buttons and
// the value label level with it, as the XML placed them.
struct FeatureControls
{
    std::string label;
    const Control* left{};
    const Control* value{};
    const Control* right{};
    const Control* slider{};
};

std::vector<FeatureControls> ReadFeatureRows(const Window& w)
{
    std::vector<FeatureControls> rows;
    WindowControls& known = g_windows[1];
    // (Ids are not unique: a row's label and another row's value can share
    // one, e.g. Hibernia's "Size" and "Average" are both 1080.)
    std::vector<const Control*> labels;
    for (int id = kFirstFeatureLabel; id <= kLastFeatureLabel; ++id)
        if (const auto found = w.by_id.find(id); found != w.by_id.end())
            for (const Control& control : found->second)
                if (control.vtable == kLabelVtable) labels.push_back(&control);
    std::sort(labels.begin(), labels.end(), [&](const Control* a, const Control* b) {
        return OriginalRect(known, *a)[1] < OriginalRect(known, *b)[1];
    });
    for (const Control* label : labels)
    {
        FeatureControls row;
        row.label = LabelText(label);
        if (row.label.empty()) continue;
        const std::array<int, 4> at = OriginalRect(known, *label);
        if (at[0] > kFeatureLabelMaxX) continue;
        std::vector<std::pair<int, const Control*>> buttons;
        std::vector<std::pair<int, const Control*>> values;
        for (const auto& [other_id, controls] : w.by_id)
            for (const Control& control : controls)
            {
                if (&control == label) continue;
                const std::array<int, 4> rect = OriginalRect(known, control);
                if (std::abs(rect[1] - at[1]) > 8 || rect[0] <= at[0]) continue;
                if (control.vtable == kButtonVtable && Shown(control)) buttons.emplace_back(rect[0], &control);
                if (control.vtable == kLabelVtable) values.emplace_back(rect[0], &control);
                if (control.vtable == kSliderVtable && Shown(control)) row.slider = &control;
            }
        if (buttons.size() < 2U)
        {
            if (row.slider != nullptr) rows.push_back(row);
            continue;
        }
        row.slider = nullptr;
        std::sort(buttons.begin(), buttons.end(), [](const auto& a, const auto& b) { return a.first < b.first; });
        row.left = buttons[0].second;
        row.right = buttons[1].second;
        for (const auto& [x, control] : values)
            if (x > buttons[0].first && x < buttons[1].first) row.value = control;
        rows.push_back(row);
    }
    return rows;
}

// A row's option as a number: a slider's step from 1, or the number the
// arrows' value label ends with ("Face 3", "Hair Color 2"); none for words
// such as a size.
std::string FeatureValue(const FeatureControls& row)
{
    if (row.slider != nullptr)
    {
        int value{};
        if (!ReadGame(row.slider->address + kSliderValueOffset, &value) || value < 0) return {};
        return std::to_string(value + 1);
    }
    const std::string text = LabelText(row.value);
    std::size_t start = text.size();
    while (start > 0U && std::isdigit(static_cast<unsigned char>(text[start - 1U])) != 0) --start;
    return start < text.size() ? text.substr(start) : std::string{};
}

// The screen whose name is being typed (its race and class step active).
std::uintptr_t g_typing_screen{};

bool Existing(std::uintptr_t screen)
{
    std::uint8_t existing{};
    return ReadGame(screen + kExistingOffset, &existing) && existing != 0U;
}

Model ReadModel(std::uintptr_t screen, int state)
{
    Model model;
    model.state = state;
    ReadGame(screen + kRealmOffset, &model.realm);
    model.existing = Existing(screen);
    std::uintptr_t main{};
    std::uintptr_t customize{};
    std::uintptr_t stats{};
    ReadGame(screen + kMainWindowOffset, &main);
    ReadGame(screen + kCustomizeWindowOffset, &customize);
    ReadGame(screen + kStatsWindowOffset, &stats);
    model.main = ReadWindow(0, main);
    model.typing = state == kStateRaceClass && g_typing_screen == screen && customize != 0U;
    if (model.typing) state = model.state = kStateCustomize;
    if (state == kStateCustomize)
    {
        model.customize = ReadWindow(1, customize);
        model.random = model.customize.Find(kCustomizeRandomId, kButtonVtable);
        model.stats = ReadWindow(2, stats);
    }

    model.races = ReadChoices(model.main, kFirstRaceId, kLastRaceId, kChosenRaceOffset);
    model.classes = ReadChoices(model.main, kFirstClassId, kLastClassId, kChosenClassOffset);
    model.sexes = ReadChoices(model.main, kMaleId, kFemaleId, kChosenSexOffset);
    if (const Control* edit = model.main.Find(kNameEditId, kEditVtable))
    {
        std::string text = ReadStdString(edit->address + kControlStringOffset);
        // The edit box shows its caret as '<' while it has the focus.
        model.name_focused = text.find('<') != std::string::npos;
        text.erase(std::remove(text.begin(), text.end(), '<'), text.end());
        model.name = text;
    }

    if (state == kStateCustomize)
    {
        // The feature rows the customize window has for this race; its size
        // row is Short, Average and Tall.
        for (const FeatureControls& row : ReadFeatureRows(model.customize))
        {
            if (row.label == "Size")
            {
                model.size_left = row.left;
                model.size_right = row.right;
                model.size_value = row.value;
                model.size_index = SizeIndex(LabelText(row.value));
                continue;
            }
            Feature feature;
            feature.label = FeatureName(row.label);
            feature.minus = row.left;
            feature.plus = row.right;
            feature.slider = row.slider;
            feature.value = FeatureValue(row);
            model.features.push_back(feature);
        }
        if (const Control* text = model.stats.Find(kStatTextId, kTextAreaVtable))
            model.stat_text = ReadStdString(text->address + kControlStringOffset);
        model.points = LabelText(model.stats.Find(kPointsId, kLabelVtable));
        for (int i = 0; i < kStatCount; ++i)
            model.values[static_cast<std::size_t>(i)] = LabelText(model.stats.Find(kFirstStatValueId + i, kLabelVtable));
        ReadGame(kRaisedStatsVa, &model.raised);
        ReadGame(screen + kStartingStatsOffset, &model.start);
        ReadGame(kPointsLeftVa, &model.left);
    }
    if (const Control* text = model.main.Find(kClassTextId, kTextAreaVtable))
        model.class_text = ReadStdString(text->address + kControlStringOffset);
    if (const Control* text = model.main.Find(kRaceTextId, kTextAreaVtable))
        model.race_text = ReadStdString(text->address + kControlStringOffset);
    if (state == kStateRaceClass)
    {
        model.features.clear();
        for (const char* label : {"Hair Color", "Select Face"})
        {
            Feature feature;
            feature.label = label;
            model.features.push_back(feature);
        }
    }

    // The left column, closed up a little if a realm has many classes.
    for (const float pitch : {26.0f, 25.0f, 24.0f})
    {
        float y = kRaceHeadingTop + kHeadingToPlates;
        y = LayPlates(model.races, y, pitch);
        model.heading_class_top = y + kHeadingGap;
        y = LayPlates(model.classes, model.heading_class_top + kHeadingToPlates, pitch);
        model.heading_sex_top = y + kHeadingGap;
        y = LayPlates(model.sexes, model.heading_sex_top + kHeadingToPlates, pitch);
        model.left_block = {kColumnA, kRaceHeadingTop, kColumnB + kPlateWidth, y};
        float feature_y = y + kFeatureGap + kPlateHeight * 0.5f;
        const bool two_columns = model.features.size() > 6U;
        for (std::size_t i = 0; i < model.features.size(); ++i)
        {
            Feature& feature = model.features[i];
            const std::size_t row = two_columns ? i / 2U : i;
            feature.centre_y = feature_y + kFeaturePitch * static_cast<float>(row);
            if (two_columns)
            {
                feature.left = i % 2U == 0U ? kColumnA : kColumnB;
                feature.right = feature.left + kPlateWidth;
            }
        }
        const std::size_t rows = two_columns ? (model.features.size() + 1U) / 2U : model.features.size();
        const float last = feature_y + kFeaturePitch * static_cast<float>(rows == 0U ? 0U : rows - 1U);
        model.random_rect = Plate(kColumnMiddle, last + kPlateHeight * 0.5f + 6.0f);
        if (model.random_rect.bottom <= kLeftBottom) break;
    }
    return model;
}

// --- Placing the game's controls under the classic words --------------------

struct UiBox
{
    int x;
    int y;
    int width;
    int height;
};

UiBox ToUi(const ArtRect& rect)
{
    const auto px = [](float v) { return static_cast<int>(std::lround(v * kArtScale)); };
    return {px(rect.left), px(rect.top), px(rect.right) - px(rect.left), px(rect.bottom) - px(rect.top)};
}

void SetRect(const Control* control, const UiBox& box, int origin_x = 0, int origin_y = 0)
{
    if (control == nullptr) return;
    const std::array<int, 4> rect = {box.x - origin_x, box.y - origin_y, box.width, box.height};
    WriteGame(control->address + kControlRectOffset, rect);
    // The whole of what is drawn takes the click, not just the stock art's size.
    const std::array<int, 4> hit_box = {0, 0, box.height, box.width};
    WriteGame(control->address + kControlHitBoxOffset, hit_box);
}

void Park(const Control* control)
{
    SetRect(control, {kOffScreen, kOffScreen, 1, 1});
}

void ParkAll(const Window& window, const std::vector<int>& keep)
{
    for (const auto& [id, controls] : window.by_id)
    {
        if (std::find(keep.begin(), keep.end(), id) != keep.end()) continue;
        for (const Control& control : controls)
            if (control.vtable == kButtonVtable || control.vtable == kEditVtable) Park(&control);
    }
}

ArtRect CancelRect() { return {kCancelLeft, kBigWordTop, kCancelLeft + kBigWordWidth, kBigWordTop + kBigWordHeight}; }
ArtRect ProceedRect() { return {kProceedLeft, kBigWordTop, kProceedLeft + kBigWordWidth, kBigWordTop + kBigWordHeight}; }
ArtRect NameRect() { return {kNameBoxLeft, kNameBoxTop, kNameBoxRight, kNameBoxBottom}; }
ArtRect StatMinus(int i)
{
    const float cy = kStatFirstCentre + kStatPitch * static_cast<float>(i);
    return {kStatMinusX, cy - kIconSize * 0.5f, kStatMinusX + kIconSize, cy + kIconSize * 0.5f};
}
ArtRect StatPlus(int i)
{
    const float cy = kStatFirstCentre + kStatPitch * static_cast<float>(i);
    return {kStatPlusX, cy - kIconSize * 0.5f, kStatPlusX + kIconSize, cy + kIconSize * 0.5f};
}
ArtRect StatWord(int i)
{
    const float cy = kStatFirstCentre + kStatPitch * static_cast<float>(i);
    return {kStatWordX, cy - kStatWordHeight * 0.5f, kStatWordX + kStatWordWidth, cy + kStatWordHeight * 0.5f};
}
// The row's - and + : at the left column's own places when it has the column,
// at a half's edges otherwise.
bool WideRow(const Feature& f) { return f.right - f.left > kPlateWidth + 1.0f; }
ArtRect FeatureMinus(const Feature& f)
{
    const float x = WideRow(f) ? kFeatureMinusX : f.left + 1.0f;
    return {x, f.centre_y - kIconSize * 0.5f, x + kIconSize, f.centre_y + kIconSize * 0.5f};
}
ArtRect FeaturePlus(const Feature& f)
{
    const float x = WideRow(f) ? kFeaturePlusX : f.right - kIconSize - 1.0f;
    return {x, f.centre_y - kIconSize * 0.5f, x + kIconSize, f.centre_y + kIconSize * 0.5f};
}

void PlaceMain(const Model& model)
{
    const Window& w = model.main;
    std::vector<int> keep = {kNameEditId, kRaceTextId, kClassTextId};
    for (const auto* group : {&model.races, &model.classes, &model.sexes})
        for (const Choice& choice : *group)
        {
            SetRect(choice.control, ToUi(choice.rect));
            keep.push_back(choice.control->id);
        }
    SetRect(w.Find(kGenerateId, kButtonVtable), ToUi(Plate(kGenerateLeft, kGenerateTop)));
    keep.push_back(kGenerateId);
    SetRect(w.Find(kNameEditId, kEditVtable), ToUi(NameRect()));
    // Cancel and Continue are a label (and a parked button) each.
    if (const auto found = w.by_id.find(kMainCancelId); found != w.by_id.end())
        for (const Control& control : found->second) SetRect(&control, ToUi(CancelRect()));
    if (const auto found = w.by_id.find(kMainContinueId); found != w.by_id.end())
        for (const Control& control : found->second) SetRect(&control, ToUi(ProceedRect()));
    keep.push_back(kMainCancelId);
    keep.push_back(kMainContinueId);
    ParkAll(w, keep);
}

void PlaceCustomize(const Model& model)
{
    const Window& w = model.customize;
    std::vector<int> keep;
    for (const Feature& feature : model.features)
    {
        if (feature.slider != nullptr)
        {
            Park(feature.slider);
            continue;
        }
        SetRect(feature.minus, ToUi(FeatureMinus(feature)));
        SetRect(feature.plus, ToUi(FeaturePlus(feature)));
        keep.push_back(feature.minus->id);
        keep.push_back(feature.plus->id);
    }
    if (model.random != nullptr)
    {
        SetRect(model.random, ToUi(model.random_rect));
        keep.push_back(kCustomizeRandomId);
    }
    for (std::size_t i = 0; i < kSizeProxyIds.size(); ++i)
    {
        const Control* proxy = w.Find(kSizeProxyIds[i], kButtonVtable);
        SetRect(proxy, ToUi(Plate(kSizeLefts[i], kSizeTop)));
        // The size lock comes disabled; as Tall it must take clicks.
        if (proxy != nullptr) WriteGame(proxy->address + kControlDisabledOffset, std::uint32_t{0});
        keep.push_back(kSizeProxyIds[i]);
    }
    for (const int id : {kCustomizeCancelIcon, kCustomizeCancelLabel})
        SetRect(w.Find(id, kButtonVtable), ToUi(CancelRect())), keep.push_back(id);
    for (const int id : {kCustomizeContinueIcon, kCustomizeContinueLabel})
        SetRect(w.Find(id, kButtonVtable), ToUi(ProceedRect())), keep.push_back(id);
    // An existing character keeps its race, class, sex and name: those
    // stand-ins stay parked.
    if (!model.existing)
    {
        // Race, class or sex: back to the first step.
        for (const int id : {kCustomizeBackIcon, kCustomizeBackLabel})
            SetRect(w.Find(id, kButtonVtable), ToUi(model.left_block)), keep.push_back(id);
        SetRect(w.Find(kCustomizeNameProxy, kButtonVtable), ToUi(NameRect()));
        keep.push_back(kCustomizeNameProxy);
        for (const int id : {kCustomizeRealmIcon, kCustomizeRealmLabel})
            SetRect(w.Find(id, kButtonVtable), ToUi(Plate(kGenerateLeft, kGenerateTop))), keep.push_back(id);
    }
    ParkAll(w, keep);
}

void PlaceStats(const Model& model)
{
    const Window& w = model.stats;
    if (w.address == 0U) return;
    // Shown, and only as large as the attribute rows, so the customize window
    // under it keeps its clicks.
    WriteGame(w.address + kWindowHiddenOffset, std::uint8_t{0});
    const UiBox box = ToUi({kStatsWindowLeft, kStatsWindowTop, kStatsWindowRight, kStatsWindowBottom});
    WriteGame(w.address + kWindowRectOffset, std::array<int, 4>{box.x, box.y, box.width, box.height});
    std::vector<int> keep;
    for (int i = 0; i < kStatCount; ++i)
    {
        SetRect(w.Find(kFirstMinusId + i, kButtonVtable), ToUi(StatMinus(i)), box.x, box.y);
        SetRect(w.Find(kFirstPlusId + i, kButtonVtable), ToUi(StatPlus(i)), box.x, box.y);
        SetRect(w.Find(kFirstStatWordId + i, kButtonVtable), ToUi(StatWord(i)), box.x, box.y);
        keep.insert(keep.end(), {kFirstMinusId + i, kFirstPlusId + i, kFirstStatWordId + i});
    }
    ParkAll(w, keep);
}

// --- Drawing ----------------------------------------------------------------

// Art pixels to window pixels, for the fitted rectangle of `viewport`.
struct Mapper
{
    float left{};
    float top{};
    float scale{};
    float X(float art) const { return std::round(left + art * scale); }
    float Y(float art) const { return std::round(top + art * scale); }
};

Mapper MapperFor(const D3DVIEWPORT9& viewport, const UiArea& area)
{
    Mapper m;
    m.left = static_cast<float>(viewport.X) + std::round(static_cast<float>(viewport.Width) * area.left);
    m.top = static_cast<float>(viewport.Y) + std::round(static_cast<float>(viewport.Height) * area.top);
    m.scale = std::round(static_cast<float>(viewport.Width) * area.width) / 800.0f;
    return m;
}

D3DCOLOR LookColour(Look look)
{
    switch (look)
    {
    case Look::Hover: return kHoverColour;
    case Look::Selected: return kSelectedColour;
    case Look::Disabled: return kDisabledColour;
    default: return kNormalColour;
    }
}

// The plate strip's columns: grey, yellow, white and red lettering.
int PlateColumn(Look look)
{
    switch (look)
    {
    case Look::Hover: return 1;
    case Look::Selected: return 3;
    case Look::Disabled: return 0;
    default: return 2;
    }
}

struct Scene
{
    IDirect3DDevice9* device{};
    Mapper map;
    character_select_art::Texture plate;
    character_select_art::Texture glyphs;
    character_select_art::Texture words;
    character_select_art::Texture stat_words;
    character_select_art::Texture big_words;
    character_select_art::Texture buttons;
    DrawList art;
    DrawList text;
    DrawList tip_back;
    DrawList tip_text;
    float cursor_x{};
    float cursor_y{};
    bool pressed{};
};

void Image(Scene& s, const character_select_art::Texture& t, const ArtRect& rect, float u0, float v0, float u1,
    float v1, D3DCOLOR colour = 0xFFFFFFFFU)
{
    if (t.texture == nullptr) return;
    std::vector<Vertex> quad;
    AppendQuad(quad, s.map.X(rect.left) - 0.5f, s.map.Y(rect.top) - 0.5f, s.map.X(rect.right) - 0.5f,
        s.map.Y(rect.bottom) - 0.5f, colour, u0 / t.texture_width, v0 / t.texture_height, u1 / t.texture_width,
        v1 / t.texture_height);
    s.art.textured.emplace_back(t.texture, std::move(quad));
}

const character_creation_glyphs::Glyph* FindGlyph(char c)
{
    for (const auto& glyph : character_creation_glyphs::kGlyphs)
        if (glyph.letter == c) return &glyph;
    return nullptr;
}

float WordWidth(const std::string& word)
{
    float width = 0.0f;
    for (const char c : word)
    {
        const auto* glyph = FindGlyph(c);
        width += glyph != nullptr ? static_cast<float>(glyph->width) : static_cast<float>(character_creation_glyphs::kSpace);
    }
    return width;
}

const character_creation_glyphs::WordStrip* FindWord(const std::string& word)
{
    for (const auto& strip : character_creation_glyphs::kWords)
        if (word == strip.text) return &strip;
    return nullptr;
}

// A word in the SI lettering, its row's top at `top`, centred on `centre`
// (shrunk to `max_width` if it is wider): as SI drew it where it did, joined
// up from its letters otherwise.
void Word(Scene& s, const std::string& word, float centre, float top, D3DCOLOR colour, float max_width = 1e9f)
{
    if (word.empty()) return;
    if (const auto* strip = FindWord(word); strip != nullptr && s.words.texture != nullptr)
    {
        const float w = std::min(static_cast<float>(strip->width), max_width);
        const float row = static_cast<float>(character_creation_glyphs::kRowHeight);
        const float left = centre - w * 0.5f;
        const float line = static_cast<float>(strip->line) * row;
        Image(s, s.words, {left, top, left + w, top + row}, static_cast<float>(strip->x) * kTextScale,
            line * kTextScale, static_cast<float>(strip->x + strip->width) * kTextScale, (line + row) * kTextScale,
            colour);
        return;
    }
    if (s.glyphs.texture == nullptr) return;
    const float natural = WordWidth(word);
    const float squeeze = natural > max_width ? max_width / natural : 1.0f;
    const float k = static_cast<float>(character_creation_glyphs::kScale);
    const float row = static_cast<float>(character_creation_glyphs::kRowHeight);
    float x = centre - natural * squeeze * 0.5f;
    std::vector<Vertex> quads;
    for (const char c : word)
    {
        const auto* glyph = FindGlyph(c);
        if (glyph == nullptr)
        {
            x += static_cast<float>(character_creation_glyphs::kSpace) * squeeze;
            continue;
        }
        const float w = static_cast<float>(glyph->width) * squeeze;
        // Sub-pixel placement: the letters join as they did on the plates.
        const float left = s.map.left + x * s.map.scale;
        const float right = s.map.left + (x + w) * s.map.scale;
        const float y0 = s.map.Y(top);
        const float y1 = y0 + row * s.map.scale;
        AppendQuad(quads, left - 0.5f, y0 - 0.5f, right - 0.5f, y1 - 0.5f, colour,
            static_cast<float>(glyph->x) * k / s.glyphs.texture_width, 0.0f,
            static_cast<float>(glyph->x + glyph->width) * k / s.glyphs.texture_width,
            row * k / s.glyphs.texture_height);
        x += w;
    }
    s.art.textured.emplace_back(s.glyphs.texture, std::move(quads));
}

void PlateButton(Scene& s, const ArtRect& rect, const std::string& word, Look look)
{
    if (look == Look::Normal && rect.Contains(s.cursor_x, s.cursor_y)) look = Look::Hover;
    const int column = PlateColumn(look);
    Image(s, s.plate, rect, static_cast<float>(column) * kPlateWidth * 2.0f, 0.0f,
        static_cast<float>(column + 1) * kPlateWidth * 2.0f, kPlateHeight * 2.0f);
    Word(s, word, (rect.left + rect.right) * 0.5f, rect.top, LookColour(look), kPlateWidth - 6.0f);
}

// SI's + and - (row 0 plus, row 1 minus; normal, lit, white, red).
// The arrow art is grey already: a dead attribute arrow (nothing it could do)
// is faded out (a dark tint breaks the + into pieces) rather than greyed,
// to read at a glance against the usual disabled grey.
constexpr D3DCOLOR kDeadArrowColour = 0x48A0A0A0U;

void Icon(Scene& s, const ArtRect& rect, bool plus, bool enabled, D3DCOLOR disabled_colour = 0xFF707070U)
{
    int column = 0;
    if (enabled && rect.Contains(s.cursor_x, s.cursor_y)) column = s.pressed ? 3 : 1;
    const float row = plus ? 0.0f : 32.0f;
    Image(s, s.buttons, rect, static_cast<float>(column) * 32.0f, row, static_cast<float>(column + 1) * 32.0f,
        row + 32.0f, enabled ? 0xFFFFFFFFU : disabled_colour);
}

void BoxFrame(Scene& s, const ArtRect& rect, D3DCOLOR fill)
{
    const float l = s.map.X(rect.left);
    const float t = s.map.Y(rect.top);
    const float r = s.map.X(rect.right);
    const float b = s.map.Y(rect.bottom);
    const float e = std::max(1.0f, std::round(s.map.scale));
    const auto quad = [&](float a, float bb, float c, float d, D3DCOLOR colour) {
        AppendQuad(s.art.plain, a - 0.5f, bb - 0.5f, c - 0.5f, d - 0.5f, colour);
    };
    if ((fill >> 24U) != 0U) quad(l, t, r, b, fill);
    quad(l, t, r, t + e, kFrameOuter);
    quad(l, b - e, r, b, kFrameOuter);
    quad(l, t, l + e, b, kFrameOuter);
    quad(r - e, t, r, b, kFrameOuter);
    quad(l + e, t + e, r - e, t + 2 * e, kFrameInner);
    quad(l + e, t + e, l + 2 * e, b - e, kFrameInner);
}

// GDI text at the window's own pixels.
void Text(Scene& s, const std::wstring& text, character_select_text::Face face, float art_height, float art_x,
    float art_y, D3DCOLOR colour, float art_max_width, bool centred = false, bool wrap = false,
    float art_max_height = 0.0f)
{
    if (text.empty()) return;
    int pixels = std::max(8, static_cast<int>(std::lround(art_height * s.map.scale)));
    const int max_width = std::max(8, static_cast<int>(art_max_width * s.map.scale));
    character_select_text::Rendered rendered;
    // Long descriptions get smaller until they fit their box.
    for (int attempt = 0; attempt < 6; ++attempt)
    {
        rendered = character_select_text::Render(s.device, text, face, pixels, max_width, wrap);
        if (art_max_height <= 0.0f || rendered.texture == nullptr ||
            static_cast<float>(rendered.height) <= art_max_height * s.map.scale || pixels <= 9)
            break;
        pixels = std::max(9, pixels * 9 / 10);
    }
    if (rendered.texture == nullptr) return;
    float x = s.map.X(art_x);
    const float y = s.map.Y(art_y);
    if (centred) x = std::round(x - static_cast<float>(rendered.width) * 0.5f);
    for (const auto& [dx, dy, c] : {std::tuple{1.0f, 1.0f, kShadowColour}, std::tuple{0.0f, 0.0f, colour}})
    {
        std::vector<Vertex> quad;
        AppendQuad(quad, x + dx - 0.5f, y + dy - 0.5f, x + dx + static_cast<float>(rendered.width) - 0.5f,
            y + dy + static_cast<float>(rendered.height) - 0.5f, c);
        s.text.textured.emplace_back(rendered.texture, std::move(quad));
    }
}

// The game reddens a choice's label under the cursor as it does the chosen
// one, so under the cursor a plate keeps the look it had without it (SI's
// yellow unless it was the chosen one).
std::map<std::uintptr_t, Look> g_resting_looks;

Look ChoiceLook(const Scene& s, const Choice& choice)
{
    const std::uintptr_t key = choice.control != nullptr ? choice.control->address : 0U;
    if (!choice.rect.Contains(s.cursor_x, s.cursor_y))
    {
        if (g_resting_looks.size() > 256U) g_resting_looks.clear();
        g_resting_looks[key] = choice.look;
        return choice.look;
    }
    if (choice.look != Look::Selected) return choice.look;
    const auto found = g_resting_looks.find(key);
    return found != g_resting_looks.end() && found->second == Look::Selected ? Look::Selected : Look::Normal;
}

// What each base class becomes at level 5: the classes Blackthorn's trainers
// promote to, described as the trainer describes them (MasterTrainer.cs).
struct Promotion
{
    const char* name;
    const char* text;
};
struct ClassTip
{
    int realm;
    const char* base;
    std::vector<Promotion> becomes;
};

const std::vector<ClassTip>& ClassTips()
{
    static const std::vector<ClassTip> tips = {
        {1, "Fighter",
            {{"Armsman", "Defensive heavy tank, uses shields, polearms, and two-handed weapons."},
                {"Mercenary", "Offensive light tank, uses dual-wielding weapons."},
                {"Paladin", "Defensive hybrid tank, supports allies with chants and strong survivability."},
                {"Reaver", "Offensive hybrid tank that combines flexible weapons with life-drain and utility magic."}}},
        {1, "Acolyte",
            {{"Cleric", "Primary support healer offering powerful healing and buffs."},
                {"Friar", "Secondary support monk, combines melee combat with healing."}}},
        {1, "Rogue",
            {{"Infiltrator", "Stealth assassin, dual-wields poisoned weapons."},
                {"Minstrel", "Stealth-capable disruptor that provides speed, crowd control, and melee utility."},
                {"Scout", "Long-range archer specializing in powerful bow attacks, stealth, and shield defense."}}},
        {1, "Mage",
            {{"Cabalist", "Debuffing utility mage, main assist caster."},
                {"Sorcerer", "Crowd control utility mage, uses mind magic to control pets and foes."}}},
        {1, "Elementalist",
            {{"Theurgist", "Utility petcaster, summons timed elemental pets."},
                {"Wizard", "Pure offensive caster, deals massive elemental magic damage."}}},
        {1, "Disciple",
            {{"Necromancer", "Pet-based disruptor mage that channels magic through an undead servant."}}},
        {2, "Viking",
            {{"Berserker", "Offensive light tank, uses dual wielding left axe and frenzies into a berserk state."},
                {"Savage", "Offensive light tank that dual wields claws, sacrifices its own HP for combat boosts."},
                {"Skald", "Melee support hybrid that provides speed, combat songs, and utility magic."},
                {"Thane", "Offensive hybrid tank, uses powerful lightning magic."},
                {"Warrior", "Defensive heavy tank, uses two handed weapons."}}},
        {2, "Mystic",
            {{"Bonedancer", "Offensive caster, commands many undead minions."},
                {"Runemaster", "Offensive mage, main assist caster of Midgard."},
                {"Spiritmaster", "Pet caster using spirit companions and debuff utility."}}},
        {2, "Seer",
            {{"Healer", "Primary support class with strong crowd control and healing."},
                {"Shaman", "Support caster focused on buffs, endurance regeneration, and disease."}}},
        {2, "Rogue",
            {{"Hunter", "Ranged stealth archer that fights alongside a beast companion and wields spears."},
                {"Shadowblade", "Stealth assassin specializing in dual-wielding poisoned weapons."}}},
        {3, "Guardian",
            {{"Blademaster", "Offensive light tank, dual wields weapons and can summon a 3rd blade."},
                {"Champion", "Offensive hybrid tank that weakens enemies with debuffs."},
                {"Hero", "Defensive heavy tank with strong survivability, uses large weaponry."}}},
        {3, "Stalker",
            {{"Nightshade", "Stealth assassin, dual wields poisoned weapons."},
                {"Ranger", "Stealth archer capable of both ranged attacks and dual-wielding."}}},
        {3, "Naturalist",
            {{"Bard", "Secondary support class, provides speed, crowd control, healing and songs."},
                {"Druid", "Primary support that uses a nature pet, responsible for healing and buffs."},
                {"Warden", "Defensive secondary support, uses heals and powerful group spells."}}},
        {3, "Magician",
            {{"Eldritch", "Offensive utility mage, uses light, mana, and void magic to cripple enemies."},
                {"Enchanter", "Pet caster specializing in enchanted companions, main assist caster."},
                {"Mentalist", "Flexible mage that controls the mind of pets and foes, can support or damage."}}},
        {3, "Forester",
            {{"Animist", "Unique pet-oriented caster that summons stationary mushroom turrets."},
                {"Valewalker", "Scythe-wielding hybrid that can melee and cast nature-based magic."}}},
    };
    return tips;
}

// The races each level 5 class takes, as the server's classes allow them
// (GameServer/playerclasses: EligibleRaces).
const std::vector<std::string>* PromotionRaces(const char* name)
{
    static const std::map<std::string, std::vector<std::string>> races = {
        {"Armsman", {"Avalonian", "Briton", "Highlander", "Inconnu", "Saracen"}},
        {"Mercenary", {"Avalonian", "Briton", "Highlander", "Inconnu", "Saracen"}},
        {"Paladin", {"Avalonian", "Briton", "Highlander", "Saracen"}},
        {"Reaver", {"Briton", "Inconnu", "Saracen"}},
        {"Cleric", {"Avalonian", "Briton", "Highlander"}},
        {"Friar", {"Briton"}},
        {"Infiltrator", {"Briton", "Inconnu", "Saracen"}},
        {"Minstrel", {"Briton", "Highlander", "Saracen"}},
        {"Scout", {"Briton", "Highlander", "Inconnu", "Saracen"}},
        {"Cabalist", {"Avalonian", "Briton", "Inconnu", "Saracen"}},
        {"Sorcerer", {"Avalonian", "Briton", "Inconnu", "Saracen"}},
        {"Theurgist", {"Avalonian", "Briton"}},
        {"Wizard", {"Avalonian", "Briton"}},
        {"Necromancer", {"Briton", "Inconnu", "Saracen"}},
        {"Berserker", {"Dwarf", "Norseman", "Troll", "Valkyn"}},
        {"Savage", {"Dwarf", "Kobold", "Norseman", "Troll", "Valkyn"}},
        {"Skald", {"Dwarf", "Kobold", "Norseman", "Troll"}},
        {"Thane", {"Dwarf", "Norseman", "Troll"}},
        {"Warrior", {"Dwarf", "Kobold", "Norseman", "Troll", "Valkyn"}},
        {"Bonedancer", {"Kobold", "Troll", "Valkyn"}},
        {"Runemaster", {"Dwarf", "Kobold", "Norseman"}},
        {"Spiritmaster", {"Kobold", "Norseman"}},
        {"Healer", {"Dwarf", "Norseman"}},
        {"Shaman", {"Kobold", "Troll"}},
        {"Hunter", {"Dwarf", "Kobold", "Norseman", "Valkyn"}},
        {"Shadowblade", {"Kobold", "Norseman", "Valkyn"}},
        {"Blademaster", {"Celt", "Elf", "Firbolg"}},
        {"Champion", {"Celt", "Elf", "Lurikeen"}},
        {"Hero", {"Celt", "Firbolg", "Lurikeen", "Sylvan"}},
        {"Nightshade", {"Elf", "Lurikeen"}},
        {"Ranger", {"Celt", "Elf", "Lurikeen"}},
        {"Bard", {"Celt", "Firbolg"}},
        {"Druid", {"Celt", "Firbolg", "Sylvan"}},
        {"Warden", {"Celt", "Firbolg", "Sylvan"}},
        {"Eldritch", {"Elf", "Lurikeen"}},
        {"Enchanter", {"Elf", "Lurikeen"}},
        {"Mentalist", {"Celt", "Elf", "Lurikeen"}},
        {"Animist", {"Celt", "Firbolg", "Sylvan"}},
        {"Valewalker", {"Celt", "Firbolg", "Sylvan"}},
    };
    const auto found = races.find(name);
    return found == races.end() ? nullptr : &found->second;
}

std::string RaceJoin(const std::vector<std::string>& names)
{
    std::string text;
    for (std::size_t i = 0; i < names.size(); ++i)
    {
        if (i > 0) text += i + 1 == names.size() ? " or " : ", ";
        text += names[i];
    }
    return text;
}

// The chosen race's name as the game shows it.
std::string ChosenRace(const Model& m)
{
    for (const Choice& choice : m.races)
        if (choice.look == Look::Selected) return choice.text;
    return {};
}

// "Half Ogre" as the server names it, "HalfOgre".
std::string RaceKey(std::string name)
{
    name.erase(std::remove(name.begin(), name.end(), ' '), name.end());
    return name;
}

const ClassTip* FindClassTip(int realm, const std::string& name)
{
    for (const ClassTip& tip : ClassTips())
        if (tip.realm == realm && name == tip.base) return &tip;
    return nullptr;
}

constexpr float kTipWidth = 250.0f;
constexpr float kTipGap = 8.0f;
constexpr float kTipPadding = 7.0f;
constexpr float kTipTitleHeight = 15.0f;
constexpr float kTipNameHeight = 13.0f;
constexpr float kTipBodyHeight = 11.5f;
constexpr float kTipLineGap = 4.0f;
constexpr D3DCOLOR kTipFill = 0xEC050505U;
constexpr D3DCOLOR kTipTitleColour = 0xFF62B6D4U;
constexpr D3DCOLOR kTipNameColour = 0xFFE8C46AU;
constexpr D3DCOLOR kTipClosedColour = 0xFF6E6E6EU;
constexpr D3DCOLOR kTipReasonColour = 0xFFB0574CU;

struct TipPiece
{
    character_select_text::Rendered text;
    D3DCOLOR colour;
    float gap_after;
};

character_select_text::Rendered TipText(Scene& s, const std::string& text, character_select_text::Face face, float height)
{
    const int width = static_cast<int>((kTipWidth - 2.0f * kTipPadding) * s.map.scale);
    return character_select_text::Render(s.device, Widen(text), face,
        std::max(8, static_cast<int>(std::lround(height * s.map.scale))), width, true);
}

float TipHeight(const Scene& s, const std::vector<TipPiece>& pieces)
{
    float height = 2.0f * kTipPadding * s.map.scale;
    for (const TipPiece& piece : pieces)
        height += static_cast<float>(piece.text.height) + piece.gap_after * s.map.scale;
    return height;
}

// A tooltip box holding `pieces`, its top left at (left, top) in window pixels.
void DrawTip(Scene& s, const std::vector<TipPiece>& pieces, float left, float top)
{
    const float right = left + std::round(kTipWidth * s.map.scale);
    const float bottom = top + std::round(TipHeight(s, pieces));
    const float e = std::max(1.0f, std::round(s.map.scale));
    const auto quad = [&](float a, float b, float c, float d, D3DCOLOR colour) {
        AppendQuad(s.tip_back.plain, a - 0.5f, b - 0.5f, c - 0.5f, d - 0.5f, colour);
    };
    quad(left, top, right, bottom, kTipFill);
    quad(left, top, right, top + e, kFrameOuter);
    quad(left, bottom - e, right, bottom, kFrameOuter);
    quad(left, top, left + e, bottom, kFrameOuter);
    quad(right - e, top, right, bottom, kFrameOuter);
    quad(left + e, top + e, right - e, top + 2 * e, kFrameInner);
    quad(left + e, top + e, left + 2 * e, bottom - e, kFrameInner);

    float y = top + std::round(kTipPadding * s.map.scale);
    const float x = left + std::round(kTipPadding * s.map.scale);
    for (const TipPiece& piece : pieces)
    {
        if (piece.text.texture == nullptr) continue;
        std::vector<Vertex> q;
        AppendQuad(q, x - 0.5f, y - 0.5f, x + static_cast<float>(piece.text.width) - 0.5f,
            y + static_cast<float>(piece.text.height) - 0.5f, piece.colour);
        s.tip_text.textured.emplace_back(piece.text.texture, std::move(q));
        y += static_cast<float>(piece.text.height) + std::round(piece.gap_after * s.map.scale);
    }
}

// Beside a hovered base class plate: what it becomes at level 5.
void ClassTooltip(Scene& s, const Model& m)
{
    const Choice* hovered = nullptr;
    for (const Choice& choice : m.classes)
        if (choice.rect.Contains(s.cursor_x, s.cursor_y)) hovered = &choice;
    if (hovered == nullptr) return;
    const ClassTip* tip = FindClassTip(m.realm, hovered->text);
    if (tip == nullptr) return;

    const auto render = [&](const std::string& text, character_select_text::Face face, float height) {
        return TipText(s, text, face, height);
    };
    std::vector<TipPiece> pieces;
    pieces.push_back({render(std::string(tip->base) + " becomes, at level 5:", character_select_text::Face::Name,
                          kTipTitleHeight),
        kTipTitleColour, kTipLineGap * 1.5f});
    // Greyed, with the reason, where the chosen race cannot take it.
    const std::string race = ChosenRace(m);
    for (const Promotion& p : tip->becomes)
    {
        const std::vector<std::string>* open = PromotionRaces(p.name);
        const bool closed = !race.empty() && open != nullptr &&
            std::find(open->begin(), open->end(), RaceKey(race)) == open->end();
        pieces.push_back({render(p.name, character_select_text::Face::Name, kTipNameHeight),
            closed ? kTipClosedColour : kTipNameColour, 1.0f});
        pieces.push_back({render(p.text, character_select_text::Face::Body, kTipBodyHeight),
            closed ? kTipClosedColour : kBodyColour, closed ? 1.0f : kTipLineGap});
        if (closed)
        {
            const bool vowel = std::string("AEIOU").find(race.front()) != std::string::npos;
            const std::string reason = std::string("Not open to ") + (vowel ? "an " : "a ") + race +
                ". Open to: " + RaceJoin(*open) + ".";
            pieces.push_back({render(reason, character_select_text::Face::Body, kTipBodyHeight), kTipReasonColour,
                kTipLineGap});
        }
    }
    // Right of the left column (never over a plate), kept inside the 600 rows.
    const float left = s.map.X(kColumnB + kPlateWidth + kTipGap);
    float top = s.map.Y(hovered->rect.top);
    top = std::min(top, s.map.Y(600.0f) - TipHeight(s, pieces) - s.map.scale * 4.0f);
    DrawTip(s, pieces, left, top);
}

// The Re-allocate row: points that can still be freed by lowering stats over
// the floor. Always shown on the attributes step; greyed at 0, as for a race
// with no stat over the floor (`eligible` false).
struct Realloc
{
    bool shown{};
    bool eligible{};
    int left{};
    int lowered{};
};

Realloc ReallocOf(const Model& m)
{
    Realloc r;
    int room = 0;
    for (int i = 0; i < kStatCount; ++i)
    {
        const int raised = m.raised[static_cast<std::size_t>(i)];
        r.lowered += std::max(0, -raised);
        room += MaxLowering(m.start[static_cast<std::size_t>(i)]) - std::max(0, -raised);
    }
    r.shown = m.state != kStateRaceClass;
    r.eligible = room + r.lowered > 0;
    r.left = std::max(0, std::min(kMaxLoweredPoints - r.lowered, room));
    return r;
}

ArtRect ReallocRect() { return {kReallocLeft, kReallocTop, kReallocBoxRight, kReallocBoxBottom + 2.0f}; }

// Left of a hovered Re-allocate row: how lowering stats works.
void ReallocTooltip(Scene& s, const Model& m)
{
    const Realloc r = ReallocOf(m);
    if (!r.shown || !ReallocRect().Contains(s.cursor_x, s.cursor_y)) return;
    using character_select_text::Face;
    std::vector<TipPiece> pieces;
    pieces.push_back({TipText(s, "Re-allocate", Face::Name, kTipTitleHeight), kTipTitleColour, kTipLineGap * 1.5f});
    pieces.push_back({TipText(s,
                          "A stat that starts above 60 can be lowered. Each point taken off is one more point to "
                          "spend on other stats, at the usual cost. You may re-allocate up to 10 points in this way.",
                          Face::Body, kTipBodyHeight),
        kBodyColour, kTipLineGap});
    pieces.push_back({TipText(s, "A re-allocated stat may not be lowered below 60.", Face::Name, kTipNameHeight),
        kTipNameColour, 1.0f});
    pieces.push_back({TipText(s,
                          "Press - on a stat at its starting value to take a point from it, and + to give it back. "
                          "Lowered stats show in red.",
                          Face::Body, kTipBodyHeight),
        kBodyColour, kTipLineGap});
    const std::string count = !r.eligible ? "This race has no stat above 60, so it has nothing to re-allocate."
        : r.left > 0     ? std::to_string(r.left) + (r.left == 1 ? " point" : " points") + " can still be freed."
        : r.lowered >= kMaxLoweredPoints ? "All 10 are taken. Raise a lowered stat to free one again."
                                         : "Every stat over 60 is already lowered as far as it can go.";
    pieces.push_back(
        {TipText(s, count, Face::Body, kTipBodyHeight), r.left > 0 ? kTipNameColour : kTipClosedColour, 0.0f});
    // Left of the attributes, its top level with the row.
    DrawTip(s, pieces, s.map.X(kReallocLeft - kTipGap - kTipWidth), s.map.Y(kReallocTop));
}

// A word's width as drawn (Word), before any squeezing.
float LabelWidth(const std::string& word)
{
    if (const auto* strip = FindWord(word)) return static_cast<float>(strip->width);
    return WordWidth(word);
}

const char* const kStatNames[kStatCount] = {"Strength", "Constitution", "Dexterity", "Quickness", "Intelligence",
    "Piety", "Empathy", "Charisma"};

std::string ChosenText(const std::vector<Choice>& choices)
{
    for (const Choice& choice : choices)
        if (choice.look == Look::Selected) return choice.text;
    return {};
}

// The box's name and text: the attribute last clicked, else the race or the
// class (whichever was chosen last), falling back on whichever has text.
std::pair<std::string, std::string> DescriptionOf(const Model& m)
{
    if (g_described == Described::Stat && !m.stat_text.empty() && m.state == kStateCustomize)
        return {kStatNames[std::clamp(g_described_stat, 0, kStatCount - 1)], m.stat_text};
    std::pair<std::string, std::string> race{ChosenText(m.races), m.race_text};
    std::pair<std::string, std::string> cls{ChosenText(m.classes), m.class_text};
    if (g_described == Described::Class && !cls.second.empty()) return cls;
    if (!race.second.empty()) return race;
    if (!cls.second.empty()) return cls;
    return {{}, m.stat_text};
}

void BuildOverlay(Scene& s, const Model& m)
{
    const bool first_step = m.state == kStateRaceClass;
    const float row = static_cast<float>(character_creation_glyphs::kRowHeight);
    const auto heading = [&](const char* word, float centre, float top) {
        Word(s, word, centre, top, kHeadingColour);
    };

    // Top: the name.
    heading("Enter Name", kNameHeadingCentre, kNameHeadingTop);
    BoxFrame(s, NameRect(), kBoxFill);
    std::wstring name = Widen(m.name);
    if (m.typing && (GetTickCount() / 500U) % 2U == 0U) name += L"|";
    Text(s, name, character_select_text::Face::Name, 15.0f, kNameBoxLeft + 5.0f, kNameBoxTop + 2.0f, kNormalColour,
        kNameBoxRight - kNameBoxLeft - 10.0f);
    if (!m.existing) PlateButton(s, Plate(kGenerateLeft, kGenerateTop), "Generate", Look::Normal);

    // Left: race, class, sex, then the features.
    // (An existing character's are only shown: they take no clicks.)
    const auto look = [&](const Choice& choice) { return m.existing ? choice.look : ChoiceLook(s, choice); };
    heading("Select Race", kLeftCentre, kRaceHeadingTop);
    for (const Choice& choice : m.races) PlateButton(s, choice.rect, choice.text, look(choice));
    heading("Select Class", kLeftCentre, m.heading_class_top);
    for (const Choice& choice : m.classes) PlateButton(s, choice.rect, choice.text, look(choice));
    heading("Select Sex", kLeftCentre, m.heading_sex_top);
    for (const Choice& choice : m.sexes) PlateButton(s, choice.rect, choice.text, look(choice));
    for (const Feature& feature : m.features)
    {
        const bool enabled = feature.minus != nullptr || feature.slider != nullptr;
        const ArtRect minus = FeatureMinus(feature);
        const ArtRect plus = FeaturePlus(feature);
        Icon(s, minus, false, enabled);
        Icon(s, plus, true, enabled);
        // (In half a column "Select Face" is just "Face".)
        const std::string label = !WideRow(feature) && feature.label == "Select Face" ? "Face" : feature.label;
        const float room = plus.left - minus.right - 4.0f;
        if (feature.value.empty() || !enabled)
        {
            Word(s, label, (minus.right + plus.left) * 0.5f, feature.centre_y - row * 0.5f,
                enabled ? kHeadingColour : kDisabledColour, room);
            continue;
        }
        // The option's number after the word, the pair centred between the arrows.
        const float number_width = 7.0f * static_cast<float>(feature.value.size()) + 3.0f;
        const float word_width = std::min(LabelWidth(label), room - number_width);
        const float left = (minus.right + plus.left - word_width - number_width) * 0.5f;
        Word(s, label, left + word_width * 0.5f, feature.centre_y - row * 0.5f, kHeadingColour, word_width);
        Text(s, Widen(feature.value), character_select_text::Face::Name, 13.0f, left + word_width + 3.0f,
            feature.centre_y - 8.0f, kRaisedColour, number_width);
    }

    // Random face, hair and size (the first step shows it greyed).
    PlateButton(s, m.random_rect, "Random", m.random != nullptr ? Look::Normal : Look::Disabled);

    // Right: the attributes.
    heading("Points Left", kPointsCentre, kPointsHeadingTop);
    BoxFrame(s, {kPointsBoxLeft, kPointsBoxTop, kPointsBoxRight, kPointsBoxBottom}, kBoxFill);
    Text(s, Widen(m.points), character_select_text::Face::Name, 17.0f, (kPointsBoxLeft + kPointsBoxRight) * 0.5f,
        kPointsBoxTop + 1.0f, kSelectedColour, kPointsBoxRight - kPointsBoxLeft, true);
    // Re-allocate: the points that can still be freed by lowering stats over
    // the floor, for races that have any such stat. Hovering it shows a
    // tooltip (ReallocTooltip).
    const Realloc realloc = ReallocOf(m);
    const int lowered = realloc.lowered;
    const int can_lower = realloc.left;
    const bool show_realloc = realloc.shown;
    const bool realloc_hover = show_realloc && ReallocRect().Contains(s.cursor_x, s.cursor_y);
    if (show_realloc)
    {
        // Gold while points can be freed, grey at 0 (and for a race with none).
        Word(s, "Re-allocate", kReallocWordCentre, kReallocTop,
            realloc_hover ? kHoverColour : can_lower > 0 ? kRaisedColour : kDisabledColour);
        BoxFrame(s, {kReallocBoxLeft, kReallocBoxTop, kReallocBoxRight, kReallocBoxBottom}, kBoxFill);
        Text(s, std::to_wstring(can_lower), character_select_text::Face::Name, 15.0f,
            (kReallocBoxLeft + kReallocBoxRight) * 0.5f, kReallocBoxTop + 1.0f,
            can_lower > 0 ? kRaisedColour : kDisabledColour, kReallocBoxRight - kReallocBoxLeft, true);
    }
    for (int i = 0; i < kStatCount; ++i)
    {
        const bool enabled = !first_step;
        // Arrows light only where a click does something.
        const int put_in = m.raised[static_cast<std::size_t>(i)];
        const bool can_minus = put_in > 0 ||
            (put_in - 1 >= -MaxLowering(m.start[static_cast<std::size_t>(i)]) && lowered < kMaxLoweredPoints);
        const bool can_plus = put_in < 0 ? m.left >= 1 : m.left >= NextPointCost(put_in);
        Icon(s, StatMinus(i), false, enabled && can_minus, enabled ? kDeadArrowColour : 0xFF707070U);
        Icon(s, StatPlus(i), true, enabled && can_plus, enabled ? kDeadArrowColour : 0xFF707070U);
        const float cy = kStatFirstCentre + kStatPitch * static_cast<float>(i);
        // Raised attributes stand out in gold, their value and their name.
        const bool raised = enabled && m.raised[static_cast<std::size_t>(i)] > 0;
        // Lowered ones (taken below the race's start for points) in a dull red.
        const bool lowered = enabled && m.raised[static_cast<std::size_t>(i)] < 0;
        Text(s, Widen(m.values[static_cast<std::size_t>(i)]), character_select_text::Face::Name, 17.0f,
            kStatValueCentre, cy - 10.0f, raised ? kRaisedColour : lowered ? kLoweredColour : kNormalColour, 30.0f,
            true);
        const ArtRect word = StatWord(i);
        const bool lit = enabled && word.Contains(s.cursor_x, s.cursor_y);
        const float column = lit ? 1.0f : 0.0f;
        Image(s, s.stat_words, word, column * kStatWordWidth * kTextScale, static_cast<float>(i) * kStatWordHeight * kTextScale,
            (column + 1.0f) * kStatWordWidth * kTextScale, static_cast<float>(i + 1) * kStatWordHeight * kTextScale,
            lit ? kHoverColour : raised ? kRaisedColour : lowered ? kLoweredColour : enabled ? kNormalColour : 0xFFB0B0B0U);
    }

    // The description of what was last chosen, under its name.
    BoxFrame(s, {kDescLeft, kDescTop, kDescRight, kDescBottom}, kDescFill);
    const auto [title, description] = DescriptionOf(m);
    float text_top = kDescTop + kDescPadding;
    if (!title.empty() && !description.empty())
    {
        Word(s, title, (kDescLeft + kDescRight) * 0.5f, kDescTop + 3.0f, kHeadingColour,
            kDescRight - kDescLeft - 2.0f * kDescPadding);
        text_top = kDescTop + row + 4.0f;
    }
    Text(s, Widen(description), character_select_text::Face::Body, 12.0f, kDescLeft + kDescPadding, text_top,
        kBodyColour, kDescRight - kDescLeft - 2.0f * kDescPadding, false, true,
        kDescBottom - text_top - kDescPadding);

    // Bottom: Cancel, the sizes, Proceed.
    const auto big = [&](const ArtRect& rect, int word_row) {
        const bool over = rect.Contains(s.cursor_x, s.cursor_y);
        const D3DCOLOR colour = over ? (s.pressed ? kSelectedColour : kHoverColour) : kNormalColour;
        Image(s, s.big_words, rect, 2.0f * kBigWordWidth * kTextScale, static_cast<float>(word_row) * kBigWordHeight * kTextScale,
            3.0f * kBigWordWidth * kTextScale, static_cast<float>(word_row + 1) * kBigWordHeight * kTextScale, colour);
    };
    big(CancelRect(), 0);
    big(ProceedRect(), 1);
    for (std::size_t i = 0; i < kSizeLefts.size(); ++i)
    {
        Look look = first_step ? Look::Disabled : Look::Normal;
        if (!first_step && m.size_index == static_cast<int>(i)) look = Look::Selected;
        PlateButton(s, Plate(kSizeLefts[i], kSizeTop), kSizeWords[i], look);
    }
    ClassTooltip(s, m);
    ReallocTooltip(s, m);
}

using CommandFn = void(__thiscall*)(std::uintptr_t window, std::uintptr_t control);

// --- The frame --------------------------------------------------------------

struct Frame
{
    std::uintptr_t screen{};
    int state{};
    std::uintptr_t camera{};
    IDirect3DDevice9* device{};
    int ui_width{};
    int ui_height{};
};

std::optional<Frame> CurrentFrame(std::uintptr_t screen)
{
    Frame frame;
    frame.screen = screen;
    std::uintptr_t renderer{};
    if (screen == 0U || !ReadGame(screen + kStateOffset, &frame.state) ||
        (frame.state != kStateRaceClass && frame.state != kStateCustomize) ||
        !ReadGame(screen + kCameraOffset, &frame.camera) || frame.camera == 0U ||
        !ReadGame(frame.camera + kCameraRendererOffset, &renderer) || renderer == 0U ||
        !ReadGame(renderer + kRendererDeviceOffset, &frame.device) || frame.device == nullptr ||
        !ReadGame(kUiWidthVa, &frame.ui_width) || !ReadGame(kUiHeightVa, &frame.ui_height) ||
        frame.ui_width <= 0 || frame.ui_height <= 0)
        return std::nullopt;
    return frame;
}

std::optional<Frame> CurrentFrame()
{
    std::uintptr_t screen{};
    if (!ReadGame(kCreationVa, &screen)) return std::nullopt;
    return CurrentFrame(screen);
}

// Calls 0x59ee41 with the screen in EBX.
__declspec(naked) void __cdecl UpdateCamera(std::uintptr_t /*screen*/)
{
    __asm
    {
        push ebx
        mov ebx, [esp + 8]
        call dword ptr [g_camera_update]
        pop ebx
        ret
    }
}

// The 3D stone circle is hidden (the arch is drawn instead); the camera's
// frustum is moved so the figure stands where SI put it.
void ResetZoom()
{
    g_zoom = g_zoom_target = 1.0f;
    g_pan_y = g_zoom_anchor_y = 0.0f;
    g_wheel = 0;
    g_drag_rise = 0;
}

// The wheel and right drags since the last frame set the zoom's target and,
// zooming in, the height it goes towards (`sign_y` -1 where the camera's
// frustum runs the other way); then the zoom eases a step towards it, the
// anchor's height staying where it is on screen.
void TakeZoomInput(const D3DVIEWPORT9& viewport, float sign_y)
{
    const int wheel = g_wheel.exchange(0);
    const int rise = g_drag_rise.exchange(0);
    if (wheel != 0 || rise != 0)
    {
        float factor = std::pow(kWheelZoomStep, static_cast<float>(wheel) / static_cast<float>(WHEEL_DELTA));
        // A drag over a fifth of the window's height doubles it.
        if (rise != 0 && viewport.Height > 0U)
            factor *= std::pow(2.0f, static_cast<float>(rise) * 5.0f / static_cast<float>(viewport.Height));
        // Zooming in from the whole figure: towards the wheel's point, or where
        // the drag started. (Further in, or out, keeps the height it had.)
        if (factor > 1.0f && g_zoom_target <= 1.001f)
        {
            RECT client{};
            const HWND window = GameWindow();
            if (window != nullptr && GetClientRect(window, &client) && client.bottom > 0)
            {
                const POINT at = rise != 0 ? g_drag_at : g_wheel_at;
                const float fy = static_cast<float>(at.y) / static_cast<float>(client.bottom);
                g_zoom_anchor_y = sign_y * (1.0f - 2.0f * std::clamp(fy, 0.0f, 1.0f));
            }
        }
        g_zoom_target = std::clamp(g_zoom_target * factor, 1.0f, kMaxZoom);
    }
    if (g_zoom == g_zoom_target) return;
    const float before = g_zoom;
    float after = before + (g_zoom_target - before) * kZoomEase;
    if (std::abs(after - g_zoom_target) < 0.002f) after = g_zoom_target;
    g_pan_y += g_zoom_anchor_y * (1.0f / before - 1.0f / after);
    g_zoom = after;
    const float reach = 1.0f - 1.0f / after;
    g_pan_y = after <= 1.0f ? 0.0f : std::clamp(g_pan_y, -reach, reach);
}

void StageScene(const Frame& frame, const D3DVIEWPORT9& viewport, const UiArea& area)
{
    std::uintptr_t scene{};
    std::uintptr_t children{};
    std::uint32_t count{};
    if (ReadGame(frame.camera + kCameraSceneOffset, &scene) && scene != 0U &&
        ReadGame(scene + kNodeChildrenOffset, &children) && children != 0U &&
        ReadGame(scene + kNodeChildCountOffset, &count))
    {
        for (std::uint32_t i = 0; i < std::min(count & 0xffffU, 64U); ++i)
        {
            std::uintptr_t child{};
            std::uintptr_t vtable{};
            std::uint32_t flags{};
            if (ReadGame(children + i * 4U, &child) && child != 0U && ReadGame(child, &vtable) &&
                vtable == kPlainNodeVtable && ReadGame(child + kNodeFlagsOffset, &flags))
                WriteGame(child + kNodeFlagsOffset, flags | kNodeHidden);
        }
    }

    // The whole figure, always: SI had no close-up, and one would cover the
    // words.
    float distance{};
    float far_distance{};
    if (ReadGame(frame.screen + kCameraDistanceOffset, &distance) &&
        ReadGame(frame.screen + kCameraFarOffset, &far_distance) && far_distance > 0.0f &&
        (std::abs(distance - far_distance) > 0.01f || frame.state != g_camera_state))
    {
        // (Also when the step changes under it: the camera is placed for the step.)
        WriteGame(frame.screen + kCameraDistanceOffset, far_distance);
        UpdateCamera(frame.screen);
    }
    g_camera_state = frame.state;

    Frustum current{};
    if (!ReadGame(frame.camera + kCameraFrustumOffset, &current)) return;
    if (frame.camera != g_camera || !(current == g_written_frustum))
    {
        g_camera = frame.camera;
        g_camera_frustum = current;
    }
    const float width = static_cast<float>(viewport.Width);
    const float height = static_cast<float>(viewport.Height);
    const float figure_share = kFigureHeight * area.height;
    const float half_height = kViewFigureHeight / (2.0f * figure_share);
    const float half_width = half_height * width / height;
    const float centre_x = 2.0f * (area.left + kFigureCentreX * area.width) - 1.0f;
    const float centre_y = 1.0f - 2.0f * (area.top + kFigureCentreY * area.height);
    const float view_x = frame.state == kStateCustomize ? kViewFigureXCustomize : kViewFigureX;
    const float shift_x = view_x - centre_x * half_width;
    const float shift_y = kViewFigureY - centre_y * half_height;
    const bool flip_x = g_camera_frustum.left > g_camera_frustum.right;
    const bool flip_y = g_camera_frustum.top < g_camera_frustum.bottom;
    TakeZoomInput(viewport, flip_y ? -1.0f : 1.0f);
    const float view_centre_x = shift_x;
    const float view_centre_y = shift_y + g_pan_y * half_height;
    const float zoomed_width = half_width / g_zoom;
    const float zoomed_height = half_height / g_zoom;
    Frustum staged{view_centre_x - zoomed_width, view_centre_x + zoomed_width, view_centre_y + zoomed_height,
        view_centre_y - zoomed_height};
    if (flip_x) std::swap(staged.left, staged.right);
    if (flip_y) std::swap(staged.top, staged.bottom);
    WriteGame(frame.camera + kCameraFrustumOffset, staged);
    g_written_frustum = staged;
}

// The 2001 creation background (an archway, the dark falling away to black at
// both sides) in the fitted 4:3 rectangle, black beyond it.
void DrawCreationBackground(IDirect3DDevice9* device, const D3DVIEWPORT9& viewport, const UiArea& area)
{
    const auto art = character_select_art::Get(device, character_select_art::Image::CreationBackground);
    const float x0 = static_cast<float>(viewport.X);
    const float y0 = static_cast<float>(viewport.Y);
    const float width = static_cast<float>(viewport.Width);
    const float height = static_cast<float>(viewport.Height);
    DrawList list;
    AppendQuad(list.plain, x0 - 0.5f, y0 - 0.5f, x0 + width - 0.5f, y0 + height - 0.5f, 0xFF000000U);
    if (art.texture != nullptr)
    {
        const Mapper m = MapperFor(viewport, area);
        std::vector<Vertex> quad;
        AppendQuad(quad, m.X(0.0f) - 0.5f, m.Y(0.0f) - 0.5f, m.X(800.0f) - 0.5f, m.Y(600.0f) - 0.5f, 0xFFFFFFFFU,
            0.0f, 0.0f, static_cast<float>(art.width) / art.texture_width,
            static_cast<float>(art.height) / art.texture_height);
        list.textured.emplace_back(art.texture, std::move(quad));
    }
    Draw(device, list, D3DTEXF_LINEAR);
}

std::uintptr_t g_face_step = kFaceStepVa;
std::uintptr_t g_name_check = kNameCheckVa;
std::uintptr_t g_main_command = kMainCommandVa;
// The screen already taken past its first step, a refresh of the face step
// waiting (frames to go), and a creation waiting on the name check.
std::uintptr_t g_one_page_screen{};
int g_refresh_in{};
bool g_create_on_name{};

__declspec(naked) void __cdecl CallFaceStep(std::uintptr_t /*screen*/)
{
    __asm
    {
        push dword ptr [esp + 4]
        call dword ptr [g_face_step]
        ret
    }
}

__declspec(naked) void __cdecl CallNameCheck(std::uintptr_t /*screen*/)
{
    __asm
    {
        push ebx
        mov eax, [esp + 8]
        mov ebx, eax
        call dword ptr [g_name_check]
        pop ebx
        ret
    }
}

std::array<int, 3> g_typing_choices{};
std::uint32_t g_typing_press{};
// Where the press that ends typing landed (art pixels).
float g_typing_end_x{};
float g_typing_end_y{};
int g_typing_click_in{};
int g_typing_leave_in{};

HWND GameWindow()
{
    std::uintptr_t handle{};
    return ReadGame(kGameWindowVa, &handle) ? reinterpret_cast<HWND>(handle) : nullptr;
}

// Left presses on the game window (client pixels), seen by a subclass that
// only records them: the UI takes its clicks before the game records any.
WNDPROC g_game_proc{};
HWND g_subclassed{};
std::uint32_t g_press_count{};
POINT g_press{};
bool g_enter_pressed{};

LRESULT CALLBACK PressWatcher(HWND window, UINT message, WPARAM w, LPARAM l)
{
    if (message == WM_LBUTTONDOWN)
    {
        g_press = {static_cast<short>(LOWORD(l)), static_cast<short>(HIWORD(l))};
        ++g_press_count;
    }
    // On the creation screen the wheel and the right button zoom here only:
    // the game's own right drag zoom (a close-up camera) fights the view.
    const bool creating = CreationScreen() != 0U;
    // (A release outside the window is seen as a move without the button.)
    if (message == WM_MOUSEMOVE && (w & MK_RBUTTON) == 0U) g_right_down = false;
    if (creating && (message == WM_RBUTTONDOWN || message == WM_RBUTTONUP || message == WM_RBUTTONDBLCLK ||
                        (message == WM_MOUSEMOVE && g_right_down)))
    {
        if (message == WM_RBUTTONDOWN)
        {
            g_right_down = true;
            g_drag_at = {static_cast<short>(LOWORD(l)), static_cast<short>(HIWORD(l))};
            g_drag_last_y = g_drag_at.y;
        }
        else if (message == WM_RBUTTONUP)
            g_right_down = false;
        else if (message == WM_MOUSEMOVE)
        {
            const int y = static_cast<short>(HIWORD(l));
            g_drag_rise += g_drag_last_y - y;
            g_drag_last_y = y;
            // (The cursor still moves for the game.)
            return CallWindowProcW(g_game_proc, window, message, w & ~static_cast<WPARAM>(MK_RBUTTON), l);
        }
        return 0;
    }
    if (!creating) g_right_down = false;
    if (creating && message == WM_MOUSEWHEEL)
    {
        // (The wheel's point is on the screen.)
        POINT at{static_cast<short>(LOWORD(l)), static_cast<short>(HIWORD(l))};
        if (ScreenToClient(window, &at)) g_wheel_at = at;
        g_wheel += GET_WHEEL_DELTA_WPARAM(w);
        return 0;
    }
    if (message == WM_KEYDOWN && (w == VK_RETURN || w == VK_TAB)) g_enter_pressed = true;
    return CallWindowProcW(g_game_proc, window, message, w, l);
}

void WatchPresses()
{
    const HWND window = GameWindow();
    if (window == nullptr || window == g_subclassed) return;
    const auto previous = reinterpret_cast<WNDPROC>(
        SetWindowLongPtrW(window, GWLP_WNDPROC, reinterpret_cast<LONG_PTR>(&PressWatcher)));
    if (previous == nullptr) return;
    g_game_proc = previous;
    g_subclassed = window;
}

void StartTyping(std::uintptr_t screen, bool click = true)
{
    g_typing_screen = screen;
    ReadGame(kChosenVa, &g_typing_choices);
    WatchPresses();
    g_typing_press = g_press_count;
    g_enter_pressed = false;
    g_typing_click_in = click ? 2 : 0;
    g_typing_leave_in = 0;
    WriteGame(screen + kStateOffset, kStateRaceClass);
}

void StopTyping(std::uintptr_t screen)
{
    g_typing_screen = 0U;
    std::array<int, 3> chosen{};
    ReadGame(kChosenVa, &chosen);
    // Proceed pressed while typing: the race and class step's own Continue
    // has sent the name check; the character is made when it passes.
    if (ProceedRect().Contains(g_typing_end_x, g_typing_end_y)) g_create_on_name = true;
    if (chosen != g_typing_choices) CallFaceStep(screen);
    else WriteGame(screen + kStateOffset, kStateCustomize);
}

// While typing: the click that started it is given again (the race and class
// step's name box is under the cursor now), and a press anywhere else ends
// it once the game has had it.
void Typing(const Frame& frame)
{
    if (g_typing_screen != frame.screen) return;
    if (frame.state != kStateRaceClass)
    {
        g_typing_screen = 0U;
        return;
    }
    if (g_typing_click_in > 0 && --g_typing_click_in == 0)
        if (const HWND window = GameWindow())
        {
            PostMessageW(window, WM_LBUTTONDOWN, MK_LBUTTON, 0);
            PostMessageW(window, WM_LBUTTONUP, 0, 0);
            // That press is the name box's own, not one ending typing.
            g_typing_press = g_press_count + 1U;
        }
    if (g_typing_leave_in > 0)
    {
        if (--g_typing_leave_in == 0) StopTyping(frame.screen);
        return;
    }
    // Enter or Tab ends typing where it is.
    if (g_enter_pressed)
    {
        g_enter_pressed = false;
        g_typing_end_x = g_typing_end_y = -1.0f;
        g_typing_leave_in = 1;
        return;
    }
    if (g_press_count <= g_typing_press) return;
    g_typing_press = g_press_count;
    if (g_typing_click_in > 0) return;
    RECT client{};
    const HWND window = GameWindow();
    if (window == nullptr || !GetClientRect(window, &client) || client.right <= 0 || client.bottom <= 0) return;
    // Client pixels to UI pixels, through the fitted 4:3 area the cursor maps into.
    UiArea area{};
    if (!CursorArea(&area)) return;
    const float fx = (static_cast<float>(g_press.x) / static_cast<float>(client.right) - area.left) / area.width;
    const float fy = (static_cast<float>(g_press.y) / static_cast<float>(client.bottom) - area.top) / area.height;
    const float x = fx * static_cast<float>(frame.ui_width);
    const float y = fy * static_cast<float>(frame.ui_height);
    const UiBox name = ToUi(NameRect());
    if (x >= name.x && x < name.x + name.width && y >= name.y && y < name.y + name.height) return;
    g_typing_end_x = x / kArtScale;
    g_typing_end_y = y / kArtScale;
    g_typing_leave_in = 2;
}

void KeepLoweringLegal(std::uintptr_t screen);

// A press on a slider row's - or +: the slider moved one step and its
// command sent, as dragging it would.
std::uint32_t g_slider_press{};

void StepSliders(const Frame& frame)
{
    if (frame.state != kStateCustomize || g_press_count == g_slider_press) return;
    g_slider_press = g_press_count;
    // Where the game's own UI cursor is (the press was moments ago).
    int cursor_x{};
    int cursor_y{};
    if (!ReadGame(kUiCursorXVa, &cursor_x) || !ReadGame(kUiCursorYVa, &cursor_y)) return;
    const float x = static_cast<float>(cursor_x) / kArtScale;
    const float y = static_cast<float>(cursor_y) / kArtScale;
    const Model model = ReadModel(frame.screen, frame.state);
    for (const Feature& feature : model.features)
    {
        if (feature.slider == nullptr) continue;
        const int step = FeatureMinus(feature).Contains(x, y) ? -1 : FeaturePlus(feature).Contains(x, y) ? 1 : 0;
        if (step == 0) continue;
        int value{};
        int max{};
        if (!ReadGame(feature.slider->address + kSliderValueOffset, &value) ||
            !ReadGame(feature.slider->address + kSliderMaxOffset, &max))
            return;
        const int next = std::clamp(value + step, 0, std::max(max, 0));
        if (next == value) return;
        WriteGame(feature.slider->address + kSliderValueOffset, next);
        reinterpret_cast<CommandFn>(g_customize_command)(model.customize.address, feature.slider->address);
        return;
    }
}

void DescribeStat(std::uintptr_t screen, int index);

// The last left press (client pixels) in the art's pixels, through the
// fitted 4:3 area the cursor maps into.
bool PressAt(const Frame& frame, float* art_x, float* art_y)
{
    RECT client{};
    const HWND window = GameWindow();
    if (window == nullptr || !GetClientRect(window, &client) || client.right <= 0 || client.bottom <= 0) return false;
    UiArea area{};
    if (!CursorArea(&area) || area.width <= 0.0f || area.height <= 0.0f) return false;
    const float fx = (static_cast<float>(g_press.x) / static_cast<float>(client.right) - area.left) / area.width;
    const float fy = (static_cast<float>(g_press.y) / static_cast<float>(client.bottom) - area.top) / area.height;
    *art_x = fx * static_cast<float>(frame.ui_width) / kArtScale;
    *art_y = fy * static_cast<float>(frame.ui_height) / kArtScale;
    return true;
}

// The description box follows the last choice: a new race or class, or a
// press on an attribute (its word or arrows, which the game describes).
std::uint32_t g_described_press{};

void TrackDescribed(const Frame& frame)
{
    std::array<int, 3> chosen{};
    if (ReadGame(kChosenVa, &chosen) && chosen != g_described_choices)
    {
        if (g_described_choices[0] >= 0 && chosen[0] == g_described_choices[0] && chosen[1] != g_described_choices[1])
            g_described = Described::Class;
        else if (chosen[0] != g_described_choices[0])
            g_described = Described::Race;
        g_described_choices = chosen;
    }
    if (frame.state != kStateCustomize || g_press_count == g_described_press) return;
    g_described_press = g_press_count;
    float x{};
    float y{};
    if (!PressAt(frame, &x, &y)) return;
    for (int i = 0; i < kStatCount; ++i)
        if (StatWord(i).Contains(x, y) || StatMinus(i).Contains(x, y) || StatPlus(i).Contains(x, y))
        {
            g_described = Described::Stat;
            g_described_stat = i;
            // The arrows describe it already; for its name the game's own
            // minus is asked to, with nothing to take back.
            if (StatWord(i).Contains(x, y)) DescribeStat(frame.screen, i);
            return;
        }
}

void OnePage(const Frame& frame)
{
    TrackDescribed(frame);
    Typing(frame);
    if (g_typing_screen == frame.screen) return;
    StepSliders(frame);
    if (frame.state == kStateCustomize) KeepLoweringLegal(frame.screen);
    // A creation screen just opened (its face windows not made yet; the game
    // may reuse the last one's address): on to the face step, with the name
    // box taking keys at once, as on the stock screen.
    std::uintptr_t customize{};
    ReadGame(frame.screen + kCustomizeWindowOffset, &customize);
    if (frame.state == kStateRaceClass && customize == 0U)
    {
        for (WindowControls& known : g_windows) known = {};
        g_one_page_screen = frame.screen;
        ResetZoom();
        g_described = Described::Race;
        g_described_choices = {-1, -1, -1};
        g_described_press = g_press_count;
        g_refresh_in = 0;
        g_create_on_name = false;
        g_typing_screen = 0U;
        CallFaceStep(frame.screen);
        StartTyping(frame.screen, false);
        return;
    }
    if (frame.state == kStateCustomize && g_refresh_in > 0 && --g_refresh_in == 0) CallFaceStep(frame.screen);
}

// --- Lowering starting stats --------------------------------------------------

using StatCommand = void(__stdcall*)(std::uintptr_t screen, int index);
using StatRefresh = void(__stdcall*)(std::uintptr_t screen);

int* RaisedStats() { return reinterpret_cast<int*>(kRaisedStatsVa); }
int* PointsLeft() { return reinterpret_cast<int*>(kPointsLeftVa); }

int StartingStat(std::uintptr_t screen, int index)
{
    int value{};
    ReadGame(screen + kStartingStatsOffset + static_cast<std::uintptr_t>(index) * 4U, &value);
    return value;
}

// The fewest points a stat may have put in: minus how far it may be lowered.
int LeastRaised(std::uintptr_t screen, int index)
{
    return -MaxLowering(StartingStat(screen, index));
}

int LoweredPoints()
{
    int total = 0;
    for (int i = 0; i < kStatCount; ++i) total += std::max(0, -RaisedStats()[i]);
    return total;
}

bool ValidStatIndex(int index) { return index >= 0 && index < kStatCount; }

// The game's minus with nothing put in only shows the attribute's description.
void DescribeStat(std::uintptr_t screen, int index)
{
    if (!ValidStatIndex(index)) return;
    int& raised = RaisedStats()[index];
    const int kept = raised;
    raised = 0;
    reinterpret_cast<StatCommand>(kStatMinusVa)(screen, index);
    raised = kept;
}

void __stdcall OnStatMinus(std::uintptr_t screen, int index)
{
    const auto native = reinterpret_cast<StatCommand>(kStatMinusVa);
    if (!ValidStatIndex(index) || RaisedStats()[index] > 0)
    {
        native(screen, index);
        return;
    }
    // Nothing put in to take back: the game's own minus then only shows the
    // attribute's description, which it is still asked to do.
    int& raised = RaisedStats()[index];
    const int kept = raised;
    raised = 0;
    native(screen, index);
    raised = kept;
    if (raised - 1 < LeastRaised(screen, index) || LoweredPoints() >= kMaxLoweredPoints) return;
    --raised;
    ++*PointsLeft();
    reinterpret_cast<StatRefresh>(kStatRefreshVa)(screen);
}

void __stdcall OnStatPlus(std::uintptr_t screen, int index)
{
    const auto native = reinterpret_cast<StatCommand>(kStatPlusVa);
    if (!ValidStatIndex(index) || RaisedStats()[index] >= 0)
    {
        native(screen, index);
        return;
    }
    // Raising a lowered stat gives back the one point lowering it freed. The
    // game's plus, with no points left to spend, only shows the description.
    int& points = *PointsLeft();
    const int kept = points;
    points = 0;
    native(screen, index);
    points = kept;
    if (points < 1) return;
    ++RaisedStats()[index];
    --points;
    reinterpret_cast<StatRefresh>(kStatRefreshVa)(screen);
}

// A new race can start a lowered stat lower than the floor (Troll Strength
// lowered, then Briton chosen): that lowering is undone, the points it freed
// taken back, or every point put back if they were spent.
void KeepLoweringLegal(std::uintptr_t screen)
{
    bool changed = false;
    for (int i = 0; i < kStatCount; ++i)
    {
        int& raised = RaisedStats()[i];
        const int least = LeastRaised(screen, i);
        if (raised >= least) continue;
        *PointsLeft() -= least - raised;
        raised = least;
        changed = true;
    }
    if (*PointsLeft() < 0 || LoweredPoints() > kMaxLoweredPoints)
    {
        reinterpret_cast<void(__cdecl*)()>(kStatResetVa)();
        changed = true;
    }
    if (changed) reinterpret_cast<StatRefresh>(kStatRefreshVa)(screen);
}

void __cdecl AfterFrameBegin(std::uintptr_t screen)
{
    g_overlay_drawn = false;
    if (const auto early = CurrentFrame(screen)) OnePage(*early);
    const auto frame = CurrentFrame(screen);
    D3DVIEWPORT9 viewport{};
    if (!frame || FAILED(frame->device->GetViewport(&viewport)) || viewport.Width == 0U || viewport.Height == 0U)
        return;
    const UiArea area = FitArea(viewport, frame->ui_width, frame->ui_height);
    DrawCreationBackground(frame->device, viewport, area);
    StageScene(*frame, viewport, area);
    // Zoomed in, the figure stays out of the columns' words.
    if (g_zoom > 1.001f)
    {
        const Mapper map = MapperFor(viewport, area);
        const RECT clip{static_cast<LONG>(map.X(kFigureClipLeft)), static_cast<LONG>(map.Y(kFigureClipTop)),
            static_cast<LONG>(map.X(kFigureClipRight)), static_cast<LONG>(map.Y(kFigureClipBottom))};
        if (SUCCEEDED(frame->device->SetScissorRect(&clip)) &&
            SUCCEEDED(frame->device->SetRenderState(D3DRS_SCISSORTESTENABLE, TRUE)))
            g_figure_clipped = true;
    }
}

void __cdecl BeginUiPass(std::uintptr_t screen)
{
    const auto frame = CurrentFrame(screen);
    if (frame && g_figure_clipped) frame->device->SetRenderState(D3DRS_SCISSORTESTENABLE, FALSE);
    g_figure_clipped = false;
    D3DVIEWPORT9 viewport{};
    if (!frame || FAILED(frame->device->GetViewport(&viewport)) || viewport.Width == 0U || viewport.Height == 0U)
        return;
    const UiArea area = FitArea(viewport, frame->ui_width, frame->ui_height);
    const auto pixels = [](float fraction, DWORD size) {
        return static_cast<DWORD>(std::lround(fraction * static_cast<float>(size)));
    };
    D3DVIEWPORT9 fitted = viewport;
    fitted.X = viewport.X + pixels(area.left, viewport.Width);
    fitted.Y = viewport.Y + pixels(area.top, viewport.Height);
    fitted.Width = pixels(area.width, viewport.Width);
    fitted.Height = pixels(area.height, viewport.Height);
    if (FAILED(frame->device->SetViewport(&fitted))) return;
    g_full_viewport = viewport;
    std::scoped_lock lock(g_mutex);
    g_area = area;
    g_fitted = true;
}

bool GameButtonDown()
{
    std::uintptr_t handle{};
    if (!ReadGame(kGameWindowVa, &handle) || reinterpret_cast<HWND>(handle) != GetForegroundWindow()) return false;
    return (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;
}

void DrawOverlay(const Frame& frame)
{
    if (g_overlay_drawn) return;
    g_overlay_drawn = true;
    D3DVIEWPORT9 viewport{};
    if (FAILED(frame.device->GetViewport(&viewport))) return;
    const D3DVIEWPORT9 screen = g_full_viewport ? *g_full_viewport : viewport;
    const UiArea area = FitArea(screen, frame.ui_width, frame.ui_height);
    const Model model = ReadModel(frame.screen, frame.state);

    Scene s;
    s.device = frame.device;
    s.map = MapperFor(screen, area);
    s.plate = character_select_art::Get(frame.device, character_select_art::Image::CreationPlate);
    s.glyphs = character_select_art::Get(frame.device, character_select_art::Image::CreationGlyphs);
    s.words = character_select_art::Get(frame.device, character_select_art::Image::CreationWords);
    s.stat_words = character_select_art::Get(frame.device, character_select_art::Image::CreationStatWords);
    s.big_words = character_select_art::Get(frame.device, character_select_art::Image::CreationBigWords);
    s.buttons = character_select_art::Get(frame.device, character_select_art::Image::CreationStatButtons);
    int cursor_x{};
    int cursor_y{};
    ReadGame(kUiCursorXVa, &cursor_x);
    ReadGame(kUiCursorYVa, &cursor_y);
    s.cursor_x = static_cast<float>(cursor_x) / kArtScale;
    s.cursor_y = static_cast<float>(cursor_y) / kArtScale;
    s.pressed = GameButtonDown();
    BuildOverlay(s, model);

    const bool widened = g_full_viewport && SUCCEEDED(frame.device->SetViewport(&screen));
    Draw(frame.device, s.art, D3DTEXF_LINEAR);
    if (!s.text.textured.empty()) Draw(frame.device, s.text, D3DTEXF_POINT);
    if (!s.tip_back.plain.empty()) Draw(frame.device, s.tip_back, D3DTEXF_POINT);
    if (!s.tip_text.textured.empty()) Draw(frame.device, s.tip_text, D3DTEXF_POINT);
    if (widened) frame.device->SetViewport(&viewport);
}

// Should the step's window not have drawn (none made yet), the overlay still
// goes over the frame.
void __cdecl BeforeUiPassEnd(std::uintptr_t screen)
{
    if (const auto frame = CurrentFrame(screen)) DrawOverlay(*frame);
}

void __cdecl AfterUiPassEnd(std::uintptr_t screen)
{
    if (!g_full_viewport) return;
    if (const auto frame = CurrentFrame(screen)) frame->device->SetViewport(&*g_full_viewport);
    g_full_viewport.reset();
}

void StepSize(const Model& model);

// Before a step's window draws: its controls go under the classic words, and
// it draws unseen (it still lays out and hit-tests as usual).
void __cdecl BeforeWindowDraw(std::uintptr_t screen, std::uintptr_t window)
{
    const auto frame = CurrentFrame(screen);
    if (!frame) return;
    std::uintptr_t main{};
    std::uintptr_t customize{};
    std::uintptr_t stats{};
    ReadGame(screen + kMainWindowOffset, &main);
    ReadGame(screen + kCustomizeWindowOffset, &customize);
    ReadGame(screen + kStatsWindowOffset, &stats);
    if (window != main && window != customize && window != stats) return;
    const Model model = ReadModel(screen, frame->state);
    if (frame->state == kStateRaceClass && window == main) PlaceMain(model);
    if (frame->state == kStateCustomize && window == customize)
    {
        PlaceCustomize(model);
        StepSize(model);
    }
    if (frame->state == kStateCustomize && window == stats) PlaceStats(model);
    DWORD colour_writes{};
    if (FAILED(frame->device->GetRenderState(D3DRS_COLORWRITEENABLE, &colour_writes))) return;
    g_colour_writes = colour_writes;
    frame->device->SetRenderState(D3DRS_COLORWRITEENABLE, 0);
}

void __cdecl AfterWindowDraw(std::uintptr_t screen, int last)
{
    const auto frame = CurrentFrame(screen);
    if (frame && g_colour_writes) frame->device->SetRenderState(D3DRS_COLORWRITEENABLE, *g_colour_writes);
    g_colour_writes.reset();
    // After the step's last window, before any message dialog.
    if (frame && last != 0) DrawOverlay(*frame);
}

// Short, Average and Tall: the size arrows are pressed until the size
// matches, one press a frame (the game applies each a little later).
struct SizeRequest
{
    std::uintptr_t window{};
    int target{-1};
    std::string pressed_at;
    int presses{};
    int waited{};
};
SizeRequest g_size;

void StepSize(const Model& model)
{
    if (g_size.target < 0) return;
    const auto command = reinterpret_cast<CommandFn>(g_customize_command);
    const std::string text = LabelText(model.size_value);
    const int current = SizeIndex(text);
    if (model.customize.address != g_size.window || model.size_left == nullptr || model.size_right == nullptr ||
        current < 0 || current == g_size.target || g_size.presses >= 8)
    {
        g_size = {};
        return;
    }
    // Waiting for the last press to show.
    if (g_size.presses > 0 && text == g_size.pressed_at)
    {
        if (++g_size.waited > 60) g_size = {};
        return;
    }
    if (g_log) g_log((L"Character creation: size " + Widen(text) + (current > g_size.target ? L", smaller" : L", larger")).c_str());
    command(model.customize.address, current > g_size.target ? model.size_left->address : model.size_right->address);
    g_size.pressed_at = text;
    g_size.waited = 0;
    ++g_size.presses;
}

void MainCommand(std::uintptr_t main, const Control* control)
{
    if (main == 0U || control == nullptr) return;
    reinterpret_cast<CommandFn>(g_main_command)(main, control->address);
}

bool __cdecl OnCustomizeCommand(std::uintptr_t window, std::uintptr_t control)
{
    int id{};
    if (control == 0U || !ReadGame(control + kControlIdOffset, &id)) return false;
    const auto frame = CurrentFrame();
    std::uintptr_t customize{};
    if (!frame || frame->state != kStateCustomize || !ReadGame(frame->screen + kCustomizeWindowOffset, &customize) ||
        customize != window)
        return false;
    if (id == kCustomizeCancelIcon || id == kCustomizeCancelLabel)
    {
        g_create_on_name = false;
        g_typing_screen = 0U;
        g_refresh_in = 0;
        return false;
    }
    // An existing character: only its looks (and attributes) change, and its
    // Proceed is the game's own (no name check, nothing created).
    if (Existing(frame->screen))
        return id == kCustomizeNameProxy || id == kCustomizeRealmIcon || id == kCustomizeRealmLabel ||
            id == kCustomizeBackIcon || id == kCustomizeBackLabel;
    // The name box: the race and class step takes over (its name box gets
    // the click, then the keys) until the next click elsewhere.
    if (id == kCustomizeNameProxy)
    {
        StartTyping(frame->screen);
        return true;
    }
    // Generate, and race, class or sex: the race and class window's own
    // commands; a change refreshes the face step once the game has made it.
    if (id == kCustomizeRealmIcon || id == kCustomizeRealmLabel || id == kCustomizeBackIcon ||
        id == kCustomizeBackLabel)
    {
        const Model model = ReadModel(frame->screen, frame->state);
        if (id == kCustomizeRealmIcon || id == kCustomizeRealmLabel)
        {
            MainCommand(model.main.address, model.main.Find(kGenerateId, kButtonVtable));
            return true;
        }
        int cursor_x{};
        int cursor_y{};
        ReadGame(kUiCursorXVa, &cursor_x);
        ReadGame(kUiCursorYVa, &cursor_y);
        const float x = static_cast<float>(cursor_x) / kArtScale;
        const float y = static_cast<float>(cursor_y) / kArtScale;
        for (const auto* group : {&model.races, &model.classes, &model.sexes})
            for (const Choice& choice : *group)
                if (choice.rect.Contains(x, y) && choice.look != Look::Selected && choice.look != Look::Disabled)
                {
                    MainCommand(model.main.address, choice.control);
                    g_refresh_in = 2;
                }
        return true;
    }
    // Proceed: the name is checked first; the character is made when it passes.
    if (id == kCustomizeContinueIcon || id == kCustomizeContinueLabel)
    {
        g_create_on_name = true;
        WriteGame(frame->screen + kStateOffset, kStateRaceClass);
        CallNameCheck(frame->screen);
        WriteGame(frame->screen + kStateOffset, kStateCustomize);
        return true;
    }
    const auto proxy = std::find(kSizeProxyIds.begin(), kSizeProxyIds.end(), id);
    if (proxy == kSizeProxyIds.end()) return false;
    g_size = {};
    g_size.window = window;
    g_size.target = static_cast<int>(proxy - kSizeProxyIds.begin());
    return true;
}

// Replaces `push esi; call 0x59c806` in the name check's reply (passed): with
// a creation waiting, the face step's Proceed is pressed instead.
void __cdecl OnNamePassed(std::uintptr_t screen)
{
    if (CreationScreen() != screen)
    {
        g_create_on_name = false;
        return;
    }
    std::uintptr_t customize{};
    int state{};
    if (!g_create_on_name || !ReadGame(screen + kStateOffset, &state) || state != kStateCustomize ||
        !ReadGame(screen + kCustomizeWindowOffset, &customize) || customize == 0U)
    {
        g_create_on_name = false;
        CallFaceStep(screen);
        return;
    }
    const Window w = ReadWindow(1, customize, true);
    const Control* proceed = w.Find(kCustomizeContinueIcon, kButtonVtable);
    if (proceed != nullptr) reinterpret_cast<CommandFn>(g_customize_command)(customize, proceed->address);
    g_create_on_name = false;
}

__declspec(naked) void NamePassedStub()
{
    __asm
    {
        push dword ptr [esp + 4]
        call OnNamePassed
        add esp, 4
        ret 4
    }
}

// --- Base classes -----------------------------------------------------------

enum Stat
{
    kStr = 0,
    kCon = 1,
    kDex = 2,
    kQui = 3,
    kInt = 4,
    kPie = 5,
    kEmp = 6,
};
// Race ids as the client and the server number them.
enum Race
{
    kBriton = 1,
    kAvalonian = 2,
    kHighlander = 3,
    kSaracen = 4,
    kNorseman = 5,
    kTroll = 6,
    kDwarf = 7,
    kKobold = 8,
    kCelt = 9,
    kFirbolg = 10,
    kElf = 11,
    kLurikeen = 12,
    kInconnu = 13,
    kValkyn = 14,
    kSylvan = 15,
    kHalfOgre = 16,
    kFrostalf = 17,
    kShar = 18,
    kKorazh = 19,
    kDeifrang = 20,
    kGraoch = 21,
};

struct BaseClass
{
    int id;
    int realm;
    const char* name;
    const char* description;
    std::array<int, 3> stats;
    std::vector<int> races;
};

// Races as the server's base classes allow them (GameServer/playerclasses/base).
const std::vector<BaseClass>& BaseClasses()
{
    static const std::vector<BaseClass> classes = {
        {14, 1, "Fighter",
            "The fighters of Albion, masters of arms and armour. At level 5 a Fighter becomes an Armsman, "
            "Mercenary, Paladin or Reaver.",
            {kStr, kCon, kDex}, {kKorazh, kAvalonian, kBriton, kHalfOgre, kHighlander, kInconnu, kSaracen}},
        {16, 1, "Acolyte",
            "Servants of the Church of Albion who heal and protect. At level 5 an Acolyte becomes a Cleric or "
            "Friar.",
            {kPie, kCon, kStr}, {kKorazh, kAvalonian, kBriton, kHighlander, kInconnu}},
        {17, 1, "Rogue",
            "Quick and quiet, Albion's rogues strike from the shadows and from afar. At level 5 a Rogue becomes "
            "an Infiltrator, Minstrel or Scout.",
            {kDex, kQui, kStr}, {kBriton, kHighlander, kInconnu, kSaracen}},
        {18, 1, "Mage",
            "Students of the magics of the mind. At level 5 a Mage becomes a Cabalist or Sorcerer.",
            {kInt, kDex, kQui}, {kAvalonian, kBriton, kHalfOgre, kInconnu, kSaracen}},
        {15, 1, "Elementalist",
            "Students of air, earth, fire and ice. At level 5 an Elementalist becomes a Theurgist or Wizard.",
            {kInt, kDex, kQui}, {kAvalonian, kBriton, kHalfOgre}},
        {20, 1, "Disciple",
            "Followers of the dark arts of death. At level 5 a Disciple becomes a Necromancer.",
            {kInt, kDex, kQui}, {kBriton, kInconnu, kSaracen}},
        {35, 2, "Viking",
            "The warriors of Midgard, at home in the thick of battle. At level 5 a Viking becomes a Berserker, "
            "Savage, Skald, Thane or Warrior.",
            {kStr, kCon, kDex}, {kDwarf, kFrostalf, kKobold, kDeifrang, kNorseman, kTroll, kValkyn}},
        {36, 2, "Mystic",
            "Seekers of the secret magics of the north. At level 5 a Mystic becomes a Bonedancer, Runemaster or "
            "Spiritmaster.",
            {kPie, kDex, kQui}, {kDwarf, kFrostalf, kKobold, kNorseman, kTroll, kValkyn}},
        {37, 2, "Seer",
            "Those who hear the gods of Midgard, healing and guiding their kin. At level 5 a Seer becomes a "
            "Healer or Shaman.",
            {kPie, kCon, kStr}, {kDwarf, kFrostalf, kKobold, kNorseman, kTroll}},
        {38, 2, "Rogue",
            "Hunters and assassins of the northern wilds. At level 5 a Rogue becomes a Hunter or Shadowblade.",
            {kDex, kQui, kStr}, {kDwarf, kFrostalf, kKobold, kNorseman, kValkyn}},
        {52, 3, "Guardian",
            "The armed guardians of Hibernia. At level 5 a Guardian becomes a Blademaster, Champion or Hero.",
            {kStr, kCon, kDex}, {kCelt, kElf, kFirbolg, kGraoch, kLurikeen, kShar, kSylvan}},
        {54, 3, "Stalker",
            "Hibernia's hunters and blades in the dark. At level 5 a Stalker becomes a Nightshade or Ranger.",
            {kDex, kQui, kStr}, {kCelt, kElf, kLurikeen, kShar}},
        {53, 3, "Naturalist",
            "Keepers of the bond between Hibernia and its wilds. At level 5 a Naturalist becomes a Bard, Druid "
            "or Warden.",
            {kEmp, kCon, kStr}, {kCelt, kFirbolg, kSylvan, kGraoch}},
        {51, 3, "Magician",
            "Wielders of light and the power of the mind. At level 5 a Magician becomes an Eldritch, Enchanter "
            "or Mentalist.",
            {kInt, kDex, kQui}, {kCelt, kElf, kLurikeen, kShar}},
        {57, 3, "Forester",
            "Mages of the forest's living magic. At level 5 a Forester becomes an Animist or Valewalker.",
            {kInt, kDex, kQui}, {kCelt, kFirbolg, kSylvan}},
    };
    return classes;
}

// 0x5b04c2's descriptor (thiscall on it): the name and description (string
// ids 0: the text as given), the lowest expansion, a flag, the expansions it
// belongs to.
struct ClassDescriptor
{
    int name_id;
    const char* name;
    int expansion;
    std::uint8_t flag;
    std::uint8_t pad[3];
    int expansions;
    int unknown;
    int description_id;
    const char* description;
};

// The race list, passed by value (the game's vector: proxy, first, last, end;
// freed by the callee with the game's delete).
struct GameVector
{
    std::uintptr_t proxy;
    int* first;
    int* last;
    int* end;
};

std::uintptr_t g_register_class = kRegisterClassVa;
using GameNewFn = void*(__cdecl*)(std::size_t);

// 0x5b04c2(tables, id, realm, stats, weights, races by value, count), ECX =
// descriptor, ret 0x28.
__declspec(naked) void __cdecl CallRegisterClass(const ClassDescriptor* /*descriptor*/, std::uintptr_t /*tables*/,
    int /*id*/, int /*realm*/, const int* /*stats*/, const std::uint8_t* /*weights*/, const GameVector* /*races*/,
    int /*count*/)
{
    __asm
    {
        push ebp
        mov ebp, esp
        push esi
        push edi
        push ebx
        push dword ptr [ebp + 0x24]
        sub esp, 0x10
        mov esi, [ebp + 0x20]
        mov edi, esp
        mov ecx, 4
        cld
        rep movsd
        push dword ptr [ebp + 0x1c]
        push dword ptr [ebp + 0x18]
        push dword ptr [ebp + 0x14]
        push dword ptr [ebp + 0x10]
        push dword ptr [ebp + 0x0c]
        mov ecx, [ebp + 0x08]
        call dword ptr [g_register_class]
        pop ebx
        pop edi
        pop esi
        pop ebp
        ret
    }
}

void __cdecl AddBaseClasses(std::uintptr_t tables)
{
    std::uintptr_t array{};
    if (tables == 0U || !ReadGame(tables + kClassArrayOffset, &array) || array == 0U) return;
    const auto game_new = reinterpret_cast<GameNewFn>(kGameNewVa);
    int added = 0;
    for (const BaseClass& c : BaseClasses())
    {
        std::uintptr_t existing{};
        if (!ReadGame(array + static_cast<std::uintptr_t>(c.id) * 4U, &existing) || existing != 0U) continue;
        const ClassDescriptor descriptor{0, c.name, 0, 0, {}, 7, 0, 0, c.description};
        auto* races = static_cast<int*>(game_new(c.races.size() * sizeof(int)));
        if (races == nullptr) continue;
        std::copy(c.races.begin(), c.races.end(), races);
        const GameVector vector{0U, races, races + c.races.size(), races + c.races.size()};
        const std::array<std::uint8_t, 3> weights = {10, 10, 10};
        CallRegisterClass(&descriptor, tables, c.id, c.realm, c.stats.data(), weights.data(), &vector, 3);
        ++added;
    }
    static bool logged = false;
    if (!logged && g_log)
    {
        logged = true;
        g_log((L"Character creation: " + std::to_wstring(added) + L" base classes offered.").c_str());
    }
}

// Once every table is built: the base classes in, all others out of the
// class list.
void __cdecl HideAdvancedClasses(std::uintptr_t tables)
{
    AddBaseClasses(tables);
    std::uintptr_t array{};
    if (tables == 0U || !ReadGame(tables + kClassArrayOffset, &array) || array == 0U) return;
    bool base[kClassSlots]{};
    for (const BaseClass& c : BaseClasses()) base[c.id] = true;
    for (int id = 0; id < kClassSlots; ++id)
    {
        std::uintptr_t record{};
        int realm{};
        if (base[id] || !ReadGame(array + static_cast<std::uintptr_t>(id) * 4U, &record) || record == 0U ||
            !ReadGame(record + kRecordRealmOffset, &realm) || realm < 1 || realm > 3)
            continue;
        WriteGame(record + kRecordExpansionOffset, kHiddenExpansion);
    }
}

std::uintptr_t g_last_tables = kLastTablesVa;

__declspec(naked) void LastTablesStub()
{
    __asm
    {
        push dword ptr [esp + 4]
        call dword ptr [g_last_tables]
        pushfd
        pushad
        push dword ptr [esp + 0x28]
        call HideAdvancedClasses
        add esp, 4
        popad
        popfd
        ret 4
    }
}

// --- Stubs ------------------------------------------------------------------

// Replaces `call 0x65c380` (one argument, ret 4; creation object in ESI).
__declspec(naked) void FrameBeginStub()
{
    __asm
    {
        push dword ptr [esp + 4]
        call dword ptr [g_frame_begin]
        pushfd
        pushad
        push esi
        call AfterFrameBegin
        add esp, 4
        popad
        popfd
        ret 4
    }
}

__declspec(naked) void UiPassBeginStub()
{
    __asm
    {
        call dword ptr [g_ui_pass_begin]
        pushfd
        pushad
        push esi
        call BeginUiPass
        add esp, 4
        popad
        popfd
        ret
    }
}

__declspec(naked) void UiPassEndStub()
{
    __asm
    {
        pushfd
        pushad
        push esi
        call BeforeUiPassEnd
        add esp, 4
        popad
        popfd
        call dword ptr [g_ui_pass_end]
        pushfd
        pushad
        push esi
        call AfterUiPassEnd
        add esp, 4
        popad
        popfd
        ret
    }
}

// Replace `mov eax, [ecx]; call [eax + 0x60]` (window in ECX, creation object
// in ESI): the window drawn unseen, then (after the step's last window) the
// classic screen.
__declspec(naked) void CustomizeDrawStub()
{
    __asm
    {
        pushfd
        pushad
        push ecx
        push esi
        call BeforeWindowDraw
        add esp, 8
        popad
        popfd
        mov eax, [ecx]
        call dword ptr [eax + 0x60]
        pushfd
        pushad
        push 0
        push esi
        call AfterWindowDraw
        add esp, 8
        popad
        popfd
        ret
    }
}

__declspec(naked) void WindowDrawStub()
{
    __asm
    {
        pushfd
        pushad
        push ecx
        push esi
        call BeforeWindowDraw
        add esp, 8
        popad
        popfd
        mov eax, [ecx]
        call dword ptr [eax + 0x60]
        pushfd
        pushad
        push 1
        push esi
        call AfterWindowDraw
        add esp, 8
        popad
        popfd
        ret
    }
}

// The customize window's command slot (thiscall, one argument): the size
// plates are handled here, everything else goes on to the game.
__declspec(naked) void CustomizeCommandStub()
{
    __asm
    {
        push ecx
        push dword ptr [esp + 8]
        push ecx
        call OnCustomizeCommand
        add esp, 8
        pop ecx
        test al, al
        jnz handled
        jmp dword ptr [g_customize_command]
    handled:
        ret 4
    }
}

template <typename T>
bool ReadCode(std::uintptr_t address, T* value)
{
    return ReadGame(address, value);
}

bool IsCallTo(std::uintptr_t site, std::uintptr_t target)
{
    std::uint8_t opcode{};
    std::int32_t relative{};
    return ReadCode(site, &opcode) && opcode == 0xe8U && ReadCode(site + 1U, &relative) &&
        site + 5U + static_cast<std::uintptr_t>(relative) == target;
}

bool HasBytes(std::uintptr_t site, const std::array<std::uint8_t, 5>& expected)
{
    std::array<std::uint8_t, 5> actual{};
    return ReadCode(site, &actual) && actual == expected;
}

bool PatchCall(std::uintptr_t site, const void* destination)
{
    DWORD previous{};
    if (!VirtualProtect(reinterpret_cast<void*>(site), 5, PAGE_EXECUTE_READWRITE, &previous)) return false;
    const auto relative = static_cast<std::int32_t>(reinterpret_cast<std::uintptr_t>(destination) - (site + 5U));
    *reinterpret_cast<std::uint8_t*>(site) = 0xe8U;
    std::memcpy(reinterpret_cast<void*>(site + 1U), &relative, sizeof(relative));
    VirtualProtect(reinterpret_cast<void*>(site), 5, previous, &previous);
    FlushInstructionCache(GetCurrentProcess(), reinterpret_cast<void*>(site), 5);
    return true;
}

bool PatchPointer(std::uintptr_t slot, const void* value)
{
    DWORD previous{};
    if (!VirtualProtect(reinterpret_cast<void*>(slot), 4, PAGE_READWRITE, &previous)) return false;
    *reinterpret_cast<const void**>(slot) = value;
    VirtualProtect(reinterpret_cast<void*>(slot), 4, previous, &previous);
    return true;
}
}  // namespace

bool CursorArea(UiArea* area)
{
    std::uintptr_t screen{};
    int state{};
    std::scoped_lock lock(g_mutex);
    const bool open = ReadGame(kCreationVa, &screen) && screen != 0U && ReadGame(screen + kStateOffset, &state) &&
        (state == kStateRaceClass || state == kStateCustomize);
    if (!open) g_fitted = false;
    if (!g_fitted) return false;
    *area = g_area;
    return true;
}

void Forget()
{
    ResetZoom();
    g_described = Described::Race;
    g_described_choices = {-1, -1, -1};
    g_create_on_name = false;
    g_typing_screen = 0U;
}

bool Install(LogFunction log)
{
    g_log = log;
    std::uintptr_t command{};
    if (!IsCallTo(kFrameBeginCallVa, kFrameBeginVa) || !IsCallTo(kUiPassBeginCallVa, kUiPassBeginVa) ||
        !IsCallTo(kUiPassEndCallVa, kUiPassEndVa) || !HasBytes(kCustomizeDrawVa, kWindowDrawBytes) ||
        !HasBytes(kWindowDrawVa, kWindowDrawBytes) || !HasBytes(kCameraUpdateVa, kCameraUpdateBytes) ||
        !IsCallTo(kLastTablesCallVa, kLastTablesVa) || !IsCallTo(kNamePassedCallVa, kFaceStepVa) ||
        !IsCallTo(kStatPlusCallVa, kStatPlusVa) || !IsCallTo(kStatMinusCallVa, kStatMinusVa) ||
        !ReadCode(kCustomizeVtableCommandVa, &command) ||
        command != kCustomizeCommandVa)
    {
        log(L"Character creation: unexpected game code; not installed.");
        return false;
    }
    if (!PatchCall(kFrameBeginCallVa, reinterpret_cast<const void*>(&FrameBeginStub)) ||
        !PatchCall(kUiPassBeginCallVa, reinterpret_cast<const void*>(&UiPassBeginStub)) ||
        !PatchCall(kUiPassEndCallVa, reinterpret_cast<const void*>(&UiPassEndStub)) ||
        !PatchCall(kCustomizeDrawVa, reinterpret_cast<const void*>(&CustomizeDrawStub)) ||
        !PatchCall(kWindowDrawVa, reinterpret_cast<const void*>(&WindowDrawStub)) ||
        !PatchCall(kLastTablesCallVa, reinterpret_cast<const void*>(&LastTablesStub)) ||
        !PatchCall(kNamePassedCallVa, reinterpret_cast<const void*>(&NamePassedStub)) ||
        !PatchCall(kStatPlusCallVa, reinterpret_cast<const void*>(&OnStatPlus)) ||
        !PatchCall(kStatMinusCallVa, reinterpret_cast<const void*>(&OnStatMinus)) ||
        !PatchPointer(kCustomizeVtableCommandVa, reinterpret_cast<const void*>(&CustomizeCommandStub)))
    {
        log(L"Character creation: could not patch the game.");
        return false;
    }
    log(L"Character creation: classic screen installed.");
    return true;
}
}  // namespace btui::character_creation
