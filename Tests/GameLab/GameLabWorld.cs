using System.Reflection;
using System.Numerics;
using System.Text.Json;
using DOL.Database;
using DOL.GS;
using DOL.GS.PropertyCalc;
using DOL.GS.PacketHandler;
using DOL.GS.PacketHandler.Client.v168;
using DOL.Language;
using DOL.GS.Blackthorn.API;
using DOL.Events;

namespace Blackthorn.GameLab;

/// <summary>
/// A small interface over a real Blackthorn server world for headless gameplay tests.
/// </summary>
public sealed class GameLabWorld : IDisposable, IAsyncDisposable
{
    private const ushort TestRegionId = 1;
    private static readonly object ScenarioLock = new();
    private static bool _scenarioActive;

    private readonly List<GameObject> _createdObjects = [];
    private readonly Dictionary<ushort, Region> _regions = [];
    private readonly Dictionary<ushort, Region> _previousWorldRegions = [];
    private readonly Dictionary<ushort, Zone> _previousWorldZones = [];
    private readonly InMemoryObjectDatabase _database;
    private readonly IObjectDatabase? _previousDatabase;
    private readonly IDisposable _randomScope;
    private readonly IDisposable _runtimeScope;
    private readonly IDisposable _languageScope;
    private bool _disposed;

    private GameLabWorld(int seed, Random? randomSource = null, int gameLoopWorkers = 1)
    {
        Monitor.Enter(ScenarioLock);
        if (_scenarioActive)
        {
            Monitor.Exit(ScenarioLock);
            throw new InvalidOperationException("A GameLab world is already active on this execution thread. Dispose it before starting another world.");
        }
        _scenarioActive = true;

        IObjectDatabase? previousDatabase = null;
        IDisposable? runtimeScope = null;
        IDisposable? randomScope = null;
        IDisposable? languageScope = null;

        try
        {
            DOL.Logging.LoggerManager.InitializeWithExplicitLibrary(string.Empty, DOL.Logging.LogLibrary.None);
            GameLabServer.EnsureStarted();
            GameLiving.LoadCalculators();
            previousDatabase = DOL.GS.GameServer.Instance.IDatabase;
            _previousDatabase = previousDatabase;
            _database = new InMemoryObjectDatabase();
            GameLabServer.UseDatabase(_database);
            DOL.GS.ServerProperties.Properties.InitProperties();
            runtimeScope = GameLoop.BeginManualMode(degreeOfParallelism: gameLoopWorkers);
            _runtimeScope = runtimeScope;
            randomScope = Util.UseRandomSource(randomSource ?? new Random(seed));
            _randomScope = randomScope;
            languageScope = LanguageMgr.UseTestDouble(new GameLabLanguageManager());
            _languageScope = languageScope;
            Report = new GameLabReport(Guid.NewGuid().ToString("N"), seed, [], []);
        }
        catch
        {
            languageScope?.Dispose();
            randomScope?.Dispose();
            runtimeScope?.Dispose();
            if (DOL.GS.GameServer.Instance is not null)
                GameLabServer.UseDatabase(previousDatabase);
            _scenarioActive = false;
            Monitor.Exit(ScenarioLock);
            throw;
        }
    }

    public GameLabReport Report { get; }

    public static GameLabWorld Start(int seed = 12345) => new(seed);

    public static GameLabWorld Start(GameLabOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.DataProfile is not GameLabDataProfile.Fast)
            throw new NotSupportedException($"The '{options.DataProfile}' GameLab data profile is not implemented.");
        return new GameLabWorld(options.Seed, options.RandomSource, options.GameLoopWorkers);
    }

    public DbItemTemplate CreateItemTemplate(string templateId, string name)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(templateId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var item = new DbItemTemplate
        {
            Id_nb = templateId,
            Name = name,
            Object_Type = (int)eObjectType.GenericItem,
            Item_Type = (int)eInventorySlot.FirstBackpack,
            MaxCount = 1,
            PackSize = 1,
            Quality = 100,
            Condition = 50000,
            MaxCondition = 50000,
            MaxDurability = 50000
        };
        _database.AddObject(item);
        return item;
    }

    public GameLabPlayer SpawnPlayer(string name) => SpawnPlayer(new GameLabPlayerSpec(name));

    public GameLabPlayer SpawnPlayer(Action<GameLabPlayerBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new GameLabPlayerBuilder();
        configure(builder);
        return SpawnPlayer(builder.Build());
    }

    public GameLabPlayer SpawnPlayer(GameLabPlayerSpec spec)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.Name);
        if (spec.Level is < 1 or > 50)
            throw new ArgumentOutOfRangeException(nameof(spec), "Player level must be between 1 and 50.");

        GameLabPosition position = spec.Position ?? new GameLabPosition(TestRegionId, 10_000, 10_000, 0, 0);
        string name = spec.Name;

        var output = new DummyPacketLib
        {
            AutoRespondToDialogs = false
        };
        var account = new DbAccount
        {
            Name = $"gamelab-{name}",
            Password = "gamelab",
            Language = "EN",
            PrivLevel = 1,
            Characters = []
        };
        var character = new DbCoreCharacter
        {
            ObjectId = $"gamelab-{Guid.NewGuid():N}",
            AccountName = account.Name,
            Name = name,
            GuildID = string.Empty,
            LastName = string.Empty,
            PlayedTime = 24 * 60 * 60,
            Experience = GamePlayer.GetExperienceAmountForLevel(spec.Level),
            GainXP = true
        };
        var client = new GameClient(null)
        {
            Account = account,
            Out = output
        };
        var player = new BTPlayer(client, character)
        {
            InternalID = character.ObjectId,
            Name = name,
            Realm = spec.Realm,
            Level = spec.Level,
            CurrentRegion = GetOrCreateRegion(position.RegionId),
            X = position.X,
            Y = position.Y,
            Z = position.Z,
            Heading = position.Heading,
            ObjectState = GameObject.eObjectState.Active,
            MobTypeTaskProgressItems = []
        };
        eCharacterClass characterClass = spec.CharacterClass ?? spec.Realm switch
        {
            eRealm.Albion => eCharacterClass.Wizard,
            eRealm.Midgard => eCharacterClass.Warrior,
            eRealm.Hibernia => eCharacterClass.Hero,
            _ => eCharacterClass.Wizard
        };
        if (!player.SetCharacterClass((int)characterClass))
            throw new InvalidOperationException($"Could not configure '{name}' as a {characterClass}.");
        player.LoadClassSpecializations(false);
        player.Health = player.MaxHealth;
        player.Mana = player.MaxMana;
        player.Endurance = player.MaxEndurance;
        client.Player = player;
        if (!player.CurrentRegion.AddObject(player))
            throw new InvalidOperationException($"Could not register player '{name}' in the isolated region.");
        _createdObjects.Add(player);
        return new GameLabPlayer(player, output);
    }

    public GameLabPlayer SpawnMeleeFighter(GameLabMeleeFighterSpec spec)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(spec);

        (eObjectType weaponType, eObjectType armorType, string weaponSpec, string dualWieldSpec) = spec.CharacterClass switch
        {
            eCharacterClass.Berserker => (eObjectType.Axe, eObjectType.Studded, Specs.Axe, Specs.Left_Axe),
            eCharacterClass.Blademaster => (eObjectType.Blades, eObjectType.Reinforced, Specs.Blades, Specs.Celtic_Dual),
            _ => throw new NotSupportedException($"GameLab does not have a melee template for {spec.CharacterClass}.")
        };

        GameLabPlayer fighter = SpawnPlayer(new GameLabPlayerSpec(
            spec.Name,
            spec.Realm,
            spec.Level,
            spec.Position,
            CharacterClass: spec.CharacterClass));
        GamePlayer player = fighter.Value;

        ConfigureMeleeSpecialization(player, weaponSpec, spec.Level);
        ConfigureMeleeSpecialization(player, dualWieldSpec, spec.Level);
        ConfigureStandardMeleeStats(player, spec.Level);

        int itemStatCap = StatCalculator.GetItemBonusCap(player);
        foreach (eProperty stat in new[]
                 {
                     eProperty.Strength,
                     eProperty.Constitution,
                     eProperty.Dexterity,
                     eProperty.Quickness
                 })
        {
            player.ItemBonus[stat] = itemStatCap;
        }

        EquipMeleeWeapon(player, eInventorySlot.RightHandWeapon, weaponType, spec.Level);
        EquipMeleeWeapon(player, eInventorySlot.LeftHandWeapon, weaponType, spec.Level);
        foreach (eInventorySlot armorSlot in new[]
                 {
                     eInventorySlot.HeadArmor,
                     eInventorySlot.HandsArmor,
                     eInventorySlot.FeetArmor,
                     eInventorySlot.TorsoArmor,
                     eInventorySlot.LegsArmor,
                     eInventorySlot.ArmsArmor
                 })
        {
            EquipMeleeArmor(player, armorSlot, armorType, spec.Level);
        }

        player.SwitchWeapon(eActiveWeaponSlot.Standard);
        player.Health = player.MaxHealth;
        player.Endurance = player.MaxEndurance;
        return fighter;
    }

    public GameLabMeleeFightResult SimulateMeleeFight(
        GameLabPlayer first,
        GameLabPlayer second,
        GameLabMeleeFightOptions? options = null)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        if (ReferenceEquals(first, second))
            throw new ArgumentException("A fighter cannot fight itself.", nameof(second));
        if (first.Value.CurrentRegionID != second.Value.CurrentRegionID)
            throw new ArgumentException("Melee fighters must be in the same region.", nameof(second));
        if (first.Value.ActiveWeapon is null || second.Value.ActiveWeapon is null)
            throw new InvalidOperationException("Both melee fighters must have an active weapon.");

        options ??= new GameLabMeleeFightOptions();
        TimeSpan maximumDuration = options.MaximumDuration ?? TimeSpan.FromMinutes(2);
        TimeSpan tickDuration = options.TickDuration ?? TimeSpan.FromMilliseconds(50);
        if (maximumDuration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(options), "Maximum duration must be positive.");
        if (tickDuration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(options), "Tick duration must be positive.");

        PlaceMeleeFighters(first.Value, second.Value);
        if (!options.UseStyles)
        {
            ClearQueuedStyles(first.Value);
            ClearQueuedStyles(second.Value);
        }

        first.Value.StopHealthRegeneration();
        second.Value.StopHealthRegeneration();
        first.Value.TargetObject = second.Value;
        second.Value.TargetObject = first.Value;
        first.Value.attackComponent.RequestStartAttack(second.Value);
        second.Value.attackComponent.RequestStartAttack(first.Value);

        int firstAttackRounds = 0;
        int secondAttackRounds = 0;
        int firstLandedHits = 0;
        int secondLandedHits = 0;
        bool stylesUsed = false;
        AttackData? firstLastAttack = null;
        AttackData? secondLastAttack = null;
        TimeSpan elapsed = TimeSpan.Zero;

        while (first.Value.IsAlive && second.Value.IsAlive && elapsed < maximumDuration)
        {
            AdvanceBy(tickDuration);
            elapsed += tickDuration;
            ObserveAttack(first.Value, ref firstLastAttack, ref firstAttackRounds, ref firstLandedHits, ref stylesUsed);
            ObserveAttack(second.Value, ref secondLastAttack, ref secondAttackRounds, ref secondLandedHits, ref stylesUsed);
            first.Value.StopHealthRegeneration();
            second.Value.StopHealthRegeneration();
            if (!options.UseStyles)
            {
                ClearQueuedStyles(first.Value);
                ClearQueuedStyles(second.Value);
            }
        }

        first.Value.attackComponent.StopAttack();
        second.Value.attackComponent.StopAttack();

        bool completed = first.Value.IsAlive != second.Value.IsAlive;
        GameLabPlayer? winner = completed ? (first.Value.IsAlive ? first : second) : null;
        GameLabPlayer? loser = completed ? (first.Value.IsAlive ? second : first) : null;
        return new GameLabMeleeFightResult(
            completed,
            winner,
            loser,
            winner is null ? 0 : HealthPercent(winner.Value),
            loser is null ? 0 : HealthPercent(loser.Value),
            elapsed,
            firstAttackRounds + secondAttackRounds,
            firstAttackRounds,
            secondAttackRounds,
            firstLandedHits,
            secondLandedHits,
            stylesUsed);
    }

    public GameLabNpc SpawnNpc(Func<GameNPC> factory, string name, GameLabPlayer near)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(near);

        GameNPC npc = factory() ?? throw new InvalidOperationException("The NPC factory returned null.");
        npc.Name = name;
        npc.Realm = near.Value.Realm;
        npc.CurrentRegion = near.Value.CurrentRegion;
        npc.X = near.Value.X + 10;
        npc.Y = near.Value.Y;
        npc.Z = near.Value.Z;
        npc.Heading = 2048;
        npc.ObjectState = GameObject.eObjectState.Active;
        near.Value.TargetObject = npc;
        if (!npc.CurrentRegion.AddObject(npc))
            throw new InvalidOperationException($"Could not register NPC '{name}' in the isolated region.");
        _createdObjects.Add(npc);
        return new GameLabNpc(npc);
    }

    public GameLabNpc SpawnNpc<TNpc>(Action<GameLabNpcBuilder> configure)
        where TNpc : GameNPC, new() => SpawnNpc(() => new TNpc(), configure);

    public GameLabNpc SpawnNpc<TNpc>(Func<TNpc> factory, Action<GameLabNpcBuilder> configure)
        where TNpc : GameNPC
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new GameLabNpcBuilder(typeof(TNpc).Name);
        configure(builder);
        (string name, GameLabPlayer near) = builder.Build();
        return SpawnNpc(() => factory(), name, near);
    }

    public void FillBackpack(GameLabPlayer player, DbItemTemplate filler)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(filler);

        for (int slot = (int)eInventorySlot.FirstBackpack; slot <= (int)eInventorySlot.LastBackpack; slot++)
        {
            eInventorySlot inventorySlot = (eInventorySlot)slot;
            if (player.Value.Inventory.GetItem(inventorySlot) is not null)
                continue;

            if (!player.Value.Inventory.AddItem(inventorySlot, GameInventoryItem.Create(filler)))
                throw new InvalidOperationException($"Could not fill backpack slot {slot} for '{player.Value.Name}'.");
        }
    }

    public DbInventoryItem GiveItem(GameLabPlayer player, DbItemTemplate template)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(template);

        DbInventoryItem item = GameInventoryItem.Create(template);
        if (!player.Value.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item))
            throw new InvalidOperationException($"Could not give '{template.Id_nb}' to '{player.Value.Name}'.");
        return item;
    }

    public DbInventoryItem GiveItem(GameLabPlayer player, DbInventoryItem item)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(item);

        if (!player.Value.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item))
            throw new InvalidOperationException($"Could not give '{item.Id_nb}' to '{player.Value.Name}'.");
        return item;
    }

    public void SetHealthPercent(GameLabPlayer player, int percent)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(player);
        if (percent is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(percent), "Health percent must be between 1 and 100.");

        player.Value.Health = Math.Max(1, player.Value.MaxHealth * percent / 100);
        player.Value.StopHealthRegeneration();
    }

    public void Place(GameLabNpc npc, GameLabPosition position)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(npc);

        if (npc.Value.CurrentRegionID != position.RegionId)
        {
            Region? previousRegion = npc.Value.CurrentRegion;
            if (npc.Value.ObjectID > 0 && previousRegion is not null)
                previousRegion.RemoveObject(npc.Value);

            npc.Value.CurrentRegion = GetOrCreateRegion(position.RegionId);
            if (!npc.Value.CurrentRegion.AddObject(npc.Value))
                throw new InvalidOperationException($"Could not move NPC '{npc.Value.Name}' to isolated region {position.RegionId}.");
        }

        npc.Value.X = position.X;
        npc.Value.Y = position.Y;
        npc.Value.Z = position.Z;
        npc.Value.Heading = position.Heading;
    }

    public GameLabActor Act(GameLabPlayer player, GameLabDriver driver = GameLabDriver.Direct)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(player);
        return new GameLabActor(this, player, driver);
    }

    public void AdvanceBy(TimeSpan duration)
    {
        ThrowIfDisposed();
        if (duration < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(duration));

        Report.TicksAdvanced += GameLoop.AdvanceManualBy(duration);
        Report.ElapsedMilliseconds += checked((long)duration.TotalMilliseconds);
    }

    public void RunUntilIdle(TimeSpan maximumDuration, int maximumAdvances = 10_000)
    {
        ThrowIfDisposed();
        if (maximumDuration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(maximumDuration));
        if (maximumAdvances <= 0)
            throw new ArgumentOutOfRangeException(nameof(maximumAdvances));

        long startedAt = GameLoop.GameLoopTime;
        long deadline = checked(startedAt + (long)maximumDuration.TotalMilliseconds);

        for (int advance = 0; advance < maximumAdvances; advance++)
        {
            List<ECSGameTimer> ownedTimers = GetOwnedTimers();
            if (ownedTimers.Count == 0)
                return;

            long nextTick = ownedTimers.Min(timer => timer.NextTick);
            if (nextTick > deadline)
                break;

            AdvanceBy(TimeSpan.FromMilliseconds(Math.Max(1, nextTick - GameLoop.GameLoopTime)));
        }

        string message = $"GameLab did not become idle within {maximumDuration.TotalMilliseconds:0} ms. " +
                         $"Scenario-owned timers still active: {string.Join(", ", GetOwnedTimers().Select(DescribeTimer))}.";
        var timeout = new TimeoutException(message);
        Report.Errors.Add(new GameLabError(timeout.GetType().FullName!, timeout.Message, timeout.ToString()));
        throw timeout;
    }

    public GameLabPlayerObservation Observe(GameLabPlayer player)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(player);

        List<GameLabInventoryItem> inventory = player.Value.Inventory
            .GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack)
            .Select(item => new GameLabInventoryItem(
                item.Id_nb,
                item.Name,
                item.Count,
                item.SlotPosition,
                item.Level,
                item.Quality,
                item.Condition,
                item.MaxCondition,
                item.Durability,
                item.MaxDurability,
                item.Object_Type,
                item.Item_Type))
            .ToList();
        List<GameLabMessage> messages = player.Output.Messages
            .Select(message => new GameLabMessage(message.Text, message.Type.ToString(), message.Location.ToString()))
            .ToList();
        List<GameLabDialog> dialogs = player.Output.Dialogs
            .Select(dialog => new GameLabDialog(dialog.Text, dialog.Response))
            .ToList();
        List<GameLabQuest> quests = player.Value.GetActiveQuests()
            .Select(quest => new GameLabQuest(
                quest.GetType().FullName ?? quest.GetType().Name,
                quest.Name,
                quest.Step,
                quest.Level))
            .ToList();
        List<GameLabEffect> effects = player.Value.effectListComponent.GetEffects()
            .Select(effect => new GameLabEffect(
                effect.Name,
                effect.EffectType.ToString(),
                effect.GetRemainingTimeForClient(),
                effect.IsActive))
            .ToList();
        var client = new GameLabClientObservation(
            player.Output.InventoryUpdates.Select(update => new GameLabInventoryUpdate(update.Kind, update.Slots)).ToList(),
            player.Output.Effects.Select(effect => new GameLabClientEffect(effect.CasterObjectId, effect.TargetObjectId, effect.SpellId, effect.Success)).ToList(),
            player.Output.Sounds.Select(sound => new GameLabClientSound(sound.Type, sound.SoundId)).ToList(),
            player.Output.TimerWindows.Select(timer => new GameLabClientTimer(timer.Title, timer.Seconds, timer.Closed)).ToList(),
            player.Output.CreatedObjectIds.ToList(),
            player.Output.UpdatedObjectIds.ToList(),
            player.Output.RemovedObjectIds.ToList(),
            player.Output.DeletedObjectIds.ToList(),
            player.Output.TargetObjectIds.ToList(),
            player.Output.QuestUpdateCount);

        return new GameLabPlayerObservation(
            player.Value.Name,
            player.Value.Realm,
            player.Value.Level,
            new GameLabPosition(
                player.Value.CurrentRegionID,
                player.Value.X,
                player.Value.Y,
                player.Value.Z,
                player.Value.Heading),
            player.Value.GetCurrentMoney(),
            player.Value.RealmPoints,
            player.Value.Experience,
            inventory,
            messages,
            dialogs,
            quests,
            player.Output.DeletedObjectIds.ToList(),
            new GameLabVitals(
                player.Value.Health,
                player.Value.MaxHealth,
                player.Value.Mana,
                player.Value.MaxMana,
                player.Value.Endurance,
                player.Value.MaxEndurance,
                player.Value.IsAlive),
            new GameLabClass(player.Value.CharacterClass.ID, player.Value.CharacterClass.Name),
            effects,
            client);
    }

    public GameLabNpcObservation Observe(GameLabNpc npc)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(npc);
        GameNPC value = npc.Value;
        return new GameLabNpcObservation(
            value.GetType().FullName ?? value.GetType().Name,
            value.ObjectID,
            value.Name,
            value.Realm,
            value.Level,
            new GameLabPosition(value.CurrentRegionID, value.X, value.Y, value.Z, value.Heading),
            value.Health,
            value.MaxHealth,
            value.IsAlive,
            value.ObjectState.ToString(),
            value.TargetObject?.ObjectID,
            value.Brain?.GetType().FullName);
    }

    public void ShouldHaveNoErrors()
    {
        ThrowIfDisposed();
        if (Report.Errors.Count == 0)
            return;

        throw new InvalidOperationException($"GameLab captured {Report.Errors.Count} server error(s): " +
            string.Join(" | ", Report.Errors.Select(error => $"{error.Type}: {error.Message}")));
    }

    public void WriteReport(string path)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        string? directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        File.WriteAllText(path, JsonSerializer.Serialize(Report, new JsonSerializerOptions
        {
            WriteIndented = true
        }));
    }

    internal GameLabActionResult Interact(GameLabPlayer player, GameLabNpc npc, GameLabDriver driver)
    {
        GameLabPlayerObservation before = Observe(player);

        try
        {
            bool succeeded = driver switch
            {
                GameLabDriver.Direct => npc.Value.Interact(player.Value),
                GameLabDriver.Packet => InteractThroughPacket(player, npc),
                _ => throw new ArgumentOutOfRangeException(nameof(driver))
            };
            GameLabPlayerObservation after = Observe(player);
            var result = new GameLabActionResult(
                Report.Actions.Count + 1,
                "interact",
                driver.ToString().ToLowerInvariant(),
                player.Value.Name,
                npc.Value.Name,
                succeeded,
                before,
                after);
            Report.Actions.Add(result);
            return result;
        }
        catch (Exception exception)
        {
            Report.Errors.Add(new GameLabError(exception.GetType().FullName ?? exception.GetType().Name, exception.Message, exception.ToString()));
            GameLabPlayerObservation after = Observe(player);
            var result = new GameLabActionResult(
                Report.Actions.Count + 1,
                "interact",
                driver.ToString().ToLowerInvariant(),
                player.Value.Name,
                npc.Value.Name,
                false,
                before,
                after);
            Report.Actions.Add(result);
            return result;
        }
    }

    private static bool InteractThroughPacket(GameLabPlayer player, GameLabNpc npc)
    {
        bool invoked = false;
        DOLEventHandler handler = (_, _, _) => invoked = true;
        GameEventMgr.AddHandler(npc.Value, GameObjectEvent.Interact, handler);

        try
        {
            using var packet = new GSPacketIn(12);
            WriteUInt(packet, (uint)player.Value.X);
            WriteUInt(packet, (uint)player.Value.Y);
            WriteUShort(packet, 0); // ObjectInteractRequestHandler currently ignores the client-sent session id.
            WriteUShort(packet, npc.Value.ObjectID);
            packet.Position = 0;
            new ObjectInteractRequestHandler().HandlePacket(player.Value.Client, packet);
            return invoked;
        }
        finally
        {
            GameEventMgr.RemoveHandler(npc.Value, GameObjectEvent.Interact, handler);
        }

        static void WriteUInt(Stream stream, uint value)
        {
            stream.WriteByte((byte)(value >> 24));
            stream.WriteByte((byte)(value >> 16));
            stream.WriteByte((byte)(value >> 8));
            stream.WriteByte((byte)value);
        }

        static void WriteUShort(Stream stream, ushort value)
        {
            stream.WriteByte((byte)(value >> 8));
            stream.WriteByte((byte)value);
        }
    }

    internal GameLabActionResult ChooseDialog(GameLabPlayer player, byte response, GameLabDriver driver)
    {
        GameLabPlayerObservation before = Observe(player);
        DummyPacketDialog? dialog = player.Output.Dialogs.LastOrDefault(candidate => candidate.Response is null);
        bool succeeded = false;

        try
        {
            if (driver is not GameLabDriver.Direct)
                throw new NotSupportedException("The packet driver does not support dialog responses yet.");
            succeeded = dialog?.Respond(player.Value, response) == true;
        }
        catch (Exception exception)
        {
            Report.Errors.Add(new GameLabError(exception.GetType().FullName ?? exception.GetType().Name, exception.Message, exception.ToString()));
        }

        GameLabPlayerObservation after = Observe(player);
        var result = new GameLabActionResult(
            Report.Actions.Count + 1,
            "choose-dialog",
            driver.ToString().ToLowerInvariant(),
            player.Value.Name,
            dialog?.Text ?? "pending dialog",
            succeeded,
            before,
            after);
        Report.Actions.Add(result);
        return result;
    }

    internal GameLabActionResult Whisper(GameLabPlayer player, GameLabNpc npc, string text, GameLabDriver driver)
    {
        GameLabPlayerObservation before = Observe(player);
        bool succeeded = false;

        try
        {
            if (driver is not GameLabDriver.Direct)
                throw new NotSupportedException("The packet driver does not support whispers yet.");
            player.Value.TargetObject = npc.Value;
            succeeded = npc.Value.WhisperReceive(player.Value, text);
        }
        catch (Exception exception)
        {
            Report.Errors.Add(new GameLabError(exception.GetType().FullName ?? exception.GetType().Name, exception.Message, exception.ToString()));
        }

        GameLabPlayerObservation after = Observe(player);
        var result = new GameLabActionResult(
            Report.Actions.Count + 1,
            "whisper",
            driver.ToString().ToLowerInvariant(),
            player.Value.Name,
            npc.Value.Name,
            succeeded,
            before,
            after);
        Report.Actions.Add(result);
        return result;
    }

    internal GameLabActionResult GiveItemTo(GameLabPlayer player, GameLabNpc npc, string itemId, GameLabDriver driver)
    {
        GameLabPlayerObservation before = Observe(player);
        DbInventoryItem? item = player.Value.Inventory.GetFirstItemByID(
            itemId,
            eInventorySlot.FirstBackpack,
            eInventorySlot.LastBackpack);
        bool succeeded = false;

        try
        {
            if (driver is not GameLabDriver.Direct)
                throw new NotSupportedException("The packet driver does not support item transfer yet.");
            if (item is not null)
            {
                player.Value.TargetObject = npc.Value;
                succeeded = npc.Value.ReceiveItem(player.Value, item);
            }
        }
        catch (Exception exception)
        {
            Report.Errors.Add(new GameLabError(exception.GetType().FullName ?? exception.GetType().Name, exception.Message, exception.ToString()));
        }

        GameLabPlayerObservation after = Observe(player);
        var result = new GameLabActionResult(
            Report.Actions.Count + 1,
            "give-item",
            driver.ToString().ToLowerInvariant(),
            player.Value.Name,
            npc.Value.Name,
            succeeded,
            before,
            after);
        Report.Actions.Add(result);
        return result;
    }

    internal GameLabActionResult UseItem(GameLabPlayer player, string itemId, GameLabDriver driver)
    {
        GameLabPlayerObservation before = Observe(player);
        DbInventoryItem? item = player.Value.Inventory.GetFirstItemByID(
            itemId,
            eInventorySlot.FirstBackpack,
            eInventorySlot.LastBackpack);
        bool succeeded = false;

        try
        {
            if (driver is not GameLabDriver.Direct)
                throw new NotSupportedException("The packet driver does not support item use yet.");

            if (item is not null)
            {
                player.Value.UseSlot(item.SlotPosition, (int)eUseType.Use1);
                succeeded = true;
            }
        }
        catch (Exception exception)
        {
            Report.Errors.Add(new GameLabError(exception.GetType().FullName ?? exception.GetType().Name, exception.Message, exception.ToString()));
        }

        GameLabPlayerObservation after = Observe(player);
        var result = new GameLabActionResult(
            Report.Actions.Count + 1,
            "use-item",
            driver.ToString().ToLowerInvariant(),
            player.Value.Name,
            itemId,
            succeeded,
            before,
            after);
        Report.Actions.Add(result);
        return result;
    }

    internal GameLabActionResult CastSpell(
        GameLabPlayer caster,
        GameLabPlayer target,
        Spell spell,
        SpellLine spellLine,
        GameLabDriver driver)
    {
        GameLabPlayerObservation before = Observe(caster);
        bool succeeded = false;

        try
        {
            if (driver is not GameLabDriver.Direct)
                throw new NotSupportedException("The packet driver does not support spell casting yet.");

            caster.Value.TargetObject = target.Value;
            succeeded = caster.Value.CastSpell(spell, spellLine, checkLos: false);

            if (succeeded)
            {
                AdvanceBy(TimeSpan.FromMilliseconds(1));
                long flightMilliseconds = spell.SpellType is eSpellType.Bolt or eSpellType.ChainBolt
                    ? (long)caster.Value.GetDistanceTo(target.Value) * 1000 / 850
                    : 0;
                const int tickMarginMilliseconds = 100;
                AdvanceBy(TimeSpan.FromMilliseconds(Math.Max(1, spell.CastTime + tickMarginMilliseconds)));
                AdvanceBy(TimeSpan.FromMilliseconds(Math.Max(1, flightMilliseconds + tickMarginMilliseconds)));
            }
        }
        catch (Exception exception)
        {
            Report.Errors.Add(new GameLabError(exception.GetType().FullName ?? exception.GetType().Name, exception.Message, exception.ToString()));
        }

        GameLabPlayerObservation after = Observe(caster);
        var result = new GameLabActionResult(
            Report.Actions.Count + 1,
            "cast-spell",
            driver.ToString().ToLowerInvariant(),
            caster.Value.Name,
            target.Value.Name,
            succeeded,
            before,
            after);
        Report.Actions.Add(result);
        return result;
    }

    internal GameLabActionResult KillPlayer(
        GameLabPlayer killer,
        GameLabPlayer target,
        GameLabDriver driver)
    {
        GameLabPlayerObservation before = Observe(killer);
        bool succeeded = false;

        try
        {
            if (driver is not GameLabDriver.Direct)
                throw new NotSupportedException("The packet driver does not support lethal attacks yet.");
            if (killer.Value.Realm == target.Value.Realm)
                throw new InvalidOperationException("GameLab PvP kills require players from opposing realms.");

            target.Value.TakeDamage(killer.Value, eDamageType.Natural, Math.Max(1, target.Value.Health - 1), 0);
            target.Value.ProcessDeath(killer.Value, null);
            succeeded = !target.Value.IsAlive;
        }
        catch (Exception exception)
        {
            Report.Errors.Add(new GameLabError(exception.GetType().FullName ?? exception.GetType().Name, exception.Message, exception.ToString()));
        }

        GameLabPlayerObservation after = Observe(killer);
        var result = new GameLabActionResult(
            Report.Actions.Count + 1,
            "kill-player",
            driver.ToString().ToLowerInvariant(),
            killer.Value.Name,
            target.Value.Name,
            succeeded,
            before,
            after);
        Report.Actions.Add(result);
        return result;
    }

    internal GameLabActionResult Move(GameLabPlayer player, GameLabPosition destination, GameLabDriver driver)
    {
        GameLabPlayerObservation before = Observe(player);
        bool succeeded = false;

        try
        {
            if (driver is not GameLabDriver.Direct)
                throw new NotSupportedException("The packet driver does not support movement yet.");
            if (destination.RegionId != player.Value.CurrentRegionID)
                throw new NotSupportedException("GameLab movement currently supports positions in the player's isolated region.");

            player.Value.Heading = destination.Heading;
            player.Value.OnPositionUpdateFromPacket(new Vector3(destination.X, destination.Y, destination.Z));
            succeeded = player.Value.X == destination.X
                && player.Value.Y == destination.Y
                && player.Value.Z == destination.Z;
        }
        catch (Exception exception)
        {
            Report.Errors.Add(new GameLabError(exception.GetType().FullName ?? exception.GetType().Name, exception.Message, exception.ToString()));
        }

        GameLabPlayerObservation after = Observe(player);
        var result = new GameLabActionResult(
            Report.Actions.Count + 1,
            "move",
            driver.ToString().ToLowerInvariant(),
            player.Value.Name,
            $"{destination.RegionId}:{destination.X},{destination.Y},{destination.Z}",
            succeeded,
            before,
            after);
        Report.Actions.Add(result);
        return result;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        try
        {
            foreach (ECSGameTimer timer in GetOwnedTimers())
                timer.Stop();
            _ = ServiceObjectStore.UpdateAndGetView<ECSGameTimer>(GameLoop.GameLoopTime);

            for (int i = _createdObjects.Count - 1; i >= 0; i--)
            {
                GameObject gameObject = _createdObjects[i];
                if (gameObject.ObjectID != 0 && gameObject.CurrentRegion is not null)
                    gameObject.CurrentRegion.RemoveObject(gameObject);
                if (gameObject.ObjectState is not GameObject.eObjectState.Deleted)
                    gameObject.ObjectState = GameObject.eObjectState.Deleted;
            }

            _createdObjects.Clear();
            RestoreWorldRegions();
        }
        finally
        {
            _languageScope.Dispose();
            _randomScope.Dispose();
            _runtimeScope.Dispose();
            GameLabServer.UseDatabase(_previousDatabase);
            _disposed = true;
            _scenarioActive = false;
            Monitor.Exit(ScenarioLock);
        }
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    private static void ConfigureMeleeSpecialization(GamePlayer player, string keyName, int level)
    {
        Specialization? specialization = player.GetSpecializationByName(keyName);
        if (specialization is null)
        {
            specialization = new Specialization(keyName, keyName, 0);
            player.AddSpecialization(specialization);
        }
        specialization.Level = level;
    }

    private static void ConfigureStandardMeleeStats(GamePlayer player, byte level)
    {
        foreach (eStat stat in new[]
                 {
                     eStat.STR,
                     eStat.CON,
                     eStat.DEX,
                     eStat.QUI,
                     eStat.INT,
                     eStat.PIE,
                     eStat.EMP,
                     eStat.CHR
                 })
        {
            player.ChangeBaseStat(stat, checked((short)(60 - player.GetBaseStat(stat))));
        }

        if (level <= 5)
            return;

        player.ChangeBaseStat(player.CharacterClass.PrimaryStat, checked((short)(level - 5)));
        player.ChangeBaseStat(player.CharacterClass.SecondaryStat, checked((short)(((level - 6) / 2) + 1)));
        player.ChangeBaseStat(player.CharacterClass.TertiaryStat, checked((short)(((level - 6) / 3) + 1)));
    }

    private static void EquipMeleeWeapon(GamePlayer player, eInventorySlot slot, eObjectType weaponType, byte level)
    {
        double cappedDps = 1.2 + 0.3 * level;
        var weapon = new DbInventoryItem
        {
            Id_nb = $"gamelab-{player.InternalID}-{slot}",
            Name = $"GameLab level {level} {weaponType}",
            Item_Type = (int)slot,
            Object_Type = (int)weaponType,
            Type_Damage = (int)eDamageType.Slash,
            Hand = slot == eInventorySlot.RightHandWeapon ? 1 : 2,
            Level = level,
            DPS_AF = (int)(cappedDps * 10),
            SPD_ABS = 40,
            Quality = 100,
            MaxCondition = 50000,
            Condition = 50000,
            MaxDurability = 50000,
            Realm = (int)player.Realm,
            IsNotLosingDur = true,
            IsIndestructible = true
        };
        if (!player.Inventory.AddItem(slot, weapon))
            throw new InvalidOperationException($"Could not equip {player.Name}'s {slot}.");
    }

    private static void EquipMeleeArmor(GamePlayer player, eInventorySlot slot, eObjectType armorType, byte level)
    {
        var armor = new DbInventoryItem
        {
            Id_nb = $"gamelab-{player.InternalID}-{slot}",
            Name = $"GameLab level {level} {armorType}",
            Item_Type = (int)slot,
            Object_Type = (int)armorType,
            Level = level,
            DPS_AF = level * 2,
            SPD_ABS = 19,
            Quality = 100,
            MaxCondition = 50000,
            Condition = 50000,
            MaxDurability = 50000,
            Realm = (int)player.Realm,
            IsNotLosingDur = true,
            IsIndestructible = true
        };
        if (!player.Inventory.AddItem(slot, armor))
            throw new InvalidOperationException($"Could not equip {player.Name}'s {slot}.");
    }

    private static void PlaceMeleeFighters(GamePlayer first, GamePlayer second)
    {
        second.X = first.X + 50;
        second.Y = first.Y;
        second.Z = first.Z;
        first.Heading = first.GetHeading(second);
        second.Heading = second.GetHeading(first);
    }

    private static void ClearQueuedStyles(GamePlayer player)
    {
        player.styleComponent.NextCombatStyle = null;
        player.styleComponent.NextCombatBackupStyle = null;
    }

    private static void ObserveAttack(
        GamePlayer player,
        ref AttackData? previous,
        ref int attackRounds,
        ref int landedHits,
        ref bool stylesUsed)
    {
        AttackData? current = player.attackComponent.attackAction.LastAttackData;
        if (current is null || ReferenceEquals(current, previous))
            return;

        previous = current;
        attackRounds++;
        if (current.AttackResult is eAttackResult.HitUnstyled or eAttackResult.HitStyle)
            landedHits++;
        stylesUsed |= current.AttackResult is eAttackResult.HitStyle || current.Style is not null;
    }

    private static double HealthPercent(GamePlayer player) =>
        player.MaxHealth <= 0 ? 0 : Math.Round(player.Health * 100.0 / player.MaxHealth, 1);

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private Region GetOrCreateRegion(ushort regionId)
    {
        if (_regions.TryGetValue(regionId, out Region? region))
            return region;

        region = new Region(new RegionData
        {
            Id = regionId,
            Name = $"GameLab Region {regionId}",
            Description = "Isolated headless gameplay region",
            Ip = "127.0.0.1",
            Mobs = [],
            ClassType = string.Empty
        });
        var zone = new Zone(
            region,
            regionId,
            $"GameLab Zone {regionId}",
            0,
            0,
            ushort.MaxValue,
            ushort.MaxValue,
            regionId,
            false,
            0,
            false,
            0,
            0,
            0,
            0,
            (byte)eRealm.None,
            true);
        region.Zones.Add(zone);

        // Production lookups (WorldMgr.GetRegion/GetZone, plus NPC and packet resolution) only see
        // registered regions and zones, so an isolated GameLab region must be reachable there too.
        // Preserve anything we displace so a later world can restore it on dispose.
        if (WorldMgr.Zones is not null)
        {
            if (WorldMgr.Zones.TryGetValue(zone.ID, out Zone? displacedZone))
                _previousWorldZones[zone.ID] = displacedZone;
            WorldMgr.Zones[zone.ID] = zone;
        }

        if (WorldMgr.Regions is not null)
        {
            if (WorldMgr.Regions.TryGetValue(regionId, out Region? displacedRegion))
                _previousWorldRegions[regionId] = displacedRegion;
            WorldMgr.Regions[regionId] = region;
        }

        _regions.Add(regionId, region);
        return region;
    }

    private void RestoreWorldRegions()
    {
        if (WorldMgr.Regions is not null)
        {
            foreach (ushort regionId in _regions.Keys)
            {
                if (_previousWorldRegions.TryGetValue(regionId, out Region? previous))
                    WorldMgr.Regions[regionId] = previous;
                else if (WorldMgr.Regions.TryGetValue(regionId, out Region? current) && ReferenceEquals(current, _regions[regionId]))
                    WorldMgr.Regions.Remove(regionId);
            }

            _previousWorldRegions.Clear();
        }

        if (WorldMgr.Zones is not null)
        {
            foreach (Zone zone in _regions.Values.SelectMany(region => region.Zones))
            {
                if (_previousWorldZones.TryGetValue(zone.ID, out Zone? previous))
                    WorldMgr.Zones[zone.ID] = previous;
                else if (WorldMgr.Zones.TryGetValue(zone.ID, out Zone? current) && ReferenceEquals(current, zone))
                    WorldMgr.Zones.Remove(zone.ID);
            }

            _previousWorldZones.Clear();
        }
    }

    private List<ECSGameTimer> GetOwnedTimers()
    {
        ServiceObjectView<ECSGameTimer> view = ServiceObjectStore.UpdateAndGetView<ECSGameTimer>(GameLoop.GameLoopTime);
        if (view.IsSharded)
        {
            var ownedTimers = new List<ECSGameTimer>();
            for (int shardIndex = 0; shardIndex < view.Shards.Length; shardIndex++)
            {
                int nextStart = shardIndex + 1 < view.Shards.Length
                    ? view.ShardStartIndices[shardIndex + 1]
                    : view.TotalValidCount;
                int validCount = nextStart - view.ShardStartIndices[shardIndex];
                List<ECSGameTimer> shard = view.Shards[shardIndex];
                for (int i = 0; i < validCount; i++)
                {
                    if (IsOwnedAndAlive(shard[i]))
                        ownedTimers.Add(shard[i]);
                }
            }

            return ownedTimers;
        }

        return view.Items
            .Take(view.TotalValidCount)
            .Where(IsOwnedAndAlive)
            .ToList();

        bool IsOwnedAndAlive(ECSGameTimer timer) => timer.IsAlive && _createdObjects.Contains(timer.Owner);
    }

    private static string DescribeTimer(ECSGameTimer timer) =>
        $"{timer.Owner?.Name ?? "<no owner>"}/{timer.CallbackInfo?.Name ?? "<no callback>"}@{timer.NextTick}";
}

public static class GameLab
{
    public static GameLabWorld Start(Action<GameLabOptions>? configure = null)
    {
        var options = new GameLabOptions();
        configure?.Invoke(options);
        return GameLabWorld.Start(options);
    }

    public static ValueTask<GameLabWorld> StartAsync(Action<GameLabOptions>? configure = null) =>
        ValueTask.FromResult(Start(configure));
}

public enum GameLabDataProfile
{
    Fast,
    MySql
}

public sealed class GameLabOptions
{
    public int Seed { get; private set; } = 12345;
    public GameLabDataProfile DataProfile { get; private set; } = GameLabDataProfile.Fast;
    internal Random? RandomSource { get; private set; }
    internal int GameLoopWorkers { get; private set; } = 1;

    public GameLabOptions WithSeed(int seed)
    {
        Seed = seed;
        return this;
    }

    public GameLabOptions WithRandomSource(Random random)
    {
        RandomSource = random ?? throw new ArgumentNullException(nameof(random));
        return this;
    }

    public GameLabOptions WithGameLoopWorkers(int workers)
    {
        if (workers < 1) throw new ArgumentOutOfRangeException(nameof(workers));
        GameLoopWorkers = workers;
        return this;
    }

    public GameLabOptions UseFastData()
    {
        DataProfile = GameLabDataProfile.Fast;
        return this;
    }

    public GameLabOptions UseMySqlData()
    {
        DataProfile = GameLabDataProfile.MySql;
        return this;
    }
}

public sealed class GameLabPlayerBuilder
{
    private string _name = "Tester";
    private eRealm _realm = eRealm.Albion;
    private byte _level = 10;
    private GameLabPosition? _position;
    private eCharacterClass? _characterClass;

    public GameLabPlayerBuilder Named(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _name = name;
        return this;
    }

    public GameLabPlayerBuilder InRealm(eRealm realm)
    {
        _realm = realm;
        return this;
    }

    public GameLabPlayerBuilder AtLevel(byte level)
    {
        _level = level;
        return this;
    }

    public GameLabPlayerBuilder At(GameLabPosition position)
    {
        _position = position;
        return this;
    }

    public GameLabPlayerBuilder AsClass(eCharacterClass characterClass)
    {
        _characterClass = characterClass;
        return this;
    }

    internal GameLabPlayerSpec Build() => new(_name, _realm, _level, _position, _characterClass);
}

public sealed class GameLabNpcBuilder(string defaultName)
{
    private string _name = defaultName;
    private GameLabPlayer? _near;

    public GameLabNpcBuilder Named(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _name = name;
        return this;
    }

    public GameLabNpcBuilder Near(GameLabPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        _near = player;
        return this;
    }

    internal (string Name, GameLabPlayer Near) Build() =>
        (_name, _near ?? throw new InvalidOperationException("An NPC builder must specify Near(player)."));
}

public sealed class GameLabActor(GameLabWorld world, GameLabPlayer player, GameLabDriver driver)
{
    public GameLabActionResult InteractWith(GameLabNpc npc)
    {
        ArgumentNullException.ThrowIfNull(npc);
        return world.Interact(player, npc, driver);
    }

    public GameLabActionResult ChooseDialog(byte response) => world.ChooseDialog(player, response, driver);

    public GameLabActionResult WhisperTo(GameLabNpc npc, string text)
    {
        ArgumentNullException.ThrowIfNull(npc);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return world.Whisper(player, npc, text, driver);
    }

    public GameLabActionResult GiveItemTo(GameLabNpc npc, string itemId)
    {
        ArgumentNullException.ThrowIfNull(npc);
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
        return world.GiveItemTo(player, npc, itemId, driver);
    }

    public GameLabActionResult UseItem(string itemId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
        return world.UseItem(player, itemId, driver);
    }

    public GameLabActionResult CastSpellAt(GameLabPlayer target, Spell spell, SpellLine spellLine)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(spell);
        ArgumentNullException.ThrowIfNull(spellLine);
        return world.CastSpell(player, target, spell, spellLine, driver);
    }

    public GameLabActionResult Kill(GameLabPlayer target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return world.KillPlayer(player, target, driver);
    }

    public GameLabActionResult MoveTo(GameLabPosition destination) => world.Move(player, destination, driver);
}

public enum GameLabDriver
{
    Direct,
    Packet
}

public sealed record GameLabPlayer(GamePlayer Value, DummyPacketLib Output);

public sealed record GameLabNpc(GameNPC Value);

public sealed record GameLabPlayerSpec(
    string Name,
    eRealm Realm = eRealm.Albion,
    byte Level = 10,
    GameLabPosition? Position = null,
    eCharacterClass? CharacterClass = null);

public sealed record GameLabMeleeFighterSpec(
    string Name,
    eRealm Realm,
    byte Level,
    eCharacterClass CharacterClass,
    GameLabPosition? Position = null);

public sealed record GameLabMeleeFightOptions(
    bool UseStyles = false,
    TimeSpan? MaximumDuration = null,
    TimeSpan? TickDuration = null);

public sealed record GameLabMeleeFightResult(
    bool Completed,
    GameLabPlayer? Winner,
    GameLabPlayer? Loser,
    double WinnerHealthPercent,
    double LoserHealthPercent,
    TimeSpan Elapsed,
    int TotalAttackRounds,
    int FirstAttackRounds,
    int SecondAttackRounds,
    int FirstLandedHits,
    int SecondLandedHits,
    bool StylesUsed);

public sealed record GameLabPosition(ushort RegionId, int X, int Y, int Z, ushort Heading);

public sealed record GameLabInventoryItem(
    string TemplateId,
    string Name,
    int Count,
    int Slot,
    int Level,
    int Quality,
    int Condition,
    int MaxCondition,
    int Durability,
    int MaxDurability,
    int ObjectType,
    int ItemType);

public sealed record GameLabMessage(string Text, string Type, string Location);

public sealed record GameLabDialog(string Text, byte? Response);

public sealed record GameLabQuest(string Type, string Name, int Step, int Level);

public sealed record GameLabVitals(int Health, int MaxHealth, int Mana, int MaxMana, int Endurance, int MaxEndurance, bool IsAlive);

public sealed record GameLabClass(int Id, string Name);

public sealed record GameLabEffect(string Name, string Type, long RemainingMilliseconds, bool Active);

public sealed record GameLabInventoryUpdate(string Kind, IReadOnlyList<int> Slots);

public sealed record GameLabClientEffect(ushort CasterObjectId, ushort TargetObjectId, ushort SpellId, byte Success);

public sealed record GameLabClientSound(string Type, ushort SoundId);

public sealed record GameLabClientTimer(string Title, int Seconds, bool Closed);

public sealed record GameLabClientObservation(
    IReadOnlyList<GameLabInventoryUpdate> InventoryUpdates,
    IReadOnlyList<GameLabClientEffect> Effects,
    IReadOnlyList<GameLabClientSound> Sounds,
    IReadOnlyList<GameLabClientTimer> Timers,
    IReadOnlyList<ushort> CreatedObjectIds,
    IReadOnlyList<ushort> UpdatedObjectIds,
    IReadOnlyList<ushort> RemovedObjectIds,
    IReadOnlyList<ushort> DeletedObjectIds,
    IReadOnlyList<ushort> TargetObjectIds,
    int QuestUpdateCount);

public sealed record GameLabNpcObservation(
    string Type,
    ushort ObjectId,
    string Name,
    eRealm Realm,
    byte Level,
    GameLabPosition Position,
    int Health,
    int MaxHealth,
    bool IsAlive,
    string State,
    ushort? TargetObjectId,
    string? BrainType);

public sealed record GameLabPlayerObservation(
    string Name,
    eRealm Realm,
    byte Level,
    GameLabPosition Position,
    long Money,
    long RealmPoints,
    long Experience,
    IReadOnlyList<GameLabInventoryItem> Inventory,
    IReadOnlyList<GameLabMessage> Messages,
    IReadOnlyList<GameLabDialog> Dialogs,
    IReadOnlyList<GameLabQuest> Quests,
    IReadOnlyList<ushort> DeletedObjectIds,
    GameLabVitals Vitals,
    GameLabClass Class,
    IReadOnlyList<GameLabEffect> Effects,
    GameLabClientObservation Client);

public sealed record GameLabActionResult(
    int Number,
    string Action,
    string Driver,
    string Actor,
    string Target,
    bool Succeeded,
    GameLabPlayerObservation Before,
    GameLabPlayerObservation After)
{
    public GameLabActionDelta Delta => GameLabActionDelta.Between(Before, After);
}

public sealed record GameLabInventoryDeltaItem(string TemplateId, string Name, int Count);

public sealed record GameLabActionDelta(
    long RealmPointsGained,
    long ExperienceGained,
    IReadOnlyList<GameLabInventoryDeltaItem> InventoryAdded,
    IReadOnlyList<GameLabInventoryDeltaItem> InventoryRemoved,
    IReadOnlyList<GameLabMessage> MessagesAdded,
    IReadOnlyList<GameLabDialog> DialogsAdded,
    IReadOnlyList<GameLabQuest> QuestsAdded)
{
    internal static GameLabActionDelta Between(GameLabPlayerObservation before, GameLabPlayerObservation after)
    {
        Dictionary<string, (string Name, int Count)> beforeCounts = CountInventory(before.Inventory);
        Dictionary<string, (string Name, int Count)> afterCounts = CountInventory(after.Inventory);
        var added = new List<GameLabInventoryDeltaItem>();
        var removed = new List<GameLabInventoryDeltaItem>();

        foreach ((string templateId, (string name, int count)) in afterCounts)
        {
            int previousCount = beforeCounts.GetValueOrDefault(templateId).Count;
            if (count > previousCount)
                added.Add(new GameLabInventoryDeltaItem(templateId, name, count - previousCount));
        }

        foreach ((string templateId, (string name, int count)) in beforeCounts)
        {
            int currentCount = afterCounts.GetValueOrDefault(templateId).Count;
            if (count > currentCount)
                removed.Add(new GameLabInventoryDeltaItem(templateId, name, count - currentCount));
        }

        return new GameLabActionDelta(
            after.RealmPoints - before.RealmPoints,
            after.Experience - before.Experience,
            added,
            removed,
            after.Messages.Skip(before.Messages.Count).ToList(),
            after.Dialogs.Skip(before.Dialogs.Count).ToList(),
            after.Quests
                .Where(afterQuest => before.Quests.All(beforeQuest => beforeQuest.Type != afterQuest.Type))
                .ToList());
    }

    private static Dictionary<string, (string Name, int Count)> CountInventory(
        IReadOnlyList<GameLabInventoryItem> inventory)
    {
        return inventory
            .GroupBy(item => item.TemplateId, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => (group.First().Name, group.Sum(item => item.Count)),
                StringComparer.Ordinal);
    }
}

public sealed record GameLabError(string Type, string Message, string Detail);

public sealed record GameLabReport(
    string RunId,
    int Seed,
    List<GameLabActionResult> Actions,
    List<GameLabError> Errors)
{
    public long ElapsedMilliseconds { get; internal set; }
    public int TicksAdvanced { get; internal set; }
}

internal sealed class GameLabServer : DOL.GS.GameServer
{
    private static readonly object StartupLock = new();

    private GameLabServer()
        : base(CreateConfiguration())
    {
        m_keepManager = new DOL.GS.Keeps.DefaultKeepManager();
    }

    public static DOL.GS.GameServer EnsureStarted()
    {
        lock (StartupLock)
        {
            if (Instance is null)
            {
                EnsureLogger();
                m_instance = new GameLabServer();
                Instance.Start();
            }

            FieldInfo? keepManagerField = typeof(DOL.GS.GameServer).GetField("m_keepManager", BindingFlags.Instance | BindingFlags.NonPublic);
            keepManagerField?.SetValue(Instance, new DOL.GS.Keeps.DefaultKeepManager());
            return Instance;
        }
    }

    public override bool Start() => true;

    public static void UseDatabase(IObjectDatabase? database)
    {
        FieldInfo? databaseField = typeof(DOL.GS.GameServer).GetField("m_database", BindingFlags.Instance | BindingFlags.NonPublic);
        databaseField?.SetValue(Instance, database);
    }

    private static GameServerConfiguration CreateConfiguration()
    {
        return new GameServerConfiguration
        {
            GMActionsLoggerName = "GMActions",
            CheatLoggerName = "Cheats",
            DualIPLoggerName = "DualIP",
            InventoryLoggerName = "Inventory",
            RootDirectory = AppContext.BaseDirectory
        };
    }

    private static void EnsureLogger()
    {
        FieldInfo? logField = typeof(DOL.GS.GameServer).GetField("log", BindingFlags.NonPublic | BindingFlags.Static);
        if (logField is null || logField.GetValue(null) is not null)
            return;

        DOL.Logging.Logger logger = DOL.Logging.LoggerManager.Create(typeof(DOL.GS.GameServer));
        logField.SetValue(null, logger);
        log = logger;
    }
}

internal sealed class GameLabLanguageManager : LanguageMgr
{
    protected override bool TryGetRawTranslation(
        out DbLanguageSystem translationObject,
        string language,
        string translationId)
    {
        string text = translationId switch
        {
            "GamePlayer.ReceiveItem.Receive" => "You receive {0}.",
            "GamePlayer.ReceiveItem.ReceiveFrom" => "You receive {0} from {1}.",
            "GamePlayer.GainRealmPoints.YouGet" => "You get {0} realm points!",
            "GameObject.Interact.TooFarAway" => "You are too far away to interact with {0}.",
            _ => translationId
        };

        translationObject = new DbLanguageSystem
        {
            TranslationId = translationId,
            Text = text
        };
        translationObject.PrepareForFormatting();
        return true;
    }
}
