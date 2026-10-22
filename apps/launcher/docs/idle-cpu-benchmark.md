# Launcher idle CPU benchmark — 22 October 2026

**The 95.6% reduction applies only to steady-state login rendering after a
30-second warmup, when the finite leaf introduction has finished. It is not a
whole-launcher or startup performance figure.** The intro-period results below
measure the remaining cost while the new leaves are still animating.

The login screen continuously animated 38 clipped, shadowed leaves over the
background and translucent panels. Even with no user interaction, this kept
Chromium rendering and compositing. In the accelerated baseline, CPU usage was
approximately 13.98% in Electron's GPU process and 2.04% in its renderer process.
These are CPU measurements, not GPU utilization percentages.

A diagnostic run hiding only the leaf container reduced CPU from 16.13% to
0.64% of one core (20-second samples after a 5-second warmup). That isolated the
continuous leaf effect as the main cause in this workload.

## Change

- Use 12 leaves and play each animation once. The introduction finishes within
  18 seconds, with the leaves fading completely out.
- Remove the leaf effect and stop background slideshow timers while the window
  is hidden, the game is running, or reduced motion is requested. Visibility
  and reduced-motion changes are handled immediately, with listener cleanup.
- Keep the background slideshow during ordinary visible use. The introduction
  can play again when decorative motion is re-enabled.

## Before and after

All values below are mean CPU percentages where **100% means one logical core**.
On this 12-thread machine, divide by 12 for whole-machine CPU percentages.

| Workload                                      |  Before |  After |          Reduction |
| --------------------------------------------- | ------: | -----: | -----------------: |
| Steady-state login, GPU acceleration enabled  | 16.036% | 0.707% |              95.6% |
| Steady-state login, forced software rendering |  9.020% | 1.448% |              83.9% |
| Hidden login, GPU acceleration enabled        |  0.019% | 0.019% | Already negligible |
| Hidden login, forced software rendering       |  0.026% | 0.006% | Already negligible |

The visible accelerated result corresponds to approximately **1.336% → 0.059%**
of total machine CPU. Results vary with hardware, drivers, and display scaling.

The three consecutive 20-second blocks of the accelerated sample were
16.284 / 15.927 / 15.897% before and 0.874 / 0.699 / 0.550% after. These are
blocks of one run, not three independent trials. Exact measurements for all
steady-state runs are in [idle-cpu-benchmark-results.json](idle-cpu-benchmark-results.json).

### Intro period: first 20 seconds after login appears

| Rendering mode            |  Before |  After | Reduction |
| ------------------------- | ------: | -----: | --------: |
| GPU acceleration enabled  | 14.242% | 4.529% |     68.2% |
| Forced software rendering |  9.019% | 7.296% |     19.1% |

These separate runs have **no warmup and no settling delay**. Sampling begins
as soon as the login DOM is detected; the first leaf animation was between
0 and 128 ms old in all four runs. Each run records 20 one-second samples,
including the finite effect and its transition to idle. The fixed introduction
still costs CPU, especially with software rendering: its improvement is much
smaller than the steady-state improvement. It can recur when decorative motion
is re-enabled. These are single runs, not statistical confidence intervals.

The intro comparison uses production bundles from the clean PR worktree, with
the original three production files restored from base `856de60d276383cf70cfbeb0fc874298f60614e2`
for the before bundle. The after bundle contains the PR fix. Dependencies,
window size, hardware, and network isolation are unchanged. The result JSON
includes the animation age at measurement start and every one-second sample.
This window starts after login appears; it does not measure Electron startup
or loading JavaScript before that point.

## Method

- Windows, AMD Ryzen 5 5600X, 12 logical processors.
- Electron 22.3.27 / Chromium 108.0.5359.215; 1280 × 800 transparent window.
- Production Vite bundles, identical installed dependencies for both builds.
  Baseline checkout HEAD: `b965560ed2`. The three changed production files
  matched PR base `856de60d276383cf70cfbeb0fc874298f60614e2` before this change.
- Steady-state cases: 30-second warmup, then a 2-second settling period and 60 one-second visible
  samples; hide the window, settle for 2 seconds, then take 20 hidden samples.
- Sum `app.getAppMetrics()` CPU across the benchmark's Electron processes.
  Prime the CPU counters before each sample window.
- Disable native window occlusion detection so desktop overlap cannot silently
  throttle the visible case. Explicit hidden-window throttling stays enabled.
- Load the real login renderer in an isolated browser session and block remote
  requests. No authenticated account, downloading, patching, or game process.
- Software mode calls `app.disableHardwareAcceleration()`. This exercises the
  rendering mode used by the Linux default, but is **a Windows measurement**,
  not a native Linux benchmark.

This isolates idle login rendering. It does not measure the full launcher's
native services, hashing, downloads, or in-game BTUI windows. Hidden rendering
was already cheap before the fix. The reduction should not be presented as a
95.6% improvement to every launcher workload.

## Reproduce

From `apps/launcher`, build the desired revision and run the cases sequentially:

```powershell
npm run build
node scripts/run-idle-cpu-benchmark.mjs --output=idle-cpu-gpu.json
node scripts/run-idle-cpu-benchmark.mjs --software --output=idle-cpu-software.json
node scripts/run-idle-cpu-benchmark.mjs --intro --output=intro-cpu-gpu.json
node scripts/run-idle-cpu-benchmark.mjs --intro --software --output=intro-cpu-software.json
```

For a before comparison, use the same benchmark scripts with an unchanged
baseline production bundle selected with `--root=path/to/baseline/dist`.
`--intro` always samples 20 seconds immediately, ignoring the steady-state
warmup/sample-count settings and skipping the hidden phase.
`--no-leaves --warmup=5 --samples=20` runs the
diagnostic leaf-removal experiment. Neither final after run used that override.

## Validation

- Production TypeScript/Vite build passed in both the working checkout and the
  clean PR worktree based on current `master`.
- Focused Vitest run: **29 tests passed across 5 files** (login tests and motion
  lifecycle test).
- Playwright launcher smoke suite: **3 passed**, also repeated successfully on
  the clean PR branch. Covers animation completion, live reduced-motion changes,
  desktop/compact rendering, and controlled handling of a stale token.
- Visually inspected the settled login screenshot from Electron 22.
