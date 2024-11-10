using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using static DOL.GS.Area;

namespace DOL.GS
{
    public class ExplorationArea : Circle
    {
        public GameNPC controller = null;

        public ExplorationArea(string desc, int x, int y, int z, int radius) : base()
        {
            m_Description = desc;
            m_X = x;
            m_Y = y;
            m_Z = z;
            m_Radius = radius;

            m_RadiusRadius = radius * radius;
        }

        public void TryLinkToController()
        {
            /*
            var npcs = WorldMgr.GetNPCsCloseToSpot(this.m_dbArea.Region, this.m_dbArea.X, this.m_dbArea.Y, this.m_dbArea.Z, 1000);

            controller = npcs.Where(a => a is ExploratonAreaControllerNPC).FirstOrDefault();*/
        }
        public override void OnPlayerEnter(GamePlayer p)
        {
            BTPlayer player = p as BTPlayer;
            TryLinkToController();
            if (controller == null)
            {
                player.Out.SendMessage($"This area has not been setup properly, please contact a GM", PacketHandler.eChatType.CT_Advise, PacketHandler.eChatLoc.CL_ChatWindow);
                base.OnPlayerEnter(player);
                return;
            }
            if (p.IsRiding || p.IsOnHorse) return; 
            /*

            DBPlayerExplored dbEntity =  GameServer.Database.SelectObject<DBPlayerExplored>(DB.Column("PlayerID").IsEqualTo(player.DBCharacter.ObjectId).And(DB.Column("EntityID").IsEqualTo(controller.InternalID)));
            if (dbEntity != null)
            {
               // player.Say("I already discovered this area (nerd)");

            } else */

            if (!player.ExploreList.Contains(controller.InternalID))
            {
                DBPlayerExplored dbEntity = new DBPlayerExplored()
                {
                    PlayerID = player.DBCharacter.ObjectId,
                    EntityID = controller.InternalID,
                    Type = "area",
                    Dirty = true
                };
                GameServer.Database.AddObject(dbEntity);
                player.ExploreList.Add(controller.InternalID);
                player.Out.SendMessage($"You have discovered {this.Description}", PacketHandler.eChatType.CT_ScreenCenter, PacketHandler.eChatLoc.CL_SystemWindow);


                int mult = 1;;
                if (player.Level <= 5) {
                    mult = 2;
                } else if (player.Level <= 10) {
                    mult = 3;
                } else if (player.Level <= 20) {
                    mult = 5;
                } else if (player.Level <= 50) {
                    mult = 10;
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
                    player.GainExperience(eXPSource.Exploration, xp);
                }

            }
            base.OnPlayerEnter(player);
        }
    }
}
