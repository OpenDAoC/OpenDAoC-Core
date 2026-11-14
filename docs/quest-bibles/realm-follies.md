# Realm Follies (comedic quest lines, levels 5-50)

Three hand-written Quest Director chains, one per realm, ten chapters each, minLevel
5, 10, 15, 20, 25, 30, 35, 40, 45, 50 (maxLevel 50). They are the realms' *funny*
side story: warm, silly, character comedy, but the jokes sit on top of real realm lore
and never break it (no anachronisms, no modern slang, no fourth-wall jokes, nobody
says "quest" or "XP"). Think Pratchett or Monty Python's Holy Grail, played straight
by the characters.

Quest ids: `follies-alb-01` .. `follies-alb-10`, `follies-mid-01` .. `follies-mid-10`,
`follies-hib-01` .. `follies-hib-10`.
Folders (under `GameServer/blackthorn/director/`):
`quest/follies/{alb,mid,hib}/`, `npc/follies/{alb,mid,hib}/`, `object/follies/{alb,mid,hib}.object.xml`.
Chapters do not require the previous one: any chapter can be started from its own
`minLevel`. `nextQuestId` still points at chapter N+1 so finishing one leads on to the next.
No chapter may depend on an item from an earlier chapter without an optional step that
skips it (see follies-hib-10).

## Rules every chapter follows

1. **Comedy from character, lore kept straight.** Every chapter has one clear joke
   premise and pays it off at the end. Places, races, gods, monsters and history are
   the real DAoC / Arthurian / Norse / Irish ones and are named correctly.
2. **Existing NPCs first.** At least 60% of the people the player talks to are NPCs
   already standing in the world (DB `mob` rows, by Mob_ID) reached through
   quest-scoped `npc-behaviors`. Town guards, merchants, trainers, stable masters and
   named locals become witnesses, suspects and victims of the joke. Monsters killed are
   real world mobs (`kill target=".." match="name"`) of the chapter's level band in
   the chapter's zone. New NPC Director NPCs only for the recurring cast (1-2 per
   realm) and the odd creature with no world equivalent.
3. **Things to poke.** At least 5 chapters per realm have the player interact with
   physical props: Director objects (`*.object.xml`, `<interact-object target="id" />`)
   such as a suspicious barrel, a royal boot, a rune-stone with a typo, a cauldron.
   Each object has an `<examine>` line shown when clicked outside its step (keep it
   funny). Existing world objects (forges, campfires) may also be used by id.
4. **No repeated spine.** Each chapter uses a different kind of play (column below);
   mix at least three objective types per chapter, 4-8 steps. Every step has
   `<title>`, `<description>`, `<goal>` naming the zone.
5. **Travel with the levels.** Each chapter happens where a player of that level
   already hunts (home zones, then classic dungeons and high-level PvE zones). Never use a
   Frontier zone (`Zone.IsRvR`: the old frontiers, Darkness Falls, Thidranki and the RvR
   dungeons) for givers, NPCs, objects or kill targets; kill-by-name targets must not spawn
   in one at all.
6. **No valkyries.** Albion and Midgard NPCs never carry instruments (Hibernian only).
   Every NPC Director NPC wears role-fitting equipment.
7. **Rewards:** `<rewards experience="epic" money="M" realmPoints="0" bountyPoints="0">`
   with M = 30 x minLevel^2 copper. Chapter 10 also gives a unique joke keepsake
   (inline `<items>`, model picked from the item icon catalog).
8. **Placement:** fixed NPC spawns and objects stand on open ground near (but not on)
   existing NPCs; z copied from nearby mob rows.

## Albion - "The Late King's Effects"

The Royal Exchequer has noticed that nobody ever filed Inventory Schedule IX: the
personal effects of the late King Arthur. Under-Assessor **Ambrose Tallyworth** of
Cotswold, a fussy, sincere little clerk who has never left Camelot Hills, must account
for every item "on the Crown's books" before the audit. He sends the player to verify
Arthur's legendary belongings, all real Arthurian items, each in a ridiculous state:
Prydwen (Arthur's ship, now a keep that does not float), Cavall (Arthur's hound, whose
great-great-grandpups are wild in the hills), Carnwennan (the dagger), Rhongomyniad
(the spear), the Round Table's thirteenth chair, Merlin's overdue library books,
Excalibur ("on loan to a lake; the Exchequer does not recognise lakes as persons").
He grows braver chapter by chapter. Finale: the inventory balances except for one
line, "one (1) kingdom, condition: dented", and Ambrose signs it over to the player's
keeping. Keepsake: "Exchequer's Receipt for One Kingdom".

Albion zones (no Frontier content): 1-2 Camelot Hills, 3 Salisbury Plains,
4 Campacorentin Forest, 5 Cornwall, 6 Llyn Barfog (smith Olvryn Wynford, cyclops scouts),
7 Lyonesse, 8 Cornwall Station + Lyonesse (Vault Keeper Kalea Eldwig, Danaoin clerks),
9 City of Camelot + Dartmoor (granite giant stonecallers by Clud's Camp),
10 City of Camelot + Dartmoor.

## Midgard - "The Saga of Bjarki the Adequate"

Bjarki's mother has paid skald **Sigvor Half-Rhyme** for a saga about her son. Bjarki
(Mularn, perfectly ordinary, slightly afraid of geese) has done nothing saga-worthy.
Sigvor hires the player to do the deeds; she rhymes them into the saga with Bjarki's
name on them. The deeds grow from rescuing a goat to out-drinking a troll, outwitting
kobold engineers, tricking a jotun with a riddle and facing something from the old
tales. Lore: kobolds, dwarves, trolls, svartalfar, jotnar, Odin's ravens, the Thing,
Jordheim, Ragnarok talk. Bjarki grows a spine; in chapter 10 he insists on doing the
last deed himself, the player saves him, and the saga is renamed "The Saga of Bjarki's
Friend". Keepsake: "Sigvor's Half-Finished Saga".
Placement: no Frontier zones. Chapter 7's riddle jotun sits at the clay jotun camp in
Vanern Swamp (lore NPCs at Vindsaul Faste); chapter 9's Thing meets at Galplen in
Myrkwood (Vanah the skald trainer as lawspeaker, Hord, Sentry Gaaruun as plaintiff), and
the singers are dark seithkona initiates north of the Vanern Swamp Encampment.

## Hibernia - "A Satire Most Unkind"

In Hibernian lore a poet's satire can raise blisters on its target's face. File
**Grainne of the Sharp Tongue** wrote a satire on a stingy Luricaduane shoemaker; it
missed, and is now loose in Hibernia, landing on whoever is nearest (a guard grows
three blisters named Shame, Blemish and Disgrace; a merchant's prices start rhyming).
Grainne needs the player to chase the runaway verse across Hibernia, collecting the
things a counter-praise needs (honey of the sidhe, a siabra's honest word, a
Fomorian's tooth) and cleaning up each mess. Lore: filid and satire, the Tuatha de
Danann, the Fir Bolg, siabra, Fomorians, the sidhe mounds, geasa. Finale: the satire
lands on a Fomorian who takes it very personally. Keepsake: "Grainne's Retracted
Verse".
Late chapters stay out of the Frontiers: VII in the Valley of the Amadan (Connacht,
director "sensible touched ones"), IX a doorstop feud between Ita of the Cursed Forest
Encampment and Breeya the smith of Brynach (Valley of Bri Leith) plus director
tooth-sniffing fomorians in the Cursed Forest, X a director Balorson at the Cursed
Forest Fomorian camp.
