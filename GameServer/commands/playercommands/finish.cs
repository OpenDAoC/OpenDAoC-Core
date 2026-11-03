using System.Linq;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;

namespace DOL.GS.Commands
{
    [CmdAttribute(
        "&finish",
        ePrivLevel.Player,
        "Open the reward window for a completed quest.",
        "/finish")]
    public class FinishCommandHandler : AbstractCommandHandler, ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            if (IsSpammingCommand(client.Player, "finish"))
            {
                return;
            }

            if (client.Player == null || !client.Player.IsAlive)
            {
                return;
            }

            if (args.Length > 1)
            {
                DisplaySyntax(client);
                return;
            }

            var completableQuest = client.Player.QuestList.Keys
                .OfType<PlayerRewardQuestProgress>()
                .Where(IsCompletableButtonQuest)
                .OrderBy(q => q.ID)
                .FirstOrDefault();

            if (completableQuest == null)
            {
                client.Player.Out.SendMessage(
                    "You have no completed quests ready to finish right now.",
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
                return;
            }

            GameObject questGiver = ResolveQuestGiver(completableQuest);
            if (questGiver == null)
            {
                questGiver = client.Player;
            }
            client.Player.TempProperties.SetProperty("FinishQuestNPC", questGiver);
            client.Player.Out.SendQuestRewardWindow(questGiver, client.Player, completableQuest);
        }

        private static bool IsCompletableButtonQuest(PlayerRewardQuestProgress quest)
        {
            return quest != null
                   && quest.CurrentGoal != null
                   && quest.FinishType == (int)eQuestFinishType.Button
                   && quest.GoalsCompleted()
                   && quest.CharDataQuest != null
                   && quest.CharDataQuest.Step != 0;
        }

        private static GameObject ResolveQuestGiver(PlayerRewardQuestProgress quest)
        {
            if (quest?.FinisherInternalIDs == null)
            {
                return null;
            }

            foreach (string internalId in quest.FinisherInternalIDs.Where(id => !string.IsNullOrWhiteSpace(id)))
            {
                GameNPC npc = WorldMgr.GetNPCByInternalID(internalId);
                if (npc != null)
                {
                    return npc;
                }
            }

            return null;
        }
    }
}
