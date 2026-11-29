// Crash reports: see btmod/crash_report.h.
//
// The crash path avoids the CRT heap and locks: the heap may be what broke,
// and the faulting thread may hold any lock. The faulting thread only fills
// g_request and wakes the writer thread, which was created at Install(), so a
// stack overflow (a few KB left) still gets a report. Everything the writer
// needs from other DLLs (dbghelp, psapi functions) is resolved up front, so it
// never takes the loader lock either.
#include "btmod/crash_report.h"

#include "btmod/crash_report_format.h"
#include "btmod/game1127_symbols.generated.h"
#include "btmod/patch_registry.h"

#include <windows.h>

#include <dbghelp.h>
#include <intrin.h>
#include <psapi.h>
#include <MinHook.h>

#include <atomic>
#include <cstdarg>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <cwchar>

namespace btmod::crash
{
namespace
{
using namespace btmod::game1127::sym;

constexpr wchar_t kGameModuleName[] = L"game1127.dll";
constexpr int kBreadcrumbs = 40;
constexpr int kBreadcrumbLength = 240;
constexpr int kMaxModules = 512;

enum class Kind
{
    Exception,
    FirstChance,
    Exit,
};

struct Request
{
    Kind kind{};
    EXCEPTION_POINTERS* info{};
    CONTEXT exit_context{};
    UINT exit_code{};
    const char* exit_via{};
    DWORD thread_id{};
};

LogFunction g_log{};
std::atomic_bool g_installed{};
std::atomic_bool g_reporting{};
DWORD g_main_thread{};
HANDLE g_request_event{};
HANDLE g_done_event{};
Request g_request{};

// The last exceptions raised, kept by the vectored handler: in a zone the
// game catches a fault on its main thread itself and quits with _exit(-1)
// (seen 2026-11-28), so the unhandled filter never sees it and only these
// say what happened.
struct Fault
{
    std::atomic<ULONGLONG> tick{};
    DWORD thread_id{};
    EXCEPTION_RECORD record{};
    CONTEXT context{};
};
constexpr unsigned kFaults = 4;
Fault g_faults[kFaults];
std::atomic<unsigned> g_fault_next{};

wchar_t g_breadcrumbs[kBreadcrumbs][kBreadcrumbLength]{};
std::atomic<unsigned> g_breadcrumb_next{};
char g_features[256]{};
std::atomic_flag g_features_lock = ATOMIC_FLAG_INIT;

using MiniDumpWriteDumpFn = BOOL(WINAPI*)(HANDLE, DWORD, HANDLE, MINIDUMP_TYPE,
    PMINIDUMP_EXCEPTION_INFORMATION, PMINIDUMP_USER_STREAM_INFORMATION, PMINIDUMP_CALLBACK_INFORMATION);
MiniDumpWriteDumpFn g_write_dump{};
const char* (*g_wine_version)(){};

LPTOP_LEVEL_EXCEPTION_FILTER g_chained_filter{};
decltype(&SetUnhandledExceptionFilter) g_set_filter_original{};
decltype(&ExitProcess) g_exit_original{};
decltype(&TerminateProcess) g_terminate_original{};

// ---- report text, in a fixed buffer -------------------------------------

char g_text[192 * 1024];
std::size_t g_used{};

void Add(const char* format, ...)
{
    if (g_used + 1 >= sizeof(g_text)) return;
    va_list args;
    va_start(args, format);
    const int written = _vsnprintf_s(g_text + g_used, sizeof(g_text) - g_used, _TRUNCATE, format, args);
    va_end(args);
    g_used = written < 0 ? sizeof(g_text) - 1 : g_used + static_cast<std::size_t>(written);
}

void AddWide(const wchar_t* text)
{
    char narrow[1024]{};
    WideCharToMultiByte(CP_UTF8, 0, text, -1, narrow, sizeof(narrow) - 1, nullptr, nullptr);
    Add("%s", narrow);
}

bool ReadMemory(std::uintptr_t address, void* out, std::size_t size)
{
    SIZE_T read = 0;
    return ReadProcessMemory(GetCurrentProcess(), reinterpret_cast<const void*>(address), out, size, &read) &&
        read == size;
}

// ---- modules ------------------------------------------------------------

struct Module
{
    std::uintptr_t base{};
    std::uintptr_t end{};
    DWORD timestamp{};
    wchar_t path[MAX_PATH]{};
    const wchar_t* name{};
};

Module g_modules[kMaxModules];
wchar_t g_profile[MAX_PATH]{};
int g_module_count{};

void LoadModules()
{
    HMODULE handles[kMaxModules]{};
    DWORD needed = 0;
    g_module_count = 0;
    if (!K32EnumProcessModules(GetCurrentProcess(), handles, sizeof(handles), &needed)) return;
    const int count = static_cast<int>(needed / sizeof(HMODULE)) < kMaxModules
        ? static_cast<int>(needed / sizeof(HMODULE)) : kMaxModules;
    for (int i = 0; i < count; ++i)
    {
        MODULEINFO info{};
        if (!K32GetModuleInformation(GetCurrentProcess(), handles[i], &info, sizeof(info))) continue;
        Module& module = g_modules[g_module_count++];
        module.base = reinterpret_cast<std::uintptr_t>(info.lpBaseOfDll);
        module.end = module.base + info.SizeOfImage;
        GetModuleFileNameW(handles[i], module.path, MAX_PATH);
        const wchar_t* slash = std::wcsrchr(module.path, L'\\');
        module.name = slash != nullptr ? slash + 1 : module.path;
        IMAGE_DOS_HEADER dos{};
        IMAGE_NT_HEADERS32 nt{};
        if (ReadMemory(module.base, &dos, sizeof(dos)) && dos.e_magic == IMAGE_DOS_SIGNATURE &&
            ReadMemory(module.base + static_cast<std::uintptr_t>(dos.e_lfanew), &nt, sizeof(nt)))
            module.timestamp = nt.FileHeader.TimeDateStamp;
    }
}

const Module* ModuleAt(std::uintptr_t address)
{
    for (int i = 0; i < g_module_count; ++i)
        if (address >= g_modules[i].base && address < g_modules[i].end) return &g_modules[i];
    return nullptr;
}

bool IsExecutable(std::uintptr_t address)
{
    MEMORY_BASIC_INFORMATION info{};
    if (VirtualQuery(reinterpret_cast<const void*>(address), &info, sizeof(info)) == 0) return false;
    const DWORD protect = info.Protect & 0xFF;
    return info.State == MEM_COMMIT && (protect == PAGE_EXECUTE || protect == PAGE_EXECUTE_READ ||
        protect == PAGE_EXECUTE_READWRITE || protect == PAGE_EXECUTE_WRITECOPY);
}

// ---- btmod patch claims (shared memory table of patch_win.cpp) ----------

const PatchClaimTable* g_claims{};

void OpenClaims()
{
    wchar_t name[64]{};
    swprintf_s(name, L"Local\\btmod-claims-%lu", GetCurrentProcessId());
    const HANDLE mapping = OpenFileMappingW(FILE_MAP_READ, FALSE, name);
    if (mapping == nullptr) return;
    g_claims = static_cast<const PatchClaimTable*>(MapViewOfFile(mapping, FILE_MAP_READ, 0, 0, sizeof(PatchClaimTable)));
}

const PatchClaim* ClaimAt(std::uintptr_t address)
{
    if (g_claims == nullptr) return nullptr;
    for (std::uint32_t i = 0; i < g_claims->count && i < kMaxPatchClaims; ++i)
    {
        const PatchClaim& claim = g_claims->claims[i];
        if (address >= claim.start && address < claim.end) return &claim;
    }
    return nullptr;
}

// "game1127.dll+0x1234 (VA 0x401234) [patched by weather]" for an address.
void AddLocation(std::uintptr_t address)
{
    Add("%08X", static_cast<unsigned>(address));
    if (const Module* module = ModuleAt(address))
    {
        char name[MAX_PATH]{};
        WideCharToMultiByte(CP_UTF8, 0, module->name, -1, name, sizeof(name) - 1, nullptr, nullptr);
        Add("  %s+0x%X", name, static_cast<unsigned>(address - module->base));
        if (_wcsicmp(module->name, kGameModuleName) == 0)
            Add(" (VA 0x%06X)", static_cast<unsigned>(address - module->base + game::kImageBase));
    }
    else if (IsExecutable(address))
    {
        Add("  outside any module: a btmod hook trampoline or generated code");
    }
    if (const PatchClaim* claim = ClaimAt(address))
        Add(" [patched by %.*s]", static_cast<int>(kOwnerNameLength), claim->owner);
    Add("\n");
}

// ---- report sections ----------------------------------------------------

void AddHeader(const Request& request, const SYSTEMTIME& now)
{
    Add("Blackthorn game crash report\n");
    Add("time: %04u-%02u-%02u %02u:%02u:%02u (local)\n", now.wYear, now.wMonth, now.wDay, now.wHour,
        now.wMinute, now.wSecond);
    Add("btmod build: %s %s\n", __DATE__, __TIME__);
    FILETIME created{}, ended{}, kernel{}, user{};
    GetProcessTimes(GetCurrentProcess(), &created, &ended, &kernel, &user);
    FILETIME now_file{};
    GetSystemTimeAsFileTime(&now_file);
    const ULONGLONG up = (ULARGE_INTEGER{{now_file.dwLowDateTime, now_file.dwHighDateTime}}.QuadPart -
        ULARGE_INTEGER{{created.dwLowDateTime, created.dwHighDateTime}}.QuadPart) / 10000000ULL;
    Add("pid: %lu, running %llu min %llu s\n", GetCurrentProcessId(), up / 60ULL, up % 60ULL);
    Add("thread: %lu%s\n", request.thread_id, request.thread_id == g_main_thread ? " (game main thread)" : "");
    Add("features: %s\n", g_features[0] != 0 ? g_features : "(none recorded)");
    std::uint32_t picker = 0;
    if (game::Base() != 0) ReadMemory(game::Address(LosPicker.va), &picker, sizeof(picker));
    Add("in a zone: %s\n", picker != 0 ? "yes" : "no (login, character select or loading)");
}

void AddRegisters(const CONTEXT& context);
void AddStack(const CONTEXT& context);

void AddRecord(const EXCEPTION_RECORD& record, const char* note)
{
    const auto code = static_cast<std::uint32_t>(record.ExceptionCode);
    Add("\nexception: 0x%08X %s%s\n", code, ExceptionName(code), note);
    Add("at: ");
    AddLocation(reinterpret_cast<std::uintptr_t>(record.ExceptionAddress));
    if ((code == 0xC0000005U || code == 0xC0000006U) && record.NumberParameters >= 2)
    {
        const ULONG_PTR operation = record.ExceptionInformation[0];
        Add("access: %s address 0x%08X%s\n", operation == 0 ? "read of" : operation == 1 ? "write to" : "execute at",
            static_cast<unsigned>(record.ExceptionInformation[1]),
            record.ExceptionInformation[1] < 0x10000 ? " (null pointer + offset)" : "");
    }
}

// The newest exception raised in the last 10 s, or null.
const Fault* RecentFault()
{
    const ULONGLONG now = GetTickCount64();
    const Fault* best = nullptr;
    for (const Fault& fault : g_faults)
    {
        const ULONGLONG tick = fault.tick.load();
        if (tick != 0 && now - tick <= 10000 && (best == nullptr || tick > best->tick.load())) best = &fault;
    }
    return best;
}

void AddException(const Request& request)
{
    if (request.kind != Kind::Exit)
    {
        AddRecord(*request.info->ExceptionRecord,
            request.kind == Kind::FirstChance ? " (reported when raised; it can skip the crash handler)" : "");
        return;
    }
    const Fault* const fault = RecentFault();
    if (fault != nullptr)
    {
        char note[160]{};
        sprintf_s(note, " on thread %lu%s, %llu ms before the exit: the game caught it and quit", fault->thread_id,
            fault->thread_id == g_main_thread ? " (game main thread)" : "", GetTickCount64() - fault->tick.load());
        AddRecord(fault->record, note);
        AddRegisters(fault->context);
        AddStack(fault->context);
        Add("\n---- the exit ----\n");
    }
    Add("\nprocess exit with code %u (0x%08X) via %s%s\n", request.exit_code, request.exit_code, request.exit_via,
        fault != nullptr ? "" : ": no exception was raised in the 10 s before it");
    Add("called from: ");
    AddLocation(request.exit_context.Eip);
}

void AddRegisters(const CONTEXT& context)
{
    Add("\nregisters:\n");
    Add("  EAX=%08X EBX=%08X ECX=%08X EDX=%08X\n", context.Eax, context.Ebx, context.Ecx, context.Edx);
    Add("  ESI=%08X EDI=%08X EBP=%08X ESP=%08X\n", context.Esi, context.Edi, context.Ebp, context.Esp);
    Add("  EIP=%08X EFLAGS=%08X\n", context.Eip, context.EFlags);
    std::uint8_t code[16]{};
    if (ReadMemory(context.Eip, code, sizeof(code)))
    {
        Add("  code at EIP:");
        for (const std::uint8_t byte : code) Add(" %02X", byte);
        Add("\n");
    }
}

void AddStack(const CONTEXT& context)
{
    const std::uintptr_t esp = context.Esp;
    MEMORY_BASIC_INFORMATION info{};
    std::uintptr_t top = esp + 64 * 1024;
    if (VirtualQuery(reinterpret_cast<const void*>(esp), &info, sizeof(info)) != 0)
    {
        const std::uintptr_t region_end = reinterpret_cast<std::uintptr_t>(info.BaseAddress) + info.RegionSize;
        if (region_end < top) top = region_end;
    }
    Add("\nlikely call stack (return addresses found on the stack, newest first):\n");
    Add("   0  ");
    AddLocation(context.Eip);
    int frames = 1;
    for (std::uintptr_t slot = esp; slot + 4 <= top && frames < 48; slot += 4)
    {
        std::uint32_t value = 0;
        if (!ReadMemory(slot, &value, sizeof(value)) || value < 0x10000) continue;
        if (ModuleAt(value) == nullptr && !IsExecutable(value)) continue;
        std::uint8_t before[8]{};
        if (!ReadMemory(value - 8, before, sizeof(before)) || !LooksLikeReturnAddress(before)) continue;
        Add("  %2d  ", frames++);
        AddLocation(value);
    }
    Add("\nstack at ESP:\n");
    for (int row = 0; row < 16; ++row)
    {
        std::uint32_t values[4]{};
        if (!ReadMemory(esp + row * 16U, values, sizeof(values))) break;
        Add("  %08X: %08X %08X %08X %08X\n", static_cast<unsigned>(esp + row * 16U), values[0], values[1],
            values[2], values[3]);
    }
}

void AddMemory()
{
    Add("\nmemory:\n");
    MEMORYSTATUSEX status{sizeof(status)};
    if (GlobalMemoryStatusEx(&status))
    {
        Add("  address space: %llu MB used of %llu MB\n",
            (status.ullTotalVirtual - status.ullAvailVirtual) >> 20, status.ullTotalVirtual >> 20);
        Add("  system RAM: %llu MB free of %llu MB\n", status.ullAvailPhys >> 20, status.ullTotalPhys >> 20);
    }
    std::uintptr_t largest = 0, address = 0;
    MEMORY_BASIC_INFORMATION info{};
    while (VirtualQuery(reinterpret_cast<const void*>(address), &info, sizeof(info)) != 0)
    {
        if (info.State == MEM_FREE && info.RegionSize > largest) largest = info.RegionSize;
        const std::uintptr_t next = reinterpret_cast<std::uintptr_t>(info.BaseAddress) + info.RegionSize;
        if (next <= address) break;
        address = next;
    }
    Add("  largest free block: %u MB%s\n", static_cast<unsigned>(largest >> 20),
        largest < (64U << 20) ? "  <-- LOW: the 32-bit client is close to out of memory" : "");
    PROCESS_MEMORY_COUNTERS_EX counters{};
    counters.cb = sizeof(counters);
    if (K32GetProcessMemoryInfo(GetCurrentProcess(), reinterpret_cast<PROCESS_MEMORY_COUNTERS*>(&counters),
            sizeof(counters)))
        Add("  private: %u MB, working set: %u MB, peak working set: %u MB\n",
            static_cast<unsigned>(counters.PrivateUsage >> 20), static_cast<unsigned>(counters.WorkingSetSize >> 20),
            static_cast<unsigned>(counters.PeakWorkingSetSize >> 20));
    DWORD handles = 0;
    GetProcessHandleCount(GetCurrentProcess(), &handles);
    Add("  handles: %lu, GDI objects: %lu, USER objects: %lu\n", handles,
        GetGuiResources(GetCurrentProcess(), GR_GDIOBJECTS), GetGuiResources(GetCurrentProcess(), GR_USEROBJECTS));
}

void AddSystem()
{
    Add("\nsystem:\n");
    using RtlGetVersionFn = LONG(WINAPI*)(OSVERSIONINFOW*);
    OSVERSIONINFOW version{sizeof(version)};
    if (const auto get = reinterpret_cast<RtlGetVersionFn>(GetProcAddress(GetModuleHandleW(L"ntdll.dll"), "RtlGetVersion")))
        get(&version);
    Add("  Windows %lu.%lu build %lu\n", version.dwMajorVersion, version.dwMinorVersion, version.dwBuildNumber);
    if (g_wine_version != nullptr) Add("  Wine %s\n", g_wine_version());
    SYSTEM_INFO system{};
    GetNativeSystemInfo(&system);
    Add("  CPUs: %lu\n", system.dwNumberOfProcessors);
    DISPLAY_DEVICEW device{sizeof(device)};
    for (DWORD i = 0; EnumDisplayDevicesW(nullptr, i, &device, 0); ++i)
    {
        if ((device.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE) == 0) continue;
        Add("  display adapter: ");
        AddWide(device.DeviceString);
        Add("\n");
        break;
    }
}

void AddModules()
{
    Add("\nmodules:\n");
    for (int i = 0; i < g_module_count; ++i)
    {
        const Module& module = g_modules[i];
        Add("  %08X-%08X %08lX ", static_cast<unsigned>(module.base), static_cast<unsigned>(module.end),
            module.timestamp);
        // The user profile folder holds the Windows user name: keep it out.
        const std::size_t profile = std::wcslen(g_profile);
        if (profile > 3 && _wcsnicmp(module.path, g_profile, profile) == 0)
        {
            Add("%%USERPROFILE%%");
            AddWide(module.path + profile);
        }
        else
        {
            AddWide(module.path);
        }
        Add("\n");
    }
}

void AddClaims()
{
    if (g_claims == nullptr) return;
    Add("\nbtmod patches (%u):\n", g_claims->count);
    for (std::uint32_t i = 0; i < g_claims->count && i < kMaxPatchClaims; ++i)
    {
        const PatchClaim& claim = g_claims->claims[i];
        const std::uintptr_t base = game::Base();
        Add("  %08X-%08X", claim.start, claim.end);
        if (base != 0 && claim.start >= base) Add(" (VA 0x%06X)", static_cast<unsigned>(claim.start - base + game::kImageBase));
        Add(" %.*s\n", static_cast<int>(kOwnerNameLength), claim.owner);
    }
}

void AddBreadcrumbs()
{
    Add("\nrecent btmod log:\n");
    const unsigned next = g_breadcrumb_next.load();
    const unsigned first = next > kBreadcrumbs ? next - kBreadcrumbs : 0;
    for (unsigned i = first; i < next; ++i)
    {
        Add("  ");
        AddWide(g_breadcrumbs[i % kBreadcrumbs]);
        Add("\n");
    }
}

// ---- files --------------------------------------------------------------

bool CrashDirectory(wchar_t (&out)[MAX_PATH])
{
    wchar_t game_path[MAX_PATH]{};
    if (GetModuleFileNameW(GetModuleHandleW(kGameModuleName), game_path, MAX_PATH) == 0) return false;
    wchar_t* slash = std::wcsrchr(game_path, L'\\');
    if (slash == nullptr) return false;
    *slash = 0;
    swprintf_s(out, L"%s\\crashes", game_path);
    CreateDirectoryW(out, nullptr);
    return true;
}

// Deletes the oldest files matching pattern beyond kKeepReports. The names
// sort by time, so the smallest names go.
void Prune(const wchar_t* directory, const wchar_t* pattern)
{
    wchar_t names[64][MAX_PATH]{};
    int count = 0;
    wchar_t search[MAX_PATH]{};
    swprintf_s(search, L"%s\\%s", directory, pattern);
    WIN32_FIND_DATAW found{};
    const HANDLE find = FindFirstFileW(search, &found);
    if (find == INVALID_HANDLE_VALUE) return;
    do
    {
        if (count < 64) wcscpy_s(names[count++], found.cFileName);
    } while (FindNextFileW(find, &found));
    FindClose(find);
    while (count > static_cast<int>(kKeepReports))
    {
        int oldest = 0;
        for (int i = 1; i < count; ++i)
            if (std::wcscmp(names[i], names[oldest]) < 0) oldest = i;
        wchar_t path[MAX_PATH]{};
        swprintf_s(path, L"%s\\%s", directory, names[oldest]);
        DeleteFileW(path);
        wcscpy_s(names[oldest], names[--count]);
    }
}

void WriteText(const wchar_t* path)
{
    const HANDLE file = CreateFileW(path, GENERIC_WRITE, FILE_SHARE_READ, nullptr, CREATE_ALWAYS, 0, nullptr);
    if (file == INVALID_HANDLE_VALUE) return;
    DWORD written = 0;
    WriteFile(file, g_text, static_cast<DWORD>(g_used), &written, nullptr);
    CloseHandle(file);
}

bool WriteDump(const wchar_t* path, const Request& request)
{
    if (g_write_dump == nullptr) return false;
    const HANDLE file = CreateFileW(path, GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, 0, nullptr);
    if (file == INVALID_HANDLE_VALUE) return false;
    MINIDUMP_EXCEPTION_INFORMATION exception{};
    exception.ThreadId = request.thread_id;
    exception.ExceptionPointers = request.info;
    exception.ClientPointers = FALSE;
    // An exit after a caught fault: the dump opens on the fault (.ecxr).
    static EXCEPTION_RECORD fault_record{};
    static CONTEXT fault_context{};
    static EXCEPTION_POINTERS fault_pointers{&fault_record, &fault_context};
    if (request.kind == Kind::Exit)
        if (const Fault* fault = RecentFault())
        {
            fault_record = fault->record;
            fault_context = fault->context;
            exception.ThreadId = fault->thread_id;
            exception.ExceptionPointers = &fault_pointers;
        }
    // Small on purpose (no full heap): stacks, what they point at, threads and
    // modules. Nothing from the process parameters, whose command line holds
    // the account password.
    const auto type = static_cast<MINIDUMP_TYPE>(MiniDumpWithIndirectlyReferencedMemory | MiniDumpScanMemory |
        MiniDumpWithUnloadedModules | MiniDumpWithThreadInfo);
    const BOOL ok = g_write_dump(GetCurrentProcess(), GetCurrentProcessId(), file, type,
        exception.ExceptionPointers != nullptr ? &exception : nullptr, nullptr, nullptr);
    CloseHandle(file);
    if (!ok) DeleteFileW(path);
    return ok != FALSE;
}

void WriteReport(const Request& request)
{
    g_used = 0;
    // Opened here, not at Install(): the first btmod patch creates the table,
    // after the crash handler is already in.
    if (g_claims == nullptr) OpenClaims();
    SYSTEMTIME now{};
    GetLocalTime(&now);
    LoadModules();
    const CONTEXT& context = request.kind == Kind::Exit ? request.exit_context : *request.info->ContextRecord;
    AddHeader(request, now);
    AddException(request);
    AddRegisters(context);
    AddStack(context);
    AddMemory();
    AddSystem();
    AddBreadcrumbs();
    AddClaims();
    AddModules();

    wchar_t directory[MAX_PATH]{};
    if (!CrashDirectory(directory)) return;
    wchar_t stem[MAX_PATH]{};
    swprintf_s(stem, L"%s\\crash-%04u%02u%02u-%02u%02u%02u-%lu", directory, now.wYear, now.wMonth, now.wDay,
        now.wHour, now.wMinute, now.wSecond, GetCurrentProcessId());
    wchar_t text_path[MAX_PATH]{}, dump_path[MAX_PATH]{};
    swprintf_s(text_path, L"%s.txt", stem);
    swprintf_s(dump_path, L"%s.dmp", stem);
    WriteText(text_path);  // first: the text matters most if the dump hangs
    const bool dumped = WriteDump(dump_path, request);
    Add("\nminidump: %s\n", dumped ? "written beside this report" : "could not be written");
    WriteText(text_path);
    Prune(directory, L"crash-*.txt");
    Prune(directory, L"crash-*.dmp");
}

DWORD WINAPI Writer(void*)
{
    for (;;)
    {
        if (WaitForSingleObject(g_request_event, INFINITE) != WAIT_OBJECT_0) return 0;
        WriteReport(g_request);
        SetEvent(g_done_event);
    }
}

// Hands the crash to the writer thread and waits for the files. Only the
// first crash of the process is reported.
void Report(Kind kind, EXCEPTION_POINTERS* info, UINT exit_code, const char* exit_via, const CONTEXT* exit_context)
{
    if (g_reporting.exchange(true)) return;
    g_request.kind = kind;
    g_request.info = info;
    g_request.exit_code = exit_code;
    g_request.exit_via = exit_via;
    if (exit_context != nullptr) g_request.exit_context = *exit_context;
    g_request.thread_id = GetCurrentThreadId();
    SetEvent(g_request_event);
    WaitForSingleObject(g_done_event, 60000);
}

LONG WINAPI TopFilter(EXCEPTION_POINTERS* info)
{
    // Anything reaching the top-level filter ends the process, an uncaught
    // C++ throw included.
    Report(Kind::Exception, info, 0, nullptr, nullptr);
    return g_chained_filter != nullptr ? g_chained_filter(info) : EXCEPTION_CONTINUE_SEARCH;
}

LONG CALLBACK FirstChance(EXCEPTION_POINTERS* info)
{
    if (!IsBenign(static_cast<std::uint32_t>(info->ExceptionRecord->ExceptionCode)) && !g_reporting.load())
    {
        Fault& fault = g_faults[g_fault_next.fetch_add(1) % kFaults];
        fault.tick.store(0);
        fault.thread_id = GetCurrentThreadId();
        fault.record = *info->ExceptionRecord;
        fault.record.ExceptionRecord = nullptr;
        fault.context = *info->ContextRecord;
        fault.tick.store(GetTickCount64());
    }
    if (IsFatalFirstChance(static_cast<std::uint32_t>(info->ExceptionRecord->ExceptionCode)))
        Report(Kind::FirstChance, info, 0, nullptr, nullptr);
    return EXCEPTION_CONTINUE_SEARCH;
}

// Others (the CRT, a driver, the game) may install their own filter later:
// keep ours on top and call theirs after the report.
LPTOP_LEVEL_EXCEPTION_FILTER WINAPI SetFilterHook(LPTOP_LEVEL_EXCEPTION_FILTER filter)
{
    if (filter == &TopFilter) return g_set_filter_original(filter);
    LPTOP_LEVEL_EXCEPTION_FILTER previous = g_chained_filter;
    g_chained_filter = filter;
    return previous;
}

// return_address/return_slot: the hook's own, so the report starts at the
// code that called ExitProcess/TerminateProcess.
void ReportExit(UINT code, const char* via, void* return_address, void* return_slot)
{
    CONTEXT context{};
    RtlCaptureContext(&context);
    context.Eip = reinterpret_cast<DWORD>(return_address);
    context.Esp = reinterpret_cast<DWORD>(return_slot) + 4;
    Report(Kind::Exit, nullptr, code, via, &context);
}

// game1127 itself exits with 1 when the player quits (launcher.log of real
// sessions), so only other codes are reported.
bool IsAbnormalExitCode(UINT code)
{
    return code != 0 && code != 1;
}

void WINAPI ExitProcessHook(UINT code)
{
    if (IsAbnormalExitCode(code)) ReportExit(code, "ExitProcess", _ReturnAddress(), _AddressOfReturnAddress());
    g_exit_original(code);
}

BOOL WINAPI TerminateProcessHook(HANDLE process, UINT code)
{
    if (IsAbnormalExitCode(code) && (process == GetCurrentProcess() || GetProcessId(process) == GetCurrentProcessId()))
        ReportExit(code, "TerminateProcess", _ReturnAddress(), _AddressOfReturnAddress());
    return g_terminate_original(process, code);
}

void LogLine(const wchar_t* text)
{
    if (g_log != nullptr) g_log(text);
}

// Testing only, so every report path can be checked in a real client:
// BTMOD_CRASH_TEST=<kind>[:seconds] crashes after a delay (15 s), and a
// btmod-crash-test.request file beside game1127.dll holding <kind> crashes
// within 2 s (the file is deleted first; for clients started by a launcher,
// whose environment can't be set). Kinds: game (a fault inside game1127 on
// the game's main thread, like a real client crash), caught (a fault the
// code catches, then ExitProcess(-1), as the game does in a zone), oom (all
// address space taken; the game then crashes in its own way), av,
// overflow, throw, exit, heap.
#pragma optimize("", off)
#pragma warning(suppress : 4717)
int Recurse(volatile int depth)
{
    volatile char pad[512];
    pad[0] = static_cast<char>(depth);
    return Recurse(depth + 1) + pad[0];
}
#pragma optimize("", on)

// Sends the game's main thread into WindowMove (0x53dfcc) with EAX, the
// &{x,y} it reads first, pointing at 0x30: a read fault inside game1127 with
// the main thread's real stack under it.
void CrashGameThread()
{
    const HANDLE thread = OpenThread(THREAD_SUSPEND_RESUME | THREAD_GET_CONTEXT | THREAD_SET_CONTEXT, FALSE,
        g_main_thread);
    if (thread == nullptr || game::Base() == 0) return;
    SuspendThread(thread);
    CONTEXT context{};
    context.ContextFlags = CONTEXT_FULL;
    if (GetThreadContext(thread, &context))
    {
        context.Esp -= 4;
        *reinterpret_cast<DWORD*>(context.Esp) = context.Eip;
        context.Eip = static_cast<DWORD>(game::Address(WindowMove.va));
        context.Eax = 0x30;
        SetThreadContext(thread, &context);
    }
    ResumeThread(thread);
    CloseHandle(thread);
}

// What game1127 does with a fault in a zone: its own handler catches it
// and the process quits with exit code -1.
void CaughtThenExit()
{
    __try
    {
        *static_cast<volatile int*>(reinterpret_cast<int*>(0x40)) = 1;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        ExitProcess(0xFFFFFFFFU);
    }
}

// Takes every free block of address space (committed, so the system really
// gives it up) and leaves the game to fail on its own next allocation: the
// 32-bit client running out of memory, crash and all decided by the game.
void ExhaustAddressSpace()
{
    for (SIZE_T size = 256U << 20; size >= 64U * 1024U; size /= 2)
        while (VirtualAlloc(nullptr, size, MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE) != nullptr) {}
}

void Crash(const char* kind)
{
    if (std::strcmp(kind, "oom") == 0) ExhaustAddressSpace();
    if (std::strcmp(kind, "caught") == 0) CaughtThenExit();
    Breadcrumb(L"[crash] crash test firing");
    if (std::strcmp(kind, "game") == 0) CrashGameThread();
    if (std::strcmp(kind, "av") == 0) *static_cast<volatile int*>(reinterpret_cast<int*>(0x24)) = 1;
    if (std::strcmp(kind, "overflow") == 0) Recurse(0);
    if (std::strcmp(kind, "throw") == 0) throw 42;
    if (std::strcmp(kind, "exit") == 0) ExitProcess(3);
    // What the heap raises when it finds itself corrupted (a real double
    // free is not reliably caught by the low-fragmentation heap).
    if (std::strcmp(kind, "heap") == 0) RaiseException(0xC0000374U, EXCEPTION_NONCONTINUABLE, 0, nullptr);
}

DWORD WINAPI CrashTest(void*)
{
    char value[64]{};
    if (GetEnvironmentVariableA("BTMOD_CRASH_TEST", value, sizeof(value)) != 0)
    {
        char* colon = std::strchr(value, ':');
        const DWORD delay = colon != nullptr ? static_cast<DWORD>(std::atoi(colon + 1)) * 1000U : 15000U;
        if (colon != nullptr) *colon = 0;
        Sleep(delay);
        Crash(value);
        return 0;
    }
    wchar_t request[MAX_PATH]{};
    if (!CrashDirectory(request)) return 0;
    wchar_t* const name = std::wcsrchr(request, L'\\') + 1;  // replaces "crashes"
    wcscpy_s(name, MAX_PATH - (name - request), L"btmod-crash-test.request");
    for (;;)
    {
        Sleep(2000);
        const HANDLE file = CreateFileW(request, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_DELETE, nullptr,
            OPEN_EXISTING, 0, nullptr);
        if (file == INVALID_HANDLE_VALUE) continue;
        char kind[32]{};
        DWORD read = 0;
        ReadFile(file, kind, sizeof(kind) - 1, &read, nullptr);
        CloseHandle(file);
        DeleteFileW(request);
        for (char* end = kind + read; end > kind && (end[-1] == '\n' || end[-1] == '\r' || end[-1] == ' ');) *--end = 0;
        Crash(kind);
    }
}
}  // namespace

void Breadcrumb(const wchar_t* message)
{
    if (message == nullptr) return;
    // The first patch has made the claim table: map it now, while there is
    // address space for it (a crash out of memory might have none).
    if (g_claims == nullptr && std::wcsstr(message, L"applied") != nullptr) OpenClaims();
    // A patch logs through its DLL's log and btmod::Log, which adds the owner:
    // "[weather] x" right after "x" replaces it instead of doubling the line.
    unsigned next = g_breadcrumb_next.load();
    if (next > 0)
    {
        const wchar_t* previous = g_breadcrumbs[(next - 1) % kBreadcrumbs] + 9;  // past "hh:mm:ss "
        const wchar_t* owned = message[0] == L'[' ? std::wcsstr(message, L"] ") : nullptr;
        if (owned != nullptr && std::wcscmp(owned + 2, previous) == 0) g_breadcrumb_next.store(--next);
    }
    const unsigned slot = g_breadcrumb_next.fetch_add(1) % kBreadcrumbs;
    SYSTEMTIME now{};
    GetLocalTime(&now);
    swprintf_s(g_breadcrumbs[slot], L"%02u:%02u:%02u %.*s", now.wHour, now.wMinute, now.wSecond,
        kBreadcrumbLength - 12, message);
}

void NoteFeature(const char* name)
{
    while (g_features_lock.test_and_set(std::memory_order_acquire)) {}
    if (g_features[0] != 0) strcat_s(g_features, ", ");
    strcat_s(g_features, name);
    g_features_lock.clear(std::memory_order_release);
}

void Install(LogFunction log)
{
    if (g_installed.exchange(true)) return;
    g_log = log;
    g_main_thread = GetCurrentThreadId();
    g_request_event = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    g_done_event = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    const HANDLE writer = g_request_event != nullptr && g_done_event != nullptr
        ? CreateThread(nullptr, 256 * 1024, Writer, nullptr, 0, nullptr) : nullptr;
    if (writer == nullptr)
    {
        LogLine(L"[crash] could not start the report writer; crash reports are off.");
        return;
    }
    CloseHandle(writer);
    if (const HMODULE dbghelp = LoadLibraryW(L"dbghelp.dll"))
        g_write_dump = reinterpret_cast<MiniDumpWriteDumpFn>(GetProcAddress(dbghelp, "MiniDumpWriteDump"));
    g_wine_version = reinterpret_cast<const char* (*)()>(
        GetProcAddress(GetModuleHandleW(L"ntdll.dll"), "wine_get_version"));
    GetEnvironmentVariableW(L"USERPROFILE", g_profile, MAX_PATH);

    g_chained_filter = SetUnhandledExceptionFilter(&TopFilter);
    AddVectoredExceptionHandler(0, &FirstChance);

    const MH_STATUS status = MH_Initialize();
    bool hooked = status == MH_OK || status == MH_ERROR_ALREADY_INITIALIZED;
    const auto hook = [&hooked](const char* name, void* detour, void* original) {
        void* target{};
        hooked = hooked && MH_CreateHookApiEx(L"kernel32", name, detour, static_cast<void**>(original), &target) == MH_OK &&
            MH_EnableHook(target) == MH_OK;
    };
    hook("SetUnhandledExceptionFilter", reinterpret_cast<void*>(&SetFilterHook), &g_set_filter_original);
    hook("ExitProcess", reinterpret_cast<void*>(&ExitProcessHook), &g_exit_original);
    hook("TerminateProcess", reinterpret_cast<void*>(&TerminateProcessHook), &g_terminate_original);
    if (const HANDLE test = CreateThread(nullptr, 0, CrashTest, nullptr, 0, nullptr)) CloseHandle(test);
    LogLine(hooked ? L"[crash] crash reports on (crashes\\ beside game1127.dll)"
                   : L"[crash] crash reports on; exit tracking unavailable (MinHook)");
}
}  // namespace btmod::crash
