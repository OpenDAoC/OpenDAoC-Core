// Crash reports for the game process.
//
// When game1127 dies, players used to see the client vanish with nothing
// left behind. Install() (called by every btui_stats_panel start export, so
// it is on whenever any launcher runtime patch is) writes, beside
// game1127.dll:
//
//   crashes/crash-<date>-<time>-<pid>.txt  readable report: exception, faulting
//       module and game1127 VA, whether the address is inside a btmod patch,
//       registers, likely call stack, address-space use (32-bit clients die
//       when it runs out), loaded modules, btmod patch claims and the last
//       btmod log lines
//   crashes/crash-<date>-<time>-<pid>.dmp  small minidump for WinDbg/VS
//
// Only the newest 10 of each are kept. It also records a report when the
// process exits through ExitProcess/TerminateProcess with a code other than
// 0 or 1 (1 is the client's own normal quit)
// (the CRT's abort(), a fatal error box, a driver calling exit), with the
// caller's stack. In a zone the game catches a fault on its main thread
// itself and quits with _exit(-1), so the exception never reaches the
// unhandled filter: the last exceptions raised are kept as they happen, and
// an exit report leads with the one just before the exit (the dump opens on
// it too).
//
// The report is written by a thread created up front, so a stack overflow
// or a fault on a thread with a broken stack still gets one.
// tools/crash/symbolize.py adds game1127 function names from the
// re-game1127 decompile.
#pragma once

#include "btmod/game.h"

namespace btmod::crash
{
// Idempotent. MinHook must be initialized for the exit tracking; without it
// only the exception reports are on.
void Install(LogFunction log);

// The last lines of btmod logging, copied into the report.
void Breadcrumb(const wchar_t* message);

// Which runtime features started, for the report header ("weather" etc.).
void NoteFeature(const char* name);
}  // namespace btmod::crash
