# Populated-zone LoS assets, 2026-11-01

Source: read-only production Mob placements joined to database Zones by region and half-open XY bounds (zone coordinates multiplied by8192). All mobs/NPCs included; no level, realm, or hostility filter.

Attempted 148 populated zones; generated 91 complete exports. Runtime directory contains 92 zones including previously installed Avalon City, which has no production Mob rows.

Complete exports passed the actual mesh and grounding loaders. The combined directory passed the actual server provider load (see load-validation.json). Existing collision meshes and grounding grids remain byte-identical. Barrows manifest differs only by an explicit null Grounding field.

This is asset generation and loader validation, not client parity or navigable-position validation. The subsequent [dynamic keep implementation](../dynamic-keeps/README.md) adds component/state geometry for keep zones with these static assets. Housing, proxies, absent client zones, missing model payloads and unsupported tree payloads remain incomplete; no incomplete candidate was installed.

Artifacts: Debug/collision in Kiki server-los-3d. Original exports and individual diagnostics: C:/Users/joshl/AppData/Local/Temp/blackthorn-los-populated-20261101 and blackthorn-los-populated-retry-20261101. Previous runtime assets are backed up at C:/Users/joshl/AppData/Local/Temp/blackthorn-los-before-populated-20261101. coverage.json pins runtime hashes and export provenance.

| Zone | Name | Mobs | Static export | First failure |
|---:|---|---:|---|---|
| 0 | Camelot Hills | 1979 | Complete |  |
| 1 | Salisbury Plains | 1322 | Complete |  |
| 2 | Black Mtns. South | 1385 | Complete |  |
| 3 | Black Mtns. North | 832 | Complete |  |
| 4 | Dartmoor | 850 | Complete |  |
| 6 | Cornwall | 1464 | Complete |  |
| 7 | Llyn Barfog | 1444 | Complete |  |
| 8 | Campacorentin Forest | 2189 | Complete |  |
| 9 | Avalon Marsh | 2092 | Complete |  |
| 10 | Lyonesse | 1464 | Complete |  |
| 11 | Forest Sauvage | 1213 | Complete |  |
| 12 | Snowdonia | 1585 | Complete |  |
| 13 | Caerwent | 203 | Unsupported | Housing region 2 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 14 | Pennine Mountains | 1073 | Complete |  |
| 15 | Hadrian's Wall | 785 | Complete |  |
| 16 | Old Sarum | 43 | Unsupported | Housing region 2 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 17 | Rilan | 39 | Unsupported | Housing region 2 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 18 | Dalton | 42 | Unsupported | Housing region 2 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 19 | Stonehenge Barrows | 466 | Complete |  |
| 20 | Brisworthy | 37 | Unsupported | Housing region 2 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 21 | Tomb of Mithra | 271 | Complete |  |
| 22 | Keltoi Fogou | 208 | Complete |  |
| 23 | Catacombs of Cardova | 235 | Complete |  |
| 24 | Tepok's Mine | 225 | Complete |  |
| 26 | City of Camelot | 253 | Unsupported | Missing city NIF: zones\zone026\nifs\cam32_p00.npk |
| 47 | City of Aerus | 14 | Unsupported | Proxy zones require separate registration/geometry identity handling. |
| 52 | Avalon Isle | 8 | Complete |  |
| 54 | Caldey | 4 | Complete |  |
| 56 | Aldland | 4 | Complete |  |
| 58 | Midgard's Underground Forest | 95 | Complete |  |
| 64 | Aylesbury | 48 | Unsupported | Housing region 2 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 69 | Albion's Darkspire | 1 | Complete |  |
| 80 | Temple of Twilight | 1 | Complete |  |
| 81 | Stygian Delta | 40 | Complete |  |
| 84 | Typhon's Reach | 1 | Complete |  |
| 87 | Arbor Glen | 1 | Unsupported | Fixture 241: Check value is not zero! Invalid file? |
| 90 | City of Aerus | 14 | Complete |  |
| 98 | Hibernia's Darkspire | 1 | Complete |  |
| 100 | Vale of Mularn | 1699 | Complete |  |
| 101 | East Svealand | 1458 | Complete |  |
| 102 | West Svealand | 1202 | Complete |  |
| 103 | Gotar | 1697 | Unsupported | tiny-mpk rejected C:\games\btnew\frontiers\zones\zone103\csv103.mpk: error: Archive is empty (0 bytes): C:\games\btnew\frontiers\zones\zone103\csv103.mpk    |
| 104 | Muspelheim | 1346 | Complete |  |
| 105 | Myrkwood Forest | 2011 | Complete |  |
| 106 | Skona Ravine | 1268 | Complete |  |
| 107 | Vanern Swamp | 904 | Complete |  |
| 108 | Raumarik | 1052 | Complete |  |
| 110 | The Depths of Camelot City | 2 | Unsupported | The given key 'zone110' was not present in the dictionary. |
| 111 | Uppland | 2126 | Complete |  |
| 112 | Yggdra Forest | 1849 | Complete |  |
| 113 | Jamtland Mountains | 1347 | Complete |  |
| 114 | Erikstaad | 169 | Unsupported | Housing region 102 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 115 | Odin's Gate | 1081 | Complete |  |
| 116 | Malmohus | 1097 | Complete |  |
| 117 | Arothi | 43 | Unsupported | Housing region 102 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 118 | Carlingford | 34 | Unsupported | Housing region 102 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 119 | Wyndham | 40 | Unsupported | Housing region 102 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 120 | Jordheim | 216 | Unsupported | Missing city NIF: zones\zone120\nifs\jord02_p00.npk |
| 121 | Frisia | 34 | Unsupported | Housing region 102 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 122 | Kaupang | 36 | Unsupported | Housing region 102 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 125 | Spindelhalla | 460 | Complete |  |
| 126 | Vendo Caverns | 175 | Complete |  |
| 127 | Varulvhamn | 511 | Complete |  |
| 128 | Cursed Tomb | 213 | Complete |  |
| 129 | Nisse's Lair | 369 | Complete |  |
| 138 | Stygian Delta | 36 | Unsupported | Proxy zones require separate registration/geometry identity handling. |
| 147 | City of Aerus | 14 | Unsupported | Proxy zones require separate registration/geometry identity handling. |
| 150 | Trollheim | 1280 | Complete |  |
| 151 | Aegir's Landing | 4 | Complete |  |
| 152 | Gripklosa Mountains | 4 | Complete |  |
| 153 | Delling Crater | 4 | Complete |  |
| 156 | Iarnwood | 4 | Complete |  |
| 160 | Tuscaran Glacier | 4 | Complete |  |
| 161 | Iarnvidiur's Lair | 513 | Complete |  |
| 165 | Cathal Valley | 2 | Unsupported | Fixture 353: Fixture 353: missing NIF HBirchsingleCL5.nif. |
| 173 | Cruachan Gorge | 1 | Unsupported | Fixture 258: Fixture 258: missing NIF elm1cl5.nif. |
| 180 | Fomor | 350 | Complete |  |
| 181 | Domnann | 2 | Complete |  |
| 182 | Caillte Garran | 4 | Complete |  |
| 183 | Vale of Balor | 4 | Complete |  |
| 185 | World's End | 4 | Complete |  |
| 190 | Tur Suil | 273 | Complete |  |
| 191 | Galladoria | 5 | Complete |  |
| 200 | Lough Derg | 2517 | Complete |  |
| 201 | Silvermine Mts. | 1759 | Complete |  |
| 202 | Shannon Estuary | 1686 | Complete |  |
| 203 | Cliffs of Moher | 1199 | Complete |  |
| 204 | Lough Gur | 1802 | Complete |  |
| 205 | Bog of Cullen | 1666 | Complete |  |
| 206 | Valley of Bri Leith | 1197 | Complete |  |
| 207 | Connacht | 2117 | Complete |  |
| 208 | Cursed Forest | 1109 | Complete |  |
| 209 | Tir na Nog | 310 | Unsupported | Missing city NIF: zones\zone209\nifs\tir37_p00.npk |
| 210 | Mount Collory | 1735 | Complete |  |
| 211 | Cruachan Gorge | 1830 | Complete |  |
| 212 | Breifine | 1164 | Complete |  |
| 213 | Meath | 145 | Unsupported | Housing region 202 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 214 | Emain Macha | 1055 | Complete |  |
| 215 | Dunshire | 44 | Unsupported | Housing region 202 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 216 | Sheeroe Hills | 1433 | Complete |  |
| 217 | Torrylin | 40 | Unsupported | Housing region 202 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 218 | Kilcullen | 37 | Unsupported | Housing region 202 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 219 | Saeranthal | 27 | Unsupported | Housing region 202 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 220 | Coruscating Mine | 410 | Complete |  |
| 221 | Muire Tomb | 328 | Complete |  |
| 222 | Spraggon Den | 346 | Complete |  |
| 223 | Koalinth Caverns | 320 | Complete |  |
| 224 | Treibh Caillte | 347 | Complete |  |
| 225 | Aberillan | 44 | Unsupported | Housing region 202 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 229 | Burial Grounds | 4 | Complete |  |
| 235 | The Lions Den | 92 | Unsupported | Fixture 1: Fixture 1: missing NIF HiberniaTall_WhitePine3CL10.nif. |
| 238 | Thidranki | 119 | Unsupported | Fixture 81: Fixture 81: missing NIF elm2cl5.nif. |
| 240 | Wilton | 1202 | Unsupported | Fixture 5: Fixture 5: missing NIF elm2cl5.nif. |
| 241 | Molvik | 81 | Unsupported | Fixture 25: Fixture 25: missing NIF elm1cl5.nif. |
| 243 | Kobold Undercity | 34 | Complete |  |
| 244 | Passage of Conflict | 464 | Unsupported | Missing zone payload dungeon.chunk. |
| 246 | Dodens Gruva | 792 | Unsupported | The given key 'zone246' was not present in the dictionary. |
| 248 | Summoner's Hall | 553 | Unsupported | The given key 'zone248' was not present in the dictionary. |
| 249 | Darkness Falls | 2565 | Unsupported | The given key 'zone249' was not present in the dictionary. |
| 250 | Caledon | 349 | Unsupported | The given key 'zone250' was not present in the dictionary. |
| 251 | Murdaigean | 6 | Unsupported | The given key 'zone251' was not present in the dictionary. |
| 252 | Thidranki | 340 | Unsupported | The given key 'zone252' was not present in the dictionary. |
| 254 | Leirvik | 104 | Unsupported | Fixture 10: Fixture 10: missing NIF NPineACL5.nif. |
| 260 | Chiltern | 37 | Unsupported | Housing region 2 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 261 | Sherborne | 32 | Unsupported | Housing region 2 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 262 | Stoneleigh | 35 | Unsupported | Housing region 2 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 266 | Holmestrand | 31 | Unsupported | Housing region 102 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 267 | Nittedal | 32 | Unsupported | Housing region 102 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 268 | Stavgaard | 33 | Unsupported | Housing region 102 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 269 | Blackthorn Hollow | 1 | Unsupported | The given key 'zone269' was not present in the dictionary. |
| 272 | Tullamore | 36 | Unsupported | Housing region 202 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 273 | Moycullen | 34 | Unsupported | Housing region 202 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 274 | Broughshane | 38 | Unsupported | Housing region 202 requires runtime house geometry; static client assets cannot provide complete LoS coverage. |
| 275 | Jordheim Underworld | 2 | Unsupported | The given key 'zone275' was not present in the dictionary. |
| 276 | Marfach Caverns | 465 | Complete |  |
| 277 | Hall of the Corrupt | 610 | Complete |  |
| 299 | Old Thidranki | 916 | Complete |  |
| 330 | Albion Event | 20 | Unsupported | Fixture 1: Fixture 1: missing NIF Elm2CL5.nif. |
| 334 | Midgard Event | 34 | Unsupported | Fixture 1: Fixture 1: missing NIF MidgardTall_WhitePineCL10.nif. |
| 335 | Hibernia Event | 20 | Unsupported | Fixture 1: Fixture 1: missing NIF Elm2CL5.nif. |
| 336 | Demonic Prison | 1 | Complete |  |
| 337 | Demonic Prison | 1 | Complete |  |
| 338 | Demonic Prison | 1 | Complete |  |
| 339 | Brimstone Caverns | 3 | Complete |  |
| 340 | Halls of Helgardh | 1 | Complete |  |
| 352 | Morfesa's Gaol | 82 | Complete |  |
| 490 | Blackthorn Caverns | 1 | Unsupported | The given key 'zone490' was not present in the dictionary. |
| 501 | Old Thidranki APK | 916 | Unsupported | The given key 'zone501' was not present in the dictionary. |
