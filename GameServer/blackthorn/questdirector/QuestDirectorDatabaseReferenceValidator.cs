using System;
using System.Collections.Generic;
using System.Linq;
using Blackthorn.GS.NpcDirector;
using DOL.Database;
using Blackthorn.GS.SpellDirector;
using DOL.GS;

namespace Blackthorn.GS.QuestDirector;

public sealed class QuestDirectorReferenceRequirements
{
    public HashSet<string> Givers { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Npcs { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Mobs { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> MobNames { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Items { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> ItemTemplates { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Areas { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Paths { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Quests { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<int> Spells { get; } = new();
    public HashSet<int> NpcTemplates { get; } = new();
    public List<QuestDirectorKillReference> KillObjectives { get; } = new();

    public static QuestDirectorReferenceRequirements Collect(IReadOnlyDictionary<string, QuestDirectorDefinition> definitions)
    {
        QuestDirectorReferenceRequirements result = new();
        foreach (QuestDirectorDefinition quest in definitions.Values)
        {
            foreach (QuestDirectorItemDefinition item in quest.Items) Add(result.ItemTemplates, item.TemplateId);
            Add(result.Givers, quest.StartNpcId);
            foreach (QuestDirectorOfferNpc offerNpc in quest.OfferNpcs) Add(result.Givers, offerNpc.NpcId);
            CollectConditions(result, quest.Eligibility);
            CollectActions(result, quest.OnAccept);
            CollectActions(result, quest.OnDecline);
            foreach (QuestDirectorRewardItem reward in quest.Rewards.Items) Add(result.Items, reward.ItemId);
            CollectActions(result, quest.OnAbandon);
            foreach (QuestDirectorStep step in quest.Steps)
            {
                CollectConditions(result, step.Conditions);
                foreach (QuestDirectorObjective objective in step.Objectives)
                {
                    if (!string.IsNullOrWhiteSpace(objective.MapTarget))
                    {
                        if (objective.MapMatch.Equals("name", StringComparison.OrdinalIgnoreCase)) Add(result.MobNames, objective.MapTarget);
                        else Add(result.Mobs, objective.MapTarget);
                    }

                    switch (objective.Type)
                    {
                        case "interact-npc":
                        case "whisper-npc":
                            if (objective.Match.Equals("name", StringComparison.OrdinalIgnoreCase)) Add(result.MobNames, objective.Target);
                            else Add(result.Npcs, objective.Target);
                            break;
                        case "kill" when objective.Match.Equals("name", StringComparison.OrdinalIgnoreCase): Add(result.MobNames, objective.Target); break;
                        case "kill": Add(result.Mobs, objective.Target); break;
                        case "collect-item":
                        case "use-item":
                        case "equip-item": Add(result.Items, objective.ItemId); break;
                        case "deliver-item": Add(result.Npcs, objective.Target); Add(result.Items, objective.ItemId); break;
                        case "enter-area":
                            if (!objective.AreaId.StartsWith("description:", StringComparison.OrdinalIgnoreCase))
                                Add(result.Areas, objective.AreaId);
                            break;
                        case "quest-completed": Add(result.Quests, objective.Target); break;
                        case "encounter": Add(result.Npcs, objective.Target); break;
                    }
                    if (objective.Type.Equals("kill", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(objective.Target))
                        result.KillObjectives.Add(new QuestDirectorKillReference(quest.Id, step.Id, objective.Target, objective.Match));
                }
                CollectActions(result, step.OnStart);
                CollectActions(result, step.OnProgress);
                CollectActions(result, step.OnComplete);
                foreach (QuestDirectorTransition transition in step.Transitions)
                    CollectConditions(result, transition.Conditions);
                foreach (QuestDirectorNpcBehavior behavior in step.NpcBehaviors)
                {
                    if (behavior.Match.Equals("name", StringComparison.OrdinalIgnoreCase)) Add(result.MobNames, behavior.NpcId);
                    else Add(result.Npcs, behavior.NpcId);
                    CollectNpcEvents(result, behavior.Events);
                }
            }
        }
        return result;
    }

    private static void CollectNpcEvents(QuestDirectorReferenceRequirements result, IReadOnlyList<NpcDirectorEventDefinition> events)
    {
        foreach (NpcDirectorEventDefinition npcEvent in events)
        {
            if (npcEvent.Type == NpcDirectorEventType.ReceiveItem) Add(result.Items, npcEvent.ItemId);
            foreach (NpcDirectorConditionDefinition condition in npcEvent.Conditions)
                if (condition.Type == NpcDirectorConditionType.DbPathExists) Add(result.Paths, condition.Value);
            foreach (NpcDirectorActionDefinition action in npcEvent.Actions)
            {
                if (action.Type == NpcDirectorActionType.FollowDbPath) Add(result.Paths, action.Value);
                else if (action.Type == NpcDirectorActionType.Cast && int.TryParse(action.Value, out int spellId)) result.Spells.Add(spellId);
                else if (action.Type == NpcDirectorActionType.SpawnNpcTemplate && int.TryParse(action.Value, out int templateId)) result.NpcTemplates.Add(templateId);
                else if (action.Type == NpcDirectorActionType.StartQuest) Add(result.Quests, action.Value);
            }
        }
    }

    private static void CollectConditions(QuestDirectorReferenceRequirements result, IReadOnlyList<QuestDirectorCondition> conditions)
    {
        foreach (QuestDirectorCondition condition in conditions)
        {
            switch (condition.Type)
            {
                case "quest-completed":
                case "quest-active":
                case "quest-step": Add(result.Quests, condition.Value); break;
                case "quest-completed-any":
                    foreach (string questId in condition.Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) Add(result.Quests, questId);
                    break;
                case "has-item": Add(result.Items, condition.Value); break;
                case "in-area": Add(result.Areas, condition.Value); break;
                case "near-npc": Add(result.Npcs, condition.Value); break;
            }
        }
    }

    private static void CollectActions(QuestDirectorReferenceRequirements result, IReadOnlyList<QuestDirectorAction> actions)
    {
        foreach (QuestDirectorAction action in actions)
        {
            switch (action.Type)
            {
                case "say": Add(result.Npcs, action.Target); break;
                case "give-item":
                case "remove-item": Add(result.Items, action.Value); break;
                case "follow-db-path": Add(result.Npcs, action.Target); Add(result.Paths, action.Value); break;
                case "die-npc": Add(result.Npcs, action.Target); break;
                case "despawn-summons": Add(result.Npcs, action.Target); break;
                case "spawn-npc-director": Add(result.Npcs, action.Target); break;
                case "start-attack":
                    Add(result.Mobs, action.Value);
                    if (!string.Equals(action.Target, "event-player", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(action.Target, "self", StringComparison.OrdinalIgnoreCase))
                        Add(result.Npcs, action.Target);
                    break;
                case "start-quest": Add(result.Quests, action.Target); break;
            }
        }
    }

    private static void Add(HashSet<string> values, string value)
    {
        if (!string.IsNullOrWhiteSpace(value)) values.Add(value.Trim());
    }
}

public sealed record QuestDirectorKillReference(string QuestId, string StepId, string Target, string Match);

/// <summary>Validates one complete candidate registry with one bulk query per database table.</summary>
public sealed class QuestDirectorDatabaseReferenceValidator : IQuestDirectorIsolatingReferenceValidator
{
    // Some legacy encounters create their objective mobs directly from server scripts rather than
    // from a Mob row or an NPC Director definition. Keep this list deliberately narrow: accepting
    // arbitrary missing name targets would turn the reference validator into a no-op for typos.
    private static readonly HashSet<string> ScriptedMobNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "demonic minion",
        "Sister Blythe",
        "Bechard",
        "Silcharde",
        "Caithor"
    };

    // Set for the length of a BeginIsolatedValidation run on this thread, so the per-quest
    // ValidateDefinition calls read one up-front fetch instead of querying per quest.
    [ThreadStatic] private static PrefetchedReferenceSource _isolatedRunSource;

    public void ValidateBatch(IReadOnlyDictionary<string, QuestDirectorDefinition> definitions)
    {
        QuestDirectorReferenceRequirements required = QuestDirectorReferenceRequirements.Collect(definitions);
        ValidateRequirements(required, definitions, new DatabaseReferenceSource());
    }

    public void ValidateDefinition(QuestDirectorDefinition definition, IReadOnlyDictionary<string, QuestDirectorDefinition> allDefinitions)
    {
        Dictionary<string, QuestDirectorDefinition> single = new(StringComparer.OrdinalIgnoreCase) { [definition.Id] = definition };
        ReferenceSource source = _isolatedRunSource ?? (ReferenceSource)new DatabaseReferenceSource();
        ValidateRequirements(QuestDirectorReferenceRequirements.Collect(single), allDefinitions, source);
    }

    public IDisposable BeginIsolatedValidation(IReadOnlyDictionary<string, QuestDirectorDefinition> definitions)
    {
        PrefetchedReferenceSource previous = _isolatedRunSource;
        _isolatedRunSource = new PrefetchedReferenceSource(QuestDirectorReferenceRequirements.Collect(definitions));
        return new IsolatedRunScope(previous);
    }

    private sealed class IsolatedRunScope : IDisposable
    {
        private readonly PrefetchedReferenceSource _previous;
        public IsolatedRunScope(PrefetchedReferenceSource previous) => _previous = previous;
        public void Dispose() => _isolatedRunSource = _previous;
    }

    private static void ValidateRequirements(
        QuestDirectorReferenceRequirements required,
        IReadOnlyDictionary<string, QuestDirectorDefinition> allDefinitions,
        ReferenceSource source)
    {
        HashSet<string> requestedWorldObjects = WorldObjectIds(required);
        List<DbMob> referencedMobs = source.LoadMobs(requestedWorldObjects, required.MobNames);
        HashSet<string> knownWorldObjects = new(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < referencedMobs.Count; index++)
            knownWorldObjects.Add(referencedMobs[index].ObjectId);
        HashSet<string> knownItems = new(StringComparer.OrdinalIgnoreCase);
        foreach (QuestDirectorDefinition quest in allDefinitions.Values)
        foreach (QuestDirectorItemDefinition item in quest.Items) knownItems.Add(item.Id);
        if (required.Items.Count > 0)
            knownItems.UnionWith(source.FindItemTemplateIds(required.Items));
        HashSet<string> knownItemTemplates = new(StringComparer.OrdinalIgnoreCase);
        if (required.ItemTemplates.Count > 0)
            knownItemTemplates.UnionWith(source.FindItemTemplateIds(required.ItemTemplates));
        HashSet<string> knownAreas = new(StringComparer.OrdinalIgnoreCase);
        if (required.Areas.Count > 0)
            knownAreas.UnionWith(source.FindAreaIds(required.Areas));
        for (int index = 0; index < referencedMobs.Count; index++)
        {
            DbMob mob = referencedMobs[index];
            if (required.Areas.Contains(mob.ObjectId) && IsAreaController(mob.ClassType))
                knownAreas.Add(mob.ObjectId);
        }
        HashSet<string> knownPaths = new(StringComparer.OrdinalIgnoreCase);
        if (required.Paths.Count > 0)
            knownPaths.UnionWith(source.FindPathIds(required.Paths));
        HashSet<int> knownSpells = new();
        foreach (QuestDirectorDefinition quest in allDefinitions.Values)
            if (quest.Spells != null) foreach (SpellDirectorDefinition spell in quest.Spells) knownSpells.Add(spell.Id);
        foreach (int spellId in required.Spells)
            if (SpellDirectorRegistry.TryGet(spellId, out SpellDirectorDefinition spell) && spell.Visibility == DirectorVisibility.Live) knownSpells.Add(spellId);
        if (required.Spells.Count > 0)
            knownSpells.UnionWith(source.FindSpellIds(required.Spells));
        HashSet<int> knownNpcTemplates = new();
        if (required.NpcTemplates.Count > 0)
            knownNpcTemplates.UnionWith(source.FindNpcTemplateIds(required.NpcTemplates));

        HashSet<string> knownNpcs = new(knownWorldObjects, StringComparer.OrdinalIgnoreCase);
        foreach (string npcId in required.Npcs)
            if (NpcDirectorRegistry.TryGetById(npcId, out _)) knownNpcs.Add(npcId);
        RequireAll("NPC", required.Npcs, knownNpcs);
        HashSet<string> knownMobs = new(knownWorldObjects, StringComparer.OrdinalIgnoreCase);
        foreach (string mobId in required.Mobs)
            if (NpcDirectorRegistry.TryGetById(mobId, out NpcDirectorDefinition director) && director.Realm == 0)
                knownMobs.Add(mobId);
        RequireAll("mob", required.Mobs, knownMobs);
        HashSet<string> knownMobNames = new(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < referencedMobs.Count; index++)
        {
            DbMob mob = referencedMobs[index];
            if (!string.IsNullOrWhiteSpace(mob.Name) && required.MobNames.Contains(mob.Name))
                knownMobNames.Add(mob.Name);
        }
        foreach (NpcDirectorDefinition director in NpcDirectorRegistry.Definitions)
            if (director.Visibility == DirectorVisibility.Live && director.Realm == 0 && required.MobNames.Contains(director.Name))
                knownMobNames.Add(director.Name);
        foreach (string scriptedMobName in required.MobNames)
            if (IsKnownScriptedMobName(scriptedMobName)) knownMobNames.Add(scriptedMobName);
        RequireAll("mob name", required.MobNames, knownMobNames);
        ValidateKillTargets(required.KillObjectives, allDefinitions, referencedMobs);
        RequireAll("base item template", required.ItemTemplates, knownItemTemplates);
        foreach (string giverId in required.Givers)
            if (!knownWorldObjects.Contains(giverId) && !NpcDirectorRegistry.TryGetById(giverId, out _))
                throw new InvalidOperationException($"Quest Director references missing quest giver '{giverId}'. Expected a world NPC ObjectId or NPC Director definition ID.");
        RequireAll("item", required.Items, knownItems);
        RequireAll("area", required.Areas, knownAreas);
        RequireAll("database path", required.Paths, knownPaths);
        RequireAll("Quest Director definition", required.Quests, new HashSet<string>(allDefinitions.Keys, StringComparer.OrdinalIgnoreCase));
        RequireAll("spell", required.Spells, knownSpells);
        RequireAll("NPC template", required.NpcTemplates, knownNpcTemplates);
    }

    private static HashSet<string> WorldObjectIds(QuestDirectorReferenceRequirements required)
    {
        HashSet<string> ids = new(required.Givers, StringComparer.OrdinalIgnoreCase);
        ids.UnionWith(required.Npcs);
        ids.UnionWith(required.Mobs);
        ids.UnionWith(required.Areas);
        return ids;
    }

    private abstract class ReferenceSource
    {
        public abstract List<DbMob> LoadMobs(HashSet<string> requiredIds, HashSet<string> requiredNames);
        public abstract IEnumerable<string> FindItemTemplateIds(HashSet<string> ids);
        public abstract IEnumerable<string> FindAreaIds(HashSet<string> ids);
        public abstract IEnumerable<string> FindPathIds(HashSet<string> ids);
        public abstract IEnumerable<int> FindSpellIds(HashSet<int> ids);
        public abstract IEnumerable<int> FindNpcTemplateIds(HashSet<int> ids);
    }

    /// <summary>Queries the database for exactly the requested references.</summary>
    private sealed class DatabaseReferenceSource : ReferenceSource
    {
        public override List<DbMob> LoadMobs(HashSet<string> requiredIds, HashSet<string> requiredNames)
        {
            List<DbMob> result = new();
            if (requiredIds.Count > 0)
                result.AddRange(GameServer.Database.SelectObjects<DbMob>(DB.Column("Mob_ID").IsIn(requiredIds)));
            if (requiredNames.Count > 0)
                result.AddRange(GameServer.Database.SelectObjects<DbMob>(DB.Column("Name").IsIn(requiredNames)));
            return result;
        }

        public override IEnumerable<string> FindItemTemplateIds(HashSet<string> ids) =>
            ids.Count == 0 ? Array.Empty<string>() : GameServer.Database.SelectObjects<DbItemTemplate>(DB.Column("Id_nb").IsIn(ids)).Select(item => item.Id_nb);

        public override IEnumerable<string> FindAreaIds(HashSet<string> ids) =>
            ids.Count == 0 ? Array.Empty<string>() : GameServer.Database.SelectObjects<DbArea>(DB.Column("Area_ID").IsIn(ids)).Select(area => area.ObjectId);

        public override IEnumerable<string> FindPathIds(HashSet<string> ids) =>
            ids.Count == 0 ? Array.Empty<string>() : GameServer.Database.SelectObjects<DbPath>(DB.Column("PathID").IsIn(ids)).Select(path => path.PathID);

        public override IEnumerable<int> FindSpellIds(HashSet<int> ids) =>
            ids.Count == 0 ? Array.Empty<int>() : GameServer.Database.SelectObjects<DbSpell>(DB.Column("SpellID").IsIn(ids)).Select(spell => spell.SpellID);

        public override IEnumerable<int> FindNpcTemplateIds(HashSet<int> ids) =>
            ids.Count == 0 ? Array.Empty<int>() : GameServer.Database.SelectObjects<DbNpcTemplate>(DB.Column("TemplateId").IsIn(ids)).Select(template => template.TemplateId);
    }

    /// <summary>
    /// Fetches the references of a whole quest set once, then answers each per-quest lookup by
    /// filtering those rows. Every per-quest request is a subset of the set fetched up front.
    /// </summary>
    private sealed class PrefetchedReferenceSource : ReferenceSource
    {
        private readonly List<DbMob> _mobsById;
        private readonly List<DbMob> _mobsByName;
        private readonly List<string> _itemTemplateIds;
        private readonly List<string> _areaIds;
        private readonly List<string> _pathIds;
        private readonly List<int> _spellIds;
        private readonly List<int> _npcTemplateIds;

        public PrefetchedReferenceSource(QuestDirectorReferenceRequirements all)
        {
            DatabaseReferenceSource database = new();
            _mobsById = database.LoadMobs(WorldObjectIds(all), new HashSet<string>());
            _mobsByName = database.LoadMobs(new HashSet<string>(), all.MobNames);
            HashSet<string> itemIds = new(all.Items, StringComparer.OrdinalIgnoreCase);
            itemIds.UnionWith(all.ItemTemplates);
            _itemTemplateIds = database.FindItemTemplateIds(itemIds).ToList();
            _areaIds = database.FindAreaIds(all.Areas).ToList();
            _pathIds = database.FindPathIds(all.Paths).ToList();
            _spellIds = database.FindSpellIds(all.Spells).ToList();
            _npcTemplateIds = database.FindNpcTemplateIds(all.NpcTemplates).ToList();
        }

        public override List<DbMob> LoadMobs(HashSet<string> requiredIds, HashSet<string> requiredNames)
        {
            List<DbMob> result = new();
            if (requiredIds.Count > 0)
                result.AddRange(_mobsById.Where(mob => mob.ObjectId != null && requiredIds.Contains(mob.ObjectId)));
            if (requiredNames.Count > 0)
                result.AddRange(_mobsByName.Where(mob => mob.Name != null && requiredNames.Contains(mob.Name)));
            return result;
        }

        public override IEnumerable<string> FindItemTemplateIds(HashSet<string> ids) => Filter(_itemTemplateIds, ids);
        public override IEnumerable<string> FindAreaIds(HashSet<string> ids) => Filter(_areaIds, ids);
        public override IEnumerable<string> FindPathIds(HashSet<string> ids) => Filter(_pathIds, ids);
        public override IEnumerable<int> FindSpellIds(HashSet<int> ids) => _spellIds.Where(ids.Contains);
        public override IEnumerable<int> FindNpcTemplateIds(HashSet<int> ids) => _npcTemplateIds.Where(ids.Contains);

        private static IEnumerable<string> Filter(List<string> rows, HashSet<string> ids) =>
            rows.Where(id => id != null && ids.Contains(id));
    }

    internal static bool IsKnownScriptedMobName(string name) => ScriptedMobNames.Contains(name);

    internal static bool IsAreaController(string classType) =>
        string.Equals(classType, "DOL.GS.ExploratonAreaControllerNPC", StringComparison.Ordinal) ||
        string.Equals(classType, "DOL.GS.ExplorationAreaControllerNPC", StringComparison.Ordinal);

    private static void ValidateKillTargets(
        IReadOnlyList<QuestDirectorKillReference> references,
        IReadOnlyDictionary<string, QuestDirectorDefinition> definitions,
        IReadOnlyList<DbMob> databaseMobs)
    {
        for (int referenceIndex = 0; referenceIndex < references.Count; referenceIndex++)
        {
            QuestDirectorKillReference reference = references[referenceIndex];
            if (!definitions.TryGetValue(reference.QuestId, out QuestDirectorDefinition quest)) continue;

            bool hasCandidate = false;
            bool hasAttackableCandidate = false;
            for (int mobIndex = 0; mobIndex < databaseMobs.Count; mobIndex++)
            {
                DbMob mob = databaseMobs[mobIndex];
                bool matches = reference.Match.Equals("name", StringComparison.OrdinalIgnoreCase)
                    ? string.Equals(mob.Name, reference.Target, StringComparison.OrdinalIgnoreCase)
                    : string.Equals(mob.ObjectId, reference.Target, StringComparison.OrdinalIgnoreCase);
                if (!matches) continue;
                hasCandidate = true;
                if (CanBeAttackedByEveryEligibleRealm(mob, quest))
                {
                    hasAttackableCandidate = true;
                    break;
                }
            }

            if (!hasCandidate && reference.Match.Equals("id", StringComparison.OrdinalIgnoreCase) &&
                NpcDirectorRegistry.TryGetById(reference.Target, out NpcDirectorDefinition director))
            {
                hasCandidate = true;
                hasAttackableCandidate = director.Realm == 0;
            }

            if (hasCandidate && !hasAttackableCandidate && !HasExplicitQuestAttackBehavior(quest, reference, databaseMobs))
            {
                throw new InvalidOperationException(
                    $"Quest '{quest.Id}' step '{reference.StepId}' references unattackable kill target '{reference.Target}' for at least one eligible player realm.");
            }
        }
    }

    private static bool HasExplicitQuestAttackBehavior(
        QuestDirectorDefinition quest,
        QuestDirectorKillReference reference,
        IReadOnlyList<DbMob> databaseMobs)
    {
        for (int stepIndex = 0; stepIndex < quest.Steps.Count; stepIndex++)
        {
            IReadOnlyList<QuestDirectorNpcBehavior> behaviors = quest.Steps[stepIndex].NpcBehaviors;
            for (int behaviorIndex = 0; behaviorIndex < behaviors.Count; behaviorIndex++)
            {
                QuestDirectorNpcBehavior behavior = behaviors[behaviorIndex];
                bool targetMatches = behavior.Match.Equals("name", StringComparison.OrdinalIgnoreCase)
                    ? string.Equals(behavior.NpcId, reference.Target, StringComparison.OrdinalIgnoreCase)
                    : reference.Match.Equals("name", StringComparison.OrdinalIgnoreCase)
                        ? MatchesDatabaseMobName(behavior.NpcId, reference.Target, databaseMobs)
                        : string.Equals(behavior.NpcId, reference.Target, StringComparison.OrdinalIgnoreCase);
                if (!targetMatches) continue;

                for (int eventIndex = 0; eventIndex < behavior.Events.Count; eventIndex++)
                for (int actionIndex = 0; actionIndex < behavior.Events[eventIndex].Actions.Count; actionIndex++)
                {
                    NpcDirectorActionDefinition action = behavior.Events[eventIndex].Actions[actionIndex];
                    if (action.Type == NpcDirectorActionType.StartAttack &&
                        (string.IsNullOrWhiteSpace(action.Target) || action.Target.Equals("event-player", StringComparison.OrdinalIgnoreCase)))
                        return true;
                }
            }
        }
        return false;
    }

    private static bool MatchesDatabaseMobName(string npcId, string targetName, IReadOnlyList<DbMob> databaseMobs)
    {
        for (int index = 0; index < databaseMobs.Count; index++)
            if (string.Equals(databaseMobs[index].ObjectId, npcId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(databaseMobs[index].Name, targetName, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private static bool CanBeAttackedByEveryEligibleRealm(DbMob mob, QuestDirectorDefinition quest)
    {
        for (int realmId = (int)eRealm.Albion; realmId <= (int)eRealm.Hibernia; realmId++)
        {
            eRealm realm = (eRealm)realmId;
            if (QuestIsEligibleForRealm(quest, realm) && mob.Realm == realmId)
                return false;
        }
        return true;
    }

    private static bool QuestIsEligibleForRealm(QuestDirectorDefinition quest, eRealm realm)
    {
        for (int conditionIndex = 0; conditionIndex < quest.Eligibility.Count; conditionIndex++)
        {
            QuestDirectorCondition condition = quest.Eligibility[conditionIndex];
            if (!condition.Type.Equals("realm", StringComparison.OrdinalIgnoreCase)) continue;

            bool matches = Enum.TryParse(condition.Value, true, out eRealm namedRealm)
                ? namedRealm == realm
                : int.TryParse(condition.Value, out int numericRealm) && numericRealm == (int)realm;
            if (condition.Negate) matches = !matches;
            if (!matches) return false;
        }
        return true;
    }

    private static void RequireAll(string label, HashSet<string> required, HashSet<string> known)
    {
        foreach (string id in required)
            if (!known.Contains(id)) throw new InvalidOperationException($"Quest Director references missing {label} '{id}'.");
    }

    private static void RequireAll(string label, HashSet<int> required, HashSet<int> known)
    {
        foreach (int id in required)
            if (!known.Contains(id)) throw new InvalidOperationException($"Quest Director references missing {label} '{id}'.");
    }
}
