#pragma once

#include "btui/protocol.h"

#include <cstdint>
#include <filesystem>
#include <span>
#include <string>
#include <vector>

namespace btui
{
struct SurfaceState
{
    std::int32_t x{};
    std::int32_t y{};
    std::uint32_t width{};
    std::uint32_t height{};
    std::uint32_t stride{};
    bool visible{};
    bool keyboard_capture{};
    std::uint32_t published_sequence{};
    std::uint32_t input_write_sequence{};
    std::uint32_t input_read_sequence{};
    std::uint32_t dropped_input_events{};
    std::uint32_t host_heartbeat{};
    std::uint32_t capacity_width{};
    std::uint32_t capacity_height{};
    std::uint32_t base_width{};
    std::uint32_t base_height{};
    std::uint32_t requested_view_width{};
    std::uint32_t requested_view_height{};
    std::uint32_t requested_view_sequence{};
    std::uint32_t window_drag_request_sequence{};
    std::uint32_t window_center_x_request_sequence{};
    std::uint32_t window_move_request_sequence{};
    std::int32_t requested_window_x{};
    std::int32_t requested_window_y{};
    protocol::WindowAnchor window_anchor{protocol::WindowAnchor::None};
    // Zero until a bridge has published the game's viewport into this surface.
    std::uint32_t viewport_width{};
    std::uint32_t viewport_height{};
};

struct FrameSnapshot
{
    std::uint32_t sequence{};
    std::uint32_t width{};
    std::uint32_t height{};
    std::uint32_t stride{};
    std::vector<std::uint8_t> pixels;
};

// A short-lived view of the latest published frame. The view is valid until
// ReleaseLatest is called. It avoids copying the complete frame into another
// vector before the in-game bridge uploads it to the D3D texture.
struct FrameView
{
    std::uint32_t sequence{};
    std::uint32_t width{};
    std::uint32_t height{};
    std::uint32_t stride{};
    const std::uint8_t* pixels{};
    std::uint32_t slot{protocol::kNoFrameReader};
};

class SharedSurface
{
public:
    SharedSurface() = default;
    ~SharedSurface();

    SharedSurface(const SharedSurface&) = delete;
    SharedSurface& operator=(const SharedSurface&) = delete;
    SharedSurface(SharedSurface&& other) noexcept;
    SharedSurface& operator=(SharedSurface&& other) noexcept;

    static SharedSurface Create(
        const std::filesystem::path& path,
        std::uint32_t capacity_width,
        std::uint32_t capacity_height,
        std::string* error = nullptr,
        std::uint32_t initial_width = 0,
        std::uint32_t initial_height = 0);

    static SharedSurface Open(
        const std::filesystem::path& path,
        std::string* error = nullptr);

    [[nodiscard]] bool IsOpen() const;
    [[nodiscard]] const std::filesystem::path& Path() const;

    bool Publish(
        std::span<const std::uint8_t> premultiplied_bgra,
        std::uint32_t width,
        std::uint32_t height,
        std::uint32_t stride);

    bool ReadLatest(FrameSnapshot& snapshot, std::uint32_t after_sequence = 0) const;
    bool AcquireLatest(FrameView& frame, std::uint32_t after_sequence = 0) const;
    void ReleaseLatest(FrameView& frame) const;

    void SetPosition(std::int32_t x, std::int32_t y);
    bool SetBaseSize(
        std::uint32_t width,
        std::uint32_t height,
        std::uint32_t view_width,
        std::uint32_t view_height);
    void SetVisible(bool visible);
    void SetKeyboardCapture(bool capture);
    bool RequestViewSize(std::uint32_t width, std::uint32_t height);
    bool RequestWindowDrag();
    bool RequestCenterX();
    bool RequestWindowPosition(std::int32_t x, std::int32_t y);
    bool SetWindowAnchor(protocol::WindowAnchor anchor);
    void SetGameViewportSize(std::uint32_t width, std::uint32_t height);
    void TickHeartbeat();
    [[nodiscard]] SurfaceState GetState() const;

    bool PushInput(const protocol::InputEvent& event);
    bool PopInput(protocol::InputEvent& event);

private:
    void Close();
    bool Validate(std::string* error) const;
    std::uint8_t* SlotPixels(std::uint32_t slot) const;

    std::filesystem::path path_;
    void* mapping_{};
    std::size_t mapping_bytes_{};

#ifdef _WIN32
    void* file_handle_{};
    void* mapping_handle_{};
#else
    int file_descriptor_{-1};
#endif
};
} // namespace btui
