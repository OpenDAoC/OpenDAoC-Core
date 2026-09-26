# UI loading evidence

Static read-only investigation, 26 September 2026. Narrative:
[How the native client UI loads](../../client-ui-loading.md).

Input: `C:\games\btnew\game1127.dll`, 5,910,528 bytes, SHA-256
`3dd78dbb8be06b0bcbcd55f96bce4c28d3d852b618de2d5310d4c43587d79833`.
This is a different build from the older loading/object/networking evidence.
The UI routines documented here were decoded again against this input.

| File | Evidence |
|---|---|
| `binary.json` | Fingerprint, imports and selected string operand candidates |
| `bootstrap.txt` | Pregame caller, in-game constructor/skin choice, window lookup and bootstrap |
| `parser.txt` | Complete root dispatch/include loader, font and texture parsers, libxml2 thunks |
| `windows.txt` | Window template parser and registration helper |
| `children.txt` | Complete child-construction switch code and live-window constructor |
| `lifecycle.txt` | UI-then-panel initialization, panel reapplication, adapter lookup helpers, INI selection |
| `texture.txt` | Engine texture wrapper and reference ownership |
| `assets.json` | Loose XML hashes, includes, definition names/types/files, control types, adapter/event names, binary tag pointers and candidate call sites |

Reproduce with `reproduce.ps1 -Python <python-executable>`, optionally specifying
`-ClientRoot`. Requires `pefile` and `capstone`. The script checks the binary hash
before and after inspection and invokes the shared read-only PE inspector.
`inspect_ui.py` reads only loose `ui/**/*.xml`, `pregame/**/*.xml` and the PE.
It never opens MPK archives or reads private character configuration.

The inventory found 172 well-formed XML files and 163 `WindowTemplate`
definitions across all inspected contexts/skins, including alternatives. Those
are inventory counts, not simultaneously loaded/visible window counts. The
76 main includes all exist under Atlantis; 18 are absent under Isles; all 18
pregame includes exist. These are file checks, not a simulated native load.

All published slices start on checked boundaries. Some intentionally stop inside
a larger function, notably startup and panel loading. Raw relative-call scans
are candidate evidence, not proof that indirect calls cannot exist. Tag pointers
must be joined to decoded comparison branches to establish parser associations.
The text and JSON are reproducible evidence, not source code or debug symbols.

Validation: successful hash-gated reproduction, well-formed XML inventory,
document links, JSON/Python syntax and disassembly boundaries. No runtime UI
test, archive inspection, server build or gameplay action was performed.
