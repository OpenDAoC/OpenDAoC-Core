# Runtime legacy icons (client 1.127)

Settings > Icons > "Classic spell and style icons" (`uiOptions.legacyIconsEnabled`,
off by default) draws spell and style icons the way Shrouded Isles clients did:
each icon one picture with its border painted in. It is a launcher runtime
patch in `btui_stats_panel.dll`, started by the export `BtuiStartLegacyIcons`
through the same startup patch as the Stats panel and character select
(`docs/runtime-stats-panel-scale.md`). No game file is changed; its pictures are client files of their own (`icons/legacy/`, from btclient). It applies the
next time the game starts.

## Old and new icons

- **Shrouded Isles.** An icon id was a cell in one of 22 sheets of 10 x 10
  pictures (32 x 32): `SPL1_B.bmp`, `ITM1_B.bmp`, `WPNS1_B.bmp`, `SPL2_B.bmp`,
  `SKILL1_B.bmp`, `ITM2_B.bmp`, `COMBAT1_B.bmp`, ... in that order (id / 100
  picks the sheet). Spells and styles name their icon in `spells.csv` and
  `styles.csv`.
- **1.127.** `icons.csv` row N (up to 0x1837) names a picture in one of 19
  sheets (`SPL_0.bmp` .. `SPL_1800.bmp`, ids 0..1899), a border from
  `BRDR_0.bmp` and up to 8 small marks; IconCompose (`0x5125e3`) puts them
  together whenever an icon is shown. The 19 sheets are a fixed array, so
  sheets cannot be added to it. The server sends a spell's spells.csv id; the
  client turns it into an icons.csv row through spells.csv's Icon column
  (spell table `0x115a430`, 0x8c bytes per id, row at +0x40; styles
  `0x1405db0`, 0x68 bytes). Styles are sent as icons.csv rows directly.

Mythic kept the old numbers when it redrew the icons: the icons.csv row of an
old spell is usually the number of its SI icon. Not always, and newer spells
reuse rows.

## What the patch does

1. **Data.** `resources/legacy_icons/make_legacy_icons.py --si <SI client> --si164 <1.64 client>
--client <1.127 client> --classic <cata+ client> --btclient <btclient checkout>` writes the SI icon
   of every spell and style (`src/legacy_icons_data.generated.h`) and packs
   only the SI pictures the patch can draw into `icons/legacy/SI1.bmp`.. in
   the btclient checkout. The sheets are client files: btclient ships them to
   every game folder, and the header keeps each sheet's FNV-1a hash so the
   DLL uses only the sheets it was built for (commit both repos together).
   To know which pictures, it runs the
   matching below on the client's spells.csv, styles.csv and icons.csv and
   adds every picture SI's own tables name. That comes to ~1480 of SI's 2200
   cells, in 8-bit sheets per SI palette (SI's 22 sheets use 8 palettes and
   the pictures ~1400 colours, so they cannot share one). `kLegacyCells`
   maps an icon id to its packed cell; a picture left out counts as empty.
   Run it again after changing the custom icons or when the client's spell
   tables change (a new spell matching a picture left out keeps its modern
   icon until then).
2. **Rows.** After icons.csv is read (the last startup table, `0x493a92`,
   hooked), every icons.csv row used by a spell or style that SI had gets the
   SI icon most of them had. A spell or style whose SI icon differs from its
   row's is moved to a spare (all-zero) icons.csv row of its own, a copy of its
   row, so only the picture changes. Later clients reused some SI ids for other
   spells (SI's "Warmth from Below", a heat buff, is "Minor Earth Invigoration",
   an endurance buff, now), so an SI icon only counts when the names agree: the
   same name, or a word in common (rank words like "Minor" aside; one word may
   start the other, "Wispfire 2" / "Wisp Glow"), which keeps real renames
   ("Healing Spirit 4" -> "Soothing Spirit"). On the 1.127 Blackthorn data:
   ~3750 spells and styles, ~1650 rows, ~250 moved to ~220 spare rows.
   For rows without an SI match, the client looks for rows drawing the same
   modern picture and borrows their SI icon. Missing tiers step along SI's
   numbering within the same sheet, skipping empty cells. Unclaimed rows below
   2200 retain their own number when that SI cell exists.
   The Healer's single-target Major and Greater heals use the large and small
   square glyphs respectively, with the frame for each rank.
   Explicit entries in `resources/legacy_icons/custom_icons.json` take priority.
   The generator resolves each client spell ID through spells.csv and icons.csv,
   then copies the base picture from the later client's classic icon sheet.
   An optional `frame` selects an SI rank border. Cure Nearsight, Cure Disease II
   and Shaman Earth Invigoration use this to distinguish ranks. Cure Disease II
   uses client spell 3125. Rank I uses its equivalent modern icon so the classic
   setting can distinguish the ranks. The five single-target Shaman diseases
   use the original red spiral at SI cells 940 through 944.
   Apply the database migration in GameServer/database/fix_classic_cure_disease_rank_icons.sql when deploying the rank split.
   Warden targeted AF uses the Cleric shield. Classic self haste uses the
   Warden haste glyph. Apply GameServer/database/fix_classic_self_buff_icons.sql
   to distinguish shared spell rows for Hibernian self AF and self haste effects.
   The migration changes the icon ID in both display modes and preserves ClientEffect.
   Custom entries can select a complete painted 1.64 cell (si164Picture), an SI cell (siPicture), tint neutral shading
   (backing), or include an offensive proc marker (offensiveProc).
   The generator packs distinct picture and frame combinations into the BT sheets.
   Last, every mapped row's icon id is turned into its packed cell.
3. **Sheets.** The first time an SI icon is drawn, each sheet is read from
   `icons/legacy/` beside `game1127.dll` and checked against its hash. A
   missing or different sheet is skipped (logged: "missing ... update the
   client" or "not the sheets this launcher expects") and its icons stay
   modern. The rest are written as 24-bit BMPs to `%LOCALAPPDATA%\Blackthorn\legacy-icons\v2` (rewritten
   only when different) and loaded with the game's own image loader
   (`0x575684` + `0x5758c9`) into sheets of the patch's own (the packed SI
   ones, then Blackthorn's, already 24-bit; a last sheet may have fewer than
   10 rows).
4. **Drawing.** IconCompose is hooked: a row with an SI icon is drawn as that
   sheet cell (`0x5120c3`), border included; every other row (spells and
   styles newer than SI, items, abilities, realm abilities) is composed as
   before.

`btui-stats-panel.log` beside `game1127.dll` says how many rows were mapped and
sheets loaded ("Legacy icons: ...").

## Launch paths

- Windows: `statsPanelStartExports({ statsPanelScaleEnabled, legacyIconsEnabled })`
  (`node-src/services/stats-panel-scale.ts`) adds `_BtuiStartLegacyIcons@0`.
- Linux (Wine helper `btui_game_launcher.exe`): `BT_LAUNCHER_LEGACY_ICONS=1`.
