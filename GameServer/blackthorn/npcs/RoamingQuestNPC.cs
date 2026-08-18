using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class InvisibleQuestStarterNPC : NPCArea
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod()?.DeclaringType);
        private bool _questGenerationRequested;

        public InvisibleQuestStarterNPC() : base()
        {
        }

        public override string DisplayMessage => string.Empty;

        public override bool AddToWorld()
        {
            if (Brain is not InvisibleQuestStarterBrain)
            {
                SetOwnBrain(new InvisibleQuestStarterBrain());
            }

            // Invisible automatic quest area starter.
            Flags |= GameNPC.eFlags.PEACE | GameNPC.eFlags.CANTTARGET | GameNPC.eFlags.DONTSHOWNAME | GameNPC.eFlags.INVISIBLETOPLAYERS;
            bool added = base.AddToWorld();
            log.Info("InvisibleQuestStarterNPC added to world");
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
                RewardQuestTemplate generated = await InFieldQuestGen.Instance.GenerateQuestForNPC(this);
                if (generated == null)
                {
                    log.Warn($"Invisible quest starter NPC {Name} was added to world but no valid quest could be generated.");
                    _questGenerationRequested = false;
                }
            }
            catch (Exception ex)
            {
                _questGenerationRequested = false;
                log.Error($"Failed generating quest for invisible quest starter NPC {Name}: {ex.Message}", ex);
            }
        }

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            // Quests are offered via the standard quest system
            return true;
        }

        public override void OnEnterArea(BTPlayer player)
        {
            base.OnEnterArea(player);

            if (player == null)
            {
                return;
            }

            List<RewardQuestTemplate> npcAreaQuests = RewardQuestTemplates
                .Where(GetQuests.IsAreaQuest)
                .ToList();

            if (npcAreaQuests.Count == 0)
            {
                return;
            }

            int grantedCount = 0;
            int reactivatedCount = 0;

            foreach (RewardQuestTemplate questTemplate in npcAreaQuests)
            {
                if (questTemplate == null)
                {
                    continue;
                }

                PlayerRewardQuestProgress existingQuest = player.QuestList.Keys
                    .OfType<PlayerRewardQuestProgress>()
                    .FirstOrDefault(q => PlayerRewardQuestProgress.IsSameQuestIdentity(q, questTemplate));

                if (existingQuest is AreaQuest existingAreaQuest)
                {
                    existingAreaQuest.SetAreaActive(true);
                    reactivatedCount++;
                    continue;
                }

                if (!questTemplate.CheckQuestQualification(this, player))
                {
                    continue;
                }

                player.GiveQuest(questTemplate, isSilent: true);

                PlayerRewardQuestProgress grantedQuest = player.QuestList.Keys
                    .OfType<PlayerRewardQuestProgress>()
                    .FirstOrDefault(q => PlayerRewardQuestProgress.IsSameQuestIdentity(q, questTemplate));

                if (grantedQuest is AreaQuest grantedAreaQuest)
                {
                    grantedAreaQuest.SetAreaActive(true);
                    grantedCount++;
                }
            }

            if (grantedCount > 0)
            {
                player.Out.SendMessage($"You feel a quest call nearby. {grantedCount} area quest(s) started.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                player.Out.SendMessage("These quests remain active while you stay nearby.", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
            }
            else if (reactivatedCount > 0)
            {
                player.Out.SendMessage($"{reactivatedCount} area quest(s) reactivate as you enter the area.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
            }

            player.OnQuestsChanged();
            player.Out.SendQuestListUpdate();
        }

        public override void OnLeaveArea(BTPlayer player)
        {
            base.OnLeaveArea(player);
        }

        public void OnQuestAccepted(GamePlayer player, RewardQuestTemplate quest)
        {
            // Keep the original generation-based expiry. Only set fallback if missing.
            if (quest.DBDataQuest != null)
            {
                if (quest.DBDataQuest.EndTime.Year <= 1)
                {
                    quest.DBDataQuest.EndTime = DateTime.UtcNow.AddHours(1);
                    GameServer.Database.SaveObject(quest.DBDataQuest);
                }
            }

            // Invisible starters persist for active timed quests and are managed externally.
        }
        public override double MaxHealthScalingFactor => base.MaxHealthScalingFactor * 2;

        public override double WeaponDamage(DbInventoryItem weapon)
        {
            return base.WeaponDamage(weapon) * 2;
        }
    }

    public class InvisibleQuestStarterBrain : NPCAreaBrain
    {
        public InvisibleQuestStarterBrain() : base()
        {
            AggroLevel = 0;
            AggroRange = 2500;
        }

        public override void Think()
        {
            base.Think();
        }
    }
}
