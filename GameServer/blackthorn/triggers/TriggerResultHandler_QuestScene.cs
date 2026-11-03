using System;
using System.Collections.Generic;
using DOL.Events;
using DOL.GS.PacketHandler;
using Newtonsoft.Json;

namespace DOL.GS
{
    public class TriggerResultHandler_QuestScene : TriggerResultHandler
    {
        private class SceneStep
        {
            [JsonProperty("delayMs")]
            public int DelayMs { get; set; }

            [JsonProperty("type")]
            public string Type { get; set; }

            [JsonProperty("data")]
            public string Data { get; set; }

            [JsonProperty("data2")]
            public string Data2 { get; set; }
        }

        public override void Handle(BTPlayer player, Trigger trigger, EventArgs args, string data)
        {
            if (string.IsNullOrWhiteSpace(data))
            {
                return;
            }

            List<SceneStep> steps;
            try
            {
                steps = JsonConvert.DeserializeObject<List<SceneStep>>(data);
            }
            catch
            {
                return;
            }

            if (steps == null || steps.Count == 0)
            {
                return;
            }

            GameNPC npc = Trigger.NPCFromEventArgs(args);
            GameObject timerOwner = npc as GameObject ?? player as GameObject;
            if (timerOwner == null)
            {
                return;
            }

            WeakReference<BTPlayer> playerReference = new(player);
            foreach (SceneStep step in steps)
            {
                int delayMs = Math.Max(0, step.DelayMs);
                _ = new ECSGameTimer(timerOwner, _ =>
                {
                    if (!playerReference.TryGetTarget(out BTPlayer currentPlayer)
                        || currentPlayer.ObjectState is GameObject.eObjectState.Deleted)
                    {
                        return 0;
                    }

                    return ExecuteStep(step, currentPlayer, npc);
                }, delayMs);
            }
        }

        private static int ExecuteStep(SceneStep step, BTPlayer player, GameNPC npc)
        {
            if (step == null)
            {
                return 0;
            }

            switch (step.Type?.Trim())
            {
                case "npc_turn_to_player":
                    if (npc != null && player != null)
                    {
                        npc.TurnTo(player);
                    }
                    break;

                case "npc_walk_to_player":
                    if (npc != null && player != null)
                    {
                        short distance = 180;
                        if (!string.IsNullOrWhiteSpace(step.Data) && short.TryParse(step.Data, out short parsedDistance))
                        {
                            distance = parsedDistance;
                        }

                        npc.WalkTo(player, distance);
                    }
                    break;

                case "npc_emote":
                    if (npc != null && !string.IsNullOrWhiteSpace(step.Data)
                        && Enum.TryParse(step.Data.Trim(), true, out eEmote npcEmote))
                    {
                        foreach (GamePlayer nearPlayer in npc.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
                        {
                            nearPlayer.Out.SendEmoteAnimation(npc, npcEmote);
                        }
                    }
                    break;

                case "player_emote":
                    if (player != null && !string.IsNullOrWhiteSpace(step.Data)
                        && Enum.TryParse(step.Data.Trim(), true, out eEmote playerEmote))
                    {
                        player.Emote(playerEmote);
                    }
                    break;

                case "npc_say":
                    if (npc != null && !string.IsNullOrWhiteSpace(step.Data))
                    {
                        npc.Say(step.Data);
                    }
                    break;

                case "say_to_player":
                    if (npc != null && player != null && !string.IsNullOrWhiteSpace(step.Data))
                    {
                        npc.SayTo(player, step.Data);
                    }
                    break;

                case "send_message":
                    if (player != null && !string.IsNullOrWhiteSpace(step.Data2))
                    {
                        eChatType chatType = eChatType.CT_System;
                        if (!string.IsNullOrWhiteSpace(step.Data)
                            && Enum.TryParse(step.Data.Trim(), true, out eChatType parsedChatType))
                        {
                            chatType = parsedChatType;
                        }

                        player.Out.SendMessage(step.Data2, chatType, eChatLoc.CL_SystemWindow);
                    }
                    break;

                case "npc_attack_player":
                    if (npc != null && player != null)
                    {
                        int aggroAmount = 100;
                        if (!string.IsNullOrWhiteSpace(step.Data) && int.TryParse(step.Data, out int parsedAggro))
                        {
                            aggroAmount = parsedAggro;
                        }

                        if (npc.Brain is DOL.AI.Brain.IOldAggressiveBrain brain)
                        {
                            brain.AddToAggroList(player, aggroAmount);
                        }

                        if (GameServer.ServerRules.IsAllowedToAttack(npc, player, true))
                        {
                            npc.StartAttack(player);
                        }
                    }
                    break;
            }

            return 0;
        }
    }
}
