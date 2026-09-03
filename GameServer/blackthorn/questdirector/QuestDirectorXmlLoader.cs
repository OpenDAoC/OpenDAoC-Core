using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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
    private static readonly HashSet<string> Objectives = new(StringComparer.OrdinalIgnoreCase) { "interact-npc", "whisper-npc", "kill", "collect-item", "use-item", "use-command", "deliver-item", "enter-area", "timer" };
    private static readonly HashSet<string> Conditions = new(StringComparer.OrdinalIgnoreCase) { "level", "realm", "class", "quest-completed", "quest-active", "has-item", "state-is", "in-area", "near-npc" };
    private static readonly HashSet<string> Actions = new(StringComparer.OrdinalIgnoreCase) { "say", "message", "dialogue", "give-item", "remove-item", "set-state", "clear-state", "start-timer", "complete-quest", "fail-quest", "abandon-quest", "follow-db-path" };
    private static readonly HashSet<string> RawMovement = new(StringComparer.OrdinalIgnoreCase) { "x", "y", "z", "heading", "destinationX", "destinationY", "destinationZ" };

    public static QuestDirectorDefinition LoadFile(string path) { using FileStream s = File.OpenRead(path); return Parse(XDocument.Load(s, LoadOptions.SetLineInfo), path); }
    public static QuestDirectorDefinition Parse(string xml, string path = "<memory>") => Parse(XDocument.Parse(xml, LoadOptions.SetLineInfo), path);

    private static QuestDirectorDefinition Parse(XDocument doc, string path)
    {
        XElement root = doc.Root ?? throw new QuestDirectorLoadException(path, doc, "Missing <quest> root.");
        if (root.Name.LocalName != "quest") throw Error(path, root, "Root element must be <quest>.");
        foreach (XAttribute a in root.DescendantsAndSelf().Attributes()) if (RawMovement.Contains(a.Name.LocalName)) throw Error(path, a, $"Raw movement attribute '{a.Name.LocalName}' is forbidden; use a validated area/NPC anchor or <follow-db-path pathId=\"...\"/>.");
        OnlyChildren(root, path, "summary", "story", "items", "eligibility", "on-accept", "on-decline", "state", "steps", "rewards", "on-abandon", "spells");
        AtMostOneEach(root, path, "summary", "story", "items", "eligibility", "on-accept", "on-decline", "state", "steps", "rewards", "on-abandon", "spells");
        DirectorVisibility visibility = ParseVisibility(root, path);
        string id = Required(root, "id", path), name = Required(root, "name", path), startNpc = Required(root, "startNpcId", path);
        XElement stepsNode = root.Element("steps") ?? throw Error(path, root, "A quest requires <steps>.");
        List<QuestDirectorStep> steps = new(); HashSet<string> stepIds = new(StringComparer.OrdinalIgnoreCase);
        foreach (XElement s in stepsNode.Elements())
        {
            if (s.Name.LocalName != "step") throw Error(path, s, "Only <step> is valid inside <steps>.");
            string stepId = Required(s, "id", path); if (!stepIds.Add(stepId)) throw Error(path, s, $"Duplicate step id '{stepId}'.");
            OnlyChildren(s, path, "title", "description", "conditions", "objectives", "on-start", "on-complete", "npc-behaviors", "transitions");
            AtMostOneEach(s, path, "title", "description", "conditions", "objectives", "on-start", "on-complete", "npc-behaviors", "transitions");
            List<QuestDirectorObjective> objectives = ParseObjectives(s.Element("objectives"), path);
            if (objectives.Count == 0) throw Error(path, s, "A step requires at least one objective.");
            string description = Text(s.Element("description"));
            string title = Text(s.Element("title"));
            steps.Add(new(stepId, string.IsNullOrWhiteSpace(title) ? (string.IsNullOrWhiteSpace(description) ? stepId : description) : title, description, Bool(s, "optional", false, path), ParseConditions(s.Element("conditions"), path), objectives, ParseActions(s.Element("on-start"), path), ParseActions(s.Element("on-complete"), path), ParseNpcBehaviors(s.Element("npc-behaviors"), path), ParseTransitions(s.Element("transitions"), path)));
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
        return new(visibility, id, Int(root,"version",1,1,int.MaxValue,path), name, Text(root.Element("summary")), Text(root.Element("story")), Int(root,"minLevel",1,1,50,path), Int(root,"maxLevel",50,1,50,path), Int(root,"repeatLimit",1,0,int.MaxValue,path), startNpc, ParseItems(root.Element("items"),path), ParseConditions(root.Element("eligibility"),path), onAccept, onDecline, steps, ParseRewards(root.Element("rewards"),path), onAbandon, state, path, root.Element("spells") is XElement spells ? SpellDirectorXmlLoader.ParseContainer(spells, path) : SpellDirectorDefinitionExtensions.Empty);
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
            result.Add(new(id, Required(item, "name", path), Int(item, "model", 0, 1, 65535, path)));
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
            string target = Optional(element, "target", Optional(element, "npcId", Optional(element, "mobId", Optional(element, "command", string.Empty)))).Trim();
            string itemId = Optional(element, "itemId", string.Empty).Trim();
            string areaId = Optional(element, "areaId", string.Empty).Trim();
            string phrase = Optional(element, "phrase", string.Empty).Trim();
            int durationMs = Duration(element, "duration", 0, path);
            switch (type)
            {
                case "interact-npc": RequireValue(target, element, path, $"<{type}> requires its target NPC or mob ID."); break;
                case "whisper-npc": RequireValue(target, element, path, "<whisper-npc> requires npcId."); RequireValue(phrase, element, path, "<whisper-npc> requires phrase."); break;
                case "collect-item": case "use-item": RequireValue(itemId, element, path, $"<{type}> requires itemId."); break;
                case "deliver-item": RequireValue(target, element, path, "<deliver-item> requires npcId."); RequireValue(itemId, element, path, "<deliver-item> requires itemId."); break;
                case "enter-area": RequireValue(areaId, element, path, "<enter-area> requires areaId."); break;
                case "use-command":
                    RequireValue(target, element, path, "<use-command> requires command.");
                    target = target.TrimStart('/', '&').Trim();
                    break;
                case "timer" when durationMs <= 0: throw Error(path, element, "<timer> requires a positive duration.");
            }
            result.Add(new(type, target, itemId, areaId, phrase, Int(element, "count", 1, 1, int.MaxValue, path), durationMs));
        }
        return result;
    }

    private static List<QuestDirectorTransition> ParseTransitions(XElement parent, string path)
    {
        List<QuestDirectorTransition> result = new();
        if (parent == null) return result;
        bool sawFallback = false;
        HashSet<string> targets = new(StringComparer.OrdinalIgnoreCase);
        foreach (XElement transition in parent.Elements())
        {
            if (transition.Name.LocalName != "transition") throw Error(path, transition, "Only <transition> is valid inside <transitions>.");
            OnlyChildren(transition, path, "conditions");
            AtMostOneEach(transition, path, "conditions");
            string to = Required(transition, "to", path);
            if (!targets.Add(to)) throw Error(path, transition, $"Transition target '{to}' is declared more than once on this step.");
            List<QuestDirectorCondition> conditions = ParseConditions(transition.Element("conditions"), path);
            if (sawFallback) throw Error(path, transition, "An unconditional transition must be the final transition.");
            if (conditions.Count == 0) sawFallback = true;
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
    private static List<QuestDirectorNpcBehavior> ParseNpcBehaviors(XElement parent, string path)
    {
        List<QuestDirectorNpcBehavior> result = new();
        if (parent == null) return result;
        HashSet<string> npcIds = new(StringComparer.OrdinalIgnoreCase);
        foreach (XElement npc in parent.Elements())
        {
            if (npc.Name.LocalName != "npc") throw Error(path, npc, "Only <npc> is valid inside <npc-behaviors>.");
            string npcId = Required(npc, "npcId", path);
            string directorId = Optional(npc, "directorId", string.Empty).Trim();
            if (!npcIds.Add(npcId)) throw Error(path, npc, $"NPC '{npcId}' is declared more than once in this step.");
            try { result.Add(new(npcId, directorId, NpcDirectorXmlLoader.ParseQuestEvents(npc, path, !string.IsNullOrWhiteSpace(directorId)))); }
            catch (NpcDirectorLoadException ex) { throw Error(path, npc, ex.Message); }
        }
        return result;
    }
    private static List<QuestDirectorCondition> ParseConditions(XElement parent, string path)
    {
        List<QuestDirectorCondition> result = new();
        if (parent == null) return result;
        foreach (XElement element in parent.Elements())
        {
            string type = element.Name.LocalName;
            if (!Conditions.Contains(type)) throw Error(path, element, $"Unknown condition <{type}>.");
            string name = Optional(element, "name", string.Empty).Trim();
            string value = Optional(element, "value", Optional(element, "itemId", Optional(element, "questId", string.Empty))).Trim();
            RequireValue(value, element, path, $"<{type}> requires {(type == "has-item" ? "itemId" : type is "quest-active" or "quest-completed" ? "questId" : "value")}.");
            if (type == "state-is") RequireValue(name, element, path, "<state-is> requires name.");
            if (type == "level" && (!int.TryParse(value, out int level) || level is < 1 or > 50))
                throw Error(path, element, "<level> value must be a whole number from 1 through 50.");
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
            string value = Optional(element, "value", Optional(element, "itemId", Optional(element, "pathId", string.Empty))).Trim();
            switch (element.Name.LocalName)
            {
                case "say": RequireValue(target, element, path, "<say> requires npcId."); break;
                case "give-item": case "remove-item": RequireValue(value, element, path, $"<{element.Name.LocalName}> requires itemId."); break;
                case "set-state": RequireValue(target, element, path, "<set-state> requires target."); RequireValue(value, element, path, "<set-state> requires value."); break;
                case "clear-state": RequireValue(target, element, path, "<clear-state> requires target."); break;
                case "follow-db-path": RequireValue(target, element, path, "<follow-db-path> requires npcId."); break;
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
            result.Add(new(
                element.Name.LocalName,
                target,
                value,
                Text(element),
                Int(element, "amount", Int(element, "count", 0, 0, int.MaxValue, path), 0, int.MaxValue, path),
                delayMs));
        }
        return result;
    }
    private static QuestDirectorRewards ParseRewards(XElement p,string path)
    {
        if(p==null)return new(0,0,0,0,Array.Empty<QuestDirectorRewardItem>());
        List<QuestDirectorRewardItem> items=new();
        HashSet<string> itemIds=new(StringComparer.OrdinalIgnoreCase);
        foreach(XElement e in p.Elements())
        {
            if(e.Name.LocalName!="item")throw Error(path,e,"Only <item> is valid inside <rewards>.");
            string itemId=Required(e,"itemId",path);
            if(!itemIds.Add(itemId))throw Error(path,e,$"Reward item '{itemId}' is declared more than once.");
            items.Add(new(itemId,Int(e,"count",1,1,255,path),Bool(e,"choice",false,path)));
        }
        return new(Long(p,"experience",0,0,long.MaxValue,path),Long(p,"money",0,0,long.MaxValue,path),Int(p,"realmPoints",0,0,int.MaxValue,path),Int(p,"bountyPoints",0,0,int.MaxValue,path),items);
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
    private static bool Bool(XElement e,string n,bool d,string p){string s=(string)e.Attribute(n);if(s==null)return d;if(!bool.TryParse(s,out bool v))throw Error(p,e,$"Attribute '{n}' must be true or false.");return v;} private static int Duration(XElement e,string n,int d,string p){string s=(string)e.Attribute(n);if(s==null)return d;if(TimeSpan.TryParse(s,CultureInfo.InvariantCulture,out TimeSpan t)&&t>=TimeSpan.Zero&&t.TotalMilliseconds<=int.MaxValue)return(int)t.TotalMilliseconds;throw Error(p,e,$"Attribute '{n}' must be a non-negative TimeSpan (for example 00:05:00).");}
    private static string Text(XElement e)=>e?.Value.Trim()??string.Empty; private static QuestDirectorLoadException Error(string p,XObject n,string m)=>new(p,n,m);
}
