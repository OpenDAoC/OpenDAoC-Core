# Local Tales (standalone quests, levels 2-48)

Thirty standalone Quest Director quests, ten per realm, that fill the level gaps between
the Realm Chronicles (lore chapters at 5, 10, 15 ... 50) so a player always has a
general quest no more than 3 levels away. Levels: **2, 8, 13, 18, 23, 28, 33, 38, 43, 48**.

Each tale is one self-contained story told in the zone a player of that level is
hunting in: a person there has a problem, the player solves it, the story ends. There is
no thread across tales, no chain gating (`quest-completed` eligibility is not used) and
no `nextQuestId`. A player can take any tale once they reach its `minLevel`.

Quest ids: `tale-alb-01` .. `tale-alb-10`, `tale-mid-01` .. `tale-mid-10`,
`tale-hib-01` .. `tale-hib-10`. Folders: `director/quest/tales/{alb,mid,hib}`,
`director/npc/tales/{alb,mid,hib}`, objects in `director/object/tales/{alb,mid,hib}.object.xml`.

## Rules every tale follows

1. **Grounded and human.** Serious-to-warm tone, never slapstick (the comedic Realm
   Follies line was disabled). Each tale is about one person and what they stand to
   lose: a ferryman's missing son, a smith's unpaid debt, a shrine-keeper's broken vow.
   Dialogue is specific to the place and the realm's culture.
2. **Existing NPCs first.** At least 60% of the people the player talks to are NPCs
   already standing in the world (DB `mob` rows, by Mob_ID), reached through quest-scoped
   `npc-behaviors`. Monsters to kill are real world mobs near the level
   (`kill target=".." match="name"`). New NPC Director NPCs only where the world has no
   fitting person; every one wears role-fitting equipment (no instruments outside Hibernia).
3. **Right place for the level.** Every step happens in a PvE zone whose real mobs con
   yellow-to-orange for the tale's level. Never a frontier zone (`Zone.IsRvR`: Forest
   Sauvage, Snowdonia, Pennine, Hadrian's Wall, Uppland, Yggdra, Jamtland, Odin's Gate,
   Mount Collory, Cruachan Gorge, Breifine, Emain Macha, Darkness Falls, Thidranki,
   battlegrounds). Prefer zones and towns the Realm Chronicles and Follies did not use.
4. **3-6 steps,** at least two different objective types, and the realm's ten tales
   use varied kinds of play (kill, collect drops, talk/whisper chains, interact with
   objects, escort-free travel, timed hold, choice with branch). Every step has
   `<title>`, `<description>` and a `<goal>` of at most 94 characters naming the zone.
5. **Rewards:** `<rewards experience="auto" money="auto">` (QuestDirectorRewardCalculator).
   Every tale also offers one jewellery piece (ring, bracer, necklace,
   belt or jewel, rotating through the chain) in four versions to choose from: Con + Acuity,
   Strength, Dexterity or Quickness plus one resist, sized so the item utility (stats 2/3, resists 2 per point,
   as ItemUtilityCalculator) is between 0.9 and 1.2 x quest level, aiming at 1.05 x. Every item has its own name.
   Ids are `<quest_id>_reward_{acu,str,dex,qui}`, models from docs/item-icons
   (rings and jewels coloured by stat: blue Acuity, red Strength, green Dexterity, yellow Quickness). Same rule as the Realm Chronicles.
   Never hand-pick amounts.
6. **Category:** `category="Journal"`, no `design` attribute. `visibility="live"`,
   `repeatLimit="1"`, `minLevel` = the tale's level, `maxLevel="50"`.
7. **Placement:** NPC and object spawns stand on open navmesh ground. Quest objects stand
   just outside towns, never in the middle of one, and at least 250 units from realm NPCs.
   Spawns are checked with the `obj-spots` kiki seed before merge.
8. **Items:** quest items use `<items>` inline templates with icons from
   `docs/item-icons` (never guessed model numbers).

## Albion

Albion's tales favour places the Realm Chronicles and Follies left alone: Humberton, Ludlow and
the north-road outpost in Black Mtns. South, Swanton Keep in Black Mtns. North, West Downs, the
Avalon Marsh camp, Tepok's Mine and the inside of the Catacombs of Cardova. The high levels go
back to Cornwall Station, because Cornwall, Lyonesse and Dartmoor have no other friendly NPCs.
There they use townsfolk the Chronicles never spoke to: the Aldar and Ruthic families, the
Guardian Sergeant and Kalea Eldwig. Hedra Treloar is the only new friendly NPC.

| # | L | Title | Where | Kind of play |
|---|---|---|---|---|
| 1 | 2 | Iron for the Plough | Humberton, Black Mtns. South | search a cart, clear wild sows from a field, deliver to the smith, tell the crier |
| 2 | 8 | The Wynedd Road | Ludlow and the highwaymen's camp north of it, Black Mtns. South | whisper, collect stolen purses from kills, named kill (Aldous Wynedd), two deliveries |
| 3 | 13 | Maud O'Riley's Bracelet | West Downs and the downs to the east, Salisbury Plains | witness, examine an opened grave, kill tomb raider scouts, smith mends the item, return it |
| 4 | 18 | The Squire's Errand | Avalon Marsh camp and the western marsh | whisper, search a campfire (letter), kill ghoul knights, choice: whose hands the badge goes to (branch) |
| 5 | 23 | Keening at Swanton | Swanton Keep and the slope east of it, Black Mtns. North | whisper, kill howling maidens, kneel at a cairn, timed vigil (2:00 + kills), deliver |
| 6 | 28 | The Patrol in Tepok's Mine | Commander Jusen's outpost (north road, Black Mtns. South), Tepok's Mine | survivor's account, dungeon delve, badges from kills, read the sergeant's log, deliver both |
| 7 | 33 | The Aldar Yew | Cornwall Station, Catacombs of Cardova | whisper, talk, dungeon delve through the pilus ranks, kill a princeps praetorii for the bow, deliver |
| 8 | 38 | The Ruthic Woodlot | Cornwall Station, the Ruthic woodlot south of it | whisper, examine the stump cart, take living twigs from aged beeches, plant them (same object again), talk |
| 9 | 43 | The Causeway Standard | Cornwall Station, the old causeway camp in eastern Lyonesse | whisper, examine a palisade, tags from pygmy goblins, take the standard from a footman, deliver |
| 10 | 48 | The Last Pour at Wheal Treloar | Cornwall Station, the north moor of Dartmoor | whisper, examine the blowing house, kill excavators, light the furnace, summoned boss (Old Splitstone), deliver |

1. **Iron for the Plough.** Contyth, Humberton's apprentice smith, ran from the wild sows
   before he could fetch a widow's cracked ploughshare. The player fetches it so it is mended in
   time for the sowing.
2. **The Wynedd Road.** Highwaymen of the Wynedd camp robbed the Ludlow carter of Seamstress
   Lynnet's bolt of wedding linen. They also took half the village's market purses.
3. **Maud O'Riley's Bracelet.** Tomb raiders opened the village graves on the downs. Larson
   O'Riley wants back the bracelet his wife was buried in, and Lillian Brydger mends its clasp.
4. **The Squire's Errand.** Sir Edmun's squire slipped off into the marsh to recover the shield
   badge of Edmun's brother, who fell to the ghoul knights eleven years ago. The player finishes
   the errand and decides whether the badge reaches Edmun from their own hand or from Hywel's.
5. **Keening at Swanton.** Young Timmo cannot sleep since his betrothed died. Every night the
   howling maidens keen over her cairn. The player keeps the vigil he cannot, and she gives his
   ring back.
6. **The Patrol in Tepok's Mine.** Commander Jusen sent a sergeant and three men to count the
   goblins in Tepok's Mine, and only one came back. The player brings out the dead men's badges
   and the sergeant's last log entry.
7. **The Aldar Yew.** Iohannes Aldar went into Cardova for his great-grandfather's yew bow and
   came out with a Roman cut that will not heal. The player takes the bow off a praetorian
   centurion's rack.
8. **The Ruthic Woodlot.** Thule Ruthic felled his family's marriage beech to pay his debts,
   and since then the old beeches walk. The player calms the grove and replants the stump with
   twigs from the walking trees.
9. **The Causeway Standard.** Veteran Guardsman Esmond lost his company's standard in Lyonesse
   twenty years ago, carrying three wounded men home instead. The Guardian Sergeant wants it
   back over the gate before Esmond retires.
10. **The Last Pour at Wheal Treloar.** Hedra Treloar's tin claim lapses unless her dead
    husband's furnace pours tin once more. Kalea Eldwig holds the deed. The player lights the
    furnace among the stonecrush diggings and fights off the oldest giant.
## Midgard

| # | L | Title | Where | Kind of play |
|---|---|---|---|---|
| 1 | 2 | The Cairn Below the Lookout | Audliten, East Svealand (north road, hills below the lookout tower) | object search, witness, short hunt, return |
| 2 | 8 | The False Light at Nalliten | Nalliten, Gotar (north shore, Trolki's hulk) | investigation, hunt ending on a named wrecker, light the beacon + deliver |
| 3 | 13 | The Collars Kol Made | Huginfel, West Svealand (blodfelag road camp north of town) | whisper chain with a confession, freeing captives, smith's recognition (deliver) |
| 4 | 18 | Hallvard's Stave | Myrkwood Forest (watch-post on the north-west road, arachite camp, Spindelhalla door) | recovery, then choice with a branch (near-npc) |
| 5 | 23 | The Flayers' Banner | Troll outpost west of the Cursed Tomb, Gotar; Cursed Tomb dungeon | dungeon delve to recover a trophy |
| 6 | 28 | The Light in Jodis's Window | Skona Ravine (Jodis's place east of the Varulvhamn road, West Skona stable) | tracking a cold trail to its end |
| 7 | 33 | A Brooch from the Swamp | Huginfel, West Svealand; Vanern Swamp encampment and the orm water north of it | gather and craft (per-kill drops), carry the result home |
| 8 | 38 | The New Shaft | Spindelhalla entrance, Myrkwood Forest; Spindelhalla dungeon | dungeon sabotage ending with a use-item seal |
| 9 | 43 | Ketil's Pyre | Vanern Swamp (encampment, ruined steading on the high ground west of it) | clear the ground, then a timed hold with waves |
| 10 | 48 | A Pelt for Olgara | Huginfel; Raumarik encampment (West Svealand); cold valleys and high ground of Raumarik | tracking a living man through high country, rescue, bring the pelt home |

1. Old Thorgil's grandfather's cairn north of Audliten has been pushed open from inside and his arm-ring is gone; the fragile skeletons on the hills took it.
2. Twice this month a lamp at Trolki's hulk has drawn Nalliten boats onto the rocks, one of them harbour-reeve Gautr's nephew's; break the wrecker and light the true beacon.
3. The blodfelag thralldrivers took Samlauf Kolsson's brother, and the keys to their collars turn out to have been cut at Samlauf's father Kol's own forge.
4. The arachites killed the scout Hallvard and their priest took his rune-stave of tunnel maps; give it to Mordin Caas's watch, which needs it, or to his sworn brother Yric Tiu for his pyre.
5. Flayer Rosil swore as a young troll to bring home the banner his company lost in the Cursed Tomb; the Draugr Commander wears it.
6. Jodis Rindasdottir has kept a lamp lit eight winters for her husband Ulfgeir, who rode east after a wolverine; follow his trail to where he stopped and bring back his horn.
7. Thora of Huginfel marries at midsummer and her foster-father Ugal will not leave the Vanern encampment; bring orm scales so Freljor can make her a brooch from him.
8. Averrius hears svartalf picks under his hut at the Spindelhalla door; stop the arbetare and their foreman, and seal the new shaft with his grandmother's bind-rune stone.
9. Bergthora will not leave the ruin of her husband Ketil's steading west of the Vanern encampment until he has his pyre; clear the enthralled dead and hold the fire while it burns.
10. Olgara's grandson Eyvind rode into Raumarik for a frost-bound bear's pelt for her eightieth winter; find him alive behind the Servants of Kelic and bring the pelt home.

Midgard notes: all ten givers are existing NPCs that give no Realm Chronicle (Thorgil, Gautr,
Samlauf Kolsson, Mordin Caas, Flayer Rosil, Jodis Rindasdottir, Thora, Averrius, Ugal, Olgara).
31 of 33 talk targets are existing NPCs; the only new NPCs are Bergthora (tale 9, passive) and
the tale 9 hold's foes (tale-mid-09-drowned-thrall, tale-mid-09-reeve). Objects: Hallbjorn's cairn
on the north road outside Audliten and Nalliten's beacon on the north shore. Kill targets that
would have touched frontier zones were swapped: death spider (Thidranki) for great tingler,
enhorning (Jamtland) and undead soldier (Odin's Gate) for frost bound bear and Servant of Kelic.
The "... 's remains" mobs in Skona are persisted player corpses (PvEPlayerCorpse), so tale 6 does
not use them.
## Hibernia

| # | L | Title | Where | Kind of play |
|---|---|---|---|---|
| 01 | 2 | The Prow-Board of Dara's Currach | Connla beach, Shannon Estuary | kill, search object, whisper, deliver |
| 02 | 8 | The Tapping in the Enchanted Grove | Howth and the Enchanted Grove, Silvermine Mts. | whisper, kill, named kill, find a person, report back |
| 03 | 13 | Arrowheads for the Encampment | Encampment of Elven Spectres, north Shannon Estuary | whisper, collect drops, lay them at a cairn (object), whisper |
| 04 | 18 | What the Curmudgeons Sang | Mardagh and the eastern shore, Lough Derg | whisper, kill, named kill, use item (scrying), search object, deliver |
| 05 | 23 | Drakes Over Caille | Caille and the drake slopes, Valley of Bri Leith | kill, named kill, take from object, deliver, report back |
| 06 | 28 | The West Road from Druim Cain | Druim Cain and the south-west road, Valley of Bri Leith | whisper, timed hold with kills, named kill, deliver |
| 07 | 33 | The Pookha's Bridle | Rionach's paddock and the hills east of Basar, Connacht | whisper, kill, choice with branch (deliver or break at a standing stone), timed wait or talk, whisper |
| 08 | 38 | The Cairns of the Cliff Path | Lomond's post on the high path, Cliffs of Moher | kill, rebuild three cairns (multi-object), whisper, deliver |
| 09 | 43 | Marsh-Fever in Siopa | Siopa, Bog of Cullen | collect drops from two foes, double delivery, brewing timer, deliver |
| 10 | 48 | The Barrow of Alainn Bin | Alainn Bin and Donal's camp, Bog of Cullen | whisper, three named kills, return goods to a barrow (object), vigil timer, report back |

1. **The Prow-Board of Dara's Currach** - Maire of Connla lost her husband when his currach broke on the estuary bar; the sandmen are picking at the wreck on the beach, and she wants the carved prow-board for her hearth before it is gone.
2. **The Tapping in the Enchanted Grove** - Gormghlaith's fourteen-year-old son Colla followed the luricaduane's hammers into the Enchanted Grove east of Howth and has been dancing for them for two days.
3. **Arrowheads for the Encampment** - Blarcyn has watched the spectres of an elven hunting party, killed by eriu raiders, keep their camp for forty years; their arrowheads, now eriu fishing sinkers, could give them a grave.
4. **What the Curmudgeons Sang** - Scryer Muwn asks on behalf of silent old Rolney: curmudgeons stole his late wife's winking-bird brooch, and now they sing about where they hid it.
5. **Drakes Over Caille** - Olane's goat kids are being taken by a young pair of faerie drakes the old bull Tric drove down to the valley; she wants them back on the heights, not dead.
6. **The West Road from Druim Cain** - Siog seekers rob drovers on the road into the valley; old road-warden Goraidh knows the trick is to stand still and let them come, until their leader Nymir shows himself.
7. **The Pookha's Bridle** - A pookha ran Rionach's grey mare off into the hills east of Basar; its bridle can call her mare home, or, broken on the riding stone, free every horse the pookha ever took. The player chooses.
8. **The Cairns of the Cliff Path** - Lomond keeps the memorial cairns on the cliff path; cliff dweller hunters pulled three down for sling-stones, and one stone belongs to a boy, now a man, who scratched his mother's name on it.
9. **Marsh-Fever in Siopa** - Kerwin the healer needs leech-bile and the siabra's own darts to brew a cure for Murchadh the trader, who took a wayguard's dart on the bog road.
10. **The Barrow of Alainn Bin** - Three of Alainn Bin's own people robbed the barrow of Chieftess Dana's mothers and fled to Donal's outlaw camp; Dana wants the grave-goods back and the barrow closed properly.

New NPC Director NPCs: `tale-hib-colla` (02), `tale-hib-rionach` (07). The other 20 of 23 talk targets are existing world NPCs (by Mob_ID).
Objects: `director/object/tales/hib.object.xml` (9 objects for tales 01, 03, 04, 05, 07, 08, 10).
