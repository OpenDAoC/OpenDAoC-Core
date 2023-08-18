using DOL.Database;
using DOL.GS;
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
            Console.WriteLine($"Exploraton area has {npcs.Count} near");
            controller = npcs.Where(a => a is ExploratonAreaControllerNPC).FirstOrDefault();*/
        }
        public override void OnPlayerEnter(GamePlayer player)
        {
            TryLinkToController();
            if (controller == null)
            {
                player.Out.SendMessage($"This area has not been setup properly, please contact a GM", PacketHandler.eChatType.CT_Advise, PacketHandler.eChatLoc.CL_ChatWindow);
                base.OnPlayerEnter(player);
                return;
            }

            DBPlayerExplored dbEntity = GameServer.Database.SelectObject<DBPlayerExplored>(DB.Column("PlayerID").IsEqualTo(player.DBCharacter.ObjectId).And(DB.Column("EntityID").IsEqualTo(controller.InternalID)));
            if (dbEntity != null)
            {
               // player.Say("I already discovered this area (nerd)");

            } else 
            {
                dbEntity = new DBPlayerExplored()
                {
                    PlayerID = player.DBCharacter.ObjectId,
                    EntityID = controller.InternalID,
                    Dirty = true
                };
                GameServer.Database.AddObject(dbEntity);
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

                long xp = GameServer.ServerRules.GetExperienceForLiving(player.Level) * mult;
                player.GainExperience(eXPSource.Quest, xp);
            }
            base.OnPlayerEnter(player);
        }
    }
}
