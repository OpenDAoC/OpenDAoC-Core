using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace DOL.GS
{
    public class TriggerResultHandler_InFieldBookDrop : TriggerResultHandler
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(MethodBase.GetCurrentMethod()?.DeclaringType);
        private const int DefaultDropChancePercent = 10;
        private const int LowLevelDropChancePercent = 20;
        private const int LowLevelThreshold = 20;

        public override void Handle(BTPlayer player, Trigger trigger, EventArgs args, string data)
        {
            if (player == null || args is not EnemyKilledEventArgs killArgs || killArgs.Target is not GameNPC killedMob)
            {
                return;
            }

            if (!TryParsePayload(data, out string itemTemplateId, out int questStepId))
            {
                log.Warn($"In-field book drop handler received invalid payload '{data ?? "<null>"}'.");
                return;
            }

            DQRewardQ sourceQuest = player.QuestList.Keys
                .OfType<DQRewardQ>()
                .FirstOrDefault(quest => quest?.Goals?.Any(goal => goal != null && goal.ID == questStepId) == true);
            if (sourceQuest == null)
            {
                return;
            }

            string processedKey = $"zone_book_drop_{sourceQuest.ID}_{questStepId}";
            if (killedMob.TempProperties.GetProperty<bool>(processedKey, false))
            {
                return;
            }

            killedMob.TempProperties.SetProperty(processedKey, true);
            if (!Util.Chance(GetDropChancePercent(sourceQuest)))
            {
                return;
            }

            DbItemTemplate itemTemplate = GameServer.Database.FindObjectByKey<DbItemTemplate>(itemTemplateId);
            if (itemTemplate == null)
            {
                log.Warn($"In-field book drop handler could not find item template '{itemTemplateId}'.");
                return;
            }

            GiveBookToPlayer(player, itemTemplate, killedMob.Name);
            AdvanceQuestForGroup(player, sourceQuest, questStepId, itemTemplate.Name, killedMob.Name);
        }

        private static bool TryParsePayload(string data, out string itemTemplateId, out int questStepId)
        {
            itemTemplateId = null;
            questStepId = 0;

            if (string.IsNullOrWhiteSpace(data))
            {
                return false;
            }

            string[] parts = data.Split('|');
            if (parts.Length != 2)
            {
                return false;
            }

            itemTemplateId = parts[0]?.Trim();
            return !string.IsNullOrWhiteSpace(itemTemplateId) && int.TryParse(parts[1], out questStepId) && questStepId > 0;
        }

        private static int GetDropChancePercent(DQRewardQ sourceQuest)
        {
            int recommendedLevel = sourceQuest?.DBDataQuest?.RecommendedLevel ?? 0;
            return recommendedLevel > 0 && recommendedLevel < LowLevelThreshold
                ? LowLevelDropChancePercent
                : DefaultDropChancePercent;
        }

        private static void GiveBookToPlayer(BTPlayer player, DbItemTemplate itemTemplate, string targetName)
        {
            GameInventoryItem item = GameInventoryItem.Create(itemTemplate);
            item.AllowAdd = true;

            player.Inventory.BeginChanges();
            try
            {
                if (!player.Inventory.AddItem(eInventorySlot.FirstEmptyBackpack, item))
                {
                    player.CreateItemOnTheGround(item);
                    player.Out.SendMessage($"Your inventory is full, {itemTemplate.Name} has been placed on the ground.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }
                else
                {
                    player.Out.SendMessage($"You recover {itemTemplate.Name} from {targetName}.", eChatType.CT_Loot, eChatLoc.CL_SystemWindow);
                }
            }
            finally
            {
                player.Inventory.CommitChanges();
            }
        }

        private static void AdvanceQuestForGroup(BTPlayer sourcePlayer, DQRewardQ sourceQuest, int completedStepId, string itemName, string targetName)
        {
            List<BTPlayer> recipients = GetEligibleRecipients(sourcePlayer);

            foreach (BTPlayer recipient in recipients)
            {
                try
                {
                    DQRewardQ recipientQuest = recipient.QuestList.Keys
                        .OfType<DQRewardQ>()
                        .FirstOrDefault(quest => DQRewardQ.IsSameQuestIdentity(quest, sourceQuest));

                    if (recipientQuest == null)
                    {
                        if (recipient.HasCompletedDQuest(sourceQuest.ID) || !sourceQuest.CheckQuestQualification(null, recipient))
                        {
                            continue;
                        }

                        recipient.GiveQuest(sourceQuest.ID, isSilent: true, isRepeatable: false);
                        recipientQuest = recipient.QuestList.Keys
                            .OfType<DQRewardQ>()
                            .FirstOrDefault(quest => DQRewardQ.IsSameQuestIdentity(quest, sourceQuest));
                    }

                    if (recipientQuest?.AdvanceQuestStepById(completedStepId, null) != true)
                    {
                        continue;
                    }

                    if (recipient != sourcePlayer)
                    {
                        recipient.Out.SendMessage($"{sourcePlayer.Name} recovered {itemName} from {targetName}, completing the objective for your group.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                    }
                }
                catch (Exception ex)
                {
                    log.Error($"Failed to propagate zone book drop quest {sourceQuest.ID} step {completedStepId} from {sourcePlayer.Name} to {recipient?.Name}", ex);
                }
            }
        }

        private static List<BTPlayer> GetEligibleRecipients(BTPlayer sourcePlayer)
        {
            if (sourcePlayer?.Group == null)
            {
                return sourcePlayer == null ? new List<BTPlayer>() : new List<BTPlayer> { sourcePlayer };
            }

            return sourcePlayer.Group.GetPlayersInTheGroup()
                .OfType<BTPlayer>()
                .Where(member => member != null)
                .ToList();
        }
    }
}
