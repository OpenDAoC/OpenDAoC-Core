using System;
using System.Collections.Generic;
using System.Linq;
using Blackthorn.GS.NpcDirector;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;

namespace Blackthorn.GS.QuestDirector;

/// <summary>Turns a quest's configured giver into an in-world native quest offer.</summary>
public static class QuestDirectorOfferService
{
    private const string PendingOfferKey = "QuestDirector.PendingNativeOffer";
    private sealed record PendingOffer(GameNPC Npc, IReadOnlyList<QuestDirectorDefinition> Offers, int Index);

    public static bool TryOffer(GamePlayer player, GameNPC npc)
    {
        if (player == null || npc == null) return false;
        IReadOnlyList<QuestDirectorDefinition> offers = Available(player, npc);
        if (offers.Count == 0) return false;
        ShowOffer(player, npc, offers, 0);
        return true;
    }

    /// <summary>Reports whether this NPC can currently offer a Director quest to the player.</summary>
    public static bool HasAvailableOffer(GamePlayer player, GameNPC npc) =>
        player != null && npc != null && Available(player, npc).Count > 0;

    /// <summary>Consumes a native offer response without creating a parallel legacy RewardQuest.</summary>
    public static bool TryHandleNativeResponse(GamePlayer player, GameLiving source, bool accepted)
    {
        PendingOffer pending = player?.TempProperties.GetProperty<PendingOffer>(PendingOfferKey);
        if (pending == null || source == null || source.ObjectID != pending.Npc.ObjectID) return false;

        player.TempProperties.RemoveProperty(PendingOfferKey);
        player.TempProperties.RemoveProperty(PlayerRewardQuestProgress.QUEST_ID_PROPERTY_KEY);
        QuestDirectorDefinition offered = pending.Offers[pending.Index];
        if (!accepted)
        {
            if (QuestDirectorRegistry.TryGet(offered.Id, out QuestDirectorDefinition declined) && declined.Version == offered.Version)
                QuestDirectorActionExecutor.Execute(player, null, declined.OnDecline, false);
            if (pending.Index + 1 < pending.Offers.Count) ShowOffer(player, pending.Npc, pending.Offers, pending.Index + 1);
            return true;
        }

        if (!pending.Npc.IsWithinRadius(player, WorldMgr.INTERACT_DISTANCE))
        {
            player.Out.SendMessage("You are too far away from the quest giver.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return true;
        }
        if (!QuestDirectorRegistry.TryGet(offered.Id, out QuestDirectorDefinition current) || current.Version != offered.Version)
        {
            player.Out.SendMessage("That quest changed while its offer was open. Speak to the giver again.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return true;
        }
        if (!QuestDirectorRegistry.CanStart(offered.Id, player, out string error))
        {
            player.Out.SendMessage(error, eChatType.CT_System, eChatLoc.CL_SystemWindow);
            return true;
        }

        QuestDirectorRegistry.CreateRuntime(offered.Id, player);
        // Match the normal RewardQuest acceptance path: eligibility changed when the
        // runtime was attached, so immediately replace the giver's quest effect.
        player.Out.SendNPCsQuestEffect(pending.Npc, pending.Npc.GetQuestIndicator(player));
        QuestDirectorNpcBehaviorService.TryPromptCurrentWhisper(player, pending.Npc);
        return true;
    }

    internal static RewardQuestTemplate BuildNativeOffer(GamePlayer player, QuestDirectorDefinition offer)
    {
        int clientQuestId = GetClientQuestId(offer.Id);
        DBRewardQuest data = new()
        {
            ID = clientQuestId,
            UUID = $"quest-director-offer:{offer.Id}:{offer.Version}",
            Creator = "QuestDirectorOffer",
            Name = offer.Name,
            Category = offer.Category,
            CustomDesign = offer.Design,
            StoryText = BuildOfferStory(offer),
            Summary = offer.Summary,
            MinLevel = (byte)Math.Clamp(offer.MinLevel, 0, byte.MaxValue),
            MaxLevel = (byte)Math.Clamp(offer.MaxLevel, 0, byte.MaxValue),
            RecommendedLevel = (byte)Math.Clamp(offer.MinLevel, 0, byte.MaxValue),
            RewardMoney = offer.Rewards.Money,
            RewardXP = QuestDirectorRewardCalculator.GetExperience(player, offer),
            MaxCount = (ushort)Math.Clamp(offer.RepeatLimit, 0, ushort.MaxValue),
            FinishType = (int)eQuestFinishType.Button
        };
        List<DBRewardQuestStep> steps = new();
        List<BTUIQuestMapPoint[]> stepPoints = new(offer.Steps.Count);
        for (int index = 0; index < offer.Steps.Count; index++)
        {
            BTUIQuestMapPoint[] points = ResolveMapPoints(offer.Steps, index);
            stepPoints.Add(points);
            steps.Add(new DBRewardQuestStep
            {
                ID = index + 1,
                QuestID = clientQuestId,
                Index = index + 1,
                RepeatNo = 1,
                Description = string.IsNullOrWhiteSpace(offer.Steps[index].Goal)
                    ? offer.Steps[index].Title
                    : offer.Steps[index].Goal,
                ZoneID = points.Length == 0 ? 0 : points[0].ZoneId,
                XOffset = points.Length == 0 ? 0 : points[0].X,
                YOffset = points.Length == 0 ? 0 : points[0].Y
            });
        }

        RewardQuestTemplate template = new QuestDirectorRewardQuestTemplate(offer, data, steps);
        for (int index = 0; index < template.Goals.Count && index < stepPoints.Count; index++)
        {
            BTUIQuestMapPoint[] points = stepPoints[index];
            if (points.Length == 0) continue;
            template.Goals[index].AddMapMarkerGroup(new BTUIMapMarker
            {
                id = $"quest-director-{offer.Id}-step-{index + 1}",
                name = offer.Steps[index].Title,
                type = EMapMarkerType.QuestStepGoal.GetStringValue(),
                questId = clientQuestId,
                questStepId = index + 1
            }, points);
        }
        foreach (QuestDirectorRewardItem reward in offer.Rewards.Items)
        {
            if (!string.IsNullOrWhiteSpace(reward.ClassName) && !QuestDirectorConditionEvaluator.MatchesClass(player, reward.ClassName))
                continue;
            DbItemTemplate item = DOL.GS.Scripts.StartDbCache.GetItemTemplate(reward.ItemId);
            if (item == null) continue;
            if (reward.Choice) template.OptionalRewards.Add(item);
            else template.FinalRewards.Add(item);
        }
        template.NumOptionalRewardsChoice = template.OptionalRewards.Count > 0 ? (byte)1 : (byte)0;
        return template;
    }

    /// <summary>Builds the launcher's available-quest row for an eligible Director quest.</summary>
    internal static BTUIQuest BuildAvailableCatalogQuest(BTPlayer player, QuestDirectorDefinition offer, bool capQuestXpToPlayerLevel)
    {
        if (player == null || offer == null || !QuestDirectorRegistry.CanStart(offer.Id, player)) return null;

        List<OfferLocation> locations = ResolveOfferLocations(player, offer);
        if (locations.Count == 0) return null;

        RewardQuestTemplate template = BuildNativeOffer(player, offer);
        OfferLocation first = locations[0];
        template.Zone = WorldMgr.GetZone(first.ZoneId);
        BTUIQuest catalogTemplate = template.GetOrBuildBTUIQuestTemplate();
        List<BTUIMapMarker> markers = new(locations.Count);
        for (int index = 0; index < locations.Count; index++)
        {
            OfferLocation location = locations[index];
            markers.Add(new BTUIMapMarker
            {
                id = $"quest-director-{offer.Id}-accept-{index + 1}",
                name = offer.Name,
                type = EMapMarkerType.QuestAccept.GetStringValue(),
                x = location.X,
                y = location.Y,
                z = location.Z,
                zoneId = location.ZoneId,
                questId = template.ID
            });
        }

        List<BTUIQuestStep> steps = new(1)
        {
            new BTUIQuestStep
            {
                Current = 0,
                Max = 1,
                Description = $"Talk to {first.Name} in {first.Location} to start the quest",
                isComplete = false,
                ID = 9999
            }
        };
        BTUIQuest availableQuest = catalogTemplate.CreateAvailableQuest(
            template.ExperiencePercent(player.Level, capQuestXpToPlayerLevel),
            template.EffectiveRewardXPForLevel(player.Level, capQuestXpToPlayerLevel),
            steps,
            markers);
        availableQuest.Category = template.Category;
        availableQuest.Storyline = string.IsNullOrEmpty(offer.Storyline) ? null : offer.Storyline;
        return availableQuest;
    }

    internal static int GetClientQuestId(string questId)
    {
        unchecked
        {
            uint hash = 2166136261;
            for (int index = 0; index < questId.Length; index++)
            {
                hash ^= char.ToLowerInvariant(questId[index]);
                hash *= 16777619;
            }
            return 1_500_000_000 + (int)(hash % 500_000_000);
        }
    }

    private sealed record OfferLocation(string Name, string Location, ushort ZoneId, int X, int Y, int Z);

    private static List<OfferLocation> ResolveOfferLocations(GamePlayer player, QuestDirectorDefinition offer)
    {
        List<OfferLocation> locations = new();
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<string> giverIds = ResolveGiverIds(player, offer);
        for (int index = 0; index < giverIds.Count; index++) AddOfferLocation(giverIds[index], locations, seen);
        return locations;
    }

    /// <summary>
    /// The quest givers this offer may be accepted from for the given player: class-filtered
    /// offer entries when configured, otherwise the single start NPC. Shared with navigation so
    /// both decide "who offers this" identically.
    /// </summary>
    internal static IReadOnlyList<string> ResolveGiverIds(GamePlayer player, QuestDirectorDefinition offer)
    {
        if (offer == null || !offer.NativeOffer) return Array.Empty<string>();
        List<string> ids = new();
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        if (offer.OfferNpcs.Count > 0)
        {
            for (int index = 0; index < offer.OfferNpcs.Count; index++)
            {
                QuestDirectorOfferNpc configured = offer.OfferNpcs[index];
                if (string.IsNullOrWhiteSpace(configured.ClassName) || QuestDirectorConditionEvaluator.MatchesClass(player, configured.ClassName))
                    if (!string.IsNullOrWhiteSpace(configured.NpcId) && seen.Add(configured.NpcId)) ids.Add(configured.NpcId);
            }
        }
        else if (!string.IsNullOrWhiteSpace(offer.StartNpcId) && seen.Add(offer.StartNpcId))
        {
            ids.Add(offer.StartNpcId);
        }
        return ids;
    }

    /// <summary>
    /// Resolves a quest giver or quest-target NPC reference to its live instance, or its NPC Director
    /// spawn when it is not currently spawned. Returns absolute world coordinates.
    /// </summary>
    internal static bool TryResolveNpcAnchor(string npcId, out string name, out GameNPC npc, out ushort regionId, out int x, out int y, out int z, out ushort heading)
    {
        name = null;
        npc = null;
        regionId = 0;
        x = y = z = 0;
        heading = 0;
        if (string.IsNullOrWhiteSpace(npcId)) return false;

        GameNPC live = WorldMgr.GetNPCByInternalID(npcId);
        if (live?.CurrentZone != null)
        {
            name = live.Name;
            npc = live;
            regionId = live.CurrentRegionID;
            x = live.X; y = live.Y; z = live.Z; heading = live.Heading;
            return true;
        }

        if (!NpcDirectorRegistry.TryGetById(npcId, out NpcDirectorDefinition director) || director.Spawn == null) return false;
        name = director.Name;
        regionId = director.Spawn.RegionId;
        x = director.Spawn.X; y = director.Spawn.Y; z = director.Spawn.Z; heading = director.Spawn.Heading;
        return true;
    }

    private static void AddOfferLocation(string giverId, List<OfferLocation> locations, HashSet<string> seen)
    {
        if (string.IsNullOrWhiteSpace(giverId) || !seen.Add(giverId)) return;
        if (!TryResolveNpcAnchor(giverId, out string name, out GameNPC npc, out ushort regionId, out int x, out int y, out int z, out _)) return;
        Zone zone = npc?.CurrentZone ?? WorldMgr.GetRegion(regionId)?.GetZone(x, y);
        if (zone == null) return;
        string location = QuestDirectorNavigationService.DescribeDestination(
            npc, regionId, x, y, z, includeZoneWithArea: false);
        locations.Add(new OfferLocation(name, location, zone.ID, x - zone.XOffset, y - zone.YOffset, z));
    }

    private static BTUIQuestMapPoint[] ResolveMapPoints(IReadOnlyList<QuestDirectorStep> steps, int stepIndex)
    {
        QuestDirectorStep step = steps[stepIndex];
        QuestDirectorStep previous = stepIndex > 0 ? steps[stepIndex - 1] : null;
        List<BTUIQuestMapPoint> points = new();
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        for (int objectiveIndex = 0; objectiveIndex < step.Objectives.Count; objectiveIndex++)
        {
            QuestDirectorObjective objective = step.Objectives[objectiveIndex];
            if (!string.IsNullOrWhiteSpace(objective.MapTarget))
            {
                AddMapTargetPoints(objective.MapTarget, objective.MapMatch, points, seen);
                continue;
            }

            if (objective.Type.Equals("kill", StringComparison.OrdinalIgnoreCase) && objective.Match.Equals("name", StringComparison.OrdinalIgnoreCase))
            {
                GameNPC[] named = NpcMgr.GetNPCsByName(objective.Target);
                for (int npcIndex = 0; npcIndex < named.Length; npcIndex++) AddPoint(named[npcIndex], points, seen);
                if (named.Length == 0 && QuestDirectorMapAnchorCache.TryGetByName(objective.Target, out BTUIQuestMapPoint[] cachedNamed))
                    for (int pointIndex = 0; pointIndex < cachedNamed.Length; pointIndex++) AddPoint(cachedNamed[pointIndex], points, seen);
                continue;
            }

            if (objective.Type is "interact-object" or "sit-object")
            {
                if (DirectorObjectRegistry.TryGetSpawned(objective.Target, out DirectorStaticObject target) && target.CurrentZone != null)
                    AddPoint(target.X, target.Y, target.Z, target.CurrentZone, target.InternalID, points, seen);
                else if (DirectorObjectRegistry.TryGetById(objective.Target, out DirectorObjectDefinition definition))
                {
                    // Not spawned yet (reload in progress): fall back to the definition's placement.
                    Zone zone = WorldMgr.GetRegion(definition.RegionId)?.GetZone(definition.X, definition.Y);
                    if (zone != null) AddPoint(definition.X, definition.Y, definition.Z, zone, objective.Target, points, seen);
                }
                continue;
            }

            if (objective.Type is "interact-npc" or "whisper-npc" or "deliver-item" or "kill")
            {
                GameNPC npc = WorldMgr.GetNPCByInternalID(objective.Target);
                if (npc != null)
                {
                    AddPoint(npc, points, seen);
                    continue;
                }
                if (NpcDirectorRegistry.TryGetById(objective.Target, out NpcDirectorDefinition director))
                {
                    if (director.Spawn != null)
                    {
                        Zone zone = WorldMgr.GetRegion(director.Spawn.RegionId)?.GetZone(director.Spawn.X, director.Spawn.Y);
                        if (zone != null) AddPoint(director.Spawn.X, director.Spawn.Y, director.Spawn.Z, zone, objective.Target, points, seen);
                    }
                    else
                    {
                        // Summoned for this step (a wave, an ambush, or a foe the previous step
                        // reveals on completion): mark where it is spawned.
                        AddStepSpawnPoints(step.OnStart, objective.Target, points, seen);
                        if (previous != null) AddStepSpawnPoints(previous.OnComplete, objective.Target, points, seen);
                    }
                    continue;
                }

                // NpcMgr intentionally removes dead NPCs from its live indexes. The static
                // anchor was prepared from WorldMgr.RegionData during Director load/reload.
                if (QuestDirectorMapAnchorCache.TryGetById(objective.Target, out BTUIQuestMapPoint cachedPoint))
                    AddPoint(cachedPoint, points, seen);
                continue;
            }

            if (objective.Type.Equals("enter-area", StringComparison.OrdinalIgnoreCase) &&
                TryResolveNpcAnchor(objective.AreaId, out _, out GameNPC areaNpc, out ushort areaRegionId,
                    out int areaX, out int areaY, out int areaZ, out _))
            {
                Zone zone = areaNpc?.CurrentZone ?? WorldMgr.GetRegion(areaRegionId)?.GetZone(areaX, areaY);
                if (zone != null) AddPoint(areaX, areaY, areaZ, zone, objective.AreaId, points, seen);
            }
        }
        return points.ToArray();
    }

    private static void AddStepSpawnPoints(IReadOnlyList<QuestDirectorAction> actions, string definitionId, List<BTUIQuestMapPoint> points, HashSet<string> seen)
    {
        if (actions == null) return;
        for (int index = 0; index < actions.Count; index++)
        {
            QuestDirectorAction action = actions[index];
            if (action.Spawn == null ||
                !action.Type.Equals("spawn-npc-director", StringComparison.OrdinalIgnoreCase) ||
                !action.Target.Equals(definitionId, StringComparison.OrdinalIgnoreCase))
                continue;
            Zone zone = WorldMgr.GetRegion(action.Spawn.RegionId)?.GetZone(action.Spawn.X, action.Spawn.Y);
            if (zone != null)
                AddPoint(action.Spawn.X, action.Spawn.Y, action.Spawn.Z, zone, $"{definitionId}@{action.Spawn.RegionId}:{action.Spawn.X}:{action.Spawn.Y}", points, seen);
        }
    }

    private static void AddMapTargetPoints(string target, string match, List<BTUIQuestMapPoint> points, HashSet<string> seen)
    {
        if (string.Equals(match, "id", StringComparison.OrdinalIgnoreCase) &&
            DirectorObjectRegistry.TryGetSpawned(target, out DirectorStaticObject staticObject) && staticObject.CurrentZone != null)
        {
            AddPoint(staticObject.X, staticObject.Y, staticObject.Z, staticObject.CurrentZone, staticObject.InternalID, points, seen);
            return;
        }

        if (string.Equals(match, "name", StringComparison.OrdinalIgnoreCase))
        {
            GameNPC[] named = NpcMgr.GetNPCsByName(target);
            for (int npcIndex = 0; npcIndex < named.Length; npcIndex++) AddPoint(named[npcIndex], points, seen);
            if (named.Length == 0 && QuestDirectorMapAnchorCache.TryGetByName(target, out BTUIQuestMapPoint[] cachedNamed))
                for (int pointIndex = 0; pointIndex < cachedNamed.Length; pointIndex++) AddPoint(cachedNamed[pointIndex], points, seen);
            return;
        }

        GameNPC npc = WorldMgr.GetNPCByInternalID(target);
        if (npc != null)
        {
            AddPoint(npc, points, seen);
            return;
        }

        if (NpcDirectorRegistry.TryGetById(target, out NpcDirectorDefinition director))
        {
            if (director.Spawn != null)
            {
                Zone zone = WorldMgr.GetRegion(director.Spawn.RegionId)?.GetZone(director.Spawn.X, director.Spawn.Y);
                if (zone != null) AddPoint(director.Spawn.X, director.Spawn.Y, director.Spawn.Z, zone, target, points, seen);
            }
            return;
        }

        if (QuestDirectorMapAnchorCache.TryGetById(target, out BTUIQuestMapPoint cachedPoint))
            AddPoint(cachedPoint, points, seen);
    }

    private static void AddPoint(GameNPC npc, List<BTUIQuestMapPoint> points, HashSet<string> seen)
    {
        if (npc?.CurrentZone == null) return;
        AddPoint(npc.X, npc.Y, npc.Z, npc.CurrentZone, npc.InternalID, points, seen);
    }

    private static void AddPoint(BTUIQuestMapPoint point, List<BTUIQuestMapPoint> points, HashSet<string> seen)
    {
        if (!seen.Add(point.ObjectId)) return;
        points.Add(point);
    }

    private static void AddPoint(int x, int y, int z, Zone zone, string objectId, List<BTUIQuestMapPoint> points, HashSet<string> seen)
    {
        if (!seen.Add(objectId)) return;
        points.Add(new BTUIQuestMapPoint(x - zone.XOffset, y - zone.YOffset, z, zone.ID, objectId));
    }

    private static string BuildOfferStory(QuestDirectorDefinition offer)
    {
        // The native offer window is an introduction, not a second quest journal.
        // Step descriptions remain available through the normal goals/map data.
        return string.IsNullOrWhiteSpace(offer.Story) ? offer.Summary : offer.Story.Trim();
    }

    private static void ShowOffer(GamePlayer player, GameNPC npc, IReadOnlyList<QuestDirectorDefinition> offers, int index)
    {
        if (index < 0 || index >= offers.Count) return;
        player.TempProperties.SetProperty(PendingOfferKey, new PendingOffer(npc, offers, index));
        player.Out.SendQuestOfferWindow(npc, player, BuildNativeOffer(player, offers[index]));
    }

    private static IReadOnlyList<QuestDirectorDefinition> Available(GamePlayer player, GameNPC npc)
    {
        IReadOnlyList<QuestDirectorDefinition> npcOffers = QuestDirectorRegistry.GetByGiver(npc.InternalID);
        IReadOnlyList<QuestDirectorDefinition> directorOffers = npc.Brain is NpcDirectorBrain director
            ? QuestDirectorRegistry.GetByGiver(director.DefinitionId) : Array.Empty<QuestDirectorDefinition>();
        if (npcOffers.Count == 0 && directorOffers.Count == 0) return Array.Empty<QuestDirectorDefinition>();
        List<QuestDirectorDefinition> result = new();
        HashSet<string> added = new(StringComparer.OrdinalIgnoreCase);
        AddAvailable(player, npc.InternalID, npcOffers, result, added);
        if (npc.Brain is NpcDirectorBrain directorBrain && !string.IsNullOrWhiteSpace(directorBrain.DefinitionId))
            AddAvailable(player, directorBrain.DefinitionId, directorOffers, result, added);
        result.Sort((left, right) => string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    private static void AddAvailable(GamePlayer player, string giverId, IReadOnlyList<QuestDirectorDefinition> definitions, List<QuestDirectorDefinition> result, HashSet<string> added)
    {
        for (int i = 0; i < definitions.Count; i++)
            if (CanOfferFrom(definitions[i], giverId, player) && added.Add(definitions[i].Id) && QuestDirectorRegistry.CanStart(definitions[i].Id, player)) result.Add(definitions[i]);
    }

    /// <summary>
    /// When the giver has nothing to offer, answers with the quest's authored giver reply instead of its
    /// usual greeting: "come back at level N" below the quest's level, or a recap once it is finished.
    /// </summary>
    public static bool TryGiverReply(GamePlayer player, GameNPC npc)
    {
        if (player == null || npc == null) return false;
        List<(string GiverId, QuestDirectorDefinition Definition)> candidates = new();
        foreach (QuestDirectorDefinition definition in QuestDirectorRegistry.GetByGiver(npc.InternalID))
            candidates.Add((npc.InternalID, definition));
        if (npc.Brain is NpcDirectorBrain director && !string.IsNullOrWhiteSpace(director.DefinitionId))
            foreach (QuestDirectorDefinition definition in QuestDirectorRegistry.GetByGiver(director.DefinitionId))
                candidates.Add((director.DefinitionId, definition));

        foreach ((string giverId, QuestDirectorDefinition definition) in candidates)
        {
            if (definition.Visibility != DirectorVisibility.Live || !CanOfferFrom(definition, giverId, player)) continue;
            if (!QuestDirectorConditionEvaluator.MatchesAll(player, definition.Eligibility, definition.InitialState)) continue;
            if (QuestDirectorNpcBehaviorService.TryGetRuntime(player, definition.Id, out _)) continue;

            string reply = null;
            if (!string.IsNullOrWhiteSpace(definition.CompletedReply) && QuestDirectorPersistenceService.HasCompleted(player, definition.Id))
                reply = definition.CompletedReply;
            else if (!string.IsNullOrWhiteSpace(definition.TooLowReply) && player.Level < definition.MinLevel)
                reply = definition.TooLowReply.Replace("{level}", definition.MinLevel.ToString());
            if (reply == null) continue;

            npc.SayTo(player, reply);
            return true;
        }
        return false;
    }

    private static bool CanOfferFrom(QuestDirectorDefinition definition, string giverId, GamePlayer player)
    {
        if (!definition.NativeOffer) return false;
        QuestDirectorOfferNpc configured = definition.OfferNpcs.FirstOrDefault(offer => string.Equals(offer.NpcId, giverId, StringComparison.OrdinalIgnoreCase));
        if (configured != null)
            return string.IsNullOrWhiteSpace(configured.ClassName) || QuestDirectorConditionEvaluator.MatchesClass(player, configured.ClassName);
        return string.Equals(definition.StartNpcId, giverId, StringComparison.OrdinalIgnoreCase);
    }
}
