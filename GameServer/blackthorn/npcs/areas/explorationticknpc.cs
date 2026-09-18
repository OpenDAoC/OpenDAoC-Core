using System;
using System.Collections;
using Blackthorn.GS;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.Keeps;
using DOL.Language;
using Microsoft.AspNetCore.Mvc;
using System.Collections.Generic;
using System.Diagnostics;

namespace DOL.GS;

public class ExploratonAreaControllerNPC : ExplorationAreaControllerNPC
{

}
public class ExplorationAreaControllerNPC : NPCArea
{
    public static List<ExplorationAreaControllerNPC> Areas = new List<ExplorationAreaControllerNPC>();
    private static readonly object AreasLock = new();
    private static readonly Dictionary<ushort, int> AreaCountByZoneId = new();
    private static readonly Dictionary<string, AreaIndexEntry> AreaIndexByInternalId = new(StringComparer.Ordinal);
    private static readonly Dictionary<ushort, HashSet<string>> AreaInternalIdsByZoneId = new();
    private static Dictionary<ushort, ExplorationAreaControllerNPC[]> AreaSnapshotsByRegionId = new();
    private ushort? _indexedZoneId;
    private string _indexedInternalId;
    private ushort? _indexedRegionId;
    private bool _isIndexed;

    private sealed class AreaIndexEntry
    {
        public ushort ZoneId { get; init; }
        public ExplorationAreaControllerNPC Area { get; init; }
    }

    /// <summary>
    /// Subclasses that only borrow the area plumbing (town influence markers, for example) return false so they
    /// stay out of the zone totals and never award a discovery. They are still tracked for area descriptions.
    /// </summary>
    protected virtual bool CountsAsExplorationPoint => true;

    protected override bool ShouldDisplayAreaMessage(BTPlayer player)
    {
        if (player?.CurrentAreas == null || string.IsNullOrEmpty(DisplayMessage))
        {
            return true;
        }

        for (int i = 0; i < player.CurrentAreas.Count; i++)
        {
            // KeepArea already announces the area entry. Do not send a second message for
            // an exploration NPC placed inside the keep.
            if (player.CurrentAreas[i] is KeepArea)
            {
                return false;
            }

            if (player.CurrentAreas[i] is not AbstractArea area || ReferenceEquals(area, this))
            {
                continue;
            }

            if (string.Equals(area.Description, DisplayMessage, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    public static Dictionary<ushort, ExploreZoneProgress> BuildAreaProgressByZone(HashSet<string> exploredKeys)
    {
        Dictionary<ushort, ExploreZoneProgress> progressByZone = new();

        lock (AreasLock)
        {
            foreach (KeyValuePair<ushort, int> entry in AreaCountByZoneId)
            {
                progressByZone[entry.Key] = new ExploreZoneProgress { max = entry.Value };
            }

            if (exploredKeys == null)
            {
                return progressByZone;
            }

            foreach (string exploredKey in exploredKeys)
            {
                if (string.IsNullOrEmpty(exploredKey)
                    || !AreaIndexByInternalId.TryGetValue(exploredKey, out AreaIndexEntry areaEntry))
                {
                    continue;
                }

                if (progressByZone.TryGetValue(areaEntry.ZoneId, out ExploreZoneProgress progress))
                {
                    progress.current++;
                }
            }
        }

        return progressByZone;
    }

    public static ExploreZoneProgress BuildAreaProgressForZone(ushort zoneId, IReadOnlySet<string> exploredKeys)
    {
        ExploreZoneProgress progress = new();

        lock (AreasLock)
        {
            if (AreaCountByZoneId.TryGetValue(zoneId, out int areaCount))
            {
                progress.max = areaCount;
            }

            if (exploredKeys == null || !AreaInternalIdsByZoneId.TryGetValue(zoneId, out HashSet<string> areaInternalIds))
            {
                return progress;
            }

            foreach (string areaInternalId in areaInternalIds)
            {
                if (exploredKeys.Contains(areaInternalId))
                {
                    progress.current++;
                }
            }
        }

        return progress;
    }

    /// <summary>
    /// Share of a level's experience that may come from exploring before discoveries stop paying out.
    /// </summary>
    public const int ExplorationExpPercentOfLevel = 50;

    public static long GetExplorationExpCapForLevel(BTPlayer player)
    {
        if (player == null)
        {
            return 0;
        }

        long currentLevelExp = player.ExperienceForNextLevel - player.ExperienceForCurrentLevel;
        return currentLevelExp > 0 ? currentLevelExp * ExplorationExpPercentOfLevel / 100 : 0;
    }

    public static int GetAreaCountForZone(ushort zoneId)
    {
        lock (AreasLock)
        {
            AreaCountByZoneId.TryGetValue(zoneId, out int count);
            return count;
        }
    }

    /// <summary>
    /// The areas that make up the zone's exploration total. Subclasses that do not count are left out.
    /// </summary>
    public static List<ExplorationAreaControllerNPC> GetAreasForZone(ushort zoneId)
    {
        List<ExplorationAreaControllerNPC> zoneAreas = new();

        lock (AreasLock)
        {
            for (int i = 0; i < Areas.Count; i++)
            {
                ExplorationAreaControllerNPC area = Areas[i];
                if (area != null && area._indexedZoneId == zoneId)
                {
                    zoneAreas.Add(area);
                }
            }
        }

        return zoneAreas;
    }

    public static string GetAreaDescriptionAtSpot(Region region, int x, int y, int z)
    {
        if (region == null)
        {
            return string.Empty;
        }

        if (!AreaSnapshotsByRegionId.TryGetValue(region.ID, out ExplorationAreaControllerNPC[] regionAreas))
        {
            return string.Empty;
        }

        for (int i = 0; i < regionAreas.Length; i++)
        {
            ExplorationAreaControllerNPC area = regionAreas[i];
            if (area == null
                || string.IsNullOrEmpty(area.DisplayMessage)
                || area.Brain is not NPCAreaBrain brain
                || !IsPointWithinRadius(area, x, y, z, brain.AggroRange))
            {
                continue;
            }

            return area.DisplayMessage;
        }

        return string.Empty;
    }

    private static bool IsPointWithinRadius(ExplorationAreaControllerNPC area, int x, int y, int z, int radius)
    {
        if (radius < 0)
        {
            return false;
        }

        if (radius > ushort.MaxValue)
        {
            long dx = area.X - x;
            long dy = area.Y - y;
            long dz = area.Z - z;
            long distanceSquared = dx * dx + dy * dy + dz * dz;
            long radiusSquared = (long)radius * radius;
            return distanceSquared <= radiusSquared;
        }

        uint radiusSquaredShort = (uint)radius * (uint)radius;

        int dxInt = area.X - x;
        long distance = (long)dxInt * dxInt;
        if (distance > radiusSquaredShort)
        {
            return false;
        }

        int dyInt = area.Y - y;
        distance += (long)dyInt * dyInt;
        if (distance > radiusSquaredShort)
        {
            return false;
        }

        int dzInt = area.Z - z;
        distance += (long)dzInt * dzInt;
        return distance <= radiusSquaredShort;
    }

    public override bool AddToWorld()
    {
        bool added = base.AddToWorld();
        if (added)
        {
            Flags = GameNPC.eFlags.INVISIBLETOPLAYERS | GameNPC.eFlags.PEACE;  //overwrite all flags and set them to this
            if (Brain is NPCAreaBrain aggroBrain)
            {
                if (aggroBrain.AggroRange < 100)
                {
                    aggroBrain.AggroRange = 100;
                }
            }
            AddToAreaIndex();
        } 
        return added;
    }

    public override bool RemoveFromWorld()
    {
        bool removed = base.RemoveFromWorld();
        if (removed)
        {
            RemoveFromAreaIndex();
        }

        return removed;
    }

    private void AddToAreaIndex()
    {
        if (CurrentZone == null)
        {
            return;
        }

        lock (AreasLock)
        {
            if (_isIndexed || CurrentZone == null)
            {
                return;
            }

            Areas.Add(this);

            ushort zoneId = CurrentZone.ID;
            ushort regionId = CurrentRegionID;
            AddAreaToRegionSnapshot(regionId, this);
            _indexedRegionId = regionId;
            _isIndexed = true;

            if (!CountsAsExplorationPoint)
            {
                return;
            }

            AreaCountByZoneId.TryGetValue(zoneId, out int count);
            AreaCountByZoneId[zoneId] = count + 1;

            if (!string.IsNullOrEmpty(InternalID))
            {
                AreaIndexByInternalId[InternalID] = new AreaIndexEntry { ZoneId = zoneId, Area = this };

                if (!AreaInternalIdsByZoneId.TryGetValue(zoneId, out HashSet<string> areaInternalIds))
                {
                    areaInternalIds = new HashSet<string>(StringComparer.Ordinal);
                    AreaInternalIdsByZoneId[zoneId] = areaInternalIds;
                }

                areaInternalIds.Add(InternalID);
                _indexedInternalId = InternalID;
            }

            _indexedZoneId = zoneId;
        }
    }

    private void RemoveFromAreaIndex()
    {
        lock (AreasLock)
        {
            if (!_isIndexed)
            {
                return;
            }

            Areas.Remove(this);

            if (_indexedZoneId.HasValue && AreaCountByZoneId.TryGetValue(_indexedZoneId.Value, out int count))
            {
                if (count <= 1)
                {
                    AreaCountByZoneId.Remove(_indexedZoneId.Value);
                }
                else
                {
                    AreaCountByZoneId[_indexedZoneId.Value] = count - 1;
                }
            }

            if (_indexedRegionId.HasValue)
            {
                RemoveAreaFromRegionSnapshot(_indexedRegionId.Value, this);
            }

            if (!string.IsNullOrEmpty(_indexedInternalId)
                && AreaIndexByInternalId.TryGetValue(_indexedInternalId, out AreaIndexEntry entry)
                && ReferenceEquals(entry.Area, this))
            {
                AreaIndexByInternalId.Remove(_indexedInternalId);

                if (_indexedZoneId.HasValue
                    && AreaInternalIdsByZoneId.TryGetValue(_indexedZoneId.Value, out HashSet<string> areaInternalIds)
                    && areaInternalIds.Remove(_indexedInternalId)
                    && areaInternalIds.Count == 0)
                {
                    AreaInternalIdsByZoneId.Remove(_indexedZoneId.Value);
                }
            }

            _indexedZoneId = null;
            _indexedInternalId = null;
            _indexedRegionId = null;
            _isIndexed = false;
        }
    }

    private static void AddAreaToRegionSnapshot(ushort regionId, ExplorationAreaControllerNPC area)
    {
        AreaSnapshotsByRegionId.TryGetValue(regionId, out ExplorationAreaControllerNPC[] current);

        ExplorationAreaControllerNPC[] next;
        if (current == null || current.Length == 0)
        {
            next = [area];
        }
        else
        {
            next = new ExplorationAreaControllerNPC[current.Length + 1];
            Array.Copy(current, next, current.Length);
            next[current.Length] = area;
        }

        Dictionary<ushort, ExplorationAreaControllerNPC[]> snapshots = new(AreaSnapshotsByRegionId)
        {
            [regionId] = next
        };
        AreaSnapshotsByRegionId = snapshots;
    }

    private static void RemoveAreaFromRegionSnapshot(ushort regionId, ExplorationAreaControllerNPC area)
    {
        if (!AreaSnapshotsByRegionId.TryGetValue(regionId, out ExplorationAreaControllerNPC[] current)
            || current == null
            || current.Length == 0)
        {
            return;
        }

        int index = Array.IndexOf(current, area);
        if (index < 0)
        {
            return;
        }

        Dictionary<ushort, ExplorationAreaControllerNPC[]> snapshots = new(AreaSnapshotsByRegionId);
        if (current.Length == 1)
        {
            snapshots.Remove(regionId);
            AreaSnapshotsByRegionId = snapshots;
            return;
        }

        ExplorationAreaControllerNPC[] next = new ExplorationAreaControllerNPC[current.Length - 1];
        if (index > 0)
        {
            Array.Copy(current, 0, next, 0, index);
        }

        if (index < current.Length - 1)
        {
            Array.Copy(current, index + 1, next, index, current.Length - index - 1);
        }

        snapshots[regionId] = next;
        AreaSnapshotsByRegionId = snapshots;
    }

    public override void LoadFromDatabase(DataObject obj)
    {
        DbMob dbMob = (DbMob)obj;
        if (dbMob.Brain != "Blackthorn.GS.NPCAreaBrain")
        {
            dbMob.Brain = "Blackthorn.GS.NPCAreaBrain";
        }
        base.LoadFromDatabase(obj);
    } 

    public override void OnEnterArea(BTPlayer player)
    {
        if (player.IsRiding || player.IsOnHorse) return;
        base.OnEnterArea(player);

        if (!CountsAsExplorationPoint) return;

        if (player.Level >= 2)
        {
            bool alreadyExplored = player.ExploreList.Contains(this.InternalID);
            bool newlyDiscovered = false;
            if (!alreadyExplored)
            {
                if (player.TryQueueExplorationForSave(this.InternalID, "area"))
                {
                    newlyDiscovered = true;
                    player.OnExplorationChanged();
                    player.Out.SendMessage($"You have discovered {this.Name}", PacketHandler.eChatType.CT_ScreenCenter, PacketHandler.eChatLoc.CL_SystemWindow);
                }
            }

            LootChest.TrySpawnForDiscoveredArea(this, player, alreadyExplored);

            if (!newlyDiscovered) return;

            int mult = 1; ;
            if (player.Level <= 5)
            {
                mult = 2;
            }
            else if (player.Level <= 10)
            {
                mult = 3;
            }
            else if (player.Level <= 20)
            {
                mult = 5;
            }
            else if (player.Level <= 50)
            {
                mult = 5;
            }

            ExploreZoneProgress areaProgress = BuildAreaProgressForZone(this.CurrentZone.ID, player.ExploreList);
            ExplorationProgressService.RefreshZoneExploreProgress(player, this.CurrentZone);

            long xp = GameServer.ServerRules.GetExperienceForLiving(player.Level) * mult;
            long maxEnhanceExpThisLevel = GetExplorationExpCapForLevel(player);
            if (player.Settings.ExplorationExpThisLevel + xp > maxEnhanceExpThisLevel)
            {
                xp = maxEnhanceExpThisLevel - player.Settings.ExplorationExpThisLevel;
                player.Out.SendMessage($"You have reached the maximum amount of experience you can gain from exploring for this level!", eChatType.CT_Important, eChatLoc.CL_ChatWindow);
            }
            /*
            player.Out.SendMessage($"Exploration xp this lvl: {player.Settings.ExplorationExpThisLevel.ToString("N0")}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
            player.Out.SendMessage($"maxEnhanceExpThisLevel: {maxEnhanceExpThisLevel.ToString("N0")}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
            player.Out.SendMessage($"currentLevelExp: {currentLevelExp.ToString("N0")}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);
            player.Out.SendMessage($"GAINED: {(player.Experience - player.ExperienceForCurrentLevel).ToString("N0")}", eChatType.CT_Advise, eChatLoc.CL_ChatWindow);*/
            if (xp > 0)
            {
                if (player.GainXP)
                {
                    player.GainExperience(new(this, xp, 0, 0, 0, 0, 0, false, false, eXPSource.Exploration), false);
                    player.Out.SendMessage($"You gain {xp:N0} experience points for exploring {this.Name}.\nYou have explored {areaProgress.current}/{areaProgress.max} areas in this zone.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    player.Out.SendMessage($"You have explored {areaProgress.current}/{areaProgress.max} areas in this zone.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
            }
            player.WebSocket.SendPlayerInfo();
            player.WebSocket.SendRefetchExplorationPolygons(this.CurrentZone.ID);

        }
    }

    public override bool CanEnterArea(BTPlayer player)
    {
        if (player == null || player.IsRiding || player.IsOnHorse)
        {
            return false;
        }

        return base.CanEnterArea(player);
    }

    public override IList GetExamineMessages(GamePlayer player)
    {
        var defau = base.GetExamineMessages(player);
        StandardMobBrain brain = this.Brain as StandardMobBrain;
        
        defau.Add($"This Exploration area has a range of {brain.AggroRange}");
        return defau;
    }  
}
