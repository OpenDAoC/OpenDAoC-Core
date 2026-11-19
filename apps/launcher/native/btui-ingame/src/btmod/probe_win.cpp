#include "btmod/probe.h"

#include <windows.h>

#include <cstdio>
#include <filesystem>
#include <fstream>
#include <string>
#include <vector>

#include "btmod/patch.h"

namespace btmod::probe
{
bool g_enabled{};
std::uint32_t g_thread{};

namespace
{
constexpr int kMaxProbes = 64;
constexpr int kMaxDepth = 256;

const char* const kFixedNames[kFixedSlots] = {"object-loop", "figure-update", "skinned-draw", "rigid-draw", "sync-wait", "software-skin", "job-animate", "job-advance", "job-update", "job-replay", "present"};

std::uint64_t g_ticks[kMaxProbes]{};
std::uint64_t g_self[kMaxProbes]{};
std::uint32_t g_calls[kMaxProbes]{};
std::uint32_t g_active[kMaxProbes]{};
std::uint32_t g_address[kMaxProbes]{};
void* g_original[kMaxProbes]{};
int g_count{kFixedSlots};
double g_ticks_per_ms{1.0};

struct Frame
{
    std::uint32_t ret;
    std::uint32_t slot;
    std::uint64_t start;
    std::uint64_t child;
};

struct TraceEvent
{
    std::uint16_t slot;
    std::uint16_t depth;
    std::uint32_t ecx;
    std::uint32_t ebx;
    std::uint32_t ret;
};
constexpr int kTraceMax = 20000;
TraceEvent g_trace[kTraceMax];
int g_trace_count{-1};  // -1 off, else recording this frame

thread_local Frame t_stack[kMaxDepth];
thread_local int t_depth;

void PushFrame(std::uint32_t slot, std::uint32_t ret)
{
    Frame& frame = t_stack[t_depth++];
    frame.ret = ret;
    frame.slot = slot;
    frame.child = 0;
    ++g_active[slot];
    frame.start = __rdtsc();
}

// Inclusive time counts only the outermost of recursive calls; self time
// leaves out every probed callee.
std::uint32_t PopFrame()
{
    const std::uint64_t now = __rdtsc();
    const Frame& frame = t_stack[--t_depth];
    const std::uint64_t elapsed = now - frame.start;
    if (--g_active[frame.slot] == 0) g_ticks[frame.slot] += elapsed;
    g_self[frame.slot] += elapsed - frame.child;
    ++g_calls[frame.slot];
    if (t_depth > 0) t_stack[t_depth - 1].child += elapsed;
    return frame.ret;
}

std::filesystem::path GameDirectory()
{
    wchar_t path[MAX_PATH]{};
    GetModuleFileNameW(GetModuleHandleW(L"game1127.dll"), path, MAX_PATH);
    return std::filesystem::path(path).parent_path();
}

extern "C" void ProbeExitThunk();

// Returns where the probe stub continues: the original function.
extern "C" void* __cdecl ProbeEnter(std::uint32_t slot, std::uint32_t* return_slot)
{
    if (GetCurrentThreadId() == g_thread && t_depth < kMaxDepth)
    {
        if (g_trace_count >= 0 && g_trace_count < kTraceMax)
            g_trace[g_trace_count++] = {static_cast<std::uint16_t>(slot), static_cast<std::uint16_t>(t_depth),
                return_slot[-3], return_slot[-5], *return_slot};
        PushFrame(slot, *return_slot);
        *return_slot = reinterpret_cast<std::uint32_t>(&ProbeExitThunk);
    }
    return g_original[slot];
}

extern "C" std::uint32_t __cdecl ProbeExit()
{
    return PopFrame();
}

// [esp] = slot, [esp+4] = the caller's return address.
__declspec(naked) void ProbeEnterCommon()
{
    __asm
    {
        pushad
        pushfd
        lea eax, [esp + 40]
        push eax
        push dword ptr [esp + 40]
        call ProbeEnter
        add esp, 8
        mov dword ptr [esp + 36], eax
        popfd
        popad
        ret
    }
}

extern "C" __declspec(naked) void ProbeExitThunk()
{
    __asm
    {
        push eax
        pushad
        pushfd
        call ProbeExit
        mov dword ptr [esp + 36], eax
        popfd
        popad
        ret
    }
}

// push slot; jmp ProbeEnterCommon
void* MakeStub(std::uint8_t* code, int slot)
{
    code[0] = 0x68;
    *reinterpret_cast<std::uint32_t*>(code + 1) = static_cast<std::uint32_t>(slot);
    code[5] = 0xE9;
    *reinterpret_cast<std::int32_t*>(code + 6) =
        static_cast<std::int32_t>(reinterpret_cast<std::uintptr_t>(&ProbeEnterCommon) - reinterpret_cast<std::uintptr_t>(code + 10));
    return code;
}

double MeasureTicksPerMs()
{
    LARGE_INTEGER f, a, b;
    QueryPerformanceFrequency(&f);
    QueryPerformanceCounter(&a);
    const std::uint64_t t0 = __rdtsc();
    do QueryPerformanceCounter(&b); while ((b.QuadPart - a.QuadPart) * 1000 < f.QuadPart * 20);
    const std::uint64_t t1 = __rdtsc();
    return static_cast<double>(t1 - t0) / ((b.QuadPart - a.QuadPart) * 1000.0 / f.QuadPart);
}
}  // namespace

bool Begin(int slot)
{
    if (GetCurrentThreadId() != g_thread || t_depth >= kMaxDepth) return false;
    if (g_trace_count >= 0 && g_trace_count < kTraceMax)
        g_trace[g_trace_count++] = {static_cast<std::uint16_t>(slot), static_cast<std::uint16_t>(t_depth), 0, 0, 0};
    PushFrame(static_cast<std::uint32_t>(slot), 0);
    return true;
}

void End()
{
    PopFrame();
}

void Install(LogFunction log)
{
    g_ticks_per_ms = MeasureTicksPerMs();
    std::ifstream file(GameDirectory() / L"btmod-probes.txt");
    std::string word;
    std::vector<std::uint32_t> addresses;
    while (file >> word && addresses.size() < kMaxProbes - kFixedSlots)
    {
        const std::uint32_t address = std::strtoul(word.c_str(), nullptr, 16);
        if (address >= 0x401000) addresses.push_back(address);
    }
    g_enabled = true;
    if (addresses.empty()) return;
    auto* code = static_cast<std::uint8_t*>(VirtualAlloc(nullptr, 4096, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE));
    if (code == nullptr) return;
    static std::vector<std::string> names;
    names.reserve(addresses.size());
    static Patcher patcher("probes", log);
    for (const std::uint32_t address : addresses)
    {
        const int slot = g_count++;
        g_address[slot] = address;
        char name[32];
        sprintf_s(name, "probe %08X", address);
        names.emplace_back(name);
        patcher.HookExternal(names.back().c_str(), reinterpret_cast<void*>(game::Address(address)), MakeStub(code + slot * 16, slot), &g_original[slot]);
    }
    patcher.Commit();
}

// btmod-probes-trace.request: record every probed call of one frame, in order.
void TraceFrame()
{
    const auto request = GameDirectory() / L"btmod-probes-trace.request";
    if (g_trace_count >= 0)
    {
        std::ofstream out(GameDirectory() / L"btmod-probes-trace.txt");
        for (int i = 0; i < g_trace_count; ++i)
        {
            const TraceEvent& e = g_trace[i];
            char name[16];
            if (e.slot < kFixedSlots) sprintf_s(name, "%s", kFixedNames[e.slot]);
            else sprintf_s(name, "%06x", g_address[e.slot]);
            char line[128];
            sprintf_s(line, "%d %s%s ecx=%08X ebx=%08X ret=%08X\n", e.depth, std::string(e.depth, ' ').c_str(), name, e.ecx, e.ebx, e.ret);
            out << line;
        }
        g_trace_count = -1;
        return;
    }
    std::error_code error;
    if (std::filesystem::exists(request, error))
    {
        std::filesystem::remove(request, error);
        g_trace_count = 0;
    }
}

void Flush(std::uint32_t frames, std::uint32_t pid)
{
    g_thread = GetCurrentThreadId();
    if (!g_enabled || frames == 0) return;
    std::string line = "pid=" + std::to_string(pid) + " frames=" + std::to_string(frames);
    char item[96];
    for (int i = 0; i < g_count; ++i)
    {
        if (g_calls[i] == 0 && i >= kFixedSlots && g_original[i] == nullptr) continue;
        const double ms = g_ticks[i] / g_ticks_per_ms / frames;
        const double self = g_self[i] / g_ticks_per_ms / frames;
        if (i < kFixedSlots)
            sprintf_s(item, " %s=%.2f/%.2f/%.0f", kFixedNames[i], ms, self, static_cast<double>(g_calls[i]) / frames);
        else
            sprintf_s(item, " %06x=%.2f/%.2f/%.0f", g_address[i], ms, self, static_cast<double>(g_calls[i]) / frames);
        line += item;
        g_ticks[i] = 0;
        g_self[i] = 0;
        g_calls[i] = 0;
    }
    std::ofstream(GameDirectory() / L"btmod-probes.log", std::ios::app) << line << "\n";
}
}  // namespace btmod::probe
