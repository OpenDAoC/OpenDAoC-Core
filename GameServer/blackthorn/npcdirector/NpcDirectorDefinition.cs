using System;
using System.Collections.Generic;
using Blackthorn.GS.SpellDirector;

namespace Blackthorn.GS.NpcDirector;

public sealed class NpcDirectorDefinition
{
    public DirectorVisibility Visibility { get; init; } = DirectorVisibility.Live;
    public string Id { get; init; }
    public int Version { get; init; }
    public string Name { get; init; }
    public ushort Model { get; init; }
    public byte Level { get; init; }
    public byte Size { get; init; } = 50;
    public byte Realm { get; init; }
    public short Speed { get; init; } = 200;
    public string GuildName { get; init; } = string.Empty;
    public NpcDirectorSpawnDefinition Spawn { get; init; }
    public int ThinkInterval { get; init; } = 500;
    public bool Passive { get; init; }
    public IReadOnlyDictionary<string, string> InitialState { get; init; } = new Dictionary<string, string>();
    public IReadOnlyList<NpcDirectorEventDefinition> Events { get; init; } = Array.Empty<NpcDirectorEventDefinition>();
    public IReadOnlyList<NpcDirectorCueDefinition> Cues { get; init; } = Array.Empty<NpcDirectorCueDefinition>();
    public IReadOnlyList<SpellDirectorDefinition> Spells { get; init; } = SpellDirectorDefinitionExtensions.Empty;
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
    public int Number { get; init; }
    public int SecondaryNumber { get; init; }
    public int DelayMs { get; init; }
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
    DespawnSummons,
    ResetEncounter
}
