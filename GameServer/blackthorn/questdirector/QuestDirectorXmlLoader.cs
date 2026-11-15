using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Blackthorn.GS.NpcDirector;
using Blackthorn.GS.SpellDirector;

namespace Blackthorn.GS.QuestDirector;

public sealed class QuestDirectorLoadException : Exception
{
    public string SourcePath { get; }
    public int Line { get; }
    public int Column { get; }
    public QuestDirectorLoadException(string path, XObject node, string message) : base(Format(path, node, message))
    {
        SourcePath = path;
        if (node is IXmlLineInfo info && info.HasLineInfo()) { Line = info.LineNumber; Column = info.LinePosition; }
    }
    private static string Format(string path, XObject node, string message) => node is IXmlLineInfo i && i.HasLineInfo() ? $"{path}({i.LineNumber},{i.LinePosition}): {message}" : $"{path}: {message}";
}

public static class QuestDirectorXmlLoader
{
    private static readonly HashSet<string> Objectives = new(StringComparer.OrdinalIgnoreCase) { "interact-npc", "interact-object", "sit-object", "whisper-npc", "kill", "collect-item", "use-item", "equip-item", "use-command", "deliver-item", "enter-area", "timer", "quest-completed", "reach-level", "encounter" };
    private static readonly HashSet<string> Conditions = new(StringComparer.OrdinalIgnoreCase) { "level", "realm", "class", "class-any", "quest-completed", "quest-completed-any", "quest-active", "quest-step", "has-item", "state-is", "in-area", "near-npc" };
    private static readonly HashSet<string> Actions = new(StringComparer.OrdinalIgnoreCase) { "say", "message", "dialogue", "give-item", "remove-item", "grant-experience", "grant-money", "set-state", "clear-state", "start-timer", "start-quest", "complete-quest", "fail-quest", "abandon-quest", "follow-db-path", "die-npc", "despawn-summons", "play-effect", "spawn-npc-director", "start-attack" };
    private static readonly HashSet<string> RawMovement = new(StringComparer.OrdinalIgnoreCase) { "x", "y", "z", "heading", "destinationX", "destinationY", "destinationZ" };

    public static QuestDirectorDefinition LoadFile(string path) { using FileStream s = File.OpenRead(path); return Parse(XDocument.Load(s, LoadOptions.SetLineInfo), path); }
    public static QuestDirectorDefinition Parse(string xml, string path = "<memory>") => Parse(XDocument.Parse(xml, LoadOptions.SetLineInfo), path);

    private static QuestDirectorDefinition Parse(XDocument doc, string path)
    {
        XElement root = doc.Root ?? throw new QuestDirectorLoadException(path, doc, "Missing <quest> root.");
        if (root.Name.LocalName != "quest") throw Error(path, root, "Root element must be <quest>.");
        foreach (XAttribute a in root.DescendantsAndSelf().Attributes())
        {
            bool explicitSummonPlacement = a.Parent?.Name.LocalName.Equals("spawn-npc-director", StringComparison.OrdinalIgnoreCase) == true &&
                a.Name.LocalName is "x" or "y" or "z" or "heading";
            if (RawMovement.Contains(a.Name.LocalName) && !explicitSummonPlacement)
                throw Error(path, a, $"Raw movement attribute '{a.Name.LocalName}' is forbidden; use a validated area/NPC anchor or <follow-db-path pathId=\"...\"/>.");
        }
        OnlyChildren(root, path, "summary", "story", "notes", "offer-npcs", "items", "eligibility", "on-accept", "on-decline", "state", "steps", "rewards", "on-abandon", "legacy-repair-items", "spells", "giver-replies");
        AtMostOneEach(root, path, "summary", "story", "notes", "offer-npcs", "items", "eligibility", "on-accept", "on-decline", "state", "steps", "rewards", "on-abandon", "legacy-repair-items", "spells", "giver-replies");
        DirectorVisibility visibility = ParseVisibility(root, path);
        string id = Required(root, "id", path), name = Required(root, "name", path), startNpc = Required(root, "startNpcId", path);
        XElement stepsNode = root.Element("steps") ?? throw Error(path, root, "A quest requires <steps>.");
        List<QuestDirectorStep> steps = new(); HashSet<string> stepIds = new(StringComparer.OrdinalIgnoreCase);
        foreach (XElement s in stepsNode.Elements())
        {
            if (s.Name.LocalName != "step") throw Error(path, s, "Only <step> is valid inside <steps>.");
            string stepId = Required(s, "id", path); if (!stepIds.Add(stepId)) throw Error(path, s, $"Duplicate step id '{stepId}'.");
            OnlyChildren(s, path, "title", "description", "goal", "conditions", "objectives", "on-start", "on-progress", "on-complete", "npc-behaviors", "transitions");
            AtMostOneEach(s, path, "title", "description", "goal", "conditions", "objectives", "on-start", "on-progress", "on-complete", "npc-behaviors", "transitions");
            List<QuestDirectorObjective> objectives = ParseObjectives(s.Element("objectives"), path);
            if (objectives.Count == 0) throw Error(path, s, "A step requires at least one objective.");
            string description = Text(s.Element("description"));
            string title = Text(s.Element("title"));
            string goal = Text(s.Element("goal"));
            // The native journal prefixes this value with "Goal: ", so the stored text has 94 characters available.
            if (goal.Length > 94) throw Error(path, s.Element("goal"), "A step goal cannot exceed 94 characters.");
            List<QuestDirectorAction> onProgress = ParseActions(s.Element("on-progress"), path);
            List<QuestDirectorAction> onComplete = ParseActions(s.Element("on-complete"), path);
            List<QuestDirectorNpcBehavior> npcBehaviors = ParseNpcBehaviors(s.Element("npc-behaviors"), objectives, path);
            ValidateWhisperResponses(objectives, onComplete, npcBehaviors, path, s);
            ValidateInteractionResponses(objectives, onComplete, npcBehaviors, path, s);
            steps.Add(new(stepId, string.IsNullOrWhiteSpace(title) ? (string.IsNullOrWhiteSpace(description) ? stepId : description) : title, description, Bool(s, "optional", false, path), ParseConditions(s.Element("conditions"), path), objectives, ParseActions(s.Element("on-start"), path), onComplete, npcBehaviors, ParseTransitions(s.Element("transitions"), path))
            {
                Goal = goal,
                RequiredObjectives = Int(s, "requiredObjectives", objectives.Count, 1, objectives.Count, path),
                OnProgress = onProgress
            });
        }
        if (steps.Count == 0) throw Error(path, stepsNode, "A quest requires at least one step.");
        ValidateTransitions(steps, path, stepsNode);
        Dictionary<string,string> state = new(StringComparer.OrdinalIgnoreCase);
        if (root.Element("state") is XElement stateNode) foreach (XElement v in stateNode.Elements()) { if (v.Name.LocalName != "variable") throw Error(path,v,"Only <variable> is valid inside <state>."); string n=Required(v,"name",path); if(!state.TryAdd(n, Optional(v,"initial",string.Empty))) throw Error(path,v,$"Duplicate state variable '{n}'."); }
        List<QuestDirectorAction> onAccept = ParseActions(root.Element("on-accept"), path);
        List<QuestDirectorAction> onDecline = ParseActions(root.Element("on-decline"), path);
        foreach (QuestDirectorAction action in onAccept)
            if (action.Type is "complete-quest" or "fail-quest" or "abandon-quest")
                throw Error(path, root.Element("on-accept"), $"Terminal action <{action.Type}> is not valid inside <on-accept>.");
        foreach (QuestDirectorAction action in onDecline)
            if (action.Type is "set-state" or "clear-state" or "start-timer" or "complete-quest" or "fail-quest" or "abandon-quest")
                throw Error(path, root.Element("on-decline"), $"Action <{action.Type}> requires an active quest and is not valid inside <on-decline>.");
        List<QuestDirectorAction> onAbandon = ParseActions(root.Element("on-abandon"), path);
        foreach (QuestDirectorAction action in onAbandon)
            if (action.Type is "complete-quest" or "fail-quest" or "abandon-quest")
                throw Error(path, root.Element("on-abandon"), $"Terminal action <{action.Type}> is not valid inside <on-abandon>.");
        QuestDirectorRewards rewards = ParseRewards(root.Element("rewards"), path);
        return new(visibility, id, Int(root,"version",1,1,int.MaxValue,path), name, Text(root.Element("summary")), Text(root.Element("story")), Int(root,"minLevel",1,1,50,path), Int(root,"maxLevel",50,1,50,path), Int(root,"repeatLimit",1,0,int.MaxValue,path), startNpc, ParseItems(root.Element("items"),path), ParseConditions(root.Element("eligibility"),path), onAccept, onDecline, steps, rewards, onAbandon, state, path, root.Element("spells") is XElement spells ? SpellDirectorXmlLoader.ParseContainer(spells, path) : SpellDirectorDefinitionExtensions.Empty)
        {
            Category = Optional(root, "category", "Epic").Trim(),
            Storyline = Optional(root, "storyline", string.Empty).Trim(),
            Design = Optional(root, "design", string.Empty).Trim(),
            Notes = Text(root.Element("notes")),
            NextQuestId = Optional(root, "nextQuestId", string.Empty).Trim(),
            OfferNpcs = ParseOfferNpcs(root.Element("offer-npcs"), path),
            LegacyRepairItems = ParseLegacyRepairItems(root.Element("legacy-repair-items"), path),
            NativeOffer = Bool(root, "nativeOffer", true, path),
            TooLowReply = GiverReply(root, "too-low", path),
            CompletedReply = GiverReply(root, "completed", path)
        };
    }

    private static string GiverReply(XElement root, string name, string path)
    {
        XElement replies = root.Element("giver-replies");
        if (replies == null) return string.Empty;
        OnlyChildren(replies, path, "too-low", "completed");
        AtMostOneEach(replies, path, "too-low", "completed");
        return Text(replies.Element(name));
    }

    private static IReadOnlyList<QuestDirectorRepairItem> ParseLegacyRepairItems(XElement container, string path)
    {
        if (container == null) return Array.Empty<QuestDirectorRepairItem>();
        List<QuestDirectorRepairItem> result = new();
        HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
        foreach (XElement element in container.Elements())
        {
            if (element.Name.LocalName != "item") throw Error(path, element, "Only <item> is valid inside <legacy-repair-items>.");
            string itemId = Required(element, "itemId", path);
            if (!ids.Add(itemId)) throw Error(path, element, $"Duplicate legacy repair item '{itemId}'.");
            result.Add(new(itemId, Int(element, "count", 1, 1, 255, path)));
        }
        return result;
    }

    private static IReadOnlyList<QuestDirectorOfferNpc> ParseOfferNpcs(XElement container, string path)
    {
        if (container == null) return Array.Empty<QuestDirectorOfferNpc>();
        List<QuestDirectorOfferNpc> result = new();
        HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
        foreach (XElement element in container.Elements())
        {
            if (element.Name.LocalName != "npc") throw Error(path, element, "Only <npc> is valid inside <offer-npcs>.");
            string npcId = Required(element, "npcId", path);
            if (!ids.Add(npcId)) throw Error(path, element, $"Duplicate offer NPC '{npcId}'.");
            result.Add(new(npcId, Optional(element, "class", string.Empty).Trim()));
        }
        return result;
    }

    private static DirectorVisibility ParseVisibility(XElement root, string path)
    {
        return Optional(root, "visibility", "live").Trim().ToLowerInvariant() switch
        {
            "draft" => DirectorVisibility.Draft,
            "archived" => DirectorVisibility.Archived,
            "live" => DirectorVisibility.Live,
            _ => throw Error(path, root, "Attribute 'visibility' must be draft, archived, or live.")
        };
    }

    private static List<QuestDirectorItemDefinition> ParseItems(XElement parent, string path)
    {
        List<QuestDirectorItemDefinition> result = new();
        if (parent == null) return result;
        HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
        foreach (XElement item in parent.Elements())
        {
            if (item.Name.LocalName != "item") throw Error(path, item, "Only <item> is valid inside <items>.");
            string id = Required(item, "id", path);
            if (!ids.Add(id)) throw Error(path, item, $"Duplicate quest item definition '{id}'.");
            QuestDirectorItemDefinition definition = new(
                id,
                Required(item, "name", path),
                Int(item, "model", 0, 1, 65535, path),
                Optional(item, "templateId", string.Empty).Trim(),
                item.Attribute("description")?.Value?.Trim());
            XElement stats = item.Element("stats");
            if (stats != null)
            {
                definition = definition with { Stats = new(
                    NullableInt(stats, "level", 0, 255, path), NullableInt(stats, "quality", 0, 100, path),
                    NullableInt(stats, "dpsAf", 0, 65535, path), NullableInt(stats, "speedAbs", 0, 65535, path),
                    NullableInt(stats, "hand", 0, 255, path), NullableInt(stats, "damageType", 0, 255, path),
                    NullableInt(stats, "objectType", 0, 255, path), NullableInt(stats, "itemType", 0, 255, path),
                    NullableInt(stats, "weight", 0, 65535, path), NullableInt(stats, "bonus", 0, 100, path),
                    NullableInt(stats, "bonus1", -32768, 32767, path), NullableInt(stats, "bonus1Type", 0, 65535, path),
                    NullableInt(stats, "bonus2", -32768, 32767, path), NullableInt(stats, "bonus2Type", 0, 65535, path),
                    NullableInt(stats, "bonus3", -32768, 32767, path), NullableInt(stats, "bonus3Type", 0, 65535, path),
                    NullableInt(stats, "bonus4", -32768, 32767, path), NullableInt(stats, "bonus4Type", 0, 65535, path),
                    NullableInt(stats, "bonus5", -32768, 32767, path), NullableInt(stats, "bonus5Type", 0, 65535, path),
                    NullableInt(stats, "bonus6", -32768, 32767, path), NullableInt(stats, "bonus6Type", 0, 65535, path),
                    NullableInt(stats, "spellId", 0, int.MaxValue, path), NullableInt(stats, "charges", 0, 32767, path),
                    NullableInt(stats, "maxCharges", 0, 32767, path), NullableInt(stats, "canUseEvery", 0, int.MaxValue, path),
                    NullableInt(stats, "procSpellId", 0, int.MaxValue, path), NullableInt(stats, "bonusLevel", 0, 255, path),
                    NullableInt(stats, "levelRequirement", 0, 255, path), NullableInt(stats, "realm", 0, 3, path),
                    NullableDouble(stats, "utility", 0, double.MaxValue, path),
                    Optional(stats, "allowedClasses", string.Empty).Trim()) };
            }
            result.Add(definition);
        }
        return result;
    }

    private static List<QuestDirectorObjective> ParseObjectives(XElement parent, string path)
    {
        List<QuestDirectorObjective> result = new();
        if (parent == null) return result;
        foreach (XElement element in parent.Elements())
        {
            string type = element.Name.LocalName;
            if (!Objectives.Contains(type)) throw Error(path, element, $"Unknown objective <{type}>.");
            string target = Optional(element, "target", Optional(element, "npcId", Optional(element, "mobId", Optional(element, "command", Optional(element, "questId", Optional(element, "level", string.Empty)))))).Trim();
            string itemId = Optional(element, "itemId", string.Empty).Trim();
            string areaId = Optional(element, "areaId", string.Empty).Trim();
            string phrase = Optional(element, "phrase", string.Empty).Trim();
            string prompt = Optional(element, "prompt", string.Empty).Trim();
            string match = Optional(element, "match", "id").Trim().ToLowerInvariant();
            string mapTarget = Optional(element, "mapTarget", string.Empty).Trim();
            string mapMatch = Optional(element, "mapMatch", "id").Trim().ToLowerInvariant();
            int durationMs = Duration(element, "duration", 0, path);
            switch (type)
            {
                case "interact-npc": RequireValue(target, element, path, $"<{type}> requires its target NPC or mob ID."); break;
                case "interact-object": RequireValue(target, element, path, "<interact-object> requires its target object ID or name."); break;
                case "sit-object": RequireValue(target, element, path, "<sit-object> requires its target object ID or name."); break;
                case "whisper-npc": RequireValue(target, element, path, "<whisper-npc> requires npcId."); RequireValue(phrase, element, path, "<whisper-npc> requires phrase."); break;
                case "collect-item": case "use-item": case "equip-item": RequireValue(itemId, element, path, $"<{type}> requires itemId."); break;
                case "use-command": RequireValue(target, element, path, "<use-command> requires command."); break;
                case "deliver-item": RequireValue(target, element, path, "<deliver-item> requires npcId."); RequireValue(itemId, element, path, "<deliver-item> requires itemId."); break;
                case "enter-area": RequireValue(areaId, element, path, "<enter-area> requires areaId."); break;
                case "quest-completed": RequireValue(target, element, path, "<quest-completed> requires questId."); break;
                case "reach-level":
                    if (!int.TryParse(target, out int level) || level is < 1 or > 50)
                        throw Error(path, element, "<reach-level> requires a whole-number level from 1 through 50.");
                    break;
                case "encounter": RequireValue(target, element, path, "<encounter> requires npcId."); break;
                case "timer" when durationMs <= 0: throw Error(path, element, "<timer> requires a positive duration.");
            }
            if (match is not "id" and not "name") throw Error(path, element, $"<{type}> match must be 'id' or 'name'.");
            if (match == "name" && type is not ("kill" or "interact-npc" or "interact-object" or "sit-object")) throw Error(path, element, "match='name' is currently supported only by <kill>, <interact-npc>, <interact-object>, and <sit-object> objectives.");
            if (mapMatch is not "id" and not "name") throw Error(path, element, $"<{type}> mapMatch must be 'id' or 'name'.");
            if (string.IsNullOrWhiteSpace(mapTarget) && mapMatch != "id") throw Error(path, element, $"<{type}> mapMatch requires mapTarget.");
            if (type == "whisper-npc" && !string.IsNullOrWhiteSpace(prompt) &&
                prompt.IndexOf($"[{phrase}]", StringComparison.OrdinalIgnoreCase) < 0)
                throw Error(path, element, $"<whisper-npc> prompt must contain its clickable phrase '[{phrase}]'.");
            result.Add(new(type, target, itemId, areaId, phrase, Int(element, "count", 1, 1, int.MaxValue, path), durationMs, prompt, match, mapTarget, mapMatch));
        }
        return result;
    }

    private static List<QuestDirectorTransition> ParseTransitions(XElement parent, string path)
    {
        List<QuestDirectorTransition> result = new();
        if (parent == null) return result;
        bool sawFallback = false;
        foreach (XElement transition in parent.Elements())
        {
            if (transition.Name.LocalName != "transition") throw Error(path, transition, "Only <transition> is valid inside <transitions>.");
            OnlyChildren(transition, path, "conditions");
            AtMostOneEach(transition, path, "conditions");
            string to = Required(transition, "to", path);
            List<QuestDirectorCondition> conditions = ParseConditions(transition.Element("conditions"), path);
            if (sawFallback) throw Error(path, transition, "An unconditional transition must be the final transition.");
            if (conditions.Count == 0)
            {
                if (result.Any(existing => existing.To.Equals(to, StringComparison.OrdinalIgnoreCase)))
                    throw Error(path, transition, $"Transition fallback target '{to}' is declared more than once on this step.");
                sawFallback = true;
            }
            result.Add(new(to, conditions));
        }
        if (result.Count > 0 && !sawFallback)
            throw Error(path, parent, "Conditional transitions require one final unconditional fallback transition.");
        return result;
    }

    private static void ValidateTransitions(IReadOnlyList<QuestDirectorStep> steps, string path, XElement stepsNode)
    {
        Dictionary<string, int> indexes = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < steps.Count; i++) indexes[steps[i].Id] = i;
        List<int>[] edges = new List<int>[steps.Count];
        for (int i = 0; i < steps.Count; i++)
        {
            edges[i] = new();
            if (steps[i].Transitions.Count == 0)
            {
                if (i + 1 < steps.Count) edges[i].Add(i + 1);
                continue;
            }
            for (int j = 0; j < steps[i].Transitions.Count; j++)
            {
                QuestDirectorTransition transition = steps[i].Transitions[j];
                if (!indexes.TryGetValue(transition.To, out int target))
                    throw Error(path, stepsNode, $"Step '{steps[i].Id}' transitions to missing step '{transition.To}'.");
                edges[i].Add(target);
            }
        }
        byte[] state = new byte[steps.Count];
        bool[] reachable = new bool[steps.Count];
        void Visit(int index)
        {
            if (state[index] == 1) throw Error(path, stepsNode, $"Quest transitions contain a cycle through step '{steps[index].Id}'.");
            if (state[index] == 2) { reachable[index] = true; return; }
            state[index] = 1; reachable[index] = true;
            for (int i = 0; i < edges[index].Count; i++) Visit(edges[index][i]);
            state[index] = 2;
        }
        Visit(0);
        for (int i = 0; i < steps.Count; i++)
            if (!reachable[i]) throw Error(path, stepsNode, $"Step '{steps[i].Id}' is unreachable from the first step.");
    }
    private static List<QuestDirectorNpcBehavior> ParseNpcBehaviors(XElement parent, IReadOnlyList<QuestDirectorObjective> objectives, string path)
    {
        List<QuestDirectorNpcBehavior> result = new();
        if (parent == null) return result;
        HashSet<string> npcIds = new(StringComparer.OrdinalIgnoreCase);
        foreach (XElement npc in parent.Elements())
        {
            if (npc.Name.LocalName != "npc") throw Error(path, npc, "Only <npc> is valid inside <npc-behaviors>.");
            string npcId = Required(npc, "npcId", path);
            string directorId = Optional(npc, "directorId", string.Empty).Trim();
            string match = Optional(npc, "match", "id").Trim().ToLowerInvariant();
            if (match is not ("id" or "name"))
                throw Error(path, npc, "<npc> match must be 'id' or 'name'.");
            if (match == "name" && !string.IsNullOrWhiteSpace(directorId))
                throw Error(path, npc, "<npc match='name'> cannot specify directorId.");
            if (match == "id" && string.IsNullOrWhiteSpace(directorId) && NpcDirectorRegistry.TryGetById(npcId, out _))
                directorId = npcId;
            if (!npcIds.Add(npcId)) throw Error(path, npc, $"NPC '{npcId}' is declared more than once in this step.");
            bool isEncounterObserver = match == "id" && objectives.Any(objective =>
                objective.Type.Equals("encounter", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(objective.Target, npcId, StringComparison.OrdinalIgnoreCase));
            try { result.Add(new(npcId, directorId, NpcDirectorXmlLoader.ParseQuestEvents(npc, path, isEncounterObserver || !string.IsNullOrWhiteSpace(directorId)), match)); }
            catch (NpcDirectorLoadException ex) { throw Error(path, npc, ex.Message); }
        }
        return result;
    }
    private static void ValidateWhisperResponses(
        IReadOnlyList<QuestDirectorObjective> objectives,
        IReadOnlyList<QuestDirectorAction> onComplete,
        IReadOnlyList<QuestDirectorNpcBehavior> behaviors,
        string path,
        XElement step)
    {
        bool hasCompletionDialogue = onComplete.Any(action =>
            action.Type is "say" or "message" or "dialogue" or "complete-quest" &&
            !string.IsNullOrWhiteSpace(action.Text));
        foreach (QuestDirectorObjective objective in objectives)
        {
            if (!objective.Type.Equals("whisper-npc", StringComparison.OrdinalIgnoreCase)) continue;
            bool hasNpcResponse = behaviors
                .Where(behavior => behavior.NpcId.Equals(objective.Target, StringComparison.OrdinalIgnoreCase))
                .SelectMany(behavior => behavior.Events)
                .Where(eventDefinition => eventDefinition.Type == NpcDirectorEventType.Whisper &&
                    string.Equals(eventDefinition.Phrase?.Trim(), objective.Phrase?.Trim(), StringComparison.OrdinalIgnoreCase))
                .SelectMany(eventDefinition => eventDefinition.Actions)
                .Any(action => action.Type is NpcDirectorActionType.Say or NpcDirectorActionType.SayToPlayer or
                    NpcDirectorActionType.SayRandomToPlayer or NpcDirectorActionType.Broadcast &&
                    (!string.IsNullOrWhiteSpace(action.Text) || action.TextOptions.Count > 0));
            if (!hasNpcResponse && !hasCompletionDialogue && onComplete.Count > 0)
                throw Error(path, step, $"Whisper objective '{objective.Phrase}' requires an immediate NPC response or player-facing <on-complete> dialogue.");
        }
    }
    private static void ValidateInteractionResponses(
        IReadOnlyList<QuestDirectorObjective> objectives,
        IReadOnlyList<QuestDirectorAction> onComplete,
        IReadOnlyList<QuestDirectorNpcBehavior> behaviors,
        string path,
        XElement step)
    {
        bool hasCompletionDialogue = onComplete.Any(action =>
            action.Type is "say" or "message" or "dialogue" or "complete-quest" &&
            !string.IsNullOrWhiteSpace(action.Text));
        foreach (QuestDirectorObjective objective in objectives)
        {
            if (!objective.Type.Equals("interact-npc", StringComparison.OrdinalIgnoreCase)) continue;
            bool hasNpcResponse = behaviors
                .Where(behavior => behavior.NpcId.Equals(objective.Target, StringComparison.OrdinalIgnoreCase))
                .SelectMany(behavior => behavior.Events)
                .Where(eventDefinition => eventDefinition.Type == NpcDirectorEventType.Interact)
                .SelectMany(eventDefinition => eventDefinition.Actions)
                .Any(action => action.Type is NpcDirectorActionType.Say or NpcDirectorActionType.SayToPlayer or
                    NpcDirectorActionType.SayRandomToPlayer or NpcDirectorActionType.Broadcast &&
                    (!string.IsNullOrWhiteSpace(action.Text) || action.TextOptions.Count > 0));
            if (!hasNpcResponse && !hasCompletionDialogue && onComplete.Count > 0)
                throw Error(path, step, "Interaction objective requires an immediate NPC response or player-facing <on-complete> dialogue.");
        }
    }
    private static List<QuestDirectorCondition> ParseConditions(XElement parent, string path)
    {
        List<QuestDirectorCondition> result = new();
        if (parent == null) return result;
        foreach (XElement element in parent.Elements())
        {
            string type = element.Name.LocalName;
            if (!Conditions.Contains(type)) throw Error(path, element, $"Unknown condition <{type}>.");
            string name = Optional(element, "name", Optional(element, "stepId", string.Empty)).Trim();
            string value = Optional(element, "value", Optional(element, "itemId", Optional(element, "questId", string.Empty))).Trim();
            RequireValue(value, element, path, $"<{type}> requires {(type == "has-item" ? "itemId" : type is "quest-active" or "quest-completed" or "quest-step" ? "questId" : "value")}.");
            if (type == "state-is") RequireValue(name, element, path, "<state-is> requires name.");
            if (type == "quest-step") RequireValue(name, element, path, "<quest-step> requires stepId.");
            if (type == "level" && (!int.TryParse(value, out int level) || level is < 1 or > 50))
                throw Error(path, element, "<level> value must be a whole number from 1 through 50.");
            if (type == "class-any" && value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Length == 0)
                throw Error(path, element, "<class-any> requires at least one comma-separated class name or ID.");
            if (type == "quest-completed-any" && value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Length == 0)
                throw Error(path, element, "<quest-completed-any> requires at least one comma-separated quest ID.");
            int count = Int(element, "count", 1, type == "has-item" ? 1 : 0, int.MaxValue, path);
            result.Add(new(type, name, value, count, Int(element, "radius", type == "near-npc" ? 500 : 0, 0, 65535, path), Bool(element, "not", false, path)));
        }
        return result;
    }
    private static List<QuestDirectorAction> ParseActions(XElement parent, string path)
    {
        List<QuestDirectorAction> result = new();
        if (parent == null) return result;
        foreach (XElement element in parent.Elements())
        {
            if (!Actions.Contains(element.Name.LocalName)) throw Error(path, element, $"Unknown action <{element.Name.LocalName}>.");
            if (element.Name.LocalName == "follow-db-path" && string.IsNullOrWhiteSpace(Optional(element, "pathId", null)))
                throw Error(path, element, "follow-db-path requires pathId.");
            string target = Optional(element, "target", Optional(element, "npcId", string.Empty)).Trim();
            string value = Optional(element, "value", Optional(element, "itemId", Optional(element, "pathId", Optional(element, "effectId", Optional(element, "actorNpcId", string.Empty))))).Trim();
            switch (element.Name.LocalName)
            {
                case "say": RequireValue(target, element, path, "<say> requires npcId."); break;
                case "give-item": case "remove-item": RequireValue(value, element, path, $"<{element.Name.LocalName}> requires itemId."); break;
                case "grant-experience": case "grant-money":
                    if (Int(element, "amount", 0, 0, int.MaxValue, path) <= 0)
                        throw Error(path, element, $"<{element.Name.LocalName}> requires a positive amount.");
                    break;
                case "set-state": RequireValue(target, element, path, "<set-state> requires target."); RequireValue(value, element, path, "<set-state> requires value."); break;
                case "clear-state": RequireValue(target, element, path, "<clear-state> requires target."); break;
                case "start-quest":
                    target = Optional(element, "questId", target).Trim();
                    RequireValue(target, element, path, "<start-quest> requires questId.");
                    break;
                case "follow-db-path": RequireValue(target, element, path, "<follow-db-path> requires npcId."); break;
                case "die-npc": RequireValue(target, element, path, "<die-npc> requires npcId."); break;
                case "despawn-summons": RequireValue(target, element, path, "<despawn-summons> requires npcId."); break;
                case "start-attack":
                    RequireValue(target, element, path, "<start-attack> requires target.");
                    RequireValue(value, element, path, "<start-attack> requires actorNpcId.");
                    break;
                case "spawn-npc-director":
                    target = Optional(element, "definitionId", target).Trim();
                    RequireValue(target, element, path, "<spawn-npc-director> requires definitionId.");
                    if (element.Attribute("attack") is XAttribute attack && !attack.Value.Equals("event-player", StringComparison.OrdinalIgnoreCase))
                        throw Error(path, element, "<spawn-npc-director> attack must be \"event-player\".");
                    break;
                case "play-effect":
                    RequireValue(value, element, path, "<play-effect> requires effectId.");
                    if (!ushort.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort effectId) || effectId == 0)
                        throw Error(path, element, "<play-effect> effectId must be between 1 and 65535.");
                    break;
            }
            if (element.Name.LocalName == "start-timer")
            {
                if (string.IsNullOrWhiteSpace(Optional(element, "target", null)))
                    throw Error(path, element, "start-timer requires target.");
                if (Duration(element, "value", -1, path) <= 0)
                    throw Error(path, element, "start-timer value must be a positive TimeSpan.");
            }
            int delayMs = Duration(element, "delay", 0, path);
            if (delayMs > 0 && element.Name.LocalName is "set-state" or "clear-state" or "complete-quest" or "fail-quest" or "abandon-quest")
                throw Error(path, element, $"<{element.Name.LocalName}> cannot use delay because it changes quest state atomically.");
            NpcDirectorSpawnDefinition spawn = element.Name.LocalName.Equals("spawn-npc-director", StringComparison.OrdinalIgnoreCase)
                ? ParseActionSpawn(element, path)
                : null;
            result.Add(new(
                element.Name.LocalName,
                target,
                value,
                Text(element),
                Int(element, "amount", Int(element, "count", 0, 0, int.MaxValue, path), 0, int.MaxValue, path),
                delayMs,
                spawn,
                element.Name.LocalName.Equals("spawn-npc-director", StringComparison.OrdinalIgnoreCase)
                    ? Int(element, "radius", 0, 0, 5000, path)
                    : 0)
            {
                QuestItem = Bool(element, "questItem", true, path),
                AttackPlayer = element.Name.LocalName.Equals("spawn-npc-director", StringComparison.OrdinalIgnoreCase) &&
                    element.Attribute("attack") != null
            });
        }
        return result;
    }

    private static NpcDirectorSpawnDefinition ParseActionSpawn(XElement element, string path)
    {
        if (element.Attribute("regionId") == null && element.Attribute("x") == null &&
            element.Attribute("y") == null && element.Attribute("z") == null && element.Attribute("heading") == null)
            return null;

        if (element.Attribute("regionId") == null || element.Attribute("x") == null ||
            element.Attribute("y") == null || element.Attribute("z") == null)
            throw Error(path, element, "<spawn-npc-director> explicit placement requires regionId, x, y, and z.");

        return new NpcDirectorSpawnDefinition
        {
            RegionId = (ushort)Int(element, "regionId", 0, 1, ushort.MaxValue, path),
            X = Int(element, "x", 0, 0, int.MaxValue, path),
            Y = Int(element, "y", 0, 0, int.MaxValue, path),
            Z = Int(element, "z", 0, int.MinValue, int.MaxValue, path),
            Heading = (ushort)Int(element, "heading", 0, 0, 4095, path)
        };
    }
    private static QuestDirectorRewards ParseRewards(XElement p,string path)
    {
        if(p==null)return new(0,0,0,0,Array.Empty<QuestDirectorRewardItem>());
        List<QuestDirectorRewardItem> items=new();
        foreach(XElement e in p.Elements())
        {
            if(e.Name.LocalName!="item")throw Error(path,e,"Only <item> is valid inside <rewards>.");
            string itemId=Required(e,"itemId",path);
            bool choice=Bool(e,"choice",false,path);
            string className=Optional(e,"class",string.Empty).Trim();
            if(items.Any(existing => string.Equals(existing.ItemId,itemId,StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrWhiteSpace(existing.ClassName)||string.IsNullOrWhiteSpace(className)
                    || string.Equals(existing.ClassName,className,StringComparison.OrdinalIgnoreCase))))
                throw Error(path,e,$"Reward item '{itemId}' is declared more than once for an overlapping class.");
            items.Add(new(itemId,Int(e,"count",1,1,255,path),choice){ClassName=className});
        }
        bool epicExperience=string.Equals((string)p.Attribute("experience"),"epic",StringComparison.OrdinalIgnoreCase);
        // "auto" leaves the amount to QuestDirectorRewardCalculator, which needs the world's mobs.
        bool IsAuto(string name) => string.Equals((string)p.Attribute(name), "auto", StringComparison.OrdinalIgnoreCase);
        bool autoExperience=IsAuto("experience"), autoMoney=IsAuto("money");
        return new(epicExperience||autoExperience?0:Long(p,"experience",0,0,long.MaxValue,path),autoMoney?0:Long(p,"money",0,0,long.MaxValue,path),Int(p,"realmPoints",0,0,int.MaxValue,path),Int(p,"bountyPoints",0,0,int.MaxValue,path),items)
            {EpicExperience=epicExperience,AutoExperience=autoExperience,AutoMoney=autoMoney};
    }
    private static void OnlyChildren(XElement p,string path,params string[] allowed){HashSet<string>a=new(allowed,StringComparer.OrdinalIgnoreCase);foreach(XElement e in p.Elements())if(!a.Contains(e.Name.LocalName))throw Error(path,e,$"Unknown element <{e.Name.LocalName}> in <{p.Name.LocalName}>.");}
    private static void AtMostOneEach(XElement parent, string path, params string[] names)
    {
        HashSet<string> singletons = new(names, StringComparer.OrdinalIgnoreCase);
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (XElement child in parent.Elements())
            if (singletons.Contains(child.Name.LocalName) && !seen.Add(child.Name.LocalName))
                throw Error(path, child, $"<{parent.Name.LocalName}> may contain only one <{child.Name.LocalName}> element.");
    }
    private static string Required(XElement e,string n,string p){string v=(string)e.Attribute(n);if(string.IsNullOrWhiteSpace(v))throw Error(p,e,$"Missing required attribute '{n}'.");return v.Trim();} private static string Optional(XElement e,string n,string d)=>(string)e.Attribute(n)??d;
    private static void RequireValue(string value, XElement element, string path, string message) { if (string.IsNullOrWhiteSpace(value)) throw Error(path, element, message); }
    private static int Int(XElement e,string n,int d,int min,int max,string p){string s=(string)e.Attribute(n);if(s==null)return d;if(!int.TryParse(s,NumberStyles.Integer,CultureInfo.InvariantCulture,out int v)||v<min||v>max)throw Error(p,e,$"Attribute '{n}' must be between {min} and {max}.");return v;} private static long Long(XElement e,string n,long d,long min,long max,string p){string s=(string)e.Attribute(n);if(s==null)return d;if(!long.TryParse(s,NumberStyles.Integer,CultureInfo.InvariantCulture,out long v)||v<min||v>max)throw Error(p,e,$"Attribute '{n}' must be between {min} and {max}.");return v;}
    private static int? NullableInt(XElement e,string n,int min,int max,string p){string s=(string)e.Attribute(n);if(s==null)return null;if(!int.TryParse(s,NumberStyles.Integer,CultureInfo.InvariantCulture,out int v)||v<min||v>max)throw Error(p,e,$"Attribute '{n}' must be between {min} and {max}.");return v;}
    private static double? NullableDouble(XElement e,string n,double min,double max,string p){string s=(string)e.Attribute(n);if(s==null)return null;if(!double.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out double v)||double.IsNaN(v)||double.IsInfinity(v)||v<min||v>max)throw Error(p,e,$"Attribute '{n}' must be a non-negative finite number.");return v;}
    private static bool Bool(XElement e,string n,bool d,string p){string s=(string)e.Attribute(n);if(s==null)return d;if(!bool.TryParse(s,out bool v))throw Error(p,e,$"Attribute '{n}' must be true or false.");return v;} private static int Duration(XElement e,string n,int d,string p){string s=(string)e.Attribute(n);if(s==null)return d;if(TimeSpan.TryParse(s,CultureInfo.InvariantCulture,out TimeSpan t)&&t>=TimeSpan.Zero&&t.TotalMilliseconds<=int.MaxValue)return(int)t.TotalMilliseconds;throw Error(p,e,$"Attribute '{n}' must be a non-negative TimeSpan (for example 00:05:00).");}
    private static string Text(XElement e)=>e?.Value.Trim()??string.Empty; private static QuestDirectorLoadException Error(string p,XObject n,string m)=>new(p,n,m);
}
