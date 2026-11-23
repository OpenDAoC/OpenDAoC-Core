# Monster bodies

When a monster dies, players nearby who have not discovered its species in their
bestiary (`/bestiary`, `GameServer/blackthorn/services/Bestiary.cs`) see its body stay on
the ground for `monster_corpse_duration` seconds (server property, default 120, never
longer than its respawn). It has a pulsing white glow around it, so players go up to it.
Hovering it shows a shovel cursor; right-clicking it (or `/dig`
with it targeted) digs through it like `/dig` after the kill (the possible-loot window;
nothing is handed out) and adds the species to the bestiary. Digging is the only way a
species is discovered. That body, and any other of the species in sight, then sinks for
that player; everyone else still sees it.

## How it works

The stock client lays a monster down only when the server removes it as dead
(0xA2 RemoveObject, type 0). `FUN_004317fa` then turns the NPC (object kind 2)
into a client-only corpse: kind 7, server id (+0x1a48) zeroed, timer +0x1838 at
20000 ms. In its last 3 s it sinks into the ground and is removed at 0. A corpse
can't be interacted with, and the client's id lookup `0x41174d` skips kinds 4 and 7.

Server (`GameServer/blackthorn/npcs/MonsterCorpse.cs`):

- On a monster's death, `GameNPC.ProcessDeath` spawns a `MonsterCorpse` before the monster
  leaves the world, if the monster is one the bestiary records (`Bestiary.IsEligible`) and
  a real player in sight has not discovered it. It is a brainless dead NPC with the same
  model, size, gear and name. The monster itself dies, drops loot and respawns as before.
- `MonsterCorpse.IsVisibleTo` hides the body from players who have the species (or dug
  it), so it is only ever created for the others. The monster's `"BTNR"` goes only to
  players who see the body; the rest get the stock death.
- Every time the body is created for a player (`ClientService.CreateNpcForPlayerInternal`,
  after its equipment), it is removed as dead at once with the marker `"BTNC"` +
  seconds left (u16 big-endian) after id and type (`PacketLib168.SendObjectRemove`).
  Its final removal carries `"BTNC"` + 0. The monster's own removal carries `"BTNR"`.
  `"BTNC"` also carries, after the seconds, the id of the dying monster (u16 big-endian)
  while that monster is still in the world, which is only at the moment of death; later
  arrivals get 0.
- Bodies get no 0xA1 position updates, and 0xBE create requests for them are
  ignored. The client could not find them by id, so it would otherwise ask for the
  NPC again and the body would fall again.
- `Interact` = `DigCommandHandler.StartDig` with the monster's loot list (within 500,
  /dig's range). It skips GameNPC/GameObject.Interact so quests and scripts that
  listen for the monster's name never see the body.
- After a successful dig the species goes into the bestiary (`Bestiary.Discover`) and the
  body sinks for that player only (`MonsterCorpse.SinkFor`: a `"BTNC"` + 0 removal to
  them), as does every other body of the species in their sight (`SinkAllFor`).
  Everyone else keeps seeing them until they decay.

Client (`include/btmod/monster_corpse.h`, `src/btmod/monster_corpse_win.cpp`, export
`BtuiStartMonsterCorpses`, always on; `BT_LAUNCHER_DISABLE_MONSTER_CORPSES=1` turns it off):

| Hook                   | Address                         | What                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                      |
| ---------------------- | ------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `RemoveObjectCall`     | call 0x4109f3 -> 0x4169f1       | reads the marker (packet length at the dispatcher's `[ebp+0x18]`). `BTNC` + s with the dying monster's id, and this client has that monster with a figure: the body is deleted at once and the monster's own corpse is adopted when its `BTNR` comes, so the death plays once. A real killing blow starts the monster's death about 2.5 s before the server removes it; laying a separate body down then made it fall a second time. `BTNC` + s otherwise: `CorpseFromNpc` without the death sound, then the id goes back on the corpse and the corpse is tracked. `BTNC` + 0: sink now. `BTNR`: stock removal (death sound, its own corpse). With an adoption waiting, that corpse gets the body's id and time; otherwise it is deleted, because the body already lies in the same spot (older servers). |
| `ObjectTick`           | 0x432c60                        | per object per frame: tops the timer back up (to 18000 when under 11000) until the time is up, then lets it run out. Lays down bodies that arrived before their figure existed (zone loading).                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                            |
| `ObjectLoopCall`       | call 0x443715 -> 0x42fcce       | once per world frame, before the objects update: every 50 ms it picks under the mouse (`WorldPick` 0x465fbd) and swaps the arrow for a shovel. The pick needs the window under the mouse to be the game, and no UI window in the way (`0x47fb2f`). Called from inside the object loop it gave a different answer every time. Windows' own arrow (left after the mouse was over another window) counts as the normal pointer.                                                                                                                                                                                                                                                                                                                                                                              |
| white glow             | `d3d_queue::SetFigureHighlight` | the D3D worker's figure draw hooks (0x664440 skinned, 0x6641e0 rigid) flag the solid draws of kept, unsunk bodies' figures; on the device thread, right before each, the same draw goes out 24 more times (3 rings of 8 directions, 2 to 6.5 px) with c0-c3 shifted in clip space, in additive white (ps_2_0, colour in c31), no depth write and a small depth bias toward the camera; the body then draws over the inside, leaving a rim. States go back through a state block of just those states (the device is pure; released before a reset). Needs the D3D worker (Stats panel or weather on); without it a body has no glow. Growing the figure about its centre did not work: the game's bound is the standing figure's, so the rim only showed under the body.                                  |
| `NpcCreatePacket`      | 0x414159                        | a new create for a tracked id deletes the old corpse first.                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                               |
| `RightClickPlayerKind` | 0x43c15e                        | the right-click path that selects and interacts with players (kind 0) also takes kind 7 corpses that carry an id.                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                         |

Stock clients ignore the extra bytes. They show the usual 20 s corpse, and the
body falls again when they come back into range.
