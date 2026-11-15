# The Realm Chronicles (lore quest lines, levels 5-50)

Three hand-written Quest Director chains, one per realm, ten chapters each, minLevel
5, 10, 15, 20, 25, 30, 35, 40, 45, 50. Each chapter is a multi-step quest (5-9 steps)
whose purpose is to teach the realm's real history while the player levels through
it. They are the "main story" of each realm: serious in tone, never jokey, never
generic fetch filler.

Quest ids: `lore-alb-01` .. `lore-alb-10`, `lore-mid-01` .. `lore-mid-10`,
`lore-hib-01` .. `lore-hib-10`. Folders: `director/quest/lore-{alb,mid,hib}`,
`director/npc/lore-{alb,mid,hib}`. Chapters do not require the previous one;
any chapter can be started from its own `minLevel`.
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
7. **Rewards:** `<rewards experience="auto" money="auto">` (priced from the steps at minLevel by QuestDirectorRewardCalculator)
   copper (750 at 5 ... 75000 at 50). Chapter 10 also offers a choice of four realm keepsake
   cloaks (`choice="true"`, inline `<items>` with `<stats>`, model chosen from docs/item-icons):
   all share Con 30 and two 4% resists (utility 56), and the second stat is Acuity, Strength, Dexterity or
   Quickness 30, so every class has one worth wearing.
   Every other chapter (and every Local Tale) offers one jewellery piece (ring, bracer, necklace,
   belt or jewel, rotating through the chain) in four versions to choose from: Con + Acuity,
   Strength, Dexterity or Quickness plus one resist, sized so the item utility (stats 2/3, resists 2 per point,
   as ItemUtilityCalculator) is between 0.9 and 1.2 x quest level, aiming at 1.05 x. Every item has its own name.
   Ids are `<quest_id>_reward_{acu,str,dex,qui}`, models from docs/item-icons
   (rings and jewels coloured by stat: blue Acuity, red Strength, green Dexterity, yellow Quickness).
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
who keeps the account. He meets the player in person only in Cotswold (chapter 1), then
works from the library at Camelot and steers the hunt by letter. Each later chapter's
giver is one of his contacts, holding his letter and sending the player's report back by
rider: Brother Aldwyn, lamp-keeper at the Tomb of Mithra door and his old novice-master
(ch2, new); Brother Eurius, healer of Caer Ulfwych (ch3, existing); Heledd ferch Gwyn,
keeper of the Llyn Barfog lake shrine (ch4, new); Father Petroc of the wayside chapel
north-west of Cornwall Station (ch5, new); Sister Lilly, healer of Caer Witrin (ch6,
existing); Byron Yarley (ch7, existing); Sir Elidyr, keeper of the roll of Camlann's
dead, at Cornwall Station (ch8, new); Commander Hayward (ch9, existing); Sister Wenna of Amesbury, west of
the Giants' Dance (ch10, new). Villain:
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
| 8 | 40 | Camlann Remembered | west Cornwall, the moor north of Yarley's Farm (contacts at Cornwall Station) | memory: ghosts replay the last battle in timed dialogue; defend Bedivere's shade; Morwen shows her face | Camlann, Bedivere and the sword |
| 9 | 45 | The Dragon's Witness | Dartmoor (Cornwall Station) | parley + trial: the dragon-kin keep the only unsworn account; deed, riddle, proving fight | Albion's dragon (Golestandt) |
| 10 | 50 | The Once and Future Oath | Salisbury Plains stones, Stonehenge Barrows, Camelot City | finale: lay Uther's shade to rest, confront Morwen at the stones, then re-swear the oath before Camelot's knights | the once and future king |

Implementation note (2026-11-12): chapters 5 and 7 swapped places against the first draft
because the world data forced it. Lyonesse has no friendly NPCs and its mobs are level
30-40, while Cornwall fits level 25. The arc is unchanged: the turn (Morwen's name first
heard) stays in chapter 5, now read in the traitor's ledger; Avalon in chapter 6 reveals
that she was Morgana's last pupil; the drowned court in chapter 7 sends her north to wake
the witnesses of Camlann.

Implementation note (2026-11-13): no quest content may stand in a frontier (RvR) zone, so
chapter 8 left Forest Sauvage / the Pennine Mountains for west Cornwall, following the
Cornish tradition that Camlann was fought by the River Camel. Morwen's drowned riders go
north from Yarley's Farm onto the moor; Edern (weapon merchant), the Minstrel of Albion and
Jack Landrey (armour merchant) at Cornwall Station replace the frontier contacts; the kill
target is the greater boogey (Cornwall only, level 35-41) instead of the hollow man.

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
| 6 | 30 | The Fire That Waits | Fort Veldon / lava flats of Muspelheim | hold: defend the warding stone through waves of fire-kin and Surt's Kindler while Eldrid Stone-Singer reads it | Muspelheim, Surtr |
| 7 | 35 | The Dark Elves' Price | Svartalf Merchant Town (Gotar) / western Skona Ravine / Jordheim | negotiation with the svartalf smith, gather Gleipnir-like materials (cat's pads, orm's breath, wolverine's sinews), a dwarf witnesses the forging of a rune-key | Brokkr and Eitri, Svartalfheim |
| 8 | 40 | The Iron Wood | Jordheim temple / Vanern Swamp, where the Iron Wood's roots come up among the clay jotuns | three gothi on jotun blood, clay jotun and dark seithkona camps, Hrimgerd's sending shows her face, her door-warden | the Iron Wood, Angrboda, Bergelmir |
| 9 | 45 | Troll-Law | Huginfel (West Svealand) / svartalf cairn-robbers and the Runic Stone Formation, Malmohus | trial by troll custom: win back fallen trolls' heart-stones and carry them home, answer the law-speaker's riddle, clear the Thing-stones; no holmgang | the trolls, the old stones, Alvissmal, skoggangr |
| 10 | 50 | Before the Gate of the Gods | Jordheim temple / the winterwolves' high ground in Raumarik, under the shadow of Valgrind | finale: break three Fimbul-rune stones, defeat Hrimgerd, Asvor gives her sight from Mularn so the Norns spin again; keepsake cloak | the Voluspa, Tyr's pledge, Ragnarok deferred |

Midgard implementation notes (2026-11-11): the bible's dungeons are far above the chapter levels
in this world (Vendo Caverns 16-34, Spindelhalla 36-53, Varulvhamn 34-46, Iarnvidiur's Lair 46-75,
Trollheim 50-80, Raumarik 42+), so chapters 2, 3, 5, 7, 8 and 9 play at those places' overworld
approaches with real mobs in the right band.

Midgard implementation note (2026-11-13): no quest content may stand in a frontier (RvR) zone
(Uppland, Yggdra Forest, Jamtland Mountains, Odin's Gate), and no kill-by-name target may have a
single spawn there. Chapter 7 gathers from timber cats, green orms and wolverines in western Skona
Ravine instead of Yggdra Forest; chapter 8 moves from Jamtland to Vanern Swamp (Thjodolf at the
Vanern Swamp Encampment, clay jotuns and dark seithkona initiates for the fenrir camps, sending
and warden south-west of the clay jotun camp); chapter 9's heart-stones are taken back from
svartalf infiltrators in north-eastern Malmohus instead of fallen trolls in Jamtland; chapter 10's
"Gate" is Valgrind of the poems, whose shadow falls on the savage winterwolves' high ground west of
the red daggers' camp in Raumarik, instead of the Odin's Gate frontier zone.

Asvor and Hrafn appear in person only in Mularn (chapter 1); everywhere else they act by raven
and rune-stick through people of their own: Bersi Kolsson, Hrafn's shield-brother at Prugor's
vendo camp (ch2); Volva Thordis, Asvor's former apprentice outside Fort Atla (ch3 giver); Ulfar
Hrafnsson, Hrafn's son in the Galplen watch (ch4 giver); Eldrid Stone-Singer, hereditary keeper
of the Muspelheim warding stone (ch6); Thjodolf the Skald of the Vanern Swamp Encampment, who
reads Asvor's rune-sticks (ch8 giver); Volva Gunnvor, Asvor's foster-daughter, who carries her
staff to Raumarik while Asvor pays her sight from her high seat in Mularn (ch10). All six are new
NPCs.

## Hibernia - "The Four Treasures"

The Tuatha De Danann came to Eire from four cities, Falias, Gorias, Findias and
Murias, and brought one treasure from each: the Stone of Fal that cries out under
the true king, the Spear of Lugh that never misses, the Sword of Nuada that none
escape, and the Cauldron of the Dagda from which no company goes unsatisfied. The
Tuatha withdrew into the hills and left the treasures' *echoes* bound into the land.
Someone is singing those echoes loose.

Recurring cast: **Ollamh Ciarnat**, a master-poet of the filidh who keeps the old
lays, and her apprentice **Daithi**. Ciarnat never leaves Mag Mell (her voice there
holds every echo already bound) and Daithi stays in Tir na mBeo; their word reaches the
field by staves and letters carried by **Eimhin**, Ciarnat's youngest pupil (never
spawned; he is the boy Cethlenn takes in chapters 9-10). The people the player meets:
Druid Tobryn at Manannan's shrine (ch4, existing); Fearghal, drover of the Lough Gur
lake-roads and Daithi's cousin (ch5, new); Fili Sadhbh of Ciarnat's school at the Bog of
Cullen ring (ch6, new); Ailidh, keeper of Midir's tales in Bri Leith (ch7, existing);
Guardian Selta at Druim Ligen (ch8, existing); Briugu Lorcan, hosteller of the Sheeroe
road (ch9, new); Fili Aodhan, Ciarnat's eldest pupil, who sings the last lay in the
Cursed Forest (ch10, new). Villain: **Cethlenn the Younger**, a Fomorian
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
| 7 | 35 | Spear of Lugh | Valley of Bri Leith | trial: three tests of Lugh's many skills (harp, forge, arms) | Lugh Samildanach, Mag Tuired |
| 8 | 40 | The Sword That None Escape | Druim Ligen / Tidal Sheerie Cove / Parthanan Farm (Connacht) | pursuit and ambush; Cethlenn revealed | Nuada of the silver hand |
| 9 | 45 | The Cauldron's Hunger | Shannon Estuary / Ward Ruins (Sheeroe Hills) | infiltration of Fiachra's camp under the Dagda's truce; recover the cauldron's echo | the Dagda, the Fomorians |
| 10 | 50 | The Eye That Must Not Open | Tir na Nog / Sacrificial Circle (Cursed Forest) | finale: Cethlenn before Balor's opening eye; the tathlum and the poet's last lay | Balor of the evil eye, Lugh's victory |

Setting notes (Hibernia): the Coruscating Mine (level 35+), Fomor City (52+) and Tur
Suil (49+) do not fit their chapters' levels, and Fomor City and Tur Suil are reached
only through the unpopulated Shrouded Isles region 181, so chapters 3, 9 and 10 use
the overworld sites above.

Hibernia implementation note (2026-11-13): no quest content may stand in a frontier (RvR) zone
(Mount Collory, Cruachan Gorge, Breifine, Emain Macha), and no kill-by-name target may have a
single spawn in any frontier zone. Chapter 8 no longer crosses into Breifine: the riders turn
west from Druim Ligen past Tidal Sheerie Cove (elder tidal sheeries instead of bananach) to
Parthanan Farm in western Connacht, where the House Findias Speaker (his house named for the
Sword's city) replaces Dun Bolg's Warden and the Sword-Thieves wait in the hollow north-west of
the farm. Kill targets swapped for the same reason: chapter 2's bought druids became cluricaun
trips at the same grove, chapter 5's lugradan hides became luch catcher (wildcat) pelts east of
the Treibh Caillte entrance, chapter 7's forge test quenches the spearhead in ollipheist gall
from the south-western Shannon Estuary (Lugh's spear had to be kept steeped in venom) instead of
empyrean cores, and chapter 10's approach to the Sacrificial Circle is held by forest poachers
and levian-al instead of fomorian cyclens and wolfbeasts.
