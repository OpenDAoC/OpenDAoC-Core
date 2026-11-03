# Original 1.65 Albion Church epic quest structure

Research date: 2026-08-31

## Conclusion

No. The original Albion Church epic sequence was **not** six repetitions of “kill a mob, recover an evidence item, use it, return.” Combat and quest-item hand-ins were common, but the sequence varied its play through letters, travel, conversations, collecting several trophies, a staged transformation, tactical supporting enemies, maps, a sealed box that the player was specifically told **not** to open, and an item handoff that triggered an encounter.

The current Quest Director XML reduces every level 7–30 Church chapter to the same four-step template:

1. whisper the same oath to Canon Aldous;
2. kill one target and receive a generically named evidence item;
3. use that evidence item;
4. return to Canon Aldous.

That pattern is a Blackthorn implementation shortcut, not a faithful recreation of the old quest logic.

## Evidence quality and scope

No patch-exact Mythic quest scripts or complete first-party walkthrough catalog were found. The most detailed surviving evidence is the mirrored Allakhazam/ZAM quest catalog and player-submitted walkthroughs. These are near-era community sources, not primary game data, and the pages warn that steps may vary. They are nevertheless mutually consistent, name concrete NPCs and objectives, and are partially corroborated by official Mythic patch-note text.

The local `TW_*.cs` implementations reproduce the same broad objective sequences. They are useful corroborating reconstructions, but they are not proof of the live 1.65 implementation.

## Quest-by-quest objective variety

| Level | Original quest | Surviving walkthrough structure | Mechanical character | Current XML |
|---:|---|---|---|---|
| 7 | `Traveler's Way — Church Aid` | Receive a Church letter from the trainer; deliver it to Captain Ryder in Humberton; find Cemmeth Budgwold by the Cotswold drawbridge; hunt River Sprites; collect and hand over three toes individually. | Courier introduction followed by repeated collection and turn-in. No evidence-use ritual. | Whisper Canon Aldous; kill Slith; use `Church Aid Evidence`; return. |
| 11 | `List of Denial` | Speak with Lady Winchell; find the traitorous guards who stole Camelot's battle plans near Castle Sauvage; defeat the linked guards and associated priest; recover the plans; return to Winchell; deliver them to Scribe Veral. | Investigation, linked combat, recovery, and two NPC handoffs. No evidence-use ritual. | Whisper Canon Aldous; kill the Goblin Lord; use `List of Denial Evidence`; return. |
| 15 | `Abolishment of Sacrifice` | Travel to Humberton and speak with Belef/the council; question guards around the twin towers; find Sacrificer Harish; defeat Harish and then the Shade of Harish produced by his transformation; report to Belef; carry the Humberton Tithe to the trainer. | Travel and questioning, staged two-form boss, then a delivery. | Whisper Canon Aldous; kill Glimbeak; use `Abolishment of Sacrifice Evidence`; return. |
| 20 | `Deserter Amano` | Speak with the trainer, then Lord Adribard; locate Amano near the ruined house outside Tepok's; fight an encounter in which Amano could mesmerize while goblin allies attacked/debuffed; kill Amano; report to Adribard; report to Magus Crystolos. | Multi-NPC pursuit and a tactical encounter with supporting enemies. No evidence item or use step. | Whisper Canon Aldous; kill a Druid Disenchanter; use `Deserter Amano Evidence`; return. |
| 25 | `Point of Reason` | Follow reports through Sir Benitt, the trainer, Sir Gwyn, the trainer again, and Sir/Sar Aldar; use a scout's map and testimony to locate Aricoer at a broken tower; kill Aricoer among undead; recover his sealed wizard's box; return it unopened. | Long investigation/courier chain, location deduction, boss with adds, and contraband hand-in. The walkthrough explicitly says not to open the box. | Whisper Canon Aldous; kill an elder beech; use `Point of Reason Evidence`; return. |
| 30 | `Chains of Death` | Consult Loremaster Alain about the bone figurine from Aricoer's box; return to the trainer; seek information around the realm, ultimately from Lord Adribard or Lady Lynn; approach Erich among giant skeletons; use dialogue and hand Erich the identifying figurine/blessed gift; its prayers destroy Erich; fight or survive the remaining skeletons; return to the trainer with the cloak. | Investigation followed by a deceptive delivery-triggered scene and combat aftermath. | Whisper Canon Aldous; kill Rangfar; use `Chains of Death Evidence`; return. |

## Design implications

The old quests were often mechanically simple by modern standards, and several still ended in killing a named enemy and returning an object. Their variety came from **context and sequencing**, not from six unrelated minigames. Each chapter changed at least one important verb, social connection, or encounter shape.

A faithful-but-better adaptation should preserve that variety while trimming needless riding:

- retain named NPC handoffs when they reveal a relationship or advance the mystery;
- turn Harish into a visible two-stage encounter;
- make Amano's allies tactically meaningful;
- let the player follow the map/testimony trail to Aricoer and return the sealed box unopened;
- make the Erich confrontation trigger through dialogue or item delivery rather than an ordinary kill objective;
- use evidence only where examining evidence is narratively meaningful, not as the universal quest skeleton.

## Friar classification note

In the old system, the Church track was for Clerics and Paladins. Friars belonged to the Defenders of Albion track, whose level-7 quest was `Traveler's Way — Dwarf Raid`. Routing Friars through the Church line can be an intentional Blackthorn redesign, but it should not be described as the original Friar epic sequence.

## Sources

### Near-era walkthrough evidence

- [Traveler's Way — Church Aid, mirrored Allakhazam/ZAM walkthrough](https://www.chadwickgjohnson.com/data/20130711111720/index.html)
- [List of Denial, mirrored Allakhazam/ZAM walkthrough](https://www.chadwickgjohnson.com/data/20130711111802/index.html)
- [Abolishment of Sacrifice, mirrored Allakhazam/ZAM walkthrough](https://www.chadwickgjohnson.com/data/20130711111837/index.html)
- [Deserter Amano, mirrored Allakhazam/ZAM walkthrough](https://www.chadwickgjohnson.com/data/20130711111855/index.html)
- [Point of Reason, mirrored Allakhazam/ZAM walkthrough](https://www.chadwickgjohnson.com/data/20130711111918/index.html)
- [Chains of Death, mirrored Allakhazam/ZAM walkthrough](https://www.chadwickgjohnson.com/data/20130711111936/index.html)
- [Archived Allakhazam epic index](https://web.archive.org/web/20060826233329/http://camelot.allakhazam.com/Epic_List2.html)

### Official-text corroboration

- [Version 1.46 test notes: Sacrificer Harish spawn adjustment](https://www.levelattack.de/daoc/daoc_news/testpatch146_trans.html)
- [Version 1.47b test notes: `Abolishment of Sacrifice` and Lady Nimue placement](https://www.levelattack.de/daoc/daoc_news/testpatch147b.html)
- [Version 1.37c notes: recovery fixes for the Church epic subquests and Harish encounter difficulty](https://www.levelattack.de/daoc/daoc_news/patch137c.html)

### Local reconstruction and current implementation

- `GameServer/blackthorn/quests/Epic Quests/Albion/Cleric and Paladin/TW_ChurchAid.cs`
- `GameServer/blackthorn/quests/Epic Quests/Albion/Cleric and Paladin/TW_ListOfDenial.cs`
- `GameServer/blackthorn/quests/Epic Quests/Albion/Cleric and Paladin/TW_AbolishmentOfSacrifice.cs`
- `GameServer/blackthorn/quests/Epic Quests/Albion/Cleric and Paladin/TW_DeserterAmano.cs`
- `GameServer/blackthorn/quests/Epic Quests/Albion/Cleric and Paladin/TW_PointOfReason.cs`
- `GameServer/blackthorn/quests/Epic Quests/Albion/Cleric and Paladin/TW_ChainsOfDeath.cs`
- `GameServer/blackthorn/director/quest/epic/prologue/albion/albion-church-epic-*.quest.xml`
