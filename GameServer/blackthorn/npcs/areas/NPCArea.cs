using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.Language;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class NPCArea : GameNPC
    {
        public override bool AddToWorld()
        {
            NPCAreaBrain sbrain = new NPCAreaBrain();
            SetOwnBrain(sbrain);
            return base.AddToWorld();
        }

        public virtual string DisplayMessage
        {
            get
            {
                return !string.IsNullOrEmpty(PackageID) ? PackageID : Name ;
            }
        }
        public virtual bool CanEnterArea(BTPlayer player)
        {
            return true;
        }
        public virtual void OnEnterArea(BTPlayer player)
        {
            if (!string.IsNullOrEmpty(DisplayMessage))
            {
                player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractArea.Entered", DisplayMessage),
                    eChatType.CT_System, eChatLoc.CL_SystemWindow);

                //Changed by Apo 9. August 2010: Areas never send an screen description, but we will support it with an server property
                if (DOL.GS.ServerProperties.Properties.DISPLAY_AREA_ENTER_SCREEN_DESC)
                    player.Out.SendMessage(DisplayMessage, eChatType.CT_ScreenCenterSmaller, eChatLoc.CL_SystemWindow);
            }
        }
        public virtual void OnLeaveArea(BTPlayer player)
        {
            if (!string.IsNullOrEmpty(DisplayMessage))
                player.Out.SendMessage(LanguageMgr.GetTranslation(player.Client.Account.Language, "AbstractArea.Left", DisplayMessage),
                eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }
    }

    public class NPCAreaBrain :StandardMobBrain
    {
        public override int ThinkInterval => 500;

        public override int AggroRange { get => base.AggroRange > 100 ? base.AggroRange : 100; set => base.AggroRange = value; }

        List<BTPlayer> entitiesInArea = new List<BTPlayer>();
        public override void Think()
        {
            NPCArea npcAreaBody = this.Body as NPCArea;
            List<BTPlayer> newEntitiesInArea = this.Body.GetPlayersInRadius((ushort)this.AggroRange).Where(p => npcAreaBody.CanEnterArea(p as BTPlayer)).Select(p => p as BTPlayer).ToList();
            
            foreach (BTPlayer player in newEntitiesInArea)
            {
                if (entitiesInArea.Contains(player)) continue;
                npcAreaBody.OnEnterArea(player);
                entitiesInArea.Add(player);
            }

            //handle players leaving the area
            foreach (BTPlayer player in entitiesInArea.ToList())
            {
                if (npcAreaBody.IsWithinRadius(player, AggroRange)) continue;
                npcAreaBody.OnLeaveArea(player);
                entitiesInArea.Remove(player);
            } 
        }
    }
}