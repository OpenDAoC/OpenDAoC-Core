# Player/object evidence, 25 September 2026

Companion to [Players and objects](../../client-players-and-objects.md), extending
the [loading investigation](../client-loading-1127/README.md).

| File | Purpose |
| --- | --- |
| `binary.json` | Exact PE identity, selected entity/appearance/interaction strings and candidate operand matches |
| `objects-disassembly.txt` | Figure creation, scene roots, picking/fixture names and objects.csv consumer |
| `figure-lifecycle-disassembly.txt` | Figure replacement/removal and caller storing the visual handle |
| `sources.json` | Working-tree source hashes, packet constants, inheritance chain, method-name locations, table examples and source archive/tool hashes |
| `inspect_sources.py` | Reproducible textual source inventory and extracted-table summary |
| `reproduce.ps1` | Runs the shared PE inspector and canonical tiny-mpk extraction, then regenerates reports |

No game code was executed. All DLL addresses are preferred VAs for image base
`0x400000`. The reproduction script rejects a different DLL hash because its
instruction slices are build-specific. Linear disassembly and raw pointer-byte
matches are not a full control-flow graph. Use the cited instructions/caller
context rather than treating every candidate string match as a valid xref.
Ranges are end-exclusive and may cover only part of a larger function.

## Reproduce

Requirements: Python with `pefile` and `capstone`; the canonical tiny-mpk build
at `D:\Projects\blackthorn\zoneeditor\tinympk\bin\Release\net8.0\mpk.dll`;
the installed client; the local server source. Confirm the tool build is current
with its canonical project before using it. The .NET 8 tool is run with
`--roll-forward Major` on this machine's .NET 10 runtime.

From the repository root:

```powershell
.\docs\research\client-objects-1127\reproduce.ps1 `
    -Python 'C:\Users\joshl\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe' `
    -ClientRoot 'C:\games\btnew' `
    -Scratch '.\_tmp\client-objects-1127'
```

Reports in this directory are regenerated; extracted game tables remain in
scratch and are not included with the documentation. Archive extraction uses
only canonical tiny-mpk, whose load validates directory/entry CRCs and sizes.
The source archive and client are never modified. Hashing records source
provenance without parsing an archive through another library.

The source inventory follows `PacketLib1127` base classes and records the
nearest public declaration for each selected **method name**. This is not a
C# overload resolver; read the actual signature/body for a particular call.
Likewise, enum values and serializer layouts are source evidence, not a capture
of encrypted/framed traffic or a recovered client dispatch table.

The server's working tree already contained unrelated changes. The manifest
hashes actual inspected files, rather than claiming every file equals HEAD.
No account/player database or private character configuration was read.

## Findings that the new binary slices establish

- `0x470718`: template resolution, bounded free-slot search, wrapper creation,
  `Figure%04d` naming and attached visual construction.
- `0x416ed0/0x416ef4`, `0x416eff`: caller receives a figure result and stores
  its low word at `+0x1764` in the resolved record.
- `0x470921`: an existing-slot path builds replacement visual content.
- `0x470c93`: scene/reference cleanup and clearing of figure/associated slots.
- `0x57a713`: named scene branches for figures, items and global effects.
- `0x466e3b` and `0x4829f3`: named categories/subtrees used for picking and
  fixture processing.
- `0x492ad4`: `gamedata.mpk:objects.csv` selection and failure diagnostic.

Names for these functions are analytical descriptions. Mapping them to every
packet handler, recovering all associated fields, and measuring client runtime
behavior remain separate work. The figure allocator's 1..1499 scan must not
be promoted to a server/player population limit.

## Validation scope

The reproduction commands were run successfully. The recorded DLL hash and
source snapshot were checked, local documentation links and Markdown fences
were checked, and selected packet layouts were reviewed against their effective
serializer bodies and byte-writer implementations. Archive access was read-only.
No server build or runtime client test was performed for this documentation-only
change.
