# Dark Age of Camelot 1.65 class epic quests

Research date: 2026-08-30

## Executive conclusion

Dark Age of Camelot version 1.65 (8 October 2003) still used the **old guild/class-track epic system**. It did not have one realm-wide line at levels 35+. Players entered a realm institution at level 7, followed one of 11 institutional story tracks through levels 11, 15, 20, 25, 30, 40, and then a four-part endgame sequence, and received a class-specific six-piece armor/robe suit at 50. The endgame continuation had been added in version 1.49 and its distinctive armor art in 1.50. Version 1.65 itself contains no class-epic redesign. [Official DAoC patch index](https://www.darkageofcamelot.com/patch-notes/), [preserved 1.49 notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.49), [preserved 1.50 notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.50), [preserved 1.65 notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.65).

DAoC also used “Epic” for the large-group outdoor zones Dartmoor, Malmohus, and Sheeroe Hills. Mythic introduced those as level 35-50 group regions with dragons as ultimate encounters in 1.45. They are powerful setting material for a redesigned climax, but they are not the class Epic Quest chains cataloged here. [Preserved Herald 1.45 notes](https://www.chadwickgjohnson.com/data/20080715084816/index.html).

Mythic later adopted almost exactly the convergence principle proposed for Blackthorn. Version 1.79 made level 30 the final guild-specific quest, then gave every class in a realm common group-instance quests at 35, 40, and 45, ending in a shared finale and level-51 class armor. That is a valuable design precedent, but it is **not** the 1.65 system. [Preserved 1.79 notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.79), [contemporaneous reproduction of Mythic's announcement](https://www.mmorpg.com/news/epic-armor-quests-2000058586).

## Evidence and confidence

No complete first-party Mythic walkthrough catalog survives in the sources found. This report therefore separates three evidence layers:

- **Official / high confidence:** Mythic or Broadsword patch notes and manuals. The current official patch index links many old versions to community-hosted transcriptions because the original Herald pages are gone; the content is official text, but the surviving host is not first-party.
- **Contemporary community / medium confidence:** Allakhazam's epic catalog, last marked updated 23 January 2004, and individual walkthroughs. This is the best complete near-era index found, but it is user-maintained and postdates 1.65 by several months. The archived catalog is available at [Wayback snapshot 2006-08-26](https://web.archive.org/web/20060826233329/http://camelot.allakhazam.com/Epic_List2.html); its page content says the epic list itself was updated 23 January 2004.
- **Emulator reconstruction / medium-to-low confidence:** Dawn of Light-derived level-50 scripts under `GameServer/scripts/quests/{Albion,Hibernia,Midgard}/epic/`. Their headers date most reconstructions to November/December 2004 and name Allakhazam or a Japanese quest site as sources. They preserve useful names, encounter shapes, item names, and dialogue, but several inconsistencies prove they are not patch-perfect Mythic source.

The exact roster below is therefore **high confidence at the institutional-track level** (official manuals corroborate the guild/path structure) and **medium confidence for the exhaustive quest-title table**.

## Historical timeline

| Version | What official evidence establishes |
|---|---|
| 1.42 | Level-40 guild-track rewards already existed. The notes mention Hibernia's `The Lost Townsfolk of Bran Llyr` and a Hero shield exchange through Kimba. [Notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.42) |
| 1.46 | `The War Continues` is explicitly identified as a Hunter level-40 guild-track quest; Mildrid in Haggerfell exchanged its Midnight Defender reward among weapon types. [Notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.46) |
| 1.49 | Added the level 43-50 continuation in all realms. It required the prior guild-track quests, was introduced through city class trainers, and awarded class-specific armor/robes. [Notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.49) |
| 1.50 | Added the promised distinctive level-50 armor graphics. [Notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.50) |
| 1.53 | Names the Wizard epic reward `Bernor's Numinous Robes` and its Camelot exchange NPC, Gardowen Egesa. [Notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.53) |
| 1.58-1.59 | Identify `Arc of Ages` and `The Craft of Retribution` as epics involving the Catacombs of Cardova. The 1.59 notes add alternative enemy placements for PvP rulesets. [1.58](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.58), [1.59](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.59) |
| 1.63 | Upgraded all guild-track rewards except epic armor to Shrouded Isles bonus-point standards, treating the armor as the terminal special reward. [Notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.63) |
| **1.65** | Contains no class-epic or guild-track redesign. Its uses of “epic” concern powerful monsters/dungeons. [Notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.65) |
| 1.68 | Retrospectively states that guild-track quests ran from level 7 to 50 and removed their maximum-level restriction. [Notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.68) |
| 1.79 | Completely replaced the system: five-level cadence 5-45, first instance at 30, all classes converged at 35, common realm finale at 45. [Notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.79) |

## The 1.65 progression model

The stable cadence represented by the near-era catalog was:

`7 -> 11 -> 15 -> 20 -> 25 -> 30 -> 40 -> 43 -> 45 -> 48 -> 50`

Hibernia used level **47** rather than 48 for the penultimate stage. Several level-7 and level-11 entries had an original and a Shrouded Isles-era alternative; some level-11 objectives were class-specific even inside one institutional track. There is no cataloged level-35 epic. Version 1.68 officially confirms the outer range of 7-50; the intermediate cadence comes from Allakhazam's 2004 catalog.

### Albion

| Institution and classes | Quest progression in the near-era catalog |
|---|---|
| **The Academy** — Minstrel, Sorcerer, Wizard | 7 `Traveler's Way — Stones of Power` / `Academy Research`; 11 `Wisdom` / `Soul of the Academy`; 15 `Scura Tragedia`; 20 `La Morti Parla`; 25 `Animare Il Morti`; 30 `Legione Perso`; 40 `Arc of Ages`; 43/45/48/50 `Symbol of the Broken` |
| **The Church** — Cleric, Paladin | 7 `Traveler's Way — Church Aid` / `Death's Saving Grace`; 11 `List of Denial` / `Haunted Messages`; 15 `Abolishment of Sacrifice`; 20 `Deserter Amano`; 25 `Point of Reason`; 30 `Chains of Death`; 40 `Departed Fellowship`; 43/45/48/50 `Passage to Eternity` |
| **Defenders of Albion** — Armsman, Friar, Scout, Theurgist | 7 `Traveler's Way — Dwarf Raid` / `The Lost Stone`; 11 `Fortune of Few` / `Defenders' Orders`; 15 `Legend of the Lake` (plus optional `Barbaric Tales`, `Wizard Lost`, `Lisreen's Plight`, `Forged Excellence`); 20/25 `Legend of the Lake`; 30 `Hands of Fate`; 40 `The Craft of Retribution`; 43/45/48/50 `Feast of the Decadent` |
| **Guild of Shadows** — Cabalist, Infiltrator, Mercenary; Necromancer and Reaver followed this line by 2004 | 7 `Traveler's Way — Supply Run` / `Strange Beings`; 11 `Entry Into Tomorrow` / `Shades and Shadows`; 15 `Rebellion Accepted`; 20 `Path of the Renegade`; 25/30 `Regal Nobility`; 40 `Hidden Insurrection`; 43/45/48/50 `Lord of Deceit` |

Albion's institutional grouping is not a party-composition scheme: the Academy is three light/caster classes, while the Defenders mix tank, support, ranged, and caster identities. The official Epic Edition and Trials of Atlantis manuals document the realm's guild structure. [Official Epic Edition manual](https://www.darkageofcamelot.com/sites/daoc/files/downloads/EpicEditionManual.pdf), [official ToA manual](https://www.darkageofcamelot.com/sites/daoc/files/downloads/ToAManual.pdf).

### Hibernia

| Path and classes | Quest progression in the near-era catalog |
|---|---|
| **Path of Essence** — Bard, Champion, Enchanter, Nightshade | 7 `Strange Matters Indeed` / `In the Interest of Plants`; 11 `Roane Skin` / `Sylvan Shadows`; 15/20/25/30 `Seek the Moonstone` sequence; 40 `Ilisa's Trade`; 43/45/47/50 `The Moonstone Twin` |
| **Path of Focus** — Eldritch, Hero, Ranger, Warden | 7 `Destructive Forces` / `Sylvan Shadows`; 11 `Connla's Well` / `Silver Run`; 15/20 `Stolen Ore`; 25/30 `Secret of Nuada's Silver`; 40 `Lost Townsfolk of Bran Llyr`; 43/45/47/50 `Unnatural Powers` |
| **Path of Harmony** — Blademaster, Druid, Mentalist; Animist and Valewalker followed this line by 2004 | 7 `Enchanting Willow` / `Magic for Torrance` (with optional `Dying Favor`); 11 `Wug's Jug` / `Magical Branches`; 15/20/25/30 `Cad Goddeau`; 40 `Morven's Return`; 43/45/47/50 `Last Heir` |

### Midgard

| Guild and classes | Quest progression in the near-era catalog |
|---|---|
| **Mystic** — Runemaster, Spiritmaster, Bonedancer | 7 `Traveler's Way` / `Clan Business`; 11 `Runes of Darkness` (Runemaster), `Prove Kobold Helen Innocence` (Spiritmaster), or `New Crest`; 15 `Grenlock Clan`; 20 `Coplin's Spirit`; 25 `Fallen Warrior`; 30 `Forgotten Journey`; 40 `The Three Sisters`; 43/45/48/50 `Saving the Clan` |
| **Rogue** — Hunter, Shadowblade | 7 `Traveler's Way` / `Bones of the Dead`; 11 `Hunt for Dorga` (Hunter), `Jewel Hunt` (Shadowblade), or `Masrim's Spell`; 15/20/25/30 `A War of Old`; 40 `The War Continues`; 43/45/48/50 `War Concluded` |
| **Seer** — Healer, Shaman | 7 `Traveler's Way` / `Feathers`; 11 `Darksong's Dirge` / `Trealine's Vision`; 15 `Wisdom of Time`; 20 `Visions of Darkness`; 25 `Decoding the Map`; 30 `Gashir`; 40 `Mimir's Protection`; 43/45/48/50 `The Desire of a God` |
| **Viking** — Warrior, Berserker, Skald, Thane, Savage | 7 `Traveler's Way` / `Helping Dalea`; class-specific level-11 variants (`Hill Cat Hunt`, `Taldos' Amulet`, `Rasczel's Nose/Bane`) or `Dark Essence`; 15/20/25 `The Red Dagger`; 30 `Thane's Blood`; 40 `Blessed Enchantments`; 43/45/48/50 `An End to the Daggers` |

The official ToA manual explicitly lists these Midgard guild memberships, including the Shrouded Isles classes. [Official ToA manual](https://www.darkageofcamelot.com/sites/daoc/files/downloads/ToAManual.pdf).

## Plot, NPC, location, and encounter evidence

The old lines are better understood as **realm institutions investigating recurring threats** than as 24 fully independent class stories. Early quests establish the Academy, Church, Defenders/Shadows, Hibernian paths, and Midgard guilds. Mid-level titles show long-running motifs: the Academy's death magic, the Church's Arawn/death cult, Arthurian lake lore and retribution for the Defenders, insurrection and deceit for the Shadows, moonstones/Nuada/Cad Goddeau in Hibernia, and the Grenlock clan, ancient war, Mimir, and Red Daggers in Midgard.

Official patch notes provide a few hard anchors:

- `Arc of Ages` involved a forgotten emperor in or near the Catacombs of Cardova.
- `The Craft of Retribution` involved an animated Amulet of Fasius Previlus and the Catacombs of Cardova.
- `The Lost Townsfolk of Bran Llyr` awarded a shield, with Kimba handling a Hero exchange.
- `The War Continues` was a Hunter level-40 quest whose Midnight Defender could be exchanged through Mildrid in Haggerfell.

The following finales are reconstructed from the repository's Dawn of Light scripts, not guaranteed 1.65-live implementations:

| Track | Reconstructed level-50 encounter and hand-in | Script evidence |
|---|---|---|
| Albion Academy | Master Ferowl sends the player to a fallen tower in Lyonesse to kill Bechard, Silcharde, and 20 summoned demons, then return a sealed pouch. A dormant Morgana definition suggests an intended larger confrontation not actually represented by the quest log. | `Albion/epic/Academy50.cs` |
| Albion Church | Roben Fraomar calls for a strong group at the ancient Temple of Arawn in Lyonesse. The script spawns Sister Blythe as the leader and returns a Statue of Arawn. | `Albion/epic/Church50.cs` |
| Albion Defenders | Lidmann Halsey sends the player to kill Cailleach Uragaig among ruined pillars in Lyonesse, then return a sealed pouch at Adribard's Retreat. | `Albion/epic/Defenders50.cs` |
| Albion Shadows | The local script duplicates the Defenders' Cailleach Uragaig encounter and even labels itself `Feast of the Decadent`, conflicting with the catalog's `Lord of Deceit`. Treat this implementation as unreliable for historical reconstruction. | `Albion/epic/Shadows50.cs` |
| Hibernia Essence | Brigit's line culminates in killing Far Dorocha to call Giant Caithor, then obtaining and returning a Moonstone in/from the Cursed Forest. | `Hibernia/epic/Essence50.cs` |
| Hibernia Focus | Ainrebh sends the player against Green Maw in the Cursed Forest and receives Green Maw's Key. | `Hibernia/epic/Focus50.cs` |
| Hibernia Harmony | Revelin sends the player against Cailean in the north-west Cursed Forest and receives a Horn. The script calls the finale `The Horn Twin`, conflicting with Allakhazam's `Last Heir`; title provenance is uncertain. | `Hibernia/epic/Harmony50.cs` |
| Midgard Mystic | Danica sends the player against Kelic in Raumarik; Kelic's Totem is returned. | `Midgard/epic/Mystic50.cs` |
| Midgard Rogue | Masrim sends the player against Oona in Raumarik; Oona's Head is returned, followed by a sealed-pouch hand-in to Morlin Caan in Jordheim. | `Midgard/epic/MidgardRogue50.cs` |
| Midgard Seer | Inaksha sends the player against Loken in Raumarik for a Ball of Flame; Miri in Jordheim is also involved in the hand-in sequence. | `Midgard/epic/Seer50.cs` |
| Midgard Viking | Lynnleigh sends the player against Ydenia of the Seithkona in Vanern Swamp for a Tome of Enchantments; Elizabeth is part of the prior exchange. | `Midgard/epic/Viking50.cs` |

The reconstructed enemies are tuned far above ordinary level-50 solo mobs (commonly level 63-70, with Sister Blythe 69 and an unused Morgana definition 90), and some dialogue explicitly advises bringing friends. This supports a group-finale reading but does **not** establish exact Mythic 1.65 levels or credit mechanics.

## Rewards

Officially established reward evolution:

- The level 43-50 sequence ended in class-specific armor or robes in 1.49.
- Unique epic armor graphics arrived in 1.50.
- Intermediate guild-track rewards were upgraded in 1.63, while epic armor was excluded from that generic adjustment.
- The armor set convention was six pieces: boots, head, hands, torso, legs, and arms. The local scripts define these six pieces for each supported class.

Examples preserved in official notes and the scripts include Wizard `Bernor's Numinous` robes, Warrior `Tyr's Might`, Berserker `Courage Bound`, Thane `Storm Touched`, Skald `Battlesung`, Ranger `Mist Shrouded`, Hero `Misted`, and Paladin `Iron Will`. Exact stats in the emulator scripts must not be assumed to match 1.65 live.

Contemporary Allakhazam walkthrough evidence also shows intermediate stages awarding class-specific jewelry, cloaks, weapons, experience, and coin. For example, the Guild of Shadows level-45 `Lord of Deceit` sent players through Captain Rhodri and Lieutenant Kuebler against an Isolationist Courier and the giant Belgrik, then awarded class-specific cloaks/jewelry. This is **secondary evidence**, and the surviving page was edited in 2006 with later classes added. [Allakhazam `Lord of Deceit` level 45](https://camelot.allakhazam.com/db/quests.html?cquest=376).

## Shared structure versus realm divergence

The 11 tracks share a strong skeleton:

1. trainer or guild introduction;
2. institutional lore and local errands at 7-11;
3. a named recurring mystery/enemy over 15-30;
4. a large jump to a level-40 chapter;
5. four endgame chapters at 43, 45, 47/48, and 50;
6. named outdoor/group enemies and quest-object hand-ins;
7. class-specific armor at the conclusion.

They diverge in realm flavor and organization:

- **Albion:** four competing institutions and Arthurian/chivalric, ecclesiastical, necromantic, and political-conspiracy themes.
- **Hibernia:** three mythic paths with linked objects and beings—moonstone twins, Nuada's silver, Cad Goddeau, giants, and the Cursed Forest. Its penultimate stage is 47.
- **Midgard:** four guilds and strong saga continuity—clan survival, an ancient war, Mimir and divine desire, and the Red Daggers. Its high-end outdoor confrontations cluster in Raumarik and Vanern Swamp in the reconstruction.

Critically, the grouping is a **lore taxonomy**, not a balanced-party taxonomy. Midgard Rogue contains only Hunter and Shadowblade; Albion Academy contains Minstrel plus two casters. Cross-track helpers could fight alongside a player, but they did not share the same quest objective. Mythic's 1.79 notes explicitly say the rewrite's common goals allowed guilds and groups to complete quests together instead of taking turns on separate class quests.

## Direct precedent for the proposed Blackthorn convergence

Version 1.79's official structure was:

| Levels | Mythic 1.79 design |
|---|---|
| 5-25 | Class/path-specific lore in existing world areas; level 25 expected “a few friends” |
| 30 | First instance and final guild-specific quest |
| 35-45 | One shared realm progression for every class, group instanced dungeons |
| 45 finale | Common realm finale awarding a redesigned level-51 class armor suit |

The proposed Blackthorn cadence of one quest each at 35, 40, 45, and 50 can therefore be framed as: **preserve the 1.65 stories, extend Mythic's later cooperation fix one chapter further, and restore level 50 as the truly epic climax.** The historical sources support retaining realm-specific casts and threats while removing class-track credit fragmentation.

## Material uncertainties before implementation

1. The complete dialogue, coordinates, spawn conditions, and reward stats for all 11 tracks have not been verified against patch-exact 1.65 data.
2. Allakhazam's catalog was updated after 1.65 and includes Shrouded Isles alternatives; later edits add Catacombs classes. Its core classic/SI structure is plausible, not a server dump.
3. The local Shadows and Harmony scripts visibly conflict with the catalog, so they must not be copied blindly.
4. The old scripts' boss levels and custom text are emulator choices unless corroborated elsewhere.
5. No evidence found supports a level-35 old epic; 35 is a deliberate new convergence point with precedent only in the later 1.79 redesign.
6. Hibernia's 47 versus Albion/Midgard's 48 should be consciously normalized or preserved as flavor; it is not a transcription typo repeated across the three Hibernian tracks.

## Source ledger

### Official or official-text sources

- [Broadsword official patch index](https://www.darkageofcamelot.com/patch-notes/)
- [Version 1.42 preserved Mythic notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.42)
- [Version 1.46 preserved Mythic notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.46)
- [Version 1.49 preserved Mythic notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.49)
- [Version 1.50 preserved Mythic notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.50)
- [Version 1.53 preserved Mythic notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.53)
- [Version 1.58 preserved Mythic notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.58)
- [Version 1.59 preserved Mythic notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.59)
- [Version 1.63 preserved Mythic notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.63)
- [Version 1.65 preserved Mythic notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.65)
- [Version 1.68 preserved Mythic notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.68)
- [Version 1.79 preserved Mythic notes](https://camelotherald.fandom.com/wiki/Patch_Notes:_Version_1.79)
- [Official Epic Edition manual](https://www.darkageofcamelot.com/sites/daoc/files/downloads/EpicEditionManual.pdf)
- [Official Trials of Atlantis manual](https://www.darkageofcamelot.com/sites/daoc/files/downloads/ToAManual.pdf)

### Secondary and reconstruction sources

- [Allakhazam old epic catalog, archived](https://web.archive.org/web/20060826233329/http://camelot.allakhazam.com/Epic_List2.html) — community-maintained catalog; page says updated 23 January 2004.
- [Allakhazam `Lord of Deceit` level 45](https://camelot.allakhazam.com/db/quests.html?cquest=376) — community walkthrough; later edits/classes present.
- `GameServer/scripts/quests/Albion/epic/*.cs`
- `GameServer/scripts/quests/Hibernia/epic/*.cs`
- `GameServer/scripts/quests/Midgard/epic/*.cs`
