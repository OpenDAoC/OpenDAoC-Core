#pragma once

#include <atomic>
#include <cstddef>
#include <cstdint>
#include <type_traits>

namespace btui::protocol
{
constexpr std::uint32_t kMagic = 0x49555442; // "BTUI" in little-endian memory.
constexpr std::uint32_t kVersion = 4;
constexpr std::uint32_t kFrameSlotCount = 2;
constexpr std::uint32_t kNoFrameReader = 0xFFFFFFFFU;
// A reader briefly publishes this value while it selects the current frame.
// Publishers pause for that short hand-off so they cannot begin overwriting a
// slot just before the reader claims it.
constexpr std::uint32_t kFrameReaderAcquiring = kFrameSlotCount;
constexpr std::uint32_t kInputQueueCapacity = 256;
constexpr std::uint32_t kRegistryMagic = 0x47525442; // "BTRG" in little-endian memory.
// Dynamic window creation uses the command slots already present in the v4
// registry layout. Keep the version stable unless the shared-memory ABI
// itself changes, otherwise an already-injected bridge rejects the registry.
constexpr std::uint32_t kRegistryVersion = 7;
constexpr std::uint32_t kMaxWindows = 64;
constexpr std::uint32_t kCommandSlotCount = 16;
constexpr std::size_t kWindowKeyBytes = 64;
constexpr std::size_t kSurfacePathBytes = 512;
constexpr std::size_t kWindowUrlBytes = 2048;
constexpr std::size_t kAccessTokenBytes = 4096;
constexpr std::size_t kCharacterNameBytes = 64;

enum class PixelFormat : std::uint32_t
{
    PremultipliedBgra8 = 1,
};

enum class InputEventType : std::uint32_t
{
    None = 0,
    MouseMove,
    MouseLeave,
    MouseDown,
    MouseUp,
    MouseWheel,
    KeyDown,
    KeyUp,
    Character,
    Focus,
};

enum class MouseButton : std::uint32_t
{
    None = 0,
    Left,
    Middle,
    Right,
};

// The screen corner a window keeps still when its size or the game's resolution
// changes under it. `None` leaves the window wherever it was put, which is what
// every window did before anchoring existed.
enum class WindowAnchor : std::uint32_t
{
    None = 0,
    TopLeft = 1,
    TopRight = 2,
    BottomLeft = 3,
    BottomRight = 4,
    // Held on the screen's horizontal centre rather than against an edge. The
    // vertical position is the player's, kept the way a top anchor keeps it.
    CenterX = 5,
};

constexpr bool IsWindowAnchor(std::uint32_t value)
{
    return value <= static_cast<std::uint32_t>(WindowAnchor::CenterX);
}

constexpr bool AnchorsToRight(WindowAnchor anchor)
{
    return anchor == WindowAnchor::TopRight || anchor == WindowAnchor::BottomRight;
}

constexpr bool AnchorsToBottom(WindowAnchor anchor)
{
    return anchor == WindowAnchor::BottomLeft || anchor == WindowAnchor::BottomRight;
}

constexpr bool CentersHorizontally(WindowAnchor anchor)
{
    return anchor == WindowAnchor::CenterX;
}

enum InputModifier : std::uint32_t
{
    ModifierNone = 0,
    ModifierShift = 1U << 0U,
    ModifierControl = 1U << 1U,
    ModifierAlt = 1U << 2U,
    ModifierLeftButton = 1U << 3U,
    ModifierMiddleButton = 1U << 4U,
    ModifierRightButton = 1U << 5U,
    ModifierCapsLock = 1U << 6U,
    ModifierNumLock = 1U << 7U,
};

struct InputEvent
{
    InputEventType type{InputEventType::None};
    std::uint32_t modifiers{ModifierNone};
    // Mouse coordinates use the host input contract: physical frame pixels
    // for the native Windows host and logical/DIP view pixels for Linux/Wine.
    std::int32_t x{};
    std::int32_t y{};
    std::int32_t delta_x{};
    std::int32_t delta_y{};
    std::uint32_t key_code{};
    std::uint32_t scan_code{};
    std::uint32_t character{};
    MouseButton button{MouseButton::None};
    std::uint32_t click_count{};
    std::uint32_t focused{};
};

// All atomically accessed fields remain plain fixed-width integers so the file
// layout is stable across the native Linux CEF host and the x86 Win32 bridge.
// std::atomic_ref is used only while accessing a mapped instance.
struct SurfaceHeader
{
    std::uint32_t magic{};
    std::uint32_t version{};
    std::uint32_t header_bytes{};
    PixelFormat pixel_format{PixelFormat::PremultipliedBgra8};

    std::uint32_t capacity_width{};
    std::uint32_t capacity_height{};
    std::uint32_t capacity_stride{};
    std::uint32_t frame_slot_bytes{};

    std::int32_t surface_x{};
    std::int32_t surface_y{};
    std::uint32_t frame_width{};
    std::uint32_t frame_height{};
    std::uint32_t frame_stride{};
    std::uint32_t visible{};
    std::uint32_t keyboard_capture{};
    std::uint32_t published_slot{};
    std::uint32_t published_sequence{};

    std::uint32_t input_write_sequence{};
    std::uint32_t input_read_sequence{};
    std::uint32_t dropped_input_events{};
    std::uint32_t host_heartbeat{};

    std::uint32_t base_width{};
    std::uint32_t base_height{};
    std::uint32_t requested_view_width{};
    std::uint32_t requested_view_height{};
    std::uint32_t requested_view_sequence{};
    std::uint32_t window_drag_request_sequence{};

    InputEvent input_events[kInputQueueCapacity]{};

    // Appended after the input ring, deliberately.
    //
    // The CEF host and the in-game bridge reach a player through two different
    // release channels — the host in the downloaded CEF runtime package, the
    // bridge alongside the patched game client — so the two are routinely
    // different ages. A field inserted anywhere above would move the input ring
    // under whichever of them updated second, and the version check that
    // catches that rejects the surface outright: no BTUI at all until both
    // sides match. Added here, every existing offset stands, the older binary
    // simply never reads this counter, and the feature is what degrades instead
    // of the whole overlay.
    //
    // This fits inside the padding the pixel data was already aligned past, so
    // it is mapped and zeroed even on a surface an older host created. The
    // asserts below are what hold that true.
    //
    // Centring is the bridge's to work out, not the host's: only the bridge
    // knows the game's viewport, and it is what clamps and persists positions.
    // So the host asks rather than tells, the same way it asks for a drag.
    std::uint32_t window_center_x_request_sequence{};

    // The game's viewport, width in the high 16 bits and height in the low 16,
    // republished by the bridge into every surface it renders. Zero means no
    // bridge has said yet.
    //
    // Packed into one field because the padding between this header and the
    // pixel data is finite, and a field that overflowed it would move the frame
    // data for whichever of the host and the bridge was rebuilt first. Two
    // separate counters would have fit today and left nothing for the next one.
    //
    // Only the bridge sees the D3D9 viewport, but a tooltip has to know the
    // screen it may not run off the edge of, and tooltips are drawn in a CEF
    // window that has no other way to ask.
    std::uint32_t game_viewport_size{};

    // Which screen corner this window is anchored to, as a `WindowAnchor`.
    //
    // Desired state rather than a request counter: an anchor is a setting the
    // player leaves switched on, and the bridge has to act on it every time the
    // window's size changes rather than once when it was chosen. Zero — no
    // anchor — is also what an older host that never writes it leaves here, so
    // the feature is absent rather than wrong on a mismatched pair.
    //
    // Like centring, the arithmetic is the bridge's: only it knows the game's
    // viewport and the visible extent of what the window is actually drawing.
    std::uint32_t window_anchor{};

    // The bridge may read the published slot directly while uploading it to
    // D3D. The host must not reuse that slot until the reader clears it. This
    // lives in the padding before PixelOffset(), so the pixel ABI offset does
    // not move.
    std::uint32_t frame_reader_slot{kNoFrameReader};

    // Where a page asked its own window to be put, and how many times it has
    // asked — see PackWindowMove for the three values sharing this field.
    // Counted rather than flagged for the same reason centring is: a window put
    // back where it already is has to move again after the player has dragged
    // it somewhere else in between.
    //
    // One field is all the padding before the pixel data has left, and a second
    // would push the frame data into the next block and break every binary that
    // had not been rebuilt. That constraint pays for itself here: position and
    // counter change in a single store, so a reader cannot catch one of them
    // without the other. Coordinates are game pixels and never negative — the
    // bridge clamps the ask to the viewport and persists the result, exactly as
    // it does for a drag.
    //
    // This is how a window nothing can drag is moved at all: the floating
    // combat text is click-through, so the mouse never reaches it and its
    // position can only come from settings.
    std::uint32_t window_move_request{};
};

constexpr std::uint32_t PackViewportSize(std::uint32_t width, std::uint32_t height)
{
    return width > 0xFFFFU || height > 0xFFFFU ? 0U : (width << 16U) | height;
}

constexpr std::uint32_t ViewportWidth(std::uint32_t packed) { return packed >> 16U; }

constexpr std::uint32_t ViewportHeight(std::uint32_t packed) { return packed & 0xFFFFU; }

// A window move shares one field between three values: fourteen bits of x,
// fourteen of y, and a four-bit counter in what is left.
//
// Fourteen bits reach 16383, twice the 8192 pixels a surface may be, so no
// screen a window can sit on is out of reach. The counter is only ever compared
// against the last one the bridge served, so wrapping every sixteen asks costs
// nothing: the bridge reads this every frame, and sixteen asks between two
// frames is not something a player's hand can do.
constexpr std::uint32_t kWindowMoveCoordinateMask = 0x3FFFU;
constexpr std::uint32_t kWindowMoveSequenceMask = 0xFU;

// A coordinate off the top or left of the screen is one the bridge would clamp
// to the edge anyway, so it is folded to the edge here rather than wrapping
// into a neighbouring value's bits.
constexpr std::uint32_t ClampWindowCoordinate(std::int32_t value)
{
    if (value <= 0) return 0U;
    return static_cast<std::uint32_t>(value) >= kWindowMoveCoordinateMask
        ? kWindowMoveCoordinateMask
        : static_cast<std::uint32_t>(value);
}

constexpr std::uint32_t PackWindowMove(
    std::int32_t x,
    std::int32_t y,
    std::uint32_t sequence)
{
    return (ClampWindowCoordinate(x) << 18U) |
        (ClampWindowCoordinate(y) << 4U) |
        (sequence & kWindowMoveSequenceMask);
}

/** Zero until a page has asked, which is why a move is never served at zero. */
constexpr std::uint32_t WindowMoveSequence(std::uint32_t packed)
{
    return packed & kWindowMoveSequenceMask;
}

constexpr std::int32_t WindowMoveX(std::uint32_t packed)
{
    return static_cast<std::int32_t>((packed >> 18U) & kWindowMoveCoordinateMask);
}

constexpr std::int32_t WindowMoveY(std::uint32_t packed)
{
    return static_cast<std::int32_t>((packed >> 4U) & kWindowMoveCoordinateMask);
}

// Registry entries discover independent per-window surface mappings. `active`
// is published last: 0 is free, 1 is readable, and 2 is being initialized.
struct WindowRegistryEntry
{
    std::uint32_t active{};
    std::uint32_t window_id{};
    std::uint32_t z_order{};
    std::uint32_t generation{};
    char key[kWindowKeyBytes]{};
    // Win32/Wine path consumed by the in-game bridge.
    char surface_path[kSurfacePathBytes]{};
    // Native host/control path. Equal to surface_path on Windows.
    char native_surface_path[kSurfacePathBytes]{};
};

enum class WindowCommandType : std::uint32_t
{
    Create = 1,
    // Published by the in-process game bridge after a native /keyboard action
    // is pressed. The CEF host consumes this; the launcher never observes the
    // physical key or its modifiers.
    Toggle = 2,
    // Native DAoC chat hover. url holds the bracketed item name; an empty name hides it.
    NativeChatHover = 3,
    NativeChatValidate = 4,
    NativeChatResolved = 5,
    ChatLinkItem = 6,
    ChatLinkInsert = 7,
    ChatLinkOpen = 8,
};

struct WindowCommand
{
    std::uint32_t active{};
    std::uint32_t type{};
    std::uint32_t sequence{};
    std::uint32_t width{};
    std::uint32_t height{};
    std::int32_t x{};
    std::int32_t y{};
    char key[kWindowKeyBytes]{};
    char url[kWindowUrlBytes]{};
    char surface_path[kSurfacePathBytes]{};
    char native_surface_path[kSurfacePathBytes]{};
};

enum class ProfileIniOperation : std::uint32_t
{
    Save = 1,
    Reload = 2,
    SaveSpec = 3,
    ReloadSpec = 4,
    RestoreSpec = 5,
    // Flush the game's live keyboard bindings to user.dat (0x40f4b6).
    SaveKeyboard = 6,
    // Reload the keyboard bindings from user.dat into the game (0x40f1e5).
    LoadKeyboard = 7,
};

struct WindowRegistryHeader
{
    std::uint32_t magic{};
    std::uint32_t version{};
    std::uint32_t header_bytes{};
    std::uint32_t max_windows{};
    std::uint32_t next_window_id{};
    std::uint32_t next_z_order{};
    std::uint32_t focused_window_id{};
    std::uint32_t published_sequence{};
    std::uint32_t bridge_heartbeat{};
    // Game-wide controls use desired state rather than the command queue so
    // the CEF host and injected bridge never race as competing consumers.
    std::uint32_t nameplate_request_sequence{};
    std::uint32_t requested_nameplate_range{};
    std::uint32_t nameplate_applied_sequence{};
    std::uint32_t nameplate_status{};
    // Even values are stable. Writers make this odd while replacing the token
    // and publish the next even value after the bytes have been copied.
    std::uint32_t access_token_sequence{};
    std::uint32_t access_token_length{};
    char access_token[kAccessTokenBytes]{};
    WindowRegistryEntry windows[kMaxWindows]{};
    WindowCommand commands[kCommandSlotCount]{};
    // Appended in registry v7 so all earlier field offsets remain stable.
    // The launcher publishes one synchronous profile request at a time and
    // the injected bridge executes it from DAoC's subclassed window thread.
    std::uint32_t profile_ini_request_sequence{};
    std::uint32_t profile_ini_operation{};
    std::uint32_t profile_ini_applied_sequence{};
    std::uint32_t profile_ini_status{};
    char profile_ini_character[kCharacterNameBytes]{};
};

static_assert(std::is_standard_layout_v<InputEvent>);
static_assert(std::is_trivially_copyable_v<InputEvent>);
static_assert(std::is_standard_layout_v<SurfaceHeader>);
static_assert(sizeof(InputEvent) == 48, "Changing InputEvent breaks the shared ABI");
static_assert(sizeof(SurfaceHeader) == 12416, "Changing SurfaceHeader breaks the shared ABI");
// The input ring is the boundary an older binary reads up to. Move it and every
// field after it lands somewhere else for whichever side has not updated yet.
static_assert(offsetof(SurfaceHeader, input_events) == 108,
    "Fields may only be appended after the input ring, never inserted before it");
static_assert(std::is_standard_layout_v<WindowRegistryEntry>);
static_assert(std::is_standard_layout_v<WindowCommand>);
static_assert(std::is_standard_layout_v<WindowRegistryHeader>);
static_assert(sizeof(WindowRegistryEntry) == 1104, "Changing WindowRegistryEntry breaks the shared ABI");
static_assert(sizeof(WindowCommand) == 3164, "Changing WindowCommand breaks the shared ABI");
static_assert(sizeof(WindowRegistryHeader) == 125516, "Changing WindowRegistryHeader breaks the shared ABI");
static_assert(alignof(SurfaceHeader) >= alignof(std::uint32_t));
static_assert(std::atomic_ref<std::uint32_t>::is_always_lock_free);

constexpr std::size_t AlignUp(std::size_t value, std::size_t alignment)
{
    return (value + alignment - 1U) & ~(alignment - 1U);
}

constexpr std::size_t PixelOffset()
{
    return AlignUp(sizeof(SurfaceHeader), 64U);
}

// Both sides validate this value, and it is where the pixels start. It has to
// survive an append: a field that pushed the header into the next 64-byte block
// would move the frame data and be rejected as a dimension mismatch by whichever
// binary had not been rebuilt.
static_assert(PixelOffset() == 12416,
    "Appending to SurfaceHeader must not push the pixel data to a new offset");
// The header now ends exactly where the pixels begin: the padding an append
// could hide in is spent. Anything further needs a version bump and both sides
// released together, not another field appended here.
static_assert(sizeof(SurfaceHeader) == PixelOffset(),
    "SurfaceHeader is full; a further field must bump the protocol version");

constexpr std::size_t MappingBytes(
    std::uint32_t capacity_width,
    std::uint32_t capacity_height)
{
    return PixelOffset() +
        static_cast<std::size_t>(capacity_width) * capacity_height * 4U * kFrameSlotCount;
}
} // namespace btui::protocol
