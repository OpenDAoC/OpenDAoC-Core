// btmod weather: storms you can see and hear.
//
// DAoC's own weather is a band of rain or snow that the server sends across a
// region (0x92 Weather). The client works out how deep in the band the player
// is and draws a thin drizzle. This feature reads the same numbers from the sky
// objects and draws, over the world and under the interface:
// - heavy rain as long streaks, slanted by the wind, occluded by the world;
// - snow as drifting flakes that turn into a blizzard in a strong storm;
// - storm haze: camera-facing sheets tested against the depth buffer, so the
//   distance fades out while nearby things stay clear (low visibility);
// - lightning bolts with flashes in thunderstorms, and thunder that follows
//   them after a delay that grows with distance;
// - rain, wind and thunder sound mixed on its own waveOut stream.
//
// It draws through btmod's D3D worker (d3d_queue): the game thread records a
// tagged SetClipPlane where the world ends and the worker draws when it gets
// there. Settings live in btmod-weather.txt beside game1127.dll; /weatherfx in
// chat shows and changes them (GM accounts only). See docs/runtime-weather.md.
#pragma once

#include "btmod/game.h"

namespace btmod::weather
{
// Redirects the UI scene begin and claims /weatherfx. Game image mapped,
// MinHook initialized. Needs d3d_queue's worker to draw.
bool Install(LogFunction log);

// /weatherfx is for staff: the launcher calls this (BtuiAllowWeatherCommands)
// only for a GM account. Until then the line goes to the server like any
// other command, which answers "No such command". Any thread, any time.
void AllowCommands();

// The wind now: storm strength (0 calm .. ~1.2 a full storm, eased), its
// direction in the world's horizontal plane (radians from +x toward +y) and
// the rain and snow where the player is (0..~1, eased). Any thread.
void WindNow(float* storm, float* angle, float* rain, float* snow);

// For the water pass (any thread): how hard it rains where you stand now
// (0..~1.2, eased, times the rain setting), and the world's light: the fog
// colour the game keeps matched to the sky, the sun's colour (both 0..1) and
// the direction toward the sun (world space; false when there is no sun).
float RainNow();
// In a dungeon (any thread): no weather of any kind there, trees included.
bool InDungeon();
// Snow turned off (launcher setting or /snow off): no snow on trees either. Any thread.
bool SnowOff();
bool LightNow(float fog[3], float sun[3], float toward_sun[3]);
// Focus gate for the independent weather stream: follows the game's process
// activation even when rendering pauses, and is safe to read from the mixer.
float GameSoundFocusLevel();
}  // namespace btmod::weather

// Sound for the weather (weather_audio_win.cpp).
namespace btmod::weather::audio
{
// Starts the mixer thread once; false if no output device opened.
bool Start();
// Target loudness of the rain and the wind (0..1), eased by the mixer.
void SetLevels(float rain, float wind);
// 0 outdoors .. 1 under a roof: the rain becomes a muffled drumming on it,
// wind and thunder are muffled too.
void SetIndoor(float indoor);
// True while the player is out of the world (character select, the login
// screen, a long load): the mix fades out in about half a second and the storm
// is forgotten; false fades it back in at the levels set since.
void SetAway(bool away);
// Thunder: nearness 0 (far, a low rumble) .. 1 (overhead, a crack first).
void Thunder(float nearness, float loudness);
// Saves the next few seconds of the mix to a 22 kHz mono WAV (for checking by ear).
void Record(const wchar_t* path, float seconds);
// Overall volume 0..1.
void SetVolume(float volume);
// Each sound's share of the overall volume (0..1): rain outdoors, rain on a
// roof, wind, thunder.
void SetMix(float rain, float roof, float wind, float thunder);
// Blocks handed to the device so far, and the RMS and peak of the last one.
void Stats(int* blocks, float* rms, float* peak);
// The mixer's rain and wind levels now (0..1, before the volume and the focus gate).
void Levels(float* rain, float* wind);
}  // namespace btmod::weather::audio
