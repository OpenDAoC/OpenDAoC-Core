# Epic quest rewards

Implemented 2026-09-12 for the existing 67 main chapters and five nested quests at levels 7–30. These additions are Blackthorn balance adaptations, not claims about historical Mythic item statistics or payouts. Historical names and existing XP/coin awards are retained as floors; unusable template assignments are replaced with verified equivalents.

## Policy

Every main chapter gives positive completion XP and fixed equipment for every eligible class, including Heretic where the existing Shadows eligibility includes it. Coin follows the authored/source payout, so verified no-coin chapters remain at zero. Five nested quests give smaller XP/coin awards; their existing equipment is retained where present. No new repeatability, realm points or bounty points.

XP uses the difference between the server's current level thresholds at the chapter's minimum level. The budget is 20% for up to eight steps, 25% for nine to fourteen, 30% for fifteen or more, and 35% for the level-30 finale. Existing larger payouts are generally retained, except where a source audit explicitly restores a documented historical award, as with Seek the Moonstone B. Intermediate XP and required nested-quest completion payouts are subtracted before calculating a top-up. Completion has a 5% minimum so a long journey still ends with a payout; nested quests use a 5% budget and 1% completion minimum. Step count is an initial estimate of effort, to be refined with playthrough timings.

Coin budgets, in the server's copper units, are 500 / 1,500 / 3,000 / 6,000 / 10,000 / 20,000 at levels 7 / 11 / 15 / 20 / 25 / 30. Intermediate and required nested payouts are deducted; the minimum completion payout is 10% of that budget. Nested quests receive 10%. Existing larger coin awards remain intact unless the source explicitly records no coin.

New equipment uses named quest-local copies of production templates. The usual added slots are starter jewels, level-11 bracers, level-15 rings, level-20 cloaks, level-25 necklaces, and level-30 cloaks or equivalent class equipment. Historical weapons and armor retain their identity. Base templates were selected for realm, level gates, equipment proficiency, useful stats and slot; the additions avoid charged/proc items. New choices are fixed by class so a player cannot accidentally choose an unusable reward.

## Reload and existing characters

Deploy the normal server/content build and reload the Quest Director. The existing item synchronizer on master fills equipment stats on existing name/model-only templates when a real base is authored. It preserves already configured equipment and never modifies the base template. Incorrect existing reward assignments use new quest-local IDs so shared production items are not edited. All chapter versions increase by one; step IDs and routes are preserved.

No production writes or deployment were performed during authoring. Already completed quests are not automatically replayed or paid again; a retrospective catch-up claim remains a separate feature. Previously awarded copies of replaced item IDs are not exchanged by this change. Existing inventory copies may require reconnecting to observe an upgraded template.

## Completion awards

The amounts below exclude intermediate payouts. An item count includes all class variants; each player receives only the variants matching their class. Nested quests are marked explicitly.

| Quest | Level | XP | Copper | Item variants |
|---|---:|---:|---:|---:|
| [albion-academy-epic-07-stones-of-power](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-academy-epic-07-stones-of-power.quest.xml) | 7 | 32,580 | 500 | 3 |
| [albion-academy-epic-11-wisdom](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-academy-epic-11-wisdom.quest.xml) | 11 | 76,000 | 1,500 | 3 |
| [albion-academy-epic-15-scura-tragedia](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-academy-epic-15-scura-tragedia.quest.xml) | 15 | 367,680 | 3,000 | 3 |
| [albion-academy-epic-20-la-morti-parla](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-academy-epic-20-la-morti-parla.quest.xml) | 20 | 2,583,696 | 6,000 | 3 |
| [albion-academy-epic-25-animare-il-morti](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-academy-epic-25-animare-il-morti.quest.xml) | 25 | 10,597,216 | 10,000 | 3 |
| [albion-academy-epic-30-legione-perso](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-academy-epic-30-legione-perso.quest.xml) | 30 | 76,562,168 | 20,000 | 3 |
| [albion-church-epic-07-church-aid](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-church-epic-07-church-aid.quest.xml) | 7 | 4,600 | 500 | 2 |
| [albion-church-epic-11-list-of-denial](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-church-epic-11-list-of-denial.quest.xml) | 11 | 76,000 | 1,500 | 2 |
| [albion-church-epic-15-abolishment-of-sacrifice](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-church-epic-15-abolishment-of-sacrifice.quest.xml) | 15 | 367,680 | 3,000 | 2 |
| [albion-church-epic-20-deserter-amano](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-church-epic-20-deserter-amano.quest.xml) | 20 | 2,583,696 | 6,000 | 2 |
| [albion-church-epic-25-point-of-reason](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-church-epic-25-point-of-reason.quest.xml) | 25 | 11,010,048 | 10,000 | 2 |
| [albion-church-epic-30-chains-of-death](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-church-epic-30-chains-of-death.quest.xml) | 30 | 28,754,409 | 11,000 | 2 |
| [albion-defenders-epic-07-dwarf-raid](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-defenders-epic-07-dwarf-raid.quest.xml) | 7 | 4,600 | 300 | 4 |
| [albion-defenders-epic-11-fortune-of-few](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-defenders-epic-11-fortune-of-few.quest.xml) | 11 | 76,000 | 400 | 4 |
| [albion-defenders-epic-15-legend-of-the-lake-i](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-defenders-epic-15-legend-of-the-lake-i.quest.xml) | 15 | 2,780,400 | 1,800 | 4 |
| [albion-defenders-epic-20-legend-of-the-lake-ii](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-defenders-epic-20-legend-of-the-lake-ii.quest.xml) | 20 | 5,055,954 | 6,000 | 4 |
| [albion-defenders-epic-25-legend-of-the-lake-iii](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-defenders-epic-25-legend-of-the-lake-iii.quest.xml) | 25 | 17,976,711 | 10,000 | 4 |
| [albion-defenders-epic-30-hands-of-fate](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-defenders-epic-30-hands-of-fate.quest.xml) | 30 | 76,562,168 | 20,000 | 4 |
| [albion-shadows-epic-07-supply-run](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-shadows-epic-07-supply-run.quest.xml) | 7 | 4,600 | 500 | 6 |
| [albion-shadows-epic-11-entry-into-tomorrow](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-shadows-epic-11-entry-into-tomorrow.quest.xml) | 11 | 76,000 | 1,500 | 6 |
| [albion-shadows-epic-15-rebellion-accepted](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-shadows-epic-15-rebellion-accepted.quest.xml) | 15 | 367,680 | 3,000 | 6 |
| [albion-shadows-epic-20-path-of-the-renegade](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-shadows-epic-20-path-of-the-renegade.quest.xml) | 20 | 3,557,893 | 6,000 | 6 |
| [albion-shadows-epic-25-regal-nobility-i](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-shadows-epic-25-regal-nobility-i.quest.xml) | 25 | 23,719,272 | 20,000 | 6 |
| [albion-shadows-epic-30-regal-nobility-ii](../GameServer/blackthorn/director/quest/epic/prologue/albion/albion-shadows-epic-30-regal-nobility-ii.quest.xml) | 30 | 136,925,760 | 20,000 | 6 |
| [albion-defenders-epic-15-barbaric-tales](../GameServer/blackthorn/director/quest/epic/prologue/albion/subquests/albion-defenders-epic-15-barbaric-tales.quest.xml) (nested) | 15 | 91,920 | 300 | 0 |
| [albion-defenders-epic-15-forged-excellence](../GameServer/blackthorn/director/quest/epic/prologue/albion/subquests/albion-defenders-epic-15-forged-excellence.quest.xml) (nested) | 15 | 91,920 | 300 | 1 |
| [albion-defenders-epic-15-lisreens-plight](../GameServer/blackthorn/director/quest/epic/prologue/albion/subquests/albion-defenders-epic-15-lisreens-plight.quest.xml) (nested) | 15 | 91,920 | 300 | 0 |
| [albion-defenders-epic-15-wizard-lost](../GameServer/blackthorn/director/quest/epic/prologue/albion/subquests/albion-defenders-epic-15-wizard-lost.quest.xml) (nested) | 15 | 91,920 | 300 | 0 |
| [hibernia-essence-epic-07-strange-matters-indeed](../GameServer/blackthorn/director/quest/epic/prologue/hibernia/hibernia-essence-epic-07-strange-matters-indeed.quest.xml) | 7 | 9,600 | 0 | 4 |
| [hibernia-essence-epic-11-roane-skin](../GameServer/blackthorn/director/quest/epic/prologue/hibernia/hibernia-essence-epic-11-roane-skin.quest.xml) | 11 | 76,000 | 1,500 | 4 |
| [hibernia-essence-epic-15-seek-the-moonstone-i](../GameServer/blackthorn/director/quest/epic/prologue/hibernia/hibernia-essence-epic-15-seek-the-moonstone-i.quest.xml) | 15 | 1,651,506 | 3,000 | 1 |
| [hibernia-essence-epic-20-seek-the-moonstone-ii](../GameServer/blackthorn/director/quest/epic/prologue/hibernia/hibernia-essence-epic-20-seek-the-moonstone-ii.quest.xml) | 20 | 681,235 | 5,300 | 4 |
| [hibernia-essence-epic-25-seek-the-moonstone-iii](../GameServer/blackthorn/director/quest/epic/prologue/hibernia/hibernia-essence-epic-25-seek-the-moonstone-iii.quest.xml) | 25 | 10,597,216 | 10,000 | 4 |
| [hibernia-essence-epic-30-seek-the-moonstone-iv](../GameServer/blackthorn/director/quest/epic/prologue/hibernia/hibernia-essence-epic-30-seek-the-moonstone-iv.quest.xml) | 30 | 76,562,168 | 20,000 | 4 |
| [hibernia-focus-epic-07-destructive-forces](../GameServer/blackthorn/director/quest/epic/prologue/hibernia/hibernia-focus-epic-07-destructive-forces.quest.xml) | 7 | 15,000 | 500 | 4 |
| [hibernia-focus-epic-11-connla-s-well](../GameServer/blackthorn/director/quest/epic/prologue/hibernia/hibernia-focus-epic-11-connla-s-well.quest.xml) | 11 | 76,000 | 1,500 | 4 |
| [hibernia-focus-epic-15-stolen-ore-i](../GameServer/blackthorn/director/quest/epic/prologue/hibernia/hibernia-focus-epic-15-stolen-ore-i.quest.xml) | 15 | 367,680 | 0 | 4 |
| [hibernia-focus-epic-20-stolen-ore-ii](../GameServer/blackthorn/director/quest/epic/prologue/hibernia/hibernia-focus-epic-20-stolen-ore-ii.quest.xml) | 20 | 3,229,620 | 6,000 | 4 |
| [hibernia-focus-epic-25-secret-of-nuada-s-silver-i](../GameServer/blackthorn/director/quest/epic/prologue/hibernia/hibernia-focus-epic-25-secret-of-nuada-s-silver-i.quest.xml) | 25 | 13,246,520 | 10,000 | 4 |
| [hibernia-focus-epic-30-secret-of-nuada-s-silver-ii](../GameServer/blackthorn/director/quest/epic/prologue/hibernia/hibernia-focus-epic-30-secret-of-nuada-s-silver-ii.quest.xml) | 30 | 76,562,168 | 20,000 | 4 |
| [hibernia-harmony-epic-07-enchanting-willow](../GameServer/blackthorn/director/quest/epic/prologue/hibernia/hibernia-harmony-epic-07-enchanting-willow.quest.xml) | 7 | 15,000 | 500 | 5 |
| [hibernia-harmony-epic-11-wug-s-jug](../GameServer/blackthorn/director/quest/epic/prologue/hibernia/hibernia-harmony-epic-11-wug-s-jug.quest.xml) | 11 | 76,000 | 1,500 | 5 |
| [hibernia-harmony-epic-15-cad-goddeau-i](../GameServer/blackthorn/director/quest/epic/prologue/hibernia/hibernia-harmony-epic-15-cad-goddeau-i.quest.xml) | 15 | 459,600 | 3,000 | 5 |
| [hibernia-harmony-epic-20-cad-goddeau-ii](../GameServer/blackthorn/director/quest/epic/prologue/hibernia/hibernia-harmony-epic-20-cad-goddeau-ii.quest.xml) | 20 | 6,242,307 | 5,000 | 5 |
| [hibernia-harmony-epic-25-cad-goddeau-iii](../GameServer/blackthorn/director/quest/epic/prologue/hibernia/hibernia-harmony-epic-25-cad-goddeau-iii.quest.xml) | 25 | 18,578,295 | 10,000 | 5 |
| [hibernia-harmony-epic-30-cad-goddeau-iv](../GameServer/blackthorn/director/quest/epic/prologue/hibernia/hibernia-harmony-epic-30-cad-goddeau-iv.quest.xml) | 30 | 157,286,400 | 20,000 | 5 |
| [midgard-mystic-epic-07-traveler-s-way](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-mystic-epic-07-traveler-s-way.quest.xml) | 7 | 1,150 | 300 | 1 |
| [midgard-mystic-epic-11-prove-kobold-helens-innocence](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-mystic-epic-11-prove-kobold-helens-innocence.quest.xml) | 11 | 76,000 | 1,500 | 1 |
| [midgard-mystic-epic-11-runes-of-darkness](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-mystic-epic-11-runes-of-darkness.quest.xml) | 11 | 76,000 | 1,500 | 2 |
| [midgard-mystic-epic-15-grenlock-clan](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-mystic-epic-15-grenlock-clan.quest.xml) | 15 | 275,760 | 2,700 | 3 |
| [midgard-mystic-epic-20-coplin-s-spirit](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-mystic-epic-20-coplin-s-spirit.quest.xml) | 20 | 2,583,696 | 6,000 | 3 |
| [midgard-mystic-epic-25-fallen-warrior](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-mystic-epic-25-fallen-warrior.quest.xml) | 25 | 13,762,560 | 10,000 | 3 |
| [midgard-mystic-epic-30-forgotten-journey](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-mystic-epic-30-forgotten-journey.quest.xml) | 30 | 71,886,023 | 20,000 | 3 |
| [midgard-rogue-epic-07-traveler-s-way](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-rogue-epic-07-traveler-s-way.quest.xml) | 7 | 1,150 | 300 | 2 |
| [midgard-rogue-epic-11-masrim-s-spell](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-rogue-epic-11-masrim-s-spell.quest.xml) | 11 | 76,000 | 1,500 | 2 |
| [midgard-rogue-epic-15-a-war-of-old-i](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-rogue-epic-15-a-war-of-old-i.quest.xml) | 15 | 860,160 | 3,000 | 2 |
| [midgard-rogue-epic-20-a-war-of-old-ii](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-rogue-epic-20-a-war-of-old-ii.quest.xml) | 20 | 2,583,696 | 6,000 | 2 |
| [midgard-rogue-epic-25-a-war-of-old-iii](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-rogue-epic-25-a-war-of-old-iii.quest.xml) | 25 | 10,597,216 | 10,000 | 2 |
| [midgard-rogue-epic-30-a-war-of-old-iv](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-rogue-epic-30-a-war-of-old-iv.quest.xml) | 30 | 76,562,168 | 20,000 | 2 |
| [midgard-seer-epic-07-traveler-s-way](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-seer-epic-07-traveler-s-way.quest.xml) | 7 | 4,600 | 300 | 2 |
| [midgard-seer-epic-11-darksong-s-dirge](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-seer-epic-11-darksong-s-dirge.quest.xml) | 11 | 95,000 | 1,500 | 2 |
| [midgard-seer-epic-15-wisdom-of-time](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-seer-epic-15-wisdom-of-time.quest.xml) | 15 | 459,600 | 3,000 | 2 |
| [midgard-seer-epic-20-visions-of-darkness](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-seer-epic-20-visions-of-darkness.quest.xml) | 20 | 2,583,696 | 6,000 | 2 |
| [midgard-seer-epic-25-decoding-the-map](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-seer-epic-25-decoding-the-map.quest.xml) | 25 | 10,597,216 | 10,000 | 2 |
| [midgard-seer-epic-30-gashir](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-seer-epic-30-gashir.quest.xml) | 30 | 76,562,168 | 20,000 | 2 |
| [midgard-viking-epic-07-traveler-s-way](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-viking-epic-07-traveler-s-way.quest.xml) | 7 | 1,150 | 300 | 1 |
| [midgard-viking-epic-11-dark-essence](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-viking-epic-11-dark-essence.quest.xml) | 11 | 95,000 | 1,500 | 5 |
| [midgard-viking-epic-15-the-red-dagger-i](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-viking-epic-15-the-red-dagger-i.quest.xml) | 15 | 367,680 | 3,000 | 5 |
| [midgard-viking-epic-20-the-red-dagger-ii](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-viking-epic-20-the-red-dagger-ii.quest.xml) | 20 | 2,583,696 | 6,000 | 5 |
| [midgard-viking-epic-25-the-red-dagger-iii](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-viking-epic-25-the-red-dagger-iii.quest.xml) | 25 | 10,597,216 | 10,000 | 5 |
| [midgard-viking-epic-30-thane-s-blood](../GameServer/blackthorn/director/quest/epic/prologue/midgard/midgard-viking-epic-30-thane-s-blood.quest.xml) | 30 | 76,562,168 | 20,000 | 5 |
| [midgard-mystic-epic-15-sivs-spirit](../GameServer/blackthorn/director/quest/epic/prologue/midgard/subquests/midgard-mystic-epic-15-sivs-spirit.quest.xml) (nested) | 15 | 91,920 | 300 | 3 |

## Equipment provenance

Each base ID below was read from production MariaDB on 2026-09-12. `templateId` supplies the stats while the authored item supplies its own name and appearance. The regression fixture records the relevant database fields, not account or character data.

| Quest item ID | Display name | Base template | Base level | Purpose |
|---|---|---|---:|---|
| `albion_academy_epic_07_svelte_armor_leggings` | Svelte Armor Leggings | `BT_Arachnids_Embrace46` | 8 | Placeholder stats |
| `albion_academy_epic_07_hidden_eye_reward` | Hidden Eye | `BT_Bogmire_Trinket740` | 8 | Separate equipment from objective object |
| `albion_academy_epic_11_wisdom_reward_4` | Academy Envoy's Bracer (Minstrel) | `BT_Spectral_Bracer709` | 12 | Missing class payout |
| `albion_academy_epic_11_wisdom_reward_8` | Academy Envoy's Bracer (Sorcerer) | `Tacticians_Ornamental_Honor_Bracer` | 12 | Missing class payout |
| `albion_academy_epic_11_wisdom_reward_7` | Academy Envoy's Bracer (Wizard) | `Tacticians_Ornamental_Honor_Bracer` | 12 | Missing class payout |
| `albion_academy_epic_15_scura_tragedia_reward_4` | Academy Adept's Ring (Minstrel) | `BT_Cubs_Embrace913` | 16 | Missing class payout |
| `albion_academy_epic_15_scura_tragedia_reward_8` | Academy Adept's Ring (Sorcerer) | `BT_Cubs_Embrace913` | 16 | Missing class payout |
| `albion_academy_epic_15_scura_tragedia_reward_7` | Academy Adept's Ring (Wizard) | `BT_Cubs_Embrace913` | 16 | Missing class payout |
| `albion_academy_epic_20_leggings_of_comfort` | Leggings of Comfort | `BT_Thornweave_Greaves375` | 21 | Placeholder stats |
| `albion_academy_epic_20_invokers_robes` | Invoker's Robes | `BT_Abyssal_Shroud695` | 21 | Placeholder stats |
| `albion_academy_epic_20_robes_of_scintillation` | Robes of Scintillation | `BT_Abyssal_Shroud695` | 21 | Placeholder stats |
| `albion_academy_epic_25_thought_threaded_cloak` | Thought Threaded Cloak | `Glimmering_Mantle` | 26 | Placeholder stats |
| `albion_academy_epic_25_fire_threaded_cloak` | Fire Threaded Cloak | `Glimmering_Mantle` | 26 | Placeholder stats |
| `albion_academy_epic_25_chain_shirt_of_comfort` | Chain Shirt of Comfort | `BT_Druidic_Tunic182` | 25 | Placeholder stats |
| `albion_academy_epic_30_glowing_adamantium_staff_fire_tempest` | Glowing Adamantium Staff of the Fire Tempest | `Tribunus_Staff_of_the_Damned` | 31 | Archive-verified stats; explicit XML overrides |
| `albion_academy_epic_30_staff_of_compliance` | Staff of Compliance | `Tribunus_Staff_of_the_Damned` | 31 | Archive-verified stats; explicit XML overrides |
| `albion_academy_epic_30_shield_of_swirling_notes` | Shield of Swirling Notes | `Decaying_Legions_Shield` | 31 | Archive-verified stats; explicit XML overrides |
| `albion_church_epic_07_blessed_pendant` | Blessed Pendant | `BT_Shadowfire_Amulet500` | 8 | Placeholder stats |
| `albion_church_epic_07_ring_of_rejuvenation` | Ring of Rejuvenation | `BT_Whispering_Vow289` | 8 | Placeholder stats |
| `albion_church_epic_11_helm_of_the_observant` | Helm of the Observant | `BT_Arachnid_Veil693` | 12 | Placeholder stats |
| `albion_church_epic_11_bracer_of_the_stoic_defender` | Bracer of the Stoic Defender | `BT_Spectral_Bracer709` | 12 | Placeholder stats |
| `albion_church_epic_25_hammer_of_wrath` | Hammer of Wrath | `BT_Bramblestrike_Warclub654` | 22 | Placeholder stats |
| `albion_church_epic_25_blade_stopper` | Blade-Stopper | `BT_Keltois_Aegis43` | 24 | Placeholder stats |
| `albion_church_epic_30_symbol_of_faith` | Symbol of Faith | `Decaying_Legions_Shield` | 31 | Placeholder stats |
| `albion_church_epic_30_blessed_vindicators` | Blessed Vindicators | `BT_Bloodforged_Gauntlets332` | 30 | Placeholder stats |
| `albion_defenders_epic_11_ring_of_clarity` | Ring of Clarity | `BT_Grimshadow_Band25` | 12 | Placeholder stats |
| `albion_defenders_epic_11_belt_of_battle` | Belt of Battle | `BT_Corrupted_Vow176` | 12 | Placeholder stats |
| `albion_defenders_epic_11_bracer_of_deftness` | Bracer of Deftness | `BT_Spectral_Bracer709` | 12 | Placeholder stats |
| `albion_defenders_epic_11_minor_elemental_insight` | Minor Elemental Insight | `BT_Divine_Eulogy799` | 12 | Placeholder stats |
| `albion_defenders_epic_25_zealots_staff_of_the_pious` | Zealot's Staff of the Pious | `dbe_435536` | 26 | Placeholder stats |
| `albion_defenders_epic_25_wind_threaded_cloak` | Wind Threaded Cloak | `Glimmering_Mantle` | 26 | Placeholder stats |
| `albion_defenders_epic_25_shadow_oak_longbow` | Shadow-oak Longbow | `BT_Thornwood_Arc Longbow594` | 28 | Placeholder stats |
| `albion_defenders_epic_25_master_of_arms_platemail` | Master of Arms Platemail | `Ancient_Breastplate` | 26 | Placeholder stats |
| `albion_defenders_epic_30_hands_of_fate_reward_2` | Defenders Champion's Cloak (Armsman) | `Boogieman_Mantle` | 32 | Missing class payout |
| `albion_defenders_epic_30_hands_of_fate_reward_10` | Defenders Champion's Cloak (Friar) | `Boogieman_Mantle` | 32 | Missing class payout |
| `albion_defenders_epic_30_hands_of_fate_reward_3` | Defenders Champion's Cloak (Scout) | `Boogieman_Mantle` | 32 | Missing class payout |
| `albion_defenders_epic_30_hands_of_fate_reward_5` | Defenders Champion's Cloak (Theurgist) | `dbe_350767` | 31 | Missing class payout |
| `albion_shadows_epic_07_supply_run_reward_13` | Shadows Initiate's Jewel (Cabalist) | `BT_Bogmire_Trinket740` | 8 | Missing class payout |
| `albion_shadows_epic_07_supply_run_reward_9` | Shadows Initiate's Jewel (Infiltrator) | `BT_Glimmering_Eye608` | 8 | Missing class payout |
| `albion_shadows_epic_07_supply_run_reward_12` | Shadows Initiate's Jewel (Necromancer) | `BT_Bogmire_Trinket740` | 8 | Missing class payout |
| `albion_shadows_epic_07_supply_run_reward_19` | Shadows Initiate's Jewel (Reaver) | `BT_Glimmering_Eye608` | 8 | Missing class payout |
| `albion_shadows_epic_07_supply_run_reward_33` | Shadows Initiate's Jewel (Heretic) | `BT_Glimmering_Eye608` | 8 | Missing class payout |
| `albion_shadows_epic_11_entry_into_tomorrow_reward_9` | Shadows Envoy's Bracer (Infiltrator) | `BT_Spectral_Bracer709` | 12 | Missing class payout |
| `albion_shadows_epic_11_entry_into_tomorrow_reward_33` | Shadows Envoy's Bracer (Heretic) | `BT_Spectral_Bracer709` | 12 | Missing class payout |
| `albion_shadows_epic_15_rebellion_accepted_reward_13` | Shadows Adept's Ring (Cabalist) | `BT_Cubs_Embrace913` | 16 | Missing class payout |
| `albion_shadows_epic_15_rebellion_accepted_reward_9` | Shadows Adept's Ring (Infiltrator) | `BT_Cubs_Embrace913` | 16 | Missing class payout |
| `albion_shadows_epic_15_rebellion_accepted_reward_11` | Shadows Adept's Ring (Mercenary) | `BT_Cubs_Embrace913` | 16 | Missing class payout |
| `albion_shadows_epic_15_rebellion_accepted_reward_12` | Shadows Adept's Ring (Necromancer) | `BT_Cubs_Embrace913` | 16 | Missing class payout |
| `albion_shadows_epic_15_rebellion_accepted_reward_19` | Shadows Adept's Ring (Reaver) | `BT_Cubs_Embrace913` | 16 | Missing class payout |
| `albion_shadows_epic_15_rebellion_accepted_reward_33` | Shadows Adept's Ring (Heretic) | `BT_Cubs_Embrace913` | 16 | Missing class payout |
| `albion_shadows_epic_20_path_of_the_renegade_reward_33` | Shadows Defender's Cloak (Heretic) | `BT_Crystaline_Furs613` | 21 | Missing class payout |
| `albion_shadows_epic_25_regal_nobility_i_reward_13` | Shadows Exemplar's Necklace (Cabalist) | `dbe_615057` | 26 | Missing class payout |
| `albion_shadows_epic_25_regal_nobility_i_reward_9` | Shadows Exemplar's Necklace (Infiltrator) | `dbe_615057` | 26 | Missing class payout |
| `albion_shadows_epic_25_regal_nobility_i_reward_11` | Shadows Exemplar's Necklace (Mercenary) | `dbe_615057` | 26 | Missing class payout |
| `albion_shadows_epic_25_regal_nobility_i_reward_12` | Shadows Exemplar's Necklace (Necromancer) | `dbe_615057` | 26 | Missing class payout |
| `albion_shadows_epic_25_regal_nobility_i_reward_19` | Shadows Exemplar's Necklace (Reaver) | `dbe_615057` | 26 | Missing class payout |
| `albion_shadows_epic_25_regal_nobility_i_reward_33` | Shadows Exemplar's Necklace (Heretic) | `dbe_615057` | 26 | Missing class payout |
| `albion_shadows_epic_30_regal_nobility_ii_reward_13` | Shadows Champion's Cloak (Cabalist) | `dbe_350767` | 31 | Missing class payout |
| `albion_shadows_epic_30_regal_nobility_ii_reward_9` | Shadows Champion's Cloak (Infiltrator) | `Boogieman_Mantle` | 32 | Missing class payout |
| `albion_shadows_epic_30_regal_nobility_ii_reward_11` | Shadows Champion's Cloak (Mercenary) | `Boogieman_Mantle` | 32 | Missing class payout |
| `albion_shadows_epic_30_regal_nobility_ii_reward_12` | Shadows Champion's Cloak (Necromancer) | `dbe_350767` | 31 | Missing class payout |
| `albion_shadows_epic_30_regal_nobility_ii_reward_19` | Shadows Champion's Cloak (Reaver) | `Boogieman_Mantle` | 32 | Missing class payout |
| `albion_shadows_epic_30_regal_nobility_ii_reward_33` | Shadows Champion's Cloak (Heretic) | `BT_Cryptic_Shroud636` | 32 | Missing class payout |
| `hibernia_essence_epic_11_roane_skin_reward_48` | Essence Envoy's Bracer (Bard) | `BT_Grimshadow_Bracelet375` | 12 | Missing class payout |
| `hibernia_essence_epic_11_roane_skin_reward_45` | Essence Envoy's Bracer (Champion) | `BT_Grimshadow_Bracelet375` | 12 | Missing class payout |
| `hibernia_essence_epic_11_roane_skin_reward_41` | Essence Envoy's Bracer (Enchanter) | `BT_Grimshadow_Bracelet375` | 12 | Missing class payout |
| `hibernia_essence_epic_11_roane_skin_reward_49` | Essence Envoy's Bracer (Nightshade) | `BT_Nocks_Shadow604` | 12 | Missing class payout |
| `hibernia_essence_epic_30_twilight_vest` | Twilight Vest | `Spectral_Tunic` | 30 | Placeholder stats |
| `hibernia_essence_epic_30_fagans_helm_of_honor` | Fagan's Helm of Honor | `BT_Swiftscale_Mien835` | 30 | Placeholder stats |
| `hibernia_essence_epic_30_fagans_staff` | Fagan's Staff | `BT_Meruchas_Emberstaff655` | 31 | Placeholder stats |
| `hibernia_essence_epic_30_fagans_gloves_of_poison` | Fagan's Gloves of Poison | `BT_Churlfilcher_Cuff595` | 32 | Placeholder stats |
| `hibernia_focus_epic_11_eldritch_charm` | Eldritch Charm | `BT_Nocks_Luminary Pendant163` | 12 | Placeholder stats |
| `hibernia_focus_epic_11_hero_charm` | Hero Charm | `BT_Nocks_Luminary Pendant163` | 12 | Placeholder stats |
| `hibernia_focus_epic_11_ranger_charm` | Ranger Charm | `BT_Nocks_Luminary Pendant163` | 12 | Placeholder stats |
| `hibernia_focus_epic_11_warden_charm` | Warden Charm | `BT_Nocks_Luminary Pendant163` | 12 | Placeholder stats |
| `hibernia_harmony_epic_25_scarred_vest` | Scarred Vest | `BT_Quillans_Emberheart581` | 25 | Placeholder stats |
| `hibernia_harmony_epic_25_earthen_scale_gloves` | Earthen Scale Gloves | `Fathomless_Deepscale_Gauntlets` | 26 | Placeholder stats |
| `hibernia_harmony_epic_25_staff_mental_domination` | Staff of Mental Domination | `BT_Nymirs_Regret538` | 26 | Placeholder stats |
| `hibernia_harmony_epic_25_staff_natural_tendencies` | Staff of Natural Tendencies | `BT_Nymirs_Regret538` | 26 | Placeholder stats |
| `hibernia_harmony_epic_25_master_valewalkers_necklace` | Master Valewalker's Necklace | `dbe_615057` | 26 | Placeholder stats |
| `hibernia_harmony_epic_30_resonant_gauntlets` | Resonant Gauntlets | `Adroit Cailiocht Gauntlets` | 31 | Placeholder stats |
| `hibernia_harmony_epic_30_jagged_shield` | Jagged Shield | `dbe_731313` | 32 | Placeholder stats |
| `hibernia_harmony_epic_30_mindlords_crested_cap` | Mindlord's Crested Cap | `dbe_206280` | 32 | Placeholder stats |
| `hibernia_harmony_epic_30_cap_autumnal_splendor` | Cap of Autumnal Splendor | `dbe_599792` | 32 | Placeholder stats |
| `hibernia_harmony_epic_30_cap_spring_awakenings` | Cap of Spring Awakenings | `dbe_164933` | 32 | Placeholder stats |
| `midgard_mystic_epic_15_grenlock_clan_reward_29` | Mystic Adept's Ring (Runemaster) | `BT_Petors_Geode270` | 16 | Missing class payout |
| `midgard_mystic_epic_15_grenlock_clan_reward_27` | Mystic Adept's Ring (Spiritmaster) | `BT_Petors_Geode270` | 16 | Missing class payout |
| `midgard_mystic_epic_15_grenlock_clan_reward_30` | Mystic Adept's Ring (Bonedancer) | `BT_Petors_Geode270` | 16 | Missing class payout |
| `midgard_rogue_epic_11_masrim_s_spell_reward_25` | Rogue Envoy's Bracer (Hunter) | `BT_Envious_Serpentbrace927` | 12 | Missing class payout |
| `midgard_rogue_epic_11_masrim_s_spell_reward_23` | Rogue Envoy's Bracer (Shadowblade) | `BT_Envious_Serpentbrace927` | 12 | Missing class payout |
| `midgard_rogue_epic_15_a_war_of_old_i_reward_25` | Rogue Adept's Ring (Hunter) | `Ring_of_the_Stalwart_Soul` | 16 | Missing class payout |
| `midgard_rogue_epic_20_a_war_of_old_ii_reward_25` | Rogue Defender's Cloak (Hunter) | `BT_Shadowfang_Shroud490` | 21 | Missing class payout |
| `midgard_rogue_epic_20_a_war_of_old_ii_reward_23` | Rogue Defender's Cloak (Shadowblade) | `BT_Shadowfang_Shroud490` | 21 | Missing class payout |
| `midgard_rogue_epic_25_a_war_of_old_iii_reward_25` | Rogue Exemplar's Necklace (Hunter) | `dbe_615057` | 26 | Missing class payout |
| `midgard_rogue_epic_25_a_war_of_old_iii_reward_23` | Rogue Exemplar's Necklace (Shadowblade) | `dbe_615057` | 26 | Missing class payout |
| `midgard_rogue_epic_30_a_war_of_old_iv_reward_25` | Rogue Champion's Cloak (Hunter) | `Boogieman_Mantle` | 32 | Missing class payout |
| `midgard_seer_epic_07_traveler_s_way_reward_26` | Seer Initiate's Jewel (Healer) | `BT_Crustal_Talon354` | 8 | Missing class payout |
| `midgard_seer_epic_07_traveler_s_way_reward_28` | Seer Initiate's Jewel (Shaman) | `BT_Crustal_Talon354` | 8 | Missing class payout |
| `midgard_seer_epic_11_darksong_s_dirge_reward_26` | Seer Envoy's Bracer (Healer) | `BT_Envious_Serpentbrace927` | 12 | Missing class payout |
| `midgard_seer_epic_11_darksong_s_dirge_reward_28` | Seer Envoy's Bracer (Shaman) | `BT_Envious_Serpentbrace927` | 12 | Missing class payout |
| `midgard_seer_epic_15_wisdom_of_time_reward_26` | Seer Adept's Ring (Healer) | `BT_Petors_Geode270` | 16 | Missing class payout |
| `midgard_seer_epic_15_wisdom_of_time_reward_28` | Seer Adept's Ring (Shaman) | `BT_Petors_Geode270` | 16 | Missing class payout |
| `midgard_seer_epic_30_gashir_reward_26` | Seer Champion's Cloak (Healer) | `BT_Shrouded_Essence96` | 32 | Missing class payout |
| `midgard_seer_epic_30_gashir_reward_28` | Seer Champion's Cloak (Shaman) | `BT_Shrouded_Essence96` | 32 | Missing class payout |
| `midgard_viking_epic_11_dark_essence_reward_22` | Viking Envoy's Bracer (Warrior) | `BT_Ethereal_Bands163` | 12 | Missing class payout |
| `midgard_viking_epic_11_dark_essence_reward_31` | Viking Envoy's Bracer (Berserker) | `BT_Ethereal_Bands163` | 12 | Missing class payout |
| `midgard_viking_epic_11_dark_essence_reward_24` | Viking Envoy's Bracer (Skald) | `BT_Envious_Serpentbrace927` | 12 | Missing class payout |
| `midgard_viking_epic_11_dark_essence_reward_21` | Viking Envoy's Bracer (Thane) | `BT_Envious_Serpentbrace927` | 12 | Missing class payout |
| `midgard_viking_epic_11_dark_essence_reward_32` | Viking Envoy's Bracer (Savage) | `BT_Ethereal_Bands163` | 12 | Missing class payout |
| `midgard_viking_epic_15_the_red_dagger_i_reward_22` | Viking Adept's Ring (Warrior) | `Ring_of_the_Stalwart_Soul` | 16 | Missing class payout |
| `midgard_viking_epic_15_the_red_dagger_i_reward_31` | Viking Adept's Ring (Berserker) | `Ring_of_the_Stalwart_Soul` | 16 | Missing class payout |
| `midgard_viking_epic_15_the_red_dagger_i_reward_24` | Viking Adept's Ring (Skald) | `Ring_of_the_Stalwart_Soul` | 16 | Missing class payout |
| `midgard_viking_epic_15_the_red_dagger_i_reward_21` | Viking Adept's Ring (Thane) | `BT_Petors_Geode270` | 16 | Missing class payout |
| `midgard_viking_epic_15_the_red_dagger_i_reward_32` | Viking Adept's Ring (Savage) | `Ring_of_the_Stalwart_Soul` | 16 | Missing class payout |
| `midgard_viking_epic_20_the_red_dagger_ii_reward_22` | Viking Defender's Cloak (Warrior) | `dbe_955425` | 21 | Missing class payout |
| `midgard_viking_epic_20_the_red_dagger_ii_reward_31` | Viking Defender's Cloak (Berserker) | `dbe_955425` | 21 | Missing class payout |
| `midgard_viking_epic_20_the_red_dagger_ii_reward_24` | Viking Defender's Cloak (Skald) | `BT_Frostbound_Shroud459` | 21 | Missing class payout |
| `midgard_viking_epic_20_the_red_dagger_ii_reward_21` | Viking Defender's Cloak (Thane) | `BT_Frostbound_Shroud459` | 21 | Missing class payout |
| `midgard_viking_epic_20_the_red_dagger_ii_reward_32` | Viking Defender's Cloak (Savage) | `dbe_955425` | 21 | Missing class payout |
| `midgard_viking_epic_25_the_red_dagger_iii_reward_22` | Viking Exemplar's Necklace (Warrior) | `dbe_615057` | 26 | Missing class payout |
| `midgard_viking_epic_25_the_red_dagger_iii_reward_31` | Viking Exemplar's Necklace (Berserker) | `dbe_615057` | 26 | Missing class payout |
| `midgard_viking_epic_25_the_red_dagger_iii_reward_24` | Viking Exemplar's Necklace (Skald) | `dbe_615057` | 26 | Missing class payout |
| `midgard_viking_epic_25_the_red_dagger_iii_reward_21` | Viking Exemplar's Necklace (Thane) | `dbe_615057` | 26 | Missing class payout |
| `midgard_viking_epic_25_the_red_dagger_iii_reward_32` | Viking Exemplar's Necklace (Savage) | `dbe_615057` | 26 | Missing class payout |
| `albion_church_epic_20_vest_of_the_valiant` | Vest of the Valiant | `dbe_367664` | 22 | Cleric chain armor; archive statistics overridden in quest XML |
| `albion_church_epic_20_vambraces_of_the_defender` | Vambraces of the Defender | `dbe_651830` | 22 | Paladin plate armor; archive statistics overridden in quest XML |
| `albion_defenders_epic_07_dwarf_raid_usable_5` | Cap of the Quickthinker | `BT_Whispering_Grove183` | 8 | Correct level restriction |
| `albion_defenders_epic_07_dwarf_raid_usable_3` | Ring of Flight | `BT_Whispering_Vow289` | 8 | Correct realm restriction |
| `albion_shadows_epic_07_supply_run_usable_11` | Sleeves of Might | `BT_Arachnid_Grasp809` | 8 | Correct realm restriction |
| `albion_shadows_epic_11_entry_into_tomorrow_usable_13` | Bookworm's Ring | `BT_Grimshadow_Band25` | 12 | Correct realm restriction |
| `albion_shadows_epic_11_entry_into_tomorrow_usable_12` | Flayed Skin Necklace | `WispHeartAmulet` | 12 | Correct realm restriction, level restriction |
| `albion_defenders_epic_15_forged_excellence_usable_2` | Sequence Ring | `BT_Cubs_Embrace913` | 16 | Correct realm restriction, level restriction |
| `hibernia_focus_epic_15_stolen_ore_i_usable_44` | Ore Bow | `dbe_77356` | 15 | Correct weapon proficiency; archived stats overridden in quest XML |
| `hibernia_focus_epic_20_stolen_ore_ii_usable_40` | Woven Sash | `BT_Whispering_Girdle201` | 21 | Correct level restriction |
| `hibernia_focus_epic_20_stolen_ore_ii_usable_50` | Ire Boots | `Runic_Spraggon_Boots` | 21 | Correct realm restriction, level restriction |
| `hibernia_focus_epic_20_stolen_ore_ii_usable_46` | Ire Shield | `Adroit Tower Shield` | 21 | Correct weapon proficiency |
| `hibernia_focus_epic_30_secret_of_nuada_s_silver_ii_usable_44` | Silvered Gauntlets | `Adroit Cailiocht Gauntlets` | 31 | Correct level restriction |
| `hibernia_harmony_epic_07_enchanting_willow_usable_56` | Polished Shell Bracer | `BT_Feral_Fang251` | 9 | Correct level restriction |
| `hibernia_harmony_epic_15_cad_goddeau_i_usable_56` | Necklace of Laughing Winds | `BT_Bantam_Spectral Amulet662` | 16 | Correct realm restriction |
| `hibernia_harmony_epic_20_cad_goddeau_ii_usable_43` | Hardened Short Bow | `dbe_381899` | 22 | Correct invalid class restriction |
| `hibernia_harmony_epic_20_cad_goddeau_ii_usable_42` | Transfixing Robes | `dbe_102823` | 21 | Correct realm restriction |
| `midgard_mystic_epic_11_runes_of_darkness_usable_29` | Weeping Runic Staff | `Snaebjorn's_Cursing_Staff` | 12 | Correct invalid class restriction |
| `midgard_mystic_epic_11_runes_of_darkness_usable_30` | Weeping Spirit Staff | `Snaebjorn's_Cursing_Staff` | 12 | Correct invalid class restriction |
| `midgard_viking_epic_30_thane_s_blood_usable_24` | Mantle of the Valhallan  | `BT_Shrouded_Essence96` | 32 | Correct under-level equipment |

## Validation

The focused suite loads every epic through the real XML loader, checks every eligible class against the verified reward/template snapshot, and tests completion persistence and duplicate-delivery prevention for every chapter. Historical route tests retain their dialogue/objective assertions and now allow documented balance top-ups above historical payout floors.

The database snapshot is a read-only verification fixture. Refresh it from production when changing a referenced item or selecting a new base. Full gameplay timing, client inventory/appearance checks, and full-backpack ground delivery should be smoke-tested on staging before production deployment; those are not simulated by the content assertions.

### PR verification

The reward-only branch targets master and reuses its existing placeholder-template upgrade implementation. Quest routes, eligibility and dialogue were compared structurally against master and remain unchanged across all 72 definitions. The database fixture records 156 production-verified reward/base references.

145 focused checks pass: 72 chapter/class equipment checks, 72 completion/reconnect/duplicate-delivery checks and the numeric-class-ID check. The broader Director run passes 320 of 326 tests. Six existing non-reward assertions fail: `RuntimeCanRequireAnyTwoOfFourQuestBranches`, `AttachingQuestRuntimeUsesOnlyEventsValidForAPlayer`, `EarlySeerEpicsPreserveTrealinesCapturedVisionsInClassicMidgard`, `GuildOfShadowsRegalNobilityRestoresBarfogsAlliance`, `HiberniaEssenceSeekTheMoonstoneOneRestoresMacnolsBetrayal`, and `HiberniaHarmonyCadGoddeauTwoRestoresHarkinAndCallough`. These concern runtime branch/event behavior and existing quest name/story/encounter expectations; this PR leaves those paths unchanged.

## Master integration — 2026-09-13

Merged the latest master while preserving its updated stories, goals, NPC routes and class eligibility. The original 72-chapter regression matrix now covers 235 main quest/class combinations; additional chapters introduced by master remain outside this reward pass. The four upstream reward restorations (Dorga, Seer level 7/11 and Warrior level 11) take precedence over supplemental equipment from the initial pass; positive XP/coin top-ups remain. Their new source items were verified against production, bringing the fixture to 159 templates. Pious Ring and Blessed Warrior Gauntlets have no equipment-level requirement; their higher BonusLevel metadata is not an equipment gate. Belt of Battle and Master of Arms Platemail retain their verified equipment bases.

Post-merge validation: all 145 reward/class-ID checks pass. The broader run passes 320/328 tests; failures are RuntimeCanRequireAnyTwoOfFourQuestBranches, AttachingQuestRuntimeUsesOnlyEventsValidForAPlayer, EpicProloguesDoNotRegressToTheGenericEvidenceLoop, NativeJournalDescriptionTracksCurrentObjectiveProgress, GuildOfShadowsRegalNobilityRestoresBarfogsAlliance, HiberniaEssenceSeekTheMoonstoneOneRestoresMacnolsBetrayal, DwarfRaidJournalGivesOneClearPlayerFacingInstruction and HiberniaHarmonyCadGoddeauTwoRestoresHarkinAndCallough. These are outside the reward assertions. No unresolved merge markers remain.
