# Benowyc wall false-clear: asset container selection

The server placed every component 216 units too low because the exporter selected stale duplicate terrain payloads from `frontiers/zones/zone015/csv015.mpk` before consulting `dat015.mpk`. `Exporter.ZoneFile` applied CSV-first precedence to every filename.

Canonical tiny-mpk extraction followed by independent PCX decoding gives 4480 at all four surrounding terrain grid vertices from CSV, but 4696 from DAT (scale 8, offset factor 48). ReadProcessMemory of the active client confirms all four native terrain grid heights are 4696 and keep50's cached center Z is 4696. Its world center is 653184,345569; zone-local grid corners are (215,229), (216,229), (215,230), (216,230).

Native `0x401aea` calls terrain sampler `0x43a9d0` at the keep center and stores its integer result at keep+8. The live keep registry record is `0x149b570`; no database Z lookup or .nhd correction is needed to explain the difference. `0x45777a` reads the tile height array rooted at `0xac9b28`, matching the retained passive snapshot.

Both client installs have identical game1127.dll, frontier region239/zone015 registry entries, frontier zone015 CSV/DAT archives, and ordinary wall NPKs. They differ in 3MainKeep.npk, but that is independent of this proven terrain-origin error. The screenshot's original server clear result should be replayed after regenerating both terrain geometry and grounding from DAT. This investigation did not alter any client archive or running process.

Evidence: `benowyc-height-root-cause.json`, `native-keeps-36624.json`, `native-keep50-terrain-grid.json`, `client-zone15-archive-paths.json`. Hashes pin the extracted payloads. Use payload-specific container routing rather than swapping CSV/DAT precedence globally: fixture tables still belong to CSV.
