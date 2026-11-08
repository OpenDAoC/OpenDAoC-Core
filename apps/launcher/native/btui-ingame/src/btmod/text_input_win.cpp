#include "btmod/text_input.h"

#include "btmod/game.h"

#include <windows.h>

#include <atomic>
#include <chrono>
#include <mutex>
#include <vector>

namespace btmod::text_input
{
namespace
{
using Clock = std::chrono::steady_clock;
constexpr auto kIdleTimeout = std::chrono::seconds(20);
constexpr std::size_t kMaxText = 60;

struct Key
{
    DWORD vk{};
    DWORD scan{};
    bool shift{};
    bool ctrl{};
};

std::atomic<bool> g_capturing{false};
std::atomic<bool> g_hook_started{false};
std::mutex g_mutex;
std::vector<Key> g_keys;  // captured key downs, applied on the game thread
std::string g_text;
bool g_focused{};
Clock::time_point g_focus_at{};
Clock::time_point g_last_key{};

LRESULT CALLBACK LowLevelKeyboard(int code, WPARAM w_param, LPARAM l_param)
{
    if (code == HC_ACTION && g_capturing.load())
    {
        const auto* key = reinterpret_cast<const KBDLLHOOKSTRUCT*>(l_param);
        // Modifiers pass through so their state stays right everywhere.
        const DWORD vk = key->vkCode;
        const bool modifier = vk == VK_SHIFT || vk == VK_LSHIFT || vk == VK_RSHIFT ||
            vk == VK_CONTROL || vk == VK_LCONTROL || vk == VK_RCONTROL || vk == VK_MENU ||
            vk == VK_LMENU || vk == VK_RMENU || vk == VK_LWIN || vk == VK_RWIN;
        if (!modifier)
        {
            // Presses are captured; releases always pass, so a key held
            // when the box took focus is never left down in the game.
            if (w_param == WM_KEYDOWN || w_param == WM_SYSKEYDOWN)
            {
                std::scoped_lock lock(g_mutex);
                g_keys.push_back({vk, key->scanCode, (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0,
                    (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0});
                return 1;  // the game never sees it
            }
        }
    }
    return CallNextHookEx(nullptr, code, w_param, l_param);
}

DWORD WINAPI HookThread(void*)
{
    HMODULE module{};
    GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS |
            GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
        reinterpret_cast<LPCWSTR>(&LowLevelKeyboard), &module);
    HHOOK hook = SetWindowsHookExW(WH_KEYBOARD_LL, &LowLevelKeyboard, module, 0);
    if (hook == nullptr)
    {
        Log(L"text-input", L"low-level keyboard hook unavailable");
        return 1U;
    }
    MSG message{};
    while (GetMessageW(&message, nullptr, 0, 0) > 0)
    {
    }
    UnhookWindowsHookEx(hook);
    return 0U;
}

void EnsureHook()
{
    if (g_hook_started.exchange(true)) return;
    if (HANDLE thread = CreateThread(nullptr, 0, &HookThread, nullptr, 0, nullptr)) CloseHandle(thread);
}

// The character a key types on the current layout, or 0.
char Translate(const Key& key)
{
    BYTE state[256]{};
    if (key.shift) state[VK_SHIFT] = 0x80;
    wchar_t buffer[4]{};
    const int written = ToUnicodeEx(key.vk, key.scan, state, buffer, 4, 0x4, GetKeyboardLayout(0));
    if (written != 1) return 0;
    const wchar_t c = buffer[0];
    return c >= 0x20 && c < 0x7f ? static_cast<char>(c) : 0;
}
}  // namespace

void Focus(const std::string& text)
{
    EnsureHook();
    {
        std::scoped_lock lock(g_mutex);
        g_keys.clear();
    }
    g_text = text.substr(0, kMaxText);
    g_focused = true;
    g_focus_at = g_last_key = Clock::now();
    g_capturing = true;
}

void Blur()
{
    g_capturing = false;
    g_focused = false;
}

bool Focused()
{
    return g_focused;
}

const std::string& Text()
{
    return g_text;
}

double FocusedSeconds()
{
    return std::chrono::duration<double>(Clock::now() - g_focus_at).count();
}

Event Update(void* game_window)
{
    if (!g_focused) return Event::None;
    if (GetForegroundWindow() != static_cast<HWND>(game_window) || Clock::now() - g_last_key > kIdleTimeout)
    {
        Blur();
        return Event::Cancelled;
    }
    std::vector<Key> keys;
    {
        std::scoped_lock lock(g_mutex);
        keys.swap(g_keys);
    }
    Event event = Event::None;
    for (const Key& key : keys)
    {
        g_last_key = Clock::now();
        if (key.vk == VK_RETURN)
        {
            Blur();
            return Event::Submitted;
        }
        if (key.vk == VK_ESCAPE)
        {
            Blur();
            return Event::Cancelled;
        }
        if (key.vk == VK_BACK)
        {
            if (key.ctrl) g_text.clear();
            else if (!g_text.empty()) g_text.pop_back();
            event = Event::Changed;
            continue;
        }
        if (key.ctrl) continue;
        if (const char c = Translate(key); c != 0 && g_text.size() < kMaxText)
        {
            g_text += c;
            event = Event::Changed;
        }
    }
    return event;
}
}  // namespace btmod::text_input
