# Blackthorn GameLab

GameLab runs real server gameplay in a tiny headless world. It is the integration layer between small unit tests and the few checks that still need an actual DAoC client.

Use unit tests for isolated rules and branching logic. Add at least one fast GameLab test when a feature crosses real player, NPC, inventory, quest, timer, event, or packet-handler code. A client smoke test is still needed for visual rendering and client-only UI behavior.

## Run the sample

From `blackthorn-core`:

```powershell
dotnet run --project tools/Blackthorn.GameLab/Blackthorn.GameLab.Tool.csproj -- run scenarios/examples/npc-grants-item.json
```

The command exits `0` when every expectation passes, `1` for an expectation failure, `2` for invalid scenario JSON, and `3` for a harness/runtime failure. A detailed report is written below `artifacts/gamelab/<scenario>/<run-id>/report.json`. Use `--report <path>` to choose a stable report path.

Run the committed regression tests with:

```powershell
dotnet test Tests/IntegrationTests/Blackthorn.GameServer.IntegrationTests/Blackthorn.GameServer.IntegrationTests.csproj --filter FullyQualifiedName~Blackthorn.GameServer.IntegrationTests.Gameplay
```

## Write a C# gameplay test

```csharp
using GameLabWorld game = GameLab.Start(options => options
    .UseFastData()
    .WithSeed(12345));

DbItemTemplate relic = game.CreateItemTemplate("cool_relic", "Ancient Relic");
GameLabPlayer player = game.SpawnPlayer(builder => builder
    .Named("Tester")
    .InRealm(eRealm.Albion)
    .AsClass(eCharacterClass.Wizard)
    .AtLevel(10));
GameLabNpc npc = game.SpawnNpc(
    () => new RelicKeeper(relic),
    builder => builder.Named("Relic Keeper").Near(player));

GameLabActionResult action = game.Act(player).InteractWith(npc);
GameLabPlayerObservation observed = game.Observe(player);

Assert.True(action.Succeeded);
Assert.Contains(observed.Inventory, item => item.TemplateId == "cool_relic");
Assert.Contains(observed.Messages, message => message.Text.Contains("Ancient Relic"));
game.ShouldHaveNoErrors();
```

The ordinary test does not construct sockets, packet libraries, database globals, regions, object IDs, or inventories. `GameLabWorld` owns those details and restores global time, randomness, language, database, objects, and timers on disposal.

## Available actions and observations

The direct driver supports:

- `InteractWith(npc)`
- `WhisperTo(npc, text)`
- `GiveItemTo(npc, itemId)`
- `UseItem(itemId)`
- `CastSpellAt(player, spell, spellLine)`
- `MoveTo(position)`
- `ChooseDialog(response)`
- `AdvanceBy(duration)` and `RunUntilIdle(maximumDuration)`

`GameLabDriver.Packet` currently supports NPC interaction through `ObjectInteractRequestHandler`. Use it only for protocol wiring/range contracts; most gameplay tests should use the faster direct driver.

Player observations include authoritative inventory item properties, money, identity, position, vitals, class, quests, and active effects. They also include recorded client-facing messages, dialogs, inventory updates, spell effects, sounds, timer windows, target changes, and object create/update/remove/delete calls. NPC observations include identity, position, vitals, state, target, and brain type.

Every action stores before/after observations and a semantic delta in `game.Report`. Randomness is seeded, and manual time runs the same production service tick sequence without `Thread.Sleep`.

For chance-based combat tests, pass a controlled `Random` with `WithRandomSource(...)`, wound a player with `SetHealthPercent(...)`, and assert against the actual before/after vitals. GameLab loads default server properties and gives spawned players a real character class, so damage modifiers and production timers behave like the server rather than falling back to zero-valued test globals.

Manual scenarios use one game-loop worker by default for deterministic assertions. Performance and concurrency scenarios can call `WithGameLoopWorkers(count)` to exercise the production service barriers and parallel worker scheduler without starting the live timed loop.

## JSON scenario rules

The schema is strict: unknown fields, unknown actors/targets, missing item references, unsupported actions, and entries containing more than one action or expectation fail validation. The committed example is the canonical starting point.

Supported `when` entries are `interact`, `whisper`, `giveItem`, `useItem`, `move`, `chooseDialog`, `advanceBy`, and `runUntilIdle`. Supported `then` entries are `inventoryContains`, `messageContains`, `positionEquals`, and `noServerErrors`.

JSON scenarios are useful for agent exploration and diagnostic reports. A focused C# xUnit test remains the source of truth for a regression because it can instantiate the exact production feature type and make richer assertions.

## Current boundary

The fast in-memory profile and packet interaction contract are implemented. `UseMySqlData()` deliberately fails with `NotSupportedException`; it never silently falls back to fabricated data. MySQL/content-pack scenarios and packet adapters for movement/item transfer are future extensions and should be added only when those risks need coverage.
