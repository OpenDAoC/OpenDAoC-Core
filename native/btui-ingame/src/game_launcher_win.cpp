#include <windows.h>

#include <array>
#include <cstdint>
#include <iostream>
#include <string>
#include <vector>

namespace {
std::wstring quote(const std::wstring& value) {
    if (value.find_first_of(L" \t\"") == std::wstring::npos) return value;
    std::wstring result = L"\"";
    std::size_t slashes = 0;
    for (const wchar_t ch : value) {
        if (ch == L'\\') {
            ++slashes;
        } else if (ch == L'"') {
            result.append(slashes * 2 + 1, L'\\');
            result.push_back(ch);
            slashes = 0;
        } else {
            result.append(slashes, L'\\');
            slashes = 0;
            result.push_back(ch);
        }
    }
    result.append(slashes * 2, L'\\');
    result.push_back(L'"');
    return result;
}

bool matches(const std::uint8_t* bytes, bool patched) {
    constexpr std::array<int, 27> signature = {
        80, 199, 5, -1, -1, -1, -1, 2, 0, 0, 0, 232, -1, -1,
        -1, -1, 89, 199, 5, -1, -1, -1, -1, 3, 0, 0, 0};
    for (std::size_t i = 0; i < signature.size(); ++i) {
        if (patched && (i == 7 || i == 23)) {
            if (bytes[i] != 1) return false;
            continue;
        }
        if (signature[i] >= 0 &&
            bytes[i] != static_cast<std::uint8_t>(signature[i])) return false;
    }
    return true;
}

bool patch_startup(HANDLE process) {
    constexpr std::uintptr_t start = 0x40f000;
    constexpr std::size_t length = 0x5000;
    std::vector<std::uint8_t> memory(length);
    SIZE_T read = 0;
    if (!ReadProcessMemory(process, reinterpret_cast<void*>(start),
                           memory.data(), memory.size(), &read)) return false;

    std::vector<std::uintptr_t> matches_found;
    for (std::size_t i = 0; i + 27 <= read; ++i) {
        if (matches(memory.data() + i, false)) matches_found.push_back(start + i);
    }
    if (matches_found.empty()) {
        for (std::size_t i = 0; i + 27 <= read; ++i) {
            if (matches(memory.data() + i, true)) matches_found.push_back(start + i);
        }
        if (matches_found.size() == 1) return true;
    }
    if (matches_found.size() != 1) return false;

    for (const std::uintptr_t offset : {matches_found[0] + 7,
                                        matches_found[0] + 23}) {
        DWORD old_protection = 0;
        auto* address = reinterpret_cast<void*>(offset);
        if (!VirtualProtectEx(process, address, 1, PAGE_EXECUTE_READWRITE,
                              &old_protection)) return false;
        const std::uint8_t enabled = 1;
        SIZE_T written = 0;
        const bool ok = WriteProcessMemory(process, address, &enabled, 1,
                                           &written) &&
                        written == 1;
        DWORD ignored = 0;
        VirtualProtectEx(process, address, 1, old_protection, &ignored);
        if (!ok) return false;
    }
    FlushInstructionCache(process, nullptr, 0);
    return true;
}
}  // namespace

int wmain(int argc, wchar_t** argv) {
    if (argc < 2) {
        std::wcerr << L"Usage: btui_game_launcher.exe <game> [arguments...]\n";
        return 64;
    }
    std::wstring command_line;
    for (int i = 1; i < argc; ++i) {
        if (!command_line.empty()) command_line.push_back(L' ');
        command_line += quote(argv[i]);
    }
    std::vector<wchar_t> mutable_command(command_line.begin(),
                                         command_line.end());
    mutable_command.push_back(L'\0');

    std::wstring working_directory = argv[1];
    const auto separator = working_directory.find_last_of(L"\\/");
    working_directory =
        separator == std::wstring::npos ? L"." : working_directory.substr(0, separator);

    STARTUPINFOW startup{};
    startup.cb = sizeof(startup);
    PROCESS_INFORMATION child{};
    if (!CreateProcessW(argv[1], mutable_command.data(), nullptr, nullptr, FALSE,
                        CREATE_SUSPENDED, nullptr, working_directory.c_str(),
                        &startup, &child)) {
        std::wcerr << L"CreateProcessW failed: " << GetLastError() << L"\n";
        return 1;
    }
    if (!patch_startup(child.hProcess)) {
        std::wcerr << L"Failed to apply the DAoC startup patch.\n";
        TerminateProcess(child.hProcess, 2);
        CloseHandle(child.hThread);
        CloseHandle(child.hProcess);
        return 2;
    }
    std::wcout << L"BT_GAME_PID=" << child.dwProcessId << std::endl;
    if (ResumeThread(child.hThread) == static_cast<DWORD>(-1)) {
        TerminateProcess(child.hProcess, 3);
        CloseHandle(child.hThread);
        CloseHandle(child.hProcess);
        return 3;
    }
    CloseHandle(child.hThread);
    WaitForSingleObject(child.hProcess, INFINITE);
    DWORD exit_code = 1;
    GetExitCodeProcess(child.hProcess, &exit_code);
    CloseHandle(child.hProcess);
    return static_cast<int>(exit_code);
}
