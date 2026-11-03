using System.Collections.Generic;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;

namespace Blackthorn.GS
{
    /// <summary>
    /// Outcome of a share attempt, from the point of view of the player who shared.
    /// </summary>
    public sealed class QuestShareResult
    {
        public bool Success { get; init; }

        /// <summary>Text to show the sharing player. Set for both success and failure.</summary>
        public string Message { get; init; }

        /// <summary>Total quest offers sent, counted once per quest per group member.</summary>
        public int OfferedQuestCount { get; init; }

        /// <summary>Group members who received a dialog.</summary>
        public int TargetCount { get; init; }

        /// <summary>Quests skipped because the group member was already on them.</summary>
        public int AlreadyHasCount { get; init; }

        /// <summary>Quests skipped because the group member did not qualify.</summary>
        public int IneligibleCount { get; init; }
    }

    /// <summary>
    /// Shared implementation behind /share and the /quests/share API route. Group members are
    /// offered every applicable quest in a single dialog, because the client only holds one
    /// custom dialog callback at a time - a second dialog auto-declines the first.
    /// </summary>
    public static class QuestShareService
    {
        private static readonly DOL.Logging.Logger log = DOL.Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>
        /// Offers every quest the sharer can share to each group member.
        /// </summary>
        public static QuestShareResult ShareAllQuests(BTPlayer sharer)
        {
            return Share(sharer: sharer, questId: 0);
        }

        /// <summary>
        /// Offers a single quest of the sharer to each group member.
        /// </summary>
        public static QuestShareResult ShareQuest(BTPlayer sharer, int questId)
        {
            if (questId <= 0)
                return Failure("That quest can not be shared.");

            return Share(sharer: sharer, questId: questId);
        }

        private static QuestShareResult Share(BTPlayer sharer, int questId)
        {
            if (sharer == null)
                return Failure("No player found.");

            if (sharer.Group == null)
                return Failure("You need to be in a group to use this command!");

            List<RewardQuestTemplate> shareableQuests = CollectShareableQuests(sharer, questId, out string collectError);
            if (shareableQuests == null)
                return Failure(collectError);

            List<GamePlayer> groupMembers = sharer.Group.GetPlayersInTheGroup();
            List<BTPlayer> targets = new(groupMembers.Count);
            foreach (GamePlayer groupMember in groupMembers)
            {
                if (groupMember is BTPlayer target && target != sharer)
                    targets.Add(target);
            }

            if (targets.Count == 0)
                return Failure("There is nobody else in your group to share with.");

            int offeredQuestCount = 0;
            int targetCount = 0;
            int alreadyHasCount = 0;
            int ineligibleCount = 0;
            List<RewardQuestTemplate> eligibleQuests = new(shareableQuests.Count);

            foreach (BTPlayer target in targets)
            {
                eligibleQuests.Clear();

                foreach (RewardQuestTemplate questTemplate in shareableQuests)
                {
                    if (target.IsDoingDataQuest(questTemplate.ID))
                    {
                        alreadyHasCount++;
                        continue;
                    }

                    if (!CanReceive(questTemplate, target))
                    {
                        ineligibleCount++;
                        continue;
                    }

                    eligibleQuests.Add(questTemplate);
                }

                if (eligibleQuests.Count == 0)
                    continue;

                SendOffer(sharer, target, new List<RewardQuestTemplate>(eligibleQuests));
                targetCount++;
                offeredQuestCount += eligibleQuests.Count;
            }

            if (targetCount == 0)
            {
                string reason = ineligibleCount == 0
                    ? "Everyone in your group already has that quest."
                    : "No group members are currently eligible for that quest.";

                if (shareableQuests.Count > 1)
                {
                    reason = ineligibleCount == 0
                        ? "Everyone in your group already has those quests."
                        : "No group members are currently eligible for those quests.";
                }

                return new QuestShareResult
                {
                    Success = false,
                    Message = reason,
                    AlreadyHasCount = alreadyHasCount,
                    IneligibleCount = ineligibleCount
                };
            }

            string questPart = offeredQuestCount == 1 ? "1 quest" : $"{offeredQuestCount} quests";
            string targetPart = targetCount == 1 ? "1 group member" : $"{targetCount} group members";

            return new QuestShareResult
            {
                Success = true,
                Message = $"You have offered {questPart} to {targetPart}.",
                OfferedQuestCount = offeredQuestCount,
                TargetCount = targetCount,
                AlreadyHasCount = alreadyHasCount,
                IneligibleCount = ineligibleCount
            };
        }

        /// <summary>
        /// Builds the world-owned templates behind the sharer's shareable quests. Returns null and
        /// sets <paramref name="error"/> when there is nothing to share.
        /// </summary>
        private static List<RewardQuestTemplate> CollectShareableQuests(BTPlayer sharer, int questId, out string error)
        {
            error = null;
            List<PlayerRewardQuestProgress> activeQuests = sharer.GetActiveQuests<PlayerRewardQuestProgress>();
            List<RewardQuestTemplate> shareableQuests = new(activeQuests.Count);
            bool foundRequestedQuest = false;

            foreach (PlayerRewardQuestProgress quest in activeQuests)
            {
                if (questId > 0 && quest.ID != questId)
                    continue;

                foundRequestedQuest = true;

                if (!IsShareable(quest))
                    continue;

                RewardQuestTemplate questTemplate = quest.QuestTemplate ?? FindQuestTemplate(quest.ID);
                if (questTemplate == null)
                {
                    log.Warn($"Quest {quest.ID} ({quest.Name}) has no template in the data quest cache and can not be shared");
                    continue;
                }

                shareableQuests.Add(questTemplate);
            }

            if (questId > 0)
            {
                if (!foundRequestedQuest)
                {
                    error = "You are not on that quest.";
                    return null;
                }

                if (shareableQuests.Count == 0)
                {
                    error = "That quest can not be shared. You can only share quests which are on the first step.";
                    return null;
                }

                return shareableQuests;
            }

            if (shareableQuests.Count == 0)
            {
                error = "You have no shareable quests! You can only share quests which are on the first step.";
                return null;
            }

            return shareableQuests;
        }

        private static bool IsShareable(PlayerRewardQuestProgress quest)
        {
            // Realm tasks are handed out and rolled over by RealmWideTaskManager, never by a player.
            if (quest is RealmWideTask)
                return false;

            return quest.Step == 1;
        }

        /// <summary>
        /// Qualification has to run against the template: the daily rotation gate and the scripted
        /// offer rules only exist on <see cref="RewardQuestTemplate"/>, not on player progress.
        /// </summary>
        private static bool CanReceive(RewardQuestTemplate questTemplate, BTPlayer target)
        {
            if (!questTemplate.CheckQuestQualification(giver: null, player: target))
                return false;

            return IsInLevelRange(questTemplate, target);
        }

        /// <summary>
        /// In-field quests are exempt from the level range at offer time because they are handed out
        /// by mobs the player is already fighting. A shared one has no such context, so a grey quest
        /// would just clutter the receiver's journal.
        /// </summary>
        private static bool IsInLevelRange(RewardQuestTemplate questTemplate, BTPlayer target)
        {
            int level = target.LevelToUse;

            if (questTemplate.Level > 0 && level < questTemplate.Level)
                return false;

            if (questTemplate.MaxLevel > 0 && level > questTemplate.MaxLevel)
                return false;

            return true;
        }

        private static RewardQuestTemplate FindQuestTemplate(int questId)
        {
            IReadOnlyList<RewardQuestTemplate> questTemplates = GameObject.DataQuestCache;
            for (int index = 0; index < questTemplates.Count; index++)
            {
                RewardQuestTemplate questTemplate = questTemplates[index];
                if (questTemplate != null && questTemplate.ID == questId)
                    return questTemplate;
            }

            return null;
        }

        private static void SendOffer(BTPlayer sharer, BTPlayer target, List<RewardQuestTemplate> offeredQuests)
        {
            string prompt = offeredQuests.Count == 1
                ? $"{sharer.Name} wants to share the quest '{offeredQuests[0].Name}' with you. Do you want to accept it?"
                : $"{sharer.Name} wants to share {offeredQuests.Count} quests with you. Do you want to accept them?";

            target.Out.SendCustomDialog(prompt, (dialogPlayer, response) =>
            {
                if (dialogPlayer is not BTPlayer receiver)
                    return;

                if (response == 0x01)
                {
                    AcceptOffer(sharer, receiver, offeredQuests);
                    return;
                }

                Tell(receiver, offeredQuests.Count == 1
                    ? $"You declined the quest '{offeredQuests[0].Name}'."
                    : "You declined the shared quests.");
                Tell(sharer, $"{receiver.Name} declined your quest share.");
            });
        }

        private static void AcceptOffer(BTPlayer sharer, BTPlayer receiver, List<RewardQuestTemplate> offeredQuests)
        {
            bool isSilent = offeredQuests.Count > 1;
            int acceptedCount = 0;

            foreach (RewardQuestTemplate questTemplate in offeredQuests)
            {
                if (receiver.IsDoingDataQuest(questTemplate.ID))
                    continue;

                if (!CanReceive(questTemplate, receiver))
                    continue;

                receiver.GiveQuest(questTemplate, isSilent: isSilent);
                acceptedCount++;
            }

            if (acceptedCount == 0)
            {
                Tell(receiver, offeredQuests.Count == 1
                    ? "You can no longer receive that quest!"
                    : "You can no longer receive those quests!");
                Tell(sharer, $"{receiver.Name} could not receive your quest share.");
                return;
            }

            if (isSilent)
            {
                receiver.Out.SendSoundEffect(7, 0, 0, 0, 0, 0);
                Tell(receiver, $"You have accepted {acceptedCount} shared quests from {sharer.Name}!");
                Tell(sharer, $"{receiver.Name} has accepted {acceptedCount} of your shared quests!");
                return;
            }

            Tell(receiver, $"You have accepted the quest '{offeredQuests[0].Name}' from {sharer.Name}!");
            Tell(sharer, $"{receiver.Name} has accepted your quest share!");
        }

        /// <summary>
        /// The dialog can be answered long after it was sent, so the sharer may already be gone.
        /// </summary>
        private static void Tell(GamePlayer player, string message)
        {
            if (player?.Client == null || player.ObjectState != GameObject.eObjectState.Active)
                return;

            player.Out.SendMessage(message, eChatType.CT_System, eChatLoc.CL_SystemWindow);
        }

        private static QuestShareResult Failure(string message)
        {
            return new QuestShareResult
            {
                Success = false,
                Message = message
            };
        }
    }
}
