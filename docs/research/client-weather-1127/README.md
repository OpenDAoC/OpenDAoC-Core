# Weather and lighting evidence — current 1.127 snapshot

See [the chapter](../../client-weather-and-lighting.md) for interpretation.
Binary SHA-256: `3dd78dbb8be06b0bcbcd55f96bce4c28d3d852b618de2d5310d4c43587d79833`.
Addresses are preferred x86 VAs at base `0x400000`.

| File | Scope |
|---|---|
| `binary.json` | PE fingerprint, imports and candidate weather/lighting string references |
| `network.txt` | Time/weather cases, handlers, conversion and clock-update excerpt |
| `front.txt` | Weather wrappers, front state, motion and both strength curves |
| `sky.txt` | Environment application, profile transition, fog-color getter, profile selection/reload |
| `lighting.txt` | Slot update, profile color parsing, light-table setting and interpolation |
| `particles.txt` | Rain/snow setup, geometry updates and density/visibility changes |
| `local-lights.txt` | Zone local-light CSV/archive loader |
| `data.json` | Decoded float constants, opcode mapping, all 25 DAT key/value inventories, source hashes/HEAD |
| `archive.json` | Source archive and canonical tiny-mpk tool fingerprints |

The traces are linear instruction slices, not recovered original source.
Packet cases and the clock slice are deliberate internal excerpts; function
ranges may include multiple neighboring helpers and unreachable alignment.
String references are candidates until an instruction trace confirms them.
DAT parsing is an inventory, not a replacement implementation of the client INI
parser: comments are stripped, keys normalized and duplicate keys use the last
value. Extracted file hashes preserve the identity of the original payloads.

Reproduce from the repository root, supplying Python with `pefile` and `capstone`:

```powershell
& docs/research/client-weather-1127/reproduce.ps1 -Python 'C:\path\to\python.exe'
```

The script checks the binary hash, uses only the canonical
`D:\Projects\blackthorn\zoneeditor\tinympk\bin\Release\net8.0\mpk.dll`
for archive access, and extracts `C:\games\btnew\zones\sky\sky.mpk` into a
fresh temporary directory. tiny-mpk's load checks directory/entry CRCs and
decompressed sizes. Python reads the extracted DATs only. No archive is saved,
and no proprietary binary or raw texture is copied into this bundle.

Validation performed: static disassembly, constant decoding, dispatcher-table
lookup, tiny-mpk extraction/CRC validation and parsing all 25 sky DATs.
Source fingerprints refer to the investigation checkout, not an assertion
about the deployed server. No runtime, visual, packet-injection or gameplay
validation was performed. No server build is required for these documentation
and research-script additions.
