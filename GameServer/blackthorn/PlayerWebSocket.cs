using BlackthornLauncher;
using DOL.GS;
using DOL.GS.Quests;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using static DOL.GS.GameClient;

namespace DOL.GS
{
    public class PlayerWebSocket
    {
        BTPlayer player = null;
        public PlayerWebSocket(BTPlayer p) { this.player = p; }
        public void SendUpdateInventory()
        {
            string token = BlackthornWebSocket.GetPlayerToken(player);
            dynamic msg = new
            {
                Type = BTWebSocketMessageType.UpdateInventory,
                Data = new
                {

                }
            };
            string str = JsonConvert.SerializeObject(msg);
            BTWebSocketServer.SendTo(token, str);

        }
        public void SendUpdateClientState(eClientState state)
        {

            string token = BlackthornWebSocket.GetPlayerToken(player);
            if (token == null) return;
            dynamic msg = new
            {
                Type = BTWebSocketMessageType.ClientState,
                Data = new
                {
                    state
                }
            };
            string str = JsonConvert.SerializeObject(msg);
            BTWebSocketServer.SendTo(token, str);
        }
        public void SendUpdateQuestProgress(DQRewardQ quest, DQRQuestGoal step)
        {
            string token = BlackthornWebSocket.GetPlayerToken(player);

            var steps = quest.Goals.Select(a => new
            {
                stepId = a.DBStepID,
                current = a.Current,
                max = a.Target,

            }).ToList();
            dynamic msg = new
            {
                Type = BTWebSocketMessageType.UpdateQuestProgress,
                Data = new
                {
                    questId = quest.ID,
                    currentStepId = quest.CurrentGoal.DBStepID,
                    stepId = step.DBStepID,
                    isComplete = quest.CheckGoalsCompleted(),
                    steps
                }
            };
            string str = JsonConvert.SerializeObject(msg);
            BTWebSocketServer.SendTo(token, str);

        }
        public void SendRefetchQuests()
        {
            string token = BlackthornWebSocket.GetPlayerToken(player);

            dynamic msg = new
            {
                Type = BTWebSocketMessageType.RefetchQuests,
                Data = new
                {
                }
            };
            string str = JsonConvert.SerializeObject(msg);
            BTWebSocketServer.SendTo(token, str);

        }
    }
}
