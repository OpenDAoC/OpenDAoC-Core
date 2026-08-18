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
        } 
        return added;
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

        if (player.Level >= 2)
        {
            bool alreadyExplored = player.ExploreList.Contains(this.InternalID);
            if (!alreadyExplored)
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
                player.Out.SendMessage($"You have discovered {this.Name}", PacketHandler.eChatType.CT_ScreenCenter, PacketHandler.eChatLoc.CL_SystemWindow);
            }

            LootChest.TrySpawnForDiscoveredArea(this, player, alreadyExplored);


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
            //    player.GainExperience(eXPSource.Exploration, xp);
                player.GainExperience(new(this, xp, 0, 0, 0, 0, 0, false, false, eXPSource.Exploration), false);
                Stopwatch e = Stopwatch.StartNew();
                int zonePointCount = 0;
                int explored = 0;
                foreach (ExplorationAreaControllerNPC area in Areas)
                {
                    if (area?.CurrentZone == null || area.CurrentZone.ID != this.CurrentZone.ID)
                    {
                        continue;
                    }

                    zonePointCount++;
                    if (player.ExploreList.Contains(area.InternalID))
                    {
                        explored++;
                    }
                }

                var namedProgress = ExplorationProgressService.GetNamedProgress(player, this.CurrentZone.ID);
                player.ExploreZones[this.CurrentZone.ID].current = explored + namedProgress.current;
                player.ExploreZones[this.CurrentZone.ID].max = zonePointCount + namedProgress.max;
                player.Out.SendMessage($"You gain {xp:N0} experience points for exploring {this.Name}.\nYou have explored {explored + namedProgress.current}/{zonePointCount + namedProgress.max} things in this zone.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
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
