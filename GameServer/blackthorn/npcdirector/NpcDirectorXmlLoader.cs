using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml;
using System.Xml.Linq;
using DOL.GS;
using DOL.GS.PacketHandler;
using Blackthorn.GS.SpellDirector;

namespace Blackthorn.GS.NpcDirector;

public sealed class NpcDirectorLoadException : Exception
{
    public string SourcePath { get; }
    public int Line { get; }
    public int Column { get; }

    public NpcDirectorLoadException(string sourcePath, XObject node, string message)
        : base(Format(sourcePath, node, message))
    {
        SourcePath = sourcePath;
        if (node is IXmlLineInfo info && info.HasLineInfo())
        {
            Line = info.LineNumber;
            Column = info.LinePosition;
        }
    }

    private static string Format(string sourcePath, XObject node, string message)
    {
        if (node is IXmlLineInfo info && info.HasLineInfo())
            return $"{sourcePath}({info.LineNumber},{info.LinePosition}): {message}";
        return $"{sourcePath}: {message}";
    }
}

public static class NpcDirectorXmlLoader
{
    private static readonly HashSet<string> ForbiddenCoordinateAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "x", "y", "z", "region", "regionId", "heading", "destinationX", "destinationY", "destinationZ"
    };

    public static NpcDirectorDefinition LoadFile(string path)
    {
        using FileStream stream = File.OpenRead(path);
        XDocument document = XDocument.Load(stream, LoadOptions.SetLineInfo);
        return Parse(document, path);
    }

    public static NpcDirectorDefinition Parse(string xml, string sourcePath = "<memory>")
    {
        XDocument document = XDocument.Parse(xml, LoadOptions.SetLineInfo);
        return Parse(document, sourcePath);
    }

    private static NpcDirectorDefinition Parse(XDocument document, string sourcePath)
    {
        XElement root = document.Root ?? throw new NpcDirectorLoadException(sourcePath, document, "Missing <npc> root element.");
        if (root.Name.LocalName != "npc")
            throw Error(sourcePath, root, "Root element must be <npc>.");

        RejectRawMovementCoordinates(root, sourcePath);

        DirectorVisibility visibility = ParseVisibility(root, sourcePath);
        string id = Required(root, "id", sourcePath);
        if (id.Length > 255)
            throw Error(sourcePath, root, "NPC id must fit the Mob_ID database key (at most 255 characters).");
        int version = OptionalInt(root, "version", 1, sourcePath, 1, int.MaxValue);
        string classType = Optional(root, "classType", typeof(GameNPC).FullName).Trim();
        if (classType.Length == 0)
            throw Error(sourcePath, root, "Attribute 'classType' cannot be empty.");
        string name = Required(root, "name", sourcePath);
        ushort model = (ushort)RequiredInt(root, "model", sourcePath, 1, ushort.MaxValue);
        byte level = (byte)RequiredInt(root, "level", sourcePath, 1, byte.MaxValue);
        byte size = (byte)OptionalInt(root, "size", 50, sourcePath, 1, byte.MaxValue);
        byte realm = (byte)OptionalInt(root, "realm", 0, sourcePath, 0, 3);
        bool factionSpecified = root.Attribute("factionId") != null;
        int factionId = OptionalInt(root, "factionId", 0, sourcePath, 0, int.MaxValue);
        bool bodyTypeSpecified = root.Attribute("bodyType") != null;
        string bodyTypeName = Optional(root, "bodyType", NpcTemplateMgr.eBodyType.None.ToString());
        if (!Enum.TryParse(bodyTypeName, true, out NpcTemplateMgr.eBodyType bodyType) || !Enum.IsDefined(bodyType))
            throw Error(sourcePath, root, $"Unknown body type '{bodyTypeName}'.");
        bool meleeDamageTypeSpecified = root.Attribute("meleeDamageType") != null;
        string meleeDamageTypeName = Optional(root, "meleeDamageType", eDamageType.Slash.ToString());
        if (!Enum.TryParse(meleeDamageTypeName, true, out eDamageType meleeDamageType) || !Enum.IsDefined(meleeDamageType))
            throw Error(sourcePath, root, $"Unknown melee damage type '{meleeDamageTypeName}'.");
        bool social = OptionalBool(root, "social", false, sourcePath);
        uint flags = OptionalUInt(root, "flags", 0, sourcePath);
        bool protectFromNpcAttacks = OptionalBool(root, "protectFromNpcAttacks", false, sourcePath);
        short speed = (short)OptionalInt(root, "speed", 200, sourcePath, 0, short.MaxValue);
        string guildName = Optional(root, "guild", string.Empty);
        int respawnInterval = OptionalDuration(root, "respawnInterval", -1, sourcePath);
        NpcDirectorSpawnDefinition spawn = ParseSpawn(root.Element("spawn"), sourcePath);
        int thinkInterval = OptionalInt(root, "thinkInterval", 500, sourcePath, 100, 60000);
        bool cloakHoodUp = OptionalBool(root, "cloakHoodUp", false, sourcePath);

        List<NpcDirectorEventDefinition> events = new();
        List<NpcDirectorCueDefinition> cues = new();
        Dictionary<string, string> initialState = ParseInitialState(root.Element("state"), sourcePath);
        IReadOnlyList<NpcDirectorEquipmentDefinition> equipment = ParseEquipment(root.Element("equipment"), sourcePath);
        string equipmentTemplateId = ParseEquipmentTemplate(root.Element("equiptemplate"), sourcePath);
        if (!string.IsNullOrEmpty(equipmentTemplateId) && equipment.Count > 0)
            throw Error(sourcePath, root, "An NPC cannot declare both <equiptemplate> and <equipment>.");
        foreach (XElement child in root.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "spawn":
                case "state":
                case "behaviors":
                case "equipment":
                case "equiptemplate":
                case "spells":
                    break;
                case "on-spawn": events.Add(ParseEvent(child, NpcDirectorEventType.Spawn, sourcePath)); break;
                case "on-interact": events.Add(ParseEvent(child, NpcDirectorEventType.Interact, sourcePath)); break;
                case "on-whisper": events.Add(ParseEvent(child, NpcDirectorEventType.Whisper, sourcePath)); break;
                case "on-receive-item": events.Add(ParseEvent(child, NpcDirectorEventType.ReceiveItem, sourcePath)); break;
                case "on-aggro": events.Add(ParseEvent(child, NpcDirectorEventType.Aggro, sourcePath)); break;
                case "on-combat-end": events.Add(ParseEvent(child, NpcDirectorEventType.CombatEnd, sourcePath)); break;
                case "on-reset": events.Add(ParseEvent(child, NpcDirectorEventType.Reset, sourcePath)); break;
                case "on-death": events.Add(ParseEvent(child, NpcDirectorEventType.Death, sourcePath)); break;
                case "on-reload": events.Add(ParseEvent(child, NpcDirectorEventType.Reload, sourcePath)); break;
                case "cue": cues.Add(ParseCue(child, sourcePath)); break;
                default: throw Error(sourcePath, child, $"Unknown NPC Director element <{child.Name.LocalName}>.");
            }
        }

        HashSet<string> cueIds = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < cues.Count; i++)
            if (!cueIds.Add(cues[i].Id)) throw Error(sourcePath, root, $"Duplicate cue id '{cues[i].Id}'.");

        bool passive = false;
        bool aggressive = false;
        int aggroLevel = 100;
        int aggroRange = 500;
        XElement behaviors = root.Element("behaviors");
        if (behaviors != null)
        {
            foreach (XElement behavior in behaviors.Elements())
            {
                switch (behavior.Name.LocalName)
                {
                    case "passive":
                        if (aggressive)
                            throw Error(sourcePath, behavior, "<behaviors> cannot declare both <passive> and <aggressive>.");
                        passive = true;
                        break;
                    case "aggressive":
                        if (passive)
                            throw Error(sourcePath, behavior, "<behaviors> cannot declare both <passive> and <aggressive>.");
                        aggressive = true;
                        aggroLevel = OptionalInt(behavior, "aggroLevel", 100, sourcePath, 0, 100);
                        aggroRange = OptionalInt(behavior, "aggroRange", 500, sourcePath, 0, 65535);
                        break;
                    default:
                        throw Error(sourcePath, behavior, $"Unknown behavior <{behavior.Name.LocalName}> in the initial block set.");
                }
            }
        }

        return new NpcDirectorDefinition
        {
            SourceFile = sourcePath,
            Visibility = visibility,
            Id = id,
            Version = version,
            ClassType = classType,
            Name = name,
            Model = model,
            Level = level,
            Size = size,
            HealthMultiplier = OptionalInt(root, "healthMultiplier", 1, sourcePath, 1, 20),
            Realm = realm,
            FactionId = factionId,
            FactionSpecified = factionSpecified,
            BodyType = (ushort)bodyType,
            BodyTypeSpecified = bodyTypeSpecified,
            MeleeDamageType = meleeDamageType,
            MeleeDamageTypeSpecified = meleeDamageTypeSpecified,
            Social = social,
            Flags = flags,
            ProtectFromNpcAttacks = protectFromNpcAttacks,
            Speed = speed,
            GuildName = guildName,
            RespawnInterval = respawnInterval,
            Spawn = spawn,
            ThinkInterval = thinkInterval,
            Passive = passive,
            AggroLevel = aggroLevel,
            AggroRange = aggroRange,
            CloakHoodUp = cloakHoodUp,
            EquipmentTemplateID = equipmentTemplateId,
            EquipmentSpecified = root.Element("equipment") != null || root.Element("equiptemplate") != null,
            InitialState = initialState,
            Equipment = equipment,
            Events = events,
            Cues = cues,
            Spells = root.Element("spells") is XElement spells ? SpellDirectorXmlLoader.ParseContainer(spells, sourcePath) : SpellDirectorDefinitionExtensions.Empty
        };
    }

    private static DirectorVisibility ParseVisibility(XElement root, string sourcePath)
    {
        return Optional(root, "visibility", "live").Trim().ToLowerInvariant() switch
        {
            "draft" => DirectorVisibility.Draft,
            "archived" => DirectorVisibility.Archived,
            "live" => DirectorVisibility.Live,
            _ => throw Error(sourcePath, root, "Attribute 'visibility' must be draft, archived, or live.")
        };
    }

    private static NpcDirectorSpawnDefinition ParseSpawn(XElement element, string sourcePath)
    {
        if (element == null)
            return null;
        return new NpcDirectorSpawnDefinition
        {
            RegionId = (ushort)RequiredInt(element, "regionId", sourcePath, 1, ushort.MaxValue),
            X = RequiredInt(element, "x", sourcePath, 0, int.MaxValue),
            Y = RequiredInt(element, "y", sourcePath, 0, int.MaxValue),
            Z = RequiredInt(element, "z", sourcePath, int.MinValue, int.MaxValue),
            Heading = (ushort)OptionalInt(element, "heading", 0, sourcePath, 0, 4095)
        };
    }

    private static Dictionary<string, string> ParseInitialState(XElement parent, string sourcePath)
    {
        Dictionary<string, string> result = new(StringComparer.OrdinalIgnoreCase);
        if (parent == null)
            return result;

        foreach (XElement element in parent.Elements())
        {
            if (element.Name.LocalName is not ("boolean" or "integer" or "decimal" or "string" or "duration" or "entity"))
                throw Error(sourcePath, element, $"Unknown state type <{element.Name.LocalName}>.");
            string name = Required(element, "name", sourcePath);
            string initial = (string)element.Attribute("initial") ?? string.Empty;
            if (!result.TryAdd(name, initial))
                throw Error(sourcePath, element, $"State '{name}' is declared more than once.");
        }
        return result;
    }

    private static IReadOnlyList<NpcDirectorEquipmentDefinition> ParseEquipment(XElement parent, string sourcePath)
    {
        if (parent == null)
            return Array.Empty<NpcDirectorEquipmentDefinition>();

        List<NpcDirectorEquipmentDefinition> result = new();
        foreach (XElement element in parent.Elements())
        {
            if (element.Name.LocalName != "item")
                throw Error(sourcePath, element, "Only <item> is valid inside <equipment>.");

            string slotName = Required(element, "slot", sourcePath);
            if (!Enum.TryParse(slotName, true, out eInventorySlot slot) || slot == eInventorySlot.Invalid)
                throw Error(sourcePath, element, $"Unknown equipment slot '{slotName}'.");

            result.Add(new NpcDirectorEquipmentDefinition
            {
                Slot = slot,
                Model = RequiredInt(element, "model", sourcePath, 1, 65535),
                Color = OptionalInt(element, "color", 0, sourcePath, 0, 65535),
                Effect = OptionalInt(element, "effect", 0, sourcePath, 0, 65535),
                Extension = OptionalInt(element, "extension", 0, sourcePath, 0, 255)
            });
        }

        return result;
    }

    private static string ParseEquipmentTemplate(XElement element, string sourcePath)
    {
        if (element == null)
            return null;

        string id = ((string)element.Attribute("id") ?? string.Empty).Trim();
        if (id.Length == 0)
            throw Error(sourcePath, element, "<equiptemplate> requires a non-empty 'id' attribute.");

        return id;
    }

    private static NpcDirectorEventDefinition ParseEvent(XElement element, NpcDirectorEventType type, string sourcePath, bool allowQuestActions = false)
    {
        return new NpcDirectorEventDefinition
        {
            Type = type,
            Phrase = type == NpcDirectorEventType.Whisper ? Required(element, "phrase", sourcePath) : null,
            ItemId = type == NpcDirectorEventType.ReceiveItem ? Required(element, "itemId", sourcePath) : null,
            QuestProgress = type == NpcDirectorEventType.ReceiveItem && element.Attribute("progress") != null
                ? OptionalInt(element, "progress", 0, sourcePath, 0, int.MaxValue)
                : null,
            Conditions = ParseConditions(element.Element("conditions"), sourcePath),
            Actions = ParseActions(element.Element("actions") ?? element, sourcePath, allowQuestActions)
        };
    }

    private static NpcDirectorCueDefinition ParseCue(XElement element, string sourcePath)
    {
        string id = Required(element, "id", sourcePath);
        XElement repeat = element.Element("repeat");
        XElement actionsParent = repeat ?? element.Element("actions") ?? throw Error(sourcePath, element, "A cue requires <actions> or <repeat>.");
        int minimum = 0;
        int maximum = 0;
        if (repeat != null)
        {
            string every = (string)repeat.Attribute("every");
            if (!string.IsNullOrWhiteSpace(every))
                minimum = maximum = ParseDuration(every, repeat, sourcePath);
            else
            {
                minimum = ParseDuration(Required(repeat, "minimum", sourcePath), repeat, sourcePath);
                maximum = ParseDuration(Required(repeat, "maximum", sourcePath), repeat, sourcePath);
                if (maximum < minimum)
                    throw Error(sourcePath, repeat, "repeat maximum must be greater than or equal to minimum.");
            }
        }

        return new NpcDirectorCueDefinition
        {
            Id = id,
            OncePerCombat = OptionalBool(element, "oncePerCombat", false, sourcePath),
            MinimumIntervalMs = minimum,
            MaximumIntervalMs = maximum,
            Conditions = ParseConditions(element.Element("conditions"), sourcePath),
            Actions = ParseActions(actionsParent, sourcePath)
        };
    }

    private static IReadOnlyList<NpcDirectorConditionDefinition> ParseConditions(XElement parent, string sourcePath)
    {
        if (parent == null)
            return Array.Empty<NpcDirectorConditionDefinition>();

        List<NpcDirectorConditionDefinition> result = new();
        foreach (XElement element in parent.Elements())
        {
            NpcDirectorConditionDefinition condition = element.Name.LocalName switch
            {
                "in-combat" => new() { Type = NpcDirectorConditionType.InCombat },
                "not-in-combat" => new() { Type = NpcDirectorConditionType.NotInCombat },
                "has-target" => new() { Type = NpcDirectorConditionType.HasTarget },
                "health-at-or-below" => new() { Type = NpcDirectorConditionType.HealthAtOrBelow, Number = RequiredInt(element, "percent", sourcePath, 0, 100) },
                "health-above" => new() { Type = NpcDirectorConditionType.HealthAbove, Number = RequiredInt(element, "percent", sourcePath, 0, 100) },
                "state-is" => new() { Type = NpcDirectorConditionType.StateIs, Name = Required(element, "name", sourcePath), Value = Required(element, "value", sourcePath) },
                "challenger-is-event-player" => new() { Type = NpcDirectorConditionType.ChallengerIsEventPlayer },
                "event-player-within" => new() { Type = NpcDirectorConditionType.EventPlayerWithin, Number = RequiredInt(element, "radius", sourcePath, 1, 65535) },
                "db-path-exists" => new() { Type = NpcDirectorConditionType.DbPathExists, Value = Required(element, "pathId", sourcePath) },
                "timer-running" => new() { Type = NpcDirectorConditionType.TimerRunning, Name = Required(element, "id", sourcePath) },
                "timer-elapsed" => new() { Type = NpcDirectorConditionType.TimerElapsed, Name = Required(element, "id", sourcePath) },
                _ => throw Error(sourcePath, element, $"Unknown condition <{element.Name.LocalName}>.")
            };
            result.Add(condition);
        }
        return result;
    }

    private static IReadOnlyList<NpcDirectorActionDefinition> ParseActions(XElement parent, string sourcePath, bool allowQuestActions = false)
    {
        List<NpcDirectorActionDefinition> result = new();
        foreach (XElement element in parent.Elements())
        {
            if (element.Name.LocalName is "conditions" or "repeat")
                continue;

            NpcDirectorActionDefinition action = element.Name.LocalName switch
            {
                "remember-target" => new() { Type = NpcDirectorActionType.RememberTarget, Target = Required(element, "as", sourcePath) },
                "area-damage" => ParseAreaDamage(element, sourcePath),
                "say" => new() { Type = NpcDirectorActionType.Say, Text = Text(element) },
                "say-to-player" => new() { Type = NpcDirectorActionType.SayToPlayer, Target = Optional(element, "target", "event-player"), Text = Text(element) },
                "say-random-to-player" => new() { Type = NpcDirectorActionType.SayRandomToPlayer, Target = Optional(element, "target", "event-player"), TextOptions = ParseRandomLines(element, sourcePath) },
                "broadcast" => new() { Type = NpcDirectorActionType.Broadcast, Number = OptionalInt(element, "radius", 4096, sourcePath, 1, 65535), Text = Text(element) },
                "set-state" => new() { Type = NpcDirectorActionType.SetState, Target = Required(element, "name", sourcePath), Value = Required(element, "value", sourcePath) },
                "clear-state" => new() { Type = NpcDirectorActionType.ClearState, Target = Required(element, "name", sourcePath) },
                "remember-event-player" => new() { Type = NpcDirectorActionType.RememberEventPlayer, Target = Required(element, "as", sourcePath) },
                "start-attack" => new() { Type = NpcDirectorActionType.StartAttack, Target = Optional(element, "target", "event-player"), DelayMs = OptionalDuration(element, "delay", 0, sourcePath), ResetAtTether = OptionalBool(element, "resetAtTether", false, sourcePath) },
                "stop-attack" => new() { Type = NpcDirectorActionType.StopAttack },
                "cast" => new() { Type = NpcDirectorActionType.Cast, Value = Optional(element, "spell", Optional(element, "spellId", string.Empty)) is string spell && !string.IsNullOrWhiteSpace(spell) ? spell : throw Error(sourcePath, element, "<cast> requires spell (a director key/name) or spellId (a database ID)."), Target = Optional(element, "target", "current-target"), DelayMs = OptionalDuration(element, "delay", 0, sourcePath) },
                "start-timer" => new() { Type = NpcDirectorActionType.StartTimer, Target = Required(element, "id", sourcePath), Number = ParseDuration(Required(element, "duration", sourcePath), element, sourcePath) },
                "cancel-timer" => new() { Type = NpcDirectorActionType.CancelTimer, Target = Required(element, "id", sourcePath) },
                "follow-db-path" => new() { Type = NpcDirectorActionType.FollowDbPath, Value = Required(element, "pathId", sourcePath), Number = OptionalInt(element, "speed", 0, sourcePath, 0, short.MaxValue) },
                "return-to-spawn" => new() { Type = NpcDirectorActionType.ReturnToSpawn, Number = OptionalInt(element, "speed", 0, sourcePath, 0, short.MaxValue) },
                "restore-health" => new() { Type = NpcDirectorActionType.RestoreHealth, Number = OptionalInt(element, "percent", 100, sourcePath, 1, 100) },
                "emote" => new() { Type = NpcDirectorActionType.Emote, DelayMs = OptionalDuration(element, "delay", 0, sourcePath), Value = ParseEmote(element, sourcePath) },
                "add-threat" => new() { Type = NpcDirectorActionType.AddThreat, Target = Optional(element, "target", "current-target"), Number = OptionalInt(element, "amount", 100, sourcePath, 1, int.MaxValue) },
                "clear-threat" => new() { Type = NpcDirectorActionType.ClearThreat },
                "turn-to" => new() { Type = NpcDirectorActionType.TurnTo, Target = Optional(element, "target", "current-target"), Number = OptionalDuration(element, "duration", 0, sourcePath) },
                "follow-target" => ParseFollowTarget(element, sourcePath),
                "stop-following" => new() { Type = NpcDirectorActionType.StopFollowing },
                "set-model" => new() { Type = NpcDirectorActionType.SetModel, Number = RequiredInt(element, "model", sourcePath, 1, ushort.MaxValue) },
                "set-size" => new() { Type = NpcDirectorActionType.SetSize, Number = RequiredInt(element, "size", sourcePath, 1, byte.MaxValue) },
                "switch-weapon" => new() { Type = NpcDirectorActionType.SwitchWeapon, Value = ParseWeaponSlot(element, sourcePath) },
                "play-effect" => new() { Type = NpcDirectorActionType.PlayEffect, DelayMs = OptionalDuration(element, "delay", 0, sourcePath), Value = RequiredInt(element, "effectId", sourcePath, 1, ushort.MaxValue).ToString(CultureInfo.InvariantCulture), Target = Optional(element, "target", "self"), Number = OptionalInt(element, "radius", 4096, sourcePath, 1, 65535) },
                "spawn-npc-template" => new() { Type = NpcDirectorActionType.SpawnNpcTemplate, Value = RequiredInt(element, "templateId", sourcePath, 1, int.MaxValue).ToString(CultureInfo.InvariantCulture), Target = Optional(element, "target", "current-target"), Number = OptionalInt(element, "count", 1, sourcePath, 1, 50), SecondaryNumber = OptionalInt(element, "radius", 200, sourcePath, 0, 5000) },
                "spawn-npc-director" => new() { Type = NpcDirectorActionType.SpawnNpcDirector, Value = Required(element, "definitionId", sourcePath), Target = Optional(element, "target", "current-target"), Number = OptionalInt(element, "count", 1, sourcePath, 1, 50), SecondaryNumber = OptionalInt(element, "radius", 200, sourcePath, 0, 5000), Spawn = ParseActionSpawn(element, sourcePath) },
                "despawn-summons" => new() { Type = NpcDirectorActionType.DespawnSummons },
                "reset-encounter" => new() { Type = NpcDirectorActionType.ResetEncounter },
                "start-quest" when allowQuestActions => new() { Type = NpcDirectorActionType.StartQuest, Value = Required(element, "questId", sourcePath) },
                _ => throw Error(sourcePath, element, $"Unknown action <{element.Name.LocalName}>.")
            };
            result.Add(action);
        }
        return result;
    }

    private static NpcDirectorActionDefinition ParseAreaDamage(XElement element, string sourcePath)
    {
        int radius = RequiredInt(element, "radius", sourcePath, 1, 4096);
        int inner = OptionalInt(element, "innerRadius", 0, sourcePath, 0, 4095);
        if (inner >= radius) throw Error(sourcePath, element, "innerRadius must be smaller than radius.");
        return new() { Type = NpcDirectorActionType.AreaDamage,
            Target = Optional(element, "target", "self"), Number = radius, InnerRadius = inner,
            Value = OptionalInt(element, "effectId", 0, sourcePath, 0, ushort.MaxValue).ToString(CultureInfo.InvariantCulture),
            SecondaryNumber = RequiredInt(element, "healthPercent", sourcePath, 1, 75),
            DelayMs = OptionalDuration(element, "delay", 0, sourcePath) };
    }

    private static string ParseEmote(XElement element, string sourcePath)
    {
        string value = Required(element, "name", sourcePath);
        if (!Enum.TryParse(value, true, out eEmote parsed) || !Enum.IsDefined(parsed))
            throw Error(sourcePath, element, $"Unknown emote '{value}'.");
        return parsed.ToString();
    }

    /// <summary>Parses the player-scoped event subset embedded by Quest Director steps.</summary>
    public static IReadOnlyList<NpcDirectorEventDefinition> ParseQuestEvents(XElement npcElement, string sourcePath, bool allowEmpty = false)
    {
        RejectRawMovementCoordinates(npcElement, sourcePath);
        List<NpcDirectorEventDefinition> events = new();
        foreach (XElement child in npcElement.Elements())
        {
            switch (child.Name.LocalName)
            {
                // Child-quest selection is a player whisper flow. Other event types do not
                // return pending quest starts to the Quest Director dispatcher.
                case "on-interact": events.Add(ParseEvent(child, NpcDirectorEventType.Interact, sourcePath)); break;
                case "on-whisper": events.Add(ParseEvent(child, NpcDirectorEventType.Whisper, sourcePath, allowQuestActions: true)); break;
                case "on-receive-item": events.Add(ParseEvent(child, NpcDirectorEventType.ReceiveItem, sourcePath)); break;
                case "on-death": events.Add(ParseEvent(child, NpcDirectorEventType.Death, sourcePath)); break;
                default: throw Error(sourcePath, child, $"Quest-scoped NPC behavior only supports <on-interact>, <on-whisper>, <on-receive-item>, and <on-death>, not <{child.Name.LocalName}>.");
            }
        }
        if (events.Count == 0 && !allowEmpty)
            throw Error(sourcePath, npcElement, "A quest-scoped <npc> requires at least one event.");
        foreach (NpcDirectorEventDefinition eventDefinition in events)
        foreach (NpcDirectorActionDefinition action in eventDefinition.Actions)
            if (action.DelayMs > 0)
                throw Error(sourcePath, npcElement, "Quest-scoped NPC actions cannot use delay yet; delayed actions require the standalone NPC Director tick lifecycle.");
        return events;
    }

    private static string ParseWeaponSlot(XElement element, string sourcePath)
    {
        string value = Required(element, "slot", sourcePath);
        if (!Enum.TryParse(value, true, out eActiveWeaponSlot parsed) || !Enum.IsDefined(parsed))
            throw Error(sourcePath, element, $"Unknown weapon slot '{value}'.");
        return parsed.ToString();
    }

    private static NpcDirectorActionDefinition ParseFollowTarget(XElement element, string sourcePath)
    {
        int minimum = OptionalInt(element, "minimumDistance", 100, sourcePath, 0, 65535);
        int maximum = OptionalInt(element, "maximumDistance", 5000, sourcePath, 1, 65535);
        if (maximum < minimum)
            throw Error(sourcePath, element, "maximumDistance must be greater than or equal to minimumDistance.");
        return new NpcDirectorActionDefinition
        {
            Type = NpcDirectorActionType.FollowTarget,
            Target = Optional(element, "target", "current-target"),
            Number = minimum,
            SecondaryNumber = maximum
        };
    }

    private static NpcDirectorSpawnDefinition ParseActionSpawn(XElement element, string sourcePath)
    {
        if (element.Attribute("regionId") == null && element.Attribute("x") == null &&
            element.Attribute("y") == null && element.Attribute("z") == null && element.Attribute("heading") == null)
            return null;

        if (element.Attribute("regionId") == null || element.Attribute("x") == null ||
            element.Attribute("y") == null || element.Attribute("z") == null)
            throw Error(sourcePath, element, "<spawn-npc-director> explicit placement requires regionId, x, y, and z.");

        return ParseSpawn(element, sourcePath);
    }

    private static IReadOnlyList<string> ParseRandomLines(XElement element, string sourcePath)
    {
        List<string> lines = new();
        foreach (XElement child in element.Elements())
        {
            if (child.Name.LocalName != "line")
                throw Error(sourcePath, child, "<say-random-to-player> only accepts <line> children.");
            string text = Text(child);
            if (string.IsNullOrWhiteSpace(text))
                throw Error(sourcePath, child, "Random dialogue lines cannot be empty.");
            lines.Add(text);
        }
        if (lines.Count == 0)
            throw Error(sourcePath, element, "<say-random-to-player> requires at least one <line>.");
        return lines;
    }

    private static void RejectRawMovementCoordinates(XElement root, string sourcePath)
    {
        foreach (XElement element in root.DescendantsAndSelf())
        {
            if (element.Name.LocalName == "spawn")
                continue;
            foreach (XAttribute attribute in element.Attributes())
            {
                bool explicitSummonPlacement = element.Name.LocalName.Equals("spawn-npc-director", StringComparison.OrdinalIgnoreCase) &&
                    attribute.Name.LocalName is "regionId" or "x" or "y" or "z" or "heading";
                if (ForbiddenCoordinateAttributes.Contains(attribute.Name.LocalName) && !explicitSummonPlacement)
                    throw Error(sourcePath, attribute, $"Raw coordinate attribute '{attribute.Name.LocalName}' is forbidden. Use a database path or an entity-relative action.");
            }

            if (element.Name.LocalName is "move-to" or "walk-to" or "path-to")
                throw Error(sourcePath, element, $"<{element.Name.LocalName}> is forbidden. Fixed world movement must use <follow-db-path pathId=\"...\"/>.");
        }
    }

    private static int OptionalDuration(XElement element, string name, int fallback, string sourcePath)
    {
        string value = (string)element.Attribute(name);
        return string.IsNullOrWhiteSpace(value) ? fallback : ParseDuration(value, element, sourcePath);
    }

    internal static int ParseDuration(string value, XObject node, string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw Error(sourcePath, node, "Duration cannot be empty.");
        string text = value.Trim().ToLowerInvariant();
        double multiplier = 1;
        if (text.EndsWith("ms", StringComparison.Ordinal)) { text = text[..^2]; multiplier = 1; }
        else if (text.EndsWith("s", StringComparison.Ordinal)) { text = text[..^1]; multiplier = 1000; }
        else if (text.EndsWith("m", StringComparison.Ordinal)) { text = text[..^1]; multiplier = 60000; }
        else if (text.EndsWith("h", StringComparison.Ordinal)) { text = text[..^1]; multiplier = 3600000; }
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) || number < 0)
            throw Error(sourcePath, node, $"Invalid duration '{value}'. Use ms, s, m, or h.");
        double milliseconds = number * multiplier;
        if (milliseconds > int.MaxValue)
            throw Error(sourcePath, node, $"Duration '{value}' is too large.");
        return (int)milliseconds;
    }

    private static string Text(XElement element) => element.Value.Trim();
    private static string Optional(XElement element, string name, string fallback) => (string)element.Attribute(name) ?? fallback;
    private static string Required(XElement element, string name, string sourcePath) =>
        string.IsNullOrWhiteSpace((string)element.Attribute(name))
            ? throw Error(sourcePath, element, $"<{element.Name.LocalName}> requires attribute '{name}'.")
            : ((string)element.Attribute(name)).Trim();
    private static int RequiredInt(XElement element, string name, string sourcePath, int min, int max) => ParseInt(Required(element, name, sourcePath), element, name, sourcePath, min, max);
    private static int OptionalInt(XElement element, string name, int fallback, string sourcePath, int min, int max)
    {
        string value = (string)element.Attribute(name);
        return string.IsNullOrWhiteSpace(value) ? fallback : ParseInt(value, element, name, sourcePath, min, max);
    }
    private static uint OptionalUInt(XElement element, string name, uint fallback, string sourcePath)
    {
        string value = (string)element.Attribute(name);
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        if (!uint.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint parsed))
            throw Error(sourcePath, element, $"Attribute '{name}' must be an unsigned integer.");
        return parsed;
    }
    private static int ParseInt(string value, XElement element, string name, string sourcePath, int min, int max)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) || parsed < min || parsed > max)
            throw Error(sourcePath, element, $"Attribute '{name}' must be an integer from {min} to {max}.");
        return parsed;
    }
    private static bool OptionalBool(XElement element, string name, bool fallback, string sourcePath)
    {
        string value = (string)element.Attribute(name);
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        if (!bool.TryParse(value, out bool parsed)) throw Error(sourcePath, element, $"Attribute '{name}' must be true or false.");
        return parsed;
    }
    private static NpcDirectorLoadException Error(string sourcePath, XObject node, string message) => new(sourcePath, node, message);
}
