# The Realm Chronicles (lore quest lines, levels 5-50)

Three hand-written Quest Director chains, one per realm, ten chapters each, minLevel
5, 10, 15, 20, 25, 30, 35, 40, 45, 50. Each chapter is a multi-step quest (5-9 steps)
whose purpose is to teach the realm's real history while the player levels through
it. They are the "main story" of each realm: serious in tone, never jokey, never
generic fetch filler.

Quest ids: `lore-alb-01` .. `lore-alb-10`, `lore-mid-01` .. `lore-mid-10`,
`lore-hib-01` .. `lore-hib-10`. Folders: `director/quest/lore-{alb,mid,hib}`,
`director/npc/lore-{alb,mid,hib}`. Chapter N requires `quest-completed lore-x-(N-1)`.
Each quest's `nextQuestId` points at the next chapter.

## Rules every chapter follows

1. **Lore first.** Every chapter teaches one real piece of the realm's mythology or
   DAoC history (Arthurian, Norse, Irish/Tuatha). Dialogue names places, people and
   events precisely. Lore is delivered through the people the player meets, not
   through walls of narration: a speaker has a voice, a reason to talk and something
   to lose.
2. **Existing NPCs first.** At least 60% of the people the player talks to in a
   chapter are NPCs already standing in the world (DB `mob` rows, Mob_ID), reached
   through quest-scoped `npc-behaviors`. Town guards, elders, trainers, merchants and
   named NPCs in the right zone become witnesses, keepers of memory, suspects.
   Monsters the player kills are real world mobs (`kill target=".." match="name"`)
   wherever possible. New NPC Director NPCs are only for the recurring cast, ghosts or
   visions, and the bosses that have no world equivalent.
3. **No repeated spine.** Each chapter uses a different kind of play (see the column
   in each realm table) and no two chapters in a realm feel the same. Across realms the
   same chapter number uses a different kind of play.
4. **Multi-step.** 5-9 steps, mixing at least three objective types. Every step has a
   `<title>`, a `<description>` and a `<goal>` naming the zone.
5. **The thread.** Each realm has one mystery that grows chapter by chapter. Chapter 1
   plants it, chapter 5 turns it, chapter 8 reveals the villain's face, chapter 10
   ends it. Every chapter ends with a hook to the next chapter's giver.
6. **No valkyries.** Midgard and Albion NPCs never carry instruments (lutes, drums,
   harps, flutes are Hibernian). Every NPC Director NPC wears role-fitting equipment.
7. **Rewards:** `<rewards experience="epic" money="M">` with M = 30 x minLevel^2
   copper (750 at 5 ... 75000 at 50). Chapter 10 also gives a unique realm keepsake
   cloak (inline `<items>` template, model chosen from docs/item-icons, no stats
   beyond what a level-50 quest cloak normally has).
8. **Placement:** every fixed spawn stands on open navmesh ground, at least 250 units
   from other realm NPCs and 120 from monsters (seed `lore-quests` "Check all").

## Albion - "The Pendragon Oath"

When Arthur founded the Round Table, every knight swore the Pendragon Oath at the
Stone of the Oath, and the oath bound the land to its king. Arthur is gone, Camlann
is a field of graves, and Albion has been held together since by the oaths the dead
swore. Now those oaths are being *unsworn* one by one: soldiers' bonds to Mithra,
the old Keltoi pacts, the Lady of the Lake's gift, the Avalonians' charter. Someone
is unpicking Albion stitch by stitch.

Recurring cast (NPC Director): **Brother Gildas**, a young chronicler of the Church
who keeps the account (moves between chapters as separate NPC ids). Villain:
**Morwen of the Unmade Word**, last apprentice of Morgana le Fay, who believes Albion
should never have been bound to a single crown and is undoing every oath Arthur's
reign rested on, so that the land will "choose again".

| # | L | Title | Where | Kind of play | Lore beat |
|---|---|---|---|---|---|
| 1 | 5 | The Herald Falls Silent | Cotswold, Camelot Hills | town investigation: herald, healer, mason, gate guard; kill Scum; listen to the cracked oath-token | the Pendragon Oath, Camelot's founding |
| 2 | 10 | The Legion Under the Hill | Tomb of Mithra | dungeon delve + moral choice (sacramentum to the Signifer, or honesta missio to Squire Galune) with branch | Rome in Britain, the cult of Mithra |
| 3 | 15 | Older Than Kings | Campacorentin Forest, Keltoi Fogou | ritual: offerings from kills, bound by the Caer Ulfwych smith, used in the fogou's first hall, a vision of the Keltoi | the Britons before Rome |
| 4 | 20 | What the Lake Gave | Llyn Barfog | vigil: timed hold at the shore against waves while the lake answers | the Lady of the Lake, Excalibur's return, the Gwartheg y Llyn |
| 5 | 25 | The Traitor's Ledger | Cornwall, mouth of the Catacombs of Cardova | pursuit: chain of informants, hunt Morwen's agent (turn: Morwen's name first read, in the ledger) | Mordred's faction after Camlann |
| 6 | 30 | The Glass Isle | Avalon Marsh | heist/recovery of the Avalonian charter from the ruins, ambush on the way out; Morwen revealed as Morgana's last pupil | Avalon, the Avalonian mages |
| 7 | 35 | The Drowned Court | Lyonesse (witnesses at Yarley's Farm, Cornwall) | disguise: wear the court's signet, answer the seneschal's questions | the sinking of Lyonesse |
| 8 | 40 | Camlann Remembered | Yarley's Farm and the high moor north-west of it (Cornwall, the river Camel tradition) / Cornwall Station | memory: ghosts replay the last battle in timed dialogue; defend Bedivere's shade; Morwen shows her face | Camlann, Bedivere and the sword |
| 9 | 45 | The Dragon's Witness | Dartmoor (Cornwall Station) | parley + trial: the dragon-kin keep the only unsworn account; deed, riddle, proving fight | Albion's dragon (Golestandt) |
| 10 | 50 | The Once and Future Oath | Salisbury Plains stones, Stonehenge Barrows, Camelot City | finale: lay Uther's shade to rest, confront Morwen at the stones, then re-swear the oath before Camelot's knights | the once and future king |

Implementation note (2026-11-12): chapters 5 and 7 swapped places against the first draft
because the world data forced it. Lyonesse has no friendly NPCs and its mobs are level
30-40, while Cornwall fits level 25. The arc is unchanged: the turn (Morwen's name first
heard) stays in chapter 5, now read in the traitor's ledger; Avalon in chapter 6 reveals
that she was Morgana's last pupil; the drowned court in chapter 7 sends her north to wake
the witnesses of Camlann.

Frontier move (2026-11-13): no quest content in Frontier zones, so chapter 8 left Forest Sauvage
and the Pennine Mountains. Camlann is now the Cornish field on the river Camel (Geoffrey of Monmouth's
placing): the moor between the two greater boogey camps north-west of Yarley's Farm. Byron and Brice
Yarley replace Sir Tilian and Earl Grael, Veteran Guardsman Esmond at Cornwall Station names Golestandt,
and Gildas takes the report at Cornwall Station (the chapter 9 giver).

## Midgard - "The Gnawing at the Root"

The Norns spin every life at the foot of Yggdrasil. In Mularn an old seeress wakes
screaming: the three Norns have stopped spinning, the threads of Midgard are fraying,
and the World-Tree's roots are being gnawed faster than Nidhogg alone could gnaw
them. Fimbulwinter, the winter before Ragnarok, is being called early. The trail runs
through every people of Midgard: Norseman, Dwarf, Troll and Kobold.

Recurring cast: **Seeress Asvor**, the volva who dreamt it, and **Hrafn**, her
one-eyed escort (old soldier, not a god in disguise but people keep asking).
Villain: **Hrimgerd Frost-Daughter**, a half-jotun runecaster who carves the
Fimbul-runes into the roots so the giants' winter comes and her mother's kin walk
free of the ice.

| # | L | Title | Where | Kind of play | Lore beat |
|---|---|---|---|---|---|
| 1 | 5 | The Volva Wakes | Mularn, Vale of Mularn (+ Vasudheim, East Svealand) | prophecy: hear the dream, gather the four peoples' elders' accounts (Dalikor Norse, Gnup Dwarf, Thrand Kobold, Gridash Troll), gnawed root from wood-eaters, read the Isa cut | the Norns, Yggdrasil, Ymir, Midgard's peoples |
| 2 | 10 | The Kobold Who Counted | Vasudheim (East Svealand) / vendo camps at Prugor's Domain, Vale of Mularn | recover the kobold rune-tally from Prugor; choice: return it to Erekith or bargain it to Hrafn (near-npc branch) | kobolds and the under-roads |
| 3 | 15 | The Spinner's Mockery | Fort Atla and the Seithkona Camp, Gotar | hunt the seithkonur and the arachite Black Rixtas who spin false fate-threads; cut the thread, a seer reads the frost-woman's knots | the Norns' weaving, seidr vs galdr |
| 4 | 20 | The Wolf-Age | Galplen / Mora Forest / Fort Askheim, Myrkwood Forest | tracking: Great Worg, Haglion, Baron Falwur in sequence, with a timed chase of the cult's runner (howls for help after 3 min) | Fenrir, Gleipnir and the wolf-age |
| 5 | 25 | Under the Skin | Skona Ravine, before the gates of Varulvhamn | disguise: equip a varulv pelt-mantle, answer Grey-Muzzle in pack-speech, take the courier's stave (turn: Hrimgerd named) | the Volsungs' wolf-skins, the Varulv curse |
| 6 | 30 | The Fire That Waits | Fort Veldon / lava flats of Muspelheim | hold: defend the warding stone through waves of fire-kin and Surt's Kindler while Asvor reads it | Muspelheim, Surtr |
| 7 | 35 | The Dark Elves' Price | Svartalf Merchant Town (Gotar) / Skona Ravine / Jordheim | negotiation with the svartalf smith, gather Gleipnir-like materials, a dwarf witnesses the forging of a rune-key | Brokkr and Eitri, Svartalfheim |
| 8 | 40 | The Iron Wood | Jordheim temple / the dark ore-forest of Malmohus, edge of the Iron Wood | three gothi on jotun blood, drakulv camps (Fenrir's brood), Hrimgerd's sending shows her face, her door-warden | the Iron Wood, Angrboda, Bergelmir |
| 9 | 45 | Troll-Law | Huginfel (West Svealand) / Spindelhalla / Runic Stone Formation, Malmohus | trial by troll custom: carry dead trolls' heart-stones home, answer the law-speaker's riddle, clear the Thing-stones; no holmgang | the trolls, the old stones, Alvissmal, skoggangr |
| 10 | 50 | Before the Gate of the Gods | Jordheim temple / the high ice of Raumarik, before Odin's Gate | finale: break three Fimbul-rune stones among the winterwolves, defeat Hrimgerd, Asvor gives her sight so the Norns spin again; keepsake cloak | the Voluspa, Tyr's pledge, Ragnarok deferred |

Midgard implementation notes (2026-11-11): the bible's dungeons are far above the chapter levels
in this world (Vendo Caverns 16-34, Spindelhalla 36-53, Varulvhamn 34-46, Iarnvidiur's Lair 46-75,
Trollheim 50-80, Raumarik 42+), so chapters 2, 3, 5, 7, 8 and 9 play at those places' overworld
approaches with real mobs in the right band. Recurring cast: Seeress Asvor (lore-mid-asvor-*) and
Hrafn (lore-mid-hrafn-*), one NPC id per location.

Frontier move (2026-11-13): no quest content may sit in Frontier (IsRvR) zones, so chapter 7 gathers in
Skona Ravine (timber cat, green orm, wolverine) instead of Yggdra Forest; chapter 8 plays in Malmohus
(patrolling drakulv, drakulv missionary; Asvor lore-mid-asvor-malmohus, sending and warden east of the
Drakulv Outpost) instead of Jamtland; chapter 9's dead trolls are the undead troll warriors of Spindelhalla
instead of Jamtland's fallen trolls; chapter 10 plays on the savage-winterwolf heights of Raumarik
(Asvor lore-mid-asvor-raumarik, three rune-stones, Hrimgerd) instead of Odin's Gate.

## Hibernia - "The Four Treasures"

The Tuatha De Danann came to Eire from four cities, Falias, Gorias, Findias and
Murias, and brought one treasure from each: the Stone of Fal that cries out under
the true king, the Spear of Lugh that never misses, the Sword of Nuada that none
escape, and the Cauldron of the Dagda from which no company goes unsatisfied. The
Tuatha withdrew into the hills and left the treasures' *echoes* bound into the land.
Someone is singing those echoes loose.

Recurring cast: **Ollamh Ciarnat**, a master-poet of the filidh who keeps the old
lays, and her apprentice **Daithi**. Villain: **Cethlenn the Younger**, a Fomorian
prophetess (named for Balor's wife) who wants the four echoes to wake Balor's eye in
the Fomorian deep, and her Siabra lord, **Fiachra of the Siabra**, who serves her for
a promise of the Sidhe-mounds.

| # | L | Title | Where | Kind of play | Lore beat |
|---|---|---|---|---|---|
| 1 | 5 | The Poet's Missing Verse | Mag Mell, Lough Derg | lore-gathering: the townsfolk each remember a line of a lay; assemble it and whisper it back | the Tuatha's arrival, the four cities |
| 2 | 10 | The Stone That Would Not Cry | Tir na mBeo (Lough Derg) / Sacred Druid Grove (Silvermine Mts.) | investigation: a false king's stone; question witnesses, unmask the impostor with Coirpre's satire (spawned foe) | Lia Fail, kingship, Bres and the first satire |
| 3 | 15 | Firbolg Hands | Sheevra Miner Valley (Silvermine Mts.) / Tir na mBeo | gather-and-forge: ore from sheevra miners, deliver to a Firbolg smith, forge an ogham-key | the Fir Bolg, Eire's older people |
| 4 | 20 | The Sea-Folk's Toll | Cliffs of Moher / Koalinth Caverns | negotiation with the koalinth; choice: pay the toll or fight | Manannan mac Lir, the sea |
| 5 | 25 | The Lost Tribe | Lough Gur / mouth of Treibh Caillte | disguise among the lost tribe (turn: Cethlenn named) | the lost tribe, exile |
| 6 | 30 | Night of the Siabra | Bog of Cullen (northwest ring) / Innis Carthaig | hold: guard a ring of stones through a timed night against Siabra waves | the Siabra, elves who turned |
| 7 | 35 | Spear of Lugh | Valley of Bri Leith (cores from glimmerlings, western Sheeroe Hills) | trial: three tests of Lugh's many skills (harp, forge, arms) | Lugh Samildanach, Mag Tuired |
| 8 | 40 | The Sword That None Escape | Druim Ligen (Connacht) / Tobryn's camp (Cliffs of Moher) | pursuit and ambush; Cethlenn revealed | Nuada of the silver hand |
| 9 | 45 | The Cauldron's Hunger | Shannon Estuary / Ward Ruins (Sheeroe Hills) | infiltration of Fiachra's camp under the Dagda's truce; recover the cauldron's echo | the Dagda, the Fomorians |
| 10 | 50 | The Eye That Must Not Open | Tir na Nog / Sacrificial Circle (Cursed Forest) | finale: Cethlenn before Balor's opening eye; the tathlum and the poet's last lay | Balor of the evil eye, Lugh's victory |

Setting notes (Hibernia): the Coruscating Mine (level 35+), Fomor City (52+) and Tur
Suil (49+) do not fit their chapters' levels, and Fomor City and Tur Suil are reached
only through the unpopulated Shrouded Isles region 181, so chapters 3, 9 and 10 use
the overworld sites above. No chapter uses a Frontier zone (Breifine, Mount Collory,
Cruachan Gorge, Emain Macha): chapter 8's riders flee west from Druim Ligen to the sea
at the Cliffs of Moher (Druid Tobryn), and every kill-by-name target (cluricaun trip,
luch catcher, glimmerling, vehement guardian, siabra seeker, glimmer ward) has no
Frontier spawns; chapter 10's camp guards are spawned Balorian Eye-Guards because the
camp's fomorian cyclens and wolfbeasts also spawn in Breifine.
