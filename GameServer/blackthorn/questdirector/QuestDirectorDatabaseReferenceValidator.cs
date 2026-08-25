using System;
using System.Collections.Generic;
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
    public HashSet<string> Items { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Areas { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Paths { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Quests { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<int> Spells { get; } = new();
    public HashSet<int> NpcTemplates { get; } = new();

    public static QuestDirectorReferenceRequirements Collect(IReadOnlyDictionary<string, QuestDirectorDefinition> definitions)
    {
        QuestDirectorReferenceRequirements result = new();
        foreach (QuestDirectorDefinition quest in definitions.Values)
        {
            Add(result.Givers, quest.StartNpcId);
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
                    switch (objective.Type)
                    {
                        case "interact-npc":
                        case "whisper-npc": Add(result.Npcs, objective.Target); break;
                        case "kill": Add(result.Mobs, objective.Target); break;
                        case "collect-item":
                        case "use-item": Add(result.Items, objective.ItemId); break;
                        case "deliver-item": Add(result.Npcs, objective.Target); Add(result.Items, objective.ItemId); break;
                        case "enter-area": Add(result.Areas, objective.AreaId); break;
                    }
                }
                CollectActions(result, step.OnStart);
                CollectActions(result, step.OnComplete);
                foreach (QuestDirectorTransition transition in step.Transitions)
                    CollectConditions(result, transition.Conditions);
                foreach (QuestDirectorNpcBehavior behavior in step.NpcBehaviors)
                {
                    Add(result.Npcs, behavior.NpcId);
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
                case "quest-active": Add(result.Quests, condition.Value); break;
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
            }
        }
    }

    private static void Add(HashSet<string> values, string value)
    {
        if (!string.IsNullOrWhiteSpace(value)) values.Add(value.Trim());
    }
}

/// <summary>Validates one complete candidate registry with one bulk query per database table.</summary>
public sealed class QuestDirectorDatabaseReferenceValidator : IQuestDirectorReferenceValidator
{
    public void ValidateBatch(IReadOnlyDictionary<string, QuestDirectorDefinition> definitions)
    {
        QuestDirectorReferenceRequirements required = QuestDirectorReferenceRequirements.Collect(definitions);
        HashSet<string> requestedWorldObjects = new(required.Givers, StringComparer.OrdinalIgnoreCase);
        requestedWorldObjects.UnionWith(required.Npcs);
        requestedWorldObjects.UnionWith(required.Mobs);
        HashSet<string> knownWorldObjects = LoadMobIds(requestedWorldObjects);
        HashSet<string> knownItems = new(StringComparer.OrdinalIgnoreCase);
        foreach (QuestDirectorDefinition quest in definitions.Values)
        foreach (QuestDirectorItemDefinition item in quest.Items) knownItems.Add(item.Id);
        if (required.Items.Count > 0)
            foreach (DbItemTemplate item in GameServer.Database.SelectObjects<DbItemTemplate>(DB.Column("Id_nb").IsIn(required.Items)))
                knownItems.Add(item.Id_nb);
        HashSet<string> knownAreas = new(StringComparer.OrdinalIgnoreCase);
        if (required.Areas.Count > 0)
            foreach (DbArea area in GameServer.Database.SelectObjects<DbArea>(DB.Column("ObjectId").IsIn(required.Areas)))
                knownAreas.Add(area.ObjectId);
        HashSet<string> knownPaths = new(StringComparer.OrdinalIgnoreCase);
        if (required.Paths.Count > 0)
            foreach (DbPath path in GameServer.Database.SelectObjects<DbPath>(DB.Column("PathID").IsIn(required.Paths)))
                knownPaths.Add(path.PathID);
        HashSet<int> knownSpells = new();
        foreach (QuestDirectorDefinition quest in definitions.Values)
            if (quest.Spells != null) foreach (SpellDirectorDefinition spell in quest.Spells) knownSpells.Add(spell.Id);
        foreach (int spellId in required.Spells)
            if (SpellDirectorRegistry.TryGet(spellId, out SpellDirectorDefinition spell) && spell.Visibility == DirectorVisibility.Live) knownSpells.Add(spellId);
        if (required.Spells.Count > 0)
            foreach (DbSpell spell in GameServer.Database.SelectObjects<DbSpell>(DB.Column("SpellID").IsIn(required.Spells)))
                knownSpells.Add(spell.SpellID);
        HashSet<int> knownNpcTemplates = new();
        if (required.NpcTemplates.Count > 0)
            foreach (DbNpcTemplate template in GameServer.Database.SelectObjects<DbNpcTemplate>(DB.Column("TemplateId").IsIn(required.NpcTemplates)))
                knownNpcTemplates.Add(template.TemplateId);

        RequireAll("NPC", required.Npcs, knownWorldObjects);
        RequireAll("mob", required.Mobs, knownWorldObjects);
        foreach (string giverId in required.Givers)
            if (!knownWorldObjects.Contains(giverId) && !NpcDirectorRegistry.TryGetById(giverId, out _))
                throw new InvalidOperationException($"Quest Director references missing quest giver '{giverId}'. Expected a world NPC ObjectId or NPC Director definition ID.");
        RequireAll("item", required.Items, knownItems);
        RequireAll("area", required.Areas, knownAreas);
        RequireAll("database path", required.Paths, knownPaths);
        RequireAll("Quest Director definition", required.Quests, new HashSet<string>(definitions.Keys, StringComparer.OrdinalIgnoreCase));
        RequireAll("spell", required.Spells, knownSpells);
        RequireAll("NPC template", required.NpcTemplates, knownNpcTemplates);
    }

    private static HashSet<string> LoadMobIds(HashSet<string> required)
    {
        HashSet<string> result = new(StringComparer.OrdinalIgnoreCase);
        if (required.Count == 0) return result;
        foreach (DbMob mob in GameServer.Database.SelectObjects<DbMob>(DB.Column("Mob_ID").IsIn(required)))
            result.Add(mob.ObjectId);
        return result;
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
