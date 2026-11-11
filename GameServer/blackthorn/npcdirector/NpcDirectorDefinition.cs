using System;
using System.Collections.Generic;
using Blackthorn.GS.SpellDirector;
using DOL.GS;

namespace Blackthorn.GS.NpcDirector;

public sealed class NpcDirectorDefinition
{
    public string SourceFile { get; init; }
    public DirectorVisibility Visibility { get; init; } = DirectorVisibility.Live;
    public string Id { get; init; }
    public int Version { get; init; }
    public string ClassType { get; init; } = typeof(GameNPC).FullName;
    public string Name { get; init; }
    public ushort Model { get; init; }
    public byte Level { get; init; }
    public byte Size { get; init; } = 50;
    public int HealthMultiplier { get; init; } = 1;
    public byte Realm { get; init; }
    public int FactionId { get; init; }
    public bool FactionSpecified { get; init; }
    public ushort BodyType { get; init; }
    public bool BodyTypeSpecified { get; init; }
    public eDamageType MeleeDamageType { get; init; } = eDamageType.Slash;
    public bool MeleeDamageTypeSpecified { get; init; }
    public bool Social { get; init; }
    public uint Flags { get; init; }
    public bool ProtectFromNpcAttacks { get; init; }
    public short Speed { get; init; } = 200;
    public string GuildName { get; init; } = string.Empty;
    public int RespawnInterval { get; init; } = -1;
    // Settable so a GM-placed spawn override (directoroverload "spawn:<id>") can replace the XML spawn.
    public NpcDirectorSpawnDefinition Spawn { get; internal set; }
    public int ThinkInterval { get; init; } = 500;
    public bool Passive { get; init; }
    public int AggroLevel { get; init; } = 100;
    public int AggroRange { get; init; } = 500;
    public bool CloakHoodUp { get; init; }
    public string EquipmentTemplateID { get; init; }
    public bool EquipmentSpecified { get; init; }
    public IReadOnlyDictionary<string, string> InitialState { get; init; } = new Dictionary<string, string>();
    public IReadOnlyList<NpcDirectorEquipmentDefinition> Equipment { get; init; } = Array.Empty<NpcDirectorEquipmentDefinition>();
    public IReadOnlyList<NpcDirectorEventDefinition> Events { get; init; } = Array.Empty<NpcDirectorEventDefinition>();
    public IReadOnlyList<NpcDirectorCueDefinition> Cues { get; init; } = Array.Empty<NpcDirectorCueDefinition>();
    private volatile NpcDirectorEventIndex _eventIndex;
    internal NpcDirectorEventIndex EventIndex => _eventIndex ?? InitializeEventIndex();
    private NpcDirectorEventIndex InitializeEventIndex() => System.Threading.LazyInitializer.EnsureInitialized(ref _eventIndex, () => new(Events));
    public IReadOnlyList<SpellDirectorDefinition> Spells { get; init; } = SpellDirectorDefinitionExtensions.Empty;
}

public sealed class NpcDirectorEquipmentDefinition
{
    public eInventorySlot Slot { get; init; }
    public int Model { get; init; }
    public int Color { get; init; }
    public int Effect { get; init; }
    public int Extension { get; init; }
}

public sealed class NpcDirectorSpawnDefinition
{
    public ushort RegionId { get; init; }
    public int X { get; init; }
    public int Y { get; init; }
    public int Z { get; init; }
    public ushort Heading { get; init; }
}

public sealed class NpcDirectorEventDefinition
{
    public NpcDirectorEventType Type { get; init; }
    public string Phrase { get; init; }
    public string ItemId { get; init; }
    /// <summary>Optional quest objective progress required before a quest-scoped event may fire.</summary>
    public int? QuestProgress { get; init; }
    public IReadOnlyList<NpcDirectorConditionDefinition> Conditions { get; init; } = Array.Empty<NpcDirectorConditionDefinition>();
    public IReadOnlyList<NpcDirectorActionDefinition> Actions { get; init; } = Array.Empty<NpcDirectorActionDefinition>();
}

public sealed class NpcDirectorCueDefinition
{
    public string Id { get; init; }
    public bool OncePerCombat { get; init; }
    public int MinimumIntervalMs { get; init; }
    public int MaximumIntervalMs { get; init; }
    public IReadOnlyList<NpcDirectorConditionDefinition> Conditions { get; init; } = Array.Empty<NpcDirectorConditionDefinition>();
    public IReadOnlyList<NpcDirectorActionDefinition> Actions { get; init; } = Array.Empty<NpcDirectorActionDefinition>();
}

public sealed class NpcDirectorConditionDefinition
{
    public NpcDirectorConditionType Type { get; init; }
    public string Name { get; init; }
    public string Value { get; init; }
    public int Number { get; init; }
}

public sealed class NpcDirectorActionDefinition
{
    public NpcDirectorActionType Type { get; init; }
    public string Target { get; init; }
    public string Value { get; init; }
    public string Text { get; init; }
    public bool ResetAtTether { get; init; }
    public NpcDirectorSpawnDefinition Spawn { get; init; }
    public int Number { get; init; }
    public int SecondaryNumber { get; init; }
    public int DelayMs { get; init; }
    public int InnerRadius { get; init; }
    public IReadOnlyList<string> TextOptions { get; init; } = Array.Empty<string>();
}

public enum NpcDirectorEventType
{
    Spawn,
    Interact,
    Whisper,
    ReceiveItem,
    Aggro,
    CombatEnd,
    Reset,
    Death,
    Reload
}

public enum NpcDirectorConditionType
{
    InCombat,
    NotInCombat,
    HealthAtOrBelow,
    HealthAbove,
    HasTarget,
    StateIs,
    ChallengerIsEventPlayer,
    EventPlayerWithin,
    DbPathExists,
    TimerRunning,
    TimerElapsed
}

public enum NpcDirectorActionType
{
    Say,
    SayToPlayer,
    SayRandomToPlayer,
    Broadcast,
    SetState,
    ClearState,
    RememberEventPlayer,
    StartAttack,
    StopAttack,
    Cast,
    StartTimer,
    CancelTimer,
    FollowDbPath,
    ReturnToSpawn,
    RestoreHealth,
    Emote,
    AddThreat,
    ClearThreat,
    TurnTo,
    FollowTarget,
    StopFollowing,
    SetModel,
    SetSize,
    SwitchWeapon,
    PlayEffect,
    SpawnNpcTemplate,
    SpawnNpcDirector,
    DespawnSummons,
    ResetEncounter,
    StartQuest,
    RememberTarget,
    AreaDamage
}

/// <summary>Compiled once per shared definition, preserving authored order within each event key.</summary>
internal sealed class NpcDirectorEventIndex
{
    private readonly Dictionary<NpcDirectorEventType, List<NpcDirectorEventDefinition>> _byType = new();
    private readonly Dictionary<string, List<NpcDirectorEventDefinition>> _whispers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<NpcDirectorEventDefinition>> _items = new(StringComparer.OrdinalIgnoreCase);

    internal NpcDirectorEventIndex(IReadOnlyList<NpcDirectorEventDefinition> events)
    {
        for (int i = 0; i < events.Count; i++)
        {
            NpcDirectorEventDefinition entry = events[i];
            if (entry.Type == NpcDirectorEventType.Whisper) Add(_whispers, entry.Phrase ?? string.Empty, entry);
            else if (entry.Type == NpcDirectorEventType.ReceiveItem) Add(_items, entry.ItemId ?? string.Empty, entry);
            else Add(_byType, entry.Type, entry);
        }
    }

    private static void Add<T>(Dictionary<T, List<NpcDirectorEventDefinition>> index, T key, NpcDirectorEventDefinition entry)
    {
        if (!index.TryGetValue(key, out List<NpcDirectorEventDefinition> entries)) index[key] = entries = new();
        entries.Add(entry);
    }

    internal IReadOnlyList<NpcDirectorEventDefinition> Get(NpcDirectorEventType type, string key = null)
    {
        List<NpcDirectorEventDefinition> entries;
        bool found = type == NpcDirectorEventType.Whisper ? _whispers.TryGetValue(key ?? string.Empty, out entries)
            : type == NpcDirectorEventType.ReceiveItem ? _items.TryGetValue(key ?? string.Empty, out entries)
            : _byType.TryGetValue(type, out entries);
        return found ? entries : Array.Empty<NpcDirectorEventDefinition>();
    }
}
