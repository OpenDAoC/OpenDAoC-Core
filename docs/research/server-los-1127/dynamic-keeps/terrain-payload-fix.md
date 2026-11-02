# DAT terrain routing fix and complete installed-zone audit

The exporter now resolves `terrain.pcx`, `offset.pcx`, `water.pcx` and `sector.dat` exclusively from the selected addon's DAT archive. Scene tables retain CSV-first/DAT fallback routing. This prevents stale duplicate terrain inside CSV archives from changing server height, ground-snapped fixtures or keep placement. Ten routing checks pass; both regenerated zones pass the actual server collision-mesh and grounding parsers.

`tools/server-los/audit_terrain_payloads.py` uses canonical tiny-mpk to extract DAT payloads from the actual running client's install, independently decodes PCX through Pillow, and compares every height and water cell with installed server grounding. The complete 92-zone audit found 55 outdoor zones and 37 interiors: only 015 and 299 differ; the other 53 outdoor zones match all 65,536 terrain and water cells exactly. No extraction or decoding errors occurred. Interior assets are unaffected by terrain routing. Full per-zone results and input hashes are retained in `installed-terrain-audit-20261101.json`.

Replacement outputs (not installed by this agent):

- `C:/Temp/blackthorn-los-terrainfix-zone015`: 158,564 static triangles, 8 doors, complete; Benowyc center terrain is 4696, matching the live client.
- `C:/Temp/blackthorn-los-terrainfix-zone299`: 177,821 static triangles, 12 doors, complete.

The export source is `C:/games/btnew - Copy`. Unaffected assets were preserved. The parent task owns installation, reload and replay of the screenshot's ray. This report proves corrected asset selection and loader validity, not a claimed live result before replay.

Both replacements were subsequently installed and the live provider reloaded.
The reload exceeded the Kiki CLI's 120-second response timeout but completed;
a subsequent runtime snapshot proves component 2 now uses ground 4696 and the
online player's current ray to the piper fairy returns false. The separate
`los-benowyc-wall-regression` seed compiled and ran: screenshot ray false,
exterior control true. All 104 focused LoS tests pass, including a retained
collider-triangle regression for the screenshot coordinates. See
`benowyc-wall-fix-live.json`. No online character was moved or client restarted.
