using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Blackthorn.GS.QuestDirector;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.GS.NpcDirector;

/// <summary>
/// GM helpers for reviewing NPC Director NPCs in the world: <c>/npcdirector check</c> walks them newest first,
/// and examining one tells a GM what it is for.
/// </summary>
public static class NpcDirectorCheck
{
    /// <summary>Player temp property: definition ids this GM has already visited with /npcdirector check.</summary>
    public const string VisitedProperty = "NPC_DIRECTOR_CHECK_VISITED";

    public sealed record Stop(NpcDirectorDefinition Definition, GameNPC Npc, DateTime AddedUtc);

    /// <summary>directoroverload key prefix for the UTC time a definition was first loaded on this server.</summary>
    public const string FirstSeenKeyPrefix = "seen:";
    private static readonly object FirstSeenSync = new();
    private static Dictionary<string, DateTime> _firstSeen;

    /// <summary>
    /// Records, once per definition id, when this server first loaded it (a "seen:&lt;id&gt;" directoroverload row),
    /// so /npcdirector check can put newly added NPCs first. Called after startup spawning and /npcdirector reload.
    /// Definitions present when this first runs share that time and fall back to id order.
    /// </summary>
    public static void RecordFirstSeen()
    {
        try
        {
            lock (FirstSeenSync)
            {
                Dictionary<string, DateTime> known = LoadFirstSeen();
                DateTime now = DateTime.UtcNow;
                List<DbDirectorOverload> added = new();
                foreach (NpcDirectorDefinition definition in NpcDirectorRegistry.Definitions)
                {
                    if (definition.Visibility != DirectorVisibility.Live || known.ContainsKey(definition.Id))
                        continue;
                    known[definition.Id] = now;
                    added.Add(new DbDirectorOverload { Key = FirstSeenKeyPrefix + definition.Id, Contents = now.ToString("o") });
                }
                if (added.Count > 0)
                    GameServer.Database.AddObject(added);
                _firstSeen = known;
            }
        }
        catch (Exception)
        {
            // Ordering only; never block Director startup or reload.
        }
    }

    private static Dictionary<string, DateTime> LoadFirstSeen()
    {
        Dictionary<string, DateTime> known = new(StringComparer.OrdinalIgnoreCase);
        foreach (DbDirectorOverload row in GameServer.Database.SelectAllObjects<DbDirectorOverload>())
        {
            if (row?.Key == null || !row.Key.StartsWith(FirstSeenKeyPrefix, StringComparison.OrdinalIgnoreCase))
                continue;
            if (DateTime.TryParse(row.Contents, null, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime seen))
                known[row.Key.Substring(FirstSeenKeyPrefix.Length)] = seen.ToUniversalTime();
        }
        return known;
    }

    /// <summary>Live NPC Director NPCs, newest first by when this server first loaded their definition.</summary>
    public static List<Stop> GetStops()
    {
        Dictionary<string, GameNPC> live = new(StringComparer.OrdinalIgnoreCase);
        foreach (GameNPC npc in WorldMgr.GetAllNPCs())
        {
            if (npc?.Brain is not NpcDirectorBrain brain || npc.ObjectState != GameObject.eObjectState.Active || npc.CurrentRegion == null)
                continue;
            // Prefer the fixed spawn (InternalID == definition id) over quest-spawned copies.
            if (!live.TryGetValue(brain.DefinitionId, out GameNPC existing)
                || !string.Equals(existing.InternalID, brain.DefinitionId, StringComparison.OrdinalIgnoreCase))
                live[brain.DefinitionId] = npc;
        }

        Dictionary<string, DateTime> firstSeen;
        lock (FirstSeenSync)
            firstSeen = _firstSeen;
        if (firstSeen == null)
        {
            RecordFirstSeen();
            lock (FirstSeenSync)
                firstSeen = _firstSeen ?? new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        }

        List<Stop> stops = new();
        foreach ((string id, GameNPC npc) in live)
        {
            if (!NpcDirectorRegistry.TryGetById(id, out NpcDirectorDefinition definition))
                continue;
            DateTime added = firstSeen.TryGetValue(id, out DateTime seen) ? seen : DateTime.MinValue;
            stops.Add(new Stop(definition, npc, added));
        }

        return stops
            .OrderByDescending(stop => stop.AddedUtc)
            .ThenBy(stop => stop.Definition.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Teleports the GM to the newest NPC Director NPC they have not visited yet and describes it.</summary>
    public static IEnumerable<string> Next(GamePlayer player)
    {
        List<Stop> stops = GetStops();
        if (stops.Count == 0)
        {
            yield return "No NPC Director NPCs are in the world.";
            yield break;
        }

        HashSet<string> visited = player.TempProperties.GetProperty<HashSet<string>>(VisitedProperty);
        if (visited == null)
        {
            visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            player.TempProperties.SetProperty(VisitedProperty, visited);
        }

        int index = stops.FindIndex(stop => !visited.Contains(stop.Definition.Id));
        if (index < 0)
        {
            visited.Clear();
            index = 0;
            yield return $"You have visited all {stops.Count} NPC Director NPCs; starting again from the newest.";
        }

        Stop next = stops[index];
        visited.Add(next.Definition.Id);
        GameNPC npc = next.Npc;
        player.MoveTo(npc.CurrentRegionID, npc.X, npc.Y, npc.Z, player.Heading);

        int remaining = stops.Count(stop => !visited.Contains(stop.Definition.Id));
        string added = next.AddedUtc == DateTime.MinValue ? "unknown" : next.AddedUtc.ToString("yyyy-MM-dd HH:mm") + " UTC";
        yield return $"[{index + 1}/{stops.Count}, {remaining} unvisited] {npc.Name} ({next.Definition.Id}), region {npc.CurrentRegionID}, first seen {added}.";
        foreach (string line in Describe(next.Definition))
            yield return line;
    }

    public static void Reset(GamePlayer player) => player.TempProperties.RemoveProperty(VisitedProperty);

    /// <summary>Examine lines for a GM targeting an NPC Director NPC; empty for anything else.</summary>
    public static IEnumerable<string> GetExamineLines(GameNPC npc)
    {
        if (npc?.Brain is not NpcDirectorBrain brain || !NpcDirectorRegistry.TryGetById(brain.DefinitionId, out NpcDirectorDefinition definition))
            yield break;

        string copy = string.Equals(npc.InternalID, definition.Id, StringComparison.OrdinalIgnoreCase) ? "fixed spawn" : "spawned copy";
        yield return $"[GM] NPC Director '{definition.Id}' ({copy}).";
        foreach (string line in Describe(definition))
            yield return line;
    }

    /// <summary>What a definition is for: its content folder and every quest that uses it.</summary>
    public static IEnumerable<string> Describe(NpcDirectorDefinition definition)
    {
        string group = GetGroup(definition.SourceFile);
        string file = string.IsNullOrEmpty(definition.SourceFile) ? "?" : Path.GetFileName(definition.SourceFile);
        string guild = string.IsNullOrWhiteSpace(definition.GuildName) ? string.Empty : $", <{definition.GuildName}>";
        yield return $"[GM] Group: {group} ({file}{guild}), level {definition.Level}, {(definition.Passive ? "passive" : "aggressive")}.";

        List<string> uses = GetQuestUses(definition);
        if (uses.Count == 0)
        {
            yield return "[GM] For: no Quest Director quest uses it (ambient, encounter or legacy-quest NPC).";
            yield break;
        }

        const int MaxShown = 6;
        foreach (string use in uses.Take(MaxShown))
            yield return $"[GM] For: {use}";
        if (uses.Count > MaxShown)
            yield return $"[GM] ...and {uses.Count - MaxShown} more quest use(s).";
    }

    private static List<string> GetQuestUses(NpcDirectorDefinition definition)
    {
        string id = definition.Id;
        string name = definition.Name;
        bool Matches(string value) =>
            !string.IsNullOrWhiteSpace(value)
            && (string.Equals(value, id, StringComparison.OrdinalIgnoreCase) || string.Equals(value, name, StringComparison.OrdinalIgnoreCase));

        List<string> uses = new();
        foreach (QuestDirectorDefinition quest in QuestDirectorRegistry.Definitions.OrderBy(q => q.MinLevel).ThenBy(q => q.Id))
        {
            List<string> roles = new();
            if (Matches(quest.StartNpcId) || quest.OfferNpcs.Any(offer => Matches(offer.NpcId)))
                roles.Add("gives the quest");

            bool objective = false, scripted = false, spawned = false;
            foreach (QuestDirectorStep step in quest.Steps)
            {
                objective |= step.Objectives.Any(o => Matches(o.Target) || Matches(o.MapTarget));
                scripted |= step.NpcBehaviors.Any(b => Matches(b.NpcId) || Matches(b.DirectorId));
                spawned |= SpawnsIt(step.OnStart) || SpawnsIt(step.OnComplete) || SpawnsIt(step.OnProgress);
            }
            spawned |= SpawnsIt(quest.OnAccept);

            if (objective) roles.Add("objective target");
            if (scripted) roles.Add("scripted in steps");
            if (spawned) roles.Add("spawned by the quest");
            if (roles.Count == 0)
                continue;

            string chain = string.IsNullOrWhiteSpace(quest.Storyline) ? string.Empty : $" [{quest.Storyline}]";
            string draft = quest.Visibility == DirectorVisibility.Live ? string.Empty : $" ({quest.Visibility})";
            uses.Add($"{string.Join(", ", roles)}: '{quest.Name}' ({quest.Id}, L{quest.MinLevel}-{quest.MaxLevel}, {quest.Category}){chain}{draft}");
        }
        return uses;

        bool SpawnsIt(IReadOnlyList<QuestDirectorAction> actions) =>
            actions != null && actions.Any(a => a.Type != null && a.Type.Contains("spawn", StringComparison.OrdinalIgnoreCase)
                && (Matches(a.Target) || Matches(a.Value)));
    }

    private static string GetGroup(string sourceFile)
    {
        if (string.IsNullOrEmpty(sourceFile))
            return "unknown";
        string directory = Path.GetDirectoryName(Path.GetFullPath(sourceFile)) ?? string.Empty;
        string root = Path.GetFullPath(NpcDirectorRegistry.DirectoryPath ?? string.Empty).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string relative = directory.StartsWith(root, StringComparison.OrdinalIgnoreCase)
            ? directory.Substring(root.Length).Trim(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            : Path.GetFileName(directory);
        return string.IsNullOrEmpty(relative) ? "general" : relative.Replace('\\', '/');
    }
}
