using System.Text.Json;
using System.Text.Json.Serialization;
using Blackthorn.GameLab;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.GameLab.Tool;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public static int Main(string[] args)
    {
        if (args.Length < 2 || !string.Equals(args[0], "run", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("Usage: dotnet run --project tools/Blackthorn.GameLab -- run <scenario.json> [--report <report.json>]");
            return 2;
        }

        string invocationDirectory = Directory.GetCurrentDirectory();
        string scenarioPath = Path.GetFullPath(args[1], invocationDirectory);
        string? requestedReportPath = ReadOption(args, "--report");

        try
        {
            GameLabScenario scenario = LoadScenario(scenarioPath);
            using GameLabWorld game = GameLab.Start(options => options.UseFastData().WithSeed(scenario.Seed));
            Dictionary<string, DbItemTemplate> items = scenario.Given.Items.ToDictionary(
                item => item.Id,
                item => game.CreateItemTemplate(item.Id, item.Name),
                StringComparer.Ordinal);

            GameLabPlayer player = game.SpawnPlayer(new GameLabPlayerSpec(
                scenario.Given.Player.Name,
                ParseRealm(scenario.Given.Player.Realm),
                scenario.Given.Player.Level));
            foreach (string itemId in scenario.Given.Player.Items)
                game.GiveItem(player, ResolveItem(items, itemId));

            GameLabNpc npc = game.SpawnNpc(
                () => CreateNpc(scenario.Given.Npc, items),
                scenario.Given.Npc.Name,
                near: player);

            ExecuteSteps(game, scenario, player, npc);
            List<string> failures = EvaluateExpectations(game, scenario, player);
            bool succeeded = failures.Count == 0;
            string reportPath = requestedReportPath is null
                ? BuildDefaultReportPath(invocationDirectory, scenario.Name, game.Report.RunId)
                : Path.GetFullPath(requestedReportPath, invocationDirectory);
            Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
            File.WriteAllText(reportPath, JsonSerializer.Serialize(
                new GameLabScenarioReport(scenario.Name, succeeded, failures, scenario.Then, game.Observe(player), game.Report),
                JsonOptions));

            Console.WriteLine(succeeded ? $"PASS {scenario.Name}" : $"FAIL {scenario.Name}: {string.Join("; ", failures)}");
            Console.WriteLine($"Report: {reportPath}");
            return succeeded ? 0 : 1;
        }
        catch (JsonException exception)
        {
            Console.Error.WriteLine($"Invalid scenario: {exception.Message}");
            return 2;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"GameLab runtime error: {exception}");
            return 3;
        }
    }

    private static void ExecuteSteps(GameLabWorld game, GameLabScenario scenario, GameLabPlayer player, GameLabNpc npc)
    {
        foreach (GameLabStep step in scenario.When)
        {
            step.Validate();
            if (step.Interact is not null)
            {
                ValidateActorAndTarget(step.Interact.Actor, step.Interact.Target, scenario);
                game.Act(player, ParseDriver(step.Interact.Driver)).InteractWith(npc);
            }
            else if (step.Whisper is not null)
            {
                ValidateActorAndTarget(step.Whisper.Actor, step.Whisper.Target, scenario);
                game.Act(player).WhisperTo(npc, step.Whisper.Text);
            }
            else if (step.GiveItem is not null)
            {
                ValidateActorAndTarget(step.GiveItem.Actor, step.GiveItem.Target, scenario);
                game.Act(player).GiveItemTo(npc, step.GiveItem.ItemId);
            }
            else if (step.UseItem is not null)
            {
                ValidateActor(step.UseItem.Actor, scenario);
                game.Act(player).UseItem(step.UseItem.ItemId);
            }
            else if (step.Move is not null)
            {
                ValidateActor(step.Move.Actor, scenario);
                game.Act(player).MoveTo(step.Move.Position.ToPosition());
            }
            else if (step.ChooseDialog is not null)
            {
                ValidateActor(step.ChooseDialog.Actor, scenario);
                game.Act(player).ChooseDialog(step.ChooseDialog.Response);
            }
            else if (step.AdvanceBy is not null)
            {
                game.AdvanceBy(TimeSpan.FromMilliseconds(step.AdvanceBy.Milliseconds));
            }
            else if (step.RunUntilIdle is not null)
            {
                game.RunUntilIdle(TimeSpan.FromMilliseconds(step.RunUntilIdle.MaximumMilliseconds));
            }
        }
    }

    private static List<string> EvaluateExpectations(GameLabWorld game, GameLabScenario scenario, GameLabPlayer player)
    {
        GameLabPlayerObservation observation = game.Observe(player);
        var failures = new List<string>();

        foreach (GameLabExpectation expectation in scenario.Then)
        {
            expectation.Validate();
            if (expectation.InventoryContains is not null)
            {
                ValidateActor(expectation.InventoryContains.Player, scenario);
                int actual = observation.Inventory
                    .Where(item => string.Equals(item.TemplateId, expectation.InventoryContains.ItemId, StringComparison.Ordinal))
                    .Sum(item => item.Count);
                if (actual != expectation.InventoryContains.Count)
                    failures.Add($"expected {expectation.InventoryContains.Count}x '{expectation.InventoryContains.ItemId}' in {player.Value.Name}'s backpack, found {actual}");
            }
            else if (expectation.MessageContains is not null)
            {
                ValidateActor(expectation.MessageContains.Player, scenario);
                if (!observation.Messages.Any(message => message.Text.Contains(expectation.MessageContains.Text, StringComparison.OrdinalIgnoreCase)))
                    failures.Add($"expected a message containing '{expectation.MessageContains.Text}'");
            }
            else if (expectation.PositionEquals is not null)
            {
                ValidateActor(expectation.PositionEquals.Player, scenario);
                if (observation.Position != expectation.PositionEquals.Position.ToPosition())
                    failures.Add($"expected position {expectation.PositionEquals.Position}, found {observation.Position}");
            }
            else if (expectation.NoServerErrors is not null && game.Report.Errors.Count > 0)
            {
                failures.Add($"expected no server errors, captured {game.Report.Errors.Count}");
            }
        }

        return failures;
    }

    private static GameNPC CreateNpc(GameLabNpcDefinition definition, IReadOnlyDictionary<string, DbItemTemplate> items)
    {
        if (string.Equals(definition.Type, "ItemRewardNpc", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(definition.RewardItemId))
                throw new JsonException("An ItemRewardNpc requires 'rewardItemId'.");
            return new ItemRewardNpc(ResolveItem(items, definition.RewardItemId));
        }

        Type? npcType = typeof(GameNPC).Assembly.GetTypes().FirstOrDefault(type =>
            typeof(GameNPC).IsAssignableFrom(type)
            && !type.IsAbstract
            && (string.Equals(type.FullName, definition.Type, StringComparison.Ordinal)
                || string.Equals(type.Name, definition.Type, StringComparison.Ordinal)));
        if (npcType is null)
            throw new JsonException($"NPC type '{definition.Type}' was not found in GameServer.");
        if (npcType.GetConstructor(Type.EmptyTypes) is null)
            throw new JsonException($"NPC type '{definition.Type}' must have a public parameterless constructor for JSON scenarios.");
        return (GameNPC)Activator.CreateInstance(npcType)!;
    }

    private static DbItemTemplate ResolveItem(IReadOnlyDictionary<string, DbItemTemplate> items, string itemId) =>
        items.TryGetValue(itemId, out DbItemTemplate? item)
            ? item
            : throw new JsonException($"Item '{itemId}' was not defined in given.items.");

    private static GameLabScenario LoadScenario(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("GameLab scenario was not found.", path);
        GameLabScenario? scenario = JsonSerializer.Deserialize<GameLabScenario>(File.ReadAllText(path), JsonOptions);
        if (scenario is null)
            throw new JsonException("The scenario document was empty.");
        scenario.Validate();
        return scenario;
    }

    private static eRealm ParseRealm(string realm) => Enum.TryParse(realm, true, out eRealm parsed)
        ? parsed
        : throw new JsonException($"Unknown realm '{realm}'.");

    private static GameLabDriver ParseDriver(string driver) => Enum.TryParse(driver, true, out GameLabDriver parsed)
        ? parsed
        : throw new JsonException($"Unknown gameplay driver '{driver}'.");

    private static void ValidateActor(string actor, GameLabScenario scenario)
    {
        if (!string.Equals(actor, scenario.Given.Player.Name, StringComparison.Ordinal))
            throw new JsonException($"Unknown actor/player '{actor}'.");
    }

    private static void ValidateActorAndTarget(string actor, string target, GameLabScenario scenario)
    {
        ValidateActor(actor, scenario);
        if (!string.Equals(target, scenario.Given.Npc.Name, StringComparison.Ordinal))
            throw new JsonException($"Unknown target/NPC '{target}'.");
    }

    private static string BuildDefaultReportPath(string rootDirectory, string scenarioName, string runId)
    {
        string slug = new string(scenarioName.ToLowerInvariant()
            .Select(character => char.IsLetterOrDigit(character) ? character : '-')
            .ToArray()).Trim('-');
        return Path.GetFullPath(Path.Combine("artifacts", "gamelab", slug, runId, "report.json"), rootDirectory);
    }

    private static string? ReadOption(string[] args, string option)
    {
        for (int index = 2; index < args.Length; index++)
        {
            if (!string.Equals(args[index], option, StringComparison.OrdinalIgnoreCase))
                continue;
            if (index + 1 >= args.Length)
                throw new ArgumentException($"{option} requires a value.");
            return args[index + 1];
        }
        return null;
    }

    private sealed class ItemRewardNpc(DbItemTemplate reward) : GameNPC
    {
        public override bool Interact(GamePlayer player) =>
            base.Interact(player) && player.ReceiveItem(this, GameInventoryItem.Create(reward));
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record GameLabScenario(string Name, int Seed, GameLabGiven Given, IReadOnlyList<GameLabStep> When, IReadOnlyList<GameLabExpectation> Then)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name))
            throw new JsonException("Scenario 'name' is required.");
        if (Given?.Player is null || Given.Npc is null || Given.Items is null)
            throw new JsonException("Scenario 'given' must define player, npc, and items.");
        Given.Validate();
        if (When is null || When.Count == 0)
            throw new JsonException("Scenario 'when' must contain at least one action.");
        if (Then is null || Then.Count == 0)
            throw new JsonException("Scenario 'then' must contain at least one expectation.");
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record GameLabGiven(GameLabPlayerDefinition Player, GameLabNpcDefinition Npc, IReadOnlyList<GameLabItemDefinition> Items)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Player.Name))
            throw new JsonException("The player name is required.");
        if (Player.Level is < 1 or > 50)
            throw new JsonException("The player level must be between 1 and 50.");
        if (string.IsNullOrWhiteSpace(Npc.Name) || string.IsNullOrWhiteSpace(Npc.Type))
            throw new JsonException("The NPC type and name are required.");
        if (Items.Any(item => string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.Name)))
            throw new JsonException("Every item requires an id and name.");
        if (Items.GroupBy(item => item.Id, StringComparer.Ordinal).Any(group => group.Count() > 1))
            throw new JsonException("Item ids must be unique.");
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record GameLabPlayerDefinition(string Name, string Realm = "Albion", byte Level = 10, IReadOnlyList<string>? InitialItems = null)
{
    public IReadOnlyList<string> Items => InitialItems ?? [];
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record GameLabNpcDefinition(string Type, string Name, string? RewardItemId = null);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record GameLabItemDefinition(string Id, string Name);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record GameLabStep(
    ActorTargetDriver? Interact = null,
    WhisperStep? Whisper = null,
    GiveItemStep? GiveItem = null,
    UseItemStep? UseItem = null,
    MoveStep? Move = null,
    DialogStep? ChooseDialog = null,
    AdvanceStep? AdvanceBy = null,
    IdleStep? RunUntilIdle = null)
{
    public void Validate()
    {
        int count = new object?[] { Interact, Whisper, GiveItem, UseItem, Move, ChooseDialog, AdvanceBy, RunUntilIdle }.Count(value => value is not null);
        if (count != 1)
            throw new JsonException("Each 'when' entry must define exactly one supported action.");
        if (AdvanceBy is { Milliseconds: < 0 })
            throw new JsonException("advanceBy.milliseconds cannot be negative.");
        if (RunUntilIdle is { MaximumMilliseconds: <= 0 })
            throw new JsonException("runUntilIdle.maximumMilliseconds must be positive.");
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)] internal sealed record ActorTargetDriver(string Actor, string Target, string Driver = "Direct");
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)] internal sealed record WhisperStep(string Actor, string Target, string Text);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)] internal sealed record GiveItemStep(string Actor, string Target, string ItemId);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)] internal sealed record UseItemStep(string Actor, string ItemId);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)] internal sealed record MoveStep(string Actor, PositionDefinition Position);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)] internal sealed record DialogStep(string Actor, byte Response);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)] internal sealed record AdvanceStep(long Milliseconds);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)] internal sealed record IdleStep(long MaximumMilliseconds);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record PositionDefinition(ushort RegionId, int X, int Y, int Z, ushort Heading)
{
    public GameLabPosition ToPosition() => new(RegionId, X, Y, Z, Heading);
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record GameLabExpectation(
    InventoryExpectation? InventoryContains = null,
    MessageExpectation? MessageContains = null,
    PositionExpectation? PositionEquals = null,
    EmptyExpectation? NoServerErrors = null)
{
    public void Validate()
    {
        int count = new object?[] { InventoryContains, MessageContains, PositionEquals, NoServerErrors }.Count(value => value is not null);
        if (count != 1)
            throw new JsonException("Each 'then' entry must define exactly one supported expectation.");
        if (InventoryContains is { Count: < 0 })
            throw new JsonException("inventoryContains.count cannot be negative.");
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)] internal sealed record InventoryExpectation(string Player, string ItemId, int Count);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)] internal sealed record MessageExpectation(string Player, string Text);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)] internal sealed record PositionExpectation(string Player, PositionDefinition Position);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)] internal sealed record EmptyExpectation;

internal sealed record GameLabScenarioReport(
    string Scenario,
    bool Succeeded,
    IReadOnlyList<string> Failures,
    IReadOnlyList<GameLabExpectation> Expectations,
    GameLabPlayerObservation FinalPlayer,
    GameLabReport Run);
