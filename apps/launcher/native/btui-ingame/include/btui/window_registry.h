#pragma once

#include "btui/protocol.h"

#include <cstdint>
#include <filesystem>
#include <string>
#include <string_view>
#include <vector>

namespace btui
{
struct WindowDescriptor
{
    std::uint32_t window_id{};
    std::uint32_t z_order{};
    std::uint32_t generation{};
    std::string key;
    std::filesystem::path surface_path;
    std::filesystem::path native_surface_path;
};

struct AccessTokenState
{
    std::uint32_t generation{};
    std::string token;
};

struct NameplateRequestState
{
    std::uint32_t request_sequence{};
    std::uint32_t monster_range{};
    std::uint32_t applied_sequence{};
    std::uint32_t status{};
};

struct ProfileIniRequestState
{
    std::uint32_t request_sequence{};
    protocol::ProfileIniOperation operation{protocol::ProfileIniOperation::Save};
    std::uint32_t applied_sequence{};
    std::uint32_t status{};
    std::string character_name;
};

class SharedWindowRegistry
{
public:
    SharedWindowRegistry() = default;
    ~SharedWindowRegistry();

    SharedWindowRegistry(const SharedWindowRegistry&) = delete;
    SharedWindowRegistry& operator=(const SharedWindowRegistry&) = delete;
    SharedWindowRegistry(SharedWindowRegistry&& other) noexcept;
    SharedWindowRegistry& operator=(SharedWindowRegistry&& other) noexcept;

    static SharedWindowRegistry Create(
        const std::filesystem::path& path,
        std::string* error = nullptr);
    static SharedWindowRegistry Open(
        const std::filesystem::path& path,
        std::string* error = nullptr);

    [[nodiscard]] bool IsOpen() const;
    [[nodiscard]] const std::filesystem::path& Path() const;
    [[nodiscard]] std::vector<WindowDescriptor> ListWindows() const;
    [[nodiscard]] std::uint32_t FocusedWindowId() const;
    [[nodiscard]] AccessTokenState GetAccessToken() const;
    [[nodiscard]] std::uint32_t GetAccessTokenGeneration() const;
    [[nodiscard]] std::uint32_t BridgeHeartbeat() const;
    [[nodiscard]] NameplateRequestState GetNameplateRequest() const;
    [[nodiscard]] ProfileIniRequestState GetProfileIniRequest() const;
    void TickBridgeHeartbeat();
    // Returns the published request sequence, or zero when rejected.
    std::uint32_t RequestNameplateRange(std::uint32_t monster_range);
    bool CompleteNameplateRequest(std::uint32_t request_sequence, bool success);
    std::uint32_t RequestProfileIni(
        protocol::ProfileIniOperation operation, std::string_view character_name);
    bool CompleteProfileIniRequest(std::uint32_t request_sequence, bool success);
    void ResetHostState();

    // Returns zero when the registry is full or the key/path is invalid.
    std::uint32_t RegisterWindow(
        std::string_view key,
        const std::filesystem::path& surface_path,
        const std::filesystem::path& native_surface_path);
    bool UnregisterWindow(std::uint32_t window_id);
    bool RaiseWindow(std::uint32_t window_id);
    void SetFocusedWindow(std::uint32_t window_id);
    bool SetAccessToken(std::string_view token);
    bool PublishCreateWindow(
        std::string_view key,
        std::string_view url,
        std::uint32_t width,
        std::uint32_t height,
        std::int32_t x,
        std::int32_t y,
        const std::filesystem::path& surface_path,
        const std::filesystem::path& native_surface_path);
    bool PublishToggleWindow(std::string_view key);
    bool PublishNativeChatHover(std::string_view name, std::int32_t x, std::int32_t y,
        std::uint32_t width, std::uint32_t height,
        protocol::WindowCommandType type = protocol::WindowCommandType::NativeChatHover);
    bool ConsumeCommand(protocol::WindowCommand& command, bool chat_resolutions = false);

private:
    void Close();
    bool Validate(std::string* error) const;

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
