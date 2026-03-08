using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
using System;

namespace Blackthorn.GS
{
    public class RoamingQuestNPC : GameNPC
    {
        public RoamingQuestNPC() : base()
        {
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            // Quests are offered via the standard quest system
            return true;
        }

        public void OnQuestAccepted(GamePlayer player, DOL.GS.Quests.DQRewardQ quest)
        {
            // Set expiration to 1 hour
            if (quest.DBDataQuest != null)
            {
                quest.DBDataQuest.EndTime = DateTime.UtcNow.AddHours(1);
                GameServer.Database.SaveObject(quest.DBDataQuest);
                
                // Also update the in-memory quest object if it's currently active for the player
                quest.DBDataQuest.EndTime = DateTime.UtcNow.AddHours(1);
            }

            // NPC disappears
            this.Delete();

            // Notify manager to spawn a replacement
            RoamingQuestManager.Instance.OnNPCRemoved(this.CurrentZone.ID);
        }
    }

    public class RoamingQuestBrain : StandardMobBrain
    {
        public RoamingQuestBrain() : base()
        {
            AggroLevel = 0; // Friendly roaming NPC
            AggroRange = 0;
        }

        public override void Think()
        {
            base.Think();
            
            // Random walk logic is already handled by StandardMobState_ROAMING
            // if CanRoam is true.
        }
    }
}
