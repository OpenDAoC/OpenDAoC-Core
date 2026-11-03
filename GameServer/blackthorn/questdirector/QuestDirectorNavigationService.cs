using System;
using System.Collections.Generic;
using DOL.Database;
using DOL.GS;

namespace Blackthorn.GS.QuestDirector;

/// <summary>
/// A resolved, player-facing travel destination for a quest-directed player. Coordinates are
/// absolute world coordinates paired with the region they belong to, ready for a teleport.
/// </summary>
public sealed record QuestDirectorNavigationTarget(
    string QuestName,
    string Action,
    string Destination,
    ushort RegionId,
    int X,
    int Y,
    int Z,
    ushort Heading,
    GameNPC Npc);

/// <summary>
/// Read-only navigation over the Quest Director: given a player, decide where they should travel
/// next for their epic arc and resolve that spot with the same anchor data the live quest system
/// uses. Nothing here advances or mutates quest progress.
/// </summary>
public static class QuestDirectorNavigationService
{
    /// <summary>
    /// An epic quest is authored under a directory segment named "epic". Name prefixes are not
    /// reliable (many unrelated quests borrow the "Epic -" display prefix), so the source path is
    /// the source of truth.
    /// </summary>
    public static bool IsEpicQuest(QuestDirectorDefinition definition)
    {
        string path = definition?.SourcePath;
        if (string.IsNullOrWhiteSpace(path)) return false;
        string[] segments = path.Split(SegmentSeparators, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < segments.Length; i++)
            if (segments[i].Equals("epic", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static readonly char[] SegmentSeparators = { '/', '\\' };

    /// <summary>Resolves the player's next epic travel target from the live quest registry.</summary>
    public static bool TryResolveNextTarget(GamePlayer player, out QuestDirectorNavigationTarget target, out string message) =>
        TryResolveNextTarget(player, QuestDirectorRegistry.Definitions, out target, out message);

    /// <summary>Resolves one explicitly selected active epic when several are in progress.</summary>
    public static bool TryResolveActiveTarget(GamePlayer player, string questId, out QuestDirectorNavigationTarget target, out string message)
    {
        target = null;
        message = null;
        if (player == null || string.IsNullOrWhiteSpace(questId))
        {
            message = "Specify an active epic quest ID. Use /epic list to see the IDs.";
            return false;
        }

        IReadOnlyList<QuestDirectorRuntimeState> runtimes = QuestDirectorNpcBehaviorService.GetRuntimes(player);
        for (int i = 0; i < runtimes.Count; i++)
        {
            QuestDirectorRuntimeState runtime = runtimes[i];
            QuestDirectorDefinition definition = runtime?.BoundDefinition;
            if (definition == null || !IsEpicQuest(definition) || !definition.Id.Equals(questId, StringComparison.OrdinalIgnoreCase)) continue;

            QuestDirectorNavigationTarget candidate = null;
            bool resolved = runtime.Status == QuestDirectorRuntimeStatus.Active
                ? TryResolveObjectiveTarget(runtime, out candidate)
                : runtime.Status is QuestDirectorRuntimeStatus.AwaitingRewardChoice or QuestDirectorRuntimeStatus.RewardsPending &&
                  TryResolveGiverTarget(player, definition, out candidate);
            if (!resolved)
            {
                message = $"{definition.Name} has no travel target for its current step.";
                return false;
            }
            if (!VerifyTargetRegion(candidate, out message)) return false;
            target = candidate;
            return true;
        }
        message = $"'{questId}' is not one of your active epic quests. Use /epic list to see the IDs.";
        return false;
    }

    /// <summary>
    /// Resolves the player's next epic travel target from a supplied definition set. An active epic
    /// routes to its current step's first reachable objective; otherwise the next epic the player
    /// should visit is selected by chain progression, realm, class, and level, and resolved to its giver.
    /// </summary>
    public static bool TryResolveNextTarget(
        GamePlayer player,
        IEnumerable<QuestDirectorDefinition> epicDefinitions,
        out QuestDirectorNavigationTarget target,
        out string message)
    {
        target = null;
        message = null;
        if (player == null)
        {
            message = "No player is in scope.";
            return false;
        }

        // Active epics take priority: the player is already committed, so route within the chain.
        bool sawActiveEpic = false;
        string activeMessage = null;
        IReadOnlyList<QuestDirectorRuntimeState> runtimes = QuestDirectorNpcBehaviorService.GetRuntimes(player);
        for (int i = 0; i < runtimes.Count; i++)
        {
            QuestDirectorRuntimeState runtime = runtimes[i];
            if (runtime?.BoundDefinition == null || !IsEpicQuest(runtime.BoundDefinition)) continue;

            if (runtime.Status == QuestDirectorRuntimeStatus.Active)
            {
                sawActiveEpic = true;
                if (TryResolveObjectiveTarget(runtime, out QuestDirectorNavigationTarget candidate))
                {
                    if (VerifyTargetRegion(candidate, out string regionMessage))
                    {
                        target = candidate;
                        return true;
                    }
                    activeMessage ??= regionMessage;
                }
                else
                {
                    activeMessage ??= $"{runtime.BoundDefinition.Name} is active, but no travel target is available for its current step.";
                }
                continue;
            }

            if (runtime.Status is QuestDirectorRuntimeStatus.AwaitingRewardChoice or QuestDirectorRuntimeStatus.RewardsPending)
            {
                sawActiveEpic = true;
                if (TryResolveGiverTarget(player, runtime.BoundDefinition, out QuestDirectorNavigationTarget candidate))
                {
                    if (VerifyTargetRegion(candidate, out string regionMessage))
                    {
                        target = candidate;
                        return true;
                    }
                    activeMessage ??= regionMessage;
                }
                else
                {
                    activeMessage ??= $"{runtime.BoundDefinition.Name} is awaiting completion; return to its quest giver.";
                }
                continue;
            }
        }

        if (sawActiveEpic)
        {
            target = null;
            message = activeMessage ?? "Your epic quest has no travel target right now.";
            return false;
        }

        QuestDirectorDefinition next = SelectNextEpic(player, epicDefinitions);
        if (next == null)
        {
            message = "No epic quest is available for you right now.";
            return false;
        }

        if (!TryResolveGiverTarget(player, next, out target) || !VerifyTargetRegion(target, out message))
        {
            target = null;
            message = $"The next epic quest is {next.Name}, but its quest giver could not be located.";
            return false;
        }
        return true;
    }

    /// <summary>
    /// Selects the epic the player should pursue next: the continuation of the furthest completed
    /// chapter, otherwise the lowest-level attainable epic they have not started or finished.
    /// </summary>
    internal static QuestDirectorDefinition SelectNextEpic(GamePlayer player, IEnumerable<QuestDirectorDefinition> epicDefinitions)
    {
        if (player == null || epicDefinitions == null) return null;

        List<QuestDirectorDefinition> epics = new();
        foreach (QuestDirectorDefinition definition in epicDefinitions)
            if (definition != null && IsEpicQuest(definition) && definition.Visibility == DirectorVisibility.Live)
                epics.Add(definition);
        if (epics.Count == 0) return null;

        QuestDirectorDefinition continuationSource = null;
        QuestDirectorDefinition continuationNext = null;
        for (int i = 0; i < epics.Count; i++)
        {
            QuestDirectorDefinition completed = epics[i];
            if (string.IsNullOrWhiteSpace(completed.NextQuestId)) continue;
            if (!QuestDirectorPersistenceService.HasCompleted(player, completed.Id)) continue;

            QuestDirectorDefinition next = FindById(epics, completed.NextQuestId);
            if (next == null) continue;
            if (QuestDirectorPersistenceService.HasCompleted(player, next.Id)) continue;
            if (QuestDirectorNpcBehaviorService.TryGetRuntime(player, next.Id, out _)) continue;
            if (!QuestDirectorRegistry.CanStart(player, next, out _)) continue;
            if (continuationSource == null || completed.MinLevel > continuationSource.MinLevel)
            {
                continuationSource = completed;
                continuationNext = next;
            }
        }
        if (continuationNext != null) return continuationNext;

        QuestDirectorDefinition earliest = null;
        for (int i = 0; i < epics.Count; i++)
        {
            QuestDirectorDefinition candidate = epics[i];
            if (QuestDirectorPersistenceService.HasCompleted(player, candidate.Id)) continue;
            if (QuestDirectorNpcBehaviorService.TryGetRuntime(player, candidate.Id, out _)) continue;
            if (!QuestDirectorRegistry.CanStart(player, candidate, out _)) continue;
            if (earliest == null || candidate.MinLevel < earliest.MinLevel) earliest = candidate;
        }
        return earliest;
    }

    private static QuestDirectorDefinition FindById(List<QuestDirectorDefinition> definitions, string id)
    {
        for (int i = 0; i < definitions.Count; i++)
            if (string.Equals(definitions[i].Id, id, StringComparison.OrdinalIgnoreCase)) return definitions[i];
        return null;
    }

    private static bool TryResolveObjectiveTarget(QuestDirectorRuntimeState runtime, out QuestDirectorNavigationTarget target)
    {
        target = null;
        QuestDirectorDefinition definition = runtime.BoundDefinition;
        int stepIndex = runtime.CurrentStepIndex;
        if (stepIndex < 0 || stepIndex >= definition.Steps.Count) return false;

        QuestDirectorStep step = definition.Steps[stepIndex];
        QuestDirectorCompiledDefinition.Step compiled = QuestDirectorCompiledDefinition.For(definition).Steps[stepIndex];
        for (int i = 0; i < step.Objectives.Count; i++)
        {
            int required = compiled.Required[i];
            int progress = runtime.ObjectiveProgress.TryGetValue(compiled.ProgressKeys[i], out int current) ? current : 0;
            if (progress >= required) continue;
            if (TryResolveObjective(step.Objectives[i], out string action, out string destination,
                    out ushort regionId, out int x, out int y, out int z, out ushort heading, out GameNPC npc))
            {
                target = new QuestDirectorNavigationTarget(definition.Name, action, destination, regionId, x, y, z, heading, npc);
                return true;
            }
        }
        return false;
    }

    private static bool TryResolveObjective(
        QuestDirectorObjective objective,
        out string action,
        out string destination,
        out ushort regionId,
        out int x,
        out int y,
        out int z,
        out ushort heading,
        out GameNPC npc)
    {
        action = null;
        destination = null;
        regionId = 0;
        x = y = z = 0;
        heading = 0;
        npc = null;
        if (objective == null) return false;

        switch (objective.Type.ToLowerInvariant())
        {
            case "interact-npc":
            case "whisper-npc":
            case "deliver-item":
            case "quest-completed":
                if (!QuestDirectorOfferService.TryResolveNpcAnchor(objective.Target, out string talkName, out npc,
                        out regionId, out x, out y, out z, out heading)) return false;
                destination = DescribeDestination(npc, regionId, x, y, z);
                action = objective.Type.Equals("deliver-item", StringComparison.OrdinalIgnoreCase)
                    ? $"Deliver the quest item to {DisplayName(talkName)}"
                    : $"Talk to {DisplayName(talkName)}";
                return true;

            case "kill":
                if (string.Equals(objective.Match, "name", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.IsNullOrWhiteSpace(objective.Target)) return false;
                    GameNPC[] named = WorldMgr.GetNPCsByName(objective.Target);
                    for (int i = 0; i < named.Length; i++)
                        if (named[i]?.CurrentZone != null)
                        {
                            npc = named[i];
                            regionId = named[i].CurrentRegionID;
                            x = named[i].X; y = named[i].Y; z = named[i].Z; heading = named[i].Heading;
                            break;
                        }
                    if (npc == null) return false;
                }
                else if (!QuestDirectorOfferService.TryResolveNpcAnchor(objective.Target, out _, out npc,
                             out regionId, out x, out y, out z, out heading))
                    return false;
                destination = DescribeDestination(npc, regionId, x, y, z);
                action = $"Hunt {DisplayName(npc?.Name ?? objective.Target)}";
                return true;

            case "enter-area":
                DbArea area = FindArea(objective.AreaId);
                if (area != null)
                {
                    regionId = area.Region;
                    x = area.X; y = area.Y; z = area.Z; heading = 0;
                }
                else if (objective.AreaId.StartsWith("description:", StringComparison.OrdinalIgnoreCase)
                    && Blackthorn.GS.ArcOfAgesQuestAreas.TryGetQuestAreaAnchor(objective.AreaId[12..], out npc))
                {
                    regionId = npc.CurrentRegionID;
                    x = npc.X; y = npc.Y; z = npc.Z; heading = npc.Heading;
                }
                else if (!QuestDirectorOfferService.TryResolveNpcAnchor(objective.AreaId, out _, out npc,
                    out regionId, out x, out y, out z, out heading)) return false;
                destination = DescribeDestination(null, regionId, x, y, z);
                action = area == null || string.IsNullOrWhiteSpace(area.Description)
                    ? "Travel to the marked area"
                    : $"Travel to {area.Description}";
                return true;

            default:
                // collect-item, use-item, use-command, and timer have no single world anchor.
                return false;
        }
    }

    private static DbArea FindArea(string areaId)
    {
        if (string.IsNullOrWhiteSpace(areaId)) return null;
        foreach (DbArea area in DOL.GS.GameServer.Database.SelectObjects<DbArea>(DB.Column("Area_ID").IsEqualTo(areaId)))
            return area;
        return null;
    }

    private static bool TryResolveGiverTarget(GamePlayer player, QuestDirectorDefinition definition, out QuestDirectorNavigationTarget target)
    {
        target = null;
        IReadOnlyList<string> giverIds = QuestDirectorOfferService.ResolveGiverIds(player, definition);
        for (int i = 0; i < giverIds.Count; i++)
        {
            if (!QuestDirectorOfferService.TryResolveNpcAnchor(giverIds[i], out string name, out GameNPC npc,
                    out ushort regionId, out int x, out int y, out int z, out ushort heading)) continue;
            target = new QuestDirectorNavigationTarget(
                definition.Name,
                $"Speak with {DisplayName(name)}",
                DescribeDestination(npc, regionId, x, y, z),
                regionId, x, y, z, heading, npc);
            return true;
        }
        return false;
    }

    private static bool VerifyTargetRegion(QuestDirectorNavigationTarget target, out string message)
    {
        message = null;
        if (target == null)
        {
            message = "No epic travel target is available right now.";
            return false;
        }
        if (WorldMgr.GetRegion(target.RegionId) == null)
        {
            message = $"The destination for {target.QuestName} ({target.Destination}) is not currently reachable.";
            return false;
        }
        return true;
    }

    private static string DisplayName(string name) => string.IsNullOrWhiteSpace(name) ? "the marked target" : name;

    internal static string DescribeDestination(GameNPC npc, ushort regionId, int x, int y, int z, bool includeZoneWithArea = true)
    {
        string zoneText;
        string areaText;
        if (npc?.CurrentZone != null)
        {
            zoneText = npc.CurrentZone.Description;
            areaText = npc.LocalTownController?.Name;
            if (string.IsNullOrWhiteSpace(areaText))
                areaText = MostSpecificAreaDescription(npc.CurrentAreas);
        }
        else
        {
            Region region = WorldMgr.GetRegion(regionId);
            zoneText = region?.GetZone(x, y)?.Description;
            areaText = MostSpecificAreaDescription(region?.GetAreasOfSpot(x, y, z));
        }

        if (!string.IsNullOrWhiteSpace(areaText) && !string.Equals(areaText, zoneText, StringComparison.OrdinalIgnoreCase))
            return includeZoneWithArea && !string.IsNullOrWhiteSpace(zoneText) ? $"{areaText} in {zoneText}" : areaText;
        if (!string.IsNullOrWhiteSpace(zoneText)) return zoneText;
        return "the marked location";
    }

    internal static string MostSpecificAreaDescription(IEnumerable<IArea> areas)
    {
        if (areas == null) return null;

        AbstractArea best = null;
        long bestFootprint = long.MaxValue;
        bool bestIsBindArea = true;

        foreach (IArea candidate in areas)
        {
            if (candidate is not AbstractArea area || string.IsNullOrWhiteSpace(area.Description)) continue;

            // Bind areas commonly overlap buildings and districts. They are useful mechanically,
            // but are rarely the location a player means when looking for an NPC.
            bool isBindArea = area is Area.BindArea;
            long footprint = area switch
            {
                Area.Square square => (long)square.Width * square.Height,
                Area.Circle circle => (long)circle.Radius * circle.Radius,
                Area.Polygon polygon => (long)polygon.Radius * polygon.Radius,
                _ => long.MaxValue
            };

            if (best == null || (bestIsBindArea && !isBindArea) || bestIsBindArea == isBindArea && footprint < bestFootprint)
            {
                best = area;
                bestFootprint = footprint;
                bestIsBindArea = isBindArea;
            }
        }

        return best?.Description;
    }
}
