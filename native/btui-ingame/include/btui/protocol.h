#pragma once

#include <atomic>
#include <cstddef>
#include <cstdint>
#include <type_traits>

namespace btui::protocol
{
constexpr std::uint32_t kMagic = 0x49555442; // "BTUI" in little-endian memory.
constexpr std::uint32_t kVersion = 3;
constexpr std::uint32_t kFrameSlotCount = 2;
constexpr std::uint32_t kInputQueueCapacity = 256;
constexpr std::uint32_t kRegistryMagic = 0x47525442; // "BTRG" in little-endian memory.
// Dynamic window creation uses the command slots already present in the v4
// registry layout. Keep the version stable unless the shared-memory ABI
// itself changes, otherwise an already-injected bridge rejects the registry.
constexpr std::uint32_t kRegistryVersion = 6;
constexpr std::uint32_t kMaxWindows = 64;
constexpr std::uint32_t kCommandSlotCount = 16;
constexpr std::size_t kWindowKeyBytes = 64;
constexpr std::size_t kSurfacePathBytes = 512;
constexpr std::size_t kWindowUrlBytes = 2048;
constexpr std::size_t kAccessTokenBytes = 4096;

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
};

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

enum class WindowCommandType : std::uint32_t { Create = 1 };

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
};

static_assert(std::is_standard_layout_v<InputEvent>);
static_assert(std::is_trivially_copyable_v<InputEvent>);
static_assert(std::is_standard_layout_v<SurfaceHeader>);
static_assert(sizeof(InputEvent) == 48, "Changing InputEvent breaks the shared ABI");
static_assert(sizeof(SurfaceHeader) == 12396, "Changing SurfaceHeader breaks the shared ABI");
static_assert(std::is_standard_layout_v<WindowRegistryEntry>);
static_assert(std::is_standard_layout_v<WindowCommand>);
static_assert(std::is_standard_layout_v<WindowRegistryHeader>);
static_assert(sizeof(WindowRegistryEntry) == 1104, "Changing WindowRegistryEntry breaks the shared ABI");
static_assert(sizeof(WindowCommand) == 3164, "Changing WindowCommand breaks the shared ABI");
static_assert(sizeof(WindowRegistryHeader) == 125436, "Changing WindowRegistryHeader breaks the shared ABI");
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

constexpr std::size_t MappingBytes(
    std::uint32_t capacity_width,
    std::uint32_t capacity_height)
{
    return PixelOffset() +
        static_cast<std::size_t>(capacity_width) * capacity_height * 4U * kFrameSlotCount;
}
} // namespace btui::protocol
