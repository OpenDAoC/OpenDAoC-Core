# Classic level 40+ epic source audit

Audit date: 2026-09-14

Source index: https://camelot.allakhazam.com/Epic_List2.html

The index was inspected in Chrome and every linked level 40, 43, 45, 47/48, and 50 quest detail page was opened. The repository contains 55 corresponding late-epic definitions across eleven class paths. All 55 are now reconstructed, production-anchor checked, and `live`; none remains hidden behind the former placeholder `draft` state.

## Publication decision

- `hibernia-focus-epic-40-lost-townsfolk-of-bran-llyr` has been reconstructed from both pages of its detailed walkthrough and remains live.
- The Albion Academy level 40, 43, 45, 48, and 50 walkthrough sequence has been reconstructed from the Allakhazam pages, supplied DOCX files and live log, and verified production anchors. Those five chapters are live. The level-50 finale awards all eighteen exact production Minstrel, Sorcerer, and Cabalist/Wizard epic-armor templates; all eight level-40 rewards explicitly preserve the linked classic weapon/focus, class, charge, quality, and level data instead of inheriting unrelated base-template statistics.
- The complete Albion Church level 40–50 route has now been reconstructed from the supplied Departed Fellowship material and combined Passage to Eternity walkthrough/live log. Its Cadwallen/fellwood/Ceriallen, Templar, cyhraeth/Sockburn, Glyph of the Beholder, and Sister Blythe chapters are live.
- The complete Albion Defenders level 40–50 route has been reconstructed from *Craft of Retribution* and the combined *Feast of the Decadent* capture. All five chapters are live, including the four Catacombs Romans, Fasius, the class-trainer handoffs, exact logged XP, every level-40 weapon choice, and all 24 production epic-armor templates.
- The complete Albion Shadows level 40–50 route has been reconstructed from *Hidden Insurrection* and the combined *Lord of Deceit* capture. All five chapters are live, including Savant, Tepok, Delfina, the isolationist courier, Belgrik, Sir Tilian, the Ellyll seers, Lord Elidyn, exact logged XP, class rewards, and all 30 epic-armor templates for the Epic List roster.
- The complete Hibernia Path of Essence level 40–50 route has been reconstructed from *Ilisa's Trade* and the combined *Moonstone Twin* capture. All five chapters are live, including the captured smithing-component route, both Half-Stones, Cadoc and Darkmare, Rioldna, the Faerie Queen, the far dorocha camp, Giant Caithor, exact logged XP and coin, class rewards, and all 24 production epic-armor templates.
- The complete Hibernia Path of Focus level 40–50 route has been reconstructed from *Lost Townsfolk of Bran Llyr*, Allakhazam's *Unnatural Powers* pages and linked item records, and the supplied Ranger capture. All five chapters are live, including Saemus' Crystal, the Madawg/Ilisa/Ainrebh route, Hag Madailein's cronicorn divination, Luriquay, Flame, Green Maw, the key/token exchange, captured XP and coin, all four level-43 class rewards, the Ranger-only level-47 jewel, and all 24 production epic-armor templates.
- The complete Hibernia Path of Harmony level 40–50 route has been reconstructed from *Morven's Return*, *Last Heir*, and the supplied Valewalker/Mentalist captures. All five chapters are live, including all three heirs, Morven, the dullahan relics, shrieking wraiths, Manius, Develin, Cailean, Donnchadh's death, the Talriese handoff, captured XP and coin, and all 30 production epic-armor templates.
- Roben Fraomar and Sister Blythe had no persistent production Mob rows. They are now explicit Director actors at source-grounded locations rather than silently omitted objectives.
- Delphina has a persistent production Mob row (`d3a5f1d4-07b8-458c-b5ff-9b463a86f668`) in the Pennine camp, and the Albion Shadows level-43 quest targets it directly. The isolationist courier remains an explicit Director actor at its source-described camp.
- All four Midgard paths are reconstructed and live. Mystic follows *The Three Sisters* and *Saving the Clan*. Rogue follows *The War Continues* and the documented *War Concluded* sequence through Fionnuala, Ajniollia, and Oona. Seer follows the captured 20-stage *Mimir's Protection* route and all 33 captured stages of *The Desire of a God*. Viking follows the captured *Blessed Enchantments* and all 31 captured stages of *An End to the Daggers*. Missing persistent actors were restored from source or legacy coordinates, and final rewards use the production epic armor templates for every class named by the Epic List.

## Expansion scope

The index defines the classic roster and explicitly folds in Shrouded Isles followers: Necromancer and Reaver follow Albion Shadows; Animist and Valewalker follow Hibernia Harmony; and Bonedancer and Savage appear in the Midgard rosters. Catacombs classes are not part of the index. Later Heretic, Bainshee, Vampiir, Warlock, and Valkyrie records found on separately updated detail pages are therefore not imported into these classic level-40+ paths. They must not be described as additional variants of the Epic List quests.

## Albion Academy implementation notes

- *Arc of Ages* now follows the scroll, Lady Nimue, Forgotten Emperor, Staff of Enlightenment, Lethantis north platform, Forest Sauvage teleport platform, Hadrian's Wall fallen-aqueduct Arc, five-second survival, Tome of Summoning, and class-specific weapon-choice sequence. The three route areas are the named legacy controllers at the source coordinates; the live DB read-only check for those code-backed areas was unavailable during this repair, so no guessed database UUID was added. The 190,245,590 XP recorded during the ritual is granted there; the unrelated tester NPC grant at the end of the supplied log is excluded.
- *Symbol of the Broken* levels 43 through 50 now use the documented Saelonna, Treefall, Dathmul, Shade of Uther, Cirfans, King's Wight, Lidmann Halsey, Veteran Guardsman Esmond, Bechard, Silcharde, demonic-minion, and Morgana's Tower sequence.
- Master Ferowl is absent from the production database, but the source-required NPC is restored through the existing NPC Director definition at the verified Cotswold Village anchor; quests use that Director actor rather than substituting Master Vismer.
- The Morgana encounter now keys its spawn condition to the active Director level-50 quest instead of the removed legacy `Academy_50` quest type.

## Source defects and unavailable detail pages

- Hibernia Path of Focus levels 45 and 47 have no quest-detail link in the source index.
- Midgard Path of the Rogue levels 43, 45, and 48 have no quest-detail link in the source index; the displayed level labels are also shifted on those rows.
- Hibernia Path of Harmony, *Last Heir* levels 47 and 50 returned empty/unusable detail pages during the audit.
- Midgard Path of the Viking, *An End to the Daggers* level 50 returned an empty/unusable detail page.

These gaps were resolved with the supplied live client logs/screenshots and contemporaneous mirrored Allakhazam pages. Where the old index represents a continuous quest as several level-gated rows, the Director files preserve those gates while keeping the recorded objective order intact.

## Lost Townsfolk of Bran Llyr verification

The accessible walkthrough establishes all of the following:

- Realm Hibernia; starts from the player's Tir na Nog trainer; level 40-50.
- Eligible classes are Eldritch, Hero, Ranger, and Warden.
- The preceding chain ends with *Secret of Nuada's Silver B*.
- The original quest selects a smith/Siabra-contact variant. The documented Warden route uses Tiomoid and three curmudgeon puggard noses; the Hero route uses Enan and three curmudgeon scrapper heads.
- One accepted final proof is a silvermine sentry ear from Coruscating Mine, returned to Chief Bran Llyr.
- The page states that the quest grants both experience and coin.
- Chief Bran Llyr accepts the Coruscating Mine evidence, but he does not grant the final reward. The supplied Ranger capture establishes the omitted final handoff: Kimba in Lough Gur offers one choice among a falcatta, greatsword, dagger, greater recurve bow, spiked mace, spear, large shield, medium shield, or caster staff.
- All nine corresponding reward records were checked: Manganese Dagger, Druidic Oaken Recurve Bow, Balor's Gift, Druidic Oaken Spear, Blade Ward, Sol Protector, Chieftain's Blade, Fomorian's Betrayal, and Boned Greatsword. Their available item attributes are explicitly authored rather than inherited from unrelated templates.
- The Ranger capture records a 5.4-speed Druidic Oaken Recurve Bow and a final award of 451,855,030 experience. Those captured values take precedence over the surviving item page's conflicting 5.3 speed and the walkthrough's otherwise unspecified payout.

Production MariaDB was queried read-only to verify the four trainer IDs, Chief Bran Llyr, Kimba, Tiomoid, Enan, Clodagh, both curmudgeon populations, silvermine sentries, their regions, realms, and level bands. Dalladra and Siobahn—the two additional names appearing in walkthrough variants—do not exist in production and therefore were not silently substituted under those names.

## Remaining exactness limits

The old walkthrough does not fully document the randomized Eldritch and Ranger witness assignments. The deterministic assignments used by the implementation are therefore recorded explicitly in the quest notes rather than presented as recovered source facts.

For Albion's *Hidden Insurrection*, the walkthrough names **Kiss of Death** as a Reaver thrusting-weapon choice but provides no attributes and does not link it to an item record. The live Allakhazam item search returns no match, and production MariaDB contains no matching template. Its existence and weapon category are source-supported; exact item attributes are not currently recoverable from either required source and must not be invented.
