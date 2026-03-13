using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.Quests;
using System;
using System.Reflection;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class RoamingQuestNPC : GameNPC
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod()?.DeclaringType);
        private bool _questGenerationRequested;

        public RoamingQuestNPC() : base()
        {
        }

        public override bool AddToWorld()
        {
            bool added = base.AddToWorld();
            log.Info($"Roaming add to world");
            log.Info($"Roaming add to world");
            log.Info($"Roaming add to world");
            /*
            if (added && !_questGenerationRequested)
            {
                _questGenerationRequested = true;
                _ = GenerateQuestOnAddToWorld();
                log.Info($"Roaming add to world generatiung quest...");
            }
            */
            return added;
        }

        private async Task GenerateQuestOnAddToWorld()
        {
            try
            {
                bool generated = await InFieldQuestGen.Instance.GenerateQuestForNPC(this);
                if (!generated)
                {
                    log.Warn($"Roaming quest NPC {Name} was added to world but no valid quest could be generated.");
                    _questGenerationRequested = false;
                }
            }
            catch (Exception ex)
            {
                _questGenerationRequested = false;
                log.Error($"Failed generating quest for roaming NPC {Name}: {ex.Message}", ex);
            }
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
