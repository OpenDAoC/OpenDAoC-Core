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

    const HMODULE local_kernel32 = GetModuleHandleW(L"kernel32.dll");
    const FARPROC local_load_library = local_kernel32 == nullptr
        ? nullptr
        : GetProcAddress(local_kernel32, "LoadLibraryW");
    if (local_load_library == nullptr)
    {
        std::wcerr << L"Could not resolve LoadLibraryW.\n";
        return false;
    }

    MEMORY_BASIC_INFORMATION owner_memory{};
    if (VirtualQuery(
            reinterpret_cast<const void*>(local_load_library),
            &owner_memory,
            sizeof(owner_memory)) == 0)
    {
        std::wcerr << L"Could not identify the LoadLibraryW owner module.\n";
        return false;
    }
    const auto local_owner = static_cast<HMODULE>(owner_memory.AllocationBase);
    std::wstring owner_path(32768, L'\0');
    const DWORD owner_length = GetModuleFileNameW(
        local_owner, owner_path.data(), static_cast<DWORD>(owner_path.size()));
    if (owner_length == 0 || owner_length >= owner_path.size())
    {
        std::wcerr << L"Could not read the LoadLibraryW owner path.\n";
        return false;
    }
    owner_path.resize(owner_length);
    const std::wstring owner_name = std::filesystem::path(owner_path).filename().wstring();
    const auto remote_owner = FindModule(process_id, owner_name.c_str());
    if (!remote_owner.has_value())
    {
        std::wcerr << L"Could not find " << owner_name << L" in the target.\n";
        return false;
    }

    const std::uintptr_t load_library_offset =
        reinterpret_cast<std::uintptr_t>(local_load_library) -
        reinterpret_cast<std::uintptr_t>(local_owner);
    const auto remote_load_library = reinterpret_cast<LPTHREAD_START_ROUTINE>(
        *remote_owner + load_library_offset);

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
