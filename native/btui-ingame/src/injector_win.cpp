#include <windows.h>
#include <tlhelp32.h>

#include <cstdint>
#include <filesystem>
#include <iostream>
#include <optional>
#include <string>

namespace
{
constexpr wchar_t kGameProcessName[] = L"game1127.dll";
constexpr wchar_t kBridgeDllName[] = L"btui_game_bridge.dll";

class UniqueHandle
{
public:
    explicit UniqueHandle(HANDLE handle = nullptr) : handle_(handle) {}
    ~UniqueHandle()
    {
        if (handle_ != nullptr && handle_ != INVALID_HANDLE_VALUE)
        {
            CloseHandle(handle_);
        }
    }
    UniqueHandle(const UniqueHandle&) = delete;
    UniqueHandle& operator=(const UniqueHandle&) = delete;
    HANDLE Get() const { return handle_; }
    explicit operator bool() const
    {
        return handle_ != nullptr && handle_ != INVALID_HANDLE_VALUE;
    }

private:
    HANDLE handle_{};
};

std::optional<DWORD> FindProcess()
{
    UniqueHandle snapshot(CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0));
    if (!snapshot) return std::nullopt;
    PROCESSENTRY32W entry{};
    entry.dwSize = sizeof(entry);
    if (!Process32FirstW(snapshot.Get(), &entry)) return std::nullopt;
    do
    {
        if (_wcsicmp(entry.szExeFile, kGameProcessName) == 0)
        {
            return entry.th32ProcessID;
        }
    } while (Process32NextW(snapshot.Get(), &entry));
    return std::nullopt;
}
std::optional<std::uintptr_t> FindModule(DWORD process_id, const wchar_t* module_name)
{
    UniqueHandle snapshot(CreateToolhelp32Snapshot(
        TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32, process_id));
    if (!snapshot) return std::nullopt;
    MODULEENTRY32W entry{};
    entry.dwSize = sizeof(entry);
    if (!Module32FirstW(snapshot.Get(), &entry)) return std::nullopt;
    do
    {
        if (_wcsicmp(entry.szModule, module_name) == 0)
        {
            return reinterpret_cast<std::uintptr_t>(entry.modBaseAddr);
        }
    } while (Module32NextW(snapshot.Get(), &entry));
    return std::nullopt;
}

bool RunningUnderWine()
{
    const HMODULE ntdll = GetModuleHandleW(L"ntdll.dll");
    return ntdll != nullptr && GetProcAddress(ntdll, "wine_get_version") != nullptr;
}

struct WindowSearch
{
    DWORD process_id{};
    HWND window{};
    DWORD thread_id{};
};

BOOL CALLBACK FindWindowCallback(HWND window, LPARAM parameter)
{
    auto& search = *reinterpret_cast<WindowSearch*>(parameter);
    DWORD process_id = 0;
    const DWORD thread_id = GetWindowThreadProcessId(window, &process_id);
    if (process_id != search.process_id || thread_id == 0U) return TRUE;
    search.window = window;
    search.thread_id = thread_id;
    return FALSE;
}

std::optional<WindowSearch> FindGameWindow(DWORD process_id)
{
    WindowSearch search{.process_id = process_id};
    EnumWindows(FindWindowCallback, reinterpret_cast<LPARAM>(&search));
    if (search.window == nullptr) return std::nullopt;
    return search;
}

bool InjectWithWindowsHook(DWORD process_id, const std::filesystem::path& dll_path)
{
    std::optional<WindowSearch> target;
    const ULONGLONG deadline = GetTickCount64() + 15000U;
    while (!target && GetTickCount64() < deadline)
    {
        target = FindGameWindow(process_id);
        if (!target) Sleep(100);
    }
    if (!target)
    {
        std::wcerr << L"Could not find the DAoC window for Wine hook injection.\n";
        return false;
    }

    HMODULE bridge = LoadLibraryW(dll_path.c_str());
    if (bridge == nullptr)
    {
        std::wcerr << L"Could not load the BTUI bridge in the injector: "
                   << GetLastError() << L".\n";
        return false;
    }
    auto hook_proc = reinterpret_cast<HOOKPROC>(
        GetProcAddress(bridge, "BtuiWineHookProc"));
    if (hook_proc == nullptr)
    {
        hook_proc = reinterpret_cast<HOOKPROC>(
            GetProcAddress(bridge, "_BtuiWineHookProc@12"));
    }
    if (hook_proc == nullptr)
    {
        std::wcerr << L"The BTUI bridge does not export its Wine hook procedure.\n";
        FreeLibrary(bridge);
        return false;
    }

    const HHOOK hook = SetWindowsHookExW(
        WH_GETMESSAGE, hook_proc, bridge, target->thread_id);
    if (hook == nullptr)
    {
        std::wcerr << L"SetWindowsHookExW failed with error " << GetLastError() << L".\n";
        FreeLibrary(bridge);
        return false;
    }

    bool loaded = false;
    const ULONGLONG load_deadline = GetTickCount64() + 5000U;
    while (GetTickCount64() < load_deadline)
    {
        PostMessageW(target->window, WM_NULL, 0, 0);
        if (FindModule(process_id, kBridgeDllName).has_value())
        {
            // Allow the hook callback to pin the module before unhooking it.
            Sleep(100);
            loaded = true;
            break;
        }
        Sleep(50);
    }
    UnhookWindowsHookEx(hook);
    FreeLibrary(bridge);
    if (!loaded)
    {
        std::wcerr << L"Wine did not load the BTUI bridge through the game window hook.\n";
    }
    return loaded;
}

struct ExportLocation
{
    std::wstring module_name;
    std::uintptr_t rva{};
};

std::optional<ExportLocation> ResolveExportLocation(
    std::wstring module_name, const std::string& export_name, unsigned depth = 0)
{
    if (depth > 8U) return std::nullopt;
    HMODULE module = GetModuleHandleW(module_name.c_str());
    if (module == nullptr) module = LoadLibraryW(module_name.c_str());
    if (module == nullptr) return std::nullopt;

    const auto base = reinterpret_cast<const std::uint8_t*>(module);
    const auto dos = reinterpret_cast<const IMAGE_DOS_HEADER*>(base);
    if (dos->e_magic != IMAGE_DOS_SIGNATURE) return std::nullopt;
    const auto nt = reinterpret_cast<const IMAGE_NT_HEADERS*>(base + dos->e_lfanew);
    if (nt->Signature != IMAGE_NT_SIGNATURE) return std::nullopt;
    const IMAGE_DATA_DIRECTORY directory =
        nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_EXPORT];
    if (directory.VirtualAddress == 0U || directory.Size == 0U) return std::nullopt;
    const auto exports = reinterpret_cast<const IMAGE_EXPORT_DIRECTORY*>(
        base + directory.VirtualAddress);
    const auto names = reinterpret_cast<const DWORD*>(base + exports->AddressOfNames);
    const auto ordinals = reinterpret_cast<const WORD*>(base + exports->AddressOfNameOrdinals);
    const auto functions = reinterpret_cast<const DWORD*>(base + exports->AddressOfFunctions);
    for (DWORD index = 0; index < exports->NumberOfNames; ++index)
    {
        const char* name = reinterpret_cast<const char*>(base + names[index]);
        if (export_name != name) continue;
        const DWORD rva = functions[ordinals[index]];
        const DWORD export_end = directory.VirtualAddress + directory.Size;
        if (rva < directory.VirtualAddress || rva >= export_end)
        {
            return ExportLocation{std::move(module_name), rva};
        }

        const std::string forwarder(reinterpret_cast<const char*>(base + rva));
        const std::size_t separator = forwarder.find('.');
        if (separator == std::string::npos) return std::nullopt;
        std::wstring forwarded_module(
            forwarder.begin(), forwarder.begin() + static_cast<std::ptrdiff_t>(separator));
        if (forwarded_module.find(L'.') == std::wstring::npos)
            forwarded_module += L".dll";
        return ResolveExportLocation(
            std::move(forwarded_module), forwarder.substr(separator + 1U), depth + 1U);
    }
    return std::nullopt;
}

std::filesystem::path DefaultBridgePath()
{
    std::wstring executable_path(32768, L'\0');
    const DWORD length = GetModuleFileNameW(
        nullptr, executable_path.data(), static_cast<DWORD>(executable_path.size()));
    executable_path.resize(length);
    return std::filesystem::path(executable_path).parent_path() / kBridgeDllName;
}

bool Inject(DWORD process_id, const std::filesystem::path& dll_path)
{
    if (FindModule(process_id, kBridgeDllName).has_value())
    {
        std::wcout << L"BTUI game bridge is already loaded in PID " << process_id << L".\n";
        return true;
    }

    if (RunningUnderWine())
    {
        std::wcout << L"Using Wine-safe window-hook injection.\n";
        return InjectWithWindowsHook(process_id, dll_path);
    }

    const auto load_library = ResolveExportLocation(L"kernel32.dll", "LoadLibraryW");
    if (!load_library.has_value())
    {
        std::wcerr << L"Could not resolve the PE export for LoadLibraryW.\n";
        return false;
    }
    const auto remote_owner = FindModule(process_id, load_library->module_name.c_str());
    if (!remote_owner.has_value())
    {
        std::wcerr << L"Could not find " << load_library->module_name << L" in the target.\n";
        return false;
    }
    const auto remote_load_library = reinterpret_cast<LPTHREAD_START_ROUTINE>(
        *remote_owner + load_library->rva);

    UniqueHandle process(OpenProcess(
        PROCESS_CREATE_THREAD | PROCESS_QUERY_INFORMATION | PROCESS_VM_OPERATION |
            PROCESS_VM_WRITE | PROCESS_VM_READ,
        FALSE,
        process_id));
    if (!process)
    {
        std::wcerr << L"OpenProcess failed with error " << GetLastError() << L".\n";
        return false;
    }

    const std::wstring path_text = dll_path.wstring();
    const SIZE_T bytes = (path_text.size() + 1U) * sizeof(wchar_t);
    void* remote_path = VirtualAllocEx(
        process.Get(), nullptr, bytes, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
    if (remote_path == nullptr)
    {
        std::wcerr << L"VirtualAllocEx failed with error " << GetLastError() << L".\n";
        return false;
    }

    SIZE_T written = 0;
    if (!WriteProcessMemory(
            process.Get(), remote_path, path_text.c_str(), bytes, &written) || written != bytes)
    {
        std::wcerr << L"WriteProcessMemory failed with error " << GetLastError() << L".\n";
        VirtualFreeEx(process.Get(), remote_path, 0, MEM_RELEASE);
        return false;
    }

    UniqueHandle thread(CreateRemoteThread(
        process.Get(), nullptr, 0, remote_load_library, remote_path, 0, nullptr));
    if (!thread)
    {
        std::wcerr << L"CreateRemoteThread failed with error " << GetLastError() << L".\n";
        VirtualFreeEx(process.Get(), remote_path, 0, MEM_RELEASE);
        return false;
    }

    const DWORD wait = WaitForSingleObject(thread.Get(), 15000);
    DWORD load_result = 0;
    const bool loaded = wait == WAIT_OBJECT_0 &&
        GetExitCodeThread(thread.Get(), &load_result) && load_result != 0;
    VirtualFreeEx(process.Get(), remote_path, 0, MEM_RELEASE);
    if (!loaded)
    {
        std::wcerr << L"LoadLibraryW did not load the BTUI bridge.\n";
    }
    return loaded;
}
} // namespace

int wmain(int argc, wchar_t* argv[])
{
    const std::filesystem::path bridge_path = std::filesystem::absolute(
        argc >= 2 ? std::filesystem::path(argv[1]) : DefaultBridgePath());
    if (!std::filesystem::is_regular_file(bridge_path))
    {
        std::wcerr << L"BTUI bridge not found: " << bridge_path << L"\n";
        return 1;
    }
    const std::optional<DWORD> process_id = FindProcess();
    if (!process_id.has_value())
    {
        std::wcerr << L"game1127.dll is not running.\n";
        return 2;
    }
    if (!Inject(*process_id, bridge_path))
    {
        return 3;
    }
    std::wcout << L"BTUI game bridge injected into PID " << *process_id << L".\n";
    return 0;
}
