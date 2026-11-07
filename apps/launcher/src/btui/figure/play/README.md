# Vendored figure code from the browser client

Copied from daoc-blackthorn/play (`D:\Projects\blackthorn\browserclient`), commit de92c59, `src/features/`:
the WebAssembly engine (`engine/`), figure rig, avatar, Catacombs looks and animation (`game/`), and the NIF/KFA
readers (`zone-viewer/`). Only the files the paper doll's figure imports are here. Local changes:
- `zone-viewer/api.js` `API_BASE` points at the launcher's own endpoints (`node-src/services/figure-assets/router.ts`,
  whose server code is play's `src/server/zone-viewer/*` too);
- `game/gameprefs.js` reads user.dat's figure versions (Classic / Catacombs per race) through that API (`userdat`).

Fix figure bugs in play first and copy the files over again, so the two stay the same.
