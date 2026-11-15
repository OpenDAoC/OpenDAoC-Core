# Generating server LoS zone files

Server line of sight only covers zones that have a collision manifest in the
server's collision directory. In any other zone, or with the `server_los_enabled`
server property set to false, line of sight falls back to the client's answers.
GM characters are told when they enter a zone without collision files.

This guide covers producing those files from an installed client and
installing them. Background on the collision policy, output format and
limitations is in [EXPORTER.md](EXPORTER.md).

## What the server loads

The server reads `collision` beside the server executable, or the directory in
the `BLACKTHORN_LOS_DIRECTORY` environment variable. All files sit flat in
that one directory:

| File | Produced by | Needed for |
|---|---|---|
| `zoneNNN.json` | zone export | Required per zone. Only `Complete: true` manifests load. |
| `zoneNNN*.obj`, `door-*.obj` | zone export | Static mesh and door meshes named in the manifest. |
| `grounding-NNN.json` | zone export (outdoor zones) | NPC eye positions on terrain/water. |
| `keep-catalog.json`, `keep-piece-*.obj` | `--keeps` export | Keeps, keep doors and keep damage states. Once per client version. |
| `model-heights.json` | `export_model_heights.py` | NPC eye heights. Optional; NPCs fall back to 64 units. |

A malformed manifest fails server startup. A missing directory only logs a
warning and leaves every zone on client LoS.

## Prerequisites

- .NET 10 SDK, and the .NET 8 runtime for tiny-mpk.
- An installed 1.127 client, for example `C:\games\btnew`.
- The canonical tiny-mpk CLI built in Release:
  `D:\Projects\blackthorn\zoneeditor\tinympk\bin\Release\net8.0\mpk.dll`.
- Python 3 for the batch and validation scripts.

Build the exporter once:

```powershell
dotnet build tools/server-los/Blackthorn.ServerLos.Export.csproj -c Release
```

Optional self-checks:

```powershell
$export = "tools/server-los/bin/Release/net10.0/Blackthorn.ServerLos.Export.dll"
dotnet $export --routing-self-test
dotnet $export --keep-self-test
dotnet $export --patch-self-test
```

## Export one zone

```powershell
dotnet tools/server-los/bin/Release/net10.0/Blackthorn.ServerLos.Export.dll `
  C:\games\btnew 234 C:\Temp\los\zone234 `
  D:\Projects\blackthorn\zoneeditor\tinympk\bin\Release\net8.0\mpk.dll
```

Arguments: client directory, zone ID, a new output directory, the tiny-mpk
DLL. The output directory must not already contain an export.

Exit codes:

- `0`: complete. `zone234.json` exists with `Complete: true`.
- `2`: incomplete. No loadable manifest is written; meshes keep a
  `.candidate.obj` suffix. Read `errors` in `export-diagnostics.json`.
- `1`: bad arguments or an unexpected failure. See the console output.

Zone IDs are the server's `Zones.ZoneID`. Before installing, check that the
zone's region and offsets in the server DB match the client zone you
exported. There is no automatic skin or instance translation.

## Export many zones

`export_populated_zones.py` runs the exporter four zones at a time from a JSON
inventory, and records results without stopping on failures. The script
hardcodes `C:\games\btnew` and the tiny-mpk path above; edit them if yours
differ.

The inventory is a JSON array with at least `ZoneID`, `Name` and `MobCount`
for each zone. The 2026-11-01 run used every zone containing Mob rows, from
this MySQL/MariaDB query:

```sql
SELECT z.ZoneID, z.RegionID, z.Name, z.OffsetX, z.OffsetY, z.Width, z.Height,
       COUNT(*) AS MobCount
FROM Zones z
JOIN Mob m ON m.Region = z.RegionID
 AND m.X >= z.OffsetX * 8192 AND m.X < (z.OffsetX + z.Width) * 8192
 AND m.Y >= z.OffsetY * 8192 AND m.Y < (z.OffsetY + z.Height) * 8192
GROUP BY z.ZoneID, z.RegionID, z.Name, z.OffsetX, z.OffsetY, z.Width, z.Height
ORDER BY z.ZoneID;
```

Save the rows as a JSON array (for example
`docs/research/server-los-1127/populated-zones-20261101/inventory.json`), then:

```powershell
python tools/server-los/export_populated_zones.py inventory.json C:\Temp\los-batch
```

Each zone gets `zoneNNN/` and `zoneNNN.log`; `results.json` summarises
completion, triangle counts and first errors. To retry failures, put them in
a smaller inventory and run again into a new directory.

## Assemble and install

`assemble_populated_assets.py` copies only complete exports, plus the files
their manifests reference, on top of an existing collision directory:

```powershell
python tools/server-los/assemble_populated_assets.py `
  <current-collision-dir> C:\Temp\los-runtime\collision C:\Temp\los-batch [C:\Temp\los-retry ...]
```

The destination must be new. Later batch directories override earlier ones
for the same zone. `coverage.json` beside the destination records the result
and file hashes.

For a single zone, copy `zoneNNN.json` and every file it names (`StaticMesh`,
`Grounding`, each door's `ClosedMesh`/`OpenMesh`) into the collision directory
by hand.

Restart the server, or call `ServerLineOfSight.LoadDirectory(path)` from an
admin path; it validates everything before swapping. The startup log reports
`Server LoS loaded collision geometry for N zones`.

## Keeps and model heights

Keep collision is one export for all keeps:

```powershell
dotnet tools/server-los/bin/Release/net10.0/Blackthorn.ServerLos.Export.dll `
  C:\games\btnew --keeps C:\Temp\los-keeps `
  D:\Projects\blackthorn\zoneeditor\tinympk\bin\Release\net8.0\mpk.dll
python tools/server-los/validate_keep_catalog.py C:\Temp\los-keeps --report C:\Temp\los-keeps\validation.json
```

Copy `keep-catalog.json` and all `keep-piece-*.obj` into the collision
directory. A keep still needs its zone's export: the portal keeps in zones
234, 235, 236, 237, 241 and 254 stay uncovered until those zones export.

For model heights, see [MODEL_HEIGHTS.md](MODEL_HEIGHTS.md). Install the
output as `model-heights.json`.

## Checking a zone in game

1. On a GM, enter the zone. No `[Server LoS] ... has no collision assets`
   message means the manifest loaded.
2. Target something behind a wall and run `/serverlos`, and `/serverlos ground`
   for a ground target. Both report the result and the time in microseconds.
3. For client comparisons, see [PARITY_SAMPLING.md](PARITY_SAMPLING.md) and
   [KEEP_PARITY.md](KEEP_PARITY.md).

## Zones that cannot be exported yet

These fail the export by design, so they stay on client LoS:

- Housing regions (for example zones 13, 16–18, 20, 64): player houses are not
  in the client's static assets.
- Proxy zones (for example 47) and nonstandard outdoor zone sizes.
- Missing or empty client archives (for example zone 103's `csv103.mpk`,
  zone 26's `cam32_p00.npk`).
- Fixtures the NIF reader rejects (for example zone 87).

The full per-zone list is in
[populated-zones-20261101](../../docs/research/server-los-1127/populated-zones-20261101/README.md).
Generated meshes are deployment artifacts and are not committed.
