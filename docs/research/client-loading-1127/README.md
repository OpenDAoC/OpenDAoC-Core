# Client loading evidence, 24 September 2026

Companion to [the architecture guide](../../client-loading-architecture.md).

| File | Contents |
| --- | --- |
| `binary.json` | Exact PE hash, sections, imports, selected strings and candidate operand-byte matches |
| `assets.json` | Eight archive inventories, archive/extracted-entry hashes, small format examples, sampled NIF headers and loose UI/default-file hashes |
| `loading-disassembly.txt` | Startup, zone selection, figure and dungeon loading, panel profile selection |
| `support-disassembly.txt` | Resource paths, figure load branches, dungeon template construction, bridge entry stub |
| `parsers-disassembly.txt` | Configuration/XML parsing, NIF wrapper, height computation and dungeon text parsers |

The text reports are **linear instruction slices**, not a recovered source tree
or a complete call graph. Endpoints are exclusive. Some slices begin inside a
larger function at an inspected instruction boundary. Unreachable branches and
data embedded in code need independent analysis. String operand-byte matches
in the JSON are candidates, not automatically valid cross-references. The
guide's conclusions use the relevant decoded instructions and caller context.
ASCII annotations exclude `.text` to avoid labeling accidental printable machine
code as strings. The `.btui` stub's embedded path/export strings are retained.

All addresses are preferred VAs for image base `0x400000`. These reports identify
the input hash rather than claiming addresses are portable across client builds.
The embedded engine version is not the format version of every installed NIF.

## Reproduce

Requirements: Python with `pefile` and `capstone`; canonical tiny-mpk at
`D:\Projects\blackthorn\zoneeditor\tinympk\bin\Release\net8.0\mpk.dll`; a .NET
runtime; this installed client. Verify the canonical tiny-mpk source/project
and built assembly are present and current before running.

From the repository root:

```powershell
$pythonForInspection = 'C:\Users\joshl\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe'
.\docs\research\client-loading-1127\reproduce.ps1 `
    -Python $pythonForInspection `
    -ClientRoot 'C:\games\btnew' `
    -Scratch '.\_tmp\client-loading-1127'
```

The script regenerates the reports in this folder and extracts sampled payloads
into scratch; use an empty dedicated scratch directory for a different client
snapshot. It never executes the game or writes to source client files. Extraction
of every archive goes through canonical tiny-mpk. This machine has .NET 10 but
not .NET 8, so the invocation uses `dotnet --roll-forward Major` to run the
existing net8.0 tool. No substitute archive reader is used.

`zones.dat` in this installation has a UTF-8 BOM and some bare editorial
headings. The asset-summary script selects section/key lines for Python's
configuration parser. That convenience is **not** a reproduction of the client's
complete INI parsing behavior. Raw payload hashes are recorded before parsing.

Example targeted disassembly:

```powershell
& $pythonForInspection .\docs\research\client-loading-1127\inspect_client.py `
    disasm --out .\_tmp\client-loading-1127\figure-load.txt `
    --ranges 4748a5:474a2e
```

## Validation performed

- Read/list/extract succeeded for registry, outdoor DAT/CSV, dungeon DAT,
  dungeon module NPK, figure-part MPK, skeleton MPK and gamedata MPK through
  canonical tiny-mpk. Its load operation checks directory/entry CRCs and sizes.
- The existing extracted-dungeon validator was run against freshly extracted
  zone 125: 24 chunks, 194 placements and 406 portal connections; no errors
  or warnings. This checks text references and reciprocal links, not physical
  aperture alignment or in-game movement.
- Sample UI XML files were parsed for well-formedness; documentation's local
  file links were checked; the final client hash was checked against the report.
- No runtime client validation, database query, server build, archive rewrite,
  or new playable zone was part of this documentation task.

The copyrighted DLL, extracted NIFs, textures and full game payloads are not
included. No user.dat or private character INI contents are included. The
profile discussion derives from code and shipped defaults.
