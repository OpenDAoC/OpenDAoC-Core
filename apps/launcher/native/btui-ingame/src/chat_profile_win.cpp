// Opt-in diagnostics. Allocation counts cover C++ new in this statically
// linked bridge/support library, not the game's CRT, Win32 heaps, CEF, GPU
// driver, or .NET server. File I/O and percentile sorting run off-thread.
#include "btui/chat_profile.h"
#include <windows.h>
#include <algorithm>
#include <array>
#include <atomic>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <malloc.h>
#include <new>

namespace btui::chat_profile {
namespace {
constexpr unsigned kSampleLimit = 100000;
struct Samples
{
    std::atomic<unsigned> count{};
    std::atomic<unsigned long long> allocations{}, bytes{};
    std::array<long long, kSampleLimit> ticks{};
};
std::array<Samples, 4> samples;
Samples frames;
std::atomic<bool> active{}, bypass{};
std::atomic<unsigned> users{};
thread_local int current = -1;
thread_local long long last_frame{};
long long frequency;
wchar_t folder[MAX_PATH];

long long Now()
{
    LARGE_INTEGER value;
    QueryPerformanceCounter(&value);
    return value.QuadPart;
}
void Add(Samples& sample, long long ticks)
{
    const auto index = sample.count.fetch_add(1);
    if (index < kSampleLimit) sample.ticks[index] = ticks;
}
void Reset(Samples& sample)
{
    sample.count = 0;
    sample.allocations = 0;
    sample.bytes = 0;
}
void Print(FILE* file, const char* name, Samples& sample)
{
    const unsigned calls = sample.count.load();
    const unsigned count = (std::min)(calls, kSampleLimit);
    std::sort(sample.ticks.begin(), sample.ticks.begin() + count);
    double sum = 0;
    for (unsigned i = 0; i < count; ++i) sum += sample.ticks[i];
    const auto ms = [&](unsigned index) {
        return count ? sample.ticks[(std::min)(index, count - 1)] * 1000.0 / frequency : 0.0;
    };
    std::fprintf(file,
        "\"%s\":{\"calls\":%u,\"samples\":%u,\"allocations\":%llu,\"bytes\":%llu,"
        "\"mean_ms\":%.6f,\"p50_ms\":%.6f,\"p95_ms\":%.6f,\"p99_ms\":%.6f,\"max_ms\":%.6f}",
        name, calls, count, sample.allocations.load(), sample.bytes.load(),
        count ? sum * 1000 / frequency / count : 0, ms(count / 2),
        ms(count * 95 / 100), ms(count * 99 / 100), ms(count ? count - 1 : 0));
}
DWORD WINAPI Worker(void*)
{
    wchar_t control[MAX_PATH], output[MAX_PATH];
    swprintf_s(control, L"%s\\btui-chat-profile.control", folder);
    char previous[128]{};
    for (;;)
    {
        FILE* file = nullptr;
        _wfopen_s(&file, control, L"rb");
        char command[128]{};
        if (file) { std::fgets(command, sizeof(command), file); std::fclose(file); }
        char label[65]{};
        unsigned seconds = 0, skip = 0;
        if (std::strcmp(command, previous) != 0 &&
            sscanf_s(command, "%64s %u %u", label, static_cast<unsigned>(sizeof(label)), &seconds, &skip) == 3 &&
            seconds > 0 && seconds <= 120)
        {
            strcpy_s(previous, command);
            active = false;
            while (users.load()) Sleep(1);
            for (auto& sample : samples) Reset(sample);
            Reset(frames);
            bypass = skip != 0;
            active = true;
            Sleep(seconds * 1000);
            active = false;
            while (users.load()) Sleep(1);
            bool safe = true;
            for (char c : label)
                if (c && !((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_')) safe = false;
            if (safe)
            {
                swprintf_s(output, L"%s\\btui-chat-profile-%S.json", folder, label);
                _wfopen_s(&file, output, L"wb");
                if (file)
                {
                    std::fprintf(file, "{\"label\":\"%s\",\"seconds\":%u,\"bypass\":%u,\"pid\":%lu,",
                        label, seconds, skip, GetCurrentProcessId());
                    Print(file, "frames", frames);
                    const char* names[] = {"draw", "split", "bind", "publish"};
                    for (unsigned i = 0; i < samples.size(); ++i)
                    {
                        std::fprintf(file, ",");
                        Print(file, names[i], samples[i]);
                    }
                    std::fprintf(file, "}\n");
                    std::fclose(file);
                }
            }
            bypass = false;
        }
        Sleep(100);
    }
}
} // namespace

Scope::Scope(Kind kind) : previous_(current), kind_(kind)
{
    users.fetch_add(1);
    enabled_ = active.load();
    if (enabled_) { current = static_cast<int>(kind); start_ = Now(); }
    else users.fetch_sub(1);
}
Scope::~Scope()
{
    if (enabled_)
    {
        Add(samples[static_cast<int>(kind_)], Now() - start_);
        current = previous_;
        users.fetch_sub(1);
    }
}
void Allocation(std::size_t bytes)
{
    if (current >= 0)
    {
        samples[current].allocations.fetch_add(1);
        samples[current].bytes.fetch_add(bytes);
    }
}
bool Bypass() { return bypass.load(); }
void Frame()
{
    users.fetch_add(1);
    if (active.load())
    {
        const auto now = Now();
        if (last_frame && now - last_frame < frequency) Add(frames, now - last_frame);
        last_frame = now;
    }
    else last_frame = 0;
    users.fetch_sub(1);
}
void Start(void* module)
{
    GetModuleFileNameW(static_cast<HMODULE>(module), folder, MAX_PATH);
    if (auto* slash = wcsrchr(folder, L'\\')) *slash = 0;
    LARGE_INTEGER value;
    QueryPerformanceFrequency(&value);
    frequency = value.QuadPart;
    const auto thread = CreateThread(nullptr, 0, Worker, nullptr, 0, nullptr);
    if (thread) CloseHandle(thread);
}
} // namespace btui::chat_profile

// Match the CRT allocation families; arrays and aligned C++ new count too.
void* operator new(std::size_t size)
{
    if (auto* value = std::malloc(size ? size : 1))
    {
        btui::chat_profile::Allocation(size);
        return value;
    }
    throw std::bad_alloc();
}
void* operator new[](std::size_t size) { return ::operator new(size); }
void operator delete(void* value) noexcept { std::free(value); }
void operator delete[](void* value) noexcept { std::free(value); }
void operator delete(void* value, std::size_t) noexcept { std::free(value); }
void operator delete[](void* value, std::size_t) noexcept { std::free(value); }
void* operator new(std::size_t size, std::align_val_t alignment)
{
    if (auto* value = _aligned_malloc(size ? size : 1, static_cast<std::size_t>(alignment)))
    {
        btui::chat_profile::Allocation(size);
        return value;
    }
    throw std::bad_alloc();
}
void* operator new[](std::size_t size, std::align_val_t alignment) { return ::operator new(size, alignment); }
void operator delete(void* value, std::align_val_t) noexcept { _aligned_free(value); }
void operator delete[](void* value, std::align_val_t) noexcept { _aligned_free(value); }
void operator delete(void* value, std::size_t, std::align_val_t) noexcept { _aligned_free(value); }
void operator delete[](void* value, std::size_t, std::align_val_t) noexcept { _aligned_free(value); }
