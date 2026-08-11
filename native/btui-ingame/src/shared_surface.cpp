#include "btui/shared_surface.h"

#include <algorithm>
#include <atomic>
#include <cstring>
#include <limits>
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
using protocol::SurfaceHeader;

std::uint32_t LoadAcquire(const std::uint32_t& value)
{
    return std::atomic_ref(const_cast<std::uint32_t&>(value)).load(std::memory_order_acquire);
}

void StoreRelease(std::uint32_t& value, std::uint32_t next)
{
    std::atomic_ref(value).store(next, std::memory_order_release);
}

std::uint32_t IncrementRelaxed(std::uint32_t& value)
{
    return std::atomic_ref(value).fetch_add(1U, std::memory_order_relaxed) + 1U;
}

void SetError(std::string* error, const std::string& message)
{
    if (error != nullptr)
    {
        *error = message;
    }
}

#ifdef _WIN32
std::string WindowsError(const char* operation)
{
    return std::string(operation) + " failed with Win32 error " +
        std::to_string(GetLastError());
}
#endif
} // namespace

SharedSurface::~SharedSurface()
{
    Close();
}

SharedSurface::SharedSurface(SharedSurface&& other) noexcept
{
    *this = std::move(other);
}

SharedSurface& SharedSurface::operator=(SharedSurface&& other) noexcept
{
    if (this == &other)
    {
        return *this;
    }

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

SharedSurface SharedSurface::Create(
    const std::filesystem::path& path,
    std::uint32_t capacity_width,
    std::uint32_t capacity_height,
    std::string* error,
    std::uint32_t initial_width,
    std::uint32_t initial_height)
{
    SharedSurface surface;
    if (capacity_width == 0 || capacity_height == 0 ||
        capacity_width > 8192 || capacity_height > 8192)
    {
        SetError(error, "surface dimensions must be between 1 and 8192 pixels");
        return surface;
    }
    if (initial_width == 0U) initial_width = capacity_width;
    if (initial_height == 0U) initial_height = capacity_height;
    if (initial_width > capacity_width || initial_height > capacity_height)
    {
        SetError(error, "initial dimensions exceed surface capacity");
        return surface;
    }

    const std::size_t bytes = protocol::MappingBytes(capacity_width, capacity_height);
    if (bytes > static_cast<std::size_t>(std::numeric_limits<std::int64_t>::max()))
    {
        SetError(error, "surface mapping is too large");
        return surface;
    }

    std::error_code directory_error;
    if (path.has_parent_path())
    {
        std::filesystem::create_directories(path.parent_path(), directory_error);
        if (directory_error)
        {
            SetError(error, "could not create surface directory: " + directory_error.message());
            return surface;
        }
    }

#ifdef _WIN32
    const HANDLE file = CreateFileW(
        path.c_str(),
        GENERIC_READ | GENERIC_WRITE,
        FILE_SHARE_READ | FILE_SHARE_WRITE,
        nullptr,
        CREATE_ALWAYS,
        FILE_ATTRIBUTE_NORMAL,
        nullptr);
    if (file == INVALID_HANDLE_VALUE)
    {
        SetError(error, WindowsError("CreateFileW"));
        return surface;
    }

    LARGE_INTEGER file_size{};
    file_size.QuadPart = static_cast<LONGLONG>(bytes);
    if (!SetFilePointerEx(file, file_size, nullptr, FILE_BEGIN) || !SetEndOfFile(file))
    {
        SetError(error, WindowsError("SetEndOfFile"));
        CloseHandle(file);
        return surface;
    }

    const HANDLE mapping = CreateFileMappingW(file, nullptr, PAGE_READWRITE, 0, 0, nullptr);
    if (mapping == nullptr)
    {
        SetError(error, WindowsError("CreateFileMappingW"));
        CloseHandle(file);
        return surface;
    }

    void* view = MapViewOfFile(mapping, FILE_MAP_ALL_ACCESS, 0, 0, bytes);
    if (view == nullptr)
    {
        SetError(error, WindowsError("MapViewOfFile"));
        CloseHandle(mapping);
        CloseHandle(file);
        return surface;
    }

    surface.file_handle_ = file;
    surface.mapping_handle_ = mapping;
#else
    const int descriptor = open(path.c_str(), O_CREAT | O_TRUNC | O_RDWR, 0600);
    if (descriptor < 0)
    {
        SetError(error, "open failed: " + std::error_code(errno, std::generic_category()).message());
        return surface;
    }
    if (ftruncate(descriptor, static_cast<off_t>(bytes)) != 0)
    {
        SetError(error, "ftruncate failed: " + std::error_code(errno, std::generic_category()).message());
        close(descriptor);
        return surface;
    }
    void* view = mmap(nullptr, bytes, PROT_READ | PROT_WRITE, MAP_SHARED, descriptor, 0);
    if (view == MAP_FAILED)
    {
        SetError(error, "mmap failed: " + std::error_code(errno, std::generic_category()).message());
        close(descriptor);
        return surface;
    }
    surface.file_descriptor_ = descriptor;
#endif

    surface.path_ = path;
    surface.mapping_ = view;
    surface.mapping_bytes_ = bytes;
    std::memset(surface.mapping_, 0, surface.mapping_bytes_);

    auto& header = *static_cast<SurfaceHeader*>(surface.mapping_);
    header.version = protocol::kVersion;
    header.header_bytes = static_cast<std::uint32_t>(protocol::PixelOffset());
    header.pixel_format = protocol::PixelFormat::PremultipliedBgra8;
    header.capacity_width = capacity_width;
    header.capacity_height = capacity_height;
    header.capacity_stride = capacity_width * 4U;
    header.frame_slot_bytes = header.capacity_stride * capacity_height;
    header.frame_width = initial_width;
    header.frame_height = initial_height;
    header.frame_stride = header.capacity_stride;
    header.base_width = initial_width;
    header.base_height = initial_height;
    header.requested_view_width = initial_width;
    header.requested_view_height = initial_height;
    header.visible = 1U;
    StoreRelease(header.magic, protocol::kMagic);
    return surface;
}

SharedSurface SharedSurface::Open(const std::filesystem::path& path, std::string* error)
{
    SharedSurface surface;
#ifdef _WIN32
    const HANDLE file = CreateFileW(
        path.c_str(),
        GENERIC_READ | GENERIC_WRITE,
        FILE_SHARE_READ | FILE_SHARE_WRITE,
        nullptr,
        OPEN_EXISTING,
        FILE_ATTRIBUTE_NORMAL,
        nullptr);
    if (file == INVALID_HANDLE_VALUE)
    {
        SetError(error, WindowsError("CreateFileW"));
        return surface;
    }
    LARGE_INTEGER size{};
    if (!GetFileSizeEx(file, &size) || size.QuadPart <= 0)
    {
        SetError(error, WindowsError("GetFileSizeEx"));
        CloseHandle(file);
        return surface;
    }
    const HANDLE mapping = CreateFileMappingW(file, nullptr, PAGE_READWRITE, 0, 0, nullptr);
    if (mapping == nullptr)
    {
        SetError(error, WindowsError("CreateFileMappingW"));
        CloseHandle(file);
        return surface;
    }
    void* view = MapViewOfFile(mapping, FILE_MAP_ALL_ACCESS, 0, 0, 0);
    if (view == nullptr)
    {
        SetError(error, WindowsError("MapViewOfFile"));
        CloseHandle(mapping);
        CloseHandle(file);
        return surface;
    }
    surface.file_handle_ = file;
    surface.mapping_handle_ = mapping;
    surface.mapping_bytes_ = static_cast<std::size_t>(size.QuadPart);
#else
    const int descriptor = open(path.c_str(), O_RDWR);
    if (descriptor < 0)
    {
        SetError(error, "open failed: " + std::error_code(errno, std::generic_category()).message());
        return surface;
    }
    struct stat status{};
    if (fstat(descriptor, &status) != 0 || status.st_size <= 0)
    {
        SetError(error, "fstat failed: " + std::error_code(errno, std::generic_category()).message());
        close(descriptor);
        return surface;
    }
    void* view = mmap(nullptr, status.st_size, PROT_READ | PROT_WRITE, MAP_SHARED, descriptor, 0);
    if (view == MAP_FAILED)
    {
        SetError(error, "mmap failed: " + std::error_code(errno, std::generic_category()).message());
        close(descriptor);
        return surface;
    }
    surface.file_descriptor_ = descriptor;
    surface.mapping_bytes_ = static_cast<std::size_t>(status.st_size);
#endif

    surface.path_ = path;
    surface.mapping_ = view;
    if (!surface.Validate(error))
    {
        surface.Close();
    }
    return surface;
}

bool SharedSurface::IsOpen() const
{
    return mapping_ != nullptr;
}

const std::filesystem::path& SharedSurface::Path() const
{
    return path_;
}

bool SharedSurface::Publish(
    std::span<const std::uint8_t> premultiplied_bgra,
    std::uint32_t width,
    std::uint32_t height,
    std::uint32_t stride)
{
    if (!IsOpen())
    {
        return false;
    }

    auto& header = *static_cast<SurfaceHeader*>(mapping_);
    if (width == 0 || height == 0 || width > header.capacity_width ||
        height > header.capacity_height || stride < width * 4U ||
        premultiplied_bgra.size() < static_cast<std::size_t>(stride) * height)
    {
        return false;
    }

    const std::uint32_t current_slot = LoadAcquire(header.published_slot);
    const std::uint32_t next_slot = (current_slot + 1U) % protocol::kFrameSlotCount;
    std::uint8_t* destination = SlotPixels(next_slot);
    const std::uint32_t destination_stride = header.capacity_stride;
    for (std::uint32_t row = 0; row < height; ++row)
    {
        std::memcpy(
            destination + static_cast<std::size_t>(row) * destination_stride,
            premultiplied_bgra.data() + static_cast<std::size_t>(row) * stride,
            static_cast<std::size_t>(width) * 4U);
    }

    header.frame_width = width;
    header.frame_height = height;
    header.frame_stride = destination_stride;
    StoreRelease(header.published_slot, next_slot);
    const std::uint32_t sequence = LoadAcquire(header.published_sequence) + 1U;
    StoreRelease(header.published_sequence, sequence == 0U ? 1U : sequence);
    return true;
}

bool SharedSurface::ReadLatest(FrameSnapshot& snapshot, std::uint32_t after_sequence) const
{
    if (!IsOpen())
    {
        return false;
    }

    const auto& header = *static_cast<const SurfaceHeader*>(mapping_);
    for (int attempt = 0; attempt < 3; ++attempt)
    {
        const std::uint32_t sequence_before = LoadAcquire(header.published_sequence);
        if (sequence_before == 0U || sequence_before == after_sequence)
        {
            return false;
        }

        const std::uint32_t slot = LoadAcquire(header.published_slot);
        const std::uint32_t width = header.frame_width;
        const std::uint32_t height = header.frame_height;
        const std::uint32_t stride = header.frame_stride;
        if (slot >= protocol::kFrameSlotCount || width == 0 || height == 0 ||
            width > header.capacity_width || height > header.capacity_height ||
            stride != header.capacity_stride)
        {
            return false;
        }

        snapshot.pixels.resize(static_cast<std::size_t>(stride) * height);
        std::memcpy(snapshot.pixels.data(), SlotPixels(slot), snapshot.pixels.size());
        const std::uint32_t sequence_after = LoadAcquire(header.published_sequence);
        if (sequence_before == sequence_after && slot == LoadAcquire(header.published_slot))
        {
            snapshot.sequence = sequence_before;
            snapshot.width = width;
            snapshot.height = height;
            snapshot.stride = stride;
            return true;
        }
    }
    return false;
}

void SharedSurface::SetPosition(std::int32_t x, std::int32_t y)
{
    if (!IsOpen()) return;
    auto& header = *static_cast<SurfaceHeader*>(mapping_);
    header.surface_x = x;
    header.surface_y = y;
}

bool SharedSurface::SetBaseSize(
    std::uint32_t width,
    std::uint32_t height,
    std::uint32_t view_width,
    std::uint32_t view_height)
{
    if (!IsOpen()) return false;
    auto& header = *static_cast<SurfaceHeader*>(mapping_);
    if (width == 0U || height == 0U || view_width == 0U || view_height == 0U ||
        view_width > header.capacity_width || view_height > header.capacity_height)
    {
        return false;
    }
    header.base_width = width;
    header.base_height = height;
    header.requested_view_width = view_width;
    header.requested_view_height = view_height;
    StoreRelease(
        header.requested_view_sequence,
        LoadAcquire(header.requested_view_sequence) + 1U);
    return true;
}

void SharedSurface::SetVisible(bool visible)
{
    if (!IsOpen()) return;
    auto& header = *static_cast<SurfaceHeader*>(mapping_);
    StoreRelease(header.visible, visible ? 1U : 0U);
}

void SharedSurface::SetKeyboardCapture(bool capture)
{
    if (!IsOpen()) return;
    auto& header = *static_cast<SurfaceHeader*>(mapping_);
    StoreRelease(header.keyboard_capture, capture ? 1U : 0U);
}

bool SharedSurface::RequestViewSize(std::uint32_t width, std::uint32_t height)
{
    if (!IsOpen()) return false;
    auto& header = *static_cast<SurfaceHeader*>(mapping_);
    if (width == 0U || height == 0U || width > header.capacity_width ||
        height > header.capacity_height)
    {
        return false;
    }
    header.requested_view_width = width;
    header.requested_view_height = height;
    StoreRelease(
        header.requested_view_sequence,
        LoadAcquire(header.requested_view_sequence) + 1U);
    return true;
}

bool SharedSurface::RequestWindowDrag()
{
    if (!IsOpen()) return false;
    auto& header = *static_cast<SurfaceHeader*>(mapping_);
    StoreRelease(
        header.window_drag_request_sequence,
        LoadAcquire(header.window_drag_request_sequence) + 1U);
    return true;
}

bool SharedSurface::RequestCenterX()
{
    if (!IsOpen()) return false;
    auto& header = *static_cast<SurfaceHeader*>(mapping_);
    StoreRelease(
        header.window_center_x_request_sequence,
        LoadAcquire(header.window_center_x_request_sequence) + 1U);
    return true;
}

bool SharedSurface::SetWindowAnchor(protocol::WindowAnchor anchor)
{
    if (!IsOpen()) return false;
    const auto value = static_cast<std::uint32_t>(anchor);
    if (!protocol::IsWindowAnchor(value)) return false;
    auto& header = *static_cast<SurfaceHeader*>(mapping_);
    StoreRelease(header.window_anchor, value);
    return true;
}

void SharedSurface::SetGameViewportSize(std::uint32_t width, std::uint32_t height)
{
    if (!IsOpen()) return;
    auto& header = *static_cast<SurfaceHeader*>(mapping_);
    const std::uint32_t packed = protocol::PackViewportSize(width, height);
    if (LoadAcquire(header.game_viewport_size) == packed) return;
    StoreRelease(header.game_viewport_size, packed);
}

void SharedSurface::TickHeartbeat()
{
    if (!IsOpen()) return;
    auto& header = *static_cast<SurfaceHeader*>(mapping_);
    IncrementRelaxed(header.host_heartbeat);
}

SurfaceState SharedSurface::GetState() const
{
    SurfaceState state{};
    if (!IsOpen()) return state;
    const auto& header = *static_cast<const SurfaceHeader*>(mapping_);
    state.x = header.surface_x;
    state.y = header.surface_y;
    state.width = header.frame_width;
    state.height = header.frame_height;
    state.stride = header.frame_stride;
    state.visible = LoadAcquire(header.visible) != 0U;
    state.keyboard_capture = LoadAcquire(header.keyboard_capture) != 0U;
    state.published_sequence = LoadAcquire(header.published_sequence);
    state.input_write_sequence = LoadAcquire(header.input_write_sequence);
    state.input_read_sequence = LoadAcquire(header.input_read_sequence);
    state.dropped_input_events = LoadAcquire(header.dropped_input_events);
    state.host_heartbeat = LoadAcquire(header.host_heartbeat);
    state.capacity_width = header.capacity_width;
    state.capacity_height = header.capacity_height;
    state.base_width = header.base_width;
    state.base_height = header.base_height;
    state.requested_view_width = header.requested_view_width;
    state.requested_view_height = header.requested_view_height;
    state.requested_view_sequence = LoadAcquire(header.requested_view_sequence);
    state.window_drag_request_sequence = LoadAcquire(
        header.window_drag_request_sequence);
    state.window_center_x_request_sequence = LoadAcquire(
        header.window_center_x_request_sequence);
    const std::uint32_t anchor = LoadAcquire(header.window_anchor);
    // A value this build has no name for is read as no anchor rather than as
    // some other corner, so a newer host cannot make an older bridge park a
    // window somewhere arbitrary.
    state.window_anchor = protocol::IsWindowAnchor(anchor)
        ? static_cast<protocol::WindowAnchor>(anchor)
        : protocol::WindowAnchor::None;
    const std::uint32_t viewport = LoadAcquire(header.game_viewport_size);
    state.viewport_width = protocol::ViewportWidth(viewport);
    state.viewport_height = protocol::ViewportHeight(viewport);
    return state;
}

bool SharedSurface::PushInput(const protocol::InputEvent& event)
{
    if (!IsOpen()) return false;
    auto& header = *static_cast<SurfaceHeader*>(mapping_);
    const std::uint32_t write = LoadAcquire(header.input_write_sequence);
    const std::uint32_t read = LoadAcquire(header.input_read_sequence);
    if (write - read >= protocol::kInputQueueCapacity)
    {
        IncrementRelaxed(header.dropped_input_events);
        return false;
    }

    header.input_events[write % protocol::kInputQueueCapacity] = event;
    StoreRelease(header.input_write_sequence, write + 1U);
    return true;
}

bool SharedSurface::PopInput(protocol::InputEvent& event)
{
    if (!IsOpen()) return false;
    auto& header = *static_cast<SurfaceHeader*>(mapping_);
    const std::uint32_t read = LoadAcquire(header.input_read_sequence);
    const std::uint32_t write = LoadAcquire(header.input_write_sequence);
    if (read == write)
    {
        return false;
    }

    event = header.input_events[read % protocol::kInputQueueCapacity];
    StoreRelease(header.input_read_sequence, read + 1U);
    return true;
}

void SharedSurface::Close()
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

bool SharedSurface::Validate(std::string* error) const
{
    if (mapping_ == nullptr || mapping_bytes_ < protocol::PixelOffset())
    {
        SetError(error, "surface mapping is smaller than the protocol header");
        return false;
    }

    const auto& header = *static_cast<const SurfaceHeader*>(mapping_);
    if (LoadAcquire(header.magic) != protocol::kMagic || header.version != protocol::kVersion)
    {
        SetError(error, "surface protocol magic or version does not match");
        return false;
    }
    if (header.header_bytes != protocol::PixelOffset() ||
        header.pixel_format != protocol::PixelFormat::PremultipliedBgra8 ||
        header.capacity_stride != header.capacity_width * 4U ||
        header.frame_slot_bytes != header.capacity_stride * header.capacity_height ||
        mapping_bytes_ < protocol::MappingBytes(header.capacity_width, header.capacity_height))
    {
        SetError(error, "surface protocol dimensions are invalid");
        return false;
    }
    return true;
}

std::uint8_t* SharedSurface::SlotPixels(std::uint32_t slot) const
{
    auto* bytes = static_cast<std::uint8_t*>(mapping_);
    const auto& header = *static_cast<const SurfaceHeader*>(mapping_);
    return bytes + protocol::PixelOffset() +
        static_cast<std::size_t>(slot) * header.frame_slot_bytes;
}
} // namespace btui
