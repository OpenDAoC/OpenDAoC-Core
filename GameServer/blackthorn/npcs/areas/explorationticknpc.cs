using System;
using System.Collections;
using Blackthorn.GS;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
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
    private ushort? _indexedZoneId;
    private string _indexedInternalId;

    private sealed class AreaIndexEntry
    {
        public ushort ZoneId { get; init; }
        public ExplorationAreaControllerNPC Area { get; init; }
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
            if (!Areas.Contains(this))
            {
                Areas.Add(this);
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
            if (_indexedZoneId.HasValue)
            {
                return;
            }

            ushort zoneId = CurrentZone.ID;
            AreaCountByZoneId.TryGetValue(zoneId, out int count);
            AreaCountByZoneId[zoneId] = count + 1;

            if (!string.IsNullOrEmpty(InternalID))
            {
                AreaIndexByInternalId[InternalID] = new AreaIndexEntry { ZoneId = zoneId, Area = this };
                _indexedInternalId = InternalID;
            }

            _indexedZoneId = zoneId;
        }
    }

    private void RemoveFromAreaIndex()
    {
        lock (AreasLock)
        {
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

            if (!string.IsNullOrEmpty(_indexedInternalId)
                && AreaIndexByInternalId.TryGetValue(_indexedInternalId, out AreaIndexEntry entry)
                && ReferenceEquals(entry.Area, this))
            {
                AreaIndexByInternalId.Remove(_indexedInternalId);
            }

            _indexedZoneId = null;
            _indexedInternalId = null;
        }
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

        if (!player.ExploreList.Contains(this.InternalID) && player.Level >= 2)
        {
            DBPlayerExplored dbEntity = new DBPlayerExplored()
            {
                PlayerID = player.DBCharacter.ObjectId,
                EntityID = this.InternalID,
                Type = "area",
                Dirty = true
            };
            GameServer.Database.AddObject(dbEntity);
            player.ExploreList.Add(this.InternalID);
            player.OnExplorationChanged();
            player.Out.SendMessage($"You have discovered {this.Name}", PacketHandler.eChatType.CT_ScreenCenter, PacketHandler.eChatLoc.CL_SystemWindow);
            LootChest.TrySpawnForDiscoveredArea(this, player);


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

            long currentLevelExp = player.ExperienceForNextLevel - player.ExperienceForCurrentLevel;
            long xp = GameServer.ServerRules.GetExperienceForLiving(player.Level) * mult;
            long maxEnhanceExpThisLevel = currentLevelExp / 2;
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
                Stopwatch e = Stopwatch.StartNew();
                if (player.GainXP)
                {
                    player.GainExperience(new(this, xp, 0, 0, 0, 0, 0, false, false, eXPSource.Exploration), false);
                }

                Dictionary<ushort, ExploreZoneProgress> areaProgressByZone = BuildAreaProgressByZone(player.ExploreList);
                areaProgressByZone.TryGetValue(this.CurrentZone.ID, out ExploreZoneProgress areaProgress);
                areaProgress ??= new ExploreZoneProgress();
                var namedProgress = ExplorationProgressService.GetNamedProgress(player, this.CurrentZone.ID);
                player.ExploreZones[this.CurrentZone.ID].current = areaProgress.current + namedProgress.current;
                player.ExploreZones[this.CurrentZone.ID].max = areaProgress.max + namedProgress.max;
                if (player.GainXP)
                {
                    player.Out.SendMessage($"You gain {xp:N0} experience points for exploring {this.Name}.\nYou have explored {areaProgress.current + namedProgress.current}/{areaProgress.max + namedProgress.max} things in this zone.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    player.Out.SendMessage($"You have explored {areaProgress.current + namedProgress.current}/{areaProgress.max + namedProgress.max} things in this zone.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
                e.Stop();
                //log.Info($"explore mechanic took {e.ElapsedMilliseconds}ms");
            }
            player.WebSocket.SendPlayerInfo();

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
