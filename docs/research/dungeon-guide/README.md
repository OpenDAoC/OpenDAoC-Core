# Dungeon investigation evidence

Companion to [the Blender dungeon guide](../../dungeon-creation-blender-guide.md).
The JSON and disassembly files record the 12 September 2026 inspection of the
identified local client. Database snapshots contain only world configuration
and entrance NPC records. They are observations, not migrations or reserved IDs.
The manifest retains the original inspection workspace paths and validation
measurements; packaging this research in Git does not repeat runtime validation.

The client DLL, archives, textures, and extracted NIF payloads are not included.
References to other local repositories in the guide require those repositories.

## Reproduce the inspection

Requirements: Python with `pefile`, `capstone`, and `numpy`; the locally installed
Blender 3.5 Niftools/PyFFI dependencies; .NET and canonical tiny-mpk. Scripts retain
the inspected machine's client/tool paths; review those constants on another machine.
Run commands from this directory. Do not substitute another archive reader.

```powershell
$TinyMpkDll = 'D:\Projects\blackthorn\zoneeditor\tinympk\bin\Release\net8.0\mpk.dll'
dotnet $TinyMpkDll extract 'C:\games\btnew\zones\zone125\dat125.mpk' -o evidence/zone125
dotnet $TinyMpkDll extract 'C:\games\btnew\zones\zone127\dat127.mpk' -o evidence/zone127
dotnet $TinyMpkDll extract 'C:\games\btnew\zones\zone019\dat019.mpk' -o evidence/zone019
dotnet $TinyMpkDll extract 'C:\games\btnew\zones\zone249\dat249.mpk' -o evidence/zone249
python analyze_binary.py
python disassemble.py
python inspect_assets.py
python audit_portals.py
python validate_dungeon.py evidence/zone125
```

`inspect_assets.py` extracts the referenced Spindelhalla model archives through
tiny-mpk into `evidence/models`, then reads the NIF payloads with PyFFI. It overwrites
its derived reports. `audit_portals.py` requires those extracted models and compares
rotation conventions; it does not certify client loading or collision.

`validate_dungeon.py` reads only extracted text files. It validates indices,
transforms, portal record counts, and reciprocal links. It cannot establish
NIF compatibility, physical aperture alignment, navigation, or server readiness.
The four donor datasets passed this validator during the original investigation.

Binary string pointer matches are candidate references. Use the cited aligned
function disassembly and caller arguments for the guide's specific conclusions;
do not interpret every linear-disassembly fragment as a reachable function.

Production snapshots were obtained through the Blackthorn read-only database
skill. Credentials and connection configuration are not part of this evidence.
