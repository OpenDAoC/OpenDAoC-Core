#include "btui/window_registry.h"

#include <algorithm>
#include <atomic>
#include <cstring>
#include <system_error>

#ifdef _WIN32
#include <windows.h>
#else
#include <fcntl.h>
#include <sys/mman.h>
#include <sys/stat.h>
#include <unistd.h>
#endif

namespace btui
{
namespace
{
using protocol::WindowRegistryEntry;
using protocol::WindowRegistryHeader;

std::uint32_t LoadAcquire(const std::uint32_t& value)
{
    return std::atomic_ref(const_cast<std::uint32_t&>(value)).load(std::memory_order_acquire);
}

void StoreRelease(std::uint32_t& value, std::uint32_t next)
{
    std::atomic_ref(value).store(next, std::memory_order_release);
}

std::uint32_t Increment(std::uint32_t& value)
{
    return std::atomic_ref(value).fetch_add(1U, std::memory_order_acq_rel) + 1U;
}

void SetError(std::string* error, const std::string& message)
{
    if (error != nullptr) *error = message;
}

std::string PathToUtf8(const std::filesystem::path& path)
{
    const std::u8string value = path.u8string();
    return {reinterpret_cast<const char*>(value.data()), value.size()};
}

std::filesystem::path PathFromUtf8(std::string_view text)
{
    std::u8string value(text.size(), u8'\0');
    std::memcpy(value.data(), text.data(), text.size());
    return std::filesystem::path(value);
}

std::string FixedString(const char* text, std::size_t capacity)
{
    const auto end = static_cast<const char*>(std::memchr(text, '\0', capacity));
    return std::string(text, end == nullptr ? text + capacity : end);
}

#ifdef _WIN32
std::string WindowsError(const char* operation)
{
    return std::string(operation) + " failed with Win32 error " +
        std::to_string(GetLastError());
}
#endif
} // namespace

SharedWindowRegistry::~SharedWindowRegistry()
{
    Close();
}

SharedWindowRegistry::SharedWindowRegistry(SharedWindowRegistry&& other) noexcept
{
    *this = std::move(other);
}

SharedWindowRegistry& SharedWindowRegistry::operator=(SharedWindowRegistry&& other) noexcept
{
    if (this == &other) return *this;
    Close();
    path_ = std::move(other.path_);
    mapping_ = other.mapping_;
    mapping_bytes_ = other.mapping_bytes_;
    other.mapping_ = nullptr;
    other.mapping_bytes_ = 0;
#ifdef _WIN32
    file_handle_ = other.file_handle_;
    mapping_handle_ = other.mapping_handle_;
    other.file_handle_ = nullptr;
    other.mapping_handle_ = nullptr;
#else
    file_descriptor_ = other.file_descriptor_;
    other.file_descriptor_ = -1;
#endif
    return *this;
}

SharedWindowRegistry SharedWindowRegistry::Create(
    const std::filesystem::path& path,
    std::string* error)
{
    SharedWindowRegistry registry;
    std::error_code directory_error;
    if (path.has_parent_path())
    {
        std::filesystem::create_directories(path.parent_path(), directory_error);
        if (directory_error)
        {
            SetError(error, "could not create registry directory: " + directory_error.message());
            return registry;
        }
    }
    constexpr std::size_t bytes = sizeof(WindowRegistryHeader);
#ifdef _WIN32
    const HANDLE file = CreateFileW(path.c_str(), GENERIC_READ | GENERIC_WRITE,
        FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, CREATE_ALWAYS,
        FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE)
    {
        SetError(error, WindowsError("CreateFileW"));
        return registry;
    }
    LARGE_INTEGER size{};
    size.QuadPart = static_cast<LONGLONG>(bytes);
    if (!SetFilePointerEx(file, size, nullptr, FILE_BEGIN) || !SetEndOfFile(file))
    {
        SetError(error, WindowsError("SetEndOfFile"));
        CloseHandle(file);
        return registry;
    }
    const HANDLE mapping = CreateFileMappingW(file, nullptr, PAGE_READWRITE, 0, 0, nullptr);
    if (mapping == nullptr)
    {
        SetError(error, WindowsError("CreateFileMappingW"));
        CloseHandle(file);
        return registry;
    }
    void* view = MapViewOfFile(mapping, FILE_MAP_ALL_ACCESS, 0, 0, bytes);
    if (view == nullptr)
    {
        SetError(error, WindowsError("MapViewOfFile"));
        CloseHandle(mapping);
        CloseHandle(file);
        return registry;
    }
    registry.file_handle_ = file;
    registry.mapping_handle_ = mapping;
#else
    const int descriptor = open(path.c_str(), O_CREAT | O_TRUNC | O_RDWR, 0600);
    if (descriptor < 0)
    {
        SetError(error, "open failed: " + std::error_code(errno, std::generic_category()).message());
        return registry;
    }
    if (ftruncate(descriptor, static_cast<off_t>(bytes)) != 0)
    {
        SetError(error, "ftruncate failed: " + std::error_code(errno, std::generic_category()).message());
        close(descriptor);
        return registry;
    }
    void* view = mmap(nullptr, bytes, PROT_READ | PROT_WRITE, MAP_SHARED, descriptor, 0);
    if (view == MAP_FAILED)
    {
        SetError(error, "mmap failed: " + std::error_code(errno, std::generic_category()).message());
        close(descriptor);
        return registry;
    }
    registry.file_descriptor_ = descriptor;
#endif
    registry.path_ = path;
    registry.mapping_ = view;
    registry.mapping_bytes_ = bytes;
    std::memset(view, 0, bytes);
    auto& header = *static_cast<WindowRegistryHeader*>(view);
    header.version = protocol::kRegistryVersion;
    header.header_bytes = sizeof(WindowRegistryHeader);
    header.max_windows = protocol::kMaxWindows;
    header.next_window_id = 0;
    header.next_z_order = 0;
    StoreRelease(header.magic, protocol::kRegistryMagic);
    return registry;
}

SharedWindowRegistry SharedWindowRegistry::Open(
    const std::filesystem::path& path,
    std::string* error)
{
    SharedWindowRegistry registry;
#ifdef _WIN32
    const HANDLE file = CreateFileW(path.c_str(), GENERIC_READ | GENERIC_WRITE,
        FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_EXISTING,
        FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE)
    {
        SetError(error, WindowsError("CreateFileW"));
        return registry;
    }
    LARGE_INTEGER size{};
    if (!GetFileSizeEx(file, &size) || size.QuadPart <= 0)
    {
        SetError(error, WindowsError("GetFileSizeEx"));
        CloseHandle(file);
        return registry;
    }
    const HANDLE mapping = CreateFileMappingW(file, nullptr, PAGE_READWRITE, 0, 0, nullptr);
    if (mapping == nullptr)
    {
        SetError(error, WindowsError("CreateFileMappingW"));
        CloseHandle(file);
        return registry;
    }
    void* view = MapViewOfFile(mapping, FILE_MAP_ALL_ACCESS, 0, 0, 0);
    if (view == nullptr)
    {
        SetError(error, WindowsError("MapViewOfFile"));
        CloseHandle(mapping);
        CloseHandle(file);
        return registry;
    }
    registry.file_handle_ = file;
    registry.mapping_handle_ = mapping;
    registry.mapping_bytes_ = static_cast<std::size_t>(size.QuadPart);
#else
    const int descriptor = open(path.c_str(), O_RDWR);
    if (descriptor < 0)
    {
        SetError(error, "open failed: " + std::error_code(errno, std::generic_category()).message());
        return registry;
    }
    struct stat status{};
    if (fstat(descriptor, &status) != 0 || status.st_size <= 0)
    {
        SetError(error, "fstat failed: " + std::error_code(errno, std::generic_category()).message());
        close(descriptor);
        return registry;
    }
    void* view = mmap(nullptr, status.st_size, PROT_READ | PROT_WRITE, MAP_SHARED, descriptor, 0);
    if (view == MAP_FAILED)
    {
        SetError(error, "mmap failed: " + std::error_code(errno, std::generic_category()).message());
        close(descriptor);
        return registry;
    }
    registry.file_descriptor_ = descriptor;
    registry.mapping_bytes_ = static_cast<std::size_t>(status.st_size);
#endif
    registry.path_ = path;
    registry.mapping_ = view;
    if (!registry.Validate(error)) registry.Close();
    return registry;
}

bool SharedWindowRegistry::IsOpen() const
{
    return mapping_ != nullptr;
}

const std::filesystem::path& SharedWindowRegistry::Path() const
{
    return path_;
}

std::vector<WindowDescriptor> SharedWindowRegistry::ListWindows() const
{
    std::vector<WindowDescriptor> result;
    if (!IsOpen()) return result;
    const auto& header = *static_cast<const WindowRegistryHeader*>(mapping_);
    for (const WindowRegistryEntry& entry : header.windows)
    {
        if (LoadAcquire(entry.active) != 1U) continue;
        WindowDescriptor descriptor;
        descriptor.window_id = entry.window_id;
        descriptor.z_order = LoadAcquire(entry.z_order);
        descriptor.generation = entry.generation;
        descriptor.key = FixedString(entry.key, protocol::kWindowKeyBytes);
        const std::string path = FixedString(entry.surface_path, protocol::kSurfacePathBytes);
        const std::string native_path = FixedString(
            entry.native_surface_path, protocol::kSurfacePathBytes);
        if (LoadAcquire(entry.active) == 1U &&
            entry.window_id == descriptor.window_id &&
            entry.generation == descriptor.generation &&
            descriptor.window_id != 0U && !descriptor.key.empty() && !path.empty())
        {
            descriptor.surface_path = PathFromUtf8(path);
            descriptor.native_surface_path = PathFromUtf8(
                native_path.empty() ? path : native_path);
            result.push_back(std::move(descriptor));
        }
    }
    std::sort(result.begin(), result.end(), [](const auto& left, const auto& right)
    {
        if (left.z_order != right.z_order) return left.z_order < right.z_order;
        return left.window_id < right.window_id;
    });
    return result;
}

std::uint32_t SharedWindowRegistry::BridgeHeartbeat() const
{
    if (!IsOpen()) return 0U;
    return LoadAcquire(
        static_cast<const WindowRegistryHeader*>(mapping_)->bridge_heartbeat);
}

NameplateRequestState SharedWindowRegistry::GetNameplateRequest() const
{
    if (!IsOpen()) return {};
    const auto& header = *static_cast<const WindowRegistryHeader*>(mapping_);
    return {
        LoadAcquire(header.nameplate_request_sequence),
        LoadAcquire(header.requested_nameplate_range),
        LoadAcquire(header.nameplate_applied_sequence),
        LoadAcquire(header.nameplate_status),
    };
}

ProfileIniRequestState SharedWindowRegistry::GetProfileIniRequest() const
{
    if (!IsOpen()) return {};
    const auto& header = *static_cast<const WindowRegistryHeader*>(mapping_);
    return {
        LoadAcquire(header.profile_ini_request_sequence),
        static_cast<protocol::ProfileIniOperation>(
            LoadAcquire(header.profile_ini_operation)),
        LoadAcquire(header.profile_ini_applied_sequence),
        LoadAcquire(header.profile_ini_status),
        std::string(header.profile_ini_character,
            strnlen(header.profile_ini_character,
                sizeof(header.profile_ini_character))),
    };
}

std::uint32_t SharedWindowRegistry::RequestNameplateRange(std::uint32_t monster_range)
{
    if (!IsOpen() || monster_range < 1200U || monster_range > 4000U) return 0U;
    auto& header = *static_cast<WindowRegistryHeader*>(mapping_);
    StoreRelease(header.requested_nameplate_range, monster_range);
    StoreRelease(header.nameplate_status, 0U);
    return Increment(header.nameplate_request_sequence);
}

bool SharedWindowRegistry::CompleteNameplateRequest(
    std::uint32_t request_sequence, bool success)
{
    if (!IsOpen() || request_sequence == 0U) return false;
    auto& header = *static_cast<WindowRegistryHeader*>(mapping_);
    StoreRelease(header.nameplate_status, success ? 1U : 2U);
    StoreRelease(header.nameplate_applied_sequence, request_sequence);
    return true;
}

std::uint32_t SharedWindowRegistry::RequestProfileIni(
    protocol::ProfileIniOperation operation, std::string_view character_name)
{
    if (!IsOpen() || character_name.empty() ||
        character_name.size() >= protocol::kCharacterNameBytes ||
        (operation != protocol::ProfileIniOperation::Save &&
            operation != protocol::ProfileIniOperation::Reload &&
            operation != protocol::ProfileIniOperation::SaveSpec &&
            operation != protocol::ProfileIniOperation::ReloadSpec &&
            operation != protocol::ProfileIniOperation::RestoreSpec &&
            operation != protocol::ProfileIniOperation::SaveKeyboard &&
            operation != protocol::ProfileIniOperation::LoadKeyboard))
        return 0U;
    auto& header = *static_cast<WindowRegistryHeader*>(mapping_);
    std::memset(header.profile_ini_character, 0,
        sizeof(header.profile_ini_character));
    std::memcpy(header.profile_ini_character, character_name.data(),
        character_name.size());
    StoreRelease(header.profile_ini_operation,
        static_cast<std::uint32_t>(operation));
    StoreRelease(header.profile_ini_status, 0U);
    return Increment(header.profile_ini_request_sequence);
}

bool SharedWindowRegistry::CompleteProfileIniRequest(
    std::uint32_t request_sequence, bool success)
{
    if (!IsOpen() || request_sequence == 0U) return false;
    auto& header = *static_cast<WindowRegistryHeader*>(mapping_);
    StoreRelease(header.profile_ini_status, success ? 1U : 2U);
    StoreRelease(header.profile_ini_applied_sequence, request_sequence);
    return true;
}

void SharedWindowRegistry::TickBridgeHeartbeat()
{
    if (!IsOpen()) return;
    Increment(static_cast<WindowRegistryHeader*>(mapping_)->bridge_heartbeat);
}

void SharedWindowRegistry::ResetHostState()
{
    if (!IsOpen()) return;
    auto& header = *static_cast<WindowRegistryHeader*>(mapping_);
    StoreRelease(header.focused_window_id, 0U);
    for (WindowRegistryEntry& entry : header.windows)
        StoreRelease(entry.active, 0U);
    for (protocol::WindowCommand& command : header.commands)
        StoreRelease(command.active, 0U);
    Increment(header.published_sequence);
}

std::uint32_t SharedWindowRegistry::FocusedWindowId() const
{
    if (!IsOpen()) return 0;
    return LoadAcquire(static_cast<const WindowRegistryHeader*>(mapping_)->focused_window_id);
}

std::uint32_t SharedWindowRegistry::GetAccessTokenGeneration() const
{
    if (!IsOpen()) return 0;
    const auto sequence = LoadAcquire(static_cast<const WindowRegistryHeader*>(mapping_)->access_token_sequence);
    // While a writer is active, retain the last completed generation.
    return sequence / 2U;
}

AccessTokenState SharedWindowRegistry::GetAccessToken() const
{
    AccessTokenState result;
    if (!IsOpen()) return result;
    const auto& header = *static_cast<const WindowRegistryHeader*>(mapping_);
    for (int attempt = 0; attempt < 4; ++attempt)
    {
        const std::uint32_t before = LoadAcquire(header.access_token_sequence);
        if ((before & 1U) != 0U) continue;
        const std::uint32_t length = std::min<std::uint32_t>(
            header.access_token_length,
            static_cast<std::uint32_t>(protocol::kAccessTokenBytes));
        std::string token(header.access_token, header.access_token + length);
        const std::uint32_t after = LoadAcquire(header.access_token_sequence);
        if (before == after && (after & 1U) == 0U)
        {
            result.generation = after / 2U;
            result.token = std::move(token);
            return result;
        }
    }
    return result;
}

std::uint32_t SharedWindowRegistry::RegisterWindow(
    std::string_view key,
    const std::filesystem::path& surface_path,
    const std::filesystem::path& native_surface_path)
{
    if (!IsOpen() || key.empty() || key.size() >= protocol::kWindowKeyBytes) return 0;
    const std::string path = PathToUtf8(surface_path);
    const std::string native_path = PathToUtf8(native_surface_path);
    if (path.empty() || path.size() >= protocol::kSurfacePathBytes ||
        native_path.empty() || native_path.size() >= protocol::kSurfacePathBytes) return 0;
    auto& header = *static_cast<WindowRegistryHeader*>(mapping_);
    for (const WindowRegistryEntry& entry : header.windows)
    {
        if (LoadAcquire(entry.active) == 1U &&
            FixedString(entry.key, protocol::kWindowKeyBytes) == key)
        {
            return 0;
        }
    }
    for (WindowRegistryEntry& entry : header.windows)
    {
        std::uint32_t expected = 0;
        if (!std::atomic_ref(entry.active).compare_exchange_strong(
                expected, 2U, std::memory_order_acq_rel))
        {
            continue;
        }
        const std::uint32_t id = Increment(header.next_window_id);
        entry.window_id = id == 0U ? Increment(header.next_window_id) : id;
        entry.z_order = Increment(header.next_z_order);
        entry.generation += 1U;
        std::memset(entry.key, 0, sizeof(entry.key));
        std::memset(entry.surface_path, 0, sizeof(entry.surface_path));
        std::memset(entry.native_surface_path, 0, sizeof(entry.native_surface_path));
        std::memcpy(entry.key, key.data(), key.size());
        std::memcpy(entry.surface_path, path.data(), path.size());
        std::memcpy(entry.native_surface_path, native_path.data(), native_path.size());
        StoreRelease(entry.active, 1U);
        Increment(header.published_sequence);
        return entry.window_id;
    }
    return 0;
}

bool SharedWindowRegistry::UnregisterWindow(std::uint32_t window_id)
{
    if (!IsOpen() || window_id == 0U) return false;
    auto& header = *static_cast<WindowRegistryHeader*>(mapping_);
    for (WindowRegistryEntry& entry : header.windows)
    {
        if (LoadAcquire(entry.active) == 1U && entry.window_id == window_id)
        {
            StoreRelease(entry.active, 0U);
            if (FocusedWindowId() == window_id) SetFocusedWindow(0);
            Increment(header.published_sequence);
            return true;
        }
    }
    return false;
}

bool SharedWindowRegistry::RaiseWindow(std::uint32_t window_id)
{
    if (!IsOpen() || window_id == 0U) return false;
    auto& header = *static_cast<WindowRegistryHeader*>(mapping_);
    for (WindowRegistryEntry& entry : header.windows)
    {
        if (LoadAcquire(entry.active) == 1U && entry.window_id == window_id)
        {
            StoreRelease(entry.z_order, Increment(header.next_z_order));
            Increment(header.published_sequence);
            return true;
        }
    }
    return false;
}

void SharedWindowRegistry::SetFocusedWindow(std::uint32_t window_id)
{
    if (!IsOpen()) return;
    auto& header = *static_cast<WindowRegistryHeader*>(mapping_);
    StoreRelease(header.focused_window_id, window_id);
    Increment(header.published_sequence);
}

bool SharedWindowRegistry::SetAccessToken(std::string_view token)
{
    if (!IsOpen() || token.size() >= protocol::kAccessTokenBytes) return false;
    auto& header = *static_cast<WindowRegistryHeader*>(mapping_);
    Increment(header.access_token_sequence);
    std::memset(header.access_token, 0, sizeof(header.access_token));
    if (!token.empty())
    {
        std::memcpy(header.access_token, token.data(), token.size());
    }
    header.access_token_length = static_cast<std::uint32_t>(token.size());
    Increment(header.access_token_sequence);
    return true;
}

bool SharedWindowRegistry::PublishCreateWindow(
    std::string_view key,
    std::string_view url,
    std::uint32_t width,
    std::uint32_t height,
    std::int32_t x,
    std::int32_t y,
    const std::filesystem::path& surface_path,
    const std::filesystem::path& native_surface_path)
{
    if (!IsOpen() || key.empty() || key.size() >= protocol::kWindowKeyBytes ||
        url.empty() || url.size() >= protocol::kWindowUrlBytes || width == 0 ||
        height == 0 || width > 8192 || height > 8192)
    {
        return false;
    }
    const std::string path = PathToUtf8(surface_path);
    const std::string native_path = PathToUtf8(native_surface_path);
    if (path.empty() || path.size() >= protocol::kSurfacePathBytes ||
        native_path.empty() || native_path.size() >= protocol::kSurfacePathBytes) return false;
    auto& header = *static_cast<WindowRegistryHeader*>(mapping_);
    for (protocol::WindowCommand& command : header.commands)
    {
        std::uint32_t expected = 0;
        if (!std::atomic_ref(command.active).compare_exchange_strong(
                expected, 2U, std::memory_order_acq_rel))
        {
            continue;
        }
        command.type = static_cast<std::uint32_t>(protocol::WindowCommandType::Create);
        command.sequence += 1U;
        command.width = width;
        command.height = height;
        command.x = x;
        command.y = y;
        std::memset(command.key, 0, sizeof(command.key));
        std::memset(command.url, 0, sizeof(command.url));
        std::memset(command.surface_path, 0, sizeof(command.surface_path));
        std::memset(command.native_surface_path, 0, sizeof(command.native_surface_path));
        std::memcpy(command.key, key.data(), key.size());
        std::memcpy(command.url, url.data(), url.size());
        std::memcpy(command.surface_path, path.data(), path.size());
        std::memcpy(command.native_surface_path, native_path.data(), native_path.size());
        StoreRelease(command.active, 1U);
        return true;
    }
    return false;
}

bool SharedWindowRegistry::PublishToggleWindow(std::string_view key)
{
    if (!IsOpen() || key.empty() || key.size() >= protocol::kWindowKeyBytes)
        return false;

    auto& header = *static_cast<WindowRegistryHeader*>(mapping_);
    for (protocol::WindowCommand& command : header.commands)
    {
        std::uint32_t expected = 0;
        if (!std::atomic_ref(command.active).compare_exchange_strong(
                expected, 2U, std::memory_order_acq_rel))
        {
            continue;
        }

        command.type = static_cast<std::uint32_t>(protocol::WindowCommandType::Toggle);
        command.sequence += 1U;
        command.width = 0;
        command.height = 0;
        command.x = 0;
        command.y = 0;
        std::memset(command.key, 0, sizeof(command.key));
        std::memset(command.url, 0, sizeof(command.url));
        std::memset(command.surface_path, 0, sizeof(command.surface_path));
        std::memset(command.native_surface_path, 0, sizeof(command.native_surface_path));
        std::memcpy(command.key, key.data(), key.size());
        StoreRelease(command.active, 1U);
        return true;
    }
    return false;
}

bool SharedWindowRegistry::PublishNativeChatHover(std::string_view name,
    std::int32_t x, std::int32_t y, std::uint32_t width, std::uint32_t height, protocol::WindowCommandType type)
{
    if (!IsOpen() || name.size() > 160) return false;
    auto& header = *static_cast<WindowRegistryHeader*>(mapping_);
    // Coalesce pending pointer changes. Otherwise an older show in a higher
    // queue slot can arrive after a newer hide in a reused lower slot.
    for (std::uint32_t pending : {1U, 0U})
    {
        for (protocol::WindowCommand& command : header.commands)
        {
            std::uint32_t expected = pending;
            if (!std::atomic_ref(command.active).compare_exchange_strong(
                    expected, 2U, std::memory_order_acq_rel)) continue;
            if (pending == 1U && (command.type != static_cast<std::uint32_t>(type) ||
                (type != protocol::WindowCommandType::NativeChatHover && std::string_view(command.url) != name)))
            {
                StoreRelease(command.active, 1U);
                continue;
            }
            command.type = static_cast<std::uint32_t>(type);
            command.sequence += 1U;
            command.x = x;
            command.y = y;
            command.width = width;
            command.height = height;
            std::memset(command.key, 0, sizeof(command.key));
            std::memcpy(command.key, "overlay-tooltip", 15);
            std::memset(command.url, 0, sizeof(command.url));
            std::memcpy(command.url, name.data(), name.size());
            std::memset(command.surface_path, 0, sizeof(command.surface_path));
            std::memset(command.native_surface_path, 0, sizeof(command.native_surface_path));
            StoreRelease(command.active, 1U);
            return true;
        }
    }
    return false;
}

bool SharedWindowRegistry::ConsumeCommand(protocol::WindowCommand& command, bool chat_resolutions)
{
    if (!IsOpen()) return false;
    auto& header = *static_cast<WindowRegistryHeader*>(mapping_);
    for (protocol::WindowCommand& candidate : header.commands)
    {
        std::uint32_t expected = 1U;
        if (!std::atomic_ref(candidate.active).compare_exchange_strong(
                expected, 2U, std::memory_order_acq_rel))
        {
            continue;
        }
        if ((candidate.type == static_cast<std::uint32_t>(protocol::WindowCommandType::NativeChatResolved) ||
             candidate.type == static_cast<std::uint32_t>(protocol::WindowCommandType::ChatLinkInsert)) != chat_resolutions)
        {
            StoreRelease(candidate.active, 1U);
            continue;
        }
        command = candidate;
        StoreRelease(candidate.active, 0U);
        return true;
    }
    return false;
}

void SharedWindowRegistry::Close()
{
    if (mapping_ != nullptr)
    {
#ifdef _WIN32
        UnmapViewOfFile(mapping_);
#else
        munmap(mapping_, mapping_bytes_);
#endif
        mapping_ = nullptr;
    }
#ifdef _WIN32
    if (mapping_handle_ != nullptr)
    {
        CloseHandle(static_cast<HANDLE>(mapping_handle_));
        mapping_handle_ = nullptr;
    }
    if (file_handle_ != nullptr && file_handle_ != INVALID_HANDLE_VALUE)
    {
        CloseHandle(static_cast<HANDLE>(file_handle_));
        file_handle_ = nullptr;
    }
#else
    if (file_descriptor_ >= 0)
    {
        close(file_descriptor_);
        file_descriptor_ = -1;
    }
#endif
    mapping_bytes_ = 0;
}

bool SharedWindowRegistry::Validate(std::string* error) const
{
    if (mapping_ == nullptr || mapping_bytes_ != sizeof(WindowRegistryHeader))
    {
        SetError(error, "window registry has an unexpected size");
        return false;
    }
    const auto& header = *static_cast<const WindowRegistryHeader*>(mapping_);
    if (LoadAcquire(header.magic) != protocol::kRegistryMagic ||
        header.version != protocol::kRegistryVersion ||
        header.header_bytes != sizeof(WindowRegistryHeader) ||
        header.max_windows != protocol::kMaxWindows)
    {
        SetError(error, "window registry magic, version, or layout does not match");
        return false;
    }
    return true;
}
} // namespace btui
