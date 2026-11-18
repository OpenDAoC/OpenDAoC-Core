#include "character_select_win.h"

#include "character_select_art_win.h"
#include "character_select_text_win.h"

#include <windows.h>

#include <d3d9.h>

#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <initializer_list>
#include <map>
#include <mutex>
#include <optional>
#include <string>
#include <utility>
#include <vector>

namespace btui::character_select
{
namespace
{
// The character overview handler 0x4180c2 reads each record with
// `call 0x417f0f` (record in EAX, packet reader in EBX; AL = success).
constexpr std::uintptr_t kRecordReadCallVa = 0x004181c1U;
// Character pages (Blackthorn: two pages of ten slots per realm). The overview
// request (0x4296ff, sent whenever character select opens) writes its realm
// byte with `call 0x42c16c` (the packet writer in EAX, the byte on the stack)
// at 0x429791; after it, a page switch appends kPageRequestMarker and the
// page. The server reports the page shown in the overview header's third
// int, which the client stores at 0xf96760 and never reads: kPageWordMarker
// in the high half, the page count and the page in the low bytes.
constexpr std::uintptr_t kRequestRealmWriteCallVa = 0x00429791U;
constexpr std::uintptr_t kPacketWriteByteVa = 0x0042c16cU;
constexpr std::uintptr_t kPacketWriterVa = 0x0099e040U;
constexpr std::uintptr_t kPageWordVa = 0x00f96760U;
constexpr std::uint32_t kPageWordMarker = 0x5047U;
constexpr std::uint8_t kPageRequestMarker = 0x50U;
// The screen's tick hands +0x1288 to the pregame loop; 5 closes character
// select, and the loop opens it again at once, requesting the list anew.
constexpr std::uintptr_t kScreenResultOffset = 0x1288U;
constexpr int kScreenReopen = 5;
constexpr std::uintptr_t kRecordReadVa = 0x00417f0fU;
// The character select frame 0x5a419f: `call 0x65c380` (thiscall, one
// argument) starts the frame, the camera draws the 3D scene, `call 0x575ff7`
// opens the UI pass, `mov ecx, [esi]; mov eax, [ecx]; call [eax + 0x60];
// xor ebx, ebx` draws the list window, any open dialogs follow, `call 0x5760b3`
// closes the UI pass and 0x65c3b0 ends the frame.
constexpr std::uintptr_t kFrameBeginCallVa = 0x005a41a5U;
constexpr std::uintptr_t kFrameBeginVa = 0x0065c380U;
constexpr std::uintptr_t kUiPassBeginCallVa = 0x005a41b2U;
constexpr std::uintptr_t kUiPassBeginVa = 0x00575ff7U;
constexpr std::uintptr_t kUiPassEndCallVa = 0x005a4253U;
constexpr std::uintptr_t kUiPassEndVa = 0x005760b3U;
constexpr std::uintptr_t kListDrawVa = 0x005a41bbU;
constexpr std::array<std::uint8_t, 5> kListDrawBytes = {0xff, 0x50, 0x60, 0x33, 0xdb};
// The game's GetCursorPos import. The mouse handler 0x42795b turns the point
// into UI pixels as UI size * client / client size, and leaves it here.
constexpr std::uintptr_t kGetCursorPosImportVa = 0x0079c388U;
constexpr std::uintptr_t kGameWindowVa = 0x00aa5a70U;
constexpr std::uintptr_t kUiCursorXVa = 0x0099dfe8U;
constexpr std::uintptr_t kUiCursorYVa = 0x0099dfecU;

// The record: name (24 bytes) at +0, the 24 byte appearance block at +0x18,
// level at +0x78. Appearance bytes 13.. are never read by the client; the
// server puts the rested pool there (PacketLib1126.WriteRestedBar): marker,
// tenths of a percent (LE16), hours to full (LE16), bonus percent, flags.
constexpr std::size_t kRecordNameLength = 24U;
constexpr std::size_t kRecordAppearanceOffset = 0x18U;
constexpr std::size_t kRecordLevelOffset = 0x78U;
constexpr std::size_t kRestedByte = 13U;
constexpr std::uint8_t kRestedMarker = 0x52U;
constexpr unsigned kRestedFull = 1000U;
constexpr std::uint8_t kRestedLargerPool = 0x1U;
constexpr std::uint8_t kRestedFasterFill = 0x2U;
constexpr std::uint8_t kRestedRecruitBoost = 0x4U;

// The character select screen object while it is open, else 0. Its list
// window is at +0 and its camera at +0x20 (camera +0x188 is the renderer, whose
// +0xa8 is the IDirect3DDevice9). The ten slots it shows start at +0x34,
// 0x1d4 apart (name +0, class +0x40, location +0xa0, level +0x120); the
// selected slot is at +0x1284 and the number of usable slots at +0x1294 (the
// rest need an expansion).
constexpr std::uintptr_t kScreenVa = 0x0104c0bcU;
constexpr std::uintptr_t kScreenCameraOffset = 0x20U;
constexpr std::uintptr_t kCameraRendererOffset = 0x188U;
constexpr std::uintptr_t kRendererDeviceOffset = 0xa8U;
constexpr std::uintptr_t kScreenSlotsOffset = 0x34U;
constexpr std::uintptr_t kScreenSlotStride = 0x1d4U;
constexpr std::uintptr_t kScreenSelectedOffset = 0x1284U;
constexpr std::uintptr_t kScreenUsableSlotsOffset = 0x1294U;
constexpr std::uintptr_t kSlotClassOffset = 0x40U;
constexpr std::uintptr_t kSlotLocationOffset = 0xa0U;
constexpr std::uintptr_t kSlotLevelOffset = 0x120U;
constexpr std::size_t kSlotTextLength = 32U;
constexpr int kSlotCount = 10;
constexpr std::uintptr_t kUiWidthVa = 0x0167be74U;
constexpr std::uintptr_t kUiHeightVa = 0x0167be78U;

// The camera's frustum (left, right, top, bottom) at +0x128 and the scene it
// draws at +0x154. A node keeps its flags at +0x20 (bit 0 hides it) and its
// children at +0xb8 (count +0xbc). The scene holds the camera, two lights, the
// character (vtable 0x942b28) and the stone circle (plain nodes, 0x7b1c18).
constexpr std::uintptr_t kCameraFrustumOffset = 0x128U;
constexpr std::uintptr_t kCameraSceneOffset = 0x154U;
constexpr std::uintptr_t kNodeFlagsOffset = 0x20U;
constexpr std::uintptr_t kNodeChildrenOffset = 0xb8U;
constexpr std::uintptr_t kNodeChildCountOffset = 0xbcU;
constexpr std::uintptr_t kPlainNodeVtable = 0x007b1c18U;
constexpr std::uint32_t kNodeHidden = 0x1U;

// The list window's controls, 4 bytes per slot or one each: the radio button,
// first and second text line of each slot, and the screen's buttons as an icon
// and a label (both run the same command). A control is x +4, y +8, width +0xc,
// height +0x10 in UI pixels. The game hit-tests the box at +0x18 (top, left,
// bottom, right, from the control's corner), which its own resize grows with
// the control but which is otherwise the size of the control's art.
constexpr std::uintptr_t kListRadiosOffset = 0xe4U;
constexpr std::uintptr_t kListFirstLinesOffset = 0x10cU;
constexpr std::uintptr_t kListSecondLinesOffset = 0x134U;
constexpr std::uintptr_t kControlRectOffset = 0x4U;
constexpr std::uintptr_t kControlHitBoxOffset = 0x18U;
// The list window's width in UI pixels: it takes no click to the right of it,
// so on a wide window it is widened to reach the window's right edge.
constexpr std::uintptr_t kWindowWidthOffset = 0x2cU;
// The list window's command method (vtable +0x3c, thiscall, the clicked
// control): what a click on any of its controls runs.
constexpr std::uintptr_t kListCommandVtableOffset = 0x3cU;
constexpr std::uintptr_t kListCommandVa = 0x005a5204U;
constexpr std::uintptr_t kPlayControlOffset = 0x164U;

// The classic screen, in UI pixels (the 800 x 600 art at 1.28).
constexpr float kArtScale = 1024.0f / 800.0f;
// The original (2001) character select: a stone wall, pillars and an
// archway, the night beyond it seen through the opening. On a window wider
// than 4:3 the art is zoomed in a little (up to kMaxZoom, cropping the top,
// so the floor comes up under the character) and kept against the window's
// right edge, its far pillar ending the picture: the wall's plain left strip
// (kWallZone of the art's width) is laid out again and again, mirrored, to
// the window's left edge, darkening towards it. The
// list and QUIT move this share of the way towards the window's left edge.
constexpr float kEdgeReach = 0.85f;
// The furthest the layout follows a very wide window, in UI pixels each side.
constexpr float kBackgroundSide = 1024.0f;
constexpr float kZoomPerWidth = 0.15f;
constexpr float kMaxZoom = 1.12f;
constexpr float kZoomCropTop = 1.0f;
constexpr float kWallZone = 0.3f;
constexpr float kEdgeDarkening = 0.55f;
// The backdrop (the Shrouded Isles night) is drawn at the art's scale behind
// the archway's opening (its left edge in the 800 x 600 art) to the art's
// right edge, starting from this share of its width: the moon in the archway.
constexpr float kOpeningLeft = 518.0f;
constexpr float kBackdropU0 = 0.55f;
constexpr D3DCOLOR kBackdropTint = 0xFFB8B8B8U;
// Every word is cut out (alpha) and drawn over the art.
enum class Anchor
{
    // With the art.
    Art,
    // Towards the window's left edge.
    Left,
};
struct ArtButton
{
    character_select_art::Image image;
    std::uintptr_t icon_offset;
    std::uintptr_t label_offset;
    // Where the word is on the classic screen, and each state's height in its
    // strip (normal, highlighted, lit, pressed), in art pixels.
    int x;
    int y;
    int width;
    int height;
    Anchor anchor;
};
constexpr std::array<ArtButton, 4> kArtButtons = {{
    {character_select_art::Image::Play, 0x164U, 0x168U, 383, 202, 147, 68, Anchor::Art},
    {character_select_art::Image::Options, 0x174U, 0x178U, 383, 289, 147, 37, Anchor::Art},
    {character_select_art::Image::Quit, 0x17cU, 0x180U, 18, 557, 90, 41, Anchor::Left},
    {character_select_art::Image::Delete, 0x16cU, 0x170U, 539, 560, 233, 36, Anchor::Art},
}};
// The classic screen had no way back to realm select; the game's Realm
// control (icon and label, ids 0x44a/0x44b) becomes "Choose Realm" beside
// QUIT, drawn like the painted words (realm_word.tga, made by make_art.py): its
// gap from QUIT in UI pixels, and each state's size in its strip (art pixels).
constexpr std::array<std::uintptr_t, 2> kRealmControls = {0x184U, 0x188U};
constexpr float kRealmGap = 30.0f;
constexpr int kRealmArtWidth = 263;
constexpr int kRealmArtHeight = 37;
// Customize has no place on the classic screen.
constexpr std::array<std::uintptr_t, 2> kUnplacedControls = {0x15cU, 0x160U};

// Realm select, as the classic screen (the knot shield, realm.tga). Its frame
// (0x5b5abb) draws its window, then the 3D scene, then ends with
// `call 0x65c3b0` (camera in ECX) at 0x5b5afb: the classic screen is drawn
// just before that, over everything. The screen object is [0x104c0c0] while
// it is open, its window at [+0]; the window's controls are a list (head at
// window +0x40; node: next +0, control +0xc).
constexpr std::uintptr_t kRealmScreenVa = 0x0104c0c0U;
constexpr std::uintptr_t kRealmFrameEndCallVa = 0x005b5afbU;
constexpr std::uintptr_t kFrameEndVa = 0x0065c3b0U;
constexpr std::uintptr_t kWindowChildrenOffset = 0x40U;
constexpr std::uintptr_t kControlIdOffset = 0x38U;
// Each realm: its emblem panel in the art (800 x 600: x, y, width, height),
// its row in the emblems strip (top; each state that wide, four across:
// normal, highlighted, lit, pressed), where "The Realm of ..." is written,
// and the game's controls that choose it (the emblem button, ids
// 0x3e9-0x3eb, and its name, 0x3f0-0x3f2; Albion, Midgard, Hibernia).
struct RealmPanel
{
    int x;
    int y;
    int width;
    int height;
    int strip_top;
    int label_x;
    int label_y;
    int label_width;
    int label_height;
    int button_id;
    int name_id;
};
constexpr std::array<RealmPanel, 3> kRealmPanels = {{
    {339, 352, 118, 101, 0, 340, 478, 120, 50, 0x3e9, 0x3f0},
    {498, 117, 83, 105, 101, 588, 188, 126, 48, 0x3ea, 0x3f1},
    {218, 117, 88, 105, 206, 96, 188, 120, 48, 0x3eb, 0x3f2},
}};
// The emblems strip is upscaled twice, as the screen (make_art.py).
constexpr float kRealmEmblemScale = 2.0f;
constexpr int kRealmQuitIcon = 0x3ec;
constexpr int kRealmQuitLabel = 0x3ef;
// The sky's outer strips (this share of the art each side) are stretched out
// to a wide window's edges, darkening towards them.
constexpr float kRealmSkyZone = 0.12f;
constexpr int kRealmSkyColumns = 16;
constexpr int kOffScreen = -4000;

// The list, down the left as on the classic screen: ten rows (it had eight).
// "Page 1  Page 2" above the list: top, gap between labels, text size.
constexpr float kPagesTop = 16.0f;
constexpr float kPagesGap = 22.0f;
constexpr float kPagesTextSize = 16.0f;
constexpr float kListLeft = 16.0f;
constexpr float kListTop = 54.0f;
constexpr float kRowPitch = 67.0f;
constexpr float kRowWidth = 400.0f;
constexpr float kRowHeight = 50.0f;
// Names in Georgia, the location a little smaller; the names may run past the
// row (which is what takes the click).
constexpr float kTextSize = 18.0f;
constexpr float kCaptionSize = 15.0f;
constexpr float kTextWidth = 540.0f;
constexpr float kSecondLineTop = 23.0f;
constexpr float kSecondLineIndent = 12.0f;
// The rested moon left of each name: its column (the text starts after it),
// its top within the row and its size, in UI pixels.
constexpr float kMoonColumn = 38.0f;
constexpr float kMoonTop = 6.0f;
constexpr float kMoonSize = 28.0f;
constexpr D3DCOLOR kTextColour = 0xFFC9C6BEU;
// As the classic words: red for the selected character, gold under the cursor.
constexpr D3DCOLOR kSelectedColour = 0xFFD74641U;
constexpr D3DCOLOR kHoverColour = 0xFFF2CA55U;
constexpr D3DCOLOR kShadowColour = 0xC0000000U;
constexpr D3DCOLOR kSoftShadowColour = 0x50000000U;
constexpr D3DCOLOR kFillColour = 0xFFA05ADCU;
// A gauge is a groove cut into the scene: a dark trough, lit along its lower
// lip, faintly lit inside where empty; the fill has a sheen on top and a
// shade below.
constexpr D3DCOLOR kGaugeTrough = 0xB4000000U;
constexpr D3DCOLOR kGaugeLip = 0x38FFFFFFU;
constexpr D3DCOLOR kGaugeEmpty = 0x16FFFFFFU;
constexpr D3DCOLOR kGaugeSheen = 0x48FFFFFFU;
constexpr D3DCOLOR kGaugeShade = 0x38000000U;

// The rested tooltip beside a hovered character, in UI pixels: a small stone
// window in the old style, in the faces and colours of the list.
constexpr float kTooltipWidth = 310.0f;
constexpr float kTooltipPadding = 18.0f;
constexpr float kTooltipGap = 18.0f;
constexpr float kTooltipTitleSize = 17.0f;
constexpr float kTooltipBodySize = 14.0f;
constexpr float kTooltipBarHeight = 7.0f;
constexpr float kTooltipLineGap = 6.0f;
// The panel: the hall's own wall stone (a patch of the arch art: u, v, as
// shares), darkened for reading, in a bevelled bronze frame with studs at its
// corners, as old game windows were.
constexpr float kStoneU0 = 0.24f;
constexpr float kStoneU1 = 0.44f;
constexpr float kStoneV0 = 0.26f;
constexpr float kStoneV1 = 0.4f;
constexpr D3DCOLOR kTooltipStone = 0xFFFFFFFFU;
constexpr D3DCOLOR kTooltipShadeTop = 0x10000000U;
constexpr D3DCOLOR kTooltipShadeBottom = 0x48000000U;
constexpr D3DCOLOR kTooltipEdge = 0xFF0B0907U;
constexpr D3DCOLOR kTooltipBronze = 0xFF8C7444U;
constexpr D3DCOLOR kTooltipBronzeLight = 0xFFC2A266U;
constexpr D3DCOLOR kTooltipBronzeDark = 0xFF4E3E22U;
constexpr D3DCOLOR kTooltipShadow = 0x70000000U;
constexpr D3DCOLOR kTooltipRule = 0xA08C7444U;
// The tooltip's bar is split into bubbles, as DAoC's own experience bar.
constexpr int kTooltipBarSegments = 10;
constexpr D3DCOLOR kGaugeSegmentLine = 0xD0000000U;
constexpr D3DCOLOR kTooltipTitle = 0xFFE8C46AU;
constexpr D3DCOLOR kTooltipPercent = 0xFFD9B8F5U;
constexpr D3DCOLOR kTooltipBody = 0xFFE6E0D4U;
constexpr D3DCOLOR kTooltipNote = 0xFFCDBB86U;
constexpr D3DCOLOR kTooltipTextShadow = 0xC0000000U;

// Where the character stands: on the floor before the archway, as a fraction
// of the art (centre x, centre y, height). The character's place in the view
// plane (x, y, height) at the game's camera.
constexpr float kFigureCentreX = 0.8f;
constexpr float kFigureCentreY = 0.65f;
constexpr float kFigureHeight = 0.5f;
constexpr float kViewFigureX = -0.108f;
constexpr float kViewFigureY = -0.0791f;
constexpr float kViewFigureHeight = 0.314f;

constexpr DWORD kVertexFvf = D3DFVF_XYZRHW | D3DFVF_DIFFUSE | D3DFVF_TEX1;

struct Vertex
{
    float x;
    float y;
    float z;
    float rhw;
    D3DCOLOR colour;
    float u;
    float v;
};

// Quads drawn in one go: untextured ones (bars, in vertex colour) first, then
// each texture tinted by its vertex colour.
struct DrawList
{
    std::vector<Vertex> plain;
    std::vector<std::pair<IDirect3DBaseTexture9*, std::vector<Vertex>>> textured;
};

using GetCursorPosFn = BOOL(WINAPI*)(LPPOINT);

// Where the UI pass of the frame being drawn goes, as fractions of the window:
// the largest centred rectangle with the UI's own aspect.
struct UiArea
{
    float left{};
    float top{};
    float width{1.0f};
    float height{1.0f};
};

struct Frustum
{
    float left{};
    float right{};
    float top{};
    float bottom{};
    bool operator==(const Frustum&) const = default;
};

std::mutex g_mutex;
// Tenths of a percent by character name, from the latest overview.
struct RestedPool
{
    // Tenths of a percent.
    unsigned full{};
    unsigned hours_to_full{};
    unsigned bonus_percent{};
    std::uint8_t flags{};
};
// By character name, from the latest overview.
std::map<std::string, RestedPool> g_rested;
std::uintptr_t g_record_read = kRecordReadVa;
std::uintptr_t g_packet_write_byte = kPacketWriteByteVa;
// The page the next overview request asks for (0: none).
volatile int g_pending_page{};
LogFunction g_log{};
std::uintptr_t g_frame_begin = kFrameBeginVa;
std::uintptr_t g_ui_pass_begin = kUiPassBeginVa;
std::uintptr_t g_ui_pass_end = kUiPassEndVa;
GetCursorPosFn g_get_cursor_pos{};
// Set while character select is drawn fitted; read by the cursor hook.
bool g_fitted{};
UiArea g_area;
// The viewport the UI pass replaced, put back when it closes.
std::optional<D3DVIEWPORT9> g_full_viewport;
// The camera's own frustum, and the one this patch last gave it.
std::uintptr_t g_camera{};
Frustum g_camera_frustum;
Frustum g_written_frustum;
// The character select screen last seen open.
std::uintptr_t g_selection_screen{};

void __cdecl OnRecordRead(std::uint32_t result, const std::uint8_t* record)
{
    if ((result & 0xffU) == 0U || record == nullptr || record[0] == 0U ||
        record[kRecordLevelOffset] == 0U)
        return;
    const std::string name(reinterpret_cast<const char*>(record),
        strnlen(reinterpret_cast<const char*>(record), kRecordNameLength));
    const std::uint8_t* rested = record + kRecordAppearanceOffset + kRestedByte;
    std::scoped_lock lock(g_mutex);
    if (rested[0] != kRestedMarker)
    {
        g_rested.erase(name);
        return;
    }
    RestedPool pool;
    pool.full = std::min(static_cast<unsigned>(rested[1]) | (static_cast<unsigned>(rested[2]) << 8U), kRestedFull);
    pool.hours_to_full = static_cast<unsigned>(rested[3]) | (static_cast<unsigned>(rested[4]) << 8U);
    pool.bonus_percent = rested[5];
    pool.flags = rested[6];
    g_rested[name] = pool;
}

// Replaces `call 0x417f0f`: runs it with EAX and EBX as they were, then reads
// the record it filled. Every register it returns is kept.
__declspec(naked) void RecordReadStub()
{
    __asm
    {
        push eax
        call dword ptr [g_record_read]
        push edx
        push ecx
        push eax
        push dword ptr [esp + 12]
        push eax
        call OnRecordRead
        add esp, 8
        pop eax
        pop ecx
        pop edx
        add esp, 4
        ret
    }
}

template <typename T>
bool ReadGame(std::uintptr_t address, T* value)
{
    __try
    {
        *value = *reinterpret_cast<const T*>(address);
        return true;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return false;
    }
}

template <typename T>
void WriteGame(std::uintptr_t address, const T& value)
{
    __try
    {
        *reinterpret_cast<T*>(address) = value;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
    }
}

// After the request's realm byte is written: a page switch adds its marker
// and page, written straight into the packet buffer (the writer: buffer +4,
// capacity +8, length +0xc).
void __cdecl AppendPageRequest(std::uint32_t written)
{
    const int page = g_pending_page;
    g_pending_page = 0;
    if ((written & 0xffU) == 0U || page <= 0) return;
    std::uintptr_t buffer{};
    std::uint32_t capacity{};
    std::uint32_t length{};
    if (!ReadGame(kPacketWriterVa + 4U, &buffer) || buffer == 0U || !ReadGame(kPacketWriterVa + 8U, &capacity) ||
        !ReadGame(kPacketWriterVa + 0xcU, &length) || length + 2U > capacity)
        return;
    const std::array<std::uint8_t, 2> bytes = {kPageRequestMarker, static_cast<std::uint8_t>(page)};
    WriteGame(buffer + length, bytes);
    WriteGame(kPacketWriterVa + 0xcU, length + 2U);
    if (g_log) g_log(page == 1 ? L"Character select: asked for page 1." : L"Character select: asked for page 2.");
}

// Replaces `call 0x42c16c` (writer in EAX, one byte argument, ret 4): writes
// the realm, then any page; AL (written or not) is kept.
__declspec(naked) void RequestRealmWriteStub()
{
    __asm
    {
        push dword ptr [esp + 4]
        call dword ptr [g_packet_write_byte]
        pushad
        push eax
        call AppendPageRequest
        add esp, 4
        popad
        ret 4
    }
}

// The page shown and the page count, if the server reports them.
bool CurrentPages(int* page, int* count)
{
    std::uint32_t word{};
    if (!ReadGame(kPageWordVa, &word) || (word >> 16U) != kPageWordMarker) return false;
    *count = static_cast<int>((word >> 8U) & 0xffU);
    *page = static_cast<int>(word & 0xffU);
    return *count > 1 && *page >= 1 && *page <= *count;
}

// A page label's left and right edge, in UI pixels.
struct PageLabel
{
    float left;
    float right;
};


void AppendQuad(std::vector<Vertex>& vertices, float left, float top, float right, float bottom,
    D3DCOLOR colour, float u0 = 0.0f, float v0 = 0.0f, float u1 = 1.0f, float v1 = 1.0f)
{
    const Vertex a{left, top, 0.0f, 1.0f, colour, u0, v0};
    const Vertex b{right, top, 0.0f, 1.0f, colour, u1, v0};
    const Vertex c{left, bottom, 0.0f, 1.0f, colour, u0, v1};
    const Vertex d{right, bottom, 0.0f, 1.0f, colour, u1, v1};
    vertices.insert(vertices.end(), {a, b, c, c, b, d});
}

// A textured quad whose tint shades from `left_colour` to `right_colour`.
void AppendTexturedGradient(std::vector<Vertex>& vertices, float left, float top, float right, float bottom,
    D3DCOLOR left_colour, D3DCOLOR right_colour, float u_left, float u_right, float v_bottom)
{
    const Vertex a{left, top, 0.0f, 1.0f, left_colour, u_left, 0.0f};
    const Vertex b{right, top, 0.0f, 1.0f, right_colour, u_right, 0.0f};
    const Vertex c{left, bottom, 0.0f, 1.0f, left_colour, u_left, v_bottom};
    const Vertex d{right, bottom, 0.0f, 1.0f, right_colour, u_right, v_bottom};
    vertices.insert(vertices.end(), {a, b, c, c, b, d});
}

// An untextured quad shading from `top_colour` to `bottom_colour`.
void AppendVerticalGradient(std::vector<Vertex>& vertices, float left, float top, float right, float bottom,
    D3DCOLOR top_colour, D3DCOLOR bottom_colour)
{
    const Vertex a{left, top, 0.0f, 1.0f, top_colour, 0.0f, 0.0f};
    const Vertex b{right, top, 0.0f, 1.0f, top_colour, 0.0f, 0.0f};
    const Vertex c{left, bottom, 0.0f, 1.0f, bottom_colour, 0.0f, 0.0f};
    const Vertex d{right, bottom, 0.0f, 1.0f, bottom_colour, 0.0f, 0.0f};
    vertices.insert(vertices.end(), {a, b, c, c, b, d});
}

// The rested gauge, in window pixels (whole pixels; `edge` is the trough's
// rim): `fraction` of it filled.
void AppendGauge(std::vector<Vertex>& vertices, float left, float top, float right, float bottom, float fraction,
    float edge, int segments = 1)
{
    const auto quad = [&](float l, float t, float r, float b, D3DCOLOR colour) {
        AppendQuad(vertices, l - 0.5f, t - 0.5f, r - 0.5f, b - 0.5f, colour);
    };
    quad(left - edge, top - edge, right + edge, bottom + edge, kGaugeTrough);
    quad(left - edge, bottom, right + edge, bottom + edge, kGaugeLip);
    quad(left, top, right, bottom, kGaugeEmpty);
    const float filled = std::round(left + (right - left) * std::clamp(fraction, 0.0f, 1.0f));
    if (filled <= left) return;
    quad(left, top, filled, bottom, kFillColour);
    const float height = bottom - top;
    if (height >= 3.0f)
    {
        quad(left, top, filled, top + std::max(1.0f, std::round(height * 0.4f)), kGaugeSheen);
        quad(left, bottom - std::max(1.0f, std::round(height * 0.25f)), filled, bottom, kGaugeShade);
    }
    // Bubbles: a dark notch between each.
    for (int i = 1; i < segments; ++i)
    {
        const float x = std::round(left + (right - left) * static_cast<float>(i) / static_cast<float>(segments));
        quad(x - std::floor(edge * 0.5f), top, x - std::floor(edge * 0.5f) + edge, bottom, kGaugeSegmentLine);
    }
}

// Drawn inside DAoC's frame, so every piece of device state it touches is put
// back exactly. No state block: those would have to be released around a
// device reset this DLL does not see.
void Draw(IDirect3DDevice9* device, const DrawList& list, DWORD filter)
{
    constexpr std::array<D3DRENDERSTATETYPE, 14> kRenderStates = {
        D3DRS_ZENABLE, D3DRS_ZWRITEENABLE, D3DRS_LIGHTING, D3DRS_FOGENABLE, D3DRS_CULLMODE,
        D3DRS_ALPHATESTENABLE, D3DRS_ALPHABLENDENABLE, D3DRS_SRCBLEND, D3DRS_DESTBLEND,
        D3DRS_BLENDOP, D3DRS_SEPARATEALPHABLENDENABLE, D3DRS_SCISSORTESTENABLE,
        D3DRS_STENCILENABLE, D3DRS_SRGBWRITEENABLE};
    constexpr std::array<D3DTEXTURESTAGESTATETYPE, 7> kStageStates = {
        D3DTSS_COLOROP, D3DTSS_COLORARG1, D3DTSS_COLORARG2, D3DTSS_ALPHAOP, D3DTSS_ALPHAARG1,
        D3DTSS_ALPHAARG2, D3DTSS_TEXCOORDINDEX};
    constexpr std::array<D3DSAMPLERSTATETYPE, 4> kSamplerStates = {
        D3DSAMP_MINFILTER, D3DSAMP_MAGFILTER, D3DSAMP_ADDRESSU, D3DSAMP_ADDRESSV};
    std::array<DWORD, kRenderStates.size()> render_states{};
    std::array<DWORD, kStageStates.size()> stage_states{};
    std::array<DWORD, kSamplerStates.size()> sampler_states{};
    DWORD stage_one_colour{};
    for (std::size_t i = 0; i < kRenderStates.size(); ++i)
        device->GetRenderState(kRenderStates[i], &render_states[i]);
    for (std::size_t i = 0; i < kStageStates.size(); ++i)
        device->GetTextureStageState(0, kStageStates[i], &stage_states[i]);
    for (std::size_t i = 0; i < kSamplerStates.size(); ++i)
        device->GetSamplerState(0, kSamplerStates[i], &sampler_states[i]);
    device->GetTextureStageState(1, D3DTSS_COLOROP, &stage_one_colour);
    IDirect3DBaseTexture9* texture{};
    IDirect3DPixelShader9* pixel_shader{};
    IDirect3DVertexShader9* vertex_shader{};
    IDirect3DVertexDeclaration9* declaration{};
    IDirect3DVertexBuffer9* stream{};
    UINT stream_offset{};
    UINT stream_stride{};
    DWORD fvf{};
    device->GetTexture(0, &texture);
    device->GetPixelShader(&pixel_shader);
    device->GetVertexShader(&vertex_shader);
    device->GetVertexDeclaration(&declaration);
    device->GetStreamSource(0, &stream, &stream_offset, &stream_stride);
    device->GetFVF(&fvf);

    device->SetRenderState(D3DRS_ZENABLE, FALSE);
    device->SetRenderState(D3DRS_ZWRITEENABLE, FALSE);
    device->SetRenderState(D3DRS_LIGHTING, FALSE);
    device->SetRenderState(D3DRS_FOGENABLE, FALSE);
    device->SetRenderState(D3DRS_CULLMODE, D3DCULL_NONE);
    device->SetRenderState(D3DRS_ALPHATESTENABLE, FALSE);
    device->SetRenderState(D3DRS_ALPHABLENDENABLE, TRUE);
    device->SetRenderState(D3DRS_SRCBLEND, D3DBLEND_SRCALPHA);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA);
    device->SetRenderState(D3DRS_BLENDOP, D3DBLENDOP_ADD);
    device->SetRenderState(D3DRS_SEPARATEALPHABLENDENABLE, FALSE);
    device->SetRenderState(D3DRS_SCISSORTESTENABLE, FALSE);
    device->SetRenderState(D3DRS_STENCILENABLE, FALSE);
    device->SetRenderState(D3DRS_SRGBWRITEENABLE, FALSE);
    device->SetTextureStageState(1, D3DTSS_COLOROP, D3DTOP_DISABLE);
    device->SetTextureStageState(0, D3DTSS_TEXCOORDINDEX, 0);
    device->SetSamplerState(0, D3DSAMP_MINFILTER, filter);
    device->SetSamplerState(0, D3DSAMP_MAGFILTER, filter);
    device->SetSamplerState(0, D3DSAMP_ADDRESSU, D3DTADDRESS_CLAMP);
    device->SetSamplerState(0, D3DSAMP_ADDRESSV, D3DTADDRESS_CLAMP);
    device->SetPixelShader(nullptr);
    device->SetVertexShader(nullptr);
    device->SetFVF(kVertexFvf);

    if (!list.plain.empty())
    {
        device->SetTexture(0, nullptr);
        device->SetTextureStageState(0, D3DTSS_COLOROP, D3DTOP_SELECTARG2);
        device->SetTextureStageState(0, D3DTSS_COLORARG2, D3DTA_DIFFUSE);
        device->SetTextureStageState(0, D3DTSS_ALPHAOP, D3DTOP_SELECTARG2);
        device->SetTextureStageState(0, D3DTSS_ALPHAARG2, D3DTA_DIFFUSE);
        device->DrawPrimitiveUP(D3DPT_TRIANGLELIST, static_cast<UINT>(list.plain.size() / 3U),
            list.plain.data(), sizeof(Vertex));
    }
    device->SetTextureStageState(0, D3DTSS_COLOROP, D3DTOP_MODULATE);
    device->SetTextureStageState(0, D3DTSS_COLORARG1, D3DTA_TEXTURE);
    device->SetTextureStageState(0, D3DTSS_COLORARG2, D3DTA_DIFFUSE);
    device->SetTextureStageState(0, D3DTSS_ALPHAOP, D3DTOP_MODULATE);
    device->SetTextureStageState(0, D3DTSS_ALPHAARG1, D3DTA_TEXTURE);
    device->SetTextureStageState(0, D3DTSS_ALPHAARG2, D3DTA_DIFFUSE);
    for (const auto& [quad_texture, vertices] : list.textured)
    {
        device->SetTexture(0, quad_texture);
        device->DrawPrimitiveUP(D3DPT_TRIANGLELIST, static_cast<UINT>(vertices.size() / 3U),
            vertices.data(), sizeof(Vertex));
    }

    for (std::size_t i = 0; i < kRenderStates.size(); ++i)
        device->SetRenderState(kRenderStates[i], render_states[i]);
    for (std::size_t i = 0; i < kStageStates.size(); ++i)
        device->SetTextureStageState(0, kStageStates[i], stage_states[i]);
    for (std::size_t i = 0; i < kSamplerStates.size(); ++i)
        device->SetSamplerState(0, kSamplerStates[i], sampler_states[i]);
    device->SetTextureStageState(1, D3DTSS_COLOROP, stage_one_colour);
    device->SetTexture(0, texture);
    device->SetPixelShader(pixel_shader);
    device->SetVertexShader(vertex_shader);
    if (declaration != nullptr) device->SetVertexDeclaration(declaration);
    else device->SetFVF(fvf);
    // DrawPrimitiveUP leaves stream 0 unbound; DAoC's renderer believes its own
    // buffer is still there.
    device->SetStreamSource(0, stream, stream_offset, stream_stride);
    for (IUnknown* held : std::initializer_list<IUnknown*>{
             texture, pixel_shader, vertex_shader, declaration, stream})
        if (held != nullptr) held->Release();
}

struct Frame
{
    std::uintptr_t screen{};
    std::uintptr_t list{};
    std::uintptr_t camera{};
    IDirect3DDevice9* device{};
    int ui_width{};
    int ui_height{};
};

// The open character select screen and the device it draws with.
std::optional<Frame> CurrentFrame()
{
    Frame frame;
    std::uintptr_t renderer{};
    if (!ReadGame(kScreenVa, &frame.screen) || frame.screen == 0U ||
        !ReadGame(frame.screen, &frame.list) || frame.list == 0U ||
        !ReadGame(frame.screen + kScreenCameraOffset, &frame.camera) || frame.camera == 0U ||
        !ReadGame(frame.camera + kCameraRendererOffset, &renderer) || renderer == 0U ||
        !ReadGame(renderer + kRendererDeviceOffset, &frame.device) || frame.device == nullptr ||
        !ReadGame(kUiWidthVa, &frame.ui_width) || !ReadGame(kUiHeightVa, &frame.ui_height) ||
        frame.ui_width <= 0 || frame.ui_height <= 0)
        return std::nullopt;
    return frame;
}

std::string ReadText(std::uintptr_t address)
{
    std::array<char, kSlotTextLength> text{};
    if (!ReadGame(address, &text)) return {};
    return std::string(text.data(), strnlen(text.data(), text.size()));
}

// The game's strings are in the ANSI code page.
std::wstring Widen(const std::string& text)
{
    if (text.empty()) return {};
    const int length = MultiByteToWideChar(CP_ACP, 0, text.data(), static_cast<int>(text.size()), nullptr, 0);
    std::wstring wide(static_cast<std::size_t>(std::max(length, 0)), L'\0');
    if (length > 0)
        MultiByteToWideChar(CP_ACP, 0, text.data(), static_cast<int>(text.size()), wide.data(), length);
    return wide;
}

int UsableSlots(const Frame& frame)
{
    int usable{};
    if (!ReadGame(frame.screen + kScreenUsableSlotsOffset, &usable)) return 0;
    return std::clamp(usable, 0, kSlotCount);
}

UiArea FitArea(const D3DVIEWPORT9& viewport, int ui_width, int ui_height)
{
    const float width = static_cast<float>(viewport.Width);
    const float height = static_cast<float>(viewport.Height);
    const float scale = std::min(width / static_cast<float>(ui_width), height / static_cast<float>(ui_height));
    // Whole pixels for the fitted rectangle, so text stays on the pixel grid.
    const float fitted_width = std::round(static_cast<float>(ui_width) * scale);
    const float fitted_height = std::round(static_cast<float>(ui_height) * scale);
    UiArea area;
    area.left = std::floor((width - fitted_width) * 0.5f) / width;
    area.top = std::floor((height - fitted_height) * 0.5f) / height;
    area.width = fitted_width / width;
    area.height = fitted_height / height;
    return area;
}

// How far the window reaches past the 4:3 rectangle on each side, in UI
// pixels (0 on a 4:3 or taller window).
float StageSide(const UiArea& area, int ui_width)
{
    if (area.width <= 0.0f || area.left <= 0.0f) return 0.0f;
    return area.left / area.width * static_cast<float>(ui_width);
}

UiArea CurrentArea()
{
    std::scoped_lock lock(g_mutex);
    return g_fitted ? g_area : UiArea{};
}

// The list's left edge, in UI pixels.
float ListLeft(float side)
{
    return kListLeft - std::min(side, kBackgroundSide) * kEdgeReach;
}

// How far the art is zoomed in on this window (1 on a 4:3 one).
float Zoom(const UiArea& area)
{
    if (area.width <= 0.0f || area.left <= 0.0f) return 1.0f;
    return std::clamp(1.0f + (1.0f / area.width - 1.0f) * kZoomPerWidth, 1.0f, kMaxZoom);
}

// The zoomed art's left edge, as a share of the window: against the right
// edge on a wide window, centred otherwise.
float ArtLeftShare(const UiArea& area, float zoom)
{
    const float art_width = area.width * zoom;
    return art_width < 1.0f ? 1.0f - art_width : area.left - (art_width - area.width) * 0.5f;
}

// A point of the 800 x 600 art, as a share of the fitted 4:3 rectangle (the UI
// space), once zoomed and placed.
float ArtShareX(float art_x, float zoom, const UiArea& area)
{
    if (area.width <= 0.0f) return art_x / 800.0f;
    const float window = ArtLeftShare(area, zoom) + art_x / 800.0f * area.width * zoom;
    return (window - area.left) / area.width;
}

float ArtShareY(float art_y, float zoom)
{
    return art_y / 600.0f * zoom - (zoom - 1.0f) * kZoomCropTop;
}

struct UiRect
{
    float left;
    float top;
    float right;
    float bottom;
};

// Where a word is, in UI pixels: painted ones move and grow with the zoomed
// art, cut-out ones keep their size towards the window's edges.
UiRect ButtonRect(const ArtButton& button, const UiArea& area, int ui_width, int ui_height)
{
    const float x = static_cast<float>(button.x);
    const float y = static_cast<float>(button.y);
    const float w = static_cast<float>(button.width);
    const float h = static_cast<float>(button.height);
    const float zoom = Zoom(area);
    const float side = StageSide(area, ui_width);
    if (button.anchor == Anchor::Art)
    {
        const float uw = static_cast<float>(ui_width);
        const float uh = static_cast<float>(ui_height);
        return {ArtShareX(x, zoom, area) * uw, ArtShareY(y, zoom) * uh, ArtShareX(x + w, zoom, area) * uw,
            ArtShareY(y + h, zoom) * uh};
    }
    const float left = x * kArtScale - std::min(side, kBackgroundSide) * kEdgeReach;
    return {left, y * kArtScale, left + w * kArtScale, (y + h) * kArtScale};
}

// "Choose Realm", in UI pixels: beside QUIT, centred on it.
UiRect RealmRect(const UiArea& area, int ui_width, int ui_height)
{
    const UiRect quit = ButtonRect(kArtButtons[2], area, ui_width, ui_height);
    const float width = static_cast<float>(kRealmArtWidth) * kArtScale;
    const float height = static_cast<float>(kRealmArtHeight) * kArtScale;
    const float top = (quit.top + quit.bottom - height) * 0.5f;
    return {quit.right + kRealmGap, top, quit.right + kRealmGap + width, top + height};
}

void SetRect(std::uintptr_t control, int x, int y, int width, int height)
{
    if (control == 0U) return;
    const std::array<int, 4> rect = {x, y, width, height};
    WriteGame(control + kControlRectOffset, rect);
    // The whole of what is drawn takes the click, not just the stock art's size.
    const std::array<int, 4> hit_box = {0, 0, height, width};
    WriteGame(control + kControlHitBoxOffset, hit_box);
}

// The game's controls go where the classic screen shows them, so its own
// hit-testing matches what is drawn.
void PlaceControls(const Frame& frame)
{
    const UiArea area = CurrentArea();
    const float side = StageSide(area, frame.ui_width);
    const int list_left = static_cast<int>(std::lround(ListLeft(side)));
    WriteGame(frame.list + kWindowWidthOffset, frame.ui_width + static_cast<int>(std::ceil(side)));
    for (int slot = 0; slot < kSlotCount; ++slot)
    {
        const int top = static_cast<int>(kListTop + kRowPitch * static_cast<float>(slot));
        for (const std::uintptr_t controls : {kListRadiosOffset, kListFirstLinesOffset, kListSecondLinesOffset})
        {
            std::uintptr_t control{};
            if (ReadGame(frame.list + controls + slot * 4U, &control))
                SetRect(control, list_left, top, static_cast<int>(kRowWidth), static_cast<int>(kRowHeight));
        }
    }
    for (const ArtButton& button : kArtButtons)
    {
        for (const std::uintptr_t offset : {button.icon_offset, button.label_offset})
        {
            std::uintptr_t control{};
            if (ReadGame(frame.list + offset, &control))
            {
                const UiRect rect = ButtonRect(button, area, frame.ui_width, frame.ui_height);
                SetRect(control, static_cast<int>(std::lround(rect.left)), static_cast<int>(std::lround(rect.top)),
                    static_cast<int>(std::lround(rect.right - rect.left)),
                    static_cast<int>(std::lround(rect.bottom - rect.top)));
            }
        }
    }
    const UiRect realm = RealmRect(area, frame.ui_width, frame.ui_height);
    for (const std::uintptr_t offset : kRealmControls)
    {
        std::uintptr_t control{};
        if (ReadGame(frame.list + offset, &control))
            SetRect(control, static_cast<int>(std::lround(realm.left)), static_cast<int>(std::lround(realm.top)),
                static_cast<int>(std::lround(realm.right - realm.left)),
                static_cast<int>(std::lround(realm.bottom - realm.top)));
    }
    for (const std::uintptr_t offset : kUnplacedControls)
    {
        std::uintptr_t control{};
        if (ReadGame(frame.list + offset, &control)) SetRect(control, kOffScreen, kOffScreen, 1, 1);
    }
}

// The 3D stone circle is hidden (the classic background is drawn instead)
// and the camera's frustum is moved so the character stands on the rock to the
// right, at the size it had there.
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

    Frustum current{};
    if (!ReadGame(frame.camera + kCameraFrustumOffset, &current)) return;
    // The game sets its frustum when the screen opens or the window changes;
    // anything other than this patch's last value is the game's own.
    if (frame.camera != g_camera || !(current == g_written_frustum))
    {
        g_camera = frame.camera;
        g_camera_frustum = current;
    }
    const float width = static_cast<float>(viewport.Width);
    const float height = static_cast<float>(viewport.Height);
    // The figure's height on screen, as a share of the window.
    const float zoom = Zoom(area);
    const float figure_share = kFigureHeight * area.height * zoom;
    const float half_height = kViewFigureHeight / (2.0f * figure_share);
    const float half_width = half_height * width / height;
    const float centre_x =
        2.0f * (area.left + ArtShareX(kFigureCentreX * 800.0f, zoom, area) * area.width) - 1.0f;
    const float centre_y = 1.0f - 2.0f * (area.top + ArtShareY(kFigureCentreY * 600.0f, zoom) * area.height);
    const float shift_x = kViewFigureX - centre_x * half_width;
    const float shift_y = kViewFigureY - centre_y * half_height;
    Frustum staged{shift_x - half_width, shift_x + half_width, shift_y + half_height, shift_y - half_height};
    // Keep the game's handedness of each axis.
    if (g_camera_frustum.left > g_camera_frustum.right) std::swap(staged.left, staged.right);
    if (g_camera_frustum.top < g_camera_frustum.bottom) std::swap(staged.top, staged.bottom);
    WriteGame(frame.camera + kCameraFrustumOffset, staged);
    g_written_frustum = staged;
}

// Where share `x` of the zoomed art (below 0 on a wide window's left) samples
// the art: as it is, and left of it the wall's left strip, mirrored back and
// forth.
float WallU(float x)
{
    if (x >= 0.0f) return x;
    const float t = std::fmod(-x, 2.0f * kWallZone);
    return t <= kWallZone ? t : 2.0f * kWallZone - t;
}

// The tint at share `x` of the zoomed art: darkening across the wall laid out
// to its left.
D3DCOLOR EdgeShade(float x, float side)
{
    float brightness = 1.0f;
    if (side > 0.0f && x < 0.0f)
        brightness = 1.0f - kEdgeDarkening * std::pow(std::clamp(-x / side, 0.0f, 1.0f), 1.3f);
    const auto level = static_cast<DWORD>(std::lround(255.0f * brightness));
    return 0xFF000000U | (level << 16U) | (level << 8U) | level;
}

// The classic background, zoomed a little on a wide window and against its
// right edge, the wall carried on to its left edge; the night behind the
// archway first.
void DrawBackground(const Frame& frame, const D3DVIEWPORT9& viewport, const UiArea& area)
{
    const auto art = character_select_art::Get(frame.device, character_select_art::Image::Background);
    const auto backdrop = character_select_art::Get(frame.device, character_select_art::Image::Backdrop);
    if (art.texture == nullptr) return;
    const float x0 = static_cast<float>(viewport.X);
    const float y0 = static_cast<float>(viewport.Y);
    const float width = static_cast<float>(viewport.Width);
    const float height = static_cast<float>(viewport.Height);
    const float zoom = Zoom(area);
    // The zoomed art, in window pixels.
    const float fitted_height = height * area.height;
    const float art_width = width * area.width * zoom;
    const float art_height = fitted_height * zoom;
    const float art_left = std::round(x0 + width * ArtLeftShare(area, zoom));
    const float art_top = y0 + height * area.top - (art_height - fitted_height) * kZoomCropTop;
    const float u_full = static_cast<float>(art.width) / static_cast<float>(art.texture_width);
    const float v_full = static_cast<float>(art.height) / static_cast<float>(art.texture_height);
    // Only the rows in the window.
    const float top = std::max(art_top, y0);
    const float bottom = std::min(art_top + art_height, y0 + height);
    const float v0 = (top - art_top) / art_height * v_full;
    const float v1 = (bottom - art_top) / art_height * v_full;
    const float side = std::max(0.0f, (art_left - x0) / art_width);

    DrawList list;
    // Night under everything, should any sliver of the window go uncovered.
    AppendQuad(list.plain, x0 - 0.5f, y0 - 0.5f, x0 + width - 0.5f, y0 + height - 0.5f, 0xFF050407U);
    if (backdrop.texture != nullptr)
    {
        const float bu = static_cast<float>(backdrop.width) / static_cast<float>(backdrop.texture_width);
        const float bv = static_cast<float>(backdrop.height) / static_cast<float>(backdrop.texture_height);
        const float night_left = art_left + kOpeningLeft / 800.0f * art_width;
        // As far as the window, or the backdrop's own right edge.
        const float night_right =
            std::min(std::max(x0 + width, art_left + art_width), night_left + (1.0f - kBackdropU0) * art_width);
        const float u1 = kBackdropU0 + (night_right - night_left) / art_width;
        std::vector<Vertex> night;
        AppendQuad(night, night_left - 0.5f, art_top - 0.5f, night_right - 0.5f, art_top + art_height - 0.5f,
            kBackdropTint, kBackdropU0 * bu, 0.0f, u1 * bu, bv);
        list.textured.emplace_back(backdrop.texture, std::move(night));
    }

    // Column edges: each mirrored copy of the wall's strip one piece (its
    // sampling is linear within it), the art itself one piece.
    std::vector<float> edges;
    const float right = std::min(art_left + art_width, x0 + width);
    const float step = art_width * kWallZone;
    edges.push_back(x0);
    for (float edge = art_left; edge > x0 + 0.5f && step > 0.0f; edge -= step) edges.push_back(edge);
    if (right > x0 + 0.5f) edges.push_back(right);
    std::sort(edges.begin(), edges.end());
    edges.erase(std::unique(edges.begin(), edges.end()), edges.end());
    std::vector<Vertex> quads;
    for (std::size_t i = 0; i + 1 < edges.size(); ++i)
    {
        const float a = edges[i];
        const float b = edges[i + 1];
        const float share_a = (a - art_left) / art_width;
        const float share_b = (b - art_left) / art_width;
        // Each piece lies between two turns of the mirroring, so its
        // sampling is linear.
        const float ua = WallU(share_a) * u_full;
        const float ub = WallU(share_b) * u_full;
        const D3DCOLOR ca = EdgeShade(share_a, side);
        const D3DCOLOR cb = EdgeShade(share_b, side);
        const Vertex tl{a - 0.5f, top - 0.5f, 0.0f, 1.0f, ca, ua, v0};
        const Vertex tr{b - 0.5f, top - 0.5f, 0.0f, 1.0f, cb, ub, v0};
        const Vertex bl{a - 0.5f, bottom - 0.5f, 0.0f, 1.0f, ca, ua, v1};
        const Vertex br{b - 0.5f, bottom - 0.5f, 0.0f, 1.0f, cb, ub, v1};
        quads.insert(quads.end(), {tl, tr, bl, bl, tr, br});
    }
    list.textured.emplace_back(art.texture, std::move(quads));
    Draw(frame.device, list, D3DTEXF_LINEAR);
}

using ListCommandFn = void(__thiscall*)(std::uintptr_t window, std::uintptr_t control);

// As on the classic screen, choosing "Create New Character" goes straight to
// character creation: when the player clicks an empty slot (the button goes
// up over its row and the game has selected it), the list runs the Play
// command, which creates for an empty slot. A click, not a change of
// selection, so the same slot works again after cancelling out of creation
// (it is still the selected one), and the screen moving the selection itself
// as the characters arrive starts nothing. Only a press seen while this
// screen is open counts.
bool g_button_down{};
// The page labels as last drawn, in UI pixels (left, right), and their row.
std::array<PageLabel, 4> g_page_labels{};
int g_page_label_count{};

void RunListCommand(const Frame& frame, std::uintptr_t control_offset)
{
    std::uintptr_t vtable{};
    std::uintptr_t command{};
    std::uintptr_t control{};
    if (!ReadGame(frame.list, &vtable) || !ReadGame(vtable + kListCommandVtableOffset, &command) ||
        command != kListCommandVa || !ReadGame(frame.list + control_offset, &control) || control == 0U)
        return;
    reinterpret_cast<ListCommandFn>(command)(frame.list, control);
}

// The left button as the game sees it: down only while the game's window is
// in front (GetAsyncKeyState reports clicks anywhere on the desktop).
bool GameButtonDown()
{
    std::uintptr_t handle{};
    if (!ReadGame(kGameWindowVa, &handle) || reinterpret_cast<HWND>(handle) != GetForegroundWindow()) return false;
    return (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;
}

void OnListClick(const Frame& frame)
{
    const bool down = GameButtonDown();
    if (frame.screen != g_selection_screen)
    {
        g_selection_screen = frame.screen;
        g_button_down = false;
        return;
    }
    const bool released = g_button_down && !down;
    g_button_down = down;
    if (!released) return;
    int cursor_x{};
    int cursor_y{};
    if (!ReadGame(kUiCursorXVa, &cursor_x) || !ReadGame(kUiCursorYVa, &cursor_y)) return;
    const float x = static_cast<float>(cursor_x);
    const float y = static_cast<float>(cursor_y);

    // A page label: ask for that page, and have the screen open again.
    int page{};
    int count{};
    if (CurrentPages(&page, &count) && y >= kPagesTop && y < kPagesTop + kPagesTextSize * 1.6f)
    {
        for (int i = 0; i < std::min(count, g_page_label_count); ++i)
        {
            if (x < g_page_labels[i].left || x >= g_page_labels[i].right || i + 1 == page) continue;
            g_pending_page = i + 1;
            WriteGame(frame.screen + kScreenResultOffset, kScreenReopen);
            if (g_log) g_log(L"Character select: page label clicked.");
            return;
        }
    }

    // An empty slot: straight to creation.
    int selected = -1;
    if (!ReadGame(frame.screen + kScreenSelectedOffset, &selected)) return;
    const float list_left = ListLeft(StageSide(CurrentArea(), frame.ui_width));
    const float row = kListTop + kRowPitch * static_cast<float>(selected);
    if (selected < 0 || selected >= UsableSlots(frame) || x < list_left || x >= list_left + kRowWidth || y < row ||
        y >= row + kRowHeight ||
        !ReadText(frame.screen + kScreenSlotsOffset + selected * kScreenSlotStride).empty())
        return;
    RunListCommand(frame, kPlayControlOffset);
}

void __cdecl AfterFrameBegin()
{
    const auto frame = CurrentFrame();
    if (frame) OnListClick(*frame);
    D3DVIEWPORT9 viewport{};
    if (!frame || FAILED(frame->device->GetViewport(&viewport)) || viewport.Width == 0U ||
        viewport.Height == 0U)
        return;
    const UiArea area = FitArea(viewport, frame->ui_width, frame->ui_height);
    DrawBackground(*frame, viewport, area);
    StageScene(*frame, viewport, area);
}

// Lays out and queues the list (outlined text, rested bars) and the lit state
// of the button under the cursor, in the coordinates of `viewport`, which
// shows the whole UI space.
std::wstring FillTime(unsigned hours)
{
    const unsigned days = hours / 24U;
    const unsigned rest = hours % 24U;
    const auto unit = [](unsigned n, const wchar_t* one, const wchar_t* many) {
        return std::to_wstring(n) + L" " + (n == 1U ? one : many);
    };
    if (days == 0U) return unit(std::max(rest, 1U), L"hour", L"hours");
    if (rest == 0U) return unit(days, L"day", L"days");
    return unit(days, L"day", L"days") + L" " + unit(rest, L"hour", L"hours");
}

// The panel beside a hovered character explaining its rested pool, on the
// classic stone dialog: a title with the percentage, a large bar, what it pays,
// when it is full, and any boost the account has. `back` takes the panel and
// is drawn first (filtered), `front` the bar and text.
void BuildTooltip(const Frame& frame, const D3DVIEWPORT9& viewport, const D3DVIEWPORT9& screen,
    const RestedPool& pool, float row_top, float anchor_x, DrawList& back, DrawList& front)
{
    const float scale_y = static_cast<float>(viewport.Height) / static_cast<float>(frame.ui_height);
    const float scale_x = static_cast<float>(viewport.Width) / static_cast<float>(frame.ui_width);
    const auto py = [&](float ui) { return std::round(static_cast<float>(viewport.Y) + ui * scale_y); };
    const int title_size = static_cast<int>(std::round(kTooltipTitleSize * scale_y));
    const int body_size = static_cast<int>(std::round(kTooltipBodySize * scale_y));
    const float padding = std::round(kTooltipPadding * scale_x);
    const float width = std::round(kTooltipWidth * scale_x);
    const int inner = static_cast<int>(width - 2.0f * padding);
    const float line_gap = std::round(kTooltipLineGap * scale_y);
    const float edge = std::max(1.0f, std::round(scale_y * 0.6f));

    const unsigned whole = (pool.full + 5U) / 10U;
    std::vector<std::pair<character_select_text::Rendered, D3DCOLOR>> body;
    const auto add = [&](const std::wstring& value, D3DCOLOR colour) {
        const auto rendered = character_select_text::Render(frame.device, value,
            character_select_text::Face::Body, body_size, inner, true);
        if (rendered.texture != nullptr) body.emplace_back(rendered, colour);
    };
    const std::wstring bonus = std::to_wstring(pool.bonus_percent) + L"%";
    if (pool.full == 0U)
        add(L"No rested bonus yet. Rest builds up while this character is logged out.", kTooltipBody);
    else
        add(L"Earns " + bonus + L" extra experience, realm points and bounty points until it runs out.",
            kTooltipBody);
    add(pool.hours_to_full == 0U ? std::wstring(L"Full. Play this character to use it.")
                                 : L"Full in " + FillTime(pool.hours_to_full) + L" while logged out.",
        kTooltipBody);
    if ((pool.flags & kRestedLargerPool) != 0U) add(L"Realm standing: a larger pool.", kTooltipNote);
    if ((pool.flags & kRestedFasterFill) != 0U) add(L"Home turf: fills faster where this character rests.", kTooltipNote);
    if ((pool.flags & kRestedRecruitBoost) != 0U)
        add(L"Recruit a Friend: a bigger bonus and a faster refill.", kTooltipNote);

    const auto title = character_select_text::Render(frame.device, L"Rested Experience",
        character_select_text::Face::Name, title_size, inner);
    const auto percent = character_select_text::Render(frame.device, std::to_wstring(whole) + L"%",
        character_select_text::Face::Name, title_size, inner);
    if (title.texture == nullptr || percent.texture == nullptr) return;
    const float bar_height = std::max(4.0f, std::round(kTooltipBarHeight * scale_y));
    float height = padding + static_cast<float>(title.height) + line_gap + bar_height + 2.0f * edge +
        2.0f * line_gap;
    for (const auto& [rendered, colour] : body) height += static_cast<float>(rendered.height) + line_gap * 0.5f;
    height += padding;

    // Beside the row, kept inside the screen.
    float left = std::round(anchor_x + kTooltipGap * scale_x);
    float top = py(row_top) - std::round(4.0f * scale_y);
    const float screen_right = static_cast<float>(screen.X + screen.Width);
    const float screen_bottom = static_cast<float>(screen.Y + screen.Height);
    left = std::min(left, screen_right - width - padding);
    top = std::clamp(top, static_cast<float>(screen.Y) + padding, screen_bottom - height - padding);
    const float right = left + width;
    const float bottom = top + height;

    // A soft shadow; the frame: a dark edge, a bevelled bronze band (lit on its
    // top and left, shaded on its bottom and right), a dark inner line; the
    // stone inside, shaded for reading; a stud at each corner.
    // The frame's unit: a little over a UI pixel, so it holds at any size.
    const float unit = std::max(2.0f, std::round(scale_y * 1.1f));
    const auto box = [&](std::vector<Vertex>& into, float inset, D3DCOLOR colour) {
        AppendQuad(into, left + inset - 0.5f, top + inset - 0.5f, right - inset - 0.5f, bottom - inset - 0.5f, colour);
    };
    AppendQuad(back.plain, left + 2.0f * unit - 0.5f, top + 3.0f * unit - 0.5f, right + 5.0f * unit - 0.5f,
        bottom + 6.0f * unit - 0.5f, kTooltipShadow);
    box(back.plain, 0.0f, kTooltipEdge);
    box(back.plain, unit, kTooltipBronzeDark);
    AppendQuad(back.plain, left + unit - 0.5f, top + unit - 0.5f, right - 2.0f * unit - 0.5f, bottom - 2.0f * unit - 0.5f,
        kTooltipBronzeLight);
    box(back.plain, 2.0f * unit, kTooltipBronze);
    box(back.plain, 3.0f * unit, kTooltipEdge);
    const auto stone = character_select_art::Get(frame.device, character_select_art::Image::Background);
    if (stone.texture != nullptr)
    {
        const float su = static_cast<float>(stone.width) / static_cast<float>(stone.texture_width);
        const float sv = static_cast<float>(stone.height) / static_cast<float>(stone.texture_height);
        std::vector<Vertex> wall;
        AppendQuad(wall, left + 4.0f * unit - 0.5f, top + 4.0f * unit - 0.5f, right - 4.0f * unit - 0.5f,
            bottom - 4.0f * unit - 0.5f, kTooltipStone, kStoneU0 * su, kStoneV0 * sv, kStoneU1 * su, kStoneV1 * sv);
        back.textured.emplace_back(stone.texture, std::move(wall));
    }
    AppendVerticalGradient(front.plain, left + 4.0f * unit - 0.5f, top + 4.0f * unit - 0.5f,
        right - 4.0f * unit - 0.5f, bottom - 4.0f * unit - 0.5f, kTooltipShadeTop, kTooltipShadeBottom);
    const float stud = 5.0f * unit;
    for (const float sx : {left - unit, right - stud + unit})
        for (const float sy : {top - unit, bottom - stud + unit})
        {
            AppendQuad(front.plain, sx - 0.5f, sy - 0.5f, sx + stud - 0.5f, sy + stud - 0.5f, kTooltipEdge);
            AppendQuad(front.plain, sx + unit - 0.5f, sy + unit - 0.5f, sx + stud - unit - 0.5f,
                sy + stud - unit - 0.5f, kTooltipBronzeLight);
            AppendQuad(front.plain, sx + 2.0f * unit - 0.5f, sy + 2.0f * unit - 0.5f, sx + stud - unit - 0.5f,
                sy + stud - unit - 0.5f, kTooltipBronzeDark);
        }

    const auto place = [&](const character_select_text::Rendered& rendered, float x, float y, D3DCOLOR colour) {
        std::vector<Vertex> vertices;
        AppendQuad(vertices, x + edge - 0.5f, y + edge - 0.5f, x + rendered.width + edge - 0.5f,
            y + rendered.height + edge - 0.5f, kTooltipTextShadow);
        AppendQuad(vertices, x - 0.5f, y - 0.5f, x + rendered.width - 0.5f, y + rendered.height - 0.5f, colour);
        front.textured.emplace_back(rendered.texture, std::move(vertices));
    };
    float y = top + padding;
    place(title, left + padding, y, kTooltipTitle);
    place(percent, right - padding - static_cast<float>(percent.width), y, kTooltipPercent);
    y += static_cast<float>(title.height) + line_gap;

    AppendGauge(front.plain, left + padding, y, right - padding, y + bar_height,
        static_cast<float>(pool.full) / kRestedFull, edge, kTooltipBarSegments);
    y += bar_height + edge + line_gap;
    // A bronze rule between the figures and the words.
    AppendQuad(front.plain, left + padding - 0.5f, y - 0.5f, right - padding - 0.5f, y + edge - 0.5f, kTooltipRule);
    y += edge + line_gap;

    for (const auto& [rendered, colour] : body)
    {
        place(rendered, left + padding, y, colour);
        y += static_cast<float>(rendered.height) + line_gap * 0.5f;
    }
}

// `viewport` shows the UI space (1024 x 768); `screen` is the whole window,
// which a wide window's list and corner words reach into.
void BuildOverlay(const Frame& frame, const D3DVIEWPORT9& viewport, const D3DVIEWPORT9& screen,
    DrawList& text_list, DrawList& art_list, DrawList& tooltip_back, DrawList& tooltip_front)
{
    const UiArea area = CurrentArea();
    const float side = StageSide(area, frame.ui_width);
    const float list_left = ListLeft(side);
    const float scale_x = static_cast<float>(viewport.Width) / static_cast<float>(frame.ui_width);
    const float scale_y = static_cast<float>(viewport.Height) / static_cast<float>(frame.ui_height);
    const float origin_x = static_cast<float>(viewport.X);
    const float origin_y = static_cast<float>(viewport.Y);
    // Whole pixels, so text is sampled one to one and bars are crisp.
    const auto pixel_x = [&](float ui) { return std::round(origin_x + ui * scale_x); };
    const auto pixel_y = [&](float ui) { return std::round(origin_y + ui * scale_y); };
    const float shadow = std::max(1.0f, std::round(scale_y * 0.6f));
    int selected = -1;
    ReadGame(frame.screen + kScreenSelectedOffset, &selected);

    const auto text = [&](const std::wstring& value, float left, float top, D3DCOLOR colour,
                          character_select_text::Face face = character_select_text::Face::Name,
                          float size = kTextSize) {
        const int max_width = static_cast<int>(pixel_x(list_left + kTextWidth) - left);
        const auto rendered = character_select_text::Render(
            frame.device, value, face, static_cast<int>(std::round(size * scale_y)), max_width);
        if (rendered.texture == nullptr) return 0.0f;
        std::vector<Vertex> vertices;
        const float right = left + static_cast<float>(rendered.width);
        const float bottom = top + static_cast<float>(rendered.height);
        // A drop shadow as on the classic list: a soft wide one and a close one.
        AppendQuad(vertices, left + 2.0f * shadow - 0.5f, top + 2.0f * shadow - 0.5f,
            right + 2.0f * shadow - 0.5f, bottom + 2.0f * shadow - 0.5f, kSoftShadowColour);
        AppendQuad(vertices, left + shadow - 0.5f, top + shadow - 0.5f, right + shadow - 0.5f,
            bottom + shadow - 0.5f, kShadowColour);
        AppendQuad(vertices, left - 0.5f, top - 0.5f, right - 0.5f, bottom - 0.5f, colour);
        text_list.textured.emplace_back(rendered.texture, std::move(vertices));
        return right;
    };

    int cursor_x{};
    int cursor_y{};
    ReadGame(kUiCursorXVa, &cursor_x);
    ReadGame(kUiCursorYVa, &cursor_y);
    {
        std::scoped_lock lock(g_mutex);
        const int slots = UsableSlots(frame);
        for (int slot = 0; slot < slots; ++slot)
        {
            const std::uintptr_t slot_address = frame.screen + kScreenSlotsOffset + slot * kScreenSlotStride;
            const std::string name = ReadText(slot_address);
            const float row = kListTop + kRowPitch * static_cast<float>(slot);
            // The text starts after the rested moon's column.
            const float text_ui_left = list_left + kMoonColumn;
            const float left = pixel_x(text_ui_left);
            const bool hover = cursor_x >= list_left && cursor_x < list_left + kRowWidth && cursor_y >= row &&
                cursor_y < row + kRowHeight;
            const D3DCOLOR colour = slot == selected ? kSelectedColour : hover ? kHoverColour : kTextColour;
            if (name.empty())
            {
                text(L"Create New Character", left, pixel_y(row), colour);
                continue;
            }
            int level{};
            ReadGame(slot_address + kSlotLevelOffset, &level);
            std::wstring first = Widen(name);
            const std::string class_name = ReadText(slot_address + kSlotClassOffset);
            if (!class_name.empty()) first += L" the " + Widen(class_name);
            first += L" (level " + std::to_wstring(level) + L")";
            text(first, left, pixel_y(row), colour);
            const std::string location = ReadText(slot_address + kSlotLocationOffset);
            if (!location.empty())
                text(L"in " + Widen(location), pixel_x(text_ui_left + kSecondLineIndent),
                    pixel_y(row + kSecondLineTop), colour, character_select_text::Face::Caption, kCaptionSize);

            const auto rested = g_rested.find(name);
            if (rested == g_rested.end()) continue;
            // The tooltip only for the cursor over the moon itself (a little
            // margin round it), beside the moon.
            const bool over_moon = cursor_x >= list_left - 2.0f && cursor_x < list_left + kMoonSize + 2.0f &&
                cursor_y >= row + kMoonTop - 2.0f && cursor_y < row + kMoonTop + kMoonSize + 2.0f;
            if (over_moon)
                BuildTooltip(frame, viewport, screen, rested->second, row, pixel_x(list_left + kMoonSize),
                    tooltip_back, tooltip_front);
            // The rested moon left of the name: new (none yet), half (filling),
            // full (glowing).
            const auto moons = character_select_art::Get(frame.device, character_select_art::Image::Moons);
            if (moons.texture != nullptr)
            {
                const unsigned full = rested->second.full;
                const int phase = full == 0U ? 0 : full >= kRestedFull ? 2 : 1;
                const float cell = static_cast<float>(moons.height);
                const float tw = static_cast<float>(moons.texture_width);
                const float th = static_cast<float>(moons.texture_height);
                const float size = std::round(kMoonSize * scale_y);
                const float mx = pixel_x(list_left);
                const float my = std::round(pixel_y(row + kMoonTop));
                std::vector<Vertex> moon;
                AppendQuad(moon, mx - 0.5f, my - 0.5f, mx + size - 0.5f, my + size - 0.5f, 0xFFFFFFFFU,
                    cell * static_cast<float>(phase) / tw, 0.0f, cell * static_cast<float>(phase + 1) / tw, cell / th);
                art_list.textured.emplace_back(moons.texture, std::move(moon));
            }
        }
    }

    // "Page 1  Page 2" above the list: the page shown in red, as the selected
    // character, the other gold under the cursor.
    {
        int page{};
        int count{};
        g_page_label_count = 0;
        if (CurrentPages(&page, &count))
        {
            float ui_x = list_left;
            for (int i = 0; i < std::min(count, static_cast<int>(g_page_labels.size())); ++i)
            {
                const auto label = character_select_text::Render(frame.device, L"Page " + std::to_wstring(i + 1),
                    character_select_text::Face::Name, static_cast<int>(std::round(kPagesTextSize * scale_y)),
                    static_cast<int>(std::round(200.0f * scale_x)));
                if (label.texture == nullptr) break;
                const float ui_width = static_cast<float>(label.width) / scale_x;
                g_page_labels[i] = {ui_x, ui_x + ui_width};
                ++g_page_label_count;
                const bool over = cursor_x >= ui_x && cursor_x < ui_x + ui_width && cursor_y >= kPagesTop &&
                    cursor_y < kPagesTop + kPagesTextSize * 1.6f;
                const D3DCOLOR colour = i + 1 == page ? kSelectedColour : over ? kHoverColour : kTextColour;
                const float left = pixel_x(ui_x);
                const float top = pixel_y(kPagesTop);
                const float right = left + static_cast<float>(label.width);
                const float bottom = top + static_cast<float>(label.height);
                std::vector<Vertex> vertices;
                AppendQuad(vertices, left + shadow - 0.5f, top + shadow - 0.5f, right + shadow - 0.5f,
                    bottom + shadow - 0.5f, kShadowColour);
                AppendQuad(vertices, left - 0.5f, top - 0.5f, right - 0.5f, bottom - 0.5f, colour);
                text_list.textured.emplace_back(label.texture, std::move(vertices));
                ui_x += ui_width + kPagesGap;
            }
        }
    }

    const bool pressed = (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;
    for (const ArtButton& button : kArtButtons)
    {
        const UiRect rect = ButtonRect(button, area, frame.ui_width, frame.ui_height);
        const float ui_left = rect.left;
        const float ui_top = rect.top;
        const float ui_right = rect.right;
        const float ui_bottom = rect.bottom;
        const bool over = cursor_x >= ui_left && cursor_x < ui_right && cursor_y >= ui_top && cursor_y < ui_bottom;
        const auto strip = character_select_art::Get(frame.device, button.image);
        if (strip.texture == nullptr) continue;
        const int state = !over ? 0 : pressed ? 3 : 1;
        const float u1 = static_cast<float>(button.width) / strip.texture_width;
        const float v0 = static_cast<float>(button.height * state) / strip.texture_height;
        const float v1 = static_cast<float>(button.height * (state + 1)) / strip.texture_height;
        std::vector<Vertex> vertices;
        AppendQuad(vertices, pixel_x(ui_left) - 0.5f, pixel_y(ui_top) - 0.5f, pixel_x(ui_right) - 0.5f,
            pixel_y(ui_bottom) - 0.5f, 0xFFFFFFFFU, 0.0f, v0, u1, v1);
        art_list.textured.emplace_back(strip.texture, std::move(vertices));
    }

    // "Choose Realm", in the painted words' states.
    const UiRect realm = RealmRect(area, frame.ui_width, frame.ui_height);
    const auto realm_strip = character_select_art::Get(frame.device, character_select_art::Image::Realm);
    if (realm_strip.texture != nullptr)
    {
        const bool over =
            cursor_x >= realm.left && cursor_x < realm.right && cursor_y >= realm.top && cursor_y < realm.bottom;
        const int state = !over ? 0 : pressed ? 3 : 1;
        const float u1 = static_cast<float>(kRealmArtWidth) / realm_strip.texture_width;
        const float v0 = static_cast<float>(kRealmArtHeight * state) / realm_strip.texture_height;
        const float v1 = static_cast<float>(kRealmArtHeight * (state + 1)) / realm_strip.texture_height;
        std::vector<Vertex> vertices;
        AppendQuad(vertices, pixel_x(realm.left) - 0.5f, pixel_y(realm.top) - 0.5f, pixel_x(realm.right) - 0.5f,
            pixel_y(realm.bottom) - 0.5f, 0xFFFFFFFFU, 0.0f, v0, u1, v1);
        art_list.textured.emplace_back(realm_strip.texture, std::move(vertices));
    }
}

// The list window still draws, so the game keeps its controls live for the
// mouse, but with colour writes off: none of its own art reaches the screen.
std::optional<DWORD> g_colour_writes;

void __cdecl BeforeListDraw()
{
    const auto frame = CurrentFrame();
    if (!frame) return;
    PlaceControls(*frame);
    DWORD colour_writes{};
    if (FAILED(frame->device->GetRenderState(D3DRS_COLORWRITEENABLE, &colour_writes))) return;
    g_colour_writes = colour_writes;
    frame->device->SetRenderState(D3DRS_COLORWRITEENABLE, 0);
}

void __cdecl DrawClassicUi()
{
    const auto frame = CurrentFrame();
    if (frame && g_colour_writes) frame->device->SetRenderState(D3DRS_COLORWRITEENABLE, *g_colour_writes);
    g_colour_writes.reset();
    D3DVIEWPORT9 viewport{};
    if (!frame || FAILED(frame->device->GetViewport(&viewport))) return;
    // Laid out against the UI space, drawn over the whole window.
    const D3DVIEWPORT9 screen = g_full_viewport ? *g_full_viewport : viewport;
    DrawList text_list;
    DrawList art_list;
    DrawList tooltip_back;
    DrawList tooltip_front;
    BuildOverlay(*frame, viewport, screen, text_list, art_list, tooltip_back, tooltip_front);
    const bool widened = g_full_viewport && SUCCEEDED(frame->device->SetViewport(&screen));
    if (!art_list.textured.empty()) Draw(frame->device, art_list, D3DTEXF_LINEAR);
    // Text is drawn at the window's own pixels, so it is sampled one to one.
    if (!text_list.plain.empty() || !text_list.textured.empty()) Draw(frame->device, text_list, D3DTEXF_POINT);
    if (!tooltip_back.plain.empty() || !tooltip_back.textured.empty())
        Draw(frame->device, tooltip_back, D3DTEXF_LINEAR);
    if (!tooltip_front.plain.empty() || !tooltip_front.textured.empty())
        Draw(frame->device, tooltip_front, D3DTEXF_POINT);
    if (widened) frame->device->SetViewport(&viewport);
}

void __cdecl BeginUiPass()
{
    const auto frame = CurrentFrame();
    D3DVIEWPORT9 viewport{};
    if (!frame || FAILED(frame->device->GetViewport(&viewport)) || viewport.Width == 0U ||
        viewport.Height == 0U)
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

void __cdecl EndUiPass()
{
    if (!g_full_viewport) return;
    const auto frame = CurrentFrame();
    if (frame) frame->device->SetViewport(&*g_full_viewport);
    g_full_viewport.reset();
}

// Replaces `call 0x65c380`, which takes one argument and clears it (ret 4):
// starts the frame, then puts the classic background behind the 3D scene.
__declspec(naked) void FrameBeginStub()
{
    __asm
    {
        push dword ptr [esp + 4]
        call dword ptr [g_frame_begin]
        pushfd
        pushad
        call AfterFrameBegin
        popad
        popfd
        ret 4
    }
}

// Replaces `call 0x575ff7`, which takes no arguments and returns nothing the
// caller reads; every register is kept anyway.
__declspec(naked) void UiPassBeginStub()
{
    __asm
    {
        call dword ptr [g_ui_pass_begin]
        pushfd
        pushad
        call BeginUiPass
        popad
        popfd
        ret
    }
}

// Replaces `call 0x5760b3`, which takes no arguments and returns nothing the
// caller reads; every register is kept anyway.
__declspec(naked) void UiPassEndStub()
{
    __asm
    {
        call dword ptr [g_ui_pass_end]
        pushfd
        pushad
        call EndUiPass
        popad
        popfd
        ret
    }
}

// Replaces `call [eax + 0x60]; xor ebx, ebx`, the list window's draw: it runs
// unseen, then the classic screen is drawn. Everything after it, open dialogs
// included, draws on top.
__declspec(naked) void ListDrawStub()
{
    __asm
    {
        pushfd
        pushad
        call BeforeListDraw
        popad
        popfd
        call dword ptr [eax + 0x60]
        pushfd
        pushad
        call DrawClassicUi
        popad
        popfd
        xor ebx, ebx
        ret
    }
}

// Realm select: the classic knot shield in the fitted 4:3 rectangle, its sky
// stretched out to a wide window's edges; the game's controls moved under it.
std::uintptr_t g_frame_end = kFrameEndVa;

// Where share `x` of the realm art (outside 0-1 on a wide window) samples it.
float SkyU(float x, float side)
{
    if (side <= 0.0f) return std::clamp(x, 0.0f, 1.0f);
    if (x < kRealmSkyZone)
    {
        const float d = std::clamp((kRealmSkyZone - x) / (kRealmSkyZone + side), 0.0f, 1.0f);
        return kRealmSkyZone - kRealmSkyZone * std::sqrt(d);
    }
    if (x > 1.0f - kRealmSkyZone)
    {
        const float d = std::clamp((x - 1.0f + kRealmSkyZone) / (kRealmSkyZone + side), 0.0f, 1.0f);
        return 1.0f - kRealmSkyZone + kRealmSkyZone * std::sqrt(d);
    }
    return x;
}

D3DCOLOR SkyShade(float x, float side)
{
    if (side <= 0.0f) return 0xFFFFFFFFU;
    const float beyond = std::clamp((std::abs(x - 0.5f) - 0.5f) / side, 0.0f, 1.0f);
    const auto level = static_cast<DWORD>(std::lround(255.0f * (1.0f - kEdgeDarkening * std::pow(beyond, 1.3f))));
    return 0xFF000000U | (level << 16U) | (level << 8U) | level;
}

// A realm panel or its label, in UI pixels (the art sits in the fitted 4:3
// rectangle unzoomed, so an art pixel is kArtScale UI pixels).
UiRect ArtRect(int x, int y, int width, int height)
{
    return {static_cast<float>(x) * kArtScale, static_cast<float>(y) * kArtScale,
        static_cast<float>(x + width) * kArtScale, static_cast<float>(y + height) * kArtScale};
}

void PlaceRealmControls(std::uintptr_t window, const UiArea& area, int ui_width, int ui_height)
{
    const float side = StageSide(area, ui_width);
    WriteGame(window + kWindowWidthOffset, ui_width + static_cast<int>(std::ceil(side)));
    const UiRect quit = ButtonRect(kArtButtons[2], area, ui_width, ui_height);
    std::uintptr_t head{};
    std::uintptr_t node{};
    if (!ReadGame(window + kWindowChildrenOffset, &head) || head == 0U || !ReadGame(head, &node)) return;
    const auto place = [](std::uintptr_t control, const UiRect& rect) {
        SetRect(control, static_cast<int>(std::lround(rect.left)), static_cast<int>(std::lround(rect.top)),
            static_cast<int>(std::lround(rect.right - rect.left)), static_cast<int>(std::lround(rect.bottom - rect.top)));
    };
    for (int guard = 0; node != head && node != 0U && guard < 64; ++guard)
    {
        std::uintptr_t control{};
        int id{};
        if (ReadGame(node + 0xcU, &control) && control != 0U && ReadGame(control + kControlIdOffset, &id))
        {
            bool placed = false;
            for (const RealmPanel& panel : kRealmPanels)
            {
                if (id == panel.button_id)
                    place(control, ArtRect(panel.x, panel.y, panel.width, panel.height)), placed = true;
                else if (id == panel.name_id)
                    place(control, ArtRect(panel.label_x, panel.label_y, panel.label_width, panel.label_height)),
                        placed = true;
            }
            if (id == kRealmQuitIcon || id == kRealmQuitLabel) place(control, quit), placed = true;
            // The realm columns (0x3f6-0x3f8, which also choose), the
            // descriptions and the second name lines have no place here.
            if (!placed && id >= 0x3f3 && id <= 0x3fe) SetRect(control, kOffScreen, kOffScreen, 1, 1);
        }
        if (!ReadGame(node, &node)) break;
    }
}

void __cdecl DrawRealmScreen(std::uintptr_t camera)
{
    std::uintptr_t screen{};
    std::uintptr_t window{};
    std::uintptr_t renderer{};
    IDirect3DDevice9* device{};
    int ui_width{};
    int ui_height{};
    if (!ReadGame(kRealmScreenVa, &screen) || screen == 0U || !ReadGame(screen, &window) || window == 0U ||
        !ReadGame(camera + kCameraRendererOffset, &renderer) || renderer == 0U ||
        !ReadGame(renderer + kRendererDeviceOffset, &device) || device == nullptr ||
        !ReadGame(kUiWidthVa, &ui_width) || !ReadGame(kUiHeightVa, &ui_height) || ui_width <= 0 || ui_height <= 0)
        return;
    // The whole back buffer, whatever viewport the scene left.
    IDirect3DSurface9* target{};
    D3DSURFACE_DESC desc{};
    if (FAILED(device->GetRenderTarget(0, &target)) || target == nullptr) return;
    const HRESULT described = target->GetDesc(&desc);
    target->Release();
    if (FAILED(described) || desc.Width == 0U || desc.Height == 0U) return;
    D3DVIEWPORT9 previous{};
    device->GetViewport(&previous);
    D3DVIEWPORT9 screen_viewport{0, 0, desc.Width, desc.Height, 0.0f, 1.0f};
    device->SetViewport(&screen_viewport);

    const UiArea area = FitArea(screen_viewport, ui_width, ui_height);
    {
        std::scoped_lock lock(g_mutex);
        g_area = area;
        g_fitted = true;
    }
    PlaceRealmControls(window, area, ui_width, ui_height);

    const float width = static_cast<float>(desc.Width);
    const float height = static_cast<float>(desc.Height);
    const float left = std::round(width * area.left);
    const float top = std::round(height * area.top);
    const float art_width = std::round(width * area.width);
    const float art_height = std::round(height * area.height);
    const float side = left > 0.0f ? left / art_width : 0.0f;
    const auto px = [&](float ui) { return left + ui / static_cast<float>(ui_width) * art_width; };
    const auto py = [&](float ui) { return top + ui / static_cast<float>(ui_height) * art_height; };

    DrawList list;
    AppendQuad(list.plain, -0.5f, -0.5f, width - 0.5f, height - 0.5f, 0xFF02030AU);
    const auto art = character_select_art::Get(device, character_select_art::Image::RealmScreen);
    if (art.texture != nullptr)
    {
        const float u_full = static_cast<float>(art.width) / static_cast<float>(art.texture_width);
        const float v1 = static_cast<float>(art.height) / static_cast<float>(art.texture_height);
        std::vector<float> edges;
        if (side > 0.0f)
        {
            const float zone_left = left + art_width * kRealmSkyZone;
            const float zone_right = left + art_width * (1.0f - kRealmSkyZone);
            for (int i = 0; i <= kRealmSkyColumns; ++i)
                edges.push_back(zone_left * static_cast<float>(i) / kRealmSkyColumns);
            for (int i = 0; i <= kRealmSkyColumns; ++i)
                edges.push_back(zone_right + (width - zone_right) * static_cast<float>(i) / kRealmSkyColumns);
        }
        else
        {
            edges = {left, left + art_width};
        }
        std::vector<Vertex> quads;
        for (std::size_t i = 0; i + 1 < edges.size(); ++i)
        {
            const float a = edges[i];
            const float b = edges[i + 1];
            if (b <= a) continue;
            const float sa = (a - left) / art_width;
            const float sb = (b - left) / art_width;
            const D3DCOLOR ca = SkyShade(sa, side);
            const D3DCOLOR cb = SkyShade(sb, side);
            const float ua = SkyU(sa, side) * u_full;
            const float ub = SkyU(sb, side) * u_full;
            const Vertex tl{a - 0.5f, top - 0.5f, 0.0f, 1.0f, ca, ua, 0.0f};
            const Vertex tr{b - 0.5f, top - 0.5f, 0.0f, 1.0f, cb, ub, 0.0f};
            const Vertex bl{a - 0.5f, top + art_height - 0.5f, 0.0f, 1.0f, ca, ua, v1};
            const Vertex br{b - 0.5f, top + art_height - 0.5f, 0.0f, 1.0f, cb, ub, v1};
            quads.insert(quads.end(), {tl, tr, bl, bl, tr, br});
        }
        list.textured.emplace_back(art.texture, std::move(quads));
    }

    // The emblem under the cursor lit, pressed while held; QUIT as on
    // character select.
    int cursor_x{};
    int cursor_y{};
    ReadGame(kUiCursorXVa, &cursor_x);
    ReadGame(kUiCursorYVa, &cursor_y);
    const bool pressed = (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;
    const auto inside = [&](const UiRect& r) {
        return cursor_x >= r.left && cursor_x < r.right && cursor_y >= r.top && cursor_y < r.bottom;
    };
    const auto emblems = character_select_art::Get(device, character_select_art::Image::RealmEmblems);
    if (emblems.texture != nullptr)
    {
        for (const RealmPanel& panel : kRealmPanels)
        {
            const UiRect rect = ArtRect(panel.x, panel.y, panel.width, panel.height);
            if (!inside(rect) && !inside(ArtRect(panel.label_x, panel.label_y, panel.label_width, panel.label_height)))
                continue;
            const int state = pressed ? 3 : 1;
            const float tw = static_cast<float>(emblems.texture_width) / kRealmEmblemScale;
            const float th = static_cast<float>(emblems.texture_height) / kRealmEmblemScale;
            std::vector<Vertex> quad;
            AppendQuad(quad, std::round(px(rect.left)) - 0.5f, std::round(py(rect.top)) - 0.5f,
                std::round(px(rect.right)) - 0.5f, std::round(py(rect.bottom)) - 0.5f, 0xFFFFFFFFU,
                static_cast<float>(panel.width * state) / tw, static_cast<float>(panel.strip_top) / th,
                static_cast<float>(panel.width * (state + 1)) / tw,
                static_cast<float>(panel.strip_top + panel.height) / th);
            list.textured.emplace_back(emblems.texture, std::move(quad));
        }
    }
    const auto quit_strip = character_select_art::Get(device, character_select_art::Image::Quit);
    if (quit_strip.texture != nullptr)
    {
        const ArtButton& button = kArtButtons[2];
        const UiRect rect = ButtonRect(button, area, ui_width, ui_height);
        const int state = !inside(rect) ? 0 : pressed ? 3 : 1;
        std::vector<Vertex> quad;
        AppendQuad(quad, std::round(px(rect.left)) - 0.5f, std::round(py(rect.top)) - 0.5f,
            std::round(px(rect.right)) - 0.5f, std::round(py(rect.bottom)) - 0.5f, 0xFFFFFFFFU, 0.0f,
            static_cast<float>(button.height * state) / quit_strip.texture_height,
            static_cast<float>(button.width) / quit_strip.texture_width,
            static_cast<float>(button.height * (state + 1)) / quit_strip.texture_height);
        list.textured.emplace_back(quit_strip.texture, std::move(quad));
    }
    Draw(device, list, D3DTEXF_LINEAR);
    device->SetViewport(&previous);
}

// Replaces `call 0x65c3b0` (camera in ECX, no arguments) at the end of the
// realm select frame: the classic screen first, then the frame ends.
__declspec(naked) void RealmFrameEndStub()
{
    __asm
    {
        pushfd
        pushad
        push ecx
        call DrawRealmScreen
        add esp, 4
        popad
        popfd
        jmp dword ptr [g_frame_end]
    }
}

// While character select is drawn fitted, hands the game the point that lands
// on the same UI pixel in the stretched layout it believes it draws, so its
// hit-testing matches what is on screen.
BOOL WINAPI GameCursorPos(LPPOINT point)
{
    if (!g_get_cursor_pos(point)) return FALSE;
    std::uintptr_t screen{};
    std::uintptr_t handle{};
    UiArea area;
    {
        std::scoped_lock lock(g_mutex);
        std::uintptr_t realm{};
        const bool character = ReadGame(kScreenVa, &screen) && screen != 0U;
        const bool realm_open = ReadGame(kRealmScreenVa, &realm) && realm != 0U;
        if (!character && !realm_open) g_fitted = false;
        if (!g_fitted) return TRUE;
        area = g_area;
    }
    RECT client{};
    POINT mapped = *point;
    const HWND window = ReadGame(kGameWindowVa, &handle) ? reinterpret_cast<HWND>(handle) : nullptr;
    if (window == nullptr || !GetClientRect(window, &client) || client.right <= 0 ||
        client.bottom <= 0 || !ScreenToClient(window, &mapped))
        return TRUE;
    const float x = static_cast<float>(mapped.x) / static_cast<float>(client.right);
    const float y = static_cast<float>(mapped.y) / static_cast<float>(client.bottom);
    mapped.x = static_cast<LONG>(std::floor((x - area.left) / area.width * static_cast<float>(client.right)));
    mapped.y = static_cast<LONG>(std::floor((y - area.top) / area.height * static_cast<float>(client.bottom)));
    if (ClientToScreen(window, &mapped)) *point = mapped;
    return TRUE;
}

bool IsCallTo(std::uintptr_t site, std::uintptr_t target)
{
    std::uint8_t opcode{};
    std::int32_t relative{};
    return ReadGame(site, &opcode) && opcode == 0xe8U && ReadGame(site + 1U, &relative) &&
        site + 5U + static_cast<std::uintptr_t>(relative) == target;
}

bool HasBytes(std::uintptr_t site, const std::array<std::uint8_t, 5>& expected)
{
    std::array<std::uint8_t, 5> actual{};
    return ReadGame(site, &actual) && actual == expected;
}

// Replaces the five bytes at `site` with a call to `destination`.
bool PatchCall(std::uintptr_t site, const void* destination)
{
    DWORD previous{};
    if (!VirtualProtect(reinterpret_cast<void*>(site), 5, PAGE_EXECUTE_READWRITE, &previous))
        return false;
    const auto relative = static_cast<std::int32_t>(
        reinterpret_cast<std::uintptr_t>(destination) - (site + 5U));
    *reinterpret_cast<std::uint8_t*>(site) = 0xe8U;
    std::memcpy(reinterpret_cast<void*>(site + 1U), &relative, sizeof(relative));
    VirtualProtect(reinterpret_cast<void*>(site), 5, previous, &previous);
    FlushInstructionCache(GetCurrentProcess(), reinterpret_cast<void*>(site), 5);
    return true;
}

bool PatchImport(std::uintptr_t slot, const void* function, GetCursorPosFn* previous)
{
    DWORD protection{};
    if (!ReadGame(slot, previous) || *previous == nullptr ||
        !VirtualProtect(reinterpret_cast<void*>(slot), 4, PAGE_READWRITE, &protection))
        return false;
    *reinterpret_cast<const void**>(slot) = function;
    VirtualProtect(reinterpret_cast<void*>(slot), 4, protection, &protection);
    return true;
}
}  // namespace

bool Install(LogFunction log)
{
    g_log = log;
    if (!IsCallTo(kRecordReadCallVa, kRecordReadVa) || !IsCallTo(kFrameBeginCallVa, kFrameBeginVa) ||
        !IsCallTo(kUiPassBeginCallVa, kUiPassBeginVa) || !IsCallTo(kUiPassEndCallVa, kUiPassEndVa) ||
        !HasBytes(kListDrawVa, kListDrawBytes) || !IsCallTo(kRealmFrameEndCallVa, kFrameEndVa) ||
        !IsCallTo(kRequestRealmWriteCallVa, kPacketWriteByteVa))
    {
        log(L"Character select: unexpected game code; not installed.");
        return false;
    }
    if (!PatchImport(kGetCursorPosImportVa, reinterpret_cast<const void*>(&GameCursorPos), &g_get_cursor_pos) ||
        !PatchCall(kRecordReadCallVa, reinterpret_cast<const void*>(&RecordReadStub)) ||
        !PatchCall(kFrameBeginCallVa, reinterpret_cast<const void*>(&FrameBeginStub)) ||
        !PatchCall(kUiPassBeginCallVa, reinterpret_cast<const void*>(&UiPassBeginStub)) ||
        !PatchCall(kUiPassEndCallVa, reinterpret_cast<const void*>(&UiPassEndStub)) ||
        !PatchCall(kListDrawVa, reinterpret_cast<const void*>(&ListDrawStub)) ||
        !PatchCall(kRealmFrameEndCallVa, reinterpret_cast<const void*>(&RealmFrameEndStub)) ||
        !PatchCall(kRequestRealmWriteCallVa, reinterpret_cast<const void*>(&RequestRealmWriteStub)))
    {
        log(L"Character select: could not patch the game.");
        return false;
    }
    log(L"Character select: classic screen, realm select and rested bars installed.");
    return true;
}
}  // namespace btui::character_select
