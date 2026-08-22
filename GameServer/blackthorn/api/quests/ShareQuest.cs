using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Threading.Tasks;
using BlackthornLauncher;
using DOL.Database;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Quests;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using DOL.GS.PacketHandler;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/quests/share", "Share a quest with another player")]
    public class ShareQuest : InGameRouteHandler
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override async Task HandleRequest(HttpContext c, TaskCompletionSource taskCompletionSource)
        {
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync();
            string btToken = c.Request.Headers["BT"];
            if (string.IsNullOrEmpty(btToken))
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no auth"
                });
                return;
            }

            BTPlayer player = BlackthornWebSocket.GetPlayerFromToken(btToken);
            if (player == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no player found"
                });
                return;
            }

            ShareQuestDto dto = JsonConvert.DeserializeObject<ShareQuestDto>(body);
            PlayerRewardQuestProgress quest = player.QuestList.Keys.Where(a => a is PlayerRewardQuestProgress).Select(a => a as PlayerRewardQuestProgress).Where(a => a.ID == dto.questId).FirstOrDefault();
            if (quest == null)
            {

                player.OnQuestsChanged();
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "quest not found"
                });
                return;
            }

            if (player.Group == null)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "You need to be in a group to share a quest."
                });
                return;
            }

            if (quest.Step != 1)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Only quests on their first step can be shared."
                });
                return;
            }

            var targetPlayers = player.Group.GetPlayersInTheGroup()
                .OfType<BTPlayer>()
                .Where(groupPlayer => groupPlayer.ObjectId != player.ObjectId)
                .ToList();

            if (targetPlayers.Count == 0)
            {
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "There is nobody else in your group to share with."
                });
                return;
            }

            int sharedCount = 0;
            int alreadyHasCount = 0;
            int ineligibleCount = 0;

            foreach (var targetPlayer in targetPlayers)
            {
                bool alreadyHasQuest = targetPlayer.QuestList.Keys.Any(existing =>
                    existing is PlayerRewardQuestProgress rewardQuest && rewardQuest.ID == quest.ID);
                if (alreadyHasQuest)
                {
                    alreadyHasCount++;
                    continue;
                }

                if (!quest.CheckQuestQualification(null, targetPlayer))
                {
                    ineligibleCount++;
                    continue;
                }

                BTPlayer recipient = targetPlayer;
                recipient.Out.SendCustomDialog(
                    $"{player.Name} wants to share the quest '{quest.Name}' with you. Do you want to accept it?",
                    (dialogPlayer, response) =>
                    {
                        BTPlayer acceptingPlayer = dialogPlayer as BTPlayer;
                        if (acceptingPlayer == null)
                            return;

                        bool nowHasQuest = acceptingPlayer.QuestList.Keys.Any(existing =>
                            existing is PlayerRewardQuestProgress rewardQuest && rewardQuest.ID == quest.ID);
                        if (nowHasQuest)
                        {
                            acceptingPlayer.Out.SendMessage("You already have that quest!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                            return;
                        }

                        if (response == 0x01)
                        {
                            acceptingPlayer.GiveQuest(quest.ID, false, false);
                            var newQuest = acceptingPlayer.QuestList.Keys
                                .OfType<PlayerRewardQuestProgress>()
                                .FirstOrDefault(candidate => candidate.ID == quest.ID);
                            if (newQuest?.CurrentGoal != null)
                            {
                                newQuest.CurrentGoal.Current = 0;
                                acceptingPlayer.OnQuestsChanged();
                                acceptingPlayer.Out.SendQuestListUpdate();
                            }

                            acceptingPlayer.Out.SendMessage($"You accepted the quest '{quest.Name}' from {player.Name}!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            player.Out.SendMessage($"{acceptingPlayer.Name} accepted your quest share!", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                        else
                        {
                            acceptingPlayer.Out.SendMessage($"You declined the quest '{quest.Name}'.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                            player.Out.SendMessage($"{acceptingPlayer.Name} declined your quest share.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                    });
                sharedCount++;
            }

            if (sharedCount == 0)
            {
                string reason = alreadyHasCount == targetPlayers.Count
                    ? "Everyone in your group already has this quest."
                    : "No group members are currently eligible for this quest.";
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = reason,
                    alreadyHasCount,
                    ineligibleCount
                });
                return;
            }

            await c.Response.WriteAsJsonAsync(new
            {
                success = true,
                sharedCount,
                alreadyHasCount,
                ineligibleCount,
                message = sharedCount == 1
                    ? $"Quest invitation sent to 1 group member."
                    : $"Quest invitations sent to {sharedCount} group members."
            });
        }
    }

    public class ShareQuestDto
    {
        public int questId
        {
            get;
            set;
        }
    }
}
