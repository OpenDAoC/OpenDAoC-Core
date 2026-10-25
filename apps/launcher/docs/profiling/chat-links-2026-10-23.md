# Native chat link profile, 23 October 2026

PR #689 baseline: `0c8c6cb20abc75b2afa60bea57975cd4df1bb1c0`.
Raw counters and timings: [JSON](chat-links-2026-10-23.json).
Reproducible local Kiki workload: [seed](chat-heavy-profile.cs).

## Workload and measurement boundaries

A foreground x86 Release client in the `chat-hotlinks` Kiki environment, stationary
in Jordheim, with a 3438 x 1440 window. Ryzen 5 5600X, RTX 5070. Map, inventory,
patch notes, and native chat windows remained open. Another development client
was running; this is a local comparison, not a controlled production FPS test.

The seed sends **100 incoming chat packets/second** to its own test character,
using prebuilt strings: two exact location references per message, cycling through
512 references. Each action stops after 45 seconds. Captures last 30 seconds.
This exercises wrapping, the 2500-row history ring, metadata capacity/eviction,
validation-cache churn and repeated visible-label rebuilding. The client routes
each incoming message through multiple chat tabs: approximately 21000 split-hook
calls per capture. This uses real incoming chat packets and the real native UI,
rather than a synthetic map-container microbenchmark.

The opt-in `BTUI_CHAT_PROFILE` build overrides C++ new/delete in the statically
linked bridge and its support library. Thread-local scopes count allocation
requests/bytes in the chat draw probe, split hook, label binding, and hover
publisher. Nested allocations are attributed to the innermost scope. Positive
baseline counts establish that the counter is active. This does **not** measure
the original game's CRT, direct Win32 heaps/malloc, CEF JavaScript/native heaps,
the GPU driver, or the .NET server. JSON creation/resolution, tooltip rendering,
and explicit link insertion can still allocate outside these native hot paths.

Frame intervals use QPC between primary-backbuffer **EndScene** calls. The
client did not call the diagnostic device-Present hook, so that initial probe
was discarded. These numbers describe render-loop cadence, not GPU execution,
display presentation, or a guaranteed monitor FPS. Timing includes profiler
counter overhead equally in both builds. Sorting and file I/O happen on a
background worker after collection stops. Each scope keeps at most 100000 timing
samples, reports total call counts, and did not truncate any retained capture.

## Results

| 30-second linked traffic                         |   Baseline | Optimized first run | Optimized repeat |
| ------------------------------------------------ | ---------: | ------------------: | ---------------: |
| Counted C++ heap allocations, all four scopes    |     52,809 |                   0 |                0 |
| Requested allocation bytes                       | 15,390,918 |                   0 |                0 |
| Split-hook calls                                 |     21,000 |              21,000 |           20,867 |
| Render frame median                              |   6.732 ms |            6.070 ms |         5.969 ms |
| Render frame p95                                 |  17.408 ms |           16.110 ms |        14.669 ms |
| Render frame p99                                 |  20.583 ms |           19.550 ms |        18.289 ms |
| Render frame maximum                             |  58.523 ms |           28.613 ms |        23.459 ms |
| Split hook mean (includes original native split) |  13.558 us |           12.347 us |        11.450 us |
| Label binding mean                               |   0.515 us |            0.346 us |         0.349 us |

The baseline allocated 42010 times in split handling, 7770 in label binding,
2910 in the draw probe, and 119 in publishing. Both optimized traffic captures
allocated zero in all four scopes. A separate 20-second optimized idle capture
and 15-second **confirmed link-hover** capture also counted zero allocations.
Hover still displayed the Hadrian's Wall hint, and clicking the exact link
switched BTMap to Hadrian's Wall, coordinates 30000,18167.

Frame tails were lower in these captures. Treat the timing difference as an
observation, not a guaranteed percentage FPS gain: system load, game lighting,
CEF activity, and the second client were not isolated. Native draw-probe p99 was
0.072 ms before and 0.084 ms in the optimized repeat; the allocation fix does not
claim that every timing percentile improved. The repeat's draw-probe maximum
was 0.358 ms. The reliable result is removal of the measured C++ heap churn.

## Changes and regression coverage

- History records, text-pointer bindings, visible labels, and layouts now use
  fixed-capacity pointer maps with stable slots and backward-shift deletion.
  Capacity is unchanged (8192 history/label entries, 32 layouts); storage is
  reserved in the bridge image rather than allocated for individual messages.
- Validation entries store reference IDs in fixed 25-byte buffers.
- Auth-generation polling reads a scalar sequence instead of copying a token.
- Overlay hit testing uses the registry's fixed maximum of 64 window pointers,
  preserving descending z-order and alpha/resize-grip handling.
- Link-bind/hover diagnostics no longer perform file logging on those paths.
- Five native suites pass. The dedicated regression test checks 100000
  map insert/erase/reuse operations and 5000 validation evictions while counting
  C++ new calls; it verifies zero allocations and calibrates its counter first.
  Protocol tests also cover auth-generation updates across shared mappings.

## Reproduce

Copy the seed to the local Kiki seeds directory, register it, run with `--no-play`,
and launch its generated character through Kiki. Build the x86 native bridge with
`-DBTUI_CHAT_PROFILE=ON`, then restart only this environment's launcher/client so
it loads the matching bridge. Keep the test client foreground throughout captures.
Clear any old `btui-chat-profile.control` file before launching a new profiling
process so it does not replay a previous capture automatically.

Run the seed's **Heavy linked chat** action, then write `heavy 30 0` to
`btui-chat-profile.control` beside the _loaded bridge DLL_. The worker writes
`btui-chat-profile-heavy.json` there after 30 seconds. Use a different label for
each run. The third field `1` bypasses only the chat draw probe for diagnosis;
it does not disable split handling or label binding and is not a whole-feature
baseline. **Stop traffic** ends the bounded action early. **Single hover link**
provides a short, stable link for tooltip/navigation checks.

Restore **`BTUI_CHAT_PROFILE=OFF`** and rebuild before ordinary testing/shipping.
The normal build does not link the profiling worker, global allocation overrides,
frame sampling, or file-control mechanism; its scope objects compile away.
