// Quick-chat wheel configuration: parsing btmod-quickchat.txt. Portable so it
// is unit tested off Windows.
//
//   # comment
//   key = oem3                 (the key held to open the wheel)
//   [Callouts]                 (a page; up to 8 slots, clockwise from the top)
//   Incoming! = /g Incoming!   (label = line run as if typed)
#pragma once

#include <cctype>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <sstream>
#include <string>
#include <string_view>
#include <vector>

namespace btmod::quickchat
{
inline constexpr std::size_t kMaxSlots = 8;
inline constexpr std::size_t kMaxLabel = 24;
inline constexpr std::size_t kMaxLine = 200;

struct Slot
{
    std::string label;
    std::string line;
};

struct Page
{
    std::string name;
    std::vector<Slot> slots;
};

// The key left of 1 (` on US, ` and the broken bar on UK, ^ on German...).
// Resolved from its scan code at run time, because its virtual-key code
// differs between layouts (VK_OEM_3 on US, VK_OEM_8 on UK).
inline constexpr int kGraveKey = 0x10029;

// "key = off": the wheel never opens.
inline constexpr int kKeyOff = -1;

struct Config
{
    // Opt-in: only "enabled = on" turns the wheel on.
    bool enabled{false};
    int key{kGraveKey};
    std::string key_name{"grave"};
    std::vector<Page> pages;
    std::vector<std::string> warnings;
};

inline std::string Trim(std::string_view text)
{
    std::size_t start = 0;
    std::size_t end = text.size();
    while (start < end && std::isspace(static_cast<unsigned char>(text[start]))) ++start;
    while (end > start && std::isspace(static_cast<unsigned char>(text[end - 1]))) --end;
    return std::string(text.substr(start, end - start));
}

inline std::string Lower(std::string text)
{
    for (char& c : text) c = static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
    return text;
}

// Virtual-key code for a key name, 0 if unknown.
inline int KeyFromName(const std::string& raw)
{
    const std::string name = Lower(Trim(raw));
    if (name.size() == 1 && std::isalnum(static_cast<unsigned char>(name[0])))
        return std::toupper(static_cast<unsigned char>(name[0]));
    if (name.size() >= 2 && name[0] == 'f')
    {
        int number = 0;
        for (std::size_t i = 1; i < name.size(); ++i)
        {
            if (!std::isdigit(static_cast<unsigned char>(name[i]))) { number = 0; break; }
            number = number * 10 + (name[i] - '0');
        }
        if (number >= 1 && number <= 12) return 0x70 + number - 1;  // VK_F1..VK_F12
    }
    struct Named { const char* name; int key; };
    static constexpr Named kNames[] = {
        {"off", kKeyOff}, {"none", kKeyOff}, {"grave", kGraveKey}, {"oem3", kGraveKey}, {"tilde", kGraveKey},
        {"backtick", kGraveKey}, {"oem8", 0xDF}, {"mouse3", 0x04},
        {"middlemouse", 0x04}, {"mouse4", 0x05}, {"mouse5", 0x06}, {"capslock", 0x14},
        {"tab", 0x09}, {"alt", 0x12}, {"lalt", 0xA4}, {"ralt", 0xA5}, {"space", 0x20},
        {"oem1", 0xBA}, {"oem2", 0xBF}, {"oem4", 0xDB}, {"oem5", 0xDC}, {"oem6", 0xDD},
        {"oem7", 0xDE}, {"insert", 0x2D}, {"home", 0x24}, {"end", 0x23},
        {"pageup", 0x21}, {"pagedown", 0x22}, {"numpad0", 0x60}};
    for (const Named& named : kNames)
        if (name == named.name) return named.key;
    return 0;
}

inline Config Parse(std::string_view text)
{
    Config config;
    std::istringstream in{std::string(text)};
    std::string raw;
    int number = 0;
    while (std::getline(in, raw))
    {
        ++number;
        const std::string where = "line " + std::to_string(number) + ": ";
        std::string line = Trim(raw);
        if (line.empty() || line[0] == '#' || line[0] == ';') continue;
        if (line.front() == '[')
        {
            const std::size_t close = line.find(']');
            const std::string name = Trim(line.substr(1, close == std::string::npos ? std::string::npos : close - 1));
            config.pages.push_back({name.empty() ? "Page " + std::to_string(config.pages.size() + 1) : name, {}});
            continue;
        }
        const std::size_t equals = line.find('=');
        if (equals == std::string::npos)
        {
            config.warnings.push_back(where + "expected 'label = line'");
            continue;
        }
        std::string label = Trim(std::string_view(line).substr(0, equals));
        std::string value = Trim(std::string_view(line).substr(equals + 1));
        if (config.pages.empty() && Lower(label) == "enabled")
        {
            if (const std::size_t hash = value.find('#'); hash != std::string::npos) value = Trim(value.substr(0, hash));
            const std::string flag = Lower(value);
            config.enabled = flag == "on" || flag == "yes" || flag == "true" || flag == "1";
            continue;
        }
        if (config.pages.empty() && Lower(label) == "key")
        {
            // Strip a trailing comment.
            if (const std::size_t hash = value.find('#'); hash != std::string::npos) value = Trim(value.substr(0, hash));
            if (const int key = KeyFromName(value))
            {
                config.key = key;
                config.key_name = Lower(value);
            }
            else
            {
                config.warnings.push_back(where + "unknown key '" + value + "'");
            }
            continue;
        }
        if (config.pages.empty()) config.pages.push_back({"Quick chat", {}});
        Page& page = config.pages.back();
        if (label.empty() || value.empty())
        {
            config.warnings.push_back(where + "empty label or line");
            continue;
        }
        if (page.slots.size() >= kMaxSlots)
        {
            config.warnings.push_back(where + "page '" + page.name + "' already has 8 slots");
            continue;
        }
        // Lines are typed text: one line, no control characters.
        bool clean = true;
        for (const char c : value)
            if (static_cast<unsigned char>(c) < 0x20) clean = false;
        if (!clean || value.size() > kMaxLine)
        {
            config.warnings.push_back(where + "line too long or has control characters");
            continue;
        }
        if (label.size() > kMaxLabel) label = label.substr(0, kMaxLabel);
        page.slots.push_back({label, value});
    }
    // Pages without slots are dropped.
    std::vector<Page> kept;
    for (Page& page : config.pages)
        if (!page.slots.empty()) kept.push_back(std::move(page));
    config.pages = std::move(kept);
    return config;
}

// Slot under a pointer offset from the wheel centre (screen y grows down),
// slot 0 at the top and the rest clockwise; -1 inside the dead zone.
inline int SlotAt(float dx, float dy, std::size_t slot_count, float dead_zone)
{
    if (slot_count == 0 || dx * dx + dy * dy < dead_zone * dead_zone) return -1;
    constexpr float kTau = 6.28318530718f;
    // Clockwise angle from straight up, in [0, tau).
    float angle = std::atan2(dx, -dy);
    if (angle < 0.0f) angle += kTau;
    const float slice = kTau / static_cast<float>(slot_count);
    return static_cast<int>((angle + slice * 0.5f) / slice) % static_cast<int>(slot_count);
}

inline constexpr char kDefaultFile[] = R"(# btmod quick-chat wheel
# Off unless "enabled = on" below.
# Hold the key, flick the mouse toward a slot and let go: the slot's line runs
# as if you had typed it. Let go in the middle to cancel. Scroll the mouse wheel
# while it is open to switch page.
#
# key: off (no wheel), grave (the key left of 1, on any layout), a-z, 0-9, f1-f12,
#      mouse3 (middle), mouse4, mouse5,
#      capslock, tab, alt, space, insert, home, end, pageup, pagedown
# Pages: [Name], then up to 8 "Label = line", clockwise from the top.
# Lines: /g group, /s say, /gu guild, /as alliance, emotes like /wave.

enabled = off
key = grave

[Callouts]
Incoming! = /g Incoming!
Need heals = /g Need heals!
Stick to me = /g Stick to me!
On my way = /g On my way!
Pull back = /g Pull back, regroup!
Need power = /g Low on power!
Help! = /g Help me!
Ready = /g Ready!

[Emotes]
Wave = /wave
Cheer = /cheer
Bow = /bow
Victory = /victory
Laugh = /laugh
Salute = /salute
Dance = /dance
Taunt = /taunt

[Banter]
Good fight = /s Good fight!
Thanks! = /g Thanks!
Sorry! = /g Sorry!
gg = /s gg
Follow me = /g Follow me!
Rez please = /g Rez please!
AFK 2 min = /g Back in 2 minutes.
lol = /g lol
)";
}  // namespace btmod::quickchat
