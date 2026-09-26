using BlackthornLauncher;
using Blackthorn.GS.QuestDirector;
using DOL.Database;
using DOL.Events;
using DOL.GS.API;
using DOL.GS.API.Routes;
using DOL.GS.Quests;
using log4net;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace DOL.GS
{
    [APIRoute(APIMethod.POST, "/quests/finish", "Finish a quest")]
    public class FinishQuest : InGameRouteHandler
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

            FinishQuestDto dto = JsonConvert.DeserializeObject<FinishQuestDto>(body);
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

            QuestDirectorJournalQuest directorQuest = quest as QuestDirectorJournalQuest;
            if (directorQuest != null)
            {
                if (!quest.GoalsCompleted())
                {
                    player.OnQuestsChanged();
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "Complete the quest first"
                    });
                    return;
                }

                bool hasRewardChoice = directorQuest.OptionalRewards.Count > 0;
                List<string> selectedOptionalRewards = dto.selectedOptionalRewards ?? new List<string>();
                if ((hasRewardChoice && selectedOptionalRewards.Count != 1) ||
                    (!hasRewardChoice && selectedOptionalRewards.Count != 0))
                {
                    await c.Response.WriteAsJsonAsync(new
                    {
                        success = false,
                        error = "Choose exactly one quest reward"
                    });
                    return;
                }

                TaskCompletionSource<object> directorCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
                GameLoopService.Instance.Post(static state =>
                {
                    var (player, directorQuest, selectedRewards, completionSource) = state;
                    try
                    {
                        bool success;
                        string message;
                        if (selectedRewards.Count == 0)
                        {
                            success = QuestDirectorNpcBehaviorService.CompleteRewardWithoutChoice(
                                player,
                                directorQuest.DirectorQuestId,
                                out message);
                        }
                        else
                        {
                            success = QuestDirectorNpcBehaviorService.ChooseReward(
                                player,
                                directorQuest.DirectorQuestId,
                                selectedRewards[0],
                                out message);
                        }
                        completionSource.SetResult(new
                        {
                            success,
                            error = success ? null : message
                        });
                    }
                    catch (System.Exception ex)
                    {
                        completionSource.SetException(ex);
                    }
                }, (player, directorQuest, selectedOptionalRewards, directorCompletion));

                await c.Response.WriteAsJsonAsync(await directorCompletion.Task);
                taskCompletionSource.SetResult();
                return;
            }

            if (quest.DBDataQuest.FinishType != (int)eQuestFinishType.Button)
            {

                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "no"
                });
                return;
            }
            if (!quest.GoalsCompleted())
            {
                player.OnQuestsChanged();
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Complete the quest first"
                });
                return;

            }
            if (quest.CharDataQuest.Step == 0)
            {
                player.OnQuestsChanged();
                await c.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    error = "Already complete"
                });
                return;

            }
            /*
            quest.FinishQuest(player);
            player.WebSocket.SendRefetchQuests();*/


            TaskCompletionSource<object> completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);

            GameLoopService.Instance.Post(static state =>
            {
                var (player, quest, selectedOptionalRewards, newSystem, completionSource) = state;

                try
                {
                    if (newSystem)
                    {
                        bool res = quest.TryFinish(selectedOptionalRewards);
                        completionSource.SetResult(new
                        {
                            success = res,
                        });
                    }
                    else
                    {
                        player.Out.SendQuestRewardWindow(player, player, quest);
                        completionSource.SetResult(null);
                    }
                }
                catch (System.Exception e)
                {
                    completionSource.SetException(e);
                }

            }, (player, quest, dto.selectedOptionalRewards, dto.newSystem, completionSource));

            object response = await completionSource.Task;
            if (response != null)
                await c.Response.WriteAsJsonAsync(response);

            taskCompletionSource.SetResult();
        }
    }

    public class FinishQuestDto
    {
        public int questId
        {
            get;
            set;
        }
        public bool newSystem
        {
            get;
            set;
        }
        public List<string> selectedOptionalRewards
        {
            get;
            set;
        }
    }
}
