#include "btmod/chat.h"

#include "btmod/game1127_symbols.generated.h"
#include "btmod/patch.h"
#include "btmod/ui.h"

#include <windows.h>

#include <algorithm>
#include <cctype>
#include <cstring>
#include <map>

namespace btmod::chat
{
namespace
{
namespace sym = btmod::game1127::sym;

constexpr std::size_t kMaxLine = 255;

void* g_submit_original{};  // trampoline once hooked, the function before
std::map<std::string, CommandHandler> g_commands;
bool g_installed{};

std::string Lower(std::string text)
{
    for (char& c : text) c = static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
    return text;
}

std::string Trim(const std::string& text)
{
    const std::size_t start = text.find_first_not_of(" \t");
    if (start == std::string::npos) return {};
    const std::size_t end = text.find_last_not_of(" \t");
    return text.substr(start, end - start + 1);
}

// True when the line was a local command (handled; the game never sees it).
bool __cdecl HandleTypedLine(const char* line)
{
    if (line == nullptr || (line[0] != '/' && line[0] != '&')) return false;
    const std::string text(line, strnlen(line, kMaxLine));
    const std::size_t space = text.find(' ');
    const std::string name = Lower(text.substr(1, space == std::string::npos ? std::string::npos : space - 1));
    const auto found = g_commands.find(name);
    if (found == g_commands.end()) return false;
    const std::string arguments = space == std::string::npos ? std::string() : Trim(text.substr(space + 1));
    found->second(arguments);
    return true;
}

// Replaces ChatSubmitLine's entry: EDX holds the line, one stack argument
// (the mode) is the caller's to clean, ECX and EAX are not inputs.
__declspec(naked) void SubmitStub()
{
    __asm
    {
        push edx
        push edx
        call HandleTypedLine
        add esp, 4
        pop edx
        test al, al
        jnz handled
        jmp dword ptr [g_submit_original]
    handled:
        ret
    }
}

bool CallSubmit(void* function, const std::string& line)
{
    if (function == nullptr || line.empty() || line.size() > kMaxLine) return false;
    for (const char c : line)
        if (static_cast<unsigned char>(c) < 0x20) return false;
    // In the world only: pregame windows are not on the manager's XML list.
    if (!ui::FindWindowByName("compass")) return false;
    char buffer[kMaxLine + 1]{};
    std::memcpy(buffer, line.c_str(), line.size());
    char* text = buffer;
    __asm
    {
        push 2
        mov edx, text
        call function
        add esp, 4
    }
    return true;
}
}  // namespace

bool Install(LogFunction log)
{
    if (g_installed) return true;
    static Patcher patcher("chat", log);
    patcher.Hook(sym::ChatSubmitLine, &SubmitStub, &g_submit_original);
    if (!patcher.Commit())
    {
        // Without the hook, lines can still be sent; only local commands are off.
        g_submit_original = reinterpret_cast<void*>(game::Address(sym::ChatSubmitLine.va));
        return false;
    }
    g_installed = true;
    return true;
}

void RegisterCommand(const std::string& name, CommandHandler handler)
{
    g_commands[Lower(name)] = std::move(handler);
}

bool Submit(const std::string& line)
{
    void* function = g_submit_original;
    if (function == nullptr)
    {
        // Not hooked (yet): call the function itself, if it is the recorded code.
        std::uint8_t live[kMaxSignatureBytes]{};
        const std::uintptr_t address = game::Address(sym::ChatSubmitLine.va);
        if (!ReadBytes(address, live, sym::ChatSubmitLine.size) ||
            std::memcmp(live, sym::ChatSubmitLine.bytes, sym::ChatSubmitLine.size) != 0)
            return false;
        function = reinterpret_cast<void*>(address);
    }
    return CallSubmit(function, line);
}

bool SubmitAsTyped(const std::string& line)
{
    if (!g_installed) return Submit(line);
    return CallSubmit(reinterpret_cast<void*>(game::Address(sym::ChatSubmitLine.va)), line);
}

void Print(const std::string& text)
{
    if (text.empty()) return;
    std::uint8_t live[kMaxSignatureBytes]{};
    const std::uintptr_t address = game::Address(sym::ChatAddLine.va);
    if (!ReadBytes(address, live, sym::ChatAddLine.size) ||
        std::memcmp(live, sym::ChatAddLine.bytes, sym::ChatAddLine.size) != 0)
        return;
    char buffer[kMaxLine + 1]{};
    std::memcpy(buffer, text.c_str(), std::min(text.size(), kMaxLine));
    reinterpret_cast<sym::ChatAddLineFn>(address)(buffer, 0x12);
}
}  // namespace btmod::chat
