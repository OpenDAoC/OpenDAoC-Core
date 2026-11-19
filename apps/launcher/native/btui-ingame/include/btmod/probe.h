// Exact per-function timing for perf runs (btmod-probes.txt beside game1127.dll).
//
// Each line of btmod-probes.txt names a game function by hex address. Its entry is
// detoured to a stub that swaps the return address for an exit thunk, so the
// function's whole inclusive time is counted whatever its calling convention.
// Only the game thread is timed. btmod's own hooks time themselves with Scope.
// Results go to btmod-probes.log, one line per perf window.
#pragma once

#include <cstdint>
#include <intrin.h>

#include "btmod/game.h"

namespace btmod::probe
{
// Fixed slots for btmod's own hooks (game functions it already detours).
enum Slot : int
{
    kObjectLoop,
    kFigureUpdate,
    kSkinnedDraw,
    kRigidDraw,
    kSyncWait,
    kSoftwareSkin,
    kJobAnimate,
    kJobAdvance,
    kJobUpdate,
    kJobReplay,
    kPresent,
    kFixedSlots,
};

extern bool g_enabled;
extern std::uint32_t g_thread;

bool Begin(int slot);
void End();

// Times one call of a btmod hook on the game thread.
class Scope
{
public:
    explicit Scope(int slot) : open_(g_enabled && Begin(slot)) {}
    ~Scope()
    {
        if (open_) End();
    }

private:
    bool open_;
};

// Reads btmod-probes.txt and installs the address probes. Needs MinHook.
void Install(LogFunction log);

// Called every frame on the game thread (traces one frame on request).
void TraceFrame();

// Called once per perf window on the game thread with its frame count.
void Flush(std::uint32_t frames, std::uint32_t pid);
}  // namespace btmod::probe
