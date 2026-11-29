// btmod weather effects (see btmod/weather.h and docs/runtime-weather.md).
//
// Game thread, at the native UI's scene begin (UiSceneBeginCall):
//   read the sky objects, ease the storm amounts, schedule lightning and
//   thunder, snapshot the world's view and projection, then record a tagged
//   SetClipPlane. The world is drawn by then and its depth buffer is bound.
// Device thread (d3d_queue's worker, or the game thread without it), at the tag:
//   own scene, state block around it: storm gloom and haze sheets, rain streaks
//   or snow flakes, the bolt and the flash.
#include "btmod/weather.h"

#include "btmod/chat.h"
#include "btmod/d3d_queue.h"
#include "btmod/game1127_symbols.generated.h"
#include "btmod/monster_corpse.h"
#include "btmod/patch.h"
#include "btmod/water.h"

#include <windows.h>

#include <d3d9.h>
#include <d3dcompiler.h>
#include "weather_shaders.generated.h"

#include <algorithm>
#include <array>
#include <cctype>
#include <atomic>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <filesystem>
#include <mutex>
#include <fstream>
#include <sstream>
#include <string>
#include <vector>

namespace btmod::weather
{
namespace
{
namespace sym = game1127::sym;

constexpr wchar_t kSettingsFile[] = L"btmod-weather.txt";
constexpr int kSlots = 4;
constexpr int kMaxRain = 12000;
// Under a roof, no rain or snow drawn this close (the room); see DrawRain.
constexpr float kIndoorClear = 550.0f;
constexpr int kMaxSnow = 9000;
constexpr int kMaxBoltPoints = 96;
constexpr float kPi = 3.14159265f;

// Weather is an environmental sound source. Its fixed internal mix is scaled
// by the game's native Ambient Sounds setting in GameSoundLevel().
constexpr float kWeatherVolume = 0.35f;
constexpr float kWeatherRainVolume = 1.0f;
constexpr float kWeatherRoofVolume = 1.0f;
constexpr float kWeatherWindVolume = 1.0f;
constexpr float kWeatherThunderVolume = 1.0f;

// GameSound (1.127): +0x2c is Ambient Sounds; +0x34 is Ambient Music.
// Keep these named instead of using bare offsets at the read site.
constexpr std::uintptr_t kGameSoundDriverUpOffset = 0x00;
constexpr std::uintptr_t kGameSoundFocusVolumeOffset = 0x10;
constexpr std::uintptr_t kGameSoundAmbientSoundsEnabledOffset = 0x04;
constexpr std::uintptr_t kGameSoundAmbientSoundsVolumeOffset = 0x2c;

// Sky object layout (0x58e6xx, 0x598252, 0x5982e1).
constexpr std::uintptr_t kSkyWeatherOn = 0x2c;
constexpr std::uintptr_t kSkyIntensity = 0x3c;
constexpr std::uintptr_t kSkyClimate = 0x48;
constexpr std::uintptr_t kSkyStorm = 0x1a2c;
constexpr std::uintptr_t kSkyFog = 0x1a34;
constexpr std::uintptr_t kSkyRain = 0x1a38;
constexpr std::uintptr_t kSkySnow = 0x1a3c;

enum class Preview
{
    kOff,
    kRain,
    kStorm,
    kSnow,
    kBlizzard,
    kFog,
};

struct Settings
{
    bool enabled{true};
    float rain{1.0f};
    float snow{1.0f};
    // Snow at all: off = no falling or settled snow (btmod's or the game's own),
    // no snowy trees. The launcher's Snow setting writes it; /snow overrides it
    // for the session.
    bool snow_enabled{true};
    float haze{1.0f};
    bool lightning{true};
    // Volumetric fog: drifting, lying in low ground, lit by the sun.
    float fog{1.0f};    // in the server's fog and storms
    float mist{0.12f};  // always, outdoors: a light haze
    float shafts{1.0f}; // sun shafts through it
    float wet{1.0f};    // ground darkens and shines in rain, dries after
    float cover{1.0f};  // snow settles on the ground, melts after
    bool figures{true}; // keep figures (characters) clear of settled snow and wet
    // No settled snow under roofs, eaves and lintels (the roof map).
    bool shelter{true};
    bool blend_depth{true};  // depth for draws that write none (zone-border terrain)
    bool effects{true};      // spell effects laid over the weather, as with no weather
    // Settled snow blue in the shade, from the frame's own light: off, as dark
    // characters near the camera still shaded the snow around them.
    bool snow_shade{false};
    // Rain and snow moved by a vertex shader (off: built on the CPU, as before).
    bool gpu_particles{true};
    // quality low: for old GPUs. Cheaper ground and fog shaders (no wide
    // normals, wall patches or splashes, no fog noise) and no sun shafts.
    bool low{false};
    int debug_normals{};  // 6 roof-map coverage (red)
    bool debug{};       // log the amounts, sun and sound every 5 s
    Preview preview{Preview::kOff};
};

struct Bolt
{
    // Segments as point pairs (a, b), world space.
    float points[kMaxBoltPoints][3]{};
    float widths[kMaxBoltPoints / 2]{};
    int count{};
    float brightness{};
    float distance{};  // of its foot, from the eye when it struck
};

// Everything the device thread needs for one frame.
struct Frame
{
    D3DMATRIX view{};
    D3DMATRIX projection{};
    float dt{};
    float time{};
    float rain{};  // 0..1.2 after the player's multiplier
    float snow{};
    float rain_haze{};
    float snow_haze{};
    float gloom{};
    float flash{};
    float fog[3]{};
    float wind[2]{};
    float storm_wind{};
    float fog_density{};  // fog thickness, 0..~1.5
    float fog_haze{};      // even haze, extinction per unit
    float fog_floor{};     // banks: extinction per unit at the fog's floor
    float fog_falloff{};   // 1 / the banks' scale height
    float fog_noise{};     // how much the noise breaks the banks up
    float fog_rgb[3]{};    // the fog's colour
    float shafts{};
    float wet{};     // how wet the ground is, 0..~1.2
    float splash{};  // rain hitting the ground, 0..1
    float snow_cover{};  // snow settled on the ground, 0..1
    bool plates{};       // name plates marked in the stencil (see d3d_queue::SetPlateMarks)
    bool effects{};      // spell effects drawn to the effect layers (see d3d_queue::SetEffectMarks)
    float indoor{};  // 0 outdoors .. 1 under a roof
    bool shelter{};  // weather here, and the roof map kept for it (settings: shelter)
    float sun[3]{};  // toward the sun
    float sun_colour[3]{};
    bool have_sun{};
    bool figure_marks{};  // figures were marked in the stencil this frame
    bool depth_only{};    // no weather: keep the readable depth for the water, draw nothing
    // The world wrote depth into the readable surface since its last clear
    // (d3d_queue::WorldDepthDrawn); depth_elsewhere: world draws into another.
    bool world_depth{true};
    std::uint32_t depth_elsewhere{};
    Bolt bolt;
};

LogFunction g_log{};
Settings g_settings;
std::filesystem::file_time_type g_settings_time{};
ULONGLONG g_next_settings_check{};
const void* g_ui_scene_begin{};  // the original callee, live
// The game's own snowfall (round soft particles) is hidden while btmod draws
// its flakes: with btmod's climate 20 both fell at once, and the game's read
// as blurry orbs. Only while btmod's passes really draw (a client without the
// D3D worker keeps the game's snow rather than none).
const void* g_game_snow_amount{};  // the game's snowfall setter 0x598126, live
volatile bool g_hide_game_snow{};
// /snow on|off for this session (-1: follow snow-enabled in btmod-weather.txt).
std::atomic<int> g_snow_session{-1};
// The server's weather_snow_enabled is off (weather packet trailer): no snow,
// whatever this player's own setting or /snow says.
std::atomic<bool> g_server_snow_off{};
std::atomic<int> g_drawn_since_ui{};
Frame g_frames[kSlots];
int g_slot{};
LARGE_INTEGER g_frequency{};
double g_snow_build_us{};  // debug log: DrawSnow time spent building vertices
LONGLONG g_last_tick{};
double g_clock{};

// Eased amounts (game thread).
float g_rain{};
float g_snow{};
float g_storm{};
float g_wet{};  // the ground: wets in rain over ~25 s, dries over ~2 min
float g_snow_cover{};  // settles in snow over ~1 min, melts over ~4 min
// The roof map: what is overhead around the player, from the client's own
// line of sight (game thread), for settled snow to leave covered ground bare.
// A grid of kRoofGrid x kRoofGrid cells of kRoofCell units; per cell the height
// (up is -z, so -z) of the first thing a vertical ray from above meets: the
// ground itself in the open, a roof or an eave over a floor.
constexpr int kRoofGrid = 48;
constexpr float kRoofCell = 80.0f;  // +-1920 units: buildings across the street are mapped too
constexpr float kRoofNone = -1.0e5f;  // nothing in the column
struct RoofMap
{
    float origin[2]{};  // world x, y of the grid's corner
    float heights[kRoofGrid * kRoofGrid]{};
    bool terrain[kRoofGrid * kRoofGrid]{};  // the hit is the ground itself, nothing under it
    bool solid[kRoofGrid * kRoofGrid]{};  // no open air under the hit: a wall, a rock, a collision block
    // For settled snow (published maps only): 1 where a building is (a roofed
    // floor or the walls round one), the only cover it leaves bare; and 1 on
    // or next to anything built, 0 on open terrain, where steep slopes may
    // still hold thick snow (walls that lean back a little may not).
    float roofed[kRoofGrid * kRoofGrid]{};
    float built[kRoofGrid * kRoofGrid]{};
    int version{};
};
std::mutex g_roof_mutex;
std::atomic<int> g_roof_published{};
RoofMap g_roof_shared;  // the last finished map
// Game thread: the map being built.
RoofMap g_roof_work;
int g_roof_next{-1};  // next cell; -1 = start a new pass
// A turning camera often revisits strips that just left the map. Keep their
// sampled heights for the same 30-second refresh period and vertical ray range.
struct RoofCellSample
{
    int x{}, y{};
    unsigned generation{};
    float height{};
    bool terrain{};
    bool solid{};
};
constexpr unsigned kRoofCacheSide = 64;
RoofCellSample g_roof_cache[kRoofCacheSide][kRoofCacheSide]{};
unsigned g_roof_generation{};
int g_roof_grid_x{}, g_roof_grid_y{};
float g_roof_eye_z{};
// Under a roof: the client's own line of sight, straight up from the camera.
float g_indoor{};
bool g_roof{};
double g_next_roof_check{};
int g_los_up{-2}, g_los_down{-2};
float g_los_eye[3]{};
float g_wind_angle{};
float g_wind_target_angle{};
double g_next_wind_change{};

// In a dungeon (game thread; read by the tree pass): no weather at all.
std::atomic<bool> g_in_dungeon{};

// Lightning (game thread).
double g_next_strike{-1.0};
// From the server, in the Weather packet's last short (raw network order):
// byte 14 the fog bank level, byte 15 the storm's lightning seed (low 7 bits,
// 0 = none) and 0x80 for snow (a blizzard: snow whatever the zone's climate).
// The snow bit with no storm: a blizzard elsewhere in the region, clear here
// (a frontier zone): settled snow melts in seconds, not minutes.
// Every player in the region gets the same; nothing here is rolled locally.
std::atomic<int> g_server_fog{};
// /weatherfx is answered here only for GM accounts (AllowCommands).
std::atomic<bool> g_commands_allowed{};
std::atomic<int> g_server_lightning{};
std::atomic<bool> g_server_snow{};
std::int64_t g_last_strike_slot{-1};
double g_strike_time{-100.0};
float g_strike_nearness{};
double g_thunder_time{-1.0};
float g_thunder_nearness{};
float g_thunder_loudness{};
Bolt g_bolt;
bool g_logged_device{};
bool g_logged_running{};
std::uint32_t g_random = 0x2545F491U;

float Random()
{
    g_random ^= g_random << 13;
    g_random ^= g_random >> 17;
    g_random ^= g_random << 5;
    return static_cast<float>(g_random & 0xFFFFFF) / static_cast<float>(0x1000000);
}

void LogLine(const std::wstring& text)
{
    if (g_log != nullptr) g_log((L"[weather] " + text).c_str());
}

std::filesystem::path SettingsPath()
{
    wchar_t path[MAX_PATH]{};
    if (GetModuleFileNameW(GetModuleHandleW(L"game1127.dll"), path, MAX_PATH) == 0) return {};
    return std::filesystem::path(path).parent_path() / kSettingsFile;
}

const char* PreviewName(Preview preview)
{
    switch (preview)
    {
    case Preview::kRain: return "rain";
    case Preview::kStorm: return "storm";
    case Preview::kSnow: return "snow";
    case Preview::kBlizzard: return "blizzard";
    case Preview::kFog: return "fog";
    default: return "off";
    }
}

bool ParsePreview(const std::string& word, Preview* preview)
{
    for (Preview p : {Preview::kOff, Preview::kRain, Preview::kStorm, Preview::kSnow, Preview::kBlizzard, Preview::kFog})
    {
        if (word == PreviewName(p))
        {
            *preview = p;
            return true;
        }
    }
    return false;
}

bool ParseBool(const std::string& word, bool* value)
{
    if (word == "on" || word == "1" || word == "true" || word == "yes") *value = true;
    else if (word == "off" || word == "0" || word == "false" || word == "no") *value = false;
    else return false;
    return true;
}

// One "key value" setting; false for an unknown key or a bad value.
bool ApplySetting(Settings& s, const std::string& key, const std::string& value)
{
    const auto number = [&value](float* out, float low, float high) {
        char* end{};
        const float v = std::strtof(value.c_str(), &end);
        if (end == value.c_str()) return false;
        *out = std::clamp(v, low, high);
        return true;
    };
    if (key == "enabled") return ParseBool(value, &s.enabled);
    if (key == "rain") return number(&s.rain, 0.0f, 2.0f);
    if (key == "snow") return number(&s.snow, 0.0f, 2.0f);
    if (key == "snow-enabled") return ParseBool(value, &s.snow_enabled);
    if (key == "haze") return number(&s.haze, 0.0f, 2.0f);
    if (key == "lightning") return ParseBool(value, &s.lightning);
    if (key == "debug") return ParseBool(value, &s.debug);
    if (key == "fog") return number(&s.fog, 0.0f, 2.0f);
    if (key == "mist") return number(&s.mist, 0.0f, 2.0f);
    if (key == "shafts") return number(&s.shafts, 0.0f, 2.0f);
    if (key == "wet") return number(&s.wet, 0.0f, 2.0f);
    if (key == "cover") return number(&s.cover, 0.0f, 1.0f);
    if (key == "figures") return ParseBool(value, &s.figures);
    if (key == "shelter") return ParseBool(value, &s.shelter);
    if (key == "blend-depth") return ParseBool(value, &s.blend_depth);
    if (key == "effects") return ParseBool(value, &s.effects);
    if (key == "snow-shade") return ParseBool(value, &s.snow_shade);
    if (key == "gpu-particles") return ParseBool(value, &s.gpu_particles);
    if (key == "quality")
    {
        if (value != "low" && value != "high") return false;
        s.low = value == "low";
        return true;
    }
    if (key == "debug-normals") { s.debug_normals = std::atoi(value.c_str()); return true; }
    if (key == "preview") return ParsePreview(value, &s.preview);
    return false;
}

void LoadSettings()
{
    const std::filesystem::path path = SettingsPath();
    std::error_code error;
    const auto time = std::filesystem::last_write_time(path, error);
    if (error || time == g_settings_time) return;
    g_settings_time = time;
    std::ifstream file(path);
    Settings s;
    std::string line;
    while (std::getline(file, line))
    {
        if (line.empty() || line[0] == '#') continue;
        std::istringstream words(line);
        std::string key, value;
        if (words >> key >> value) ApplySetting(s, key, value);
    }
    // A changed launcher Snow setting wins over this session's /snow.
    if (s.snow_enabled != g_settings.snow_enabled) g_snow_session.store(-1);
    g_settings = s;
    LogLine(L"settings loaded");
}

void SaveSettings()
{
    const std::filesystem::path path = SettingsPath();
    std::ofstream file(path, std::ios::trunc);
    if (!file) return;
    const Settings& s = g_settings;
    file << "# btmod weather effects. /weatherfx in game changes these.\n"
         << "enabled " << (s.enabled ? "on" : "off") << "\n"
         << "rain " << s.rain << "\n"
         << "snow " << s.snow << "\n"
         << "snow-enabled " << (s.snow_enabled ? "on" : "off") << "\n"
         << "haze " << s.haze << "\n"
         << "lightning " << (s.lightning ? "on" : "off") << "\n"
         << "fog " << s.fog << "\n"
         << "mist " << s.mist << "\n"
         << "shafts " << s.shafts << "\n"
         << "wet " << s.wet << "\n"
         << "cover " << s.cover << "\n"
         << "preview " << PreviewName(s.preview) << "\n"
         << "quality " << (s.low ? "low" : "high") << "\n";
    // The rest only when changed, so a /weatherfx change keeps them (debug was lost).
    const Settings defaults;
    if (s.debug) file << "debug on\n";
    if (s.figures != defaults.figures) file << "figures " << (s.figures ? "on" : "off") << "\n";
    if (s.shelter != defaults.shelter) file << "shelter " << (s.shelter ? "on" : "off") << "\n";
    if (s.blend_depth != defaults.blend_depth) file << "blend-depth " << (s.blend_depth ? "on" : "off") << "\n";
    if (s.effects != defaults.effects) file << "effects " << (s.effects ? "on" : "off") << "\n";
    if (s.snow_shade != defaults.snow_shade) file << "snow-shade " << (s.snow_shade ? "on" : "off") << "\n";
    if (s.gpu_particles != defaults.gpu_particles) file << "gpu-particles " << (s.gpu_particles ? "on" : "off") << "\n";
    file.close();
    std::error_code error;
    g_settings_time = std::filesystem::last_write_time(path, error);
}

struct SkyReading
{
    float storm{};
    float fog{};
    float rain{};
    float snow{};
    int climate{-1};
    bool on{};
};

// Server snow: the sky objects' climate set to snow while the flag is on (the
// game then makes the storm snow, flakes and all, as in a cold zone), and put
// back to the zone's own after. A zone change rewrites it; the new value is the
// one kept.
constexpr int kSnowClimate = 20;
constexpr std::uintptr_t kSkySnowSystem = 0x28;  // the sky's snowfall (EAX for 0x598126)

// Calls the game's snowfall setter (EAX = snow system, the amount pushed; ret 4).
bool CallGameSnowAmount(std::uintptr_t system, float amount)
{
    const void* setter = g_game_snow_amount;
    if (setter == nullptr || system == 0) return false;
    __try
    {
        __asm
        {
            mov eax, system
            push amount
            call setter
        }
        return true;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return false;
    }
}

// The native sound manager has a WM_ACTIVATE multiplier at +0x10, but that
// field is also used during the sound device's activation handoff. Our weather
// stream is a separate waveOut stream, so use the actual game-process
// foreground state for its focus gate. That keeps it in the same activation
// state as the native sound without getting stuck at the handoff's zero.
float ReadGameSoundFocusLevel()
{
    const std::uintptr_t sound = game::Address(sym::GameSound.va);
    if (sound == 0U || ReadOr<std::uint8_t>(sound + kGameSoundDriverUpOffset, 0) == 0) return 0.0f;
    const HWND foreground = GetForegroundWindow();
    if (foreground != nullptr)
    {
        DWORD foreground_process = 0;
        if (GetWindowThreadProcessId(foreground, &foreground_process) != 0)
            return foreground_process == GetCurrentProcessId() ? 1.0f : 0.0f;
    }
    // If Windows cannot report a foreground window, retain the game's own
    // multiplier as the safest fallback rather than leaving the stream live.
    const float value = ReadOr<float>(sound + kGameSoundFocusVolumeOffset, 0.0f);
    return value == value ? std::clamp(value, 0.0f, 1.0f) : 0.0f;
}

// The game's own sound settings: weather is an environmental source, so it
// follows only Options > Ambient Sounds. It is silent when that category is
// Off or the game's sound system is off (user.dat sound=0, or no driver).
float GameSoundCategoryLevel()
{
    const std::uintptr_t sound = game::Address(sym::GameSound.va);
    if (sound == 0U || ReadOr<std::uint8_t>(sound + kGameSoundDriverUpOffset, 0) == 0) return 0.0f;
    if (ReadOr<std::uint8_t>(sound + kGameSoundAmbientSoundsEnabledOffset, 0) == 0) return 0.0f;
    const float value = ReadOr<float>(sound + kGameSoundAmbientSoundsVolumeOffset, 0.0f);
    return value == value ? std::clamp(value, 0.0f, 1.0f) : 0.0f;
}

float GameSoundLevel()
{
    return GameSoundCategoryLevel() * ReadGameSoundFocusLevel();
}

// The game only sets its snowfall while the weather changes: when btmod takes
// the snow over in a steady storm, the game's particles are put out at once.
void HideGameSnowNow()
{
    for (const DataSymbol* slot : {&sym::SkyPrimary, &sym::SkySecondary})
    {
        const std::uintptr_t sky = ReadOr<std::uint32_t>(game::Address(slot->va), 0);
        if (sky == 0) continue;
        CallGameSnowAmount(ReadOr<std::uint32_t>(sky + kSkySnowSystem, 0), 0.0f);
    }
}

// Snow wanted now: /snow for this session, else the saved setting.
bool SnowWanted()
{
    if (g_server_snow_off.load()) return false;
    const int session = g_snow_session.load();
    return session < 0 ? g_settings.snow_enabled : session != 0;
}

void ApplyServerSnow(bool enabled)
{
    static std::uintptr_t forced[2]{};
    static int saved[2]{};
    const bool snow = enabled && g_server_snow.load();
    int i = 0;
    for (const DataSymbol* slot : {&sym::SkyPrimary, &sym::SkySecondary})
    {
        const int index = i++;
        const std::uintptr_t sky = ReadOr<std::uint32_t>(game::Address(slot->va), 0);
        if (sky == 0)
        {
            forced[index] = 0;
            continue;
        }
        const int climate = ReadOr<int>(sky + kSkyClimate, kSnowClimate);
        if (snow)
        {
            if (climate == kSnowClimate) continue;  // forced already, or that cold here
            saved[index] = climate;
            forced[index] = sky;
            WriteBytes(sky + kSkyClimate, &kSnowClimate, sizeof(kSnowClimate));
        }
        else if (forced[index] != 0)
        {
            if (forced[index] == sky && climate == kSnowClimate)
                WriteBytes(sky + kSkyClimate, &saved[index], sizeof(saved[index]));
            forced[index] = 0;
        }
    }
}

// A dungeon: the client built a dungeon world (SkyMode 3, set by the dungeon
// world loader 0x469c0c) or a tiled one (4, 0x46ad55: Catacombs-style). The
// mode comes from the zone's own world type, so every dungeon has it, whatever
// the server thinks of its region; the game itself draws no weather in either.
// No weather of any kind there: no rain, snow, storm haze, mist, fog banks,
// wet or snowy ground and trees, lightning or weather sound; not the preview.
bool InDungeonWorld()
{
    const std::uint32_t mode = ReadOr<std::uint32_t>(game::Address(sym::SkyMode.va), 0);
    return mode == 3 || mode == 4;
}

SkyReading ReadSky()
{
    SkyReading best;
    if (ReadOr<std::uint32_t>(game::Address(sym::SkyRoot.va), 0) == 0) return best;
    if (InDungeonWorld()) return best;
    for (const DataSymbol* slot : {&sym::SkyPrimary, &sym::SkySecondary})
    {
        const std::uintptr_t sky = ReadOr<std::uint32_t>(game::Address(slot->va), 0);
        if (sky == 0) continue;
        SkyReading r;
        r.on = ReadOr<std::uint8_t>(sky + kSkyWeatherOn, 0) != 0 &&
            ReadOr<float>(sky + kSkyIntensity, 0.0f) > 0.0f;
        if (!r.on) continue;
        r.storm = ReadOr<float>(sky + kSkyStorm, 0.0f);
        r.fog = ReadOr<float>(sky + kSkyFog, 0.0f);
        r.rain = ReadOr<float>(sky + kSkyRain, 0.0f);
        r.snow = ReadOr<float>(sky + kSkySnow, 0.0f);
        r.climate = ReadOr<int>(sky + kSkyClimate, -1);
        const auto sane = [](float v) { return std::isfinite(v) ? std::clamp(v, 0.0f, 1.5f) : 0.0f; };
        r.storm = sane(r.storm);
        r.fog = sane(r.fog);
        r.rain = sane(r.rain);
        r.snow = sane(r.snow);
        if (r.storm + r.rain + r.snow > best.storm + best.rain + best.snow) best = r;
    }
    return best;
}

// The game's sun (NiDirectionalLight at SunLight): world direction the light
// travels at +0x110, diffuse colour at +0xf4. False before the world loads.
bool ReadSun(float* direction, float* colour)
{
    const std::uintptr_t sun = ReadOr<std::uint32_t>(game::Address(sym::SunLight.va), 0);
    float d[3]{}, c[3]{};
    if (sun == 0 || !ReadBytes(sun + 0x110, d, sizeof(d)) || !ReadBytes(sun + 0xf4, c, sizeof(c))) return false;
    const float length = std::sqrt(d[0] * d[0] + d[1] * d[1] + d[2] * d[2]);
    if (!std::isfinite(length) || length < 0.5f || length > 1.5f) return false;
    for (int k = 0; k < 3; ++k)
    {
        direction[k] = d[k] / length;
        colour[k] = std::isfinite(c[k]) ? std::clamp(c[k], 0.0f, 1.5f) : 1.0f;
    }
    return true;
}

// The fog colour the world is lit with, 0..1; storm grey when it looks wrong.
void ReadFogColour(float* out)
{
    float c[3]{};
    const std::uintptr_t lighting = game::Address(sym::Lighting.va);
    bool ok = ReadBytes(lighting, c, sizeof(c));
    for (float v : c) ok = ok && std::isfinite(v) && v >= 0.0f && v <= 255.0f;
    if (ok && (c[0] > 1.0f || c[1] > 1.0f || c[2] > 1.0f))
        for (float& v : c) v /= 255.0f;
    if (!ok)
    {
        c[0] = 0.42f;
        c[1] = 0.45f;
        c[2] = 0.5f;
    }
    std::copy_n(c, 3, out);
}

// ---- view helpers ----------------------------------------------------------

struct Vec3
{
    float x, y, z;
};

inline Vec3 operator+(Vec3 a, Vec3 b) { return {a.x + b.x, a.y + b.y, a.z + b.z}; }
inline Vec3 operator-(Vec3 a, Vec3 b) { return {a.x - b.x, a.y - b.y, a.z - b.z}; }
inline Vec3 operator*(Vec3 a, float s) { return {a.x * s, a.y * s, a.z * s}; }
inline float Dot(Vec3 a, Vec3 b) { return a.x * b.x + a.y * b.y + a.z * b.z; }
inline Vec3 Cross(Vec3 a, Vec3 b)
{
    return {a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x};
}
inline Vec3 Normalized(Vec3 a)
{
    const float length = std::sqrt(Dot(a, a));
    return length > 1e-6f ? a * (1.0f / length) : Vec3{0.0f, 0.0f, 1.0f};
}
inline float& At(Vec3& v, int axis) { return axis == 0 ? v.x : axis == 1 ? v.y : v.z; }

struct View
{
    Vec3 eye{};
    Vec3 right{};
    Vec3 up{};
    Vec3 forward{};
    // World up: the axis the camera's up leans on most.
    int up_axis{2};
    float up_sign{1.0f};
    Vec3 world_up{};
    Vec3 h1{};  // the two horizontal axes
    Vec3 h2{};
    int h1_axis{};
    int h2_axis{};
};

View MakeView(const D3DMATRIX& m)
{
    View v;
    v.right = {m._11, m._21, m._31};
    v.up = {m._12, m._22, m._32};
    v.forward = {m._13, m._23, m._33};
    v.eye = {-(m._41 * m._11 + m._42 * m._12 + m._43 * m._13),
        -(m._41 * m._21 + m._42 * m._22 + m._43 * m._23),
        -(m._41 * m._31 + m._42 * m._32 + m._43 * m._33)};
    // The game's world: up is -z (its line of sight lifts eyes by lowering z;
    // the sun is above the horizon with a negative z). Guessing it from the
    // camera's up picked a horizontal axis when the camera looked steeply down
    // along x or y, and settled snow vanished in those headings.
    v.up_axis = 2;
    v.up_sign = -1.0f;
    v.world_up = {0.0f, 0.0f, 0.0f};
    At(v.world_up, v.up_axis) = v.up_sign;
    v.h1_axis = (v.up_axis + 1) % 3;
    v.h2_axis = (v.up_axis + 2) % 3;
    v.h1 = {0.0f, 0.0f, 0.0f};
    At(v.h1, v.h1_axis) = 1.0f;
    v.h2 = {0.0f, 0.0f, 0.0f};
    At(v.h2, v.h2_axis) = 1.0f;
    return v;
}

// ---- lightning (game thread) ----------------------------------------------

void MakeBolt(const View& view, float distance, float azimuth)
{
    Bolt& bolt = g_bolt;
    bolt.count = 0;
    bolt.distance = distance;
    const Vec3 out = view.h1 * std::cos(azimuth) + view.h2 * std::sin(azimuth);
    const Vec3 side = Cross(view.world_up, out);
    Vec3 base = view.eye + out * distance;
    // From the cloud base down to about the ground (the eye is ~200 above it).
    const float top = 2600.0f + 1800.0f * Random();
    const float bottom = -160.0f;
    const auto segment = [&bolt](Vec3 a, Vec3 b, float width) {
        if (bolt.count + 2 > kMaxBoltPoints) return;
        bolt.widths[bolt.count / 2] = width;
        std::memcpy(bolt.points[bolt.count++], &a, sizeof(a));
        std::memcpy(bolt.points[bolt.count++], &b, sizeof(b));
    };
    const int steps = 18;
    const float drop = (top - bottom) / steps;
    Vec3 point = base + view.world_up * top;
    std::vector<Vec3> trunk{point};
    for (int i = 0; i < steps; ++i)
    {
        const float sway = (Random() - 0.5f) * drop * 1.1f;
        const float depth = (Random() - 0.5f) * drop * 0.5f;
        const Vec3 next = point - view.world_up * (drop * (0.7f + 0.6f * Random())) + side * sway + out * depth;
        segment(point, next, 1.0f);
        trunk.push_back(next);
        point = next;
    }
    const int branches = 2 + static_cast<int>(Random() * 3.0f);
    for (int b = 0; b < branches; ++b)
    {
        Vec3 p = trunk[2 + static_cast<std::size_t>(Random() * (trunk.size() / 2))];
        const float lean = Random() < 0.5f ? -1.0f : 1.0f;
        const int length = 4 + static_cast<int>(Random() * 5.0f);
        for (int i = 0; i < length; ++i)
        {
            const Vec3 next = p - view.world_up * (drop * (0.4f + 0.5f * Random())) +
                side * (lean * drop * (0.4f + 0.6f * Random())) + out * ((Random() - 0.5f) * drop * 0.4f);
            segment(p, next, 0.55f - 0.04f * i);
            p = next;
        }
    }
}

// Brightness over time since the strike: two or three flickers, then a fade.
float FlashEnvelope(double since)
{
    if (since < 0.0) return 0.0f;
    const float t = static_cast<float>(since);
    if (t < 0.06f) return 1.0f;
    if (t < 0.11f) return 0.15f;
    if (t < 0.17f) return 0.85f;
    if (t < 0.24f) return 0.25f;
    if (t < 0.3f) return 0.6f;
    return std::max(0.0f, 0.6f * std::exp(-(t - 0.3f) * 7.0f));
}

// ---- drawing (device thread) ----------------------------------------------

struct ColourVertex
{
    float x, y, z;
    D3DCOLOR colour;
};

struct TexturedVertex
{
    float x, y, z;
    D3DCOLOR colour;
    float u, v;
};

struct ScreenVertex
{
    float x, y, z, rhw;
    D3DCOLOR colour;
};

constexpr DWORD kColourFvf = D3DFVF_XYZ | D3DFVF_DIFFUSE;
constexpr DWORD kTexturedFvf = D3DFVF_XYZ | D3DFVF_DIFFUSE | D3DFVF_TEX1;
constexpr DWORD kScreenFvf = D3DFVF_XYZRHW | D3DFVF_DIFFUSE;

inline D3DCOLOR Premultiplied(float r, float g, float b, float a)
{
    a = std::clamp(a, 0.0f, 1.0f);
    const auto c = [a](float v) { return static_cast<D3DCOLOR>(std::clamp(v, 0.0f, 1.0f) * a * 255.0f + 0.5f); };
    return (static_cast<D3DCOLOR>(a * 255.0f + 0.5f) << 24) | (c(r) << 16) | (c(g) << 8) | c(b);
}

struct Drop
{
    float h1, h2, v;  // position in the wrapping box
    float speed;
    float length;
    float phase;
};

enum class ScreenPass { Composite, Layer, Shafts };

struct DeviceState
{
    IDirect3DDevice9* device{};
    IDirect3DStateBlock9* block{};
    IDirect3DTexture9* flake{};
    IDirect3DTexture9* noise{};
    // Readable depth (INTZ) standing in for the game's depth surface.
    IDirect3DTexture9* depth_texture{};
    IDirect3DSurface9* depth_surface{};
    IDirect3DSurface9* game_depth{};
    UINT depth_width{};
    UINT depth_height{};
    int depth_frames{};
    bool depth_checked{};
    bool depth_failed{};
    // Fog variants: full banks, low-quality banks, or distance haze alone.
    IDirect3DPixelShader9* fog_shader[3]{};
    bool fog_shader_failed[3]{};
    // Sun shafts: a quarter-size copy of the frame, the mask and the rays.
    IDirect3DTexture9* scene{};
    IDirect3DTexture9* rays{};
    IDirect3DTexture9* mask{};
    IDirect3DPixelShader9* ray_shader{};  // the blur
    IDirect3DPixelShader9* shaft_mask_shader{};
    // How much of the sun is open sky, eased frame to frame (UpdateSunOpen).
    IDirect3DTexture9* sun_open{};
    IDirect3DSurface9* sun_open_surface{};
    IDirect3DPixelShader9* sun_open_shader{};
    bool sun_open_failed{};
    bool sun_open_float{};  // 16-bit float (else 8-bit, which needs bigger steps)
    IDirect3DPixelShader9* wet_shader[2]{};
    IDirect3DPixelShader9* snow_shader[2]{};
    IDirect3DPixelShader9* snow_haze_shader[2]{};
    // Geometry used by both stencil composites and the snow/haze layer bake.
    struct ScreenTriangle {
        IDirect3DVertexBuffer9* buffer{};
        float width{}, height{};
    } screen[3];
    IDirect3DTexture9* snow_layers[2]{}; // world and figures (haze only)
    IDirect3DSurface9* snow_surfaces[2]{};
    UINT layer_width{}, layer_height{};
    bool layer_failed{};
    // Full size: white where settled snow may lie, black on figures.
    IDirect3DTexture9* figure_mask{};
    // The frame before snow at 1/4, 1/16 and 1/64 size (light and shadow).
    IDirect3DTexture9* light[3]{};
    // The roof map as a texture (heights, roofed, built; R32F heights only
    // where the four-channel float format is missing), and the version in it.
    IDirect3DTexture9* roof{};
    bool roof_wide{};  // A32B32G32R32F: height, roofed, built
    int roof_version{-1};
    float roof_origin[2]{};
    // This frame: the map is there (UpdateRoof), and its heights for the CPU paths.
    bool have_roof{};
    float roof_heights[kRoofGrid * kRoofGrid]{};
    bool figure_mask_ready{};  // this frame
    // Spell effects drawn this frame (d3d_queue::SetEffectMarks): what they
    // add (cleared black) and what they let through (cleared white). Cleared
    // after each pass for the next frame's effects.
    // Name plates (d3d_queue::SetPlateMarks) get their own pair, laid over
    // everything the pass draws, so they look exactly as with no weather.
    struct LayerPair
    {
        IDirect3DTexture9* layers[2]{};
        IDirect3DSurface9* surfaces[2]{};
        unsigned armed_pass{~0U};
    };
    LayerPair effects, plates;
    // The scene before the weather, behind this pass's plates (DrawPlates).
    IDirect3DTexture9* plate_clear{};
    IDirect3DSurface9* plate_clear_surface{};
    bool plate_clear_ready{};  // this pass
    IDirect3DPixelShader9* plate_shader[2]{};
    bool plate_shader_failed{};
    unsigned effect_pass{};
    bool wet_shader_failed[2]{};
    bool ray_shader_failed{};
    ULONGLONG shaft_sample_time{};
    View shaft_view{};
    Vec3 shaft_sun{};
    float shaft_proj_x{}, shaft_proj_y{}, shaft_fog{}, shaft_flash{};
    UINT rays_width{};
    UINT rays_height{};
    std::vector<Drop> rain;
    std::vector<Drop> snow;
    std::vector<ColourVertex> colour;
    std::vector<TexturedVertex> textured;
    bool failed{};
} g_device_state;

void ReleaseDepth();

// Default-pool objects and the state block (before a device Reset).
void FreeDeviceObjects()
{
    DeviceState& d = g_device_state;
    if (d.block != nullptr) d.block->Release();
    d.block = nullptr;
    if (d.scene != nullptr) d.scene->Release();
    if (d.rays != nullptr) d.rays->Release();
    if (d.mask != nullptr) d.mask->Release();
    d.scene = d.rays = d.mask = nullptr;
    d.shaft_sample_time = 0;
    if (d.sun_open_surface != nullptr) d.sun_open_surface->Release();
    if (d.sun_open != nullptr) d.sun_open->Release();
    d.sun_open_surface = nullptr;
    d.sun_open = nullptr;
    d.sun_open_failed = false;
    if (d.figure_mask != nullptr) d.figure_mask->Release();
    d.figure_mask = nullptr;
    d3d_queue::SetEffectLayers(nullptr, nullptr);
    d3d_queue::SetPlateLayers(nullptr, nullptr);
    if (d.plate_clear_surface != nullptr) d.plate_clear_surface->Release();
    if (d.plate_clear != nullptr) d.plate_clear->Release();
    d.plate_clear_surface = nullptr;
    d.plate_clear = nullptr;
    d.plate_clear_ready = false;
    for (DeviceState::LayerPair* pair : {&d.effects, &d.plates})
    {
        for (int i = 0; i < 2; ++i)
        {
            if (pair->surfaces[i] != nullptr) pair->surfaces[i]->Release();
            if (pair->layers[i] != nullptr) pair->layers[i]->Release();
            pair->surfaces[i] = nullptr;
            pair->layers[i] = nullptr;
        }
        pair->armed_pass = ~0U;
    }
    if (d.roof != nullptr) d.roof->Release();
    d.roof = nullptr;
    d.roof_version = -1;
    for (IDirect3DTexture9*& t : d.light)
    {
        if (t != nullptr) t->Release();
        t = nullptr;
    }
    for (int i = 0; i < 2; ++i)
    {
        if (d.snow_surfaces[i]) d.snow_surfaces[i]->Release();
        if (d.snow_layers[i]) d.snow_layers[i]->Release();
        d.snow_surfaces[i] = nullptr;
        d.snow_layers[i] = nullptr;
    }
    for (auto& triangle : d.screen)
    {
        if (triangle.buffer) triangle.buffer->Release();
        triangle = {};
    }
    d.layer_width = d.layer_height = 0;
    d.layer_failed = false;
    ReleaseDepth();
}

// Flake atlas: 2x2 cells of 64 px, each its own irregular clump (a few
// overlapping discs, crisp anti-aliased edge, a little brighter inside), no
// glow. The old flake was one 32 px round blob with a soft halo, and near
// flakes read as blurry orbs. Mipmapped (cells keep a clear margin), since
// most flakes are only a few pixels across.
constexpr int kFlakeAtlas = 128;
constexpr int kFlakeCell = 64;
constexpr int kFlakeLevels = 4;  // 128 .. 16: cells never smaller than 8 px

IDirect3DTexture9* MakeFlakeTexture(IDirect3DDevice9* device)
{
    IDirect3DTexture9* texture{};
    if (FAILED(device->CreateTexture(kFlakeAtlas, kFlakeAtlas, kFlakeLevels, 0, D3DFMT_A8R8G8B8, D3DPOOL_MANAGED,
            &texture, nullptr)))
        return nullptr;
    // Premultiplied white with alpha, as floats, then box-filtered per level.
    std::vector<float> alpha(static_cast<std::size_t>(kFlakeAtlas) * kFlakeAtlas);
    std::vector<float> light(alpha.size());
    std::uint32_t seed = 0x5eed1234u;
    const auto next = [&seed]
    {
        seed = seed * 1664525u + 1013904223u;
        return static_cast<float>(seed >> 8) / 16777216.0f;
    };
    for (int cell = 0; cell < 4; ++cell)
    {
        struct Disc { float x, y, r; };
        Disc discs[7]{};
        const int n = 4 + cell % 3 + (cell == 3 ? 1 : 0);
        for (int i = 0; i < n; ++i)
        {
            const float angle = next() * 2.0f * kPi;
            const float out = i == 0 ? 0.0f : 0.18f + 0.22f * next();
            discs[i].r = i == 0 ? 0.42f + 0.08f * next() : 0.2f + 0.16f * next();
            discs[i].x = std::cos(angle) * out;
            discs[i].y = std::sin(angle) * out;
        }
        const int ox = (cell % 2) * kFlakeCell, oy = (cell / 2) * kFlakeCell;
        const float half = kFlakeCell * 0.5f;
        const float edge = 1.6f / half;  // anti-aliased edge, ~1.6 texels
        for (int y = 0; y < kFlakeCell; ++y)
            for (int x = 0; x < kFlakeCell; ++x)
            {
                const float px = (x + 0.5f - half) / half, py = (y + 0.5f - half) / half;
                // Signed distance to the clump: inside > 0.
                float inside = -1.0f;
                for (int i = 0; i < n; ++i)
                {
                    const float dx = px - discs[i].x, dy = py - discs[i].y;
                    inside = std::max(inside, discs[i].r - std::sqrt(dx * dx + dy * dy));
                }
                // Cells keep a margin (shape inside radius ~0.85) for the mips.
                const float cover = std::clamp(inside / edge + 0.5f, 0.0f, 1.0f) *
                    std::clamp((0.9f - std::sqrt(px * px + py * py)) / edge, 0.0f, 1.0f);
                const std::size_t at = static_cast<std::size_t>(oy + y) * kFlakeAtlas + ox + x;
                alpha[at] = cover * 0.95f;
                // Thicker middle a touch brighter, lit a little from above.
                light[at] = std::clamp(0.92f + 0.6f * std::max(0.0f, inside) - 0.04f * py, 0.0f, 1.0f);
            }
    }
    int size = kFlakeAtlas;
    for (UINT level = 0; level < kFlakeLevels; ++level)
    {
        D3DLOCKED_RECT locked{};
        if (FAILED(texture->LockRect(level, &locked, nullptr, 0)))
        {
            texture->Release();
            return nullptr;
        }
        for (int y = 0; y < size; ++y)
        {
            auto* row = reinterpret_cast<std::uint32_t*>(static_cast<std::uint8_t*>(locked.pBits) + y * locked.Pitch);
            for (int x = 0; x < size; ++x)
            {
                const std::size_t at = static_cast<std::size_t>(y) * size + x;
                const auto a = static_cast<std::uint32_t>(alpha[at] * 255.0f + 0.5f);
                const auto c = static_cast<std::uint32_t>(alpha[at] * light[at] * 255.0f + 0.5f);
                row[x] = (a << 24) | (c << 16) | (c << 8) | c;
            }
        }
        texture->UnlockRect(level);
        // Next level: 2x2 box (premultiplied colour averaged with alpha).
        const int half = size / 2;
        std::vector<float> a2(static_cast<std::size_t>(half) * half), l2(a2.size());
        for (int y = 0; y < half; ++y)
            for (int x = 0; x < half; ++x)
            {
                float sa = 0.0f, sc = 0.0f;
                for (int j = 0; j < 4; ++j)
                {
                    const std::size_t at = static_cast<std::size_t>(2 * y + j / 2) * size + 2 * x + j % 2;
                    sa += alpha[at];
                    sc += alpha[at] * light[at];
                }
                a2[static_cast<std::size_t>(y) * half + x] = sa * 0.25f;
                l2[static_cast<std::size_t>(y) * half + x] = sa > 1e-5f ? sc / sa : 1.0f;
            }
        alpha.swap(a2);
        light.swap(l2);
        size = half;
    }
    return texture;
}

void Seed(std::vector<Drop>& drops, int count, float box_h, float box_v, float speed_low,
    float speed_high, float length_low, float length_high)
{
    drops.resize(count);
    for (Drop& d : drops)
    {
        d.h1 = Random() * box_h;
        d.h2 = Random() * box_h;
        d.v = Random() * box_v;
        d.speed = speed_low + (speed_high - speed_low) * Random();
        d.length = length_low + (length_high - length_low) * Random();
        d.phase = Random() * 2.0f * kPi;
    }
}

// Wraps a box coordinate to the cell around the eye's coordinate.
inline float Around(float value, float eye, float box)
{
    // Wrapped into [-box/2, box/2) around the eye (floor: fmod is slow).
    const float offset = value - eye;
    return eye + offset - box * std::floor(offset / box + 0.5f);
}

void SetCommonStates(IDirect3DDevice9* device)
{
    device->SetVertexShader(nullptr);
    device->SetPixelShader(nullptr);
    device->SetRenderState(D3DRS_LIGHTING, FALSE);
    device->SetRenderState(D3DRS_FOGENABLE, FALSE);
    device->SetRenderState(D3DRS_CULLMODE, D3DCULL_NONE);
    device->SetRenderState(D3DRS_ZENABLE, D3DZB_TRUE);
    device->SetRenderState(D3DRS_ZFUNC, D3DCMP_LESSEQUAL);
    device->SetRenderState(D3DRS_ZWRITEENABLE, FALSE);
    device->SetRenderState(D3DRS_ALPHATESTENABLE, FALSE);
    device->SetRenderState(D3DRS_ALPHABLENDENABLE, TRUE);
    device->SetRenderState(D3DRS_SEPARATEALPHABLENDENABLE, FALSE);
    device->SetRenderState(D3DRS_BLENDOP, D3DBLENDOP_ADD);
    device->SetRenderState(D3DRS_SRCBLEND, D3DBLEND_ONE);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA);
    device->SetRenderState(D3DRS_STENCILENABLE, FALSE);
    device->SetRenderState(D3DRS_SCISSORTESTENABLE, FALSE);
    device->SetRenderState(D3DRS_CLIPPLANEENABLE, 0);
    device->SetRenderState(D3DRS_COLORWRITEENABLE, 0x7);
    device->SetRenderState(D3DRS_SRGBWRITEENABLE, FALSE);
    device->SetRenderState(D3DRS_SPECULARENABLE, FALSE);
    device->SetRenderState(D3DRS_COLORVERTEX, TRUE);
    device->SetRenderState(D3DRS_DIFFUSEMATERIALSOURCE, D3DMCS_COLOR1);
    device->SetTextureStageState(0, D3DTSS_COLOROP, D3DTOP_SELECTARG2);
    device->SetTextureStageState(0, D3DTSS_COLORARG2, D3DTA_DIFFUSE);
    device->SetTextureStageState(0, D3DTSS_ALPHAOP, D3DTOP_SELECTARG2);
    device->SetTextureStageState(0, D3DTSS_ALPHAARG2, D3DTA_DIFFUSE);
    device->SetTextureStageState(0, D3DTSS_TEXCOORDINDEX, 0);
    device->SetTextureStageState(0, D3DTSS_TEXTURETRANSFORMFLAGS, D3DTTFF_DISABLE);
    device->SetTextureStageState(1, D3DTSS_COLOROP, D3DTOP_DISABLE);
    device->SetTextureStageState(1, D3DTSS_ALPHAOP, D3DTOP_DISABLE);
    device->SetTexture(0, nullptr);
    D3DMATRIX identity{};
    identity._11 = identity._22 = identity._33 = identity._44 = 1.0f;
    device->SetTransform(D3DTS_WORLD, &identity);
}

void UseTexture(IDirect3DDevice9* device, IDirect3DTexture9* texture)
{
    device->SetTexture(0, texture);
    device->SetTextureStageState(0, D3DTSS_COLOROP, D3DTOP_MODULATE);
    device->SetTextureStageState(0, D3DTSS_COLORARG1, D3DTA_TEXTURE);
    device->SetTextureStageState(0, D3DTSS_COLORARG2, D3DTA_DIFFUSE);
    device->SetTextureStageState(0, D3DTSS_ALPHAOP, D3DTOP_MODULATE);
    device->SetTextureStageState(0, D3DTSS_ALPHAARG1, D3DTA_TEXTURE);
    device->SetTextureStageState(0, D3DTSS_ALPHAARG2, D3DTA_DIFFUSE);
    device->SetSamplerState(0, D3DSAMP_MINFILTER, D3DTEXF_LINEAR);
    device->SetSamplerState(0, D3DSAMP_MAGFILTER, D3DTEXF_LINEAR);
    device->SetSamplerState(0, D3DSAMP_MIPFILTER, D3DTEXF_NONE);
    device->SetSamplerState(0, D3DSAMP_ADDRESSU, D3DTADDRESS_CLAMP);
    device->SetSamplerState(0, D3DSAMP_ADDRESSV, D3DTADDRESS_CLAMP);
}

void Flush(IDirect3DDevice9* device, std::vector<ColourVertex>& vertices)
{
    if (vertices.size() >= 3)
    {
        device->SetFVF(kColourFvf);
        device->DrawPrimitiveUP(D3DPT_TRIANGLELIST, static_cast<UINT>(vertices.size() / 3), vertices.data(),
            sizeof(ColourVertex));
    }
    vertices.clear();
}

void Quad(std::vector<ColourVertex>& out, Vec3 a, Vec3 b, Vec3 c, Vec3 d, D3DCOLOR ca, D3DCOLOR cb,
    D3DCOLOR cc, D3DCOLOR cd)
{
    out.push_back({a.x, a.y, a.z, ca});
    out.push_back({b.x, b.y, b.z, cb});
    out.push_back({c.x, c.y, c.z, cc});
    out.push_back({a.x, a.y, a.z, ca});
    out.push_back({c.x, c.y, c.z, cc});
    out.push_back({d.x, d.y, d.z, cd});
}

// Full-screen darkening: dest * colour.
void DrawGloom(IDirect3DDevice9* device, const D3DVIEWPORT9& viewport, float gloom, float flash)
{
    const float keep = std::clamp(1.0f - gloom + flash * 0.6f, 0.35f, 1.0f);
    if (keep >= 0.995f) return;
    const D3DCOLOR c = D3DCOLOR_COLORVALUE(keep * 0.97f, keep * 0.99f, keep, 1.0f);
    const float l = static_cast<float>(viewport.X) - 0.5f;
    const float t = static_cast<float>(viewport.Y) - 0.5f;
    const float r = l + viewport.Width;
    const float b = t + viewport.Height;
    const ScreenVertex quad[6] = {{l, t, 0, 1, c}, {r, t, 0, 1, c}, {r, b, 0, 1, c},
        {l, t, 0, 1, c}, {r, b, 0, 1, c}, {l, b, 0, 1, c}};
    device->SetRenderState(D3DRS_ZENABLE, D3DZB_FALSE);
    device->SetRenderState(D3DRS_SRCBLEND, D3DBLEND_ZERO);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_SRCCOLOR);
    device->SetFVF(kScreenFvf);
    device->DrawPrimitiveUP(D3DPT_TRIANGLELIST, 2, quad, sizeof(ScreenVertex));
    device->SetRenderState(D3DRS_SRCBLEND, D3DBLEND_ONE);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA);
    device->SetRenderState(D3DRS_ZENABLE, D3DZB_TRUE);
}

// The roof map to the device when a new one is finished (game thread: BuildRoofMap).
// Settled snow, wet ground, the storm haze and the falling rain and snow all
// leave out what it covers.
void UpdateRoof(IDirect3DDevice9* device, const Frame& f)
{
    DeviceState& state = g_device_state;
    state.have_roof = false;
    if (!f.shelter) return;
    // Four channels: height, roofed, built (see RoofMap). Without them (R32F)
    // the shader reads 1 for both: every cover a roof, everything built.
    if (state.roof == nullptr)
    {
        state.roof_wide = SUCCEEDED(device->CreateTexture(kRoofGrid, kRoofGrid, 1, 0, D3DFMT_A32B32G32R32F, D3DPOOL_MANAGED, &state.roof, nullptr));
        if (!state.roof_wide &&
            FAILED(device->CreateTexture(kRoofGrid, kRoofGrid, 1, 0, D3DFMT_R32F, D3DPOOL_MANAGED, &state.roof, nullptr)))
            state.roof = nullptr;
    }
    const int version = g_roof_published.load(std::memory_order_acquire);
    if (state.roof && version > 0 && version != state.roof_version)
    {
        RoofMap map;
        {
            std::scoped_lock lock(g_roof_mutex);
            map = g_roof_shared;
        }
        D3DLOCKED_RECT locked{};
        if (SUCCEEDED(state.roof->LockRect(0, &locked, nullptr, 0)))
        {
            for (int j = 0; j < kRoofGrid; ++j)
            {
                auto* row = reinterpret_cast<float*>(static_cast<std::uint8_t*>(locked.pBits) + j * locked.Pitch);
                if (!state.roof_wide)
                {
                    std::memcpy(row, &map.heights[j * kRoofGrid], sizeof(float) * kRoofGrid);
                    continue;
                }
                for (int i = 0; i < kRoofGrid; ++i)
                {
                    const int c = j * kRoofGrid + i;
                    row[i * 4 + 0] = map.heights[c];
                    row[i * 4 + 1] = map.roofed[c];
                    row[i * 4 + 2] = map.built[c];
                    row[i * 4 + 3] = 1.0f;
                }
            }
            state.roof->UnlockRect(0);
            std::memcpy(state.roof_heights, map.heights, sizeof(state.roof_heights));
            state.roof_version = map.version;
            state.roof_origin[0] = map.origin[0];
            state.roof_origin[1] = map.origin[1];
        }
    }
    state.have_roof = state.roof != nullptr && state.roof_version > 0;
}

// 1 in the open, 0 under a roof (as the shaders: 150+ units above, soft over 40).
float RoofOpen(const Vec3& p)
{
    const DeviceState& state = g_device_state;
    if (!state.have_roof) return 1.0f;
    const int i = static_cast<int>(std::floor((p.x - state.roof_origin[0]) * (1.0f / kRoofCell)));
    const int j = static_cast<int>(std::floor((p.y - state.roof_origin[1]) * (1.0f / kRoofCell)));
    if (i < 0 || j < 0 || i >= kRoofGrid || j >= kRoofGrid) return 1.0f;
    const float over = state.roof_heights[j * kRoofGrid + i] - 150.0f + p.z;
    return 1.0f - std::clamp(over * 0.025f, 0.0f, 1.0f);
}

// The particle shaders' roof constant: eye - map corner, 1 / map size (0: none), eye z.
void RoofConstant(const View& view, float out[4])
{
    const DeviceState& state = g_device_state;
    out[0] = view.eye.x - state.roof_origin[0];
    out[1] = view.eye.y - state.roof_origin[1];
    out[2] = state.have_roof ? 1.0f / (kRoofCell * kRoofGrid) : 0.0f;
    out[3] = view.eye.z;
}

void DrawRain(IDirect3DDevice9* device, const Frame& f, const View& view, float pixel_scale)
{
    std::vector<Drop>& drops = g_device_state.rain;
    const int count = std::min(kMaxRain, static_cast<int>(kMaxRain * std::min(1.0f, f.rain / 0.9f)));
    if (count <= 0) return;
    const float box_h = 3000.0f;
    const float box_v = 2200.0f;
    if (drops.empty()) Seed(drops, kMaxRain, box_h, box_v, 1500.0f, 2100.0f, 55.0f, 110.0f);
    const float eye_h1 = At(const_cast<Vec3&>(view.eye), view.h1_axis);
    const float eye_h2 = At(const_cast<Vec3&>(view.eye), view.h2_axis);
    const float eye_v = At(const_cast<Vec3&>(view.eye), view.up_axis) * view.up_sign;
    const float slant = 0.12f + 0.3f * f.storm_wind;
    const Vec3 wind = view.h1 * (f.wind[0] * slant) + view.h2 * (f.wind[1] * slant);
    const Vec3 fall = Normalized(view.world_up * -1.0f + wind);
    const float light = std::clamp((f.fog[0] + f.fog[1] + f.fog[2]) / 3.0f, 0.15f, 1.0f);
    const float bright = std::clamp(0.35f + 0.65f * light + f.flash * 0.8f, 0.0f, 1.3f);
    const float base_alpha = std::clamp(0.2f + 0.2f * f.rain, 0.0f, 0.5f);
    const float cr = 0.72f * bright, cg = 0.77f * bright, cb = 0.86f * bright;
    std::vector<ColourVertex>& v = g_device_state.colour;
    v.clear();
    v.reserve(static_cast<std::size_t>(count) * 12);
    const float radius = box_h * 0.5f;
    for (int i = 0; i < count; ++i)
    {
        Drop& d = drops[static_cast<std::size_t>(i)];
        d.v -= d.speed * f.dt;
        // Wind carries it sideways as it falls.
        d.h1 += f.wind[0] * slant * d.speed * f.dt;
        d.h2 += f.wind[1] * slant * d.speed * f.dt;
        if (d.v < 0.0f) d.v += box_v * (1.0f + std::floor(-d.v / box_v));
        Vec3 bottom{};
        At(bottom, view.h1_axis) = Around(d.h1, eye_h1, box_h);
        At(bottom, view.h2_axis) = Around(d.h2, eye_h2, box_h);
        At(bottom, view.up_axis) = Around(d.v, eye_v, box_v) * view.up_sign;
        const Vec3 to = bottom - view.eye;
        const float ahead = Dot(to, view.forward);
        if (ahead < 20.0f) continue;
        const float distance = std::sqrt(Dot(to, to));
        if (distance > radius) continue;
        // Under a roof: no drops in the room; walls hide the rest, so rain
        // still shows through a door or a window.
        // (Soft edge, 120 units: the room clears as you walk in, no pop.)
        const float clear = std::clamp((distance - f.indoor * kIndoorClear) / 120.0f, 0.0f, 1.0f);
        if (clear <= 0.0f) continue;
        const float fade = 1.0f - distance / radius;
        const float near_fade = std::min(1.0f, (distance - 20.0f) / 140.0f);
        // Each drop its own brightness, so the rain shimmers rather than reads as a grid.
        const float own = 0.5f + std::fmod(static_cast<float>(i) * 0.6180339f, 1.0f) * 0.9f;
        // None under a roof, seen from outside too (the roof map).
        const float alpha = base_alpha * fade * std::max(0.0f, near_fade) * own * clear * RoofOpen(bottom);
        if (alpha <= 0.01f) continue;
        const Vec3 top = bottom - fall * d.length;
        // Soft streaks: bright down the middle, clear at the edges and the tail.
        const float width = std::max(0.4f, ahead * pixel_scale * 1.7f);
        const Vec3 side = Normalized(Cross(fall, to)) * (width * 0.5f);
        const D3DCOLOR c = Premultiplied(cr, cg, cb, std::min(1.0f, alpha * 1.35f));
        Quad(v, top - side, top, bottom, bottom - side, 0U, 0U, c, 0U);
        Quad(v, top, top + side, bottom + side, bottom, 0U, 0U, 0U, c);
    }
    Flush(device, v);
}

void DrawSnow(IDirect3DDevice9* device, const Frame& f, const View& view, float pixel_scale)
{
    std::vector<Drop>& flakes = g_device_state.snow;
    const int count = std::min(kMaxSnow, static_cast<int>(kMaxSnow * std::min(1.0f, f.snow / 1.1f)));
    if (count <= 0 || g_device_state.flake == nullptr) return;
    // A tighter box than before, so more of the flakes are close and read as
    // flakes rather than a fine speckle.
    const float box_h = 1800.0f;
    const float box_v = 1300.0f;
    if (flakes.empty()) Seed(flakes, kMaxSnow, box_h, box_v, 70.0f, 150.0f, 2.5f, 6.0f);
    const float eye_h1 = At(const_cast<Vec3&>(view.eye), view.h1_axis);
    const float eye_h2 = At(const_cast<Vec3&>(view.eye), view.h2_axis);
    const float eye_v = At(const_cast<Vec3&>(view.eye), view.up_axis) * view.up_sign;
    // A blizzard drives the snow nearly sideways.
    const float drift = 0.25f + 2.2f * f.storm_wind * std::min(1.0f, f.snow);
    const float light = std::clamp((f.fog[0] + f.fog[1] + f.fog[2]) / 3.0f, 0.2f, 1.0f);
    const float bright = std::clamp(0.65f + 0.4f * light + f.flash, 0.0f, 1.3f);
    std::vector<TexturedVertex>& v = g_device_state.textured;
    LARGE_INTEGER build_start;
    QueryPerformanceCounter(&build_start);
    v.clear();
    v.reserve(static_cast<std::size_t>(count) * 6);
    const float radius = box_h * 0.5f;
    // Per frame, not per flake: every flake moves along the same screen
    // direction (wind and fall scale together with its speed), so the stretch
    // axis and its length per unit of speed are shared.
    const Vec3 motion1 = view.h1 * (f.wind[0] * drift) + view.h2 * (f.wind[1] * drift) - view.world_up;
    const Vec3 m_screen1 = view.right * Dot(motion1, view.right) + view.up * Dot(motion1, view.up);
    const float m_len1 = std::sqrt(Dot(m_screen1, m_screen1));
    const Vec3 along = m_len1 > 1e-4f ? m_screen1 * (1.0f / m_len1) : view.up;
    const Vec3 across = Normalized(Cross(along, view.forward));
    const float inv_radius = 1.0f / radius;
    const float indoor_clear = f.indoor * kIndoorClear;
    const float dt = f.dt;
    v.resize(static_cast<std::size_t>(count) * 6);
    TexturedVertex* out = v.data();
    for (int i = 0; i < count; ++i)
    {
        Drop& d = flakes[static_cast<std::size_t>(i)];
        d.phase += dt * (1.2f + d.speed * 0.01f);
        if (d.phase > 2.0f * kPi * 5.0f) d.phase -= 2.0f * kPi * 5.0f;
        d.v -= d.speed * dt;
        d.h1 += (f.wind[0] * drift * d.speed + std::sin(d.phase) * 22.0f) * dt;
        d.h2 += (f.wind[1] * drift * d.speed + std::cos(d.phase * 0.8f) * 22.0f) * dt;
        if (d.v < 0.0f) d.v += box_v * (1.0f + std::floor(-d.v / box_v));
        Vec3 p{};
        At(p, view.h1_axis) = Around(d.h1, eye_h1, box_h);
        At(p, view.h2_axis) = Around(d.h2, eye_h2, box_h);
        At(p, view.up_axis) = Around(d.v, eye_v, box_v) * view.up_sign;
        const Vec3 to = p - view.eye;
        const float ahead = Dot(to, view.forward);
        if (ahead < 15.0f) continue;
        const float d2 = Dot(to, to);
        if (d2 > radius * radius) continue;
        const float distance = std::sqrt(d2);
        const float clear = std::clamp((distance - indoor_clear) * (1.0f / 120.0f), 0.0f, 1.0f);
        if (clear <= 0.0f) continue;
        const float fade = 1.0f - distance * inv_radius;
        // None under a roof, seen from outside too (the roof map).
        const float alpha = std::min(1.0f, 0.95f * fade * std::min(1.0f, (distance - 15.0f) * (1.0f / 60.0f))) * clear * RoofOpen(p);
        if (alpha <= 0.01f) continue;
        // On screen a flake is ~3..11 pixels across (1080p), however near:
        // near flakes as huge soft blobs looked like a smudged lens. The
        // atlas shapes fill most of their quad, so the quads are smaller than
        // the old glow sprite's.
        const float pixel = std::max(0.01f, ahead * pixel_scale);
        const float s = std::clamp(d.length * 1.1f, pixel * 1.0f, pixel * 3.4f);
        // In a strong wind, drawn stretched along their path (motion blur).
        const float stretch = std::clamp(d.speed * m_len1 * 0.012f / std::max(0.5f, s), 1.0f, 2.5f);
        // Each flake its own shape and a slow tumble (rotated before the stretch).
        const float spin = d.phase * 0.35f + static_cast<float>(i) * 2.3999632f;
        const float sn = std::sin(spin), cs = std::cos(spin);
        const Vec3 ax = across * s, ay = along * (s * stretch);
        const Vec3 r = ax * cs + ay * sn;
        const Vec3 u = ay * cs - ax * sn;
        const float u0 = (i & 1) ? 0.5f : 0.0f, v0 = (i & 2) ? 0.5f : 0.0f;
        const float u1 = u0 + 0.5f, v1 = v0 + 0.5f;
        const float k = static_cast<float>(i) * 0.7548777f;
        // Near white: grey flakes against settled snow read as dirt.
        const float own = 0.88f + (k - std::floor(k)) * 0.25f;
        const float lum = std::min(1.0f, bright * own);
        const float a8 = std::min(1.0f, alpha * (1.15f - 0.1f * stretch));
        const auto g = static_cast<D3DCOLOR>(lum * a8 * 255.0f + 0.5f);
        const auto bl = static_cast<D3DCOLOR>(std::min(1.0f, lum * 1.02f) * a8 * 255.0f + 0.5f);
        const D3DCOLOR c = (static_cast<D3DCOLOR>(a8 * 255.0f + 0.5f) << 24) | (g << 16) | (g << 8) | bl;
        const Vec3 a = p - r + u, b = p + r + u, cc = p + r - u, dd = p - r - u;
        out[0] = {a.x, a.y, a.z, c, u0, v0};
        out[1] = {b.x, b.y, b.z, c, u1, v0};
        out[2] = {cc.x, cc.y, cc.z, c, u1, v1};
        out[3] = {a.x, a.y, a.z, c, u0, v0};
        out[4] = {cc.x, cc.y, cc.z, c, u1, v1};
        out[5] = {dd.x, dd.y, dd.z, c, u0, v1};
        out += 6;
    }
    v.resize(static_cast<std::size_t>(out - v.data()));
    LARGE_INTEGER draw_start;
    QueryPerformanceCounter(&draw_start);
    g_snow_build_us += static_cast<double>(draw_start.QuadPart - build_start.QuadPart) * 1e6 / static_cast<double>(g_frequency.QuadPart);
    if (v.size() >= 3)
    {
        UseTexture(device, g_device_state.flake);
        device->SetSamplerState(0, D3DSAMP_MIPFILTER, D3DTEXF_LINEAR);
        device->SetFVF(kTexturedFvf);
        device->DrawPrimitiveUP(D3DPT_TRIANGLELIST, static_cast<UINT>(v.size() / 3), v.data(), sizeof(TexturedVertex));
        device->SetSamplerState(0, D3DSAMP_MIPFILTER, D3DTEXF_NONE);
        device->SetTexture(0, nullptr);
        device->SetTextureStageState(0, D3DTSS_COLOROP, D3DTOP_SELECTARG2);
        device->SetTextureStageState(0, D3DTSS_ALPHAOP, D3DTOP_SELECTARG2);
    }
}

// The bolt is drawn pulled in toward the eye, scaled so it covers exactly the
// same part of the screen: in a storm the game draws only ~1700 units out and
// strikes are up to 10000 away, so at its real distance most of it would be
// clipped. Widths are in screen pixels (core ~3 px, glow ~18 px at 1080p).
void DrawBolt(IDirect3DDevice9* device, const Frame& f, const View& view, float far_plane, float pixel_scale)
{
    const Bolt& bolt = f.bolt;
    if (bolt.count < 2 || bolt.brightness <= 0.01f) return;
    const float pull = std::min(1.0f, 0.8f * far_plane / std::max(1.0f, bolt.distance * 1.6f));
    std::vector<ColourVertex>& v = g_device_state.colour;
    v.clear();
    // Additive, and over everything that is nearer than the pulled-in bolt.
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_ONE);
    for (int pass = 0; pass < 2; ++pass)
    {
        const float pixels = pass == 0 ? 11.0f : 2.5f;
        const float alpha = (pass == 0 ? 0.25f : 1.0f) * bolt.brightness;
        const D3DCOLOR c = pass == 0 ? Premultiplied(0.55f, 0.62f, 1.0f, alpha) : Premultiplied(0.95f, 0.97f, 1.0f, alpha);
        for (int i = 0; i + 1 < bolt.count; i += 2)
        {
            Vec3 a, b;
            std::memcpy(&a, bolt.points[i], sizeof(a));
            std::memcpy(&b, bolt.points[i + 1], sizeof(b));
            a = view.eye + (a - view.eye) * pull;
            b = view.eye + (b - view.eye) * pull;
            const Vec3 to = a - view.eye;
            const float ahead = std::max(1.0f, Dot(to, view.forward));
            const float width = ahead * pixel_scale * pixels / 1.6f * bolt.widths[i / 2];
            const Vec3 side = Normalized(Cross(b - a, to)) * (width * 0.5f);
            Quad(v, a - side, a + side, b + side, b - side, c, c, c, c);
        }
    }
    Flush(device, v);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA);
}

void DrawFlash(IDirect3DDevice9* device, const D3DVIEWPORT9& viewport, float flash)
{
    if (flash <= 0.01f) return;
    const D3DCOLOR c = Premultiplied(0.75f, 0.8f, 1.0f, std::min(0.25f, flash * 0.18f));
    const float l = static_cast<float>(viewport.X) - 0.5f;
    const float t = static_cast<float>(viewport.Y) - 0.5f;
    const float r = l + viewport.Width;
    const float b = t + viewport.Height;
    const ScreenVertex quad[6] = {{l, t, 0, 1, c}, {r, t, 0, 1, c}, {r, b, 0, 1, c},
        {l, t, 0, 1, c}, {r, b, 0, 1, c}, {l, b, 0, 1, c}};
    device->SetRenderState(D3DRS_ZENABLE, D3DZB_FALSE);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_ONE);
    device->SetFVF(kScreenFvf);
    device->DrawPrimitiveUP(D3DPT_TRIANGLELIST, 2, quad, sizeof(ScreenVertex));
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA);
    device->SetRenderState(D3DRS_ZENABLE, D3DZB_TRUE);
}

// ---- depth -----------------------------------------------------------------

// The world's depth, readable: an INTZ depth texture (NVIDIA, AMD and Intel
// expose the FOURCC; D3D9 has no standard readable depth) takes the place of
// the game's own depth surface (d3d_queue::RedirectDepth), so a pass can turn
// every pixel back into a distance. Needs a back buffer without multisampling.
constexpr D3DFORMAT kIntz = static_cast<D3DFORMAT>(MAKEFOURCC('I', 'N', 'T', 'Z'));

void ReleaseDepth()
{
    DeviceState& d = g_device_state;
    d3d_queue::RedirectDepth(nullptr, nullptr);
    if (d.depth_surface != nullptr) d.depth_surface->Release();
    if (d.depth_texture != nullptr) d.depth_texture->Release();
    if (d.game_depth != nullptr) d.game_depth->Release();
    d.depth_surface = nullptr;
    d.depth_texture = nullptr;
    d.game_depth = nullptr;
    d.depth_frames = 0;
}

// Frames whose world left the readable depth empty (DrawFrame): logged the
// first time and then once a minute, with how many there were.
void NoteEmptyDepth(std::uint32_t elsewhere)
{
    static std::uint32_t frames = 0, total = 0;
    static ULONGLONG next = 0;
    ++frames;
    ++total;
    const ULONGLONG now = GetTickCount64();
    if (now < next) return;
    next = now + 60000;
    wchar_t line[200];
    swprintf_s(line, L"fog skipped on %u frame(s) (%u so far): the world drew no depth into the readable surface (%u world draws wrote another depth surface)",
        frames, total, elsewhere);
    LogLine(line);
    frames = 0;
}

// True once the world has drawn a whole frame into the readable depth.
bool PrepareDepth(IDirect3DDevice9* device, const D3DSURFACE_DESC& target)
{
    DeviceState& d = g_device_state;
    if (d.depth_failed) return false;
    if (!d.depth_checked)
    {
        d.depth_checked = true;
        IDirect3D9* direct3d{};
        D3DDEVICE_CREATION_PARAMETERS creation{};
        D3DDISPLAYMODE mode{};
        bool ok = SUCCEEDED(device->GetDirect3D(&direct3d)) && direct3d != nullptr &&
            SUCCEEDED(device->GetCreationParameters(&creation)) && SUCCEEDED(device->GetDisplayMode(0, &mode)) &&
            SUCCEEDED(direct3d->CheckDeviceFormat(creation.AdapterOrdinal, creation.DeviceType, mode.Format,
                D3DUSAGE_DEPTHSTENCIL, D3DRTYPE_TEXTURE, kIntz));
        if (direct3d != nullptr) direct3d->Release();
        if (!ok || target.MultiSampleType != D3DMULTISAMPLE_NONE)
        {
            d.depth_failed = true;
            LogLine(ok ? L"fog needs a back buffer without multisampling: fog off"
                       : L"no readable depth (INTZ) on this GPU: fog off");
            return false;
        }
    }
    if (d.depth_surface != nullptr && (d.depth_width != target.Width || d.depth_height != target.Height)) ReleaseDepth();
    if (d.depth_surface == nullptr)
    {
        IDirect3DSurface9* game{};
        D3DSURFACE_DESC game_desc{};
        if (FAILED(device->GetDepthStencilSurface(&game)) || game == nullptr || FAILED(game->GetDesc(&game_desc)) ||
            game_desc.Width != target.Width || game_desc.Height != target.Height)
        {
            if (game != nullptr) game->Release();
            return false;
        }
        if (FAILED(device->CreateTexture(target.Width, target.Height, 1, D3DUSAGE_DEPTHSTENCIL, kIntz, D3DPOOL_DEFAULT,
                &d.depth_texture, nullptr)) ||
            FAILED(d.depth_texture->GetSurfaceLevel(0, &d.depth_surface)))
        {
            game->Release();
            if (d.depth_texture != nullptr) d.depth_texture->Release();
            d.depth_texture = nullptr;
            d.depth_failed = true;
            LogLine(L"could not create the readable depth: fog off");
            return false;
        }
        d.game_depth = game;
        d.depth_width = target.Width;
        d.depth_height = target.Height;
        d3d_queue::RedirectDepth(d.game_depth, d.depth_surface);
        device->SetDepthStencilSurface(d.depth_surface);
        d.depth_frames = 0;
        {
            wchar_t line[96];
            swprintf_s(line, L"readable depth in place (game depth format %u)", static_cast<unsigned>(game_desc.Format));
            LogLine(line);
        }
        return false;
    }
    return ++d.depth_frames > 1;
}

// ---- fog -------------------------------------------------------------------

// Tileable value-noise fBm, white with the density in alpha.
IDirect3DTexture9* MakeNoiseTexture(IDirect3DDevice9* device)
{
    constexpr int kSize = 128;
    IDirect3DTexture9* texture{};
    if (FAILED(device->CreateTexture(kSize, kSize, 0, D3DUSAGE_AUTOGENMIPMAP, D3DFMT_A8R8G8B8, D3DPOOL_MANAGED, &texture, nullptr)))
        return nullptr;
    D3DLOCKED_RECT locked{};
    if (FAILED(texture->LockRect(0, &locked, nullptr, 0)))
    {
        texture->Release();
        return nullptr;
    }
    std::vector<float> lattice[5];
    std::uint32_t seed = 0x1234567U;
    const auto next = [&seed] {
        seed = seed * 1664525U + 1013904223U;
        return static_cast<float>(seed >> 8) / static_cast<float>(1U << 24);
    };
    for (int o = 0; o < 5; ++o)
    {
        const int cells = 4 << o;
        lattice[o].resize(static_cast<std::size_t>(cells * cells));
        for (float& v : lattice[o]) v = next();
    }
    const auto smooth = [](float t) { return t * t * (3.0f - 2.0f * t); };
    for (int y = 0; y < kSize; ++y)
    {
        auto* row = reinterpret_cast<std::uint32_t*>(static_cast<std::uint8_t*>(locked.pBits) + y * locked.Pitch);
        for (int x = 0; x < kSize; ++x)
        {
            float value = 0.0f, weight = 0.5f, total = 0.0f;
            for (int o = 0; o < 5; ++o)
            {
                const int cells = 4 << o;
                const float fx = static_cast<float>(x) * cells / kSize;
                const float fy = static_cast<float>(y) * cells / kSize;
                const int x0 = static_cast<int>(fx), y0 = static_cast<int>(fy);
                const float tx = smooth(fx - x0), ty = smooth(fy - y0);
                const auto at = [&](int i, int j) {
                    return lattice[o][static_cast<std::size_t>((j % cells) * cells + (i % cells))];
                };
                const float a = at(x0, y0) + (at(x0 + 1, y0) - at(x0, y0)) * tx;
                const float b = at(x0, y0 + 1) + (at(x0 + 1, y0 + 1) - at(x0, y0 + 1)) * tx;
                value += (a + (b - a) * ty) * weight;
                total += weight;
                weight *= 0.5f;
            }
            const auto v = static_cast<std::uint32_t>(std::clamp(value / total, 0.0f, 1.0f) * 255.0f + 0.5f);
            row[x] = (v << 24) | 0x00FFFFFFU;
        }
    }
    texture->UnlockRect(0);
    return texture;
}

// One full-screen pass: each pixel's depth back to a world position, then the
// light the fog takes away and adds on the way there. Exponential height fog
// (thick in low ground, thinning upward, integrated exactly along the ray) plus
// an even haze, broken into banks by drifting noise anchored in the world, and
// brighter toward the sun. The sky (cleared depth) is fogged as if it were
// `sky distance` away, so the horizon goes first.

template<typename Shader>
Shader* CreateWeatherShader(IDirect3DDevice9* device, const weather_shaders::Program& program,
    HRESULT (STDMETHODCALLTYPE IDirect3DDevice9::*create)(const DWORD*, Shader**))
{
    Shader* shader{};
    const DWORD* words = reinterpret_cast<const DWORD*>(program.bytes);
#ifndef BTMOD_WEATHER_BYTECODE
    // Cross-builds without the Windows SDK shader compiler use the same HLSL.
    static const HMODULE compiler = LoadLibraryW(L"d3dcompiler_47.dll");
    static const auto compile = compiler ? reinterpret_cast<pD3DCompile>(GetProcAddress(compiler, "D3DCompile")) : nullptr;
    ID3DBlob* code{};
    ID3DBlob* errors{};
    if (compile && SUCCEEDED(compile(program.source, std::strlen(program.source), program.name, program.defines,
        nullptr, "main", program.profile, 0, 0, &code, &errors)))
        words = static_cast<const DWORD*>(code->GetBufferPointer());
    if (errors)
    {
        const std::string message(static_cast<const char*>(errors->GetBufferPointer()), errors->GetBufferSize());
        LogLine(std::wstring(message.begin(), message.end()));
        errors->Release();
    }
#endif
    if (!words || FAILED((device->*create)(words, &shader)))
    {
        const std::string message = std::string("weather shader unavailable: ") + program.name;
        LogLine(std::wstring(message.begin(), message.end()));
        shader = nullptr;
    }
#ifndef BTMOD_WEATHER_BYTECODE
    if (code) code->Release();
#endif
    return shader;
}

IDirect3DPixelShader9* MakeWeatherPixelShader(IDirect3DDevice9* device, const weather_shaders::Program& program)
{
    return CreateWeatherShader(device, program, &IDirect3DDevice9::CreatePixelShader);
}

struct ScreenTexturedVertex
{
    float x, y, z, rhw;
    D3DCOLOR colour;
    float u, v;
};

HRESULT DrawScreenQuad(IDirect3DDevice9* device, float width, float height, D3DCOLOR colour)
{
    const float l = -0.5f, t = -0.5f, r = width - 0.5f, b = height - 0.5f;
    const ScreenTexturedVertex quad[6] = {{l, t, 0, 1, colour, 0, 0}, {r, t, 0, 1, colour, 1, 0},
        {r, b, 0, 1, colour, 1, 1}, {l, t, 0, 1, colour, 0, 0}, {r, b, 0, 1, colour, 1, 1},
        {l, b, 0, 1, colour, 0, 1}};
    device->SetFVF(D3DFVF_XYZRHW | D3DFVF_DIFFUSE | D3DFVF_TEX1);
    return device->DrawPrimitiveUP(D3DPT_TRIANGLELIST, 2, quad, sizeof(ScreenTexturedVertex));
}

// XYZRHW uses D3D9 pixel centres. A single oversized triangle covers the same
// rectangle and interpolates the same UVs without an internal diagonal.
HRESULT DrawWeatherScreen(IDirect3DDevice9* device, UINT width, UINT height, ScreenPass pass)
{
    auto& cached = g_device_state.screen[static_cast<int>(pass)];
    const float w = static_cast<float>(width), h = static_cast<float>(height);
    constexpr DWORD fvf = D3DFVF_XYZRHW | D3DFVF_DIFFUSE | D3DFVF_TEX1;
    if (cached.width != w || cached.height != h)
    {
        if (cached.buffer) cached.buffer->Release();
        cached = {nullptr, w, h};
        const ScreenTexturedVertex vertices[] = {
            {-0.5f, -0.5f, 0, 1, 0xffffffff, 0, 0},
            {2 * w - 0.5f, -0.5f, 0, 1, 0xffffffff, 2, 0},
            {-0.5f, 2 * h - 0.5f, 0, 1, 0xffffffff, 0, 2}};
        if (SUCCEEDED(device->CreateVertexBuffer(sizeof(vertices), D3DUSAGE_WRITEONLY, fvf,
            D3DPOOL_MANAGED, &cached.buffer, nullptr)))
        {
            void* dst{};
            if (SUCCEEDED(cached.buffer->Lock(0, sizeof(vertices), &dst, 0)))
            {
                std::memcpy(dst, vertices, sizeof(vertices));
                if (FAILED(cached.buffer->Unlock())) { cached.buffer->Release(); cached.buffer = nullptr; }
            }
            else { cached.buffer->Release(); cached.buffer = nullptr; }
        }
    }
    if (cached.buffer && SUCCEEDED(device->SetStreamSource(0, cached.buffer, 0, sizeof(ScreenTexturedVertex))))
    {
        device->SetFVF(fvf);
        return device->DrawPrimitive(D3DPT_TRIANGLELIST, 0, 1);
    }
    return DrawScreenQuad(device, w, h, 0xffffffff);
}

void SetPointSampler(IDirect3DDevice9* device, DWORD stage)
{
    device->SetSamplerState(stage, D3DSAMP_MINFILTER, D3DTEXF_POINT);
    device->SetSamplerState(stage, D3DSAMP_MAGFILTER, D3DTEXF_POINT);
    device->SetSamplerState(stage, D3DSAMP_MIPFILTER, D3DTEXF_NONE);
    device->SetSamplerState(stage, D3DSAMP_ADDRESSU, D3DTADDRESS_CLAMP);
    device->SetSamplerState(stage, D3DSAMP_ADDRESSV, D3DTADDRESS_CLAMP);
}

// ---- how much of the sun is open sky ------------------------------------------
//
// The fog's and haze's sun glow and the shafts' light used to be drawn toward
// the sun whatever stood in front of it: a sun behind a hill, a wood, or under
// the horizon at dawn lit the fog over the ground as if the hill weren't
// there. A 1x1 target now holds how much of the sun's disc and a ring round it
// the depth buffer shows as open sky (sun_vis.hlsl), eased frame to frame, and
// those passes scale their glow by it. Under the horizon there is no glow at
// all; 1 (open) until the first measure.
constexpr float kSunOpenRadius = 0.0437f; // tan(2.5 degrees): the outer ring
float g_sun_open_u{-9.0f}, g_sun_open_v{-9.0f};

void UpdateSunOpen(IDirect3DDevice9* device, const Frame& f, const View& view, bool depth_ready, float far_plane)
{
    DeviceState& state = g_device_state;
    if (state.sun_open_failed) return;
    if (state.sun_open_shader == nullptr)
    {
        state.sun_open_shader = MakeWeatherPixelShader(device, weather_shaders::sun_vis);
        if (state.sun_open_shader == nullptr)
        {
            state.sun_open_failed = true;
            LogLine(L"sun visibility shader failed: the sun glow ignores hills");
            return;
        }
    }
    if (state.sun_open == nullptr)
    {
        // Eased a little each frame: an 8-bit target can't hold steps under
        // 1/255, which at a high frame rate stalls the slow ease (a sun just
        // off the screen stayed hidden). 16-bit float where it can be blended.
        IDirect3D9* direct3d{};
        D3DDEVICE_CREATION_PARAMETERS creation{};
        D3DDISPLAYMODE mode{};
        state.sun_open_float = SUCCEEDED(device->GetDirect3D(&direct3d)) && direct3d != nullptr &&
            SUCCEEDED(device->GetCreationParameters(&creation)) && SUCCEEDED(device->GetDisplayMode(0, &mode)) &&
            SUCCEEDED(direct3d->CheckDeviceFormat(creation.AdapterOrdinal, creation.DeviceType, mode.Format,
                D3DUSAGE_RENDERTARGET | D3DUSAGE_QUERY_POSTPIXELSHADER_BLENDING, D3DRTYPE_TEXTURE, D3DFMT_A16B16G16R16F));
        if (direct3d != nullptr) direct3d->Release();
        const D3DFORMAT format = state.sun_open_float ? D3DFMT_A16B16G16R16F : D3DFMT_A8R8G8B8;
        if (FAILED(device->CreateTexture(1, 1, 1, D3DUSAGE_RENDERTARGET, format, D3DPOOL_DEFAULT, &state.sun_open, nullptr)) ||
            FAILED(state.sun_open->GetSurfaceLevel(0, &state.sun_open_surface)))
        {
            if (state.sun_open != nullptr) state.sun_open->Release();
            state.sun_open = nullptr;
            state.sun_open_failed = true;
            LogLine(L"no sun visibility target: the sun glow ignores hills");
            return;
        }
        device->ColorFill(state.sun_open_surface, nullptr, 0xFFFFFFFF);
        LogLine(state.sun_open_float ? L"sun visibility: 16-bit float target" : L"sun visibility: 8-bit target");
    }
    if (!depth_ready || !f.have_sun) return;
    const Vec3 sun{f.sun[0], f.sun[1], f.sun[2]};
    // Under the horizon the sun lights none of the air we look through: gone by
    // about 3 degrees below it, whole about 2 degrees above.
    const float above = Dot(sun, view.world_up);
    const float t = std::clamp((above + 0.06f) / 0.1f, 0.0f, 1.0f);
    const float horizon = t * t * (3.0f - 2.0f * t);
    // Where the sun is on screen (as DrawSunShafts); behind the camera every
    // tap is off the screen and the value only drifts toward open.
    const Vec3 far_point = view.eye + sun * 20000.0f;
    const D3DMATRIX& v = f.view;
    const D3DMATRIX& p = f.projection;
    const float vx = far_point.x * v._11 + far_point.y * v._21 + far_point.z * v._31 + v._41;
    const float vy = far_point.x * v._12 + far_point.y * v._22 + far_point.z * v._32 + v._42;
    const float vz = far_point.x * v._13 + far_point.y * v._23 + far_point.z * v._33 + v._43;
    float u = -9.0f, w = -9.0f;
    if (vz > 1.0f)
    {
        u = (vx * p._11 + vz * p._31) / vz * 0.5f + 0.5f;
        w = -(vy * p._22 + vz * p._32) / vz * 0.5f + 0.5f;
    }
    g_sun_open_u = u;
    g_sun_open_v = w;
    const float dt = std::clamp(f.dt, 0.0f, 0.25f);
    // 8-bit: at least ~3 levels a step, or the ease stops short of its target.
    const float min_step = state.sun_open_float ? 0.0f : 0.012f;
    const float constants[3][4] = {
        {u, w, kSunOpenRadius * 0.5f * p._11, kSunOpenRadius * 0.5f * p._22},
        // Nearer than 450 (your character, a trunk beside you) is open: the air
        // that glows lies beyond it. Past 90% of the draw distance the world has
        // faded into the sky, so the sun shows through it. As buffer depths
        // (z = _33 + _43 / distance); the sky is cleared to 1.
        {p._33 + p._43 / 450.0f, std::min(0.999999f, p._33 + p._43 / (far_plane * 0.9f)), 0.0f, 0.0f},
        {std::max(min_step, 1.0f - std::exp(-dt * 5.0f)), std::max(min_step, 1.0f - std::exp(-dt * 0.8f)), horizon, 0.0f},
    };
    IDirect3DSurface9* back{};
    if (FAILED(device->GetRenderTarget(0, &back)) || back == nullptr) return;
    IDirect3DSurface9* depth_stencil{};
    device->GetDepthStencilSurface(&depth_stencil);
    D3DVIEWPORT9 viewport{};
    device->GetViewport(&viewport);
    // The target is read by the shaft mask (s2), the fog (s4) and the haze (s7).
    for (DWORD stage : {2UL, 4UL, 7UL}) device->SetTexture(stage, nullptr);
    device->SetDepthStencilSurface(nullptr);
    device->SetRenderTarget(0, state.sun_open_surface);
    device->SetRenderState(D3DRS_ZENABLE, D3DZB_FALSE);
    device->SetRenderState(D3DRS_ALPHABLENDENABLE, TRUE);
    device->SetRenderState(D3DRS_SRCBLEND, D3DBLEND_SRCALPHA);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA);
    device->SetTexture(0, state.depth_texture);
    SetPointSampler(device, 0);
    device->SetPixelShader(state.sun_open_shader);
    device->SetPixelShaderConstantF(0, &constants[0][0], 3);
    DrawScreenQuad(device, 1.0f, 1.0f, 0xFFFFFFFFU);
    device->SetPixelShader(nullptr);
    device->SetTexture(0, nullptr);
    device->SetRenderState(D3DRS_SRCBLEND, D3DBLEND_ONE);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA);
    device->SetRenderState(D3DRS_ZENABLE, D3DZB_TRUE);
    device->SetRenderTarget(0, back);
    back->Release();
    device->SetViewport(&viewport);
    device->SetDepthStencilSurface(depth_stencil);
    if (depth_stencil != nullptr) depth_stencil->Release();
}

// Binds the sun's openness to a sampler stage (1x1, point).
void UseSunOpen(IDirect3DDevice9* device, DWORD stage)
{
    device->SetTexture(stage, g_device_state.sun_open);
    SetPointSampler(device, stage);
}

void DrawFog(IDirect3DDevice9* device, const Frame& f, const View& view, const D3DSURFACE_DESC& target)
{
    // The far plane from the projection (D3D: _33 = f/(f-n), _43 = -n*_33).
    float far_plane = 16000.0f;
    if (f.projection._33 > 1.0f + 1e-6f)
    {
        const float near_plane = -f.projection._43 / f.projection._33;
        const float candidate = f.projection._33 * near_plane / (f.projection._33 - 1.0f);
        if (near_plane > 0.0f && candidate > near_plane && candidate < 1e6f) far_plane = candidate;
    }
    DeviceState& state = g_device_state;
    if (f.fog_haze <= 0.0f && f.fog_floor <= 0.0f) return;
    // With no low-lying banks, only distance haze contributes. A separate
    // variant removes the height integral and both noise reads at either quality.
    const bool haze_only = f.fog_floor == 0.0f;
    const int q = haze_only ? 2 : (g_settings.low ? 1 : 0);
    if (state.fog_shader[q] == nullptr && !state.fog_shader_failed[q])
    {
        state.fog_shader[q] = MakeWeatherPixelShader(device, haze_only ? weather_shaders::haze :
            (q ? weather_shaders::fog_low : weather_shaders::fog_high));
        state.fog_shader_failed[q] = state.fog_shader[q] == nullptr;
    }
    if (state.fog_shader[q] == nullptr || state.noise == nullptr) return;
    const float drift = f.time;
    const float c[15][4] = {
        {1.0f / f.projection._11, 1.0f / f.projection._22, f.projection._33, f.projection._43},
        {view.right.x, view.right.y, view.right.z, far_plane},
        {view.up.x, view.up.y, view.up.z, 0.0f},
        {view.forward.x, view.forward.y, view.forward.z, 380.0f},
        {view.world_up.x, view.world_up.y, view.world_up.z, 200.0f},
        {f.fog_haze, f.fog_floor, f.fog_falloff, f.fog_noise},
        {f.fog_rgb[0], f.fog_rgb[1], f.fog_rgb[2], 0.0f},
        {f.sun[0], f.sun[1], f.sun[2], f.have_sun ? 0.55f : 0.0f},
        {f.sun_colour[0], f.sun_colour[1], f.sun_colour[2], 0.0f},
        {view.h1.x, view.h1.y, view.h1.z, 1.0f / 4200.0f},
        {view.h2.x, view.h2.y, view.h2.z, 0.0f},
        {view.eye.x, view.eye.y, view.eye.z, 0.0f},
        {std::fmod(drift * 0.004f, 1.0f), std::fmod(drift * 0.0013f, 1.0f), std::fmod(drift * -0.007f, 1.0f),
            std::fmod(drift * 0.003f, 1.0f)},
        {f.plates && state.figure_mask_ready ? 1.0f : 0.0f, 0.0f, 0.0f, 0.0f},
        {state.roof_origin[0], state.roof_origin[1], 1.0f / (kRoofCell * kRoofGrid), state.have_roof ? 1.0f : 0.0f},
    };
    device->SetRenderState(D3DRS_ZENABLE, D3DZB_FALSE);
    device->SetRenderState(D3DRS_SRCBLEND, D3DBLEND_ONE);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA);
    device->SetTexture(0, state.depth_texture);
    SetPointSampler(device, 0);
    device->SetTexture(1, state.noise);
    device->SetSamplerState(1, D3DSAMP_MINFILTER, D3DTEXF_LINEAR);
    device->SetSamplerState(1, D3DSAMP_MAGFILTER, D3DTEXF_LINEAR);
    device->SetSamplerState(1, D3DSAMP_MIPFILTER, D3DTEXF_LINEAR);
    device->SetSamplerState(1, D3DSAMP_ADDRESSU, D3DTADDRESS_WRAP);
    device->SetSamplerState(1, D3DSAMP_ADDRESSV, D3DTADDRESS_WRAP);
    device->SetTexture(2, state.figure_mask_ready ? state.figure_mask : nullptr);
    SetPointSampler(device, 2);
    // No haze under roofs (fog.hlsl).
    device->SetTexture(3, state.have_roof ? state.roof : nullptr);
    device->SetSamplerState(3, D3DSAMP_MINFILTER, D3DTEXF_LINEAR);
    device->SetSamplerState(3, D3DSAMP_MAGFILTER, D3DTEXF_LINEAR);
    device->SetSamplerState(3, D3DSAMP_MIPFILTER, D3DTEXF_NONE);
    device->SetSamplerState(3, D3DSAMP_ADDRESSU, D3DTADDRESS_CLAMP);
    device->SetSamplerState(3, D3DSAMP_ADDRESSV, D3DTADDRESS_CLAMP);
    UseSunOpen(device, 4);
    device->SetPixelShader(state.fog_shader[q]);
    device->SetPixelShaderConstantF(0, &c[0][0], 15);
    DrawScreenQuad(device, static_cast<float>(target.Width), static_cast<float>(target.Height), 0xFFFFFFFFU);
    device->SetPixelShader(nullptr);
    device->SetTexture(4, nullptr);
    device->SetTexture(0, nullptr);
    device->SetTexture(1, nullptr);
    device->SetTexture(2, nullptr);
    device->SetTexture(3, nullptr);
    device->SetRenderState(D3DRS_ZENABLE, D3DZB_TRUE);
}

// ---- rain and snow on the GPU ----------------------------------------------
//
// Building the quads on the CPU cost the D3D worker ~1 ms a frame for 9000
// flakes and ~2 ms for 12000 drops (5070 + a fast CPU; old CPUs several times
// that), with the GPU idle meanwhile. Now every flake and drop sits in a static
// vertex buffer and a vertex shader moves it: the motion is the same as the
// CPU's step by step integration, in closed form. Every flake falls at its own
// speed for the shared fall time T and is carried by the wind at its own speed
// times the shared wind integral A (wind direction x drift, integrated on the
// CPU each frame), and its wobble is the integral of the CPU's sin / cos.
// Positions are worked out relative to the eye (the eye's position wrapped by
// the box on the CPU, in double), so the world's large coordinates never meet
// float precision. The shared integrals restart while nothing is drawn, and
// after an hour (a one-frame reshuffle of random flakes).
struct ParticleVertex
{
    float a[4];  // h1, h2, v in the box; speed
    float b[4];
    float c[4];
};

constexpr int kParticleBatch = 6000;  // drops per draw: 6 vertices each, 16-bit indices



struct GpuParticles
{
    IDirect3DVertexDeclaration9* declaration{};
    IDirect3DVertexShader9* snow_shader{};
    IDirect3DVertexShader9* rain_shader{};
    // Leave out flakes and drops under a roof (particle.hlsl); without them
    // the fixed-function blend, roofs or not.
    IDirect3DPixelShader9* flake_pixels{};
    IDirect3DPixelShader9* drop_pixels{};
    IDirect3DVertexBuffer9* snow_vertices{};
    IDirect3DVertexBuffer9* rain_vertices{};
    IDirect3DIndexBuffer9* snow_indices{};
    IDirect3DIndexBuffer9* rain_indices{};
    bool failed{};
    bool ready{};
    // The shared integrals (see above), device thread.
    double snow_time{}, snow_wind[2]{};
    double rain_time{}, rain_wind[2]{};
} g_particles;

void FreeParticles()
{
    GpuParticles& g = g_particles;
    for (IUnknown** p : {reinterpret_cast<IUnknown**>(&g.declaration), reinterpret_cast<IUnknown**>(&g.snow_shader),
             reinterpret_cast<IUnknown**>(&g.rain_shader), reinterpret_cast<IUnknown**>(&g.flake_pixels),
             reinterpret_cast<IUnknown**>(&g.drop_pixels), reinterpret_cast<IUnknown**>(&g.snow_vertices),
             reinterpret_cast<IUnknown**>(&g.rain_vertices), reinterpret_cast<IUnknown**>(&g.snow_indices),
             reinterpret_cast<IUnknown**>(&g.rain_indices)})
    {
        if (*p != nullptr) (*p)->Release();
        *p = nullptr;
    }
    g.ready = false;
    g.failed = false;
}

template <typename Fill>
IDirect3DVertexBuffer9* MakeVertexBuffer(IDirect3DDevice9* device, std::size_t count, Fill fill)
{
    IDirect3DVertexBuffer9* buffer{};
    void* data{};
    const UINT bytes = static_cast<UINT>(count * sizeof(ParticleVertex));
    if (FAILED(device->CreateVertexBuffer(bytes, D3DUSAGE_WRITEONLY, 0, D3DPOOL_MANAGED, &buffer, nullptr))) return nullptr;
    if (FAILED(buffer->Lock(0, bytes, &data, 0)))
    {
        buffer->Release();
        return nullptr;
    }
    fill(static_cast<ParticleVertex*>(data));
    buffer->Unlock();
    return buffer;
}

IDirect3DIndexBuffer9* MakeIndexBuffer(IDirect3DDevice9* device, int items, int vertices, const std::uint16_t* pattern, int indices)
{
    IDirect3DIndexBuffer9* buffer{};
    void* data{};
    const UINT bytes = static_cast<UINT>(items * indices * sizeof(std::uint16_t));
    if (FAILED(device->CreateIndexBuffer(bytes, D3DUSAGE_WRITEONLY, D3DFMT_INDEX16, D3DPOOL_MANAGED, &buffer, nullptr))) return nullptr;
    if (FAILED(buffer->Lock(0, bytes, &data, 0)))
    {
        buffer->Release();
        return nullptr;
    }
    auto* out = static_cast<std::uint16_t*>(data);
    for (int n = 0; n < items; ++n)
        for (int k = 0; k < indices; ++k) *out++ = static_cast<std::uint16_t>(n * vertices + pattern[k]);
    buffer->Unlock();
    return buffer;
}

bool PrepareParticles(IDirect3DDevice9* device)
{
    GpuParticles& g = g_particles;
    if (g.ready) return true;
    if (g.failed) return false;
    g.failed = true;  // until everything below exists
    const D3DVERTEXELEMENT9 elements[] = {
        {0, 0, D3DDECLTYPE_FLOAT4, D3DDECLMETHOD_DEFAULT, D3DDECLUSAGE_POSITION, 0},
        {0, 16, D3DDECLTYPE_FLOAT4, D3DDECLMETHOD_DEFAULT, D3DDECLUSAGE_TEXCOORD, 0},
        {0, 32, D3DDECLTYPE_FLOAT4, D3DDECLMETHOD_DEFAULT, D3DDECLUSAGE_TEXCOORD, 1},
        D3DDECL_END()};
    if (FAILED(device->CreateVertexDeclaration(elements, &g.declaration))) g.declaration = nullptr;
    D3DCAPS9 caps{};
    const bool vs3 = SUCCEEDED(device->GetDeviceCaps(&caps)) && caps.VertexShaderVersion >= D3DVS_VERSION(3, 0);
    g.snow_shader = CreateWeatherShader(device, vs3 ? weather_shaders::flakes3 : weather_shaders::flakes2,
        &IDirect3DDevice9::CreateVertexShader);
    g.rain_shader = CreateWeatherShader(device, weather_shaders::drops2, &IDirect3DDevice9::CreateVertexShader);
    g.flake_pixels = MakeWeatherPixelShader(device, weather_shaders::flake_ps);
    g.drop_pixels = MakeWeatherPixelShader(device, weather_shaders::drop_ps);
    // The same seeds the CPU path uses (see DrawRain / DrawSnow).
    DeviceState& state = g_device_state;
    if (state.snow.empty()) Seed(state.snow, kMaxSnow, 1800.0f, 1300.0f, 70.0f, 150.0f, 2.5f, 6.0f);
    if (state.rain.empty()) Seed(state.rain, kMaxRain, 3000.0f, 2200.0f, 1500.0f, 2100.0f, 55.0f, 110.0f);
    g.snow_vertices = MakeVertexBuffer(device, static_cast<std::size_t>(kMaxSnow) * 4, [&](ParticleVertex* v) {
        static const float corners[4][2] = {{-1.0f, 1.0f}, {1.0f, 1.0f}, {1.0f, -1.0f}, {-1.0f, -1.0f}};
        for (int i = 0; i < kMaxSnow; ++i)
        {
            const Drop& d = state.snow[static_cast<std::size_t>(i)];
            const float u0 = (i & 1) ? 0.5f : 0.0f, v0 = (i & 2) ? 0.5f : 0.0f;
            const float k = static_cast<float>(i) * 0.7548777f;
            const float own = 0.88f + (k - std::floor(k)) * 0.25f;
            const float spin = std::fmod(static_cast<float>(i) * 2.3999632f, 2.0f * kPi);
            for (int c = 0; c < 4; ++c)
                *v++ = {{d.h1, d.h2, d.v, d.speed}, {d.phase, d.length, own, spin},
                    {corners[c][0], corners[c][1], corners[c][0] < 0.0f ? u0 : u0 + 0.5f, corners[c][1] > 0.0f ? v0 : v0 + 0.5f}};
        }
    });
    g.rain_vertices = MakeVertexBuffer(device, static_cast<std::size_t>(kMaxRain) * 6, [&](ParticleVertex* v) {
        // Top-left, top, top-right, bottom-left, bottom (lit), bottom-right.
        static const float corners[6][3] = {{-1, 1, 0}, {0, 1, 0}, {1, 1, 0}, {-1, 0, 0}, {0, 0, 1}, {1, 0, 0}};
        for (int i = 0; i < kMaxRain; ++i)
        {
            const Drop& d = state.rain[static_cast<std::size_t>(i)];
            const float own = 0.5f + std::fmod(static_cast<float>(i) * 0.6180339f, 1.0f) * 0.9f;
            for (int c = 0; c < 6; ++c)
                *v++ = {{d.h1, d.h2, d.v, d.speed}, {d.length, own, 0.0f, 0.0f}, {corners[c][0], corners[c][1], corners[c][2], 0.0f}};
        }
    });
    static const std::uint16_t quad[6] = {0, 1, 2, 0, 2, 3};
    // The CPU's two quads: (top-left, top, bottom, bottom-left) and (top, top-right, bottom-right, bottom).
    static const std::uint16_t streak[12] = {0, 1, 4, 0, 4, 3, 1, 2, 5, 1, 5, 4};
    g.snow_indices = MakeIndexBuffer(device, kMaxSnow, 4, quad, 6);
    g.rain_indices = MakeIndexBuffer(device, kParticleBatch, 6, streak, 12);
    if (g.declaration == nullptr || g.snow_shader == nullptr || g.rain_shader == nullptr || g.snow_vertices == nullptr ||
        g.rain_vertices == nullptr || g.snow_indices == nullptr || g.rain_indices == nullptr)
    {
        LogLine(L"GPU rain and snow unavailable: built on the CPU");
        FreeParticles();
        g.failed = true;
        return false;
    }
    g.failed = false;
    g.ready = true;
    LogLine(L"rain and snow drawn by a vertex shader");
    return true;
}

// The shared constants of both shaders (c0..c7): the eye-relative view and projection, the box.
void SetParticleView(IDirect3DDevice9* device, const Frame& f, const View& view, float box_h, float box_v)
{
    D3DMATRIX v = f.view;
    v._41 = v._42 = v._43 = 0.0f;
    const D3DMATRIX& p = f.projection;
    float m[4][4]{};
    for (int r = 0; r < 4; ++r)
        for (int c = 0; c < 4; ++c)
        {
            float sum = 0.0f;
            for (int k = 0; k < 4; ++k) sum += v.m[r][k] * p.m[k][c];
            m[c][r] = sum;  // transposed: HLSL keeps matrices by column
        }
    device->SetVertexShaderConstantF(0, &m[0][0], 4);
    const auto wrapped = [](double value, double box) { return static_cast<float>(value - box * std::floor(value / box)); };
    const double eye_h1 = At(const_cast<Vec3&>(view.eye), view.h1_axis);
    const double eye_h2 = At(const_cast<Vec3&>(view.eye), view.h2_axis);
    const double eye_v = static_cast<double>(At(const_cast<Vec3&>(view.eye), view.up_axis)) * view.up_sign;
    const float c[4][4] = {
        {view.h1.x, view.h1.y, view.h1.z, box_h},
        {view.h2.x, view.h2.y, view.h2.z, 1.0f / box_h},
        {view.world_up.x, view.world_up.y, view.world_up.z, box_v},
        {wrapped(eye_h1, box_h), wrapped(eye_h2, box_h), wrapped(eye_v, box_v), 1.0f / box_v},
    };
    device->SetVertexShaderConstantF(4, &c[0][0], 4);
}

// The roof map on stage 1 for the particle pixel shader.
void UseParticlePixels(IDirect3DDevice9* device, IDirect3DPixelShader9* shader)
{
    const DeviceState& state = g_device_state;
    if (shader == nullptr || !state.have_roof) return;
    device->SetTexture(1, state.roof);
    device->SetSamplerState(1, D3DSAMP_MINFILTER, D3DTEXF_LINEAR);
    device->SetSamplerState(1, D3DSAMP_MAGFILTER, D3DTEXF_LINEAR);
    device->SetSamplerState(1, D3DSAMP_MIPFILTER, D3DTEXF_NONE);
    device->SetSamplerState(1, D3DSAMP_ADDRESSU, D3DTADDRESS_CLAMP);
    device->SetSamplerState(1, D3DSAMP_ADDRESSV, D3DTADDRESS_CLAMP);
    device->SetPixelShader(shader);
}

void EndParticles(IDirect3DDevice9* device)
{
    device->SetPixelShader(nullptr);
    device->SetTexture(1, nullptr);
    device->SetVertexShader(nullptr);
    device->SetFVF(kColourFvf);
    device->SetIndices(nullptr);
    device->SetStreamSource(0, nullptr, 0, 0);
}

// False: not drawn this way (the CPU path draws instead).
bool DrawSnowGpu(IDirect3DDevice9* device, const Frame& f, const View& view, float pixel_scale)
{
    if (!PrepareParticles(device) || g_device_state.flake == nullptr) return false;
    GpuParticles& g = g_particles;
    const int count = std::min(kMaxSnow, static_cast<int>(kMaxSnow * std::min(1.0f, f.snow / 1.1f)));
    if (count <= 0)
    {
        // Nothing falling: start the integrals again (precision).
        g.snow_time = g.snow_wind[0] = g.snow_wind[1] = 0.0;
        return true;
    }
    const float box_h = 1800.0f, box_v = 1300.0f;
    const float drift = 0.25f + 2.2f * f.storm_wind * std::min(1.0f, f.snow);
    g.snow_time += f.dt;
    g.snow_wind[0] += f.wind[0] * drift * f.dt;
    g.snow_wind[1] += f.wind[1] * drift * f.dt;
    if (g.snow_time > 3600.0) g.snow_time = g.snow_wind[0] = g.snow_wind[1] = 0.0;
    const float light = std::clamp((f.fog[0] + f.fog[1] + f.fog[2]) / 3.0f, 0.2f, 1.0f);
    const float bright = std::clamp(0.65f + 0.4f * light + f.flash, 0.0f, 1.3f);
    const float radius = box_h * 0.5f;
    const Vec3 motion1 = view.h1 * (f.wind[0] * drift) + view.h2 * (f.wind[1] * drift) - view.world_up;
    const Vec3 m_screen1 = view.right * Dot(motion1, view.right) + view.up * Dot(motion1, view.up);
    const float m_len1 = std::sqrt(Dot(m_screen1, m_screen1));
    const Vec3 along = m_len1 > 1e-4f ? m_screen1 * (1.0f / m_len1) : view.up;
    const Vec3 across = Normalized(Cross(along, view.forward));
    SetParticleView(device, f, view, box_h, box_v);
    float c[7][4] = {
        {static_cast<float>(g.snow_time), static_cast<float>(g.snow_wind[0]), static_cast<float>(g.snow_wind[1]), f.indoor * kIndoorClear},
        {view.forward.x, view.forward.y, view.forward.z, radius},
        {along.x, along.y, along.z, m_len1},
        {across.x, across.y, across.z, pixel_scale},
        {bright, std::fabs(f.projection._11), std::fabs(f.projection._22), 0.0f},
        {Dot(across, view.right) * f.projection._11, Dot(across, view.up) * f.projection._22,
            Dot(along, view.right) * f.projection._11, Dot(along, view.up) * f.projection._22},
        {},
    };
    RoofConstant(view, c[6]);
    device->SetVertexShaderConstantF(8, &c[0][0], 7);
    UseTexture(device, g_device_state.flake);
    UseParticlePixels(device, g.flake_pixels);
    device->SetSamplerState(0, D3DSAMP_MIPFILTER, D3DTEXF_LINEAR);
    device->SetVertexDeclaration(g.declaration);
    device->SetVertexShader(g.snow_shader);
    device->SetStreamSource(0, g.snow_vertices, 0, sizeof(ParticleVertex));
    device->SetIndices(g.snow_indices);
    device->DrawIndexedPrimitive(D3DPT_TRIANGLELIST, 0, 0, static_cast<UINT>(count) * 4, 0, static_cast<UINT>(count) * 2);
    EndParticles(device);
    device->SetSamplerState(0, D3DSAMP_MIPFILTER, D3DTEXF_NONE);
    device->SetTexture(0, nullptr);
    device->SetTextureStageState(0, D3DTSS_COLOROP, D3DTOP_SELECTARG2);
    device->SetTextureStageState(0, D3DTSS_ALPHAOP, D3DTOP_SELECTARG2);
    return true;
}

bool DrawRainGpu(IDirect3DDevice9* device, const Frame& f, const View& view, float pixel_scale)
{
    if (!PrepareParticles(device)) return false;
    GpuParticles& g = g_particles;
    const int count = std::min(kMaxRain, static_cast<int>(kMaxRain * std::min(1.0f, f.rain / 0.9f)));
    if (count <= 0)
    {
        g.rain_time = g.rain_wind[0] = g.rain_wind[1] = 0.0;
        return true;
    }
    const float box_h = 3000.0f, box_v = 2200.0f;
    const float slant = 0.12f + 0.3f * f.storm_wind;
    g.rain_time += f.dt;
    g.rain_wind[0] += f.wind[0] * slant * f.dt;
    g.rain_wind[1] += f.wind[1] * slant * f.dt;
    if (g.rain_time > 3600.0) g.rain_time = g.rain_wind[0] = g.rain_wind[1] = 0.0;
    const Vec3 wind = view.h1 * (f.wind[0] * slant) + view.h2 * (f.wind[1] * slant);
    const Vec3 fall = Normalized(view.world_up * -1.0f + wind);
    const float light = std::clamp((f.fog[0] + f.fog[1] + f.fog[2]) / 3.0f, 0.15f, 1.0f);
    const float bright = std::clamp(0.35f + 0.65f * light + f.flash * 0.8f, 0.0f, 1.3f);
    const float base_alpha = std::clamp(0.2f + 0.2f * f.rain, 0.0f, 0.5f);
    SetParticleView(device, f, view, box_h, box_v);
    float c[5][4] = {
        {static_cast<float>(g.rain_time), static_cast<float>(g.rain_wind[0]), static_cast<float>(g.rain_wind[1]), f.indoor * kIndoorClear},
        {view.forward.x, view.forward.y, view.forward.z, box_h * 0.5f},
        {fall.x, fall.y, fall.z, pixel_scale},
        {0.72f * bright, 0.77f * bright, 0.86f * bright, base_alpha},
        {},
    };
    RoofConstant(view, c[4]);
    device->SetVertexShaderConstantF(8, &c[0][0], 5);
    device->SetTexture(0, nullptr);
    UseParticlePixels(device, g.drop_pixels);
    device->SetVertexDeclaration(g.declaration);
    device->SetVertexShader(g.rain_shader);
    device->SetIndices(g.rain_indices);
    device->SetStreamSource(0, g.rain_vertices, 0, sizeof(ParticleVertex));
    for (int first = 0; first < count; first += kParticleBatch)
    {
        const int n = std::min(kParticleBatch, count - first);
        // The batch's vertices through the base vertex (no stream offsets: not every old GPU has them).
        device->DrawIndexedPrimitive(D3DPT_TRIANGLELIST, first * 6, 0, static_cast<UINT>(n) * 6, 0, static_cast<UINT>(n) * 4);
    }
    EndParticles(device);
    return true;
}

// ---- figure mask -------------------------------------------------------------

// Figures (characters, creatures) set a stencil bit while they draw (see
// d3d_queue::SetFigureMarks), name plates another (SetPlateMarks). Turned
// into a texture here, while the depth buffer is still bound: red is 0 on
// figures and plates (the ground pass leaves cloaks, armour and names
// alone), green is 0 on plates (no fog over a name). Then the bits are
// cleared for the next frame.
void DrawFigureMask(IDirect3DDevice9* device, const D3DSURFACE_DESC& target, const D3DVIEWPORT9& viewport)
{
    DeviceState& state = g_device_state;
    state.figure_mask_ready = false;
    if (state.figure_mask != nullptr)
    {
        D3DSURFACE_DESC desc{};
        state.figure_mask->GetLevelDesc(0, &desc);
        if (desc.Width != target.Width || desc.Height != target.Height)
        {
            state.figure_mask->Release();
            state.figure_mask = nullptr;
        }
    }
    if (state.figure_mask == nullptr &&
        FAILED(device->CreateTexture(target.Width, target.Height, 1, D3DUSAGE_RENDERTARGET, D3DFMT_A8R8G8B8, D3DPOOL_DEFAULT,
            &state.figure_mask, nullptr)))
    {
        state.figure_mask = nullptr;
        return;
    }
    IDirect3DSurface9* back{};
    IDirect3DSurface9* mask{};
    if (FAILED(device->GetRenderTarget(0, &back)) || back == nullptr) return;
    state.figure_mask->GetSurfaceLevel(0, &mask);
    if (mask == nullptr)
    {
        back->Release();
        return;
    }
    device->SetRenderTarget(0, mask);
    device->Clear(0, nullptr, D3DCLEAR_TARGET, 0xFFFFFFFFU, 1.0f, 0);
    device->SetRenderState(D3DRS_ZENABLE, D3DZB_FALSE);
    device->SetRenderState(D3DRS_ALPHABLENDENABLE, FALSE);
    device->SetRenderState(D3DRS_STENCILENABLE, TRUE);
    device->SetRenderState(D3DRS_TWOSIDEDSTENCILMODE, FALSE);
    device->SetRenderState(D3DRS_STENCILFUNC, D3DCMP_EQUAL);
    device->SetRenderState(D3DRS_STENCILPASS, D3DSTENCILOP_KEEP);
    device->SetRenderState(D3DRS_STENCILFAIL, D3DSTENCILOP_KEEP);
    device->SetRenderState(D3DRS_STENCILZFAIL, D3DSTENCILOP_KEEP);
    device->SetPixelShader(nullptr);
    device->SetTexture(0, nullptr);
    device->SetTextureStageState(0, D3DTSS_COLOROP, D3DTOP_SELECTARG2);
    device->SetTextureStageState(0, D3DTSS_COLORARG2, D3DTA_DIFFUSE);
    device->SetTextureStageState(0, D3DTSS_ALPHAOP, D3DTOP_SELECTARG2);
    device->SetTextureStageState(0, D3DTSS_ALPHAARG2, D3DTA_DIFFUSE);
    device->SetRenderState(D3DRS_STENCILREF, d3d_queue::kFigureStencil);
    device->SetRenderState(D3DRS_STENCILMASK, d3d_queue::kFigureStencil);
    device->SetRenderState(D3DRS_COLORWRITEENABLE, D3DCOLORWRITEENABLE_RED);
    DrawScreenQuad(device, static_cast<float>(target.Width), static_cast<float>(target.Height), 0xFF000000U);
    device->SetRenderState(D3DRS_STENCILREF, d3d_queue::kPlateStencil);
    device->SetRenderState(D3DRS_STENCILMASK, d3d_queue::kPlateStencil);
    device->SetRenderState(D3DRS_COLORWRITEENABLE, D3DCOLORWRITEENABLE_RED | D3DCOLORWRITEENABLE_GREEN);
    DrawScreenQuad(device, static_cast<float>(target.Width), static_cast<float>(target.Height), 0xFF000000U);
    device->SetRenderState(D3DRS_COLORWRITEENABLE, 0xF);
    device->SetRenderState(D3DRS_STENCILENABLE, FALSE);
    device->Clear(0, nullptr, D3DCLEAR_STENCIL, 0, 1.0f, 0);
    device->SetRenderTarget(0, back);
    device->SetViewport(&viewport);
    device->SetRenderState(D3DRS_ALPHABLENDENABLE, TRUE);
    device->SetRenderState(D3DRS_ZENABLE, D3DZB_TRUE);
    mask->Release();
    back->Release();
    state.figure_mask_ready = true;
}

// ---- wet ground ------------------------------------------------------------

// Rain wets the ground: surfaces facing up (terrain, roads, roofs) darken and
// take a faint sheen of the sky at low angles. Normals come from the depth buffer: each pixel's world
// position against its neighbours', taking the side across no edge. The
// result multiplies and adds onto the frame in one blend (ONE, SRCALPHA).

// Diagnostics: wet passes drawn; time in DrawSnow (worker thread).
double g_snow_us{};
int g_snow_frames{};
std::atomic<int> g_count_wet{};

void SetLinearClamp(IDirect3DDevice9* device, DWORD stage);

// Returns true when both snow-layer render targets were written.
bool DrawWet(IDirect3DDevice9* device, const Frame& f, const View& view, const D3DSURFACE_DESC& target, float far_plane, bool layer = false, float shaft_gain = 0.0f)
{
    if (f.wet <= 0.01f && f.splash <= 0.01f && f.snow_cover <= 0.01f) return false;
    DeviceState& state = g_device_state;
    // Two variants of one source (ps_2_b has too few constant registers for
    // both): rain (wet ground, splashes, glint) and snow (settled snow).
    const int q = g_settings.low ? 1 : 0;
    if (!state.noise) return false;
    if (layer)
    {
        if (!state.snow_haze_shader[q])
            state.snow_haze_shader[q] = MakeWeatherPixelShader(device, q ? weather_shaders::layer_low : weather_shaders::layer_high);
        if (!state.snow_haze_shader[q]) return false;
    }
    else
    {
        if (!state.wet_shader[q] && !state.wet_shader_failed[q])
        {
            state.wet_shader[q] = MakeWeatherPixelShader(device, q ? weather_shaders::rain_low : weather_shaders::rain_high);
            D3DCAPS9 caps{};
            if (SUCCEEDED(device->GetDeviceCaps(&caps)) && caps.PixelShaderVersion >= D3DPS_VERSION(3, 0))
                state.snow_shader[q] = MakeWeatherPixelShader(device, q ? weather_shaders::snow3_low : weather_shaders::snow3_high);
            if (!state.snow_shader[q])
                state.snow_shader[q] = MakeWeatherPixelShader(device, q ? weather_shaders::snow2_low : weather_shaders::snow2_high);
            state.wet_shader_failed[q] = !state.wet_shader[q] || !state.snow_shader[q];
        }
        if (!state.wet_shader[q] || !state.snow_shader[q]) return false;
    }
    ++g_count_wet;
    const float sheen[3] = {std::clamp(f.fog_rgb[0] * 1.15f + 0.05f, 0.0f, 1.0f),
        std::clamp(f.fog_rgb[1] * 1.15f + 0.05f, 0.0f, 1.0f), std::clamp(f.fog_rgb[2] * 1.15f + 0.08f, 0.0f, 1.0f)};
    // The frame's light and shadow, for shading settled snow: three
    // downsizes of the back buffer (each linear, so no texture detail survives).
    bool have_light = false;
    if (f.snow_cover > 0.01f && g_settings.snow_shade)
    {
        const UINT div[3] = {4, 16, 64};
        bool ok = true;
        for (int k = 0; k < 3 && ok; ++k)
        {
            const UINT w = std::max(4U, target.Width / div[k]), h = std::max(4U, target.Height / div[k]);
            if (state.light[k] != nullptr)
            {
                D3DSURFACE_DESC desc{};
                state.light[k]->GetLevelDesc(0, &desc);
                if (desc.Width != w || desc.Height != h)
                {
                    state.light[k]->Release();
                    state.light[k] = nullptr;
                }
            }
            if (state.light[k] == nullptr &&
                FAILED(device->CreateTexture(w, h, 1, D3DUSAGE_RENDERTARGET, D3DFMT_A8R8G8B8, D3DPOOL_DEFAULT, &state.light[k], nullptr)))
            {
                state.light[k] = nullptr;
                ok = false;
            }
        }
        IDirect3DSurface9* back{};
        if (ok && SUCCEEDED(device->GetRenderTarget(0, &back)) && back != nullptr)
        {
            IDirect3DSurface9* previous = back;
            previous->AddRef();
            for (int k = 0; k < 3 && ok; ++k)
            {
                IDirect3DSurface9* level{};
                state.light[k]->GetSurfaceLevel(0, &level);
                ok = level != nullptr && SUCCEEDED(device->StretchRect(previous, nullptr, level, nullptr, D3DTEXF_LINEAR));
                previous->Release();
                previous = level;
            }
            if (previous != nullptr) previous->Release();
            back->Release();
            have_light = ok;
        }
    }
    // The roof map (UpdateRoof, this frame).
    const bool have_roof = state.have_roof;
    // Under a roof, the ground near the camera stays dry and bare only when
    // there is no roof map. With the map, each point checks what is above it,
    // so open ground beside a shelter keeps its snow.
    const float dry_radius = have_roof ? 0.0f : f.indoor * kIndoorClear;
    // Snow lit like the sky around it: near white by day, grey-blue at dusk.
    float snow_tone[3];
    for (int k = 0; k < 3; ++k) snow_tone[k] = std::clamp(0.35f + f.fog_rgb[k] * 0.75f + (k == 2 ? 0.04f : 0.0f), 0.0f, 0.97f);
    const float c[14][4] = {
        {1.0f / f.projection._11, 1.0f / f.projection._22, f.projection._33, f.projection._43},
        {view.right.x, view.right.y, view.right.z, 1.0f / static_cast<float>(target.Width)},
        {view.up.x, view.up.y, view.up.z, 1.0f / static_cast<float>(target.Height)},
        {view.forward.x, view.forward.y, view.forward.z, far_plane},
        {view.world_up.x, view.world_up.y, view.world_up.z, std::min(1.2f, f.wet)},
        {sheen[0], sheen[1], sheen[2], 0.0f},
        {view.h1.x, view.h1.y, view.h1.z, 1.0f / 380.0f},
        {view.h2.x, view.h2.y, view.h2.z, 0.0f},
        {view.eye.x, view.eye.y, view.eye.z, 0.0f},
        {f.sun[0], f.sun[1], f.sun[2], f.have_sun ? std::clamp(1.0f - 1.5f * f.rain, 0.0f, 1.0f) : 0.0f},
        {f.sun_colour[0], f.sun_colour[1], f.sun_colour[2], 0.0f},
        {std::fmod(f.time, 1000.0f), std::clamp(f.splash * 0.9f, 0.0f, 0.9f), dry_radius, !layer && state.figure_mask_ready ? (g_settings.debug_normals > 0 ? 1.0f + g_settings.debug_normals : 0.0f) : 1.0f},
        {snow_tone[0], snow_tone[1], snow_tone[2], std::clamp(f.snow_cover, 0.0f, 1.0f)},
        {state.roof_origin[0], state.roof_origin[1], 1.0f / (kRoofCell * kRoofGrid), have_roof ? 1.0f : 0.0f},
    };
    device->SetRenderState(D3DRS_ZENABLE, D3DZB_FALSE);
    device->SetRenderState(D3DRS_ALPHABLENDENABLE, !layer);
    device->SetRenderState(D3DRS_SRCBLEND, D3DBLEND_ONE);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_SRCALPHA);
    device->SetTexture(0, state.depth_texture);
    SetPointSampler(device, 0);
    device->SetTexture(1, state.noise);
    device->SetSamplerState(1, D3DSAMP_MINFILTER, D3DTEXF_LINEAR);
    device->SetSamplerState(1, D3DSAMP_MAGFILTER, D3DTEXF_LINEAR);
    device->SetSamplerState(1, D3DSAMP_MIPFILTER, D3DTEXF_LINEAR);
    device->SetSamplerState(1, D3DSAMP_ADDRESSU, D3DTADDRESS_WRAP);
    device->SetSamplerState(1, D3DSAMP_ADDRESSV, D3DTADDRESS_WRAP);
    if (!layer)
    {
        device->SetTexture(2, state.figure_mask_ready ? state.figure_mask : nullptr);
        SetPointSampler(device, 2);
    }
    device->SetTexture(5, have_roof ? state.roof : nullptr);
    device->SetSamplerState(5, D3DSAMP_MINFILTER, D3DTEXF_LINEAR);
    device->SetSamplerState(5, D3DSAMP_MAGFILTER, D3DTEXF_LINEAR);
    device->SetSamplerState(5, D3DSAMP_MIPFILTER, D3DTEXF_NONE);
    device->SetSamplerState(5, D3DSAMP_ADDRESSU, D3DTADDRESS_CLAMP);
    device->SetSamplerState(5, D3DSAMP_ADDRESSV, D3DTADDRESS_CLAMP);
    if (!layer)
    {
        device->SetTexture(3, have_light ? state.light[1] : nullptr);
        device->SetTexture(4, have_light ? state.light[2] : nullptr);
        SetLinearClamp(device, 3);
        SetLinearClamp(device, 4);
    }
    IDirect3DPixelShader9* shader = f.snow_cover > 0.01f ? state.snow_shader[q] : state.wet_shader[q];
    if (layer)
    {
        shader = state.snow_haze_shader[q];
        const float glow = f.have_sun ? 0.55f : 0.0f;
        const float haze[4][4] = {
            {f.fog_rgb[0], f.fog_rgb[1], f.fog_rgb[2], f.fog_haze},
            {f.sun_colour[0] * glow, f.sun_colour[1] * glow, f.sun_colour[2] * glow, std::clamp(1.0f - f.gloom + f.flash * 0.6f, 0.35f, 1.0f)},
            {f.fog_floor, f.fog_falloff, f.fog_noise, shaft_gain},
            {std::fmod(f.time * 0.004f, 1.0f), std::fmod(f.time * 0.0013f, 1.0f),
                std::fmod(f.time * -0.007f, 1.0f), std::fmod(f.time * 0.003f, 1.0f)},
        };
        device->SetPixelShaderConstantF(14, &haze[0][0], 4);
        if (shaft_gain > 0)
        {
            const View& sample = state.shaft_view;
            const float projection[3][4] = {
                {sample.right.x, sample.right.y, sample.right.z, 0.5f * state.shaft_proj_x},
                {sample.up.x, sample.up.y, sample.up.z, -0.5f * state.shaft_proj_y},
                {sample.forward.x, sample.forward.y, sample.forward.z, 0}
            };
            device->SetPixelShaderConstantF(18, projection[0], 3);
        }
        device->SetTexture(6, shaft_gain > 0 ? state.mask : nullptr);
        SetLinearClamp(device, 6);
        UseSunOpen(device, 7);
    }
    device->SetPixelShader(shader);
    device->SetPixelShaderConstantF(0, &c[0][0], 14);
    if (layer) DrawWeatherScreen(device, state.layer_width, state.layer_height, ScreenPass::Layer);
    else DrawScreenQuad(device, static_cast<float>(target.Width), static_cast<float>(target.Height), 0xffffffff);
    device->SetPixelShader(nullptr);
    device->SetTexture(0, nullptr);
    device->SetTexture(1, nullptr);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA);
    device->SetRenderState(D3DRS_ZENABLE, D3DZB_TRUE);
    if (layer)
    {
        device->SetTexture(6, nullptr);
        device->SetTexture(7, nullptr);
    }
    return layer;
}

// ---- sun shafts ------------------------------------------------------------

// Three reduced-resolution passes (classic screen-space light shafts, with the depth
// to say what is open sky):
//  1. mask: open-sky pixels (cleared depth) glow by how close they look to the
//     sun, plus the frame's own bright sky; everything solid is black, so
//     buildings, hills and trees cut the light into shafts.
//  2. a long radial blur of the mask toward the sun, dithered per pixel so the
//     steps don't show as bands,
//  3. a short second blur of that, which smooths the rays,
// then added over the frame, warm and strong with a low sun and more fog.


bool PrepareShafts(IDirect3DDevice9* device, const D3DSURFACE_DESC& target, UINT divisor)
{
    DeviceState& state = g_device_state;
    if (state.shaft_mask_shader == nullptr && !state.ray_shader_failed)
    {
        state.shaft_mask_shader = MakeWeatherPixelShader(device, weather_shaders::shaft_mask);
        state.ray_shader = MakeWeatherPixelShader(device, weather_shaders::shaft_blur);
        state.ray_shader_failed = state.shaft_mask_shader == nullptr || state.ray_shader == nullptr;
    }
    if (state.ray_shader_failed) return false;
    // The two 32-tap blurs only need broad rays through heavy snowfall.
    const UINT w = std::max(64U, target.Width / divisor);
    const UINT h = std::max(64U, target.Height / divisor);
    if (state.scene != nullptr && (state.rays_width != w || state.rays_height != h))
    {
        state.shaft_sample_time = 0;
        for (IDirect3DTexture9** t : {&state.scene, &state.rays, &state.mask})
        {
            if (*t != nullptr) (*t)->Release();
            *t = nullptr;
        }
    }
    if (state.scene == nullptr)
    {
        for (IDirect3DTexture9** t : {&state.scene, &state.rays, &state.mask})
        {
            if (FAILED(device->CreateTexture(w, h, 1, D3DUSAGE_RENDERTARGET, D3DFMT_A8R8G8B8, D3DPOOL_DEFAULT, t, nullptr)))
            {
                *t = nullptr;
                state.ray_shader_failed = true;
                return false;
            }
        }
        state.rays_width = w;
        state.rays_height = h;
    }
    return true;
}

// How much the rays fade over a white frame (0 = plain add, 1 = screen).
// ground.hlsl uses the same value for the blizzard haze.
constexpr float kShaftKnee = 0.6f;

// Diagnostics: shaft passes drawn, and where the sun last was on screen.
std::atomic<int> g_count_shafts{};
float g_shaft_u{-9.0f}, g_shaft_v{-9.0f}, g_shaft_strength{};

void SetLinearClamp(IDirect3DDevice9* device, DWORD stage)
{
    device->SetSamplerState(stage, D3DSAMP_MINFILTER, D3DTEXF_LINEAR);
    device->SetSamplerState(stage, D3DSAMP_MAGFILTER, D3DTEXF_LINEAR);
    device->SetSamplerState(stage, D3DSAMP_MIPFILTER, D3DTEXF_NONE);
    device->SetSamplerState(stage, D3DSAMP_ADDRESSU, D3DTADDRESS_CLAMP);
    device->SetSamplerState(stage, D3DSAMP_ADDRESSV, D3DTADDRESS_CLAMP);
}

float DrawSunShafts(IDirect3DDevice9* device, const Frame& f, const View& view, const D3DSURFACE_DESC& target, IDirect3DSurface9* bake_target = nullptr)
{
    const bool bake = bake_target != nullptr;
    if (!f.have_sun || f.shafts <= 0.01f || g_settings.low) return 0.0f;
    const Vec3 sun{f.sun[0], f.sun[1], f.sun[2]};
    const float above = Dot(sun, view.world_up);
    const float facing = Dot(sun, view.forward);
    if (above < -0.03f || facing < 0.02f) return 0.0f;
    // Where the sun is on screen; it may be off it (rays still stream in).
    const Vec3 far_point = view.eye + sun * 20000.0f;
    const D3DMATRIX& v = f.view;
    const D3DMATRIX& p = f.projection;
    const float vx = far_point.x * v._11 + far_point.y * v._21 + far_point.z * v._31 + v._41;
    const float vy = far_point.x * v._12 + far_point.y * v._22 + far_point.z * v._32 + v._42;
    const float vz = far_point.x * v._13 + far_point.y * v._23 + far_point.z * v._33 + v._43;
    if (vz <= 1.0f) return 0.0f;
    const float u = (vx * p._11 + vz * p._31) / vz * 0.5f + 0.5f;
    const float w = -(vy * p._22 + vz * p._32) / vz * 0.5f + 0.5f;
    // Fade out as the sun goes off screen: gone about a screen beyond the edge.
    const float outside = std::max({0.0f, -u, u - 1.0f, -w * 0.6f, (w - 1.0f) * 0.6f});
    const float on_screen = std::clamp(1.0f - outside / 1.1f, 0.0f, 1.0f);
    // Golden hour: strongest near the horizon, fading as the sun climbs.
    const float low = 1.0f - std::clamp(above / 0.5f, 0.0f, 1.0f);
    const float rise = std::clamp((above + 0.03f) / 0.08f, 0.0f, 1.0f);
    const float strength = f.shafts * on_screen * rise * std::clamp(facing * 1.8f, 0.0f, 1.0f) * (0.45f + 0.9f * low) *
        (0.6f + 0.8f * std::min(1.0f, f.fog_density));
    if (strength <= 0.01f || !PrepareShafts(device, target, bake ? 8U : (f.snow > 0.75f ? 4U : 2U))) return 0.0f;
    DeviceState& state = g_device_state;
    // How much light the rays add: half the first version (0.4, cap 0.5),
    // which blew out 70-95% of the sky round a midday or blizzard sun.
    const float gain = std::min(0.245f, strength * 0.196f);
    const ULONGLONG now = GetTickCount64();
    const Vec3 offset = view.eye - state.shaft_view.eye;
    // Reproject the blurred light between nearby views. The ground, haze,
    // silhouettes and flakes still use the current frame. Bound translation
    // and rotation to limit parallax at the edges of nearby occluders.
    if (bake && state.shaft_sample_time && now - state.shaft_sample_time < 32 &&
        Dot(offset, offset) <= 144.0f && Dot(view.forward, state.shaft_view.forward) > 0.99939f &&
        Dot(view.up, state.shaft_view.up) > 0.99939f && Dot(sun, state.shaft_sun) > 0.99999f &&
        p._11 == state.shaft_proj_x && p._22 == state.shaft_proj_y &&
        std::fabs(f.fog_density - state.shaft_fog) < 0.01f && f.flash == state.shaft_flash)
        return gain;
    state.shaft_sample_time = 0;
    ++g_count_shafts;
    g_shaft_u = u;
    g_shaft_v = w;
    g_shaft_strength = strength;

    IDirect3DSurface9* back = bake_target;
    if (!bake && (FAILED(device->GetRenderTarget(0, &back)) || !back)) return 0.0f;
    IDirect3DSurface9* surfaces[3]{};
    state.scene->GetSurfaceLevel(0, &surfaces[0]);
    state.mask->GetSurfaceLevel(0, &surfaces[1]);
    state.rays->GetSurfaceLevel(0, &surfaces[2]);
    const auto release = [&] {
        for (IDirect3DSurface9* s : surfaces)
            if (s != nullptr) s->Release();
        if (!bake) back->Release();
    };
    if (surfaces[0] == nullptr || surfaces[1] == nullptr || surfaces[2] == nullptr ||
        FAILED(device->StretchRect(back, nullptr, surfaces[0], nullptr, D3DTEXF_LINEAR)))
    {
        release();
        return 0.0f;
    }
    D3DVIEWPORT9 quarter{0, 0, state.rays_width, state.rays_height, 0.0f, 1.0f};
    device->SetRenderState(D3DRS_ZENABLE, D3DZB_FALSE);
    device->SetRenderState(D3DRS_ALPHABLENDENABLE, FALSE);

    // Sun colour, warmer the lower it is.
    float colour[3];
    const float warm[3] = {1.0f, 0.72f, 0.42f};
    for (int k = 0; k < 3; ++k)
    {
        const float c = std::clamp(f.sun_colour[k], 0.0f, 1.2f);
        colour[k] = c + (warm[k] * std::max(0.6f, c) - c) * low * 0.8f;
    }

    // 1. Mask.
    device->SetRenderTarget(0, surfaces[1]);
    device->SetViewport(&quarter);
    device->SetTexture(0, state.scene);
    SetLinearClamp(device, 0);
    device->SetTexture(1, state.depth_texture);
    SetPointSampler(device, 1);
    UseSunOpen(device, 2);
    device->SetPixelShader(state.shaft_mask_shader);
    const float fogginess = std::clamp((f.fog_density - 0.18f) * 1.4f, 0.0f, 0.85f);
    const float mask_constants[6][4] = {
        {view.right.x, view.right.y, view.right.z, 1.0f / std::max(0.05f, p._11)},
        {view.up.x, view.up.y, view.up.z, 1.0f / std::max(0.05f, p._22)},
        {view.forward.x, view.forward.y, view.forward.z, 0.0f},
        {sun.x, sun.y, sun.z, 0.62f},
        {colour[0], colour[1], colour[2], 1.0f},
        {p._33, p._43, fogginess, 900.0f},
    };
    device->SetPixelShaderConstantF(1, &mask_constants[0][0], 6);
    DrawWeatherScreen(device, state.rays_width, state.rays_height, ScreenPass::Shafts);
    device->SetTexture(1, nullptr);
    device->SetTexture(2, nullptr);

    // 2. Long blur toward the sun.
    device->SetPixelShader(state.ray_shader);
    device->SetRenderTarget(0, surfaces[2]);
    device->SetViewport(&quarter);
    device->SetTexture(0, state.mask);
    SetLinearClamp(device, 0);
    const float long_blur[2][4] = {{u, w, 0.9f, 0.95f}, {1.6f, 0.0f, 0.0f, 0.0f}};
    device->SetPixelShaderConstantF(0, &long_blur[0][0], 2);
    DrawWeatherScreen(device, state.rays_width, state.rays_height, ScreenPass::Shafts);

    // 3. Short blur of that.
    device->SetRenderTarget(0, surfaces[1]);
    device->SetViewport(&quarter);
    device->SetTexture(0, state.rays);
    const float short_blur[2][4] = {{u, w, 0.22f, 0.985f}, {1.15f, 0.0f, 0.0f, 0.0f}};
    device->SetPixelShaderConstantF(0, &short_blur[0][0], 2);
    DrawWeatherScreen(device, state.rays_width, state.rays_height, ScreenPass::Shafts);
    device->SetPixelShader(nullptr);

    if (bake)
    {
        // The caller binds the snow targets next and restores the original
        // back buffer after the bake. Avoid a full-size target round trip.
        device->SetTexture(0, nullptr);
        state.shaft_view = view;
        state.shaft_sun = sun;
        state.shaft_proj_x = p._11;
        state.shaft_proj_y = p._22;
        state.shaft_fog = f.fog_density;
        state.shaft_flash = f.flash;
        state.shaft_sample_time = now;
        release();
        return gain;
    }
    // Added over the frame, fading out over what is already bright: the rays'
    // alpha is their brightness, so frame + rays - knee * rays * frame, and a
    // sky that is near white round the sun keeps its shading instead of
    // clipping. Rays over trees, walls and hills keep most of their light.
    device->SetRenderTarget(0, back);
    D3DVIEWPORT9 full{0, 0, target.Width, target.Height, 0.0f, 1.0f};
    device->SetViewport(&full);
    device->SetRenderState(D3DRS_ALPHABLENDENABLE, TRUE);
    device->SetRenderState(D3DRS_SRCBLEND, D3DBLEND_ONE);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA);
    UseTexture(device, state.mask);
    DrawScreenQuad(device, static_cast<float>(target.Width), static_cast<float>(target.Height),
        D3DCOLOR_COLORVALUE(gain, gain, gain, gain * kShaftKnee));
    device->SetTexture(0, nullptr);
    device->SetTextureStageState(0, D3DTSS_COLOROP, D3DTOP_SELECTARG2);
    device->SetTextureStageState(0, D3DTSS_ALPHAOP, D3DTOP_SELECTARG2);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA);
    device->SetRenderState(D3DRS_ZENABLE, D3DZB_TRUE);
    release();
    return gain;
}

// After a pass: the effect layers cleared (black, white) and handed to
// d3d_queue, so the next frame's spell effects draw into them.
void ArmEffectLayers(IDirect3DDevice9* device, const D3DSURFACE_DESC& target, const D3DVIEWPORT9& viewport, bool plates)
{
    DeviceState& state = g_device_state;
    DeviceState::LayerPair& pair = plates ? state.plates : state.effects;
    const auto set_layers = plates ? d3d_queue::SetPlateLayers : d3d_queue::SetEffectLayers;
    const std::uint32_t pending = plates ? d3d_queue::PlatesPending() : d3d_queue::EffectsPending();
    // Nothing drew into them: still clear, kept for the next frame.
    if (pair.layers[1] != nullptr && pair.armed_pass != ~0U && pending == 0)
    {
        D3DSURFACE_DESC desc{};
        pair.layers[1]->GetLevelDesc(0, &desc);
        if (desc.Width == target.Width && desc.Height == target.Height)
        {
            pair.armed_pass = state.effect_pass;
            return;
        }
    }
    pair.armed_pass = ~0U;
    if (pair.layers[0] != nullptr)
    {
        D3DSURFACE_DESC desc{};
        pair.layers[0]->GetLevelDesc(0, &desc);
        if (desc.Width != target.Width || desc.Height != target.Height)
        {
            set_layers(nullptr, nullptr);
            for (int i = 0; i < 2; ++i)
            {
                pair.surfaces[i]->Release();
                pair.layers[i]->Release();
                pair.surfaces[i] = nullptr;
                pair.layers[i] = nullptr;
            }
        }
    }
    for (int i = 0; i < 2 && pair.layers[1] == nullptr; ++i)
    {
        if (FAILED(device->CreateTexture(target.Width, target.Height, 1, D3DUSAGE_RENDERTARGET, D3DFMT_A8R8G8B8, D3DPOOL_DEFAULT,
                &pair.layers[i], nullptr)) ||
            FAILED(pair.layers[i]->GetSurfaceLevel(0, &pair.surfaces[i])))
        {
            for (int k = 0; k < 2; ++k)
            {
                if (pair.surfaces[k] != nullptr) pair.surfaces[k]->Release();
                if (pair.layers[k] != nullptr) pair.layers[k]->Release();
                pair.surfaces[k] = nullptr;
                pair.layers[k] = nullptr;
            }
            return;
        }
        if (i == 0)
        {
            wchar_t line[160];
            swprintf_s(line, plates ? L"plate layers %ux%u over a back buffer of format %d" : L"effect layers %ux%u over a back buffer of format %d", target.Width, target.Height,
                static_cast<int>(target.Format));
            LogLine(line);
        }
    }
    IDirect3DSurface9* back{};
    if (FAILED(device->GetRenderTarget(0, &back)) || back == nullptr) return;
    bool cleared = true;
    for (int i = 0; i < 2; ++i)
        cleared = cleared && SUCCEEDED(device->SetRenderTarget(0, pair.surfaces[i])) &&
            SUCCEEDED(device->Clear(0, nullptr, D3DCLEAR_TARGET, i == 0 ? 0xFF000000U : 0xFFFFFFFFU, 1.0f, 0));
    if (cleared)
    {
        set_layers(pair.surfaces[0], pair.surfaces[1]);
        pair.armed_pass = state.effect_pass;
    }
    else set_layers(nullptr, nullptr);
    device->SetRenderTarget(0, back);
    device->SetViewport(&viewport);
    back->Release();
}

// The frame's spell effects (or name plates) over the finished weather:
// scene x T, then + C.
// Only what this frame drew (armed by the pass before; after a gap the layers
// may hold older frames' effects too, and are dropped).
void DrawEffects(IDirect3DDevice9* device, const D3DSURFACE_DESC& target, bool plates)
{
    DeviceState& state = g_device_state;
    DeviceState::LayerPair& pair = plates ? state.plates : state.effects;
    const std::uint32_t pending = plates ? d3d_queue::PlatesPending() : d3d_queue::EffectsPending();
    if (pair.layers[1] == nullptr || pending == 0 ||
        pair.armed_pass + 1 != state.effect_pass)
        return;
    device->SetRenderState(D3DRS_ZENABLE, D3DZB_FALSE);
    device->SetRenderState(D3DRS_STENCILENABLE, FALSE);
    device->SetRenderState(D3DRS_ALPHABLENDENABLE, TRUE);
    device->SetRenderState(D3DRS_COLORWRITEENABLE, 0x7);
    device->SetVertexShader(nullptr);
    device->SetPixelShader(nullptr);
    device->SetTextureStageState(1, D3DTSS_COLOROP, D3DTOP_DISABLE);
    device->SetTextureStageState(1, D3DTSS_ALPHAOP, D3DTOP_DISABLE);
    UseTexture(device, pair.layers[1]);
    SetPointSampler(device, 0);
    device->SetRenderState(D3DRS_SRCBLEND, D3DBLEND_ZERO);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_SRCCOLOR);
    DrawWeatherScreen(device, target.Width, target.Height, ScreenPass::Composite);
    device->SetTexture(0, pair.layers[0]);
    device->SetRenderState(D3DRS_SRCBLEND, D3DBLEND_ONE);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_ONE);
    DrawWeatherScreen(device, target.Width, target.Height, ScreenPass::Composite);
    device->SetTexture(0, nullptr);
    device->SetTextureStageState(0, D3DTSS_COLOROP, D3DTOP_SELECTARG2);
    device->SetTextureStageState(0, D3DTSS_ALPHAOP, D3DTOP_SELECTARG2);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA);
    device->SetRenderState(D3DRS_COLORWRITEENABLE, 0xF);
}

// Name plates drew into their layers this frame (armed by the pass before).
bool PlatesWaiting()
{
    const DeviceState& state = g_device_state;
    return state.plates.layers[1] != nullptr && d3d_queue::PlatesPending() > 0 &&
        state.plates.armed_pass + 1 == state.effect_pass;
}

// At the start of the pass: the back buffer holds the scene the plates were
// drawn over (they went to their layers), before any weather. Kept for
// DrawPlates, so a plate shows what it shows with no weather.
void CopyPlateClear(IDirect3DDevice9* device, const D3DSURFACE_DESC& target)
{
    DeviceState& state = g_device_state;
    state.plate_clear_ready = false;
    if (!PlatesWaiting()) return;
    if (state.plate_clear != nullptr)
    {
        D3DSURFACE_DESC desc{};
        state.plate_clear->GetLevelDesc(0, &desc);
        if (desc.Width != target.Width || desc.Height != target.Height)
        {
            state.plate_clear_surface->Release();
            state.plate_clear->Release();
            state.plate_clear_surface = nullptr;
            state.plate_clear = nullptr;
        }
    }
    if (state.plate_clear == nullptr)
    {
        if (FAILED(device->CreateTexture(target.Width, target.Height, 1, D3DUSAGE_RENDERTARGET, D3DFMT_X8R8G8B8, D3DPOOL_DEFAULT,
                &state.plate_clear, nullptr)))
        {
            state.plate_clear = nullptr;
            return;
        }
        if (FAILED(state.plate_clear->GetSurfaceLevel(0, &state.plate_clear_surface)))
        {
            state.plate_clear->Release();
            state.plate_clear = nullptr;
            state.plate_clear_surface = nullptr;
            return;
        }
    }
    IDirect3DSurface9* back{};
    if (FAILED(device->GetRenderTarget(0, &back)) || back == nullptr) return;
    state.plate_clear_ready = SUCCEEDED(device->StretchRect(back, nullptr, state.plate_clear_surface, nullptr, D3DTEXF_NONE));
    back->Release();
}

// The frame's name plates over everything the weather drew, over the clear
// scene by their coverage (plate_over.hlsl): solid letters as with no weather,
// soft edges blending into the weather. Without
// the copy or the shaders, over the weathered scene (DrawEffects).
void DrawPlates(IDirect3DDevice9* device, const D3DSURFACE_DESC& target)
{
    DeviceState& state = g_device_state;
    if (!PlatesWaiting()) return;
    if (state.plate_shader[0] == nullptr && !state.plate_shader_failed)
    {
        state.plate_shader[0] = MakeWeatherPixelShader(device, weather_shaders::plate_scale);
        state.plate_shader[1] = MakeWeatherPixelShader(device, weather_shaders::plate_add);
        state.plate_shader_failed = state.plate_shader[0] == nullptr || state.plate_shader[1] == nullptr;
    }
    if (!state.plate_clear_ready || state.plate_shader_failed)
    {
        DrawEffects(device, target, true);
        return;
    }
    device->SetRenderState(D3DRS_ZENABLE, D3DZB_FALSE);
    device->SetRenderState(D3DRS_STENCILENABLE, FALSE);
    device->SetRenderState(D3DRS_ALPHABLENDENABLE, TRUE);
    device->SetRenderState(D3DRS_COLORWRITEENABLE, 0x7);
    device->SetVertexShader(nullptr);
    IDirect3DTexture9* const inputs[3] = {state.plates.layers[1], state.plates.layers[0], state.plate_clear};
    for (DWORD i = 0; i < 3; ++i)
    {
        device->SetTexture(i, inputs[i]);
        SetPointSampler(device, i);
    }
    device->SetPixelShader(state.plate_shader[0]);
    device->SetRenderState(D3DRS_SRCBLEND, D3DBLEND_ZERO);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_SRCCOLOR);
    DrawWeatherScreen(device, target.Width, target.Height, ScreenPass::Composite);
    device->SetPixelShader(state.plate_shader[1]);
    device->SetRenderState(D3DRS_SRCBLEND, D3DBLEND_ONE);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_ONE);
    DrawWeatherScreen(device, target.Width, target.Height, ScreenPass::Composite);
    device->SetPixelShader(nullptr);
    for (DWORD i = 0; i < 3; ++i) device->SetTexture(i, nullptr);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA);
    device->SetRenderState(D3DRS_COLORWRITEENABLE, 0xF);
}

// Shade snow and haze into two layers. The final draws use the live
// full-resolution stencil so character and nameplate edges stay sharp.
bool DrawSnowLayers(IDirect3DDevice9* device, const Frame& f, const View& view,
    const D3DSURFACE_DESC& target, const D3DVIEWPORT9& viewport, float far_plane)
{
    DeviceState& state = g_device_state;
    if (state.layer_failed || f.snow_cover <= 0.01f || (f.fog_haze <= 0 && f.fog_floor <= 0) ||
        g_settings.debug_normals != 0 || g_settings.snow_shade)
        return false;
    // Grass, branches and rooflines get their coverage from scene depth.
    // On High, sample each back-buffer pixel so thin surfaces keep their silhouettes.
    const UINT h = g_settings.low ? std::clamp((target.Height + 3) / 4, 1U, 270U) : target.Height;
    const UINT w = g_settings.low ? std::max(1U, (target.Width * h + target.Height - 1) / target.Height) : target.Width;
    if (state.layer_width != w || state.layer_height != h)
    {
        D3DCAPS9 caps{};
        if (FAILED(device->GetDeviceCaps(&caps)) || caps.NumSimultaneousRTs < 2 || caps.PixelShaderVersion < D3DPS_VERSION(3, 0))
        {
            state.layer_failed = true;
            return false;
        }
        for (int i = 0; i < 2; ++i)
        {
            if (state.snow_surfaces[i]) state.snow_surfaces[i]->Release();
            if (state.snow_layers[i]) state.snow_layers[i]->Release();
            state.snow_surfaces[i] = nullptr;
            state.snow_layers[i] = nullptr;
            if (FAILED(device->CreateTexture(w, h, 1, D3DUSAGE_RENDERTARGET, D3DFMT_A8R8G8B8,
                D3DPOOL_DEFAULT, &state.snow_layers[i], nullptr)) ||
                FAILED(state.snow_layers[i]->GetSurfaceLevel(0, &state.snow_surfaces[i])))
            {
                state.layer_failed = true;
                return false;
            }
        }
        state.layer_width = w;
        state.layer_height = h;
    }
    // Shade the layers every frame. They were once kept for up to 50 ms while
    // the camera stood still, but the composite masks figures with the live
    // stencil: a walking monster then showed the old sample's haze and snow
    // at its last outline (a pale ghost flickering round it as it moved).
    IDirect3DSurface9* back{};
    if (FAILED(device->GetRenderTarget(0, &back))) return false;
    IDirect3DSurface9* previous_second{};
    device->GetRenderTarget(1, &previous_second);
    device->SetDepthStencilSurface(nullptr);
    // Sample the scene and its depth before attaching the snow layers.
    // Both layers then composite the same shafts with the snow and haze.
    const float shaft_gain = DrawSunShafts(device, f, view, target, back);
    const bool targets_ready = SUCCEEDED(device->SetRenderTarget(0, state.snow_surfaces[0])) &&
        SUCCEEDED(device->SetRenderTarget(1, state.snow_surfaces[1]));
    device->SetRenderState(D3DRS_COLORWRITEENABLE, 0xF);
    device->SetRenderState(D3DRS_COLORWRITEENABLE1, 0xF);
    const bool drawn = targets_ready && DrawWet(device, f, view, target, far_plane, true, shaft_gain);
    device->SetTexture(0, nullptr);
    device->SetRenderTarget(1, previous_second);
    if (previous_second) previous_second->Release();
    device->SetRenderTarget(0, back);
    back->Release();
    device->SetViewport(&viewport);
    device->SetDepthStencilSurface(state.depth_surface);
    device->SetRenderState(D3DRS_ALPHABLENDENABLE, TRUE);
    if (!drawn)
    {
        state.layer_failed = true;
        return false;
    }

    const DWORD figures = g_settings.figures ? d3d_queue::kFigureStencil : 0;
    const DWORD plates = f.plates ? d3d_queue::kPlateStencil : 0;
    device->SetRenderState(D3DRS_COLORWRITEENABLE, 0x7);
    device->SetRenderState(D3DRS_ZENABLE, FALSE);
    device->SetRenderState(D3DRS_STENCILENABLE, TRUE);
    device->SetRenderState(D3DRS_TWOSIDEDSTENCILMODE, FALSE);
    device->SetRenderState(D3DRS_STENCILFUNC, D3DCMP_EQUAL);
    device->SetRenderState(D3DRS_STENCILFAIL, D3DSTENCILOP_KEEP);
    device->SetRenderState(D3DRS_STENCILZFAIL, D3DSTENCILOP_KEEP);
    device->SetRenderState(D3DRS_STENCILPASS, D3DSTENCILOP_KEEP);
    device->SetRenderState(D3DRS_STENCILMASK, figures | plates);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_SRCALPHA);
    const int passes = figures ? 2 : 1;
    const bool full_view = viewport.X == 0 && viewport.Y == 0 &&
        viewport.Width == target.Width && viewport.Height == target.Height;
    bool cleared = false;
    for (int i = 0; i < passes; ++i)
    {
        device->SetRenderState(D3DRS_STENCILREF, i == 0 ? 0 : figures);
        if (i == 0) UseTexture(device, state.snow_layers[0]);
        else device->SetTexture(0, state.snow_layers[1]);
        // The last fullscreen draw visits every stencil sample. Clear both
        // accepted and rejected samples after testing their original marks.
        const bool clear_on_draw = full_view && i + 1 == passes;
        if (clear_on_draw)
        {
            device->SetRenderState(D3DRS_FILLMODE, D3DFILL_SOLID);
            device->SetRenderState(D3DRS_MULTISAMPLEMASK, 0xffffffffU);
            device->SetRenderState(D3DRS_STENCILWRITEMASK, 0xff);
            device->SetRenderState(D3DRS_STENCILPASS, D3DSTENCILOP_ZERO);
            device->SetRenderState(D3DRS_STENCILFAIL, D3DSTENCILOP_ZERO);
        }
        const HRESULT hr = DrawWeatherScreen(device, target.Width, target.Height, ScreenPass::Composite);
        cleared = clear_on_draw && SUCCEEDED(hr);
    }
    device->SetTexture(0, nullptr);
    device->SetTextureStageState(0, D3DTSS_COLOROP, D3DTOP_SELECTARG2);
    device->SetTextureStageState(0, D3DTSS_ALPHAOP, D3DTOP_SELECTARG2);
    device->SetRenderState(D3DRS_STENCILENABLE, FALSE);
    if (!cleared) device->Clear(0, nullptr, D3DCLEAR_STENCIL, 0, 1.0f, 0);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA);
    device->SetRenderState(D3DRS_ZENABLE, TRUE);
    return true;
}

bool OnBackBuffer(IDirect3DDevice9* device, D3DSURFACE_DESC* out)
{
    IDirect3DSurface9* target{};
    IDirect3DSurface9* back{};
    bool same = false;
    if (SUCCEEDED(device->GetRenderTarget(0, &target)) && target != nullptr &&
        SUCCEEDED(device->GetBackBuffer(0, 0, D3DBACKBUFFER_TYPE_MONO, &back)) && back != nullptr)
    {
        D3DSURFACE_DESC a{}, b{};
        target->GetDesc(&a);
        back->GetDesc(&b);
        same = a.Width == b.Width && a.Height == b.Height;
        *out = a;
    }
    if (target != nullptr) target->Release();
    if (back != nullptr) back->Release();
    return same;
}

// ---- GPU timings (debug) -------------------------------------------------------
// D3D9 timestamp queries around each pass, read back a few frames later (never
// waited on), averaged into the 5 s debug line. Only while `debug` is on.
enum GpuMark
{
    kMarkStart,
    kMarkGloom,
    kMarkFigures,
    kMarkWet,
    kMarkFog,
    kMarkShafts,
    kMarkBolt,
    kMarkRain,
    kMarkSnow,
    kMarkEnd,
    kMarkCount
};
constexpr const char* kMarkNames[kMarkCount] = {"start", "gloom", "figures", "wet/snow", "fog", "shafts", "bolt", "rain",
    "flakes", "flash"};

struct GpuTimerSet
{
    IDirect3DQuery9* disjoint{};
    IDirect3DQuery9* frequency{};
    IDirect3DQuery9* stamps[kMarkCount]{};
    bool used[kMarkCount]{};
    bool pending{};
    bool layered{};
};

struct GpuTimers
{
    static constexpr int kSets = 6;
    GpuTimerSet sets[kSets];
    int current{-1};
    bool failed{};
    IDirect3DDevice9* device{};
    // Accumulated: ms per pass, frames counted, and the frame start to start
    // period on the GPU (the GPU frame time when it runs flat out).
    double ms[kMarkCount]{};
    double peak_ms{};
    double empty_peak_ms{};
    int empty_over_budget{};
    int ground_dominated{};
    int flakes_dominated{};
    int over_budget{};
    int frames{};
    double period_ms{};
    int periods{};
    UINT64 last_start{};
    UINT64 last_frequency{};
} g_gpu;

void FreeGpuTimers()
{
    for (GpuTimerSet& s : g_gpu.sets)
    {
        if (s.disjoint != nullptr) s.disjoint->Release();
        if (s.frequency != nullptr) s.frequency->Release();
        for (IDirect3DQuery9*& q : s.stamps)
        {
            if (q != nullptr) q->Release();
            q = nullptr;
        }
        s = GpuTimerSet{};
    }
    g_gpu.current = -1;
    g_gpu.device = nullptr;
    g_gpu.last_start = 0;
}

// Reads back finished sets; true when the set is free to reuse.
bool CollectGpuSet(GpuTimerSet& s)
{
    if (!s.pending) return true;
    BOOL disjoint = TRUE;
    UINT64 frequency = 0;
    UINT64 stamps[kMarkCount]{};
    if (s.disjoint->GetData(&disjoint, sizeof(disjoint), 0) != S_OK) return false;
    if (s.frequency->GetData(&frequency, sizeof(frequency), 0) != S_OK) return false;
    for (int k = 0; k < kMarkCount; ++k)
        if (s.used[k] && s.stamps[k]->GetData(&stamps[k], sizeof(UINT64), 0) != S_OK) return false;
    s.pending = false;
    if (disjoint || frequency == 0 || !s.used[kMarkStart] || !s.used[kMarkEnd]) return true;
    const double to_ms = 1000.0 / static_cast<double>(frequency);
    const double elapsed = static_cast<double>(stamps[kMarkEnd] - stamps[kMarkStart]) * to_ms;
    g_gpu.peak_ms = std::max(g_gpu.peak_ms, elapsed);
    if (elapsed >= 0.10) ++g_gpu.over_budget;
    // On the layered path shafts are baked before the wet marker. There are
    // no device commands between the wet and shafts timestamps on this path.
    if (s.layered && s.used[kMarkWet] && s.used[kMarkShafts] && stamps[kMarkShafts] >= stamps[kMarkWet])
    {
        const double empty = static_cast<double>(stamps[kMarkShafts] - stamps[kMarkWet]) * to_ms;
        g_gpu.empty_peak_ms = std::max(g_gpu.empty_peak_ms, empty);
        if (empty >= 0.10) ++g_gpu.empty_over_budget;
    }
    UINT64 longest = 0;
    int longest_mark = kMarkStart;
    UINT64 previous = stamps[kMarkStart];
    for (int k = 1; k < kMarkCount; ++k)
    {
        if (!s.used[k]) continue;
        if (stamps[k] >= previous)
        {
            const UINT64 ticks = stamps[k] - previous;
            g_gpu.ms[k] += static_cast<double>(ticks) * to_ms;
            if (ticks > longest)
            {
                longest = ticks;
                longest_mark = k;
            }
        }
        previous = stamps[k];
    }
    if (elapsed >= 0.10)
    {
        if (longest_mark == kMarkWet) ++g_gpu.ground_dominated;
        if (longest_mark == kMarkSnow) ++g_gpu.flakes_dominated;
    }
    ++g_gpu.frames;
    if (g_gpu.last_start != 0 && g_gpu.last_frequency == frequency && stamps[kMarkStart] > g_gpu.last_start)
    {
        const double period = static_cast<double>(stamps[kMarkStart] - g_gpu.last_start) * to_ms;
        if (period < 250.0)
        {
            g_gpu.period_ms += period;
            ++g_gpu.periods;
        }
    }
    g_gpu.last_start = stamps[kMarkStart];
    g_gpu.last_frequency = frequency;
    return true;
}

std::wstring GpuReport();

// /weatherfx cost: GPU timings for one 5 s window, shown in chat (the game
// thread prints g_cost_text once g_cost_ready is set).
std::atomic<ULONGLONG> g_cost_until{};   // timing on until then (ms tick)
std::atomic<bool> g_cost_restart{};      // start a fresh 5 s window
std::atomic<bool> g_cost_ready{};
std::mutex g_cost_mutex;
std::string g_cost_text;

void GpuBegin(IDirect3DDevice9* device)
{
    g_gpu.current = -1;
    const ULONGLONG now = GetTickCount64();
    const bool cost = now < g_cost_until.load();
    if ((!g_settings.debug && !cost) || g_gpu.failed) return;
    if (g_gpu.device != device) FreeGpuTimers();
    g_gpu.device = device;
    // Oldest first, so the frame period is read in order.
    static int next = 0;
    for (int i = 0; i < GpuTimers::kSets; ++i) CollectGpuSet(g_gpu.sets[(next + i) % GpuTimers::kSets]);
    static ULONGLONG next_report = 0;
    if (g_cost_restart.exchange(false))
    {
        GpuReport();  // drop what was gathered before the request
        next_report = now + 5000;
    }
    if (now >= next_report)
    {
        if (next_report != 0)
        {
            if (cost && g_gpu.frames > 0)
            {
                // Chat: the passes that cost something, then the GPU frame time.
                const double frames = g_gpu.frames;
                const auto ms = [&](int k) { return g_gpu.ms[k] / frames; };
                double total = 0.0;
                for (int k = 1; k < kMarkCount; ++k) total += ms(k);
                const double period = g_gpu.periods > 0 ? g_gpu.period_ms / g_gpu.periods : 0.0;
                char text[320];
                std::snprintf(text, sizeof(text),
                    "Weather GPU cost: %.2f ms a frame (snow/wet ground %.2f, fog %.2f, sun shafts %.2f, rain %.2f, snowflakes %.2f, "
                    "other %.2f), quality %s. A frame every %.1f ms (%.0f fps).",
                    total, ms(kMarkWet), ms(kMarkFog), ms(kMarkShafts), ms(kMarkRain), ms(kMarkSnow),
                    ms(kMarkGloom) + ms(kMarkFigures) + ms(kMarkBolt) + ms(kMarkEnd), g_settings.low ? "low" : "high", period,
                    period > 0.0 ? 1000.0 / period : 0.0);
                {
                    std::scoped_lock lock(g_cost_mutex);
                    g_cost_text = text;
                }
                g_cost_ready = true;
                g_cost_until = 0;
            }
            const std::wstring report = GpuReport();
            if (g_settings.debug || cost) LogLine(report);
        }
        next_report = now + 5000;
    }
    GpuTimerSet& s = g_gpu.sets[next];
    if (s.pending) return;  // still in flight: skip this frame
    if (s.disjoint == nullptr)
    {
        bool ok = SUCCEEDED(device->CreateQuery(D3DQUERYTYPE_TIMESTAMPDISJOINT, &s.disjoint)) &&
            SUCCEEDED(device->CreateQuery(D3DQUERYTYPE_TIMESTAMPFREQ, &s.frequency));
        for (IDirect3DQuery9*& q : s.stamps) ok = ok && SUCCEEDED(device->CreateQuery(D3DQUERYTYPE_TIMESTAMP, &q));
        if (!ok)
        {
            g_gpu.failed = true;
            FreeGpuTimers();
            LogLine(L"no GPU timestamp queries: no pass timings");
            return;
        }
    }
    g_gpu.current = next;
    next = (next + 1) % GpuTimers::kSets;
    std::fill(std::begin(s.used), std::end(s.used), false);
    s.disjoint->Issue(D3DISSUE_BEGIN);
    s.stamps[kMarkStart]->Issue(D3DISSUE_END);
    s.used[kMarkStart] = true;
}

void MarkGpu(GpuMark mark)
{
    if (g_gpu.current < 0) return;
    GpuTimerSet& s = g_gpu.sets[g_gpu.current];
    s.stamps[mark]->Issue(D3DISSUE_END);
    s.used[mark] = true;
}

void GpuEnd()
{
    if (g_gpu.current < 0) return;
    GpuTimerSet& s = g_gpu.sets[g_gpu.current];
    s.stamps[kMarkEnd]->Issue(D3DISSUE_END);
    s.used[kMarkEnd] = true;
    s.frequency->Issue(D3DISSUE_END);
    s.disjoint->Issue(D3DISSUE_END);
    s.pending = true;
    g_gpu.current = -1;
}

std::wstring GpuReport()
{
    if (g_gpu.frames == 0) return L"debug gpu: no timings yet";
    wchar_t line[512];
    int at = swprintf_s(line, L"debug gpu ms a frame (%d frames, frame %.2f):", g_gpu.frames,
        g_gpu.periods > 0 ? g_gpu.period_ms / g_gpu.periods : 0.0);
    double total = 0.0;
    for (int k = 1; k < kMarkCount; ++k)
    {
        const double ms = g_gpu.ms[k] / g_gpu.frames;
        total += ms;
        at += swprintf_s(line + at, std::size(line) - at, L" %hs %.3f", kMarkNames[k], ms);
    }
    swprintf_s(line + at, std::size(line) - at, L" | total %.3f peak %.3f at/over 0.10 ms %d quality %ls | empty interval peak %.3f at/over %d | slow frames led by ground %d flakes %d other %d",
        total, g_gpu.peak_ms, g_gpu.over_budget, g_settings.low ? L"low" : L"high", g_gpu.empty_peak_ms, g_gpu.empty_over_budget,
        g_gpu.ground_dominated, g_gpu.flakes_dominated, g_gpu.over_budget - g_gpu.ground_dominated - g_gpu.flakes_dominated);
    std::fill(std::begin(g_gpu.ms), std::end(g_gpu.ms), 0.0);
    g_gpu.frames = 0;
    g_gpu.peak_ms = 0;
    g_gpu.empty_peak_ms = 0;
    g_gpu.empty_over_budget = 0;
    g_gpu.ground_dominated = g_gpu.flakes_dominated = 0;
    g_gpu.over_budget = 0;
    g_gpu.period_ms = 0.0;
    g_gpu.periods = 0;
    return line;
}

// Diagnostics (debug on): passes asked for, and how they ended.
float g_proj_min[4]{1e9f, 1e9f, 1e9f, 1e9f}, g_proj_max[4]{-1e9f, -1e9f, -1e9f, -1e9f};
std::atomic<int> g_count_ui_world{};
std::atomic<int> g_count_tags{}, g_count_ui{}, g_count_present{}, g_count_drawn{}, g_count_fog{}, g_count_not_back{},
    g_count_no_depth{};

void DrawFrame(IDirect3DDevice9* device, DWORD slot)
{
    ++g_count_tags;
    const Frame& f = g_frames[slot % kSlots];
    DeviceState& state = g_device_state;
    if (state.failed) return;
    if (state.device != device)
    {
        FreeDeviceObjects();
        if (state.flake != nullptr) state.flake->Release();
        if (state.noise != nullptr) state.noise->Release();
        if (state.ray_shader != nullptr) state.ray_shader->Release();
        if (state.shaft_mask_shader != nullptr) state.shaft_mask_shader->Release();
        for (int q = 0; q < 2; ++q)
        {
            for (IDirect3DPixelShader9** shader : {&state.wet_shader[q], &state.snow_shader[q], &state.snow_haze_shader[q]})
            {
                if (*shader != nullptr) (*shader)->Release();
                *shader = nullptr;
            }
            state.wet_shader_failed[q] = false;
        }
        state.flake = state.noise = nullptr;
        for (size_t q = 0; q < std::size(state.fog_shader); ++q)
        {
            if (state.fog_shader[q] != nullptr) state.fog_shader[q]->Release();
            state.fog_shader[q] = nullptr;
            state.fog_shader_failed[q] = false;
        }
        state.ray_shader = state.shaft_mask_shader = nullptr;
        if (state.sun_open_shader != nullptr) state.sun_open_shader->Release();
        state.sun_open_shader = nullptr;
        state.sun_open_failed = false;
        state.ray_shader_failed = false;
        for (IDirect3DPixelShader9*& shader : state.plate_shader)
        {
            if (shader != nullptr) shader->Release();
            shader = nullptr;
        }
        state.plate_shader_failed = false;
        FreeParticles();
        FreeGpuTimers();
        state.device = device;
    }
    D3DSURFACE_DESC target{};
    if (!OnBackBuffer(device, &target))
    {
        ++g_count_not_back;
        return;
    }
    // From the first frame: the world's depth goes to the readable surface.
    bool depth_ready = PrepareDepth(device, target);
    // A frame whose world drew no depth there (cleared after the world, or the
    // world drawn into another depth surface) reads as open sky at every
    // pixel: the always-on mist then covered the whole world in fog colour
    // (players on the Thidranki bridges, 2026-11-29). Nothing depth-based
    // draws on such a frame.
    if (depth_ready && !f.world_depth)
    {
        depth_ready = false;
        NoteEmptyDepth(f.depth_elsewhere);
    }
    if (f.depth_only)
    {
        if (f.figure_marks) device->Clear(0, nullptr, D3DCLEAR_STENCIL, 0, 1.0f, 0);
        return;
    }
    if (state.block == nullptr && FAILED(device->CreateStateBlock(D3DSBT_ALL, &state.block)))
    {
        state.block = nullptr;
        state.failed = true;
        LogLine(L"no state block: weather drawing off");
        return;
    }
    if (state.flake == nullptr) state.flake = MakeFlakeTexture(device);
    if (state.noise == nullptr) state.noise = MakeNoiseTexture(device);
    if (FAILED(state.block->Capture())) return;
    d3d_queue::SetExternalDraw(true);
    IDirect3DVertexBuffer9* stream{};
    UINT stream_offset{}, stream_stride{};
    const bool had_stream = SUCCEEDED(device->GetStreamSource(0, &stream, &stream_offset, &stream_stride));
    IDirect3DIndexBuffer9* indices{};
    const bool had_indices = SUCCEEDED(device->GetIndices(&indices));

    const bool began = SUCCEEDED(device->BeginScene());
    D3DVIEWPORT9 viewport{0, 0, target.Width, target.Height, 0.0f, 1.0f};
    device->SetViewport(&viewport);
    SetCommonStates(device);
    device->SetTransform(D3DTS_VIEW, &f.view);
    device->SetTransform(D3DTS_PROJECTION, &f.projection);

    const View view = MakeView(f.view);
    // World units per screen pixel at unit view depth, for streaks ~1.6 px wide.
    const float pixel_scale = (2.0f / std::max(0.05f, f.projection._11)) / std::max(1.0f, static_cast<float>(target.Width)) *
        1.6f * std::max(1.0f, target.Width / 1920.0f);

    ++g_count_drawn;
    ++g_drawn_since_ui;
    ++state.effect_pass;
    // Before anything of the weather is drawn (only set-up so far).
    CopyPlateClear(device, target);
    g_proj_min[2] = std::min(g_proj_min[2], f.projection._11);
    g_proj_max[2] = std::max(g_proj_max[2], f.projection._11);
    g_proj_min[3] = std::min(g_proj_min[3], f.projection._22);
    g_proj_max[3] = std::max(g_proj_max[3], f.projection._22);
    g_proj_min[0] = std::min(g_proj_min[0], f.projection._33);
    g_proj_max[0] = std::max(g_proj_max[0], f.projection._33);
    g_proj_min[1] = std::min(g_proj_min[1], f.projection._43);
    g_proj_max[1] = std::max(g_proj_max[1], f.projection._43);
    if (!depth_ready) ++g_count_no_depth;
    float far_plane = 16000.0f;
    if (f.projection._33 > 1.0f + 1e-6f)
    {
        const float near_plane = -f.projection._43 / f.projection._33;
        const float candidate = f.projection._33 * near_plane / (f.projection._33 - 1.0f);
        if (near_plane > 0.0f && candidate > near_plane && candidate < 1e6f) far_plane = candidate;
    }
    UpdateRoof(device, f);
    UpdateSunOpen(device, f, view, depth_ready, far_plane);
    GpuBegin(device);
    const bool layered = depth_ready && DrawSnowLayers(device, f, view, target, viewport, far_plane);
    if (g_gpu.current >= 0) g_gpu.sets[g_gpu.current].layered = layered;
    if (!layered)
    {
        DrawGloom(device, viewport, f.gloom, f.flash);
        MarkGpu(kMarkGloom);
    }
    if (depth_ready)
    {
        ++g_count_fog;
        if (!layered)
        {
            if (((f.wet > 0.01f || f.snow_cover > 0.01f) && g_settings.figures) || (f.plates && f.fog_density > 0.005f))
                DrawFigureMask(device, target, viewport);
            else
            {
                state.figure_mask_ready = false;
                if (f.figure_marks) device->Clear(0, nullptr, D3DCLEAR_STENCIL, 0, 1.0f, 0);
            }
            MarkGpu(kMarkFigures);
            device->SetDepthStencilSurface(nullptr);
            DrawWet(device, f, view, target, far_plane);
            MarkGpu(kMarkWet);
            DrawFog(device, f, view, target);
            MarkGpu(kMarkFog);
        }
        else
        {
            MarkGpu(kMarkWet); // Includes haze and scene darkening in this draw.
        }
        if (!layered)
        {
            DrawSunShafts(device, f, view, target);
            device->SetDepthStencilSurface(state.depth_surface);
        }
        MarkGpu(kMarkShafts);
    }
    // Spell effects over the weather (under the falling rain and snow), then
    // the layers made ready for the next frame's.
    DrawEffects(device, target, false);
    if (f.effects) ArmEffectLayers(device, target, viewport, false);
    else if (state.effects.armed_pass != ~0U)
    {
        d3d_queue::SetEffectLayers(nullptr, nullptr);
        state.effects.armed_pass = ~0U;
    }
    // Monster bodies' sparkles, held back while the ground was painted.
    monster_corpse::DrawDeferredSparks(device);
    DrawBolt(device, f, view, far_plane, pixel_scale);
    MarkGpu(kMarkBolt);
    if (!g_settings.gpu_particles || !DrawRainGpu(device, f, view, pixel_scale)) DrawRain(device, f, view, pixel_scale);
    MarkGpu(kMarkRain);
    {
        LARGE_INTEGER t0, t1, t2;
        QueryPerformanceCounter(&t0);
        if (!g_settings.gpu_particles || !DrawSnowGpu(device, f, view, pixel_scale)) DrawSnow(device, f, view, pixel_scale);
        QueryPerformanceCounter(&t1);
        g_snow_us += static_cast<double>(t1.QuadPart - t0.QuadPart) * 1e6 / static_cast<double>(g_frequency.QuadPart);
        ++g_snow_frames;
        (void)t2;
    }
    MarkGpu(kMarkSnow);
    DrawFlash(device, viewport, f.flash);
    // Name plates last, over everything the weather drew: as with no weather.
    DrawPlates(device, target);
    if (f.plates) ArmEffectLayers(device, target, viewport, true);
    else if (state.plates.armed_pass != ~0U)
    {
        d3d_queue::SetPlateLayers(nullptr, nullptr);
        state.plates.armed_pass = ~0U;
    }
    GpuEnd();

    if (began) device->EndScene();
    state.block->Apply();
    d3d_queue::SetExternalDraw(false);
    if (had_stream) device->SetStreamSource(0, stream, stream_offset, stream_stride);
    if (had_indices) device->SetIndices(indices);
    if (stream != nullptr) stream->Release();
    if (indices != nullptr) indices->Release();
}

void __cdecl TagHandler(IDirect3DDevice9* device, DWORD n)
{
    DrawFrame(device, n);
}

void OnReset()
{
    water::OnReset();
    // Give the device its own depth back before the readable one goes.
    DeviceState& d = g_device_state;
    if (d.device != nullptr && d.game_depth != nullptr)
    {
        d3d_queue::RedirectDepth(nullptr, nullptr);
        d.device->SetDepthStencilSurface(d.game_depth);
    }
    FreeDeviceObjects();
}

// ---- game thread -----------------------------------------------------------

// The client's line of sight between two world points: 1 clear, 0 blocked,
// -1 unknown (no zone, or not the expected function).
int CallLineOfSight(sym::LineOfSightFn fn, float x1, float y1, float z1, float x2, float y2, float z2)
{
    __try
    {
        // A bool in AL; the rest of EAX is whatever was there.
        return fn(x1, y1, z1, x2, y2, z2) & 0xFF;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return -1;
    }
}

int LineOfSight(const Vec3& a, const Vec3& b);
// Debug: game-thread time in the roof map, frames, cells and rays.
double g_roof_us{};
int g_roof_frames{}, g_roof_cells{}, g_roof_rays{};

// A few cells of the roof map per frame (each: one ray down the whole column,
// then a binary search for the first thing it meets, ~9 rays).
void BuildRoofMap(const Vec3& eye, int cells)
{
    if (g_roof_next < 0)
    {
        // Rebuild only when the player has moved a few cells from the last
        // map's centre, or it is old: each ray scans the scene (~30 us).
        static double built_at = -1.0e9;
        const float cx = g_roof_shared.origin[0] + kRoofCell * kRoofGrid * 0.5f;
        const float cy = g_roof_shared.origin[1] + kRoofCell * kRoofGrid * 0.5f;
        const bool moved = std::fabs(eye.x - cx) > 5.0f * kRoofCell || std::fabs(eye.y - cy) > 5.0f * kRoofCell;
        const bool climbed = std::fabs(eye.z - g_roof_eye_z) > 400.0f;
        const bool old = g_clock - built_at >= 30.0;
        static std::uint32_t last_picker{};
        const auto picker = ReadOr<std::uint32_t>(game::Address(sym::LosPicker.va), 0);
        const bool new_scene = picker != last_picker;
        last_picker = picker;
        if (g_roof_shared.version > 0 && !moved && !climbed && !old && !new_scene) return;
        g_roof_grid_x = static_cast<int>(std::floor(eye.x / kRoofCell)) - kRoofGrid / 2;
        g_roof_grid_y = static_cast<int>(std::floor(eye.y / kRoofCell)) - kRoofGrid / 2;
        g_roof_work.origin[0] = g_roof_grid_x * kRoofCell;
        g_roof_work.origin[1] = g_roof_grid_y * kRoofCell;
        if (old || climbed || new_scene || !g_roof_shared.version ||
            std::fabs(eye.x - cx) > kRoofGrid * kRoofCell ||
            std::fabs(eye.y - cy) > kRoofGrid * kRoofCell)
        {
            ++g_roof_generation;
            built_at = g_clock;
            g_roof_eye_z = eye.z;
        }
        g_roof_next = 0;
    }
    const float top = g_roof_eye_z - 1500.0f;  // up is -z
    const float bottom = g_roof_eye_z + 1500.0f;
    for (int n = 0; n < cells && g_roof_next < kRoofGrid * kRoofGrid; ++g_roof_next)
    {
        const int i = g_roof_next % kRoofGrid, j = g_roof_next / kRoofGrid;
        const int gx = g_roof_grid_x + i, gy = g_roof_grid_y + j;
        auto& cached = g_roof_cache[static_cast<unsigned>(gy) % kRoofCacheSide][static_cast<unsigned>(gx) % kRoofCacheSide];
        if (cached.generation == g_roof_generation && cached.x == gx && cached.y == gy)
        {
            g_roof_work.heights[g_roof_next] = cached.height;
            g_roof_work.terrain[g_roof_next] = cached.terrain;
            g_roof_work.solid[g_roof_next] = cached.solid;
            continue;
        }
        ++n;
        const float x = g_roof_work.origin[0] + (static_cast<float>(i) + 0.5f) * kRoofCell;
        const float y = g_roof_work.origin[1] + (static_cast<float>(j) + 0.5f) * kRoofCell;
        const Vec3 from{x, y, top};
        float height = kRoofNone;
        bool terrain = false;
        bool solid = false;
        const int column = LineOfSight(from, Vec3{x, y, bottom});
        if (column < 0)
        {
            g_roof_next = -1;  // no scene: try again later
            return;
        }
        if (column == 0)
        {
            // Adjacent columns often hit the same ground or roof height. Test
            // that previous interval first, then bisect the remaining range.
            // Both paths resolve the original 256 vertical intervals.
            static int previous_interval = 128;
            constexpr int intervals = 256;
            const float step = (bottom - top) / intervals;
            int lo = 0, hi = intervals;
            const int guess = previous_interval;
            if (guess > 0 && LineOfSight(from, Vec3{x, y, top + guess * step}) == 0)
                hi = guess;
            else
            {
                lo = guess;
                if (guess + 1 < intervals && LineOfSight(from, Vec3{x, y, top + (guess + 1) * step}) == 1)
                    lo = guess + 1;
                else
                    hi = guess + 1;
            }
            while (hi - lo > 1)
            {
                const int mid = (lo + hi) / 2;
                if (LineOfSight(from, Vec3{x, y, top + mid * step}) == 1) lo = mid;
                else hi = mid;
            }
            previous_interval = lo;
            const float blocked = top + hi * step;
            height = -(top + lo * step);
            // Real cover has open air under it; a collision block (often
            // bigger than the house it stands for) is solid. Look again from
            // just under the hit: unless there are 150+ units of air before
            // the next surface, that next surface is the ground here.
            const Vec3 under{x, y, blocked + 60.0f};
            if (under.z < bottom)
            {
                // The old seven bisections distinguish 128 intervals. Only a
                // second hit in the first 90 units can change the stored height.
                // Probe the first interval boundary at or beyond that distance.
                const float step = (bottom - under.z) / 128.0f;
                int hi = std::min(128, static_cast<int>(std::ceil(90.0f / step)));
                if (LineOfSight(under, Vec3{x, y, under.z + hi * step}) == 0)
                {
                    int lo = 0;
                    while (hi - lo > 1)
                    {
                        const int mid = (lo + hi) / 2;
                        if (LineOfSight(under, Vec3{x, y, under.z + mid * step}) == 1) lo = mid;
                        else hi = mid;
                    }
                    const float clear2 = under.z + lo * step;
                    if (clear2 - blocked < 150.0f) height = -clear2;
                    solid = true;
                }
                else
                {
                    // Open air under the hit. With nothing at all below it,
                    // the hit is the terrain itself (a roof has a floor).
                    const Vec3 deeper{x, y, under.z + hi * step};
                    terrain = deeper.z >= bottom || LineOfSight(deeper, Vec3{x, y, bottom}) == 1;
                }
            }
        }
        cached = {gx, gy, g_roof_generation, height, terrain, solid};
        g_roof_work.heights[g_roof_next] = height;
        g_roof_work.terrain[g_roof_next] = terrain;
        g_roof_work.solid[g_roof_next] = solid;
        ++g_roof_cells;
    }
    if (g_roof_next >= kRoofGrid * kRoofGrid)
    {
        // Ground cells take the lowest ground around them. The map holds one
        // height per 80 units, and on a steep hill the next cell's ground is
        // 150+ units over the slope between: filtered, the hill read as a
        // roof over its own slope, and so did a fort wall or a rock over the
        // ground at its foot and its own sloping sides. Whole faces there were
        // left bare of snow, sharp-edged against the white beside them
        // (Gotar, Fort Atla). Ground: terrain, and solid things with no
        // roofed floor beside them (a building's walls keep their height, or
        // the floor along them would take snow).
        constexpr int kCells = kRoofGrid * kRoofGrid;
        const auto floor_at = [](int c) {
            return g_roof_work.heights[c] > kRoofNone * 0.5f && !g_roof_work.terrain[c] && !g_roof_work.solid[c];
        };
        static bool ground[kCells];
        for (int j = 0; j < kRoofGrid; ++j)
            for (int i = 0; i < kRoofGrid; ++i)
            {
                const int c = j * kRoofGrid + i;
                bool is = g_roof_work.terrain[c];
                if (g_roof_work.solid[c])
                {
                    is = true;
                    for (int b = std::max(0, j - 1); b <= std::min(kRoofGrid - 1, j + 1); ++b)
                        for (int a = std::max(0, i - 1); a <= std::min(kRoofGrid - 1, i + 1); ++a)
                            if (floor_at(b * kRoofGrid + a)) is = false;
                }
                ground[c] = is;
            }
        static RoofMap filtered;
        filtered = g_roof_work;
        for (int j = 0; j < kRoofGrid; ++j)
            for (int i = 0; i < kRoofGrid; ++i)
            {
                const int c = j * kRoofGrid + i;
                const bool hit = g_roof_work.heights[c] > kRoofNone * 0.5f;
                filtered.roofed[c] = hit && !ground[c] ? 1.0f : 0.0f;
                bool near_built = false;
                for (int b = std::max(0, j - 1); b <= std::min(kRoofGrid - 1, j + 1); ++b)
                    for (int a = std::max(0, i - 1); a <= std::min(kRoofGrid - 1, i + 1); ++a)
                    {
                        const int n = b * kRoofGrid + a;
                        if (g_roof_work.heights[n] > kRoofNone * 0.5f && !g_roof_work.terrain[n]) near_built = true;
                    }
                filtered.built[c] = near_built ? 1.0f : 0.0f;
            }
        for (int j = 0; j < kRoofGrid; ++j)
            for (int i = 0; i < kRoofGrid; ++i)
            {
                if (!ground[j * kRoofGrid + i]) continue;
                float lowest = g_roof_work.heights[j * kRoofGrid + i];
                for (int b = std::max(0, j - 1); b <= std::min(kRoofGrid - 1, j + 1); ++b)
                    for (int a = std::max(0, i - 1); a <= std::min(kRoofGrid - 1, i + 1); ++a)
                        if (ground[b * kRoofGrid + a]) lowest = std::min(lowest, g_roof_work.heights[b * kRoofGrid + a]);
                filtered.heights[j * kRoofGrid + i] = lowest;
            }
        std::scoped_lock lock(g_roof_mutex);
        const int version = g_roof_shared.version + 1;
        g_roof_shared = filtered;
        g_roof_shared.version = version;
        g_roof_published.store(version, std::memory_order_release);
        g_roof_next = -1;
    }
}

int LineOfSight(const Vec3& a, const Vec3& b)
{
    static int usable = -1;
    if (usable < 0)
    {
        unsigned char bytes[sizeof(sym::LineOfSight.bytes)]{};
        usable = ReadBytes(game::Address(sym::LineOfSight.va), bytes, sym::LineOfSight.size) &&
                 std::memcmp(bytes, sym::LineOfSight.bytes, sym::LineOfSight.size) == 0;
        if (!usable) LogLine(L"line of sight function not as expected: no roof check (rain sounds the same indoors)");
    }
    if (!usable || ReadOr<std::uint32_t>(game::Address(sym::LosPicker.va), 0) == 0 ||
        ReadOr<std::uint32_t>(game::Address(sym::SkyMode.va), 0) == 0)
        return -1;
    const auto fn = reinterpret_cast<sym::LineOfSightFn>(game::Address(sym::LineOfSight.va));
    ++g_roof_rays;
    return CallLineOfSight(fn, a.x, a.y, a.z, b.x, b.y, b.z);
}

float Ease(float current, float target, float dt, float seconds)
{
    return current + (target - current) * std::min(1.0f, dt / seconds);
}

std::uint32_t Hash(std::uint32_t a, std::uint32_t b)
{
    std::uint32_t h = a * 0x9E3779B1U ^ (b + 0x7F4A7C15U + (a << 6) + (a >> 2));
    h ^= h >> 16;
    h *= 0x85EBCA6BU;
    h ^= h >> 13;
    h *= 0xC2B2AE35U;
    h ^= h >> 16;
    return h;
}

// ahead: put it in front of the camera (/weatherfx strike), else anywhere.
// shared: a strike every client draws alike (from the server's seed): the same
// compass direction, distance and bolt shape.
void Strike(const View& view, float storm, bool ahead = false, std::uint32_t shared = 0)
{
    if (shared != 0) g_random = shared | 1U;
    const float distance = ahead ? 2600.0f + 1500.0f * Random() : 1600.0f + Random() * Random() * 9000.0f;
    float azimuth = Random() * 2.0f * kPi;
    if (ahead)
    {
        const float a = Dot(view.forward, view.h1);
        const float b = Dot(view.forward, view.h2);
        azimuth = std::atan2(b, a) + (Random() - 0.5f) * 0.5f;
    }
    MakeBolt(view, distance, azimuth);
    g_strike_time = g_clock;
    g_strike_nearness = std::clamp(1.0f - (distance - 1600.0f) / 9000.0f, 0.0f, 1.0f);
    g_thunder_time = g_clock + 0.35 + distance / 3800.0;
    g_thunder_nearness = g_strike_nearness;
    g_thunder_loudness = (0.35f + 0.75f * g_strike_nearness) * std::min(1.0f, 0.5f + storm);
}

// The pass at Present for a world frame the interface skipped (OnPresent),
// and the projection the last interface frame's pass used (BeforeUiScene).
bool g_catch_up{};
D3DMATRIX g_ui_projection{};
bool g_have_ui_projection{};
std::uint32_t g_catch_up_refused{};

void __cdecl BeforeUiScene()
{
    LARGE_INTEGER now{};
    QueryPerformanceCounter(&now);
    float dt = g_last_tick == 0 ? 0.016f
        : static_cast<float>(static_cast<double>(now.QuadPart - g_last_tick) / g_frequency.QuadPart);
    g_last_tick = now.QuadPart;
    dt = std::clamp(dt, 0.0f, 0.1f);
    g_clock += dt;

    const ULONGLONG ms = GetTickCount64();
    if (ms >= g_next_settings_check)
    {
        g_next_settings_check = ms + 2000;
        LoadSettings();
    }
    const Settings s = g_settings;
    {
        // /weatherfx cost: the device thread has measured (or nothing was drawn).
        static ULONGLONG cost_deadline = 0;
        if (g_cost_ready.exchange(false))
        {
            std::string text;
            {
                std::scoped_lock lock(g_cost_mutex);
                text = g_cost_text;
            }
            chat::Print(text.c_str());
            cost_deadline = 0;
        }
        else if (g_cost_until.load() != 0 && cost_deadline == 0)
        {
            cost_deadline = g_cost_until.load() + 1000;
        }
        else if (cost_deadline != 0 && ms > cost_deadline)
        {
            cost_deadline = 0;
            g_cost_until = 0;
            chat::Print(g_gpu.failed ? "Weather GPU cost: this graphics card has no GPU timers."
                                     : "Weather GPU cost: no weather drawn here right now (indoors, or weather off), nothing to measure.");
        }
    }

    // Into a dungeon: the weather is gone at once (the load screen hid the
    // way in), not eased out over seconds (the storm) or minutes (wet ground,
    // settled snow). Back outside it comes in again as it does anywhere.
    const bool dungeon = InDungeonWorld();
    if (dungeon != g_in_dungeon.load())
    {
        g_in_dungeon.store(dungeon);
        LogLine(dungeon ? L"in a dungeon: no weather (sky, preview, mist, wet, snow, lightning, sound)"
                        : L"out of the dungeon: weather follows the sky again");
    }
    if (dungeon)
    {
        g_rain = g_snow = g_storm = 0.0f;
        g_wet = g_snow_cover = 0.0f;
        g_thunder_time = -1.0;
        g_strike_time = -1000.0;
        g_next_strike = -1.0;
    }

    float rain_target = 0.0f, snow_target = 0.0f, storm_target = 0.0f;
    const bool snow_wanted = SnowWanted();
    // Snow off: the server's snow flag no longer turns the sky to snow climate.
    ApplyServerSnow(s.enabled && snow_wanted);
    bool frontier_clear = false;
    if (s.enabled && !dungeon)
    {
        const SkyReading sky = ReadSky();
        frontier_clear = g_server_snow.load() && !sky.on && s.preview == Preview::kOff;
        rain_target = sky.rain;
        snow_target = sky.snow;
        storm_target = std::max(sky.storm, sky.fog);
        switch (s.preview)
        {
        case Preview::kRain: rain_target = 0.6f; snow_target = 0.0f; storm_target = 0.5f; break;
        case Preview::kStorm: rain_target = 1.1f; snow_target = 0.0f; storm_target = 1.1f; break;
        case Preview::kSnow: rain_target = 0.0f; snow_target = 0.6f; storm_target = 0.5f; break;
        case Preview::kBlizzard: rain_target = 0.0f; snow_target = 1.1f; storm_target = 1.1f; break;
        case Preview::kFog: rain_target = 0.0f; snow_target = 0.0f; storm_target = 0.0f; break;
        default: break;
        }
        if (!snow_wanted) snow_target = 0.0f;
    }
    g_rain = Ease(g_rain, rain_target, dt, 3.0f);
    g_snow = Ease(g_snow, snow_target, dt, 3.0f);
    g_storm = Ease(g_storm, storm_target, dt, 4.0f);
    {
        const float wet_target = std::min(1.2f, g_rain * 1.1f);
        g_wet = Ease(g_wet, wet_target, dt, wet_target > g_wet ? 25.0f : 120.0f);
        const float cover_target = std::min(1.0f, g_snow * 1.1f);
        g_snow_cover = Ease(g_snow_cover, cover_target, dt, cover_target > g_snow_cover ? 45.0f : frontier_clear ? 3.0f : 240.0f);
    }
    // Snow off: gone at once, flakes and settled snow alike (no melting).
    if (!snow_wanted) g_snow = g_snow_cover = 0.0f;

    if (g_clock >= g_next_wind_change)
    {
        g_next_wind_change = g_clock + 8.0 + 14.0 * Random();
        g_wind_target_angle = g_wind_angle + (Random() - 0.5f) * 1.6f;
    }
    g_wind_angle = Ease(g_wind_angle, g_wind_target_angle, dt, 6.0f);

    const float rain = g_rain * s.rain;
    const float snow = g_snow * s.snow;
    // Volumetric fog: the always-on mist, thickened by the server's fog band
    // (the client's own fog amount) and by the storm.
    static float fog_eased = 0.0f;
    float fog_target = 0.0f;
    if (dungeon) fog_eased = 0.0f;
    if (s.enabled && !dungeon)
    {
        const SkyReading sky = ReadSky();
        // The game's fog amount rises with any storm (it equals the storm's strength
        // inside one); that part is the storm haze below, so only fog beyond the
        // storm (a fog band's edge) becomes banks here. Counted twice, a blizzard
        // filled every valley with a solid white wall.
        fog_target = s.mist + s.fog * std::max(sky.fog - sky.storm, 0.0f) * 0.7f;
        // Fog banks (dawn fog, or a GM's): the server's level for the region.
        fog_target += s.fog * 1.4f * static_cast<float>(g_server_fog.load()) / 255.0f;
        if (s.preview == Preview::kFog) fog_target = s.mist + 0.75f * s.fog;
        if (ReadOr<std::uint32_t>(game::Address(sym::SkyRoot.va), 0) == 0) fog_target = 0.0f;
    }
    fog_eased = Ease(fog_eased, fog_target, dt, 3.0f);
    static double next_debug = 0.0;
    if (s.debug && g_clock >= next_debug)
    {
        next_debug = g_clock + 5.0;
        float sun[3]{}, colour[3]{};
        const bool have_sun = ReadSun(sun, colour);
        int blocks = 0;
        float rms = 0.0f, peak = 0.0f;
        audio::Stats(&blocks, &rms, &peak);
        wchar_t counts[320];
        swprintf_s(counts, L"debug passes: ui %d (world set %d) present %d (refused %u) tags %d drawn %d fog %d not-back-buffer %d no-depth %d",
            g_count_ui.exchange(0), g_count_ui_world.exchange(0), g_count_present.exchange(0), g_catch_up_refused, g_count_tags.exchange(0), g_count_drawn.exchange(0),
            g_count_fog.exchange(0), g_count_not_back.exchange(0), g_count_no_depth.exchange(0));
        g_catch_up_refused = 0;
        LogLine(counts);
        std::uint32_t depth_draws = 0, depth_triangles = 0, plate_draws = 0, not_plates = 0;
        d3d_queue::BlendDepthStats(&depth_draws, &depth_triangles, &plate_draws, &not_plates);
        swprintf_s(counts, L"debug blended draws given depth: %u (%u triangles); name plate draws marked: %u (%u not facing the camera); effect copies: %u",
            depth_draws, depth_triangles, plate_draws, not_plates, d3d_queue::EffectCopies());
        LogLine(counts);
        {
            std::uint32_t layered = 0, late = 0;
            d3d_queue::PlateRoutes(&layered, &late);
            std::uint32_t reason = 0;
            const std::uint32_t misses = d3d_queue::EffectMisses(&reason);
            swprintf_s(counts, L"debug name plates: %u to the plate layers, %u after the weather pass; %u layer draws kept on the back buffer (reason %u)",
                layered, late, misses, reason);
            LogLine(counts);
        }
        swprintf_s(counts, L"debug shafts: %d passes, sun on screen at %.2f %.2f, strength %.2f; wet %d passes at %.2f, snow cover %.2f", g_count_shafts.exchange(0), g_shaft_u, g_shaft_v, g_shaft_strength, g_count_wet.exchange(0), g_wet, g_snow_cover);
        LogLine(counts);
        swprintf_s(counts, L"debug roof: line of sight up %d down %d from %.0f %.0f %.0f, indoor %.2f", g_los_up, g_los_down,
            g_los_eye[0], g_los_eye[1], g_los_eye[2], g_indoor);
        LogLine(counts);
        {
            RoofMap map;
            {
                std::scoped_lock lock(g_roof_mutex);
                map = g_roof_shared;
            }
            int found = 0;
            float lo = 1e9f, hi = -1e9f;
            for (float h : map.heights)
                if (h > kRoofNone * 0.5f)
                {
                    ++found;
                    lo = std::min(lo, h);
                    hi = std::max(hi, h);
                }
            swprintf_s(counts, L"debug roof map: version %d (device %d), next %d, %d cells hit, heights %.0f..%.0f, eye height %.0f, corner %.0f %.0f",
                map.version, g_device_state.roof_version, g_roof_next, found, lo, hi, -g_roof_eye_z, map.origin[0], map.origin[1]);
            LogLine(counts);
        }
        swprintf_s(counts, L"debug roof map build: %.0f us a frame (game thread), %d cells, %d rays", g_roof_frames > 0 ? g_roof_us / g_roof_frames : 0.0, g_roof_cells, g_roof_rays);
        LogLine(counts);
        g_roof_us = 0;
        g_roof_frames = g_roof_cells = g_roof_rays = 0;
        swprintf_s(counts, L"debug snow draw: %.0f us a frame, %.0f us building", g_snow_frames > 0 ? g_snow_us / g_snow_frames : 0.0, g_snow_frames > 0 ? g_snow_build_us / g_snow_frames : 0.0);
        LogLine(counts);
        g_snow_us = 0;
        g_snow_build_us = 0;
        g_snow_frames = 0;
        swprintf_s(counts, L"debug projection _33 %.6f..%.6f _43 %.3f..%.3f _11 %.3f..%.3f _22 %.3f..%.3f", g_proj_min[0], g_proj_max[0],
            g_proj_min[1], g_proj_max[1], g_proj_min[2], g_proj_max[2], g_proj_min[3], g_proj_max[3]);
        g_proj_min[2] = g_proj_min[3] = 1e9f;
        g_proj_max[2] = g_proj_max[3] = -1e9f;
        g_proj_min[0] = g_proj_min[1] = 1e9f;
        g_proj_max[0] = g_proj_max[1] = -1e9f;
        LogLine(counts);
        wchar_t line[320];
        float sound_rain = 0.0f, sound_wind = 0.0f;
        audio::Levels(&sound_rain, &sound_wind);
        swprintf_s(line, L"debug: rain %.2f snow %.2f storm %.2f fog %.2f%s | sun %s %.2f %.2f %.2f | sound blocks %d rms %.4f peak %.3f, mixer rain %.2f wind %.2f",
            g_rain, g_snow, g_storm, fog_eased, dungeon ? L" (dungeon)" : L"", have_sun ? L"travels" : L"none", sun[0], sun[1], sun[2], blocks, rms, peak,
            sound_rain, sound_wind);
        LogLine(line);
    }
    const bool active = rain > 0.003f || snow > 0.003f || fog_eased > 0.005f || g_clock - g_strike_time < 1.0;

    static bool audio_started = false;
    if (audio_started || active)
    {
        audio_started = true;
        audio::Start();
        const float game_level = GameSoundLevel();
        static float logged_level = -1.0f;
        if (std::fabs(game_level - logged_level) > 0.01f)
        {
            logged_level = game_level;
            wchar_t line[96];
            swprintf_s(line, L"game sound level %.2f (Ambient Sounds)", game_level);
            LogLine(line);
        }
        // The audio thread applies the game-activation focus gate; keep this
        // value limited to the Ambient Sounds category here.
        audio::SetVolume(kWeatherVolume * GameSoundCategoryLevel());
        audio::SetMix(kWeatherRainVolume, kWeatherRoofVolume, kWeatherWindVolume, kWeatherThunderVolume);
        audio::SetLevels(std::min(1.0f, g_rain * 0.9f), std::min(1.0f, g_snow * (0.3f + 0.7f * g_storm)));
        audio::SetIndoor(g_indoor);
    }
    else
    {
        audio::SetLevels(0.0f, 0.0f);
    }
    if (g_thunder_time >= 0.0 && g_clock >= g_thunder_time)
    {
        g_thunder_time = -1.0;
        if (GameSoundLevel() > 0.0f)
            audio::Thunder(g_thunder_nearness, g_thunder_loudness);
    }
    IDirect3DDevice9* const device = d3d_queue::GameDevice();
    // Water needs the world's readable depth even with no weather to draw:
    // then the pass only keeps the depth in place (and clears the stencil).
    const bool depth_only = !active && water::WantsDepth();
    if (!active && !depth_only)
    {
        d3d_queue::SetBlendDepth(false);
        d3d_queue::SetFigureMarks(false);
        d3d_queue::SetPlateMarks(false);
        d3d_queue::SetEffectMarks(false);
        monster_corpse::DeferSparks(false);
        return;
    }
    D3DMATRIX view{}, projection{};
    if (device == nullptr || !d3d_queue::WorldMatrices(&view, &projection))
    {
        if (!g_logged_device)
        {
            g_logged_device = true;
            LogLine(L"storm, but no D3D worker device or world camera yet: nothing drawn");
        }
        return;
    }
    // The catch-up pass at Present (a world frame without the interface) took
    // whatever 3D camera was set last: on every such frame in the logs that was
    // a small scene's (near 4, far 1000, narrow and tall), and the fog then
    // rebuilt the world's depth with it. It only draws with the projection the
    // last interface frame's pass used.
    if (g_catch_up)
    {
        const D3DMATRIX& last = g_ui_projection;
        const auto near_same = [](float a, float b) { return std::fabs(a - b) <= 0.01f * std::max(std::fabs(a), std::fabs(b)) + 1e-6f; };
        if (!g_have_ui_projection || !near_same(projection._11, last._11) || !near_same(projection._22, last._22) ||
            !near_same(projection._43, last._43))
        {
            ++g_catch_up_refused;
            return;
        }
    }
    else
    {
        g_ui_projection = projection;
        g_have_ui_projection = true;
    }
    if (!g_logged_running)
    {
        g_logged_running = true;
        LogLine(L"drawing weather");
    }
    const View v = MakeView(view);
    if (g_clock >= g_next_roof_check)
    {
        g_next_roof_check = g_clock + 0.25;
        // Indoors only when it is covered every way up: straight up, and 45
        // degrees out to four sides. A tree or an eave blocks some of them;
        // a house (roof and walls) blocks them all.
        const Vec3 above = v.eye + v.world_up * 1800.0f;
        int clear = LineOfSight(v.eye, above);
        if (clear == 0)
        {
            const Vec3 sides[4] = {v.h1, v.h1 * -1.0f, v.h2, v.h2 * -1.0f};
            for (const Vec3& side : sides)
            {
                if (LineOfSight(v.eye, v.eye + (v.world_up + side) * 1300.0f) != 0)
                {
                    clear = 1;
                    break;
                }
            }
        }
        if (s.debug)
        {
            g_los_up = clear;
            g_los_down = LineOfSight(v.eye, v.eye - v.world_up * 1800.0f);
            g_los_eye[0] = v.eye.x;
            g_los_eye[1] = v.eye.y;
            g_los_eye[2] = v.eye.z;
        }
        // Two readings in a row before going indoors: a camera brushing a
        // wall sees every ray blocked for a moment.
        static int blocked_in_a_row = 0;
        blocked_in_a_row = clear == 0 ? blocked_in_a_row + 1 : 0;
        const bool roof = blocked_in_a_row >= 2;
        if (roof != g_roof && s.debug) LogLine(roof ? L"debug: under a roof" : L"debug: open sky");
        g_roof = roof;
    }
    g_indoor = Ease(g_indoor, g_roof ? 1.0f : 0.0f, dt, 0.3f);
    // The roof map whenever there is weather to keep out from under roofs:
    // falling rain and snow, storm haze, wet ground and settled snow.
    const bool shelter = s.shelter && (g_rain > 0.01f || g_snow > 0.01f || g_storm > 0.01f ||
                                       s.cover * g_snow_cover > 0.01f || s.wet * g_wet > 0.01f);
    if (shelter)
    {
        LARGE_INTEGER r0, r1;
        QueryPerformanceCounter(&r0);
        BuildRoofMap(v.eye, 4);
        QueryPerformanceCounter(&r1);
        g_roof_us += static_cast<double>(r1.QuadPart - r0.QuadPart) * 1e6 / static_cast<double>(g_frequency.QuadPart);
    }
    ++g_roof_frames;

    // Thunderstorms: the server marks a storm with lightning (a seed). Strikes
    // come from the seed and the game clock (synced from the server), so every
    // player in the storm sees the same strike at the same moment, in the same
    // compass direction. The preview keeps its own strikes, for testing.
    const float thunder_storm = std::min(g_rain, g_storm);
    const int seed = g_server_lightning.load();
    if (s.lightning && !dungeon && thunder_storm > 0.25f && seed != 0 && s.preview == Preview::kOff)
    {
        const float seconds = ReadOr<float>(game::Address(sym::GameClock.va), -1.0f);
        if (std::isfinite(seconds) && seconds >= 0.0f)
        {
            // One chance per 24 game seconds (one real second at the normal speed).
            const auto slot = static_cast<std::int64_t>(seconds / 24.0f);
            if (slot != g_last_strike_slot)
            {
                const bool first = g_last_strike_slot < 0;
                g_last_strike_slot = slot;
                const std::uint32_t h = Hash(static_cast<std::uint32_t>(seed), static_cast<std::uint32_t>(slot));
                if (!first && h % 1000U < 85U)
                {
                    Strike(v, thunder_storm, false, h);
                    if (s.debug)
                    {
                        wchar_t line[96];
                        swprintf_s(line, L"shared strike: slot %lld, hash %08x", static_cast<long long>(slot), h);
                        LogLine(line);
                    }
                }
            }
        }
    }
    else if (s.lightning && !dungeon && s.preview == Preview::kStorm && thunder_storm > 0.4f)
    {
        if (g_next_strike < 0.0) g_next_strike = g_clock + 3.0 + 6.0 * Random();
        if (g_clock >= g_next_strike)
        {
            Strike(v, thunder_storm);
            g_next_strike = g_clock + 6.0 * (0.35f + 1.3f * Random());
        }
    }
    else
    {
        g_next_strike = -1.0;
        g_last_strike_slot = -1;
    }

    Frame& f = g_frames[g_slot];
    f.view = view;
    f.projection = projection;
    f.dt = dt;
    f.time = static_cast<float>(g_clock);
    f.rain = rain;
    f.snow = snow;
    f.storm_wind = std::clamp(g_storm, 0.0f, 1.2f);
    f.rain_haze = s.haze * std::clamp(g_storm * std::min(1.0f, g_rain * 1.5f), 0.0f, 1.2f);
    f.snow_haze = s.haze * std::clamp(g_storm * std::min(1.0f, g_snow * 1.5f), 0.0f, 1.2f);
    f.gloom = std::clamp(0.3f * f.rain_haze + 0.12f * f.snow_haze, 0.0f, 0.4f);
    const float envelope = FlashEnvelope(g_clock - g_strike_time);
    f.flash = envelope * (0.4f + 0.6f * g_strike_nearness);
    ReadFogColour(f.fog);
    f.wind[0] = std::cos(g_wind_angle);
    f.wind[1] = std::sin(g_wind_angle);
    f.bolt = g_bolt;
    // One fog for all of it, drawn per pixel from the depth buffer: an even haze
    // (the mist, and the storm's rain or snow) and banks lying in low ground
    // (dawn fog, the server's fog band, the preview).
    const float mist = std::min(fog_eased, s.mist);
    const float banks = std::max(0.0f, fog_eased - s.mist);
    // Capped: a blizzard bottoms out near 4600 units of visibility, rain near 8500.
    const float haze = std::min(1.25f, mist + std::max(0.75f * f.rain_haze, 1.0f * f.snow_haze));
    f.fog_density = haze + banks;
    // Blended draws that write no depth (terrain where zones meet, name
    // plates) give it, so the fog doesn't see sky through them.
    d3d_queue::SetBlendDepth(f.fog_density > 0.005f && s.blend_depth);
    const bool ground = s.wet * g_wet > 0.01f || s.cover * g_snow_cover > 0.01f;
    d3d_queue::SetFigureMarks(s.figures && ground);
    monster_corpse::DeferSparks(ground);
    // Name plates are laid over everything the pass draws (fog, snow, falling
    // rain and snow), so marked whenever it draws at all.
    f.plates = s.figures;
    d3d_queue::SetPlateMarks(f.plates);
    // Spell effects over the weather whenever it draws over the world.
    f.effects = s.effects;
    d3d_queue::SetEffectMarks(f.effects);
    {
        // Visibility (95% hidden) of the haze: ~88000 units in the mist, 5000 to
        // 9000 in a storm. Banks: ~4000 units at their floor, thinning over a
        // scale height of 300..750 units.
        const float visibility = 120000.0f * std::exp(-2.6f * haze);
        f.fog_haze = haze > 0.001f ? 3.0f / visibility : 0.0f;
        f.fog_floor = 0.001f * banks;
        f.fog_falloff = 1.0f / (300.0f + 450.0f * std::min(1.0f, banks));
        f.fog_noise = 0.35f + 0.5f * std::min(1.0f, banks);
        const float total_haze = f.rain_haze + f.snow_haze;
        const float snow_share = total_haze > 0.01f ? f.snow_haze / total_haze : 0.0f;
        const float storm_share = std::clamp(total_haze / std::max(0.01f, f.fog_density), 0.0f, 1.0f);
        // The game keeps its fog colour matched to the sky at every hour, so the
        // fog starts from it and is never brighter than the sky behind it. Thick
        // fog loses some of the sky's blue; storms go slate, snow goes white.
        const DWORD game = d3d_queue::GameFogColour();
        const float game_rgb[3] = {((game >> 16) & 0xFF) / 255.0f, ((game >> 8) & 0xFF) / 255.0f, (game & 0xFF) / 255.0f};
        const float luma = 0.3f * game_rgb[0] + 0.59f * game_rgb[1] + 0.11f * game_rgb[2];
        const float grey = std::clamp(f.fog_density / 1.2f, 0.0f, 0.6f);
        const float storm_tone[3] = {0.82f + 0.1f * snow_share, 0.86f + 0.08f * snow_share, 0.92f + 0.05f * snow_share};
        // Fog banks are lit mist: pale in daylight however dark the game's fog
        // colour runs after a storm, grey-blue at dusk, dark at night.
        float sun_dir[3]{}, sun_rgb[3]{};
        float daylight = 0.5f;
        if (ReadSun(sun_dir, sun_rgb))
        {
            const float up = -(sun_dir[0] * v.world_up.x + sun_dir[1] * v.world_up.y + sun_dir[2] * v.world_up.z);
            daylight = std::clamp(0.2f + 1.6f * up, 0.08f, 1.0f);
        }
        const float bank_share = banks / std::max(0.001f, haze + banks);
        const float bank_tone[3] = {0.80f, 0.83f, 0.86f};
        for (int k = 0; k < 3; ++k)
        {
            float c = game_rgb[k] + (luma - game_rgb[k]) * grey;
            c *= 1.0f + (storm_tone[k] * (0.55f + 0.45f * snow_share) - 1.0f) * storm_share;
            c += (bank_tone[k] * daylight - c) * bank_share * 0.75f;
            f.fog_rgb[k] = std::clamp(c + f.flash * 0.25f, 0.0f, 1.0f);
        }
    }
    f.shafts = s.shafts;
    f.indoor = g_indoor;
    f.shelter = shelter;
    f.wet = s.wet * g_wet;
    f.snow_cover = s.cover * g_snow_cover;
    f.figure_marks = d3d_queue::FigureMarksOn();
    f.depth_only = depth_only;
    // Recorded draws only: the queue tracks the render states it records.
    f.world_depth = !d3d_queue::Enabled() || d3d_queue::WorldDepthDrawn(&f.depth_elsewhere);
    {
        // A 3D scene drawn after the world with its own camera (logged once a
        // minute): the weather keeps the world's camera (d3d_queue::WorldMatrices).
        static std::uint32_t other = 0;
        static ULONGLONG next_other = 0;
        other += d3d_queue::OtherDepthCameraDraws();
        const ULONGLONG now_ms = GetTickCount64();
        if (other > 0 && now_ms >= next_other)
        {
            next_other = now_ms + 60000;
            wchar_t line[160];
            swprintf_s(line, L"%u depth-writing draws used another camera than the world's (a 3D scene after the world): the weather keeps the world's", other);
            LogLine(line);
            other = 0;
        }
    }
    f.splash = std::min(1.0f, g_rain) * std::min(1.0f, s.rain);
    {
        float direction[3]{}, colour[3]{};
        f.have_sun = ReadSun(direction, colour);
        if (f.have_sun)
        {
            // D3D lights point the way the light travels; the sun is the other way.
            const Vec3 toward = Normalized(Vec3{-direction[0], -direction[1], -direction[2]});
            f.sun[0] = toward.x;
            f.sun[1] = toward.y;
            f.sun[2] = toward.z;
            for (int k = 0; k < 3; ++k) f.sun_colour[k] = std::clamp(colour[k], 0.0f, 1.5f);
            static bool logged = false;
            if (!logged)
            {
                logged = true;
                wchar_t line[160];
                swprintf_s(line, L"sun: toward %.2f %.2f %.2f colour %.2f %.2f %.2f",
                    f.sun[0], f.sun[1], f.sun[2], f.sun_colour[0], f.sun_colour[1], f.sun_colour[2]);
                LogLine(line);
            }
        }
    }
    f.bolt.brightness = std::min(1.0f, envelope * 1.3f);
    const DWORD slot = static_cast<DWORD>(g_slot);
    g_slot = (g_slot + 1) % kSlots;

    if (d3d_queue::Enabled())
    {
        static const float kNoPlane[4]{};
        device->SetClipPlane(d3d_queue::kTagBase | slot, kNoPlane);
    }
    else
    {
        DrawFrame(device, slot);
    }
}

// Frames since the interface last began (UI scene begin), and whether this
// frame's pass ran. DAoC presents some world frames without drawing its
// interface; without this the effects blink off on them.
int g_frames_since_ui = 1000;
bool g_drew_this_frame{};
// Presents without the world's interface (character select, the login screen,
// a load) before the weather sound is faded out: the weather pass only runs in
// the world, so without this the mixer kept playing the last storm.
constexpr int kAwayFrames = 30;
bool g_away{};

void __cdecl OnUiScene()
{
    ++g_count_ui;
    if (d3d_queue::WorldDrawnThisFrame()) ++g_count_ui_world;
    g_frames_since_ui = 0;
    g_drew_this_frame = true;
    if (g_away)
    {
        g_away = false;
        audio::SetAway(false);
        LogLine(L"back in the world: weather sound follows the sky again");
    }
    // The game's own snowfall off while btmod's passes have drawn lately.
    static int frames_without_draw = 1000;
    if (g_drawn_since_ui.exchange(0) > 0) frames_without_draw = 0;
    else if (frames_without_draw < 1000) ++frames_without_draw;
    // Snow off: the game's snowfall stays hidden too, btmod drawing or not.
    const bool snow_off = !SnowWanted();
    const bool hide = snow_off || (g_settings.enabled && g_settings.snow > 0.01f && frames_without_draw < 120);
    if (hide && !g_hide_game_snow)
    {
        g_hide_game_snow = true;
        HideGameSnowNow();
        LogLine(snow_off ? L"the game's own snowfall hidden (snow off)" : L"the game's own snowfall hidden (btmod draws the flakes)");
    }
    g_hide_game_snow = hide;
    BeforeUiScene();
}

void __cdecl OnPresent()
{
    // A world frame (the interface drew recently) that skipped the interface.
    // Not a frame shown again without redrawing the world: that one already
    // has the effects on it.
    if (!g_drew_this_frame && g_frames_since_ui < 8 && d3d_queue::WorldDrawnThisFrame())
    {
        ++g_count_present;
        g_catch_up = true;
        BeforeUiScene();
        g_catch_up = false;
    }
    g_drew_this_frame = false;
    if (g_frames_since_ui < 1000) ++g_frames_since_ui;
    if (!g_away && g_frames_since_ui >= kAwayFrames)
    {
        g_away = true;
        g_thunder_time = -1.0;
        audio::SetAway(true);
        LogLine(L"out of the world: weather sound faded out");
    }
    static ULONGLONG next_away_debug = 0;
    if (g_away && g_settings.debug && GetTickCount64() >= next_away_debug)
    {
        next_away_debug = GetTickCount64() + 5000;
        int blocks = 0;
        float rms = 0.0f, peak = 0.0f;
        audio::Stats(&blocks, &rms, &peak);
        wchar_t line[128];
        swprintf_s(line, L"debug (out of the world): sound blocks %d rms %.4f peak %.3f", blocks, rms, peak);
        LogLine(line);
    }
}

// At 0x58f1a7 the weather update calls the game's snowfall setter with the
// snow amount pushed as a float (EAX = the snow system; ret 4). Amount 0 hides
// its particles; the stored amount (+0x1a3c, which btmod reads) is untouched.
__declspec(naked) void GameSnowAmountStub()
{
    __asm
    {
        cmp byte ptr [g_hide_game_snow], 0
        je keep
        mov dword ptr [esp + 4], 0
    keep:
        jmp dword ptr [g_game_snow_amount]
    }
}

__declspec(naked) void UiSceneBeginStub()
{
    __asm
    {
        pushad
        pushfd
        call OnUiScene
        popfd
        popad
        jmp dword ptr [g_ui_scene_begin]
    }
}

void Status()
{
    const Settings& s = g_settings;
    float sun[3]{}, colour[3]{};
    if (ReadSun(sun, colour))
    {
        char sun_line[160];
        std::snprintf(sun_line, sizeof(sun_line), "Sun: light travels %.2f %.2f %.2f, colour %.2f %.2f %.2f.",
            sun[0], sun[1], sun[2], colour[0], colour[1], colour[2]);
        chat::Print(sun_line);
    }
    char line[256];
    std::snprintf(line, sizeof(line),
        "Weather effects %s: rain %.1f, snow %.1f, haze %.1f, fog %.1f, mist %.2f, shafts %.1f, lightning %s, Ambient Sounds %.2f, preview %s, quality %s. Now: rain %.2f, snow %.2f, storm %.2f.",
        s.enabled ? "on" : "off", s.rain, s.snow, s.haze, s.fog, s.mist, s.shafts, s.lightning ? "on" : "off",
        GameSoundLevel(), PreviewName(s.preview), s.low ? "low" : "high", g_rain, g_snow, g_storm);
    chat::Print(line);
    if (g_server_snow_off.load()) chat::Print("Snow is turned off on this server.");
    else if (!SnowWanted()) chat::Print(g_snow_session.load() == 0 ? "Snow is off for this session (/snow on)." : "Snow is off (launcher settings).");
    if (g_in_dungeon.load()) chat::Print("You are in a dungeon: no weather here (the preview too shows only outside).");
}

void Command(const std::string& arguments)
{
    if (!g_commands_allowed.load())
    {
        // Not staff: the server gets the line, as for any command it may not know.
        chat::Submit(arguments.empty() ? std::string("/weatherfx") : "/weatherfx " + arguments);
        return;
    }
    std::istringstream words(arguments);
    std::string first, second;
    words >> first >> second;
    for (char& c : first) c = static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
    for (char& c : second) c = static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
    // The launcher may have written the file since the last 2 s check: read it
    // first, so saving this change does not undo that one.
    LoadSettings();
    if (first.empty() || first == "status")
    {
        Status();
        return;
    }
    bool ok = false;
    if (first == "on" || first == "off") ok = ApplySetting(g_settings, "enabled", first);
    else if (first == "record")
    {
        // /weatherfx record [name]: the next 8 s of weather sound to <name>.wav beside the game.
        std::string name = second.empty() ? "weather-sound" : second;
        for (char& c : name)
            if (!std::isalnum(static_cast<unsigned char>(c)) && c != '-' && c != '_') c = '_';
        const std::filesystem::path path = SettingsPath().parent_path() / (std::wstring(name.begin(), name.end()) + L".wav");
        audio::Record(path.c_str(), 8.0f);
        chat::Print("Recording 8 s of weather sound.");
        return;
    }
    else if (first == "cost")
    {
        // GPU time per effect over the next 5 s, printed here (no log digging).
        g_cost_until = GetTickCount64() + 7000;
        g_cost_restart = true;
        chat::Print("Measuring the weather's GPU cost for 5 seconds...");
        return;
    }
    else if (first == "strike")
    {
        D3DMATRIX view{}, projection{};
        if (d3d_queue::WorldMatrices(&view, &projection))
        {
            Strike(MakeView(view), 1.0f, true);
            LogLine(L"strike (command)");
            chat::Print("Lightning strike.");
        }
        return;
    }
    else if (!second.empty()) ok = ApplySetting(g_settings, first, second);
    if (!ok)
    {
        chat::Print("Usage: /weatherfx [on|off|status|strike] or /weatherfx <rain|snow|haze|fog|mist|shafts|wet|cover> <0..2>, "
                    "/weatherfx <lightning|effects> <on|off>, /weatherfx preview <off|rain|storm|snow|blizzard|fog>, /weatherfx quality <high|low>, /weatherfx cost");
        return;
    }
    SaveSettings();
    Status();
    if (first == "debug")
        chat::Print(g_settings.debug ? "Weather debug on: timings go to btui-stats-panel.log every 5 s. /weatherfx cost shows the GPU cost here."
                                     : "Weather debug off.");
}
// /snow [on|off]: every player. Takes effect on the next frame and lasts this
// session; the launcher's Snow setting is the saved one.
void SnowCommand(const std::string& arguments)
{
    std::istringstream words(arguments);
    std::string word;
    words >> word;
    for (char& c : word) c = static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
    bool on = false;
    if (word.empty()) on = !SnowWanted();  // /snow alone toggles
    else if (!ParseBool(word, &on))
    {
        chat::Print("Usage: /snow <on|off>");
        return;
    }
    g_snow_session.store(on ? 1 : 0);
    LogLine(on ? L"/snow on" : L"/snow off");
    if (g_server_snow_off.load()) chat::Print("Snow is turned off on this server.");
    else if (on) chat::Print("Snow on.");
    else if (g_settings.snow_enabled) chat::Print("Snow off for this session. Turn off Snow in the launcher's settings to keep it off.");
    else chat::Print("Snow off.");
}

// The 0x92 Weather handler: read Blackthorn's effects short before the game
// handles the packet (ESI = payload, already byteswapped except that short).
void* g_weather_packet{};

void __cdecl OnWeatherPacket(const unsigned char* payload)
{
    unsigned char effects[2]{};
    if (!ReadBytes(reinterpret_cast<std::uintptr_t>(payload) + 14, effects, 2)) return;
    const int fog = effects[0];
    const int lightning = effects[1] & 0x7F;
    const bool snow = (effects[1] & 0x80) != 0;
    if (fog != g_server_fog.load() || lightning != g_server_lightning.load() || snow != g_server_snow.load())
    {
        wchar_t line[112];
        swprintf_s(line, L"server weather: fog %d, lightning seed %d, snow %d", fog, lightning, snow ? 1 : 0);
        LogLine(line);
    }
    g_server_fog.store(fog);
    g_server_lightning.store(lightning);
    g_server_snow.store(snow);
    // Blackthorn trailer after the effects short: 'B' 'T', flags, flags ^ 0x5A
    // (bit 0: snow off server-wide). A server without it leaves other bytes
    // there, which the check rejects.
    unsigned char trailer[4]{};
    bool server_snow_off = false;
    if (ReadBytes(reinterpret_cast<std::uintptr_t>(payload) + 16, trailer, 4) &&
        trailer[0] == 0x42 && trailer[1] == 0x54 && (trailer[2] ^ 0x5A) == trailer[3])
        server_snow_off = (trailer[2] & 1) != 0;
    if (g_server_snow_off.exchange(server_snow_off) != server_snow_off)
        LogLine(server_snow_off ? L"server: snow off for everyone" : L"server: snow allowed again");
}

__declspec(naked) void WeatherPacketStub()
{
    __asm
    {
        pushad
        pushfd
        push esi
        call OnWeatherPacket
        add esp, 4
        popfd
        popad
        jmp dword ptr [g_weather_packet]
    }
}

// Some ways of entering a line (not all go through the typed-line function the
// chat hook watches) still send it to the server as a command packet: catch
// /weatherfx there too, so it never reaches the server ("No such command").
using SendTcpFn = unsigned(__cdecl*)(const unsigned char*, unsigned, unsigned, unsigned);
SendTcpFn g_send_tcp{};

unsigned __cdecl SendTcpHook(const unsigned char* payload, unsigned opcode, unsigned length, unsigned param)
{
    if ((opcode & 0xFF) == 0xAF && payload != nullptr && length > 2 && length < 512)
    {
        std::string line(reinterpret_cast<const char*>(payload) + 1, strnlen(reinterpret_cast<const char*>(payload) + 1, length - 1));
        if (!line.empty() && (line[0] == '&' || line[0] == '/'))
        {
            const std::size_t space = line.find(' ');
            std::string name = line.substr(1, space == std::string::npos ? std::string::npos : space - 1);
            for (char& c : name) c = static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
            if (name == "weatherfx" && g_commands_allowed.load())
            {
                Command(space == std::string::npos ? std::string() : line.substr(space + 1));
                return length;
            }
            if (name == "snow")
            {
                SnowCommand(space == std::string::npos ? std::string() : line.substr(space + 1));
                return length;
            }
        }
    }
    return g_send_tcp(payload, opcode, length, param);
}
}  // namespace

float GameSoundFocusLevel()
{
    return ReadGameSoundFocusLevel();
}

void AllowCommands()
{
    g_commands_allowed.store(true);
}

void WindNow(float* storm, float* angle, float* rain, float* snow)
{
    // Plain floats the game thread eases each frame; a torn read is harmless.
    *storm = std::clamp(g_storm, 0.0f, 1.2f);
    *angle = g_wind_angle;
    *rain = std::clamp(g_rain, 0.0f, 1.2f);
    *snow = std::clamp(g_snow, 0.0f, 1.2f);
}

float RainNow()
{
    return g_settings.enabled ? g_rain * g_settings.rain : 0.0f;
}

bool InDungeon()
{
    return g_in_dungeon.load();
}

bool SnowOff()
{
    return !SnowWanted();
}

bool LightNow(float fog[3], float sun[3], float toward_sun[3])
{
    ReadFogColour(fog);
    float direction[3]{};
    if (!ReadSun(direction, sun))
    {
        sun[0] = sun[1] = sun[2] = 0.8f;
        toward_sun[0] = toward_sun[1] = 0.0f;
        toward_sun[2] = -1.0f;
        return false;
    }
    // The light travels along `direction`; the sun lies the other way.
    for (int k = 0; k < 3; ++k) toward_sun[k] = -direction[k];
    return true;
}

bool Install(LogFunction log)
{
    g_log = log;
    QueryPerformanceFrequency(&g_frequency);
    g_random ^= static_cast<std::uint32_t>(GetTickCount64());
    if (!game::IsExpectedBuild())
    {
        LogLine(L"unexpected game1127.dll build: off");
        return false;
    }
    LoadSettings();
    if (!std::filesystem::exists(SettingsPath())) SaveSettings();
    g_ui_scene_begin = reinterpret_cast<const void*>(game::Address(sym::UiSceneBeginCall.target));
    d3d_queue::SetTagHandler(&TagHandler);
    d3d_queue::SetResetHandler(&OnReset);
    d3d_queue::SetPresentHandler(&OnPresent);
    static Patcher patcher("weather", log);
    patcher.RedirectCall(sym::UiSceneBeginCall, reinterpret_cast<const void*>(&UiSceneBeginStub));
    g_game_snow_amount = reinterpret_cast<const void*>(game::Address(sym::GameSnowAmountCall.target));
    patcher.RedirectCall(sym::GameSnowAmountCall, reinterpret_cast<const void*>(&GameSnowAmountStub));
    patcher.Hook(sym::SendTcp, &SendTcpHook, &g_send_tcp);
    patcher.Hook(sym::WeatherPacket, &WeatherPacketStub, &g_weather_packet);
    if (!patcher.Commit())
    {
        LogLine(L"could not hook the UI scene begin: off");
        return false;
    }
    chat::Install(log);
    chat::RegisterCommand("weatherfx", &Command);
    chat::RegisterCommand("snow", &SnowCommand);
    LogLine(g_settings.enabled ? L"installed (on)" : L"installed (off in btmod-weather.txt)");
    return true;
}
}  // namespace btmod::weather
