// Rain, wind and thunder for btmod weather, synthesised: no sound files.
//
// Four sounds, each with its own share of the volume (SetMix): rain outdoors,
// rain drumming on a roof, wind, thunder.
//
// One mono 16-bit waveOut stream at 22.05 kHz, refilled in 46 ms blocks by a
// thread of its own. Rain is band-limited noise with sparse drop ticks, wind is
// brown noise through a slowly wandering band-pass, thunder is a crack (when
// near) and a long low rumble with a few swells.
#include "btmod/weather.h"

#include <windows.h>

#include <mmsystem.h>

#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstdint>
#include <mutex>
#include <string>
#include <cstdio>
#include <vector>

namespace btmod::weather::audio
{
namespace
{
constexpr int kRate = 22050;
constexpr int kBlock = 1024;
constexpr int kBuffers = 4;

std::atomic<bool> g_started{};
std::atomic<float> g_rain_target{};
std::atomic<float> g_wind_target{};
std::atomic<float> g_indoor_target{};
std::atomic<float> g_volume{0.35f};
// Out of the world (character select, login screen): the whole mix fades out.
std::atomic<bool> g_away{};
// Each sound's share of the volume: rain outdoors, rain on a roof, wind, thunder.
std::atomic<float> g_rain_mix{1.0f};
std::atomic<float> g_roof_mix{1.0f};
std::atomic<float> g_wind_mix{1.0f};
std::atomic<float> g_thunder_mix{1.0f};
std::atomic<int> g_blocks{};
std::atomic<float> g_rms{};
std::atomic<float> g_peak{};
// The mixer's own rain and wind levels (before the volume and the focus gate).
std::atomic<float> g_rain_now{};
std::atomic<float> g_wind_now{};

struct ThunderVoice
{
    int sample{};
    int length{};
    float loudness{};
    float nearness{};
    float swell_phase[3]{};
    float swell_rate[3]{};
    float low{};
    float lower{};
    float crack_high{};
};

std::mutex g_mutex;
std::vector<ThunderVoice> g_pending;
// A recording asked for (mixer thread writes it).
std::wstring g_record_path;
int g_record_left{};
std::vector<std::int16_t> g_recorded;

void WriteWav(const std::wstring& path, const std::vector<std::int16_t>& data)
{
    FILE* file{};
    if (_wfopen_s(&file, path.c_str(), L"wb") != 0 || file == nullptr) return;
    const std::uint32_t bytes = static_cast<std::uint32_t>(data.size() * 2);
    const std::uint32_t riff = 36 + bytes, fmt_size = 16, rate = kRate, byte_rate = kRate * 2;
    const std::uint16_t pcm = 1, channels = 1, align = 2, bits = 16;
    std::fwrite("RIFF", 1, 4, file); std::fwrite(&riff, 4, 1, file); std::fwrite("WAVEfmt ", 1, 8, file);
    std::fwrite(&fmt_size, 4, 1, file); std::fwrite(&pcm, 2, 1, file); std::fwrite(&channels, 2, 1, file);
    std::fwrite(&rate, 4, 1, file); std::fwrite(&byte_rate, 4, 1, file); std::fwrite(&align, 2, 1, file);
    std::fwrite(&bits, 2, 1, file); std::fwrite("data", 1, 4, file); std::fwrite(&bytes, 4, 1, file);
    std::fwrite(data.data(), 2, data.size(), file);
    std::fclose(file);
}

// xorshift: cheap, and rand() belongs to the game.
std::uint32_t g_seed = 0x9E3779B9U;
inline float Noise()
{
    g_seed ^= g_seed << 13;
    g_seed ^= g_seed >> 17;
    g_seed ^= g_seed << 5;
    return static_cast<float>(static_cast<std::int32_t>(g_seed)) * (1.0f / 2147483648.0f);
}

inline float Uniform()
{
    return Noise() * 0.5f + 0.5f;
}

struct Mixer
{
    float rain_level{};
    float wind_level{};
    // Rain: two one-pole low-passes make a band.
    float rain_low{};
    float rain_lower{};
    float drop{};
    float drop_low{};
    // Wind: brown noise, then a resonant band-pass.
    float brown{};
    float band_low{};
    float band_mid{};
    float gust_phase{};
    float gust{};
    // Under a roof: rain drumming on it (low noise and soft thuds), and a
    // low-pass that muffles the wind and thunder.
    float indoor{};
    float roof_low{};
    float roof_lower{};
    float tap{};
    float tap_low{};
    float tap_lower{};
    float muffle{};
    float presence{1.0f};
    std::vector<ThunderVoice> voices;

    void Fill(std::int16_t* out, int count)
    {
        {
            std::scoped_lock lock(g_mutex);
            for (const ThunderVoice& voice : g_pending) voices.push_back(voice);
            g_pending.clear();
        }
        const float rain_target = std::clamp(g_rain_target.load(), 0.0f, 1.0f);
        const float wind_target = std::clamp(g_wind_target.load(), 0.0f, 1.0f);
        const float volume = std::clamp(g_volume.load(), 0.0f, 1.0f) * weather::GameSoundFocusLevel();
        const float indoor_target = std::clamp(g_indoor_target.load(), 0.0f, 1.0f);
        const float rain_mix = std::clamp(g_rain_mix.load(), 0.0f, 1.0f);
        const float roof_mix = std::clamp(g_roof_mix.load(), 0.0f, 1.0f);
        const float wind_mix = std::clamp(g_wind_mix.load(), 0.0f, 1.0f);
        const float thunder_mix = std::clamp(g_thunder_mix.load(), 0.0f, 1.0f);
        const float ease = 1.0f / (kRate * 1.5f);
        const bool away = g_away.load();
        if (away && presence < 0.001f)
        {
            // Faded out: forget the storm, so the way back in starts from quiet.
            rain_level = wind_level = 0.0f;
            voices.clear();
        }
        for (int i = 0; i < count; ++i)
        {
            presence += ((away ? 0.0f : 1.0f) - presence) * ease * 3.0f;
            rain_level += (rain_target - rain_level) * ease * 4.0f;
            wind_level += (wind_target - wind_level) * ease * 4.0f;
            indoor += (indoor_target - indoor) * ease * 5.0f;
            float sample = 0.0f;
            float muffled = 0.0f;  // goes through the low-pass

            if (rain_level > 0.0005f)
            {
                const float white = Noise();
                rain_low += (white - rain_low) * 0.55f;
                rain_lower += (rain_low - rain_lower) * 0.06f;
                float rain = (rain_low - rain_lower) * 0.9f;
                // Drops on leaves and stone: sparse ticks, more in a downpour.
                if (Uniform() < 0.0009f + rain_level * 0.004f) drop = (Uniform() * 0.6f + 0.4f);
                drop *= 0.92f;
                drop_low += (drop * Noise() - drop_low) * 0.35f;
                rain += drop_low * 0.55f;
                sample += rain * rain_level * 0.55f * (1.0f - indoor) * rain_mix;
                if (indoor > 0.002f)
                {
                    // On the roof: a deep, even hiss and many soft thuds.
                    roof_low += (white - roof_low) * 0.09f;
                    roof_lower += (roof_low - roof_lower) * 0.012f;
                    float roof = (roof_low - roof_lower) * 1.6f;
                    if (Uniform() < 0.004f + rain_level * 0.012f) tap = Uniform() * 0.7f + 0.3f;
                    tap *= 0.985f;
                    tap_low += (tap * Noise() - tap_low) * 0.12f;
                    tap_lower += (tap_low - tap_lower) * 0.02f;
                    roof += (tap_low - tap_lower) * 1.4f;
                    sample += roof * rain_level * 0.5f * indoor * roof_mix;
                }
            }

            if (wind_level > 0.0005f)
            {
                brown = std::clamp(brown + Noise() * 0.04f, -1.0f, 1.0f) * 0.998f;
                gust_phase += 1.0f / kRate;
                if (gust_phase > 1.0f)
                {
                    gust_phase -= 1.0f;
                    gust = Uniform();
                }
                static float gust_now = 0.5f;
                gust_now += (gust - gust_now) * 0.00004f;
                // A state-variable band-pass whose centre wanders 220..640 Hz.
                const float centre = 220.0f + 420.0f * gust_now;
                const float f = 2.0f * std::sin(3.14159265f * centre / kRate);
                const float q = 0.18f;
                band_low += f * band_mid;
                const float high = brown * 3.0f - band_low - q * band_mid;
                band_mid += f * high;
                muffled += band_mid * wind_level * (0.35f + 0.65f * gust_now) * 0.9f * wind_mix;
            }

            for (ThunderVoice& voice : voices)
            {
                if (voice.sample >= voice.length) continue;
                const float t = static_cast<float>(voice.sample) / kRate;
                const float total = static_cast<float>(voice.length) / kRate;
                // Rumble: brown-ish noise, low-passed twice.
                const float white = Noise();
                voice.low += (white - voice.low) * (0.05f + 0.06f * voice.nearness);
                voice.lower += (voice.low - voice.lower) * 0.08f;
                float swell = 0.0f;
                for (int k = 0; k < 3; ++k)
                {
                    voice.swell_phase[k] += voice.swell_rate[k] / kRate;
                    swell += 0.5f + 0.5f * std::sin(voice.swell_phase[k] * 6.2831853f);
                }
                swell /= 3.0f;
                const float attack = std::min(1.0f, t / (0.08f + 0.35f * (1.0f - voice.nearness)));
                const float decay = std::exp(-t * (1.1f + 1.8f / std::max(1.0f, total)));
                float thunder = voice.lower * 7.0f * attack * decay * (0.45f + 0.9f * swell);
                if (voice.nearness > 0.55f && t < 0.35f)
                {
                    // The crack of a strike close by: bright noise, very short.
                    voice.crack_high += (white - voice.crack_high) * 0.7f;
                    const float crack = (white - voice.crack_high) * std::exp(-t * 18.0f);
                    thunder += crack * 1.6f * (voice.nearness - 0.55f) * 2.2f;
                }
                muffled += thunder * thunder_mix * voice.loudness * (voice.sample < kRate / 3 ? 1.0f - 0.7f * indoor : 1.0f);
                ++voice.sample;
            }

            // Indoors the wind and thunder lose their top; the wind drops a lot.
            muffle += (muffled - muffle) * (1.0f - 0.85f * indoor);
            sample += muffle * (1.0f - 0.45f * indoor);
            sample *= volume * presence;
            // Soft clip.
            sample = sample / (1.0f + std::fabs(sample));
            out[i] = static_cast<std::int16_t>(std::clamp(sample * 30000.0f, -32767.0f, 32767.0f));
        }
        double sum = 0.0;
        float peak = 0.0f;
        for (int i = 0; i < count; ++i)
        {
            const float v = out[i] / 32768.0f;
            sum += v * v;
            peak = std::max(peak, std::fabs(v));
        }
        {
            std::scoped_lock lock(g_mutex);
            if (g_record_left > 0)
            {
                const int take = std::min(count, g_record_left);
                g_recorded.insert(g_recorded.end(), out, out + take);
                g_record_left -= take;
                if (g_record_left == 0) WriteWav(g_record_path, g_recorded);
            }
        }
        g_rms.store(static_cast<float>(std::sqrt(sum / std::max(1, count))));
        g_peak.store(peak);
        g_rain_now.store(rain_level);
        g_wind_now.store(wind_level);
        voices.erase(std::remove_if(voices.begin(), voices.end(),
                         [](const ThunderVoice& v) { return v.sample >= v.length; }),
            voices.end());
    }
};

DWORD WINAPI MixerThread(void* event_handle)
{
    const HANDLE event = static_cast<HANDLE>(event_handle);
    WAVEFORMATEX format{};
    format.wFormatTag = WAVE_FORMAT_PCM;
    format.nChannels = 1;
    format.nSamplesPerSec = kRate;
    format.wBitsPerSample = 16;
    format.nBlockAlign = 2;
    format.nAvgBytesPerSec = kRate * 2;
    HWAVEOUT out{};
    if (waveOutOpen(&out, WAVE_MAPPER, &format, reinterpret_cast<DWORD_PTR>(event), 0, CALLBACK_EVENT) !=
        MMSYSERR_NOERROR)
        return 1;
    static std::int16_t samples[kBuffers][kBlock];
    WAVEHDR headers[kBuffers]{};
    Mixer mixer;
    for (int i = 0; i < kBuffers; ++i)
    {
        headers[i].lpData = reinterpret_cast<LPSTR>(samples[i]);
        headers[i].dwBufferLength = sizeof(samples[i]);
        waveOutPrepareHeader(out, &headers[i], sizeof(WAVEHDR));
        mixer.Fill(samples[i], kBlock);
        waveOutWrite(out, &headers[i], sizeof(WAVEHDR));
    }
    for (;;)
    {
        WaitForSingleObject(event, 200);
        for (WAVEHDR& header : headers)
        {
            if ((header.dwFlags & WHDR_DONE) == 0) continue;
            mixer.Fill(reinterpret_cast<std::int16_t*>(header.lpData), kBlock);
            if (waveOutWrite(out, &header, sizeof(WAVEHDR)) == MMSYSERR_NOERROR) ++g_blocks;
        }
    }
}
}  // namespace

bool Start()
{
    if (g_started.exchange(true)) return true;
    const HANDLE event = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    if (event == nullptr) return false;
    const HANDLE thread = CreateThread(nullptr, 0, &MixerThread, event, 0, nullptr);
    if (thread == nullptr) return false;
    SetThreadPriority(thread, THREAD_PRIORITY_ABOVE_NORMAL);
    CloseHandle(thread);
    return true;
}

void SetLevels(float rain, float wind)
{
    g_rain_target.store(rain);
    g_wind_target.store(wind);
}

void SetAway(bool away)
{
    g_away.store(away);
    if (!away) return;
    std::scoped_lock lock(g_mutex);
    g_pending.clear();
}

void SetIndoor(float indoor)
{
    g_indoor_target.store(indoor);
}

void Thunder(float nearness, float loudness)
{
    ThunderVoice voice;
    voice.nearness = std::clamp(nearness, 0.0f, 1.0f);
    voice.loudness = std::clamp(loudness, 0.0f, 1.5f);
    voice.length = static_cast<int>(kRate * (3.5f + 3.0f * Uniform() + 1.5f * (1.0f - voice.nearness)));
    for (int k = 0; k < 3; ++k)
    {
        voice.swell_phase[k] = Uniform();
        voice.swell_rate[k] = 0.4f + 1.6f * Uniform();
    }
    std::scoped_lock lock(g_mutex);
    if (g_pending.size() < 4) g_pending.push_back(voice);
}

void Record(const wchar_t* path, float seconds)
{
    std::scoped_lock lock(g_mutex);
    g_record_path = path;
    g_recorded.clear();
    g_record_left = static_cast<int>(std::clamp(seconds, 0.5f, 30.0f) * kRate);
}

void SetVolume(float volume)
{
    g_volume.store(volume);
}

void SetMix(float rain, float roof, float wind, float thunder)
{
    g_rain_mix.store(rain);
    g_roof_mix.store(roof);
    g_wind_mix.store(wind);
    g_thunder_mix.store(thunder);
}

void Stats(int* blocks, float* rms, float* peak)
{
    *blocks = g_blocks.load();
    *rms = g_rms.load();
    *peak = g_peak.load();
}

void Levels(float* rain, float* wind)
{
    *rain = g_rain_now.load();
    *wind = g_wind_now.load();
}
}  // namespace btmod::weather::audio
